using System.Diagnostics;
using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ocr;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.ReaderEval;

/// <summary>
/// ReaderEval scorecard: the two-reader ping scorecard (universal reader Task 4). Every labelled tag is read by the
/// template path alone (harvested ∪ font-synthesised templates), by OCR alone (on each tag's text region), and by the
/// <see cref="AgreeingPingReader"/> with the uniqueness gate on and off; per ship it prints correct / refused / wrong,
/// every case where both readers agreed on a string that is not the label (the shared-error list), and timings.
/// </summary>
internal static class AgreementEval
{
    internal sealed record Labelled(string Name, string Ship, Expected Expected, Frame Frame, bool Native = true);

    private sealed record TagRow(string Frame, string Ship, string Labels, PingReading Template, string? Ocr, PingReading? On, PingReading? Off);

    /// <summary>The unlabelled captures are native-scale images of the 3840x2160 screen (as PingReaderFixtureTests reads them).</summary>
    private const int UnlabelledScreenHeight = 2160;

    public static int Run(string folder, string match, string templates, string fonts, int timingRuns, IReadOnlyList<int> resample)
    {
        var harvested = TemplateSet.Load(Path.Combine(templates, "digits"));
        var icons = TemplateSet.Load(Path.Combine(templates, "icons"));
        var synth = FontGlyphSynth.Digits(fonts);
        if (synth.Templates.Count == 0)
        {
            Console.Error.WriteLine($"no Blender Pro fonts in {fonts} ({FontGlyphSynth.MediumFile}, {FontGlyphSynth.BoldFile})");
            return 2;
        }
        if (icons.Templates.Count == 0)
        {
            Console.Error.WriteLine($"no icon templates in {templates}");
            return 2;
        }
        var union = Union(harvested, synth);
        var untrained = Untrained(harvested);
        using var ocr = new OcrTextReader();

        Console.WriteLine($"templates: {harvested.Templates.Count} harvested ({string.Join(" ", harvested.TrainedNames.Order(StringComparer.Ordinal))}) + {synth.Templates.Count} font-synthesised = {union.Templates.Count}");
        Console.WriteLine($"uniqueness gate digits (no harvested template): {(untrained.Count == 0 ? "none" : string.Join(" ", untrained))}");
        Console.WriteLine($"OCR: {(ocr.Available ? "available" : "UNAVAILABLE: " + ocr.Warning)}");
        Console.WriteLine();

        var (labelled, unlabelled) = LoadAll(folder, match, resample);

        // One reader per column, kept across frames as the app keeps its reader (the scale ladder remembers).
        var templateOnly = new TemplatePingReader(union, icons) { FontOnlyDigits = untrained };
        var gateOn = new AgreeingPingReader(new TemplatePingReader(union, icons) { FontOnlyDigits = untrained }, ocr, keepUniquenessGate: true, untrained);
        var gateOff = new AgreeingPingReader(new TemplatePingReader(union, icons) { FontOnlyDigits = untrained }, ocr, keepUniquenessGate: false, untrained);
        return Score(labelled, unlabelled, union, icons, ocr, untrained, templateOnly, gateOn, gateOff, timingRuns, harvested);
    }

    /// <summary>The labelled frames (native and resampled), at the reference scale.</summary>
    internal static List<Labelled> LoadLabelled(string folder, string match, IReadOnlyList<int> resample) => LoadAll(folder, match, resample).Labelled;

    private static (List<Labelled> Labelled, List<(string Name, Frame Frame)> Unlabelled) LoadAll(string folder, string match, IReadOnlyList<int> resample)
    {
        var pngs = Directory.EnumerateFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase)
            .Where(p => Path.GetFileName(p).Contains(match, StringComparison.OrdinalIgnoreCase)).ToList();
        var labelled = new List<Labelled>();
        var unlabelled = new List<(string Name, Frame Frame)>();
        foreach (var png in pngs)
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var raw = FrameLoader.FromPng(png);
            if (File.Exists(json))
            {
                var e = Expected.Load(json);
                var name = Path.GetFileNameWithoutExtension(png);
                labelled.Add(new(name, ShipOf(e), e, FrameNormalizer.ToReference(raw, e.ScreenHeight ?? raw.Height).Frame));
                // The same frame as a smaller screen would show it, read back at the reference scale.
                foreach (var h in resample)
                {
                    var (small, screen) = Resampling.ResampleCase(raw, e.ScreenHeight, h);
                    if (screen != h) continue; // not smaller than the capture
                    labelled.Add(new($"{name}@{h}", $"{ShipOf(e)}@{h}", e, FrameNormalizer.ToReference(small, screen).Frame, Native: false));
                }
            }
            else
            {
                unlabelled.Add((Path.GetFileNameWithoutExtension(png), FrameNormalizer.ToReference(raw, UnlabelledScreenHeight).Frame));
            }
        }
        return (labelled, unlabelled);
    }

    private static int Score(List<Labelled> labelled, List<(string Name, Frame Frame)> unlabelled, TemplateSet union, TemplateSet icons,
        OcrTextReader ocr, List<char> untrained, TemplatePingReader templateOnly, AgreeingPingReader gateOn, AgreeingPingReader gateOff,
        int timingRuns, TemplateSet harvested)
    {
        var rows = new List<TagRow>();
        var frameMs = new List<(double Template, double Ocr, double Combined)>();
        foreach (var l in labelled)
        {
            var sw = Stopwatch.StartNew();
            var t = templateOnly.Read(l.Frame);
            var tMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var ocrDigits = t.Select(r => r.Kind != PingReadKind.Ship && r.TextBounds is { } b ? OcrDigits(ocr, l.Frame, b, r.Bounds) : null).ToList();
            var oMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            var on = gateOn.Read(l.Frame);
            var cMs = sw.Elapsed.TotalMilliseconds;
            var off = gateOff.Read(l.Frame);
            if (l.Native) frameMs.Add((tMs, oMs, cMs));

            var labels = string.Join(",", l.Expected.Pings.Select(p => p.Number?.ToString("#,0", CultureInfo.InvariantCulture) ?? p.Kind));
            for (var i = 0; i < t.Count; i++)
                rows.Add(new TagRow(l.Name, l.Ship, labels, t[i], ocrDigits[i], Same(on, t[i]), Same(off, t[i])));
            if (t.Count == 0 && l.Expected.Pings.Count > 0)
                Console.WriteLine($"{l.Name}: no tag reading at all (labelled {labels})");
        }

        PrintTags(rows);
        var sharedWrong = PrintScorecard(labelled, rows);
        sharedWrong += PrintUnlabelled(unlabelled, union, icons, ocr, untrained);
        PrintTimings(frameMs, labelled, union, icons, ocr, untrained, timingRuns, harvested);

        Console.WriteLine();
        Console.WriteLine($"SHARED WRONG AGREEMENTS: {sharedWrong}");
        return 0;
    }

    private static TemplateSet Union(TemplateSet a, TemplateSet b)
    {
        var u = new TemplateSet();
        foreach (var t in a.Templates) u.Add(t);
        foreach (var t in b.Templates) u.Add(t);
        return u;
    }

    /// <summary>Digits with no harvested template: the uniqueness gate's untrained digits.</summary>
    public static List<char> Untrained(TemplateSet harvested) =>
        TemplatePingReader.RequiredCharacters.Where(c => c != "," && !harvested.TrainedNames.Contains(c)).Select(c => c[0]).ToList();

    private static string ShipOf(Expected e) => string.IsNullOrWhiteSpace(e.Ship) ? "argo" : e.Ship.Trim().ToLowerInvariant();

    /// <summary>OCR's digits on a tag's text: "" for nothing read, null for text that is not digits and commas.</summary>
    private static string? OcrDigits(ITextReader ocr, Frame f, PixelRect text, PixelRect tag) =>
        AgreeingPingReader.ReadDigits(ocr, f, text, tag);

    private static PingReading? Same(IReadOnlyList<PingReading> reads, PingReading t) => reads.FirstOrDefault(r => r.Bounds == t.Bounds);

    private static string Show(PingReading? r) => r is null ? "-" : r.Kind switch
    {
        PingReadKind.Number => $"Number {r.Number}",
        PingReadKind.Ship => "Ship",
        _ => $"Unclear '{r.Raw}'{(r.Reason is null ? "" : $" ({r.Reason})")}{(r.UnknownIcon ? " [unknown icon]" : "")}",
    };

    private static string ShowOcr(string? d) => d is null ? "non-digit text" : d == "" ? "empty" : d;

    /// <summary>The template's characters as digits, when every glyph was read (no '?').</summary>
    private static string? TemplateDigits(PingReading r) =>
        r.Raw is { Length: > 0 } raw && raw.All(c => char.IsAsciiDigit(c) || c == ',') ? raw.Replace(",", "", StringComparison.Ordinal) : null;

    private static int? AsNumber(string? digits) =>
        digits is { Length: > 0 and <= 9 } && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    private static void PrintTags(List<TagRow> rows)
    {
        Console.WriteLine("== per tag (reference frame) ==");
        foreach (var r in rows)
        {
            if (r.Template.Kind == PingReadKind.Ship)
            {
                Console.WriteLine($"{r.Frame} [{r.Ship}] label {r.Labels}: Ship '{r.Template.Raw}' (numbers ignored; gate on {Show(r.On)}, off {Show(r.Off)})");
                continue;
            }
            Console.WriteLine($"{r.Frame} [{r.Ship}] label {r.Labels}: template {Show(r.Template)} raw '{r.Template.Raw}' | OCR {ShowOcr(r.Ocr)} | agreed gate on: {Show(r.On)} | gate off: {Show(r.Off)}");
        }
        Console.WriteLine();
    }

    /// <summary>Per ship and column: labelled numbers correct / refused / wrong, plus numbers read where none is labelled.</summary>
    private static int PrintScorecard(List<Labelled> labelled, List<TagRow> rows)
    {
        var columns = new (string Name, Func<TagRow, int?> Number)[]
        {
            ("template-only", r => r.Template.Kind == PingReadKind.Number ? r.Template.Number : null),
            ("OCR-only", r => AsNumber(r.Ocr)),
            ("agreed, gate on", r => r.On?.Kind == PingReadKind.Number ? r.On.Number : null),
            ("agreed, gate off", r => r.Off?.Kind == PingReadKind.Number ? r.Off.Number : null),
        };

        Console.WriteLine("== scorecard: labelled numeric pings (number and salvage), correct / refused / wrong ==");
        foreach (var ship in labelled.Select(l => l.Ship).Distinct().Order(StringComparer.Ordinal).Append("ALL native").Append("ALL"))
        {
            var frames = labelled.Where(l => ship == "ALL" || (ship == "ALL native" && l.Native) || l.Ship == ship).ToList();
            var expected = frames.Sum(l => l.Expected.Pings.Count(p => p.Number is not null));
            var shipPings = frames.Sum(l => l.Expected.Pings.Count(p => p.Number is null));
            var shipsRead = rows.Count(r => frames.Any(l => l.Name == r.Frame) && r.Template.Kind == PingReadKind.Ship);
            Console.WriteLine($"[{ship}] {frames.Count} labelled frames, {expected} numeric pings, {shipPings} ship pings (read as Ship: {shipsRead})");
            foreach (var (name, number) in columns)
            {
                int correct = 0, wrong = 0, extra = 0;
                foreach (var l in frames)
                {
                    var want = l.Expected.Pings.Where(p => p.Number is not null).Select(p => p.Number!.Value).ToList();
                    foreach (var r in rows.Where(r => r.Frame == l.Name && r.Template.Kind != PingReadKind.Ship))
                    {
                        if (number(r) is not int n) continue;
                        if (want.Remove(n)) correct++;
                        else if (want.Count > 0) { wrong++; want.RemoveAt(0); }
                        else extra++;
                    }
                }
                var refused = expected - correct - wrong;
                Console.WriteLine($"    {name,-17} correct {correct,2}  refused {refused,2}  wrong {wrong,2}  numbers where none labelled {extra}");
            }
        }
        Console.WriteLine();

        Console.WriteLine("== shared errors: template (every glyph read) and OCR give the same digits, not a labelled number ==");
        var shared = 0;
        var agreedCorrect = 0;
        foreach (var r in rows.Where(r => r.Template.Kind != PingReadKind.Ship))
        {
            var td = TemplateDigits(r.Template);
            if (td is null || string.IsNullOrEmpty(r.Ocr) || td != r.Ocr) continue;
            var labels = labelled.First(l => l.Name == r.Frame).Expected.Pings.Where(p => p.Number is not null)
                .Select(p => p.Number!.Value.ToString(CultureInfo.InvariantCulture));
            if (labels.Contains(td)) { agreedCorrect++; continue; }
            shared++;
            Console.WriteLine($"SHARED WRONG {r.Frame} [{r.Ship}]: both read {td}, label {r.Labels}; gate on {Show(r.On)}, gate off {Show(r.Off)}");
        }
        Console.WriteLine($"labelled frames: readers agree on the label {agreedCorrect}, agree on a wrong string {shared}");
        Console.WriteLine();
        return shared;
    }

    /// <summary>Unlabelled captures (all known to hold no numeric tag): any tag read, and any agreement, is listed.</summary>
    private static int PrintUnlabelled(List<(string Name, Frame Frame)> frames, TemplateSet union, TemplateSet icons, ITextReader ocr, List<char> untrained)
    {
        if (frames.Count == 0) return 0;
        Console.WriteLine($"== unlabelled captures ({frames.Count}; known tagless) ==");
        var t = new TemplatePingReader(union, icons) { FontOnlyDigits = untrained };
        var off = new AgreeingPingReader(new TemplatePingReader(union, icons) { FontOnlyDigits = untrained }, ocr, keepUniquenessGate: false, untrained);
        int reads = 0, numbers = 0, shared = 0;
        foreach (var (name, frame) in frames)
        {
            var tr = t.Read(frame);
            var or = off.Read(frame);
            reads += tr.Count;
            numbers += or.Count(r => r.Kind == PingReadKind.Number);
            foreach (var r in tr)
            {
                var d = r.Kind != PingReadKind.Ship && r.TextBounds is { } b ? OcrDigits(ocr, frame, b, r.Bounds) : null;
                var td = TemplateDigits(r);
                var agree = td is not null && !string.IsNullOrEmpty(d) && td == d;
                if (agree) shared++;
                Console.WriteLine($"{name}: template {Show(r)} | OCR {ShowOcr(d)}{(agree ? "  SHARED WRONG (no tag labelled)" : "")}");
            }
        }
        Console.WriteLine($"unlabelled: {reads} tag readings, {numbers} agreed numbers (gate off), {shared} shared agreements");
        Console.WriteLine();
        return shared;
    }

    private static void PrintTimings(List<(double Template, double Ocr, double Combined)> frameMs, List<Labelled> labelled,
        TemplateSet union, TemplateSet icons, ITextReader ocr, List<char> untrained, int runs, TemplateSet harvested)
    {
        Console.WriteLine($"== timings{(Debugger.IsAttached ? " (DEBUGGER ATTACHED)" : "")} ==");
#if DEBUG
        Console.WriteLine("DEBUG BUILD: run with -c Release for the reported numbers");
#endif
        Console.WriteLine($"per labelled frame, first pass (ms, median / p90 / max): template {Stats(frameMs.Select(m => m.Template))}; OCR on every tag {Stats(frameMs.Select(m => m.Ocr))}; agreeing reader {Stats(frameMs.Select(m => m.Combined))}");

        foreach (var ships in new[] { true, false })
        {
            var composite = Composite(labelled, union, icons, ships);
            if (composite is null) return;
            var (frame, pasted, baseName) = composite.Value;
            var t = new TemplatePingReader(union, icons);
            var v1 = new TemplatePingReader(harvested, icons);
            var agree = new AgreeingPingReader(new TemplatePingReader(union, icons), ocr, keepUniquenessGate: false, untrained);
            var reads = t.Read(frame);
            Console.WriteLine($"composite 4K frame {frame.Width}x{frame.Height} ({(ships ? "with" : "without")} the ship strips): {pasted} labelled tag boxes pasted onto {baseName}'s background; read {reads.Count} ({reads.Count(r => r.Kind == PingReadKind.Ship)} ship, {reads.Count(r => r.Kind == PingReadKind.Number)} number, {reads.Count(r => r.Kind == PingReadKind.Unclear)} unclear)");
            var tl = new List<double>();
            var vl = new List<double>();
            var ol = new List<double>();
            var cl = new List<double>();
            var perCrop = new List<double>();
            agree.Read(frame); // warm-up
            v1.Read(frame);
            for (var i = 0; i < runs; i++)
            {
                var sw = Stopwatch.StartNew();
                var r = t.Read(frame);
                tl.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                foreach (var x in r.Where(x => x.Kind != PingReadKind.Ship && x.TextBounds is not null))
                {
                    var c = Stopwatch.StartNew();
                    OcrDigits(ocr, frame, x.TextBounds!.Value, x.Bounds);
                    perCrop.Add(c.Elapsed.TotalMilliseconds);
                }
                ol.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                agree.Read(frame);
                cl.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                v1.Read(frame);
                vl.Add(sw.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"    {runs} runs (ms, median / p90 / max): template path {Stats(tl)}; OCR on every tag {Stats(ol)} (per crop {Stats(perCrop)}); agreeing reader {Stats(cl)}; v1 harvested-only template path {Stats(vl)}");
        }
    }

    /// <summary>
    /// A 4K reference frame holding every labelled tag at once: each tag reading's box (with a margin) from every
    /// labelled frame, pasted in a grid onto the first labelled 4K frame's background (its own tags stay).
    /// </summary>
    internal static (Frame Frame, int Pasted, string BaseName)? Composite(List<Labelled> labelled, TemplateSet union, TemplateSet icons, bool ships)
    {
        var baseCase = labelled.FirstOrDefault(l => l.Native && l.Frame.Width >= 3800 && l.Frame.Height >= 2150);
        var baseFrame = baseCase?.Frame;
        if (baseFrame is null) return null;
        var bgra = (byte[])baseFrame.Bgra.Clone();
        var reader = new TemplatePingReader(union, icons);
        int x = 120, y = 1250, rowHeight = 0, pasted = 0;
        foreach (var l in labelled.Where(l => l.Native && l.Expected.Pings.Count > 0))
        {
            foreach (var r in reader.Read(l.Frame).Where(r => ships || r.Kind != PingReadKind.Ship))
            {
                var src = new PixelRect(Math.Max(0, r.Bounds.X - 10), Math.Max(0, r.Bounds.Y - 10), r.Bounds.Width + 20, r.Bounds.Height + 20);
                if (src.X + src.Width > l.Frame.Width || src.Y + src.Height > l.Frame.Height) continue;
                if (x + src.Width > baseFrame.Width - 120) { x = 120; y += rowHeight + 60; rowHeight = 0; }
                if (y + src.Height > baseFrame.Height - 120) break;
                for (var row = 0; row < src.Height; row++)
                    Array.Copy(l.Frame.Bgra, ((src.Y + row) * l.Frame.Width + src.X) * 4, bgra, ((y + row) * baseFrame.Width + x) * 4, src.Width * 4);
                x += src.Width + 200;
                rowHeight = Math.Max(rowHeight, src.Height);
                pasted++;
            }
        }
        return (new Frame(baseFrame.Width, baseFrame.Height, bgra), pasted, baseCase!.Name);
    }

    private static string Stats(IEnumerable<double> values)
    {
        var v = values.Order().ToList();
        if (v.Count == 0) return "n/a";
        return string.Create(CultureInfo.InvariantCulture, $"{v[v.Count / 2]:F1} / {v[Math.Min(v.Count - 1, (int)Math.Ceiling(v.Count * 0.9) - 1)]:F1} / {v[^1]:F1}");
    }
}
