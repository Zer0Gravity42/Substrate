using System.Diagnostics;
using Mining.Core.Pipeline;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>Runs only when MINING_TIMING=1 (and fonts and fixtures are present): timings to read in Release, no gate.</summary>
public sealed class TimingFactAttribute : FactAttribute
{
    public TimingFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MINING_TIMING") != "1") Skip = "timing run: set MINING_TIMING=1 (use -c Release)";
        else if (new FontsAndFixturesFactAttribute().Skip is { } why) Skip = why;
    }
}

/// <summary>
/// Glyph matching and whole-frame tag reading times, harvested digit templates alone and with the font-synthesised
/// ones. Prints a table; asserts nothing about speed.
/// </summary>
public class GlyphMatchingTimingTests(ITestOutputHelper output)
{
    private static string Root => FixtureFactAttribute.ProjectRoot()!;

    private static List<(string Name, Frame Frame)> Frames() =>
        Directory.EnumerateFiles(FixtureFactAttribute.ScreensDirectory()!, "*.png").Order(StringComparer.Ordinal)
            .Select(png =>
            {
                var json = Path.ChangeExtension(png, ".expected.json");
                var raw = FrameLoader.FromPng(png);
                var h = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? raw.Height : 2160;
                return (Path.GetFileNameWithoutExtension(png), FrameNormalizer.ToReference(raw, h).Frame);
            })
            .ToList();

    private static string Stats(List<double> ms)
    {
        ms.Sort();
        return $"median {ms[ms.Count / 2],7:F2}  p90 {ms[(int)(ms.Count * 0.9)],7:F2}  max {ms[^1],7:F2}  (n {ms.Count})";
    }

    [TimingFact]
    public void Timing_table()
    {
        var harvested = TemplateSet.Load(Path.Combine(Root, "fixtures", "templates", "digits"));
        var icons = TemplateSet.Load(Path.Combine(Root, "fixtures", "templates", "icons"));
        var union = new TemplateSet();
        foreach (var t in harvested.Templates.Concat(FontGlyphSynth.Digits(FontsFactAttribute.FontsFolder()!).Templates)) union.Add(t);
        var frames = Frames();
        var glyphs = frames.SelectMany(f => PingTagFinder.FindTags(PingTagFinder.Analyse(f.Frame)))
            .Where(t => t.Text.Glyphs.Count >= 4).SelectMany(t => t.Text.Glyphs).Select(g => g.Cell).ToList();

        foreach (var (label, set) in new[] { ("harvested", harvested), ("harvested+synthetic", union) })
        {
            foreach (var g in glyphs.Take(5)) set.Best(g, out _, out _); // warm-up
            var perGlyph = new List<double>();
            foreach (var g in glyphs)
            {
                var sw = Stopwatch.StartNew();
                set.Best(g, out _, out _);
                perGlyph.Add(sw.Elapsed.TotalMilliseconds);
            }
            output.WriteLine($"{label,-20} {set.Templates.Count,4} templates  per glyph   {Stats(perGlyph)}");

            var reader = new TemplatePingReader(set, icons);
            reader.Read(frames[0].Frame); // warm-up
            var perFrame = new List<double>();
            var finder = new List<double>();
            foreach (var (_, frame) in frames)
            {
                var sw = Stopwatch.StartNew();
                var a = PingTagFinder.Analyse(frame);
                PingTagFinder.FindTags(a);
                PingTagFinder.FindShipStripTags(a);
                finder.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                new TemplatePingReader(set, icons).Read(frame);
                perFrame.Add(sw.Elapsed.TotalMilliseconds);
            }
            output.WriteLine($"{label,-20} {set.Templates.Count,4} templates  frame read  {Stats(perFrame)}");
            output.WriteLine($"{"",-20} {"",4}            finder only {Stats(finder)}");
        }

        var noisy = NoisyFrame();
        var watch = Stopwatch.StartNew();
        var analysis = PingTagFinder.Analyse(noisy);
        var analyse = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        var candidates = 0;
        foreach (var factor in new[] { 1.0, 0.9, 1.1 })
            candidates += PingTagFinder.FindTags(analysis, factor).Count + PingTagFinder.FindShipStripTags(analysis, factor).Count;
        output.WriteLine($"synthetic noisy 4K frame: {analysis.Components.Count} components, analyse {analyse:F0} ms, "
                         + $"tags and strips at 3 ladder steps {watch.Elapsed.TotalMilliseconds:F0} ms ({candidates} candidates)");
    }

    /// <summary>A 3840 x 2160 frame of speckle with 40,000 light blobs: digit-sized, tall strokes and specks (seeded).</summary>
    internal static Frame NoisyFrame()
    {
        var rng = new Random(7);
        const int W = 3840, H = 2160;
        var bgra = new byte[W * H * 4];
        for (var i = 0; i < W * H; i++)
        {
            var v = (byte)rng.Next(40, 140);
            bgra[i * 4] = v; bgra[i * 4 + 1] = (byte)(v + 10); bgra[i * 4 + 2] = (byte)(v + 30); bgra[i * 4 + 3] = 255;
        }
        void Blob(int x, int y, int w, int h)
        {
            for (var yy = y; yy < Math.Min(H, y + h); yy++)
                for (var xx = x; xx < Math.Min(W, x + w); xx++)
                {
                    var o = (yy * W + xx) * 4;
                    bgra[o] = bgra[o + 1] = bgra[o + 2] = 0xf0;
                }
        }
        for (var k = 0; k < 40000; k++)
        {
            var x = rng.Next(W);
            var y = rng.Next(H);
            switch (rng.Next(3))
            {
                case 0: Blob(x, y, rng.Next(2, 8), rng.Next(9, 15)); break;
                case 1: Blob(x, y, rng.Next(1, 3), rng.Next(17, 40)); break;
                default: Blob(x, y, rng.Next(1, 4), rng.Next(1, 4)); break;
            }
        }
        return new Frame(W, H, bgra);
    }
}
