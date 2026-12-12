using System.Globalization;
using System.Text.Json;
using Mining.Core.Refining;
using Mining.Reader;
using Mining.Reader.Refinery;
using Mining.Reader.Text;

namespace Mining.ReaderEval;

/// <summary>
/// The refinery test sheet: every NN.png in a folder read by the refinery terminal reader and scored, field by field,
/// against NN.labels.json beside it. A field labelled null is not scored. Frames without a terminal must read no panel.
/// Usage: refinery-sheet &lt;folder&gt; [--line-model &lt;folder&gt;] [--trace NN] [--only NN,NN]
/// </summary>
internal static class RefineryEval
{
    private sealed class Tally
    {
        public readonly SortedDictionary<string, (int Right, int Total)> Fields = new(StringComparer.Ordinal);
        public readonly List<string> Misses = [];

        public void Score(string frame, string field, bool right, string detail)
        {
            Fields.TryGetValue(field, out var t);
            Fields[field] = (t.Right + (right ? 1 : 0), t.Total + 1);
            if (!right) Misses.Add($"{frame} {field}: {detail}");
        }
    }

    public static int Run(string[] args)
    {
        string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var folder = args[1];
        var lineFolder = Opt("--line-model") ?? Path.Combine(AppContext.BaseDirectory, "models", "textline");
        using var model = LineTextModel.TryLoad(lineFolder, out var warning);
        if (model is null)
        {
            Console.Error.WriteLine($"no line model in {lineFolder}: {warning}");
            return 2;
        }
        var trace = Opt("--trace");
        var only = Opt("--only")?.Split(',').ToHashSet();
        var cubic = !args.Contains("--bilinear");
        var reader = new RefineryTerminalReader((f, r) => { var l = cubic ? model.ReadLineCubic(f, r) : model.ReadLine(f, r); return (l.Text, l.Mean); });
        var tally = new Tally();
        var ms = new List<double>();
        foreach (var png in Directory.GetFiles(folder, "*.png").Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileNameWithoutExtension(png);
            if (only is not null && !only.Contains(id)) continue;
            var labelPath = Path.Combine(folder, id + ".labels.json");
            if (!File.Exists(labelPath)) continue;
            using var label = JsonDocument.Parse(File.ReadAllText(labelPath));
            var frame = FrameLoader.FromPng(png);
            reader.Trace = trace == id ? Console.WriteLine : null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var bars = reader.FindBars(frame);
            var screen = reader.Read(frame, bars, lookForNotice: true);
            ms.Add(clock.Elapsed.TotalMilliseconds);
            if (trace == id)
                foreach (var b in bars) Console.WriteLine($"bar {b.Kind} {b.Theme} {b.Bar.X},{b.Bar.Y} {b.Bar.Width}x{b.Bar.Height}");
            Score(id, label.RootElement, screen, tally);
            Console.WriteLine($"{id}: bars {bars.Count}, panels {string.Join(" ", screen.Panels.Select(p => $"{p.Kind}#{p.OrderNumber}[{p.Rows.Count}]"))}, station '{screen.StationText}', capacity {screen.Capacity}, workload {screen.Workload} ({clock.ElapsedMilliseconds} ms)");
        }
        Console.WriteLine();
        int right = 0, total = 0;
        foreach (var (field, (r, t)) in tally.Fields)
        {
            Console.WriteLine($"{field,-14} {r,4} / {t,-4} {100.0 * r / Math.Max(1, t),6:0.0}%");
            right += r;
            total += t;
        }
        Console.WriteLine($"{"ALL",-14} {right,4} / {total,-4} {100.0 * right / Math.Max(1, total),6:0.0}%");
        if (ms.Count > 0) Console.WriteLine($"time: median {ms.Order().ElementAt(ms.Count / 2):0} ms, max {ms.Max():0} ms");
        Console.WriteLine();
        foreach (var m in tally.Misses) Console.WriteLine("MISS " + m);
        return 0;
    }

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>The best left-to-right pairing of two lists (skips allowed) by a score, as index pairs.</summary>
    private static List<(int A, int B)> Align(int na, int nb, Func<int, int, int> score)
    {
        var best = new int[na + 1, nb + 1];
        for (var i = na - 1; i >= 0; i--)
            for (var j = nb - 1; j >= 0; j--)
            {
                var s = score(i, j);
                best[i, j] = Math.Max(Math.Max(best[i + 1, j], best[i, j + 1]), s > 0 ? s + best[i + 1, j + 1] : 0);
            }
        var pairs = new List<(int, int)>();
        int a = 0, b = 0;
        while (a < na && b < nb)
        {
            var s = score(a, b);
            if (s > 0 && best[a, b] == s + best[a + 1, b + 1]) { pairs.Add((a, b)); a++; b++; }
            else if (best[a, b] == best[a + 1, b]) a++;
            else b++;
        }
        return pairs;
    }

    private static void Score(string id, JsonElement label, RefineryScreenReading screen, Tally t)
    {
        if (Bool(label, "terminal") != true)
        {
            t.Score(id, "no-terminal", screen.Panels.Count == 0, $"read {screen.Panels.Count} panels on a frame with no terminal");
            return;
        }
        // A panel whose title and order are off screen cannot be read: not expected.
        var labelled = label.GetProperty("panels").EnumerateArray()
            .Where(p => !(Bool(p, "partial") == true && Int(p, "order") is null)).ToList();
        var read = screen.Panels;
        RefineryPanelKind KindOf(JsonElement p) => Enum.Parse<RefineryPanelKind>(Str(p, "kind")!);
        var pairs = Align(labelled.Count, read.Count, (i, j) =>
            KindOf(labelled[i]) != read[j].Kind ? 0 : 1 + (Int(labelled[i], "order") == read[j].OrderNumber ? 2 : 0));
        var matched = pairs.ToDictionary(p => p.A, p => p.B);
        t.Score(id, "x-extra-panel", read.Count <= labelled.Count, $"read {read.Count} panels, {labelled.Count} labelled");
        for (var i = 0; i < labelled.Count; i++)
        {
            var lp = labelled[i];
            var name = $"panel {i + 1} ({Str(lp, "kind")})";
            t.Score(id, "panel", matched.ContainsKey(i), $"{name} not read");
            if (!matched.TryGetValue(i, out var j)) continue;
            var rp = read[j];
            void Field(string field, double? want, double got, double tol = 0.001)
            {
                if (want is null) return;
                t.Score(id, field, Math.Abs(want.Value - got) <= tol, $"{name} want {want.Value.ToString(CultureInfo.InvariantCulture)} got {got.ToString(CultureInfo.InvariantCulture)}");
            }
            Field("order", Int(lp, "order"), rp.OrderNumber);
            if (Str(lp, "method") is { } method)
                t.Score(id, "method", TerminalParse.MethodIn(method) == rp.Method, $"{name} want {method} got '{rp.Method}' ('{rp.MethodText}')");
            Field("manifest", Int(lp, "manifest"), rp.Manifest);
            Field("toRefine", Int(lp, "toRefine"), rp.ToRefine);
            Field("cost", Num(lp, "cost"), rp.Cost, 0.005);
            Field("seconds", Int(lp, "seconds"), rp.Seconds);
            Field("yieldSoFar", Num(lp, "yieldSoFar"), rp.YieldSoFar, 0.005);
            var lrows = lp.GetProperty("rows").EnumerateArray().Where(r => Str(r, "material") is not null).ToList();
            string Mat(JsonElement r) => TerminalParse.MaterialIn(Str(r, "material"), out _);
            var rowPairs = Align(lrows.Count, rp.Rows.Count, (a, b) =>
                (Mat(lrows[a]) == rp.Rows[b].Material ? 2 : 0) + (Int(lrows[a], "quality") == rp.Rows[b].Quality ? 1 : 0));
            var rowMatch = rowPairs.ToDictionary(p => p.A, p => p.B);
            for (var a = 0; a < lrows.Count; a++)
            {
                var lr = lrows[a];
                var rowName = $"{name} row {a + 1} {Str(lr, "material")}";
                t.Score(id, "row", rowMatch.ContainsKey(a), $"{rowName} not read");
                if (!rowMatch.TryGetValue(a, out var b)) continue;
                var rr = rp.Rows[b];
                t.Score(id, "material", Mat(lr) == rr.Material, $"{rowName} got '{rr.Material}' ('{rr.Text}')");
                void RowField(string field, int? want, int got)
                {
                    if (want is null) return;
                    t.Score(id, field, want == got, $"{rowName} {field} want {want} got {got}");
                }
                RowField("quality", Int(lr, "quality"), rr.Quality);
                RowField("quantity", Int(lr, "quantity"), rr.Quantity);
                RowField("yield", Int(lr, "yield"), rr.Yield);
                RowField("toDo", Int(lr, "toDo"), rr.ToDo);
                RowField("done", Int(lr, "done"), rr.Done);
            }
        }
        if (Str(label, "station") is { } station)
        {
            var want = TerminalParse.Letters(station);
            var got = TerminalParse.Letters(screen.StationText);
            t.Score(id, "station", TerminalParse.EditDistance(want, got) <= 1, $"want {station} got '{screen.StationText}'");
        }
        if (Int(label, "capacity") is { } capacity) t.Score(id, "capacity", capacity == screen.Capacity, $"want {capacity} got {screen.Capacity}");
        if (Int(label, "workload") is { } workload) t.Score(id, "workload", workload == screen.Workload, $"want {workload} got {screen.Workload}");
        if (Bool(label, "delivered") is { } delivered) t.Score(id, "delivered", delivered == screen.Delivered, $"want {delivered} got {screen.Delivered}");
    }
}
