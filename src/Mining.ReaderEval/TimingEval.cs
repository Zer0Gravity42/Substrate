using System.Diagnostics;
using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Capture;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ocr;
using Mining.Reader.Panel;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.ReaderEval;

/// <summary>
/// ReaderEval timing (universal reader Task 6a). Full-frame ping read times for the app's two ping reader modes (v1
/// harvested-only, and the two-reader <see cref="AgreeingPingReader"/> over harvested ∪ font-synthesised templates, gate
/// off), each before the Task 6a speed measures (all off) and after (all on), interleaved so they share the machine's
/// noise. Frame classes: one tag (044300, a full 4K Hyun frame), the typical frame (every labelled full 4K frame with a
/// ping) and the all-tags composite (13 tags incl. the three ship-strip boxes). Cold = a new reader per read (nothing
/// kept from an earlier frame); warm = the same reader reading the frame again (the second of two reads in a row on a
/// still scene). Also: where the composite's time goes, the app's v1 panel read on the typical frames, the live capture
/// (with --capture), and a timed replay of the read loop at a 200 ms and a 100 ms tick: time from a tag appearing to
/// its second agreeing read (the value drawn).
/// </summary>
internal static class TimingEval
{
    public static int Run(string folder, string templates, string fonts, string? panelTemplates, string? captureProcess, int runs)
    {
        var harvested = TemplateSet.Load(Path.Combine(templates, "digits"));
        var icons = TemplateSet.Load(Path.Combine(templates, "icons"));
        var synth = FontGlyphSynth.Digits(fonts);
        if (synth.Templates.Count == 0 || icons.Templates.Count == 0 || harvested.Templates.Count == 0)
        {
            Console.Error.WriteLine($"need harvested digit and icon templates in {templates} and Blender Pro fonts in {fonts}");
            return 2;
        }
        var union = new TemplateSet();
        foreach (var t in harvested.Templates) union.Add(t);
        foreach (var t in synth.Templates) union.Add(t);
        var untrained = AgreementEval.Untrained(harvested);
        using var ocr = new OcrTextReader();

        var labelled = AgreementEval.LoadLabelled(folder, "", []);
        var full = labelled.Where(l => l.Native && l.Frame.Width >= 3800 && l.Frame.Height >= 2150 && l.Expected.Pings.Count > 0).ToList();
        var one = full.FirstOrDefault(l => l.Name.EndsWith("044300", StringComparison.Ordinal));
        var blank = labelled.FirstOrDefault(l => l.Native && l.Frame.Width >= 3800 && l.Expected.Pings.Count == 0);
        var composite = AgreementEval.Composite(labelled, union, icons, ships: true);
        if (one is null || blank is null || composite is null || full.Count == 0)
        {
            Console.Error.WriteLine("need the labelled 4K fixtures (044300, a 4K frame with no ping, and the other full frames)");
            return 2;
        }

        // As the app runs (App.OnStartup lowers its priority): below normal, so the game wins any contest for a core.
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (System.ComponentModel.Win32Exception) { }
        Console.WriteLine($"== timing (process priority {Process.GetCurrentProcess().PriorityClass}; {runs} runs per frame; {(Debugger.IsAttached ? "DEBUGGER ATTACHED; " : "")}{Environment.ProcessorCount} logical processors, {TemplatePingReader.DefaultMaxThreads} reader threads at most) ==");
#if DEBUG
        Console.WriteLine("DEBUG BUILD: run with -c Release for the reported numbers");
#endif
        Console.WriteLine($"templates: {harvested.Templates.Count} harvested + {synth.Templates.Count} font = {union.Templates.Count}; OCR {(ocr.Available ? "available" : "UNAVAILABLE")}; gate digits {string.Join(" ", untrained)}");
        Console.WriteLine($"typical frames: {string.Join(", ", full.Select(l => l.Name))}");

        TemplatePingReader Template(TemplateSet set, bool fast) => fast
            ? new TemplatePingReader(set, icons)
            : new TemplatePingReader(set, icons) { ParallelMatching = false, PrefetchFinder = false, KeepMatchesAcrossFrames = false };
        var readers = new (string Name, Func<IPingReader> Make)[]
        {
            ("v1 harvested-only, before", () => Template(harvested, fast: false)),
            ("v1 harvested-only, after", () => Template(harvested, fast: true)),
            ("two-reader, before", () => new AgreeingPingReader(Template(union, fast: false), ocr, keepUniquenessGate: false, untrained)),
            ("two-reader, after", () => new AgreeingPingReader(Template(union, fast: true), ocr, keepUniquenessGate: false, untrained)),
            ("two-reader, after, 8 threads (6a first cap)", () => new AgreeingPingReader(new TemplatePingReader(union, icons) { MaxThreads = 8 }, ocr, keepUniquenessGate: false, untrained)),
        };

        var classes = new (string Name, List<Frame> Frames)[]
        {
            ("1 tag (044300)", [one.Frame]),
            ("typical (labelled 4K frames)", full.Select(l => l.Frame).ToList()),
            ("13 tags (composite)", [composite.Value.Frame]),
        };
        foreach (var f in classes.SelectMany(c => c.Frames))
            foreach (var (_, make) in readers) make().Read(f); // warm-up: JIT and the template shapes

        var twoAfterTypical = new List<double>();
        Console.WriteLine("frame class | reader | cold median / p90 / max | warm median / p90 / max (ms)");
        foreach (var (name, frames) in classes)
        {
            var cold = readers.Select(_ => new List<double>()).ToArray();
            var warm = readers.Select(_ => new List<double>()).ToArray();
            for (var i = 0; i < runs; i++)
                foreach (var f in frames)
                    for (var k = 0; k < readers.Length; k++)
                        Time(readers[k].Make, f, cold[k], warm[k]);
            for (var k = 0; k < readers.Length; k++)
                Console.WriteLine($"{name} | {readers[k].Name} | {Stats(cold[k])} | {Stats(warm[k])}");
            if (name.StartsWith("typical", StringComparison.Ordinal)) twoAfterTypical = cold[3]; // two-reader, after (the default cap)
        }

        Breakdown(composite.Value.Frame, union, runs);

        var panelMs = new List<double>();
        IPanelReader? panel = null;
        if (panelTemplates is not null && TemplateSet.Load(panelTemplates) is { Templates.Count: > 0 } panelSet)
        {
            panel = new TemplatePanelReader(panelSet);
            foreach (var l in full) panel.Read(l.Frame); // warm-up
            for (var i = 0; i < runs; i++)
                foreach (var l in full)
                {
                    var sw = Stopwatch.StartNew();
                    panel.Read(l.Frame);
                    panelMs.Add(sw.Elapsed.TotalMilliseconds);
                }
            Console.WriteLine($"v1 panel read (the app's, {panelSet.Templates.Count} templates) on the typical frames: {Stats(panelMs)}");
        }

        var captureMs = new List<double>();
        if (captureProcess is not null)
        {
            var source = new GdiFrameSource(captureProcess);
            for (var i = 0; i < runs; i++)
            {
                var sw = Stopwatch.StartNew();
                var frame = source.Capture(); // screen pixels only, never saved
                if (frame is null) break;
                captureMs.Add(sw.Elapsed.TotalMilliseconds);
                if (i == 0) Console.WriteLine($"capture: {frame.Width}x{frame.Height} from {captureProcess}");
            }
            Console.WriteLine(captureMs.Count == 0 ? $"capture: no capturable {captureProcess} window" : $"live capture of the game window (GDI): {Stats(captureMs)}");
        }

        var tick = Median(captureMs) + Median(twoAfterTypical) + Median(panelMs);
        var tickP90 = P90(captureMs) + P90(twoAfterTypical) + P90(panelMs);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"full tick estimate, two-reader after (capture + ping read + panel read; median / sum of p90s): {tick:F1} / {tickP90:F1} ms"));

        // The read loop, replayed with timestamps: two-reader (after) ping read and v1 panel read on real frames, the
        // capture as a wait of the measured median (or none), a timer tick, single flight.
        var captureWait = TimeSpan.FromMilliseconds(Median(captureMs));
        foreach (var period in new[] { 200, 100 })
        {
            var ttd = Replay(blank.Frame, one.Frame, () => new AgreeingPingReader(Template(union, fast: true), ocr, keepUniquenessGate: false, untrained),
                panel, captureWait, TimeSpan.FromMilliseconds(period), trials: Math.Max(10, runs));
            Console.WriteLine($"time to display at a {period} ms tick (tag appears at a random moment; value drawn after two agreeing reads; capture wait {captureWait.TotalMilliseconds:F0} ms): {Stats(ttd)} ms over {ttd.Count} trials");
        }
        return 0;
    }

    /// <summary>A cold read (new reader), then a warm one (the same reader, the same frame again).</summary>
    private static void Time(Func<IPingReader> make, Frame f, List<double> cold, List<double> warm)
    {
        var reader = make();
        var sw = Stopwatch.StartNew();
        reader.Read(f);
        cold.Add(sw.Elapsed.TotalMilliseconds);
        sw.Restart();
        reader.Read(f);
        warm.Add(sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// One trial per run: a timer fires every <paramref name="period"/>; a tick that finds no read running starts one on
    /// a pool thread (the app's ReadLoop), which "captures" whatever is on screen when it starts (the blank frame, or
    /// the tag frame once it has appeared), waits the capture time, then reads pings and the panel. The tag appears at
    /// a random moment; the value is drawn when a read after that finds the same Number as the read before it (the
    /// two-reads rule), the time recorded is from the tag appearing to that read finishing.
    /// </summary>
    private static List<double> Replay(Frame blank, Frame tag, Func<IPingReader> make, IPanelReader? panel, TimeSpan capture, TimeSpan period, int trials)
    {
        var results = new List<double>();
        var random = new Random(6);
        for (var trial = 0; trial < trials; trial++)
        {
            var reader = make();
            reader.Read(blank); // a reader that has been running
            var clock = Stopwatch.StartNew();
            var appear = TimeSpan.FromMilliseconds(period.TotalMilliseconds * (1 + random.NextDouble())); // after one tick, at a random phase
            int? previous = null;
            double? shown = null;
            Task? running = null;
            var next = TimeSpan.Zero;
            while (shown is null && clock.Elapsed < TimeSpan.FromSeconds(5))
            {
                var wait = next - clock.Elapsed;
                if (wait > TimeSpan.Zero) Thread.Sleep(wait);
                next += period;
                if (running is { IsCompleted: false }) continue; // single flight: this tick does nothing
                running = Task.Run(() =>
                {
                    var frame = clock.Elapsed >= appear ? tag : blank;
                    if (capture > TimeSpan.Zero) Thread.Sleep(capture);
                    var reads = reader.Read(frame);
                    panel?.Read(frame);
                    var number = reads.FirstOrDefault(r => r.Kind == PingReadKind.Number)?.Number;
                    if (number is not null && number == previous && frame == tag && shown is null)
                        shown = (clock.Elapsed - appear).TotalMilliseconds;
                    previous = number;
                });
            }
            running?.Wait();
            if (shown is { } ms) results.Add(ms);
        }
        return results;
    }

    /// <summary>Where the composite frame's two-reader time goes (template path, one thread; OCR is timed by the scorecard).</summary>
    private static void Breakdown(Frame frame, TemplateSet union, int runs)
    {
        var analyse = new List<double>();
        var tags = new Dictionary<double, List<double>>();
        var strips = new List<double>();
        var matching = new List<double>();
        var cells = 0;
        foreach (var factor in ScaleTracker.Steps) tags[factor] = [];
        for (var i = 0; i < runs; i++)
        {
            var sw = Stopwatch.StartNew();
            var a = PingTagFinder.Analyse(frame);
            analyse.Add(sw.Elapsed.TotalMilliseconds);
            List<TagCandidate>? found = null;
            foreach (var factor in tags.Keys)
            {
                sw.Restart();
                var t = PingTagFinder.FindTags(a, factor).ToList();
                tags[factor].Add(sw.Elapsed.TotalMilliseconds);
                found ??= t;
            }
            sw.Restart();
            PingTagFinder.FindShipStripTags(a, 1.0);
            strips.Add(sw.Elapsed.TotalMilliseconds);
            var glyphs = found!.SelectMany(t => t.Text.Glyphs).ToList();
            cells = glyphs.Count;
            sw.Restart();
            foreach (var g in glyphs) union.Best(g.Cell, out _, out _);
            matching.Add(sw.Elapsed.TotalMilliseconds);
        }
        Console.WriteLine("composite breakdown, one thread (ms, median / p90 / max):");
        Console.WriteLine($"    Analyse {Stats(analyse)}");
        foreach (var (factor, list) in tags)
            Console.WriteLine($"    FindTags x{factor.ToString("0.0", CultureInfo.InvariantCulture)} {Stats(list)}");
        Console.WriteLine($"    FindShipStripTags x1.0 {Stats(strips)}");
        Console.WriteLine($"    matching {cells} glyph cells of the x1.0 tags against {union.Templates.Count} templates {Stats(matching)}");
    }

    private static double Median(List<double> v) => v.Count == 0 ? 0 : v.Order().ElementAt(v.Count / 2);

    private static double P90(List<double> v) => v.Count == 0 ? 0 : v.Order().ElementAt(Math.Min(v.Count - 1, (int)Math.Ceiling(v.Count * 0.9) - 1));

    internal static string Stats(IEnumerable<double> values)
    {
        var v = values.Order().ToList();
        if (v.Count == 0) return "n/a";
        return string.Create(CultureInfo.InvariantCulture, $"{v[v.Count / 2]:F1} / {v[Math.Min(v.Count - 1, (int)Math.Ceiling(v.Count * 0.9) - 1)]:F1} / {v[^1]:F1}");
    }
}
