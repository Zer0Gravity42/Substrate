using System.Globalization;
using System.Text.RegularExpressions;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Text;

namespace Mining.Reader.Panel;

/// <summary>
/// The Gatac Hyun's scan panel read by the neural line reader, field by field. The template reader cannot read this
/// HUD: its glowing purple figures break apart under the glyph cutter and a green resistance is no glyph at all, so on
/// unseen panels it was sure of 7 fields in 61. Here the panel locator finds the panel and its lines, the line's colours
/// cut it into fields (<see cref="ColourFields"/>), <see cref="LineTextModel"/> reads each field whole, and each line
/// is taken by its label: MASS:, RESISTANCE:, INSTABILITY:, COMPOSITION and the rows under it (share, name, quality).
/// A value that does not read in its format is left out (null), so the panel's validation and the pipeline's
/// confirm-on-the-next-read rule decide what is shown.
/// </summary>
public sealed partial class LinePanelReader : IPanelReader
{
    /// <summary>The header may be this many edits from "SCANRESULTS" (the line reader drops a letter now and then).</summary>
    public const int HeaderEdits = 2;

    /// <summary>A label may be this many edits from its word ("RESISTANCE:" read "RESISTANCE").</summary>
    public const int LabelEdits = 2;

    private readonly LineTextModel _model;
    private readonly OreCatalog _catalog;
    private readonly IReadOnlyDictionary<string, string> _vocabulary;
    private readonly LineModelPanelText _text;

    public LinePanelReader(LineTextModel model, OreCatalog catalog)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _vocabulary = PanelNames.Vocabulary(catalog);
        _text = new LineModelPanelText(model);
    }

    /// <summary>Diagnostics: how long the last read spent finding the panel and its lines, before any text was read.</summary>
    public double LastLocateMs { get; private set; }

    /// <summary>Diagnostics: each line's fields as read, top down, from the last panel read.</summary>
    public IReadOnlyList<IReadOnlyList<string>> LastTexts { get; private set; } = [];

    public PanelReading? Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var analysis = PanelLocator.Analyse(f);
        var min = TemplatePanelReader.SearchMinScale * TemplatePanelReader.ReferenceCapHeight;
        var max = TemplatePanelReader.SearchMaxScale * TemplatePanelReader.ReferenceCapHeight;
        var layouts = PanelLocator.Find(analysis, min, max);
        LastLocateMs = watch.Elapsed.TotalMilliseconds;
        foreach (var layout in layouts)
        {
            var header = _text.Read(f, [new PanelOcrItem(layout.Header.Bounds)])[0];
            if (PanelNames.Distance(PanelNames.Compact(header), TemplatePanelReader.HeaderText) > HeaderEdits) continue;
            return ReadLayout(f, layout);
        }
        return null;
    }

    private static PixelRect Padded(PixelRect r)
    {
        var px = (int)Math.Round(LineModelPanelText.PadX * r.Height);
        var py = (int)Math.Round(LineModelPanelText.PadY * r.Height);
        return new PixelRect(r.X - px, r.Y - py, r.Width + 2 * px, r.Height + 2 * py);
    }

    private PanelReading ReadLayout(Frame f, PanelLayout layout)
    {
        var x0 = layout.Bounds.X;
        var x1 = layout.Bounds.X + layout.Bounds.Width - 1;
        var lines = layout.Lines;
        var fields = lines.Select(l => ColourFields.Of(f, l, x0, x1)).ToList();
        var items = new List<PanelOcrItem>();
        for (var i = 0; i < lines.Count; i++)
            foreach (var (a, b) in fields[i])
                items.Add(new PanelOcrItem(new PixelRect(a, lines[i].Top, b - a + 1, lines[i].Height)));
        var flat = _text.Read(f, items);
        var texts = new List<IReadOnlyList<string>>();
        var k = 0;
        foreach (var lineFields in fields)
        {
            texts.Add(flat.Skip(k).Take(lineFields.Count).ToList());
            k += lineFields.Count;
        }
        LastTexts = texts;

        // A figure that does not read in its format is read once more stretched to twice its width (which
        // brings back a narrow 0 the reader lets fall, "%" for "0%").
        PixelRect BoxOf(int line, int field) =>
            new(fields[line][field].X0, lines[line].Top, fields[line][field].X1 - fields[line][field].X0 + 1, lines[line].Height);
        string Again(int line, int field) => _text.ReadStretched(f, BoxOf(line, field), 2.0);
        double? ValueWith((int Line, int ValueFrom) at, Func<string?, double?> parse)
        {
            if (parse(ValueOf(at)) is { } v) return v;
            if (at.Line < 0 || texts[at.Line].Count - at.ValueFrom != 1) return null;
            return parse(Again(at.Line, at.ValueFrom));
        }

        // A line's label may come in more than one field (a word cut where its letters stand apart): the first one to
        // three fields are tried, and the value is what follows.
        (int Line, int ValueFrom) LineOf(string label)
        {
            for (var i = 0; i < texts.Count; i++)
                for (var j = 1; j <= Math.Min(3, texts[i].Count - 1); j++)
                    if (PanelNames.Distance(PanelNames.Compact(string.Concat(texts[i].Take(j))), label) <= LabelEdits)
                        return (i, j);
            return (-1, 0);
        }
        string? ValueOf((int Line, int ValueFrom) at) =>
            at.Line >= 0 ? string.Join(" ", texts[at.Line].Skip(at.ValueFrom).Where(t => t.Length > 0)) : null;

        var massAt = LineOf("MASS:");
        var resistanceAt = LineOf("RESISTANCE:");
        var instabilityAt = LineOf("INSTABILITY:");
        var compositionAt = LineOf("COMPOSITION");
        var compositionLine = compositionAt.Line;

        var mass = ValueWith(massAt, Whole);
        var resistance = ValueWith(resistanceAt, Percent);
        var instability = ValueWith(instabilityAt, Decimal);
        var scu = ValueWith(compositionAt, Volume);

        var rows = new List<CompositionRow>();
        if (compositionLine >= 0)
            for (var i = compositionLine + 1; i < lines.Count; i++)
            {
                var at = i;
                var row = Row(texts[i], lines[i], fields[i], field => Again(at, field));
                if (row is null)
                {
                    if (rows.Count > 0) break; // the list has ended (the bar line comes before the first row)
                    continue;
                }
                rows.Add(row);
            }

        var h = layout.GlyphHeight;
        var badgeTo = compositionLine >= 0 ? lines[compositionLine].Top : layout.Rule.Y + (int)Math.Round(TemplatePanelReader.BadgeDepth * h);
        var (badge, badgeBounds) = BadgeReader.Read(f, layout.Rule.X, layout.Rule.X + layout.Rule.Width, layout.Rule.Y + 2, badgeTo, h);
        return new PanelReading(layout.Bounds, mass, resistance, instability, badge, badgeBounds, scu, rows, 1.0);
    }

    private CompositionRow? Row(IReadOnlyList<string> t, PanelLine line, IReadOnlyList<(int X0, int X1)> fields, Func<int, string> again)
    {
        if (t.Count < 3) return null;
        if ((Share(t[0]) ?? Share(again(0))) is not { } share) return null;
        if ((Whole(t[^1]) ?? Whole(again(t.Count - 1))) is not { } quality) return null;
        // The name, with any specks read before it ("II") dropped: the longest tail that is a name as printed, else
        // the nearest name to the whole.
        string? name = null;
        for (var j = 1; j <= t.Count - 2 && name is null; j++)
            name = ExactName(string.Join(" ", t.Skip(j).Take(t.Count - 1 - j)));
        name ??= NameOf(string.Join(" ", t.Skip(1).Take(t.Count - 2)));
        if (name is null) return null;
        var bounds = new PixelRect(fields[0].X0, line.Top, fields[^1].X1 - fields[0].X0 + 1, line.Height);
        return new CompositionRow(share, name, (int)quality, bounds);
    }

    /// <summary>The name as the panel prints it: an exact vocabulary name first, else the nearest one by edits.</summary>
    internal string? NameOf(string read) => ExactName(read, _vocabulary) ?? PanelNames.Match(read, _vocabulary, out _);

    private string? ExactName(string read) => ExactName(read, _vocabulary);

    /// <summary>The vocabulary name <paramref name="read"/> is exactly (spaces aside), or null.</summary>
    internal static string? ExactName(string read, IReadOnlyDictionary<string, string> vocabulary)
    {
        var compact = PanelNames.Compact(read);
        if (compact.Length == 0) return null;
        // A long name cut at the panel's edge ("HEPHAESTANITE (R"): the ore without its form.
        var open = compact.IndexOf('(', StringComparison.Ordinal);
        if (open > 0 && !compact.EndsWith(')')) compact = compact[..open];
        return vocabulary.TryGetValue(compact, out var exact) ? exact : null;
    }

    /// <summary>A figure's characters as digits: the HUD's 0 read as a letter O, its 1 as I or l.</summary>
    internal static string Digits(string? text) =>
        new((text ?? "").Where(c => !char.IsWhiteSpace(c)).Select(c => c switch { 'O' or 'o' => '0', 'I' or 'l' or '|' => '1', _ => c }).ToArray());

    internal static double? Whole(string? text) =>
        WholeShape().Match(Digits(text)) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    internal static double? Percent(string? text) =>
        PercentShape().Match(Digits(text)) is { Success: true } m && double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var v && v <= 100 ? v : null;

    internal static double? Share(string? text) =>
        ShareShape().Match(Digits(text)) is { Success: true } m && double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var v && v > 0 && v <= 100 ? v : null;

    internal static double? Decimal(string? text) =>
        DecimalShape().Match(Digits(text)) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    /// <summary>"8.58 SCU", or under one SCU "754.38m SCU" (milli-SCU).</summary>
    internal static double? Volume(string? text)
    {
        var t = (text ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        var m = VolumeShape().Match(t);
        if (!m.Success) return null;
        var v = double.Parse(Digits(m.Groups[1].Value), CultureInfo.InvariantCulture);
        return m.Groups[2].Value == "M" ? v / 1000 : v;
    }

    [GeneratedRegex(@"^\d+$")]
    private static partial Regex WholeShape();

    [GeneratedRegex(@"^([+-]?\d+)%$")]
    private static partial Regex PercentShape();

    [GeneratedRegex(@"^(\d+\.\d\d)%$")]
    private static partial Regex ShareShape();

    [GeneratedRegex(@"^-?\d+\.\d\d$")]
    private static partial Regex DecimalShape();

    [GeneratedRegex(@"^([\dOIl]+\.[\dOIl]{2})(M?)SCU$")]
    private static partial Regex VolumeShape();
}
