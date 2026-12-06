using Mining.Core.Pipeline;
using Mining.Reader.Templates;

namespace Mining.Reader.Panel;

/// <summary>
/// Harvests character templates from labelled scan panels. A panel's labels are its located lines
/// in order, the header first ("SCAN RESULTS"), one transcription per line; "-" skips a line and
/// lines past the last label are ignored. Spaces in a label are ignored.
/// <list type="number">
/// <item>A line whose pieces pair one to one with its label's characters, each piece about as wide as
/// its character (<see cref="PanelText.PairOneToOne"/>), gives one template per piece.</item>
/// <item>Then, repeatedly, a line still unpaired (touching letters, a % in parts, a stray speck) is
/// aligned to its label with the templates so far (<see cref="PanelText.Align"/>: each character one
/// piece, joined pieces or part of a cut piece, scored only against its own character); it gives
/// templates only when every unit scores at least <see cref="MinAlignScore"/>. A line that never
/// aligns gives nothing.</item>
/// </list>
/// A sample scoring <see cref="DuplicateScore"/> or more against a kept sample of the same character
/// adds nothing and is dropped (it would only slow reading).
/// <para>
/// Mislabel guards: alignment refuses a unit the templates read confidently as another character, and
/// the harvest fails (<see cref="PanelHarvestException"/>) when two templates of different characters
/// score <see cref="MaxCrossScore"/> or more against each other (near duplicates: a mislabelled sample).
/// </para>
/// </summary>
public static class PanelHarvester
{
    /// <summary>
    /// In the label-guided alignment every unit must score at least this (soft Jaccard, see
    /// <see cref="PanelMatcher"/>) against its own character. Lower than the reading floor: the label is
    /// known, and the same character drawn on another line (another colour, background, weight) scores
    /// 0.5-0.7 against it (measured on the Argo panels).
    /// </summary>
    public const double MinAlignScore = 0.5;

    /// <summary>A new sample this similar to a kept sample of its character is a duplicate.</summary>
    public const double DuplicateScore = 0.95;

    /// <summary>
    /// Two templates of different characters scoring this or more against each other are near
    /// duplicates: one is mislabelled, and the harvest fails. The near-duplicate threshold, not the
    /// reading floor: fonts have genuine look-alikes above the floor (measured on the Argo panels: D~O
    /// 0.930, 8~9 0.875, 5~6 0.863), which the reader keeps apart with the floor and the ambiguity margin.
    /// </summary>
    public const double MaxCrossScore = DuplicateScore;

    public sealed record Labelled(string Name, Frame Frame, IReadOnlyList<string> Labels);

    /// <param name="panels">Frames already normalised to the reference height.</param>
    /// <param name="log">One line per labelled panel line: how it was paired, or why not.</param>
    /// <exception cref="PanelHarvestException">Two templates of different characters score above <see cref="MaxCrossScore"/>.</exception>
    public static TemplateSet Harvest(IEnumerable<Labelled> panels, List<string>? log = null, bool lenient = false)
    {
        ArgumentNullException.ThrowIfNull(panels);
        var set = new TemplateSet();
        var pending = new List<(string Where, PanelLine Line, string Label)>();

        foreach (var p in panels)
        {
            // The reader's own search range, so panels at any scale it reads (the Argo at FOV 85: 1.38) can be harvested.
            var layouts = PanelLocator.Find(PanelLocator.Analyse(p.Frame),
                TemplatePanelReader.SearchMinScale * TemplatePanelReader.ReferenceCapHeight,
                TemplatePanelReader.SearchMaxScale * TemplatePanelReader.ReferenceCapHeight);
            if (layouts.Count != 1)
            {
                log?.Add($"{p.Name}: {layouts.Count} panels found, expected one; skipped");
                continue;
            }
            var lines = new[] { layouts[0].Header }.Concat(layouts[0].Lines).ToList();
            for (var k = 0; k < Math.Min(lines.Count, p.Labels.Count); k++)
            {
                var label = p.Labels[k].Trim();
                if (label is "-" or "") continue;
                var where = $"{p.Name} line {k + 1} \"{label}\"";
                if (PanelText.PairOneToOne(lines[k], label, lenient) is { } pairs)
                {
                    foreach (var (ch, piece) in pairs)
                        Add(set, ch, piece.Cell);
                    log?.Add($"{where}: paired one to one");
                }
                else
                {
                    pending.Add((where, lines[k], label));
                }
            }
            if (p.Labels.Count > lines.Count)
                log?.Add($"{p.Name}: {p.Labels.Count} labels but only {lines.Count} lines found");
        }

        bool progress;
        do
        {
            progress = false;
            var reader = new PanelText(set, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var (where, line, label) = pending[i];
                if (reader.Align(line, label, MinAlignScore) is not { } units) continue;
                foreach (var (ch, pixels, _) in units)
                    Add(set, ch, PanelLocator.CellOf(line, pixels));
                log?.Add($"{where}: aligned to the label by template (weakest unit {units.Min(u => u.Score):0.000})");
                pending.RemoveAt(i);
                progress = true;
            }
        }
        while (progress && pending.Count > 0);

        if (log is not null)
        {
            var reader = new PanelText(set, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);
            foreach (var (where, line, _) in pending)
                log.Add($"{where}: NOT paired ({line.Glyphs.Count} pieces; reads \"{reader.Read(line).Spaced}\")");
        }

        if (new PanelMatcher(set).MaxClash() is { } clash)
        {
            var text = $"highest score between different characters: {set.Templates[clash.A].Name} #{clash.A} ~ {set.Templates[clash.B].Name} #{clash.B} {clash.Score:0.000} (limit {MaxCrossScore:0.00})";
            log?.Add(text);
            if (clash.Score >= MaxCrossScore)
                throw new PanelHarvestException($"harvest refused: {text}: a mislabelled sample, or two characters this font draws alike", set, clash.A, clash.B, clash.Score);
        }
        return set;
    }

    private static void Add(TemplateSet set, char ch, bool[,] cell)
    {
        var name = ch.ToString();
        var probe = PanelMatcher.Normalize(cell);
        if (set.Templates.Any(t => t.Name == name && PanelMatcher.Similarity(probe, PanelMatcher.Normalize(t.Pixels)) >= DuplicateScore)) return;
        set.Add(new GlyphTemplate(name, cell));
    }

    /// <summary>Reads a labels file: one line per located panel line, header first; '#' starts a comment line.</summary>
    public static IReadOnlyList<string> LoadLabels(string path) =>
        File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith('#')).ToList();
}

/// <summary>A harvest refused by the mislabel guard; <see cref="Set"/> holds the templates as harvested, for inspection only.</summary>
public sealed class PanelHarvestException(string message, TemplateSet set, int a, int b, double score) : InvalidOperationException(message)
{
    public TemplateSet Set { get; } = set;
    public int A { get; } = a;
    public int B { get; } = b;
    public double Score { get; } = score;
}
