using System.Diagnostics;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Ocr;
using Mining.Reader.Ping;

/// <summary>
/// <c>plate-eval &lt;folder&gt; --glyphnet &lt;file&gt; [--ocr on|off]</c>: reads every *.png of a folder with the plate tag
/// reader. A frame with an *.expected.json is labelled (its first ping's number); a frame without one must show no tag.
/// Prints correct / refused / wrong for the labelled frames, every number read on a tagless frame (must be none), and
/// the read time. Exit code 1 when anything wrong was read.
/// </summary>
internal static class PlateEval
{
    public static int Run(string folder, string glyphnet, bool useOcr)
    {
        var net = GlyphNet.TryLoad(glyphnet, out var problem);
        if (net is null) { Console.Error.WriteLine(problem); return 2; }
        ITextReader? ocr = useOcr ? new OcrTextReader() : null;
        var reader = new PlateTagReader(net, ocr);
        int correct = 0, refused = 0, wrong = 0, falseNumbers = 0, labelled = 0, tagless = 0, oneFrame = 0, oneFrameWrong = 0;
        var times = new List<double>();
        foreach (var png in Directory.GetFiles(folder, "*.png").Order(StringComparer.Ordinal))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var frame = FrameLoader.FromPng(png);
            var sw = Stopwatch.StartNew();
            var reads = reader.Read(frame);
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            var name = Path.GetFileNameWithoutExtension(png);
            if (File.Exists(json))
            {
                labelled++;
                var want = Expected.Load(json).Pings.FirstOrDefault()?.Number;
                var hit = reads.FirstOrDefault(r => r.Kind == PingReadKind.Number);
                var number = hit?.Number;
                if (hit is { Confidence: >= Mining.Core.Pipeline.ReadConfirmer.SingleFrameConfidence }) { oneFrame++; if (number != want) oneFrameWrong++; }
                if (number is null) { refused++; Console.WriteLine($"{name}: refused (labelled {want}): {Describe(reads)}"); }
                else if (number == want) correct++;
                else { wrong++; Console.WriteLine($"{name}: WRONG read {number}, labelled {want}"); }
            }
            else
            {
                tagless++;
                if (reads.Any(r => r.Kind == PingReadKind.Number)) { falseNumbers++; Console.WriteLine($"{name}: NUMBER on a tagless frame: {Describe(reads)}"); }
            }
        }
        times.Sort();
        Console.WriteLine($"labelled {labelled}: correct {correct}, refused {refused}, WRONG {wrong}; tagless {tagless}: numbers read {falseNumbers}");
        Console.WriteLine($"clean enough to show off one frame (weakest glyph >= {Mining.Core.Pipeline.ReadConfirmer.SingleFrameConfidence:0.00}): {oneFrame}, of them WRONG {oneFrameWrong}");
        if (times.Count > 0) Console.WriteLine($"read time per frame ms: median {times[times.Count / 2]:0.0}, p90 {times[(int)(times.Count * 0.9)]:0.0}, max {times[^1]:0.0} ({(useOcr ? "with" : "without")} text recognition)");
        (ocr as IDisposable)?.Dispose();
        return wrong + falseNumbers == 0 ? 0 : 1;
    }

    private static string Describe(IReadOnlyList<PingReading> reads) =>
        reads.Count == 0 ? "no marker found" : string.Join("; ", reads.Select(r => $"{r.Kind} '{r.Raw}' {r.Reason} p={r.Confidence:0.00}"));
}
