using System.Globalization;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Templates;

namespace Mining.Reader.Panel.Shape;

/// <summary>One field of a panel as the shape reader saw it: where it looked, what it read and what came of it.</summary>
public sealed record PanelFieldTrace(string Name, PixelRect Box, string Read, string? Value, string? Why);

/// <summary>What each stage of the last shape-reader look found (for the harness and the app's health line).</summary>
public sealed class PanelStageTrace
{
    /// <summary>Stage 9: the best column of every shape, best first.</summary>
    public IReadOnlyList<LabelColumn> Columns { get; internal set; } = [];

    /// <summary>The column read (its letter names the seat and layout), or null.</summary>
    public LabelColumn? Column { get; internal set; }

    public PanelShapeLayout? Layout { get; internal set; }

    /// <summary>Below the column's bar, read on trial (a panel only if its figures read).</summary>
    public bool Trial { get; internal set; }

    /// <summary>Stage 10: the size was pinned by fixed words further down (else the column's own size stands).</summary>
    public bool Pinned { get; internal set; }

    /// <summary>The column's own size, before any pin.</summary>
    public double SearchedScale { get; internal set; }

    /// <summary>What the pin found (word scores, the three size estimates), or null when not tried.</summary>
    public string? PinNote { get; internal set; }

    /// <summary>Stage 11 onwards: each field, in reading order.</summary>
    public List<PanelFieldTrace> Fields { get; } = [];

    /// <summary>Why the look gave no panel or an unclear one; null when it read in full.</summary>
    public string? Reject { get; internal set; }
}

/// <summary>
/// The scan-panel reader, stage by stage:
/// <list type="bullet">
/// <item>Stage 9: the panel is found by its label column, matched as one picture per seat (<see cref="LabelColumnFinder"/>);
/// the best shape names the seat and layout. Under its bar by at most <see cref="PanelLayouts.Trial"/> it is read on
/// trial: a panel only when mass, resistance and instability all read.</item>
/// <item>Stage 11: every field stands at a fixed place from the labels' anchor, in size-1 units times the column's scale
/// (<see cref="PanelShapeLayout"/>, from panel-layouts.json): figures at the value column, a row pitch apart, sheared
/// per row; the volume right-aligned at its place; the rock list in its region. Nothing is derived from header letters,
/// and nothing between the rows (the IMPOSSIBLE bar) moves a field.</item>
/// <item>Each field's glyphs are read with the harvested panel templates (<see cref="PanelText"/>), every glyph
/// confident and of the field's format, or the panel is Unclear (no SCU, no rows), as before.</item>
/// </list>
/// Frames come normalised to the 2160 px reference (wrap it in <see cref="Frames.ScaleAwarePanelReader"/>).
/// </summary>
public sealed class ShapePanelReader : Frames.ISourceScaleAwarePanelReader, IPacedPanelReader
{
    private double _sourceFactor = 1;

    private readonly TemplatePanelReader _text;
    private readonly LabelColumnFinder _finder;
    private readonly PanelLayouts _layouts;
    private readonly IReadOnlyDictionary<string, NumeralShapes> _numerals;
    private readonly IPanelTextSource? _lineReader;
    private readonly IReadOnlyDictionary<(char Layout, char Word), LabelColumnShape> _words;
    private readonly IReadOnlyList<LabelColumnShape> _columns;
    private readonly Func<IReadOnlySet<char>?>? _preferredSeats;
    private readonly LineModelPanelText? _lineText;
    private readonly VolumeMemory _volumeMemory = new();
    private readonly IReadOnlyDictionary<string, string> _vocabulary;

    public ShapePanelReader(TemplateSet chars, IReadOnlyList<LabelColumnShape> columns, IReadOnlyDictionary<string, NumeralShapes> numerals,
        ReaderHealth? health = null, OreCatalog? catalog = null, PanelLayouts? layouts = null, IPanelTextSource? lineReader = null,
        IReadOnlyDictionary<(char Layout, char Word), LabelColumnShape>? words = null, Func<IReadOnlySet<char>?>? preferredSeats = null,
        LineModelPanelText? lineText = null)
    {
        _preferredSeats = preferredSeats;
        _lineText = lineText;
        _vocabulary = PanelNames.Vocabulary(catalog ?? OreCatalog.Default);
        _words = words ?? new Dictionary<(char, char), LabelColumnShape>();
        _columns = columns;
        ArgumentNullException.ThrowIfNull(numerals);
        _lineReader = lineReader;
        _numerals = numerals;
        ArgumentNullException.ThrowIfNull(chars);
        ArgumentNullException.ThrowIfNull(columns);
        _layouts = layouts ?? PanelLayouts.Default;
        _text = new TemplatePanelReader(chars, health, catalog);
        _finder = new LabelColumnFinder(columns, _layouts);
        if (_finder.Shapes.Count == 0) health?.RecordWarning("no label-column shapes (models\\panel-columns): the scan panel is not read");
    }

    /// <summary>The seats this reader can find (the letters of its label-column shapes).</summary>
    public string Seats => string.Concat(_finder.Shapes.Select(s => s.Letter));

    public PanelStageTrace LastStages { get; private set; } = new();

    private LabelColumn? _last;
    private int _pass;
    private LabelColumn? _spot;
    private TimeSpan? _lastSearch;
    private int _glanceQuiet;

    /// <summary>
    /// With no panel on the last look, how long a full search rests before the next (the reference waits a second and a
    /// half: a search with nothing on screen costs far more than the glance between). Null (the default, and the harness)
    /// searches on every look.
    /// </summary>
    public TimeSpan? SearchRest { get; init; }

    /// <summary>Whether a look may rest (the pipeline says no while a panel is up: then every look is a full one).</summary>
    public bool MayRest { get; set; } = true;

    /// <summary>The last look rested between searches: it looked at nothing, or only glanced and found nothing.</summary>
    public bool LastLookRested { get; private set; }

    /// <summary>The time now, for <see cref="SearchRest"/> (a monotonic clock by default).</summary>
    public Func<TimeSpan> Clock { get; init; } = () => TimeSpan.FromTicks(System.Diagnostics.Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / System.Diagnostics.Stopwatch.Frequency);

    /// <summary>A glance under the column's full bar by up to this still calls the full look at once (the reference's try at the spot).</summary>
    public const double GlanceUnder = 0.20;

    /// <summary>Forget the last column and the spot (the next look searches afresh): for frames that do not follow one another.</summary>
    public void Forget()
    {
        _last = null;
        _pass = 0;
        _spot = null;
        _lastSearch = null;
        _glanceQuiet = 0;
        _list = null;
    }

    public PanelReading? Read(Frame f) => Read(f, 1);

    /// <param name="sourceFactor">How much the frame was enlarged to reach the reference height (1 for a 4K frame).</param>
    public PanelReading? Read(Frame f, double sourceFactor)
    {
        ArgumentNullException.ThrowIfNull(f);
        _sourceFactor = sourceFactor;
        var reading = ReadLook(f);
        _last = reading is null ? null : LastStages.Columns.FirstOrDefault();
        if (_last is not null)
        {
            _spot = _last;
            _glanceQuiet = 0;
        }
        return reading;
    }

    private PanelReading? ReadLook(Frame f)
    {
        var trace = new PanelStageTrace();
        LastStages = trace;

        // The reference's look schedule: with no panel on the last look and a full search less than SearchRest ago, only the
        // place the last panel stood is looked at, for its column at its size (a few milliseconds). When the column is
        // there the full look comes now, about that place; when that reads nothing the glance rests for three looks, so
        // cockpit furniture that looks like a column there costs no more than the plain wait.
        var now = Clock();
        LastLookRested = false;
        var resting = MayRest && _last is null && SearchRest is { } rest && _lastSearch is { } searched && now - searched < rest;
        if (resting)
        {
            if (_glanceQuiet > 0 || _spot is not { } spot)
            {
                if (_glanceQuiet > 0) _glanceQuiet--;
                trace.Reject = "resting between searches";
                LastLookRested = true;
                return null;
            }
            LabelColumn? seen;
            using (StageClock.Time("glance at the spot"))
                seen = _finder.Glance(f, spot, _layouts.ByLetter[spot.Letter].Bar - GlanceUnder);
            if (seen is null)
            {
                trace.Reject = "resting between searches (nothing at the last panel's place)";
                LastLookRested = true;
                return null;
            }
            _glanceQuiet = 3;
            _last = spot; // the full look below starts about the spot
        }
        _lastSearch = now;

        // Stage 9: the label column names the seat. A glance at the last column first; else the look's window (about the
        // last column, the whole frame every twelfth pass, else the HUD band), and the band when the window held none.
        _pass++;
        bool Clears(IReadOnlyList<LabelColumn> cs) => cs.Count > 0 && cs[0].Score >= _layouts.ByLetter[cs[0].Letter].Bar - _layouts.Trial;
        var preferred = _preferredSeats?.Invoke();
        LabelColumn? glanced = null;
        if (_last is { } last)
            using (StageClock.Time("glance"))
                glanced = _finder.Glance(f, last);
        if (glanced is not null) trace.Columns = [glanced];
        else
        {
            using var searchClock = StageClock.Time("column search");
            var window = LabelColumnFinder.WindowFor(f.Width, f.Height, _last, _pass);
            trace.Columns = _finder.Search(f, preferred, window);
            if (!Clears(trace.Columns) && window != LabelColumnFinder.HudBand(f.Width, f.Height) && window != (0, 0, f.Width, f.Height))
                trace.Columns = _finder.Search(f, preferred);
        }
        if (trace.Columns.Count == 0)
        {
            trace.Reject = "no label-column shapes";
            return null;
        }
        var column = trace.Columns[0];
        var layout = _layouts.ByLetter[column.Letter];
        if (column.Score < layout.Bar - _layouts.Trial)
        {
            trace.Reject = $"no panel: best column {column.Letter} {column.Score:0.00} under {layout.Bar - _layouts.Trial:0.00}";
            return null;
        }
        trace.Layout = layout;
        trace.Trial = column.Score < layout.Bar;

        // Stage 10: the size pinned by COMP. / COMPOSITION and SCU where they can be seen; else the column's own stands.
        if (_words.TryGetValue((layout.Letter, 'U'), out var scuWord) && _columns.FirstOrDefault(c => c.Letter == layout.Letter) is { } shape)
        {
            var s0 = column.Scale;
            var ox = (int)Math.Round(column.X - 40 * s0);
            var oy = (int)Math.Round(column.Y - 20 * s0);
            var (pw, ph) = ((int)Math.Round(300 * s0), (int)Math.Round(180 * s0));
            var planes = new Dictionary<PanelInk, GreyPlane>();
            GreyPlane Plane(PanelInk which) => planes.TryGetValue(which, out var p) ? p : planes[which] = GreyPlane.FromFrame(f, which, ox, oy, pw, ph);
            using var pinClock = StageClock.Time("pin");
            var pin = PinWords.Pin(column, shape, layout, _layouts.Inset, _words.GetValueOrDefault((layout.Letter, 'C')), scuWord, Plane, ox, oy);
            trace.PinNote = pin.Note;
            trace.Pinned = pin.Pinned;
            trace.SearchedScale = column.Scale;
            if (pin.Pinned) column = column with { X = pin.X, Y = pin.Y, Scale = pin.Scale };
        }
        trace.Column = column;
        return LineSeats.Contains(layout.Letter) ? ReadByLine(f, column, layout, trace) : ReadAt(f, column, layout, trace);
    }

    /// <summary>Seats whose figures and rows the line model reads (the reference method for the Gatac Hyun).</summary>
    public const string LineSeats = "A";

    private PanelReading? ReadByLine(Frame f, LabelColumn column, PanelShapeLayout layout, PanelStageTrace trace)
    {
        if (_lineText is null)
        {
            trace.Reject = $"seat {layout.Letter} is read by the line model, and none is loaded (models\\textline)";
            return null;
        }
        var lineClock = StageClock.Time("line rows (A)");
        var r = LineRows.Read(f, column, layout, _lineText, _vocabulary);
        lineClock.Dispose();
        if (r is not null) trace.Fields.AddRange(r.Lines);
        if (r is null)
        {
            trace.Reject = "no text lines at the column's places";
            return null;
        }
        // The reference's count: the ore (here its first rock row) and the three figures; under three it is no panel, and
        // on trial all three figures must read.
        var told = r.FiguresRead + (r.Rows.Count > 0 ? 1 : 0);
        if (told < 3 || (trace.Trial && r.FiguresRead < 3))
        {
            trace.Reject = $"{r.FiguresRead} of 3 figures and {(r.Rows.Count > 0 ? "an" : "no")} ore read{(trace.Trial ? " on trial" : "")}";
            return null;
        }
        return new PanelReading(r.Bounds, r.Mass, r.Resistance, r.Instability, r.Badge, r.BadgeBounds, r.Scu, r.Rows, 1.0) { Anchored = true, Seat = layout.Letter, LabelScale = column.Scale, Pinned = trace.Pinned };
    }

    private PanelReading? ReadAt(Frame f, LabelColumn column, PanelShapeLayout layout, PanelStageTrace trace)
    {
        var s = column.Scale;
        var (ax, ay) = (column.X, column.Y);
        var font = layout.Font;
        int Px(double units) => (int)Math.Round(units * s);

        // The panel's area (from 40 units left of the labels and 60 above, 300 x 380 units), its ink analysed once.
        var cx = Math.Max(0, (int)Math.Round(ax - 40 * s));
        var cy = Math.Max(0, (int)Math.Round(ay - 60 * s));
        var cw = Math.Min(f.Width, (int)Math.Round(ax + 280 * s)) - cx;
        var ch = Math.Min(f.Height, (int)Math.Round(ay + 330 * s)) - cy;
        var analyseClock = StageClock.Time("analyse panel area");
        var analysis = PanelLocator.Analyse(Crop(f, cx, cy, cw, ch));
        analyseClock.Dispose();
        var capHeight = Math.Max(4, Px(font.DigitH));
        var text = new PanelText(_text.Matcher, TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);

        // A field's box in frame pixels (units from the anchor), and its lines.
        PixelRect Box(double left, double top, double right, double bottom) =>
            new((int)Math.Round(ax + left * s), (int)Math.Round(ay + top * s),
                Math.Max(1, (int)Math.Round((right - left) * s)), Math.Max(1, (int)Math.Round((bottom - top) * s)));
        bool OffFrame(PixelRect b) => b.X < 0 || b.Y < 0 || b.X + b.Width > f.Width || b.Y + b.Height > f.Height;

        // Stage 11: the three figures at the value column, a pitch apart, sheared per row; the volume right-aligned at its
        // place. Stage 12: each read by the font's numeral shapes at its advances (ShapeRowReader). Stage 13: the
        // figures need not be in the labels' ink (the MOLE writes orange labels, white mass, green or red resistance):
        // each is read in every ink that could carry it and the clearest reading kept.
        var numerals = _numerals.Values.FirstOrDefault(n => PanelLayoutsFont(n.Font) == font);
        var inks = new Dictionary<PanelInk, GreyPlane>();
        GreyPlane Ink(PanelInk which) =>
            inks.TryGetValue(which, out var p) ? p : inks[which] = GreyPlane.FromFrame(f, which, cx, cy, cw, ch);
        var rowReader = numerals is null ? null : new ShapeRowReader(numerals, font, s, NumeralShapes.SoftnessFor(_sourceFactor));
        string[] names = ["mass", "resistance", "instability", "volume"];
        var rowsRead = new ShapeRow?[4];

        ShapeRow? Best(double left, double bottom, FigureFormat format, IEnumerable<PanelInk> order, bool byMean)
        {
            ShapeRow? best = null;
            foreach (var ink in order)
            {
                var r = rowReader!.Read(Ink(ink), left - cx, bottom - cy, format, ink);
                if (Environment.GetEnvironmentVariable("SHAPE_INKS") is not null) Console.WriteLine($"    {format} ink {ink}: '{r.Text}' [{r.Trace}] ended {r.Ended} placed {r.Placed}");
                if (best is null) { best = r; continue; }
                if (!r.Placed) continue;
                if (!best.Placed || (byMean ? r.Mean > best.Mean : r.Worst + r.Lead > best.Worst + best.Lead)) best = r;
            }
            return best;
        }

        PanelInk[] figureInks = [layout.Ink, PanelInk.Darkest, PanelInk.Whiteness, PanelInk.Brightest, PanelInk.Red, PanelInk.Green];
        var figuresClock = StageClock.Time("figures (3 rows)");
        for (var r = 0; r < 3 && rowReader is not null; r++)
        {
            var (x, bottom) = layout.Figure(r);
            var left = ax + x * s;
            var bot = ay + bottom * s;
            var box = Box(x - 10, bottom - font.DigitH - font.Above - 2, x + font.Advance * 9 + 24, bottom + 2);
            if (OffFrame(box))
            {
                trace.Fields.Add(new PanelFieldTrace(names[r], box, "", null, "off the frame"));
                continue;
            }
            rowsRead[r] = r switch
            {
                // a resistance may be white, green or red: every channel that could carry it, the best-matched kept
                1 => Best(left, bot, FigureFormat.Percent, [PanelInk.Darkest, PanelInk.Brightest, PanelInk.Green, PanelInk.Red], byMean: true),
                // dark on bright only for the instability, which can be red
                2 => Best(left, bot, FigureFormat.TwoPlaces, [.. figureInks, PanelInk.Inverted], byMean: false),
                _ => Best(left, bot, FigureFormat.Whole, figureInks, byMean: false),
            };
        }

        // The volume: right-aligned against SCU, so tried from the longest it can be down. Started a numeral too far
        // right, 21.30 reads as a good 1.30; too far left, the first cell is empty and the reading fails. A shorter
        // reading stands only when nothing bright stands before it.
        figuresClock.Dispose();
        var volumeClock = StageClock.Time("volume");
        var volumeBox = default(PixelRect);
        if (layout.Volume is { } volume && rowReader is not null)
        {
            volumeBox = Box(volume.X - font.Advance * 4 - font.StopAdvance - 6, volume.Y - font.DigitH - font.Above - 2, volume.X + 6, volume.Y + 2);
            if (!OffFrame(volumeBox))
                for (var whole = 3; whole >= 1; whole--)
                {
                    var firstCentre = volume.X - font.Advance - font.StopAdvance - font.Advance * (whole - 1);
                    var left = ax + (firstCentre - font.FirstCentre) * s;
                    var bot = ay + volume.Y * s;
                    var v = Best(left, bot, FigureFormat.TwoPlaces, [PanelInk.Darkest, PanelInk.Whiteness, PanelInk.Brightest], byMean: false);
                    if (v is null || !v.Placed || v.Text.IndexOf('.') != whole) continue;
                    if (whole < 3)
                    {
                        var plane = Ink(v.Ink);
                        var bx = (int)Math.Round(ax + (firstCentre - font.Advance - 4.5) * s) - cx;
                        var by = (int)Math.Round(bot - font.DigitH * s) - cy;
                        if (Lift(plane, bx, by, (int)Math.Round(9 * s), (int)Math.Round(font.DigitH * s), v.Ground) >= v.Lift * 0.55f)
                        {
                            rowsRead[3] = v;
                            rowsRead[3]!.Ended = "something stands before it";
                            break;
                        }
                    }
                    rowsRead[3] = v;
                    break;
                }
        }

        volumeClock.Dispose();

        double? Figure(int r, FigureFormat format)
        {
            var row = rowsRead[r];
            var box = r < 3 ? Box(layout.Figure(r).X - 10, layout.Figure(r).Bottom - font.DigitH - font.Above - 2, layout.Figure(r).X + font.Advance * 9 + 24, layout.Figure(r).Bottom + 2) : volumeBox;
            if (rowReader is null)
            {
                trace.Fields.Add(new PanelFieldTrace(names[r], box, "", null, "no numeral shapes for this font (models/panel-numerals)"));
                return null;
            }
            if (row is null)
            {
                if (trace.Fields.All(t => t.Name != names[r])) trace.Fields.Add(new PanelFieldTrace(names[r], box, "", null, "not placed"));
                return null;
            }
            var why = row.Ended == "something stands before it" ? row.Ended
                : !row.Placed ? $"not placed ({(row.Ended.Length > 0 ? row.Ended : row.Worst < ShapeRowReader.LeastPlaced ? $"worst glyph {row.Worst:0.00}" : "format")})"
                : !row.Read ? $"not sure (lead {row.Lead:0.000})" : null;
            var value = why is null ? row.Value(format) : null;
            trace.Fields.Add(new PanelFieldTrace(names[r], box, $"{row.Text} [{row.Trace}] ink {row.Ink}", value?.ToString(CultureInfo.InvariantCulture), why));
            return value;
        }

        var mass = Figure(0, FigureFormat.Whole);
        // White numerals over a pale sky part from the ground too little for the shapes to place: the line model reads the box.
        if (mass is null && _lineText is not null && rowReader is not null && rowsRead[0] is not { Placed: true })
        {
            var massBox = Box(layout.Figure(0).X - 10, layout.Figure(0).Bottom - font.DigitH - font.Above - 2, layout.Figure(0).X + font.Advance * 9 + 24, layout.Figure(0).Bottom + 2);
            if (!OffFrame(massBox))
            {
                using var massClock = StageClock.Time("mass (line model)");
                var said = _lineText.Read(f, [new PanelOcrItem(massBox)]);
                if (RowAgreement.WholeFigure(said.Count > 0 ? said[0] : null) is { } lineMassText)
                {
                    rowsRead[0] = LineFigure(lineMassText);
                    mass = double.Parse(lineMassText, CultureInfo.InvariantCulture);
                    trace.Fields.Add(new PanelFieldTrace("mass line", massBox, said[0], lineMassText, "the line model's reading"));
                }
            }
        }
        var resistance = Figure(1, FigureFormat.Percent);
        var instability = Figure(2, FigureFormat.TwoPlaces);
        var scu = layout.Volume is null ? null : Figure(3, FigureFormat.TwoPlaces);

        // The numeral shapes know no unit: a rock under one SCU prints "512.75m SCU", and the m moves the digits left of
        // where they look. The line model reads the whole line, so it fills a volume the shapes missed and settles the m.
        if (layout.Volume is { } lineVolume && _lineText is not null && mass is { } lineMass)
        {
            var volumeLineBox = Box(lineVolume.X - font.Advance * 7.5, lineVolume.Y - font.DigitH - font.Above - 2, lineVolume.X + font.Advance * 2, lineVolume.Y + 2);
            if (!OffFrame(volumeLineBox))
            {
                using var lineClock = StageClock.Time("volume line (line model)");
                var said = _lineText.Read(f, [new PanelOcrItem(volumeLineBox)]);
                var lineRead = VolumeLine.In(said.Count > 0 ? said[0] : null);
                var chosen = VolumeLine.Choose(scu, lineRead, lineMass);
                trace.Fields.Add(new PanelFieldTrace("volume line", volumeLineBox, said.Count > 0 ? said[0] : "", chosen?.ToString(CultureInfo.InvariantCulture),
                    chosen == scu ? null : "the line model's reading"));
                scu = chosen;
            }
        }

        var list = _layouts.RockList;
        var listBox = Box(list.Left, list.Top, list.Right, list.Bottom);

        // The badge and the rock list as last read, when this look shows them unchanged (the reference's rule for the ore's
        // line: kept small and grey, it stands while it looks the same, and every eighth look reads it afresh): the same
        // seat and size, the same mass and volume read this look, and the part of the panel from under the instability to
        // the list's foot within ListSameness of the last read's thumbnail. Their places move with the labels.
        var badgeTop = layout.FirstBottom + 2 * layout.Pitch + 3;
        float[]? listKey = null;
        var kept = (ListMemory?)null;
        using (StageClock.Time("rock list thumbnail"))
        {
            var keyBox = Box(list.Left, badgeTop, list.Right, list.Bottom);
            if (!OffFrame(keyBox))
                listKey = GreyPlane.FromFrame(f, PanelInk.Inverted, keyBox.X, keyBox.Y, keyBox.Width, keyBox.Height).Sized(ListKeyWidth, ListKeyHeight).Data;
        }
        if (_list is { } m && listKey is not null && m.Seat == layout.Letter && Math.Abs(s / m.Scale - 1) < 0.02 && m.Reused < ListReuseLooks
            && m.Mass == mass && m.Scu == scu && MeanDifference(m.Key, listKey) < ListSameness)
            kept = m;
        var (dx, dy) = kept is null ? (0, 0) : ((int)Math.Round(ax - kept.X), (int)Math.Round(ay - kept.Y));
        static PixelRect Moved(PixelRect r, int dx, int dy) => r with { X = r.X + dx, Y = r.Y + dy };

        // Badge, by colour, between the instability row and the composition line (the IMPOSSIBLE bar stands there).
        var badgeClock = StageClock.Time("badge");
        var (badge, badgeBounds) = kept is not null ? (kept.Badge, Moved(kept.BadgeBounds, dx, dy))
            : BadgeReader.Read(f, Math.Max(0, (int)Math.Round(ax - 6 * s)), Math.Min(f.Width - 1, (int)Math.Round(ax + 236 * s)),
                (int)Math.Round(ay + badgeTop * s), (int)Math.Round(ay + 112 * s), capHeight);
        trace.Fields.Add(new PanelFieldTrace("badge", badgeBounds, badge.ToString(), badge.ToString(), kept is null ? null : "as the last look (unchanged)"));
        badgeClock.Dispose();

        var bounds = Box(-6, -32, 245, 305);
        var min = rowsRead.OfType<ShapeRow>().Where(x => x.Worst > -2).Select(x => (double)x.Worst).DefaultIfEmpty(0).Min();
        // Mass, resistance and instability as this look saw them, for settling over looks; null when one was not seen.
        IReadOnlyList<PanelFigureLook>? Looks() => rowsRead.Take(3).All(x => x is not null)
            ? rowsRead.Take(3).Select(x => new PanelFigureLook(x!.Text, x.Likeness.Select(a => a.ToArray()).ToList(), x.Placed)).ToList()
            : null;
        PanelReading? Unclear(string why)
        {
            trace.Reject = why;
            // On trial, a column whose figures do not read is no panel at all.
            if (trace.Trial) return null;
            return new PanelReading(bounds, null, resistance, instability, badge, badgeBounds, null, [], min) { Anchored = true, Seat = layout.Letter, LabelScale = s, Pinned = trace.Pinned, Figures = Looks() };
        }

        if (trace.Trial && (mass is null || resistance is null || instability is null))
            return Unclear($"column {column.Letter} {column.Score:0.00} under its bar {layout.Bar:0.00} and its figures do not all read");
        if (_text.MissingCharacters.Count > 0) return Unclear(_text.IncompleteWarning!);
        if (mass is not { } massKg) return Unclear("mass does not read");
        // A look that cannot read the volume (the targeted ore's label and distance drawn over it) takes the one read earlier
        // for the same rock; a look that reads it keeps it for the next.
        var clockNow = Clock();
        if (scu is null && _volumeMemory.Recall(mass, resistance, instability, clockNow) is { } remembered)
        {
            scu = remembered;
            trace.Fields.Add(new PanelFieldTrace("volume memory", volumeBox, "", remembered.ToString(CultureInfo.InvariantCulture), "the volume read earlier for this rock"));
        }
        _volumeMemory.Remember(mass, resistance, instability, scu, clockNow);
        if (scu is not { } totalScu) return Unclear("volume does not read");
        if (!PanelValidator.MassFitsScu(massKg, totalScu))
            return Unclear($"mass {massKg:0} kg does not fit {totalScu:0.00} SCU: a misread");

        if (kept is not null)
        {
            kept.Reused++;
            trace.Fields.Add(new PanelFieldTrace("rock list", listBox, $"{kept.Rows.Count} rows", null, "as the last look (unchanged)"));
            return new PanelReading(bounds, massKg, resistance, instability, badge, badgeBounds, totalScu,
                kept.Rows.Select(r => r with { Bounds = Moved(r.Bounds, dx, dy) }).ToList(), Math.Min(min, kept.Least))
            { Anchored = true, Seat = layout.Letter, LabelScale = s, Pinned = trace.Pinned, Figures = Looks() };
        }
        _list = null;

        var rows = new List<CompositionRow>();
        var listLeast = double.MaxValue; // the list's weakest glyph, kept with it for the looks that reuse it
        // The rock list: each line's share (a two-place per cent) and quality (a whole number) by the numeral shapes in
        // the row's ink (orange on the MOLE), the name between them by the line reader where there is one (a
        // text-line reader reads names best), else by the template letters, snapped to the closed list of
        // names (stage 18) only when one name is clearly nearest.
        PanelInk[] rowInks = [PanelInk.RedOverBlue, PanelInk.Darkest, PanelInk.Brightest, PanelInk.Red];
        var listClock = StageClock.Time("rock list rows (shapes, letters)");
        var parts = new List<(PixelRect Line, ShapeRow Share, ShapeRow Quality, PixelRect Name, string Letters)>();
        var rowLift = RowInkBar(f, listBox);
        var bands = RowBands(f, listBox, font.DigitH * s, rowLift);
        // The qualities are right-aligned, so every row ends at the same column: glare or a lit rock behind one row's right side
        // reads as text and must not push that row's end out (the quality would be cut in the wrong place and never placed).
        var sharedRight = SharedRightEdge(bands.Select(b => InkSpan(f, listBox.X, listBox.X + listBox.Width, b.Top, b.Bottom, rowLift).Right).ToList(),
            (int)Math.Round(0.4 * font.Advance * s));
        foreach (var (top, bottomRow) in bands)
        {
            var n = parts.Count + 1;
            // the line's ink from left to right: the share starts it, the quality ends it
            var (inkLeft, inkRight) = InkSpan(f, listBox.X, listBox.X + listBox.Width, top, bottomRow, rowLift);
            inkRight = Math.Min(inkRight, sharedRight);
            var lineBox = new PixelRect(inkLeft, top, Math.Max(1, inkRight - inkLeft + 1), bottomRow - top + 1);
            var bottom = bottomRow - 1.0;
            var share = Best(inkLeft - 0.75 * s, bottom, FigureFormat.PercentTwoPlaces, rowInks, byMean: false)!;
            // the quality is right-aligned: tried from the longest it can be down, a shorter reading only when nothing
            // bright stands before it
            ShapeRow? quality = null;
            var lastCentre = inkRight + 1 - font.Advance / 2 * s + 0.3 * s;
            for (var digits = 4; digits >= 1 && quality is null; digits--)
            {
                var left = lastCentre - font.Advance * (digits - 1) * s - font.FirstCentre * s;
                var q = Best(left, bottom, FigureFormat.Whole, rowInks, byMean: false)!;
                // a quality is 0 to 1000: four numerals are 1000 or the name's last glyph read as a numeral
                if (!q.Placed || q.Text.Length != digits || q.Value(FigureFormat.Whole) > 1000) continue;
                quality = q;
            }
            quality ??= Best(lastCentre - font.FirstCentre * s, bottom, FigureFormat.Whole, rowInks, byMean: false)!;
            var shareEnd = share.Placed ? cx + share.Box.X + share.Box.W : inkLeft + (int)Math.Round(45 * s);
            var qualityStart = quality.Placed ? cx + quality.Box.X : inkRight - (int)Math.Round(10 * s);
            var nameBox = new PixelRect(shareEnd, top, Math.Max(1, qualityStart - shareEnd), bottomRow - top + 1);
            var letters = "";
            if (nameBox.Width > 4)
            {
                var pad = (int)Math.Round(3 * s);
                var lines = PanelLocator.LinesIn(analysis, new PixelRect(nameBox.X - cx, nameBox.Y - cy - pad, nameBox.Width, nameBox.Height + 2 * pad), capHeight);
                letters = string.Concat(lines.Select(text.Read).SelectMany(l => l.Chars).Select(c => c.Char));
            }
            parts.Add((lineBox, share, quality, nameBox, letters));
        }
        // Names by the line model when it is loaded (the reference method), else by the other line reader if one was given.
        listClock.Dispose();
        IPanelTextSource? namer = _lineText is not null ? _lineText : _lineReader is { Available: true } ? _lineReader : null;
        var namesClock = StageClock.Time("rock list names (line model)");
        var spoken = namer is not null && parts.Count > 0
            ? namer.Read(f, parts.Select(x => new PanelOcrItem(x.Name)).ToList())
            : [];
        namesClock.Dispose();
        // Each whole line by the line model as well: where it and the numeral shapes differ, the two are settled figure by figure.
        var linesClock = StageClock.Time("rock list lines (line model)");
        var lineReads = _lineText is not null && parts.Count > 0 ? _lineText.Read(f, parts.Select(x => new PanelOcrItem(x.Line)).ToList()) : [];
        linesClock.Dispose();
        var shareChoices = new List<(string? Shape, string? Line, string Chosen)>();
        var settledShares = new List<ShapeRow>();
        for (var i = 0; i < parts.Count; i++)
        {
            var (lineBox, share, quality, nameBox, letters) = parts[i];
            var n = i + 1;
            var (shapeShare, shapeQuality) = (share, quality);
            var (lineShare, lineQuality) = i < lineReads.Count ? RowAgreement.Split(lineReads[i]) : (null, null);
            if (i < lineReads.Count)
            {
                share = Settled(share, RowAgreement.Pick(share.Placed ? share.Text : null, share.Read, lineShare, FigureFormat.PercentTwoPlaces));
                quality = Settled(quality, RowAgreement.Pick(quality.Placed ? quality.Text : null, quality.Read, lineQuality, FigureFormat.Whole));
            }
            var ocr = i < spoken.Count ? spoken[i] : null;
            var said = string.IsNullOrWhiteSpace(ocr) ? letters : ocr;
            // The read snapped to the nearest printed name; else the edit-distance match with the template letters' help.
            var name = _lineText is not null && !string.IsNullOrWhiteSpace(ocr) ? OreNames.Snap(ocr, _text.NameVocabulary) : null;
            string? nameWhy = null;
            name ??= PanelNames.Match(said, _text.NameVocabulary, out nameWhy, letters, _text.IsTrainedLetter);
            if (name is null && PanelNames.MatchWindow(said, _text.NameVocabulary, out var windowWhy) is { } clipped)
                name = clipped;
            // the name box can take in a stray numeral of the share or quality; the whole line's name has them taken off
            var lineName = i < lineReads.Count && RowAgreement.NamePart(lineReads[i]) is { } part ? OreNames.Snap(part, _text.NameVocabulary) : null;
            name = name is null ? lineName : RowAgreement.Tagged(name, lineName);
            var why = RowProblem(share, quality, name, nameWhy, out var qualityValue);
            var inert = name == InertName;
            var value = why is null ? $"{share.Text} {name} {(inert ? "0" : quality.Text)}" : null;
            trace.Fields.Add(new PanelFieldTrace($"row {n}", lineBox,
                $"{shapeShare.Text} [{shapeShare.Trace}] | {(ocr is null ? "" : $"line reader '{ocr}', ")}letters '{letters}' | {shapeQuality.Text} [{shapeQuality.Trace}]{(i < lineReads.Count ? $" | line '{lineReads[i]}'" : "")}", value, why));
            // the inert line's quality is not read, so its glyphs do not count towards the panel's weakest
            var qualityWorst = inert ? share.Worst : quality.Worst;
            min = Math.Min(min, Math.Min(share.Worst, qualityWorst));
            listLeast = Math.Min(listLeast, Math.Min(share.Worst, qualityWorst));
            if (why is not null) return Unclear($"row {n}: {why}");
            rows.Add(new CompositionRow(share.Value(FigureFormat.PercentTwoPlaces)!.Value, name!, qualityValue, lineBox));
            shareChoices.Add((shapeShare.Placed ? shapeShare.Text : null, lineShare, share.Text));
            settledShares.Add(share);
        }
        if (rows.Count == 0) return Unclear("no composition rows");
        // The shares add to 100: where the two readers' figures differ, the one that makes the list add up is taken when only one does.
        var balanced = lineReads.Count > 0 ? RowAgreement.Balance(shareChoices) : shareChoices.Select(c => c.Chosen).ToList();
        if (!balanced.SequenceEqual(shareChoices.Select(c => c.Chosen)))
        {
            trace.Fields.Add(new PanelFieldTrace("shares", rows[0].Bounds, $"{string.Join(" + ", shareChoices.Select(c => c.Chosen))} is not 100", string.Join(" + ", balanced), null));
            for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Percent = double.Parse(balanced[i].TrimEnd('%'), CultureInfo.InvariantCulture) };
        }
        // A 6 or 8 read as a 0 at a small size shows up as a sum that is off, and is put right when one fix is clear.
        else if (ShareRepair.Repair(settledShares.Select(p => p.Text).ToList(), settledShares.Select(p => (IReadOnlyList<float[]>)p.Likeness).ToList()) is { } sums)
        {
            trace.Fields.Add(new PanelFieldTrace("shares", rows[0].Bounds, $"{string.Join(" + ", rows.Select(r => r.Percent.ToString("0.00", CultureInfo.InvariantCulture)))} is not 100", string.Join(" + ", sums.Select(v => v.ToString("0.00", CultureInfo.InvariantCulture))), null));
            for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Percent = sums[i] };
        }
        // Read twice and still not whole: a 0 both readers saw where a 6, 8 or 9 stands is put right when only one fits;
        // anything else is a misread or a missed line, and is not given out.
        var finalShares = rows.Select(r => r.Percent.ToString("0.00", CultureInfo.InvariantCulture) + "%").ToList();
        if (lineReads.Count > 0 && !RowAgreement.AddsUp(finalShares))
        {
            if (RowAgreement.FillZero(finalShares) is not { } filled)
                return Unclear($"the shares add to {rows.Sum(r => r.Percent).ToString("0.00", CultureInfo.InvariantCulture)}, not 100");
            trace.Fields.Add(new PanelFieldTrace("shares", rows[0].Bounds, $"{string.Join(" + ", finalShares)} is not 100", string.Join(" + ", filled), null));
            for (var i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Percent = double.Parse(filled[i].TrimEnd('%'), CultureInfo.InvariantCulture) };
        }
        if (listKey is not null) _list = new ListMemory(layout.Letter, s, ax, ay, massKg, totalScu, listKey, badge, badgeBounds, rows, listLeast);
        return new PanelReading(bounds, massKg, resistance, instability, badge, badgeBounds, totalScu, rows, min) { Anchored = true, Seat = layout.Letter, LabelScale = s, Pinned = trace.Pinned, Figures = Looks() };
    }

    /// <summary>
    /// A figure the line model read where the shapes placed nothing: sure, each numeral's likeness 1 for its own numeral and 0
    /// for the rest, so the looks are settled over (<c>PanelSteadier</c>) as the shapes' are.
    /// </summary>
    internal static ShapeRow LineFigure(string text)
    {
        var figure = new ShapeRow { Text = text, Placed = true, Read = true, Worst = ShapeRowReader.LeastPlaced, Lead = 1 };
        foreach (var c in text.Where(char.IsAsciiDigit))
        {
            var like = new float[10];
            like[c - '0'] = 1;
            figure.Likeness.Add(like);
        }
        return figure;
    }

    /// <summary>
    /// A figure with the text the two readers settled on (see <see cref="RowAgreement"/>); the shapes' own when unchanged;
    /// not sure when they settled on nothing, however sure the shapes were.
    /// </summary>
    internal static ShapeRow Settled(ShapeRow read, string? text)
    {
        if (read.Read && read.Text == text) return read;
        if (text is null)
        {
            if (!read.Read) return read;
            var unsure = new ShapeRow
            {
                Text = read.Text, Placed = read.Placed, Read = false, Worst = read.Worst, Mean = read.Mean, Lead = 0, Trace = read.Trace,
                Ended = read.Ended, Ground = read.Ground, Lift = read.Lift, Ink = read.Ink, Box = read.Box,
            };
            unsure.Likeness.AddRange(read.Likeness);
            return unsure;
        }
        var settled = new ShapeRow
        {
            Text = text, Placed = true, Read = true, Worst = read.Placed ? read.Worst : ShapeRowReader.LeastPlaced, Mean = read.Mean,
            Lead = read.Lead, Trace = read.Trace, Ended = read.Ended, Ground = read.Ground, Lift = read.Lift, Ink = read.Ink, Box = read.Box,
        };
        // the numerals' likeness still lines up with the text when only numerals changed
        if (read.Placed && read.Text.Length == text.Length) settled.Likeness.AddRange(read.Likeness);
        return settled;
    }

    /// <summary>The badge and rock list as last read in full, with what they were read beside (see the reuse in ReadAt).</summary>
    private sealed record ListMemory(char Seat, double Scale, double X, double Y, double Mass, double Scu, float[] Key, Badge Badge,
        PixelRect BadgeBounds, IReadOnlyList<CompositionRow> Rows, double Least)
    {
        public int Reused { get; set; }
    }

    private ListMemory? _list;

    /// <summary>The thumbnail the badge and list are compared by (about two units a pixel).</summary>
    public const int ListKeyWidth = 128, ListKeyHeight = 112;

    /// <summary>Unchanged: the thumbnails differ by less than this a pixel on average (0 to 255 grey; the reference's bar for its ore line).</summary>
    public const double ListSameness = 6.0;

    /// <summary>After this many looks in a row taken as unchanged, the list is read afresh.</summary>
    public const int ListReuseLooks = 8;

    private static double MeanDifference(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return double.MaxValue;
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }

    /// <summary>A font record by its name in panel-layouts.json.</summary>
    private PanelFont? PanelLayoutsFont(string name) => name switch
    {
        "prospector" => _layouts.ByLetter['Q'].Font,
        "turret" => _layouts.ByLetter['W'].Font,
        "golem" => _layouts.ByLetter['G'].Font,
        "gatac" => _layouts.ByLetter['A'].Font,
        _ => null,
    };

    /// <summary>
    /// Text ink for finding rows: orange lettering (red well over blue) or white lettering (every channel high). A bright
    /// blue or cyan sky is neither: its red stays under its blue, and its darkest channel under the white's.
    /// </summary>
    private static bool IsText(Frame f, int x, int y, int lift)
    {
        var i = (y * f.Width + x) * 4;
        int b = f.Bgra[i], g = f.Bgra[i + 1], r = f.Bgra[i + 2];
        return r - b >= lift || Math.Min(r, Math.Min(g, b)) >= 190;
    }

    /// <summary>How far red must stand over blue for orange lettering: the bar for bright lettering, and the least it is lowered to.</summary>
    internal const int RowInkLift = 80, RowInkFloor = 40;

    /// <summary>
    /// The red-over-blue bar for one rock list: halfway between its ground (the middle value) and its lettering (the 98th
    /// hundredth), at least <see cref="RowInkFloor"/> and at most <see cref="RowInkLift"/> unless the ground is red too. Small lettering enlarged from 1080
    /// lines is dimmer than the usual bar (red over blue about 75 on a ground of 25) and would find no rows.
    /// </summary>
    internal static int RowInkBar(IReadOnlyList<int> redOverBlue)
    {
        if (redOverBlue.Count == 0) return RowInkLift;
        var sorted = redOverBlue.Order().ToArray();
        var ground = sorted[sorted.Length / 2];
        var text = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.98))];
        // over orange sand the ground is itself red over blue, and only a bar above it parts the lettering from the ground
        var cap = ground >= RowInkFloor ? 255 : RowInkLift;
        return Math.Clamp((int)Math.Round(ground + 0.5 * (text - ground)), RowInkFloor, cap);
    }

    private static int RowInkBar(Frame f, PixelRect box)
    {
        var v = new List<int>();
        for (var y = Math.Max(0, box.Y); y < Math.Min(f.Height, box.Y + box.Height); y += 2)
            for (var x = Math.Max(0, box.X); x < Math.Min(f.Width, box.X + box.Width); x += 2)
            {
                var i = (y * f.Width + x) * 4;
                v.Add(f.Bgra[i + 2] - f.Bgra[i]);
            }
        return RowInkBar(v);
    }

    /// <summary>
    /// The text rows inside a box, top to bottom: runs of pixel rows where text ink covers at least a share of the box's
    /// width, kept when their height is a numeral's (0.7-1.6 digit heights). Returns each row's first and last pixel row.
    /// </summary>
    private static List<(int Top, int Bottom)> RowBands(Frame f, PixelRect box, double digitH, int lift)
    {
        var x0 = Math.Max(0, box.X);
        var x1 = Math.Min(f.Width, box.X + box.Width);
        var y0 = Math.Max(0, box.Y);
        var y1 = Math.Min(f.Height, box.Y + box.Height);
        var counts = new int[Math.Max(0, y1 - y0)];
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
                if (IsText(f, x, y, lift)) counts[y - y0]++;
        var need = Math.Max(3, (x1 - x0) / 60);
        var bands = new List<(int, int)>();
        var start = -1;
        for (var i = 0; i <= counts.Length; i++)
        {
            var on = i < counts.Length && counts[i] >= need;
            if (on && start < 0) start = i;
            if (!on && start >= 0)
            {
                var h = i - start;
                if (h >= 0.7 * digitH && h <= 1.6 * digitH) bands.Add((y0 + start, y0 + i - 1));
                start = -1;
            }
        }
        return bands;
    }

    /// <summary>
    /// The column no row's text reaches past: the smallest right end of the rows' ink plus <paramref name="slack"/>, since the rows are
    /// right-aligned and only glare adds to a row's end. With fewer than two rows nothing can tell glare from text: no limit.
    /// </summary>
    /// <summary>The inert line's name as the closed list prints it.</summary>
    internal const string InertName = "INERT MATERIALS";

    /// <summary>
    /// Why a rock-list line cannot be used (null when it can), and its quality. The inert line always shows quality 0, so its
    /// quality is not read: a lone 0 is the hardest figure to place, and failing it refused whole panels. Every other line
    /// needs its share, quality and name.
    /// </summary>
    internal static string? RowProblem(ShapeRow share, ShapeRow quality, string? name, string? nameWhy, out int qualityValue)
    {
        var inert = name == InertName;
        qualityValue = inert ? 0 : quality.Read && quality.Value(FigureFormat.Whole) is { } q ? (int)q : -1;
        return !share.Read ? $"share '{share.Text}' {(share.Placed ? $"not sure (lead {share.Lead:0.000})" : "not placed")}"
            : !inert && !quality.Read ? $"quality '{quality.Text}' {(quality.Placed ? $"not sure (lead {quality.Lead:0.000})" : "not placed")}"
            : name is null ? $"name: {nameWhy}" : null;
    }

    internal static int SharedRightEdge(IReadOnlyList<int> rowRights, int slack) =>
        rowRights.Count < 2 ? int.MaxValue : rowRights.Min() + Math.Max(0, slack);

    /// <summary>The first and last column with text ink in a row band.</summary>
    private static (int Left, int Right) InkSpan(Frame f, int x0, int x1, int top, int bottom, int lift)
    {
        int left = int.MaxValue, right = -1;
        for (var x = Math.Max(0, x0); x < Math.Min(f.Width, x1); x++)
        {
            var count = 0;
            for (var y = top; y <= bottom; y++) if (IsText(f, x, y, lift)) count++;
            if (count < 2) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        return right < 0 ? (x0, x0) : (left, right);
    }

    /// <summary>How much brighter than the ground the brightest tenth of a patch is.</summary>
    private static float Lift(GreyPlane g, int x, int y, int w, int h, float ground)
    {
        var v = new List<float>();
        for (var yy = Math.Max(0, y); yy < Math.Min(g.Height, y + h); yy++)
            for (var xx = Math.Max(0, x); xx < Math.Min(g.Width, x + w); xx++)
                v.Add(g.Data[yy * g.Width + xx]);
        if (v.Count == 0) return 0;
        v.Sort();
        return v[v.Count * 9 / 10] - ground;
    }

    /// <summary>
    /// A value field: the run of number characters that starts it, then the suffix if one is expected; nothing else may
    /// follow within <see cref="TemplatePanelReader.ValueEndStep"/> pitches. Every glyph confident, the run of its format
    /// and spacing.
    /// </summary>
    private static (double? Value, string? Why) Number(PanelLineRead line, System.Text.RegularExpressions.Regex shape, string suffix, TemplatePanelReader.Spacing spacing)
    {
        var chars = line.Chars;
        var run = new List<PanelChar>();
        var i = 0;
        for (; i < chars.Count; i++)
        {
            if (run.Count > 0 && TemplatePanelReader.Left(chars[i]) - TemplatePanelReader.Left(run[^1]) > TemplatePanelReader.ValueEndStep * spacing.Pitch) break;
            if (!"0123456789.%".Contains(chars[i].Char, StringComparison.Ordinal)) break;
            run.Add(chars[i]);
        }
        if (run.Count == 0) return (null, chars.Count == 0 ? "nothing read" : $"no number ('{chars[0].Char}' first)");
        if (run.Any(c => c.IsDoubtful)) return (null, "a doubtful glyph");
        if (suffix.Length > 0)
        {
            var after = string.Concat(chars.Skip(i).Take(suffix.Length).Select(c => c.Char));
            if (after != suffix) return (null, $"no '{suffix}' after the number");
            i += suffix.Length;
        }
        var last = i > 0 ? chars[i - 1] : run[^1];
        if (i < chars.Count && TemplatePanelReader.Left(chars[i]) - TemplatePanelReader.Left(last) <= TemplatePanelReader.ValueEndStep * spacing.Pitch)
            return (null, $"'{chars[i].Char}' right after it");
        if (spacing.Check(run) is { } why) return (null, why.TrimStart(':', ' '));
        var m = shape.Match(string.Concat(run.Select(c => c.Char)));
        return m.Success ? (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), null) : (null, "not of the field's format");
    }

    private static Frame Crop(Frame f, int x0, int y0, int w, int h)
    {
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            var sy = y0 + y;
            if (sy < 0 || sy >= f.Height) continue;
            var x1 = Math.Max(0, x0);
            var x2 = Math.Min(f.Width, x0 + w);
            if (x2 <= x1) continue;
            Buffer.BlockCopy(f.Bgra, (sy * f.Width + x1) * 4, px, (y * w + (x1 - x0)) * 4, (x2 - x1) * 4);
        }
        return new Frame(w, h, px);
    }
}
