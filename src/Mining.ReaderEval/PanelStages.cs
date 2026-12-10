using System.Globalization;
using System.Text.RegularExpressions;
using Mining.Core.Reading;
using Mining.Reader.Panel;
using Mining.Reader.Panel.Shape;
using Mining.Reader.Templates;

namespace Mining.ReaderEval;

/// <summary>
/// <c>panel-stages &lt;png | folder | glob&gt;... [--panel-templates &lt;folder&gt;] [--columns &lt;folder&gt;] [--expect &lt;folder&gt;] [--old] [--brief]</c>:
/// the scan-panel reader stage by stage, per frame: the label-column candidates (stage 9), the seat and layout, the size
/// (stage 10), each field's box and reading (stage 11 on), the result and why it was refused; with --old, the previous
/// (header-located) reader's result beside it. --expect names a folder of transcriptions, &lt;frame stem&gt;.panel.txt
/// (MASS:, RESISTANCE:, INSTABILITY:, COMPOSITION ... SCU, the rows, and an optional BADGE: line), plus an optional
/// map.txt of "frame stem = transcription file" lines for frames of the same rock; a transcription beside the frame is
/// used too. Frames are normalised to 2160 lines. Exit code 0 when every expected frame read exactly as expected.
/// </summary>
internal static partial class PanelStages
{
    public static int Run(string[] args)
    {
        var rest = args.Skip(1).ToList();
        string? Opt(string name)
        {
            var i = rest.IndexOf(name);
            if (i < 0 || i + 1 >= rest.Count) return null;
            var v = rest[i + 1];
            rest.RemoveRange(i, 2);
            return v;
        }
        bool Flag(string name) => rest.Remove(name);
        var modelsDefault = Path.Combine(AppContext.BaseDirectory, "models");
        var panelFolder = Opt("--panel-templates") ?? Path.Combine(modelsDefault, "panel");
        var columnsFolder = Opt("--columns") ?? Path.Combine(modelsDefault, "panel-columns");
        var expectFolder = Opt("--expect");
        var preferText = Opt("--prefer");
        var old = Flag("--old");
        var brief = Flag("--brief");
        var useOcr = Flag("--ocr");
        var noPin = Flag("--no-pin");
        // --stages: what each stage costs a look; --warm: each frame looked at a second time with the first look kept, as the
        // live loop's next look at a panel that stayed (timed apart; its result must match the first look's)
        var stages = Flag("--stages");
        var warm = Flag("--warm");
        StageClock.On = stages && !warm; // with --warm, the warm looks only
        var files = rest.SelectMany(PanelLabelBoot.Expand).ToList();
        if (files.Count == 0)
        {
            Console.Error.WriteLine("usage: ReaderEval panel-stages <png | folder | glob>... [--panel-templates <folder>] [--columns <folder>] [--expect <folder>] [--old] [--brief]");
            return 2;
        }

        var set = TemplateSet.Load(panelFolder);
        var shapes = LabelColumnShape.LoadFolder(columnsFolder);
        Console.WriteLine($"panel templates: {set.Templates.Count} from {panelFolder}; label columns: {string.Concat(shapes.Select(s => $"{s.Letter}({s.Frames} frames) "))}from {columnsFolder}");
        var numerals = NumeralShapes.LoadFolder(Opt("--numerals") ?? Path.Combine(Path.GetDirectoryName(columnsFolder) ?? ".", "panel-numerals"));
        Mining.Reader.Ocr.OcrTextReader? ocr = useOcr ? new Mining.Reader.Ocr.OcrTextReader() : null;
        if (ocr is { Available: false }) Console.WriteLine($"line reader unavailable: {ocr.Warning}");
        var words = noPin ? null : LabelColumnShape.LoadWords(columnsFolder);
        var lineFolder = Opt("--line-model") ?? Path.Combine(Path.GetDirectoryName(columnsFolder) ?? ".", "textline");
        using var lineModel = Mining.Reader.Text.LineTextModel.TryLoad(lineFolder, out _);
        var prefer = preferText is { } p ? (IReadOnlySet<char>)p.ToHashSet() : null;
        var reader = new ShapePanelReader(set, shapes, numerals, lineReader: ocr is null ? null : new OcrPanelText(ocr), words: words,
            preferredSeats: prefer is null ? null : () => prefer,
            lineText: lineModel is null ? null : new LineModelPanelText(lineModel));
        Console.WriteLine($"line model: {(lineModel is null ? "none" : lineFolder)}");
        Console.WriteLine($"numeral shapes: {string.Join(", ", numerals.Values.Select(n => $"{n.Font} ({n.Counts.Sum()} glyphs)"))}; line reader for names: {(ocr is { Available: true } ? "Windows OCR" : "none (template letters)")}");
        var oldReader = old ? new TemplatePanelReader(set) : null;
        var map = expectFolder is not null && File.Exists(Path.Combine(expectFolder, "map.txt"))
            ? File.ReadAllLines(Path.Combine(expectFolder, "map.txt")).Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        int panels = 0, full = 0, expected = 0, right = 0, oldFull = 0, oldRight = 0, wrongValues = 0, oldWrong = 0;
        var perSeat = new Dictionary<char, int>();
        var times = new List<double>();
        var warmTimes = new List<double>();
        var warmDiffer = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var stem = Path.GetFileNameWithoutExtension(file);
            var (frame, factor) = PanelLabelBoot.LoadScaled(file);
            var expect = FindExpect(file, stem, expectFolder, map) is { } ef ? Expected.Parse(File.ReadAllText(ef)) : null;

            var clock = System.Diagnostics.Stopwatch.StartNew();
            reader.Forget(); // each frame is its own look, not the next of the last
            var reading = reader.Read(frame, factor);
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
            var t = reader.LastStages;
            if (warm)
            {
                StageClock.On = stages;
                var again = System.Diagnostics.Stopwatch.StartNew();
                var second = reader.Read(frame, factor);
                again.Stop();
                StageClock.On = false;
                warmTimes.Add(again.Elapsed.TotalMilliseconds);
                if (Describe(second) != Describe(reading))
                {
                    warmDiffer++;
                    Console.WriteLine($"  WARM LOOK DIFFERS: {Describe(second)}");
                }
                reader.Forget();
                reader.Read(frame, factor); // the stage trace below is the first look's again
                t = reader.LastStages;
            }
            if (t.Column is { } col)
            {
                panels++;
                perSeat[col.Letter] = perSeat.GetValueOrDefault(col.Letter) + 1;
            }
            var isFull = reading is { MassKg: not null, TotalScu: not null } && reading.Rows.Count > 0;
            if (isFull) full++;

            Console.WriteLine($"== {name}  ({clock.Elapsed.TotalMilliseconds:0} ms)");
            Console.WriteLine("  columns: " + string.Join("  ", t.Columns.Select(c => $"{c.Letter} {c.Score:0.000} at {c.X:0.0},{c.Y:0.0} x{c.Scale:0.000}")));
            if (t.Column is { } c0 && !brief)
            {
                Console.WriteLine($"  seat {c0.Letter} ({t.Layout!.Name}), ink {c0.Ink}, bar {t.Layout.Bar:0.00}{(t.Trial ? " TRIAL" : "")}, size {c0.Scale:0.000} px/unit ({c0.Scale * 1440 / frame.Height:0.000} per 1440){(t.Pinned ? $" pinned (column's own {t.SearchedScale:0.000})" : " not pinned")}{(t.PinNote is null ? "" : $" [{t.PinNote}]")}");
                foreach (var fld in t.Fields)
                    Console.WriteLine($"  {fld.Name,-12} {fld.Box.X},{fld.Box.Y} {fld.Box.Width}x{fld.Box.Height}  '{fld.Read}' -> {fld.Value ?? "-"}{(fld.Why is null ? "" : "  (" + fld.Why + ")")}");
            }
            Console.WriteLine($"  result: {Describe(reading)}{(t.Reject is null ? "" : "  REJECT: " + t.Reject)}");

            PanelReading? oldReading = null;
            if (oldReader is not null)
            {
                oldReading = oldReader.Read(frame);
                if (oldReading is { MassKg: not null, TotalScu: not null } && oldReading.Rows.Count > 0) oldFull++;
                Console.WriteLine($"  old:    {Describe(oldReading)}{(oldReader.LastUnclearReason is { } why ? "  (" + why + ")" : "")}");
            }

            if (expect is not null)
            {
                expected++;
                var diffs = expect.Compare(reading);
                if (diffs.Count == 0) right++;
                wrongValues += expect.Wrong(reading);
                Console.WriteLine(diffs.Count == 0 ? "  expected: ALL FIELDS RIGHT" : "  expected: " + string.Join("; ", diffs));
                if (oldReader is not null)
                {
                    if (expect.Compare(oldReading).Count == 0) oldRight++;
                    oldWrong += expect.Wrong(oldReading);
                }
            }
        }

        times.Sort();
        Console.WriteLine();
        Console.WriteLine($"frames {files.Count}; panels found {panels} ({string.Join(", ", perSeat.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"))}); read in full {full}"
            + (old ? $" (old reader: {oldFull})" : "") + $"; median {times[times.Count / 2]:0} ms, max {times[^1]:0} ms");
        if (warm && warmTimes.Count > 0)
        {
            warmTimes.Sort();
            Console.WriteLine($"warm looks (second look, first kept): median {warmTimes[warmTimes.Count / 2]:0} ms, 90th {warmTimes[warmTimes.Count * 9 / 10]:0} ms, max {warmTimes[^1]:0} ms; differ from the first look {warmDiffer}");
        }
        if (stages)
        {
            Console.WriteLine($"stages over {files.Count} {(warm ? "warm" : "first")} looks:");
            foreach (var line in StageClock.Report(files.Count)) Console.WriteLine(line);
        }
        if (expected > 0)
            Console.WriteLine($"expected {expected}: all fields right {right}" + (old ? $" (old reader: {oldRight})" : "")
                + $"; wrong values shown {wrongValues}" + (old ? $" (old reader: {oldWrong})" : ""));
        return expected > 0 && right == expected ? 0 : 1;
    }

    internal static string? FindExpect(string file, string stem, string? folder, Dictionary<string, string> map)
    {
        var beside = Path.Combine(Path.GetDirectoryName(file) ?? ".", stem + ".panel.txt");
        if (File.Exists(beside)) return beside;
        if (folder is null) return null;
        var own = Path.Combine(folder, stem + ".panel.txt");
        if (File.Exists(own)) return own;
        return map.TryGetValue(stem, out var other) ? Path.Combine(folder, other) : null;
    }

    private static string Describe(PanelReading? r) => r is null ? "no panel" :
        $"mass {Show(r.MassKg)} res {Show(r.ResistancePct)} inst {Show(r.Instability, "0.00")} scu {Show(r.TotalScu, "0.00")} badge {r.Badge} rows [{string.Join(" | ", r.Rows.Select(x => $"{x.Percent:0.00}% {x.OreText} {x.Quality}"))}] min {r.MinConfidence:0.00}";

    private static string Show(double? v, string format = "0") => v is { } d ? d.ToString(format, CultureInfo.InvariantCulture) : "-";

    /// <summary>A panel transcription (the .panel.txt form harvest-panel reads, plus an optional BADGE: line).</summary>
    internal sealed partial record Expected(double? Mass, double? Res, double? Inst, double? Scu, Badge? Badge, IReadOnlyList<(double Pct, string Name, int Quality)> Rows)
    {
        public static Expected Parse(string text)
        {
            double? Num(Regex r) => r.Match(text) is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            var badge = BadgeLine().Match(text) is { Success: true } b ? Enum.Parse<Badge>(b.Groups[1].Value, ignoreCase: true) : (Badge?)null;
            var rows = text.Split('\n').Select(l => RowLine().Match(l.Trim())).Where(m => m.Success)
                .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value.Trim(), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)))
                .ToList();
            return new Expected(Num(MassLine()), Num(ResLine()), Num(InstLine()), Num(ScuLine()), badge, rows);
        }

        /// <summary>Every field that differs (a field not read counts as a difference).</summary>
        public List<string> Compare(PanelReading? r)
        {
            var d = new List<string>();
            void Check(string field, double? want, double? got)
            {
                if (want is { } w && (got is not { } g || Math.Abs(g - w) > 0.001)) d.Add($"{field} {Show(got, "0.##")} (want {w.ToString("0.##", CultureInfo.InvariantCulture)})");
            }
            Check("mass", Mass, r?.MassKg);
            Check("res", Res, r?.ResistancePct);
            Check("inst", Inst, r?.Instability);
            Check("scu", Scu, r?.TotalScu);
            if (Badge is { } b && r?.Badge != b) d.Add($"badge {r?.Badge} (want {b})");
            var got = r?.Rows ?? [];
            if (Rows.Count == 0) return d;
            if (got.Count != Rows.Count) d.Add($"{got.Count} rows (want {Rows.Count})");
            for (var i = 0; i < Math.Min(got.Count, Rows.Count); i++)
            {
                var (p, n, q) = Rows[i];
                var x = got[i];
                if (Math.Abs(x.Percent - p) > 0.001 || x.Quality != q || !SameName(x.OreText, n))
                    d.Add($"row {i + 1} '{x.Percent:0.00}% {x.OreText} {x.Quality}' (want '{p:0.00}% {n} {q}')");
            }
            return d;
        }

        /// <summary>Values shown that are wrong (a value not read is not counted: that is silence, not a misread).</summary>
        public int Wrong(PanelReading? r)
        {
            if (r is null) return 0;
            var n = 0;
            void Check(double? want, double? got) { if (want is { } w && got is { } g && Math.Abs(g - w) > 0.001) n++; }
            Check(Mass, r.MassKg);
            Check(Res, r.ResistancePct);
            Check(Inst, r.Instability);
            Check(Scu, r.TotalScu);
            for (var i = 0; i < Math.Min(r.Rows.Count, Rows.Count); i++)
            {
                var (p, name, q) = Rows[i];
                var x = r.Rows[i];
                if (Math.Abs(x.Percent - p) > 0.001 || x.Quality != q || !SameName(x.OreText, name)) n++;
            }
            if (Rows.Count > 0 && r.Rows.Count > Rows.Count) n += r.Rows.Count - Rows.Count;
            return n;
        }

        /// <summary>The same name as printed, or the same ore (a label may hold a name cut at the panel's edge, "HEPHAESTANITE (R").</summary>
        private static bool SameName(string got, string want)
        {
            if (PanelNames.Compact(got) == PanelNames.Compact(want)) return true;
            var a = Mining.Core.Ores.OreCatalog.Default.ResolvePanelName(got);
            var b = Mining.Core.Ores.OreCatalog.Default.ResolvePanelName(want);
            return a.Ore is not null && a.Ore == b.Ore && a.IsInert == b.IsInert;
        }

        [GeneratedRegex(@"MASS:\s*(\d+)")] private static partial Regex MassLine();
        [GeneratedRegex(@"RESISTANCE:\s*(\d+)%")] private static partial Regex ResLine();
        [GeneratedRegex(@"INSTABILITY:\s*([\d.]+)")] private static partial Regex InstLine();
        [GeneratedRegex(@"COMPOSITION\s+([\d.]+)\s*SCU")] private static partial Regex ScuLine();
        [GeneratedRegex(@"BADGE:\s*(\w+)")] private static partial Regex BadgeLine();
        [GeneratedRegex(@"^([\d.]+)%\s+(.+?)\s+(\d+)$")] private static partial Regex RowLine();
    }
}
