using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Panel;
using Mining.Reader.Text;

namespace Mining.ReaderEval;

/// <summary>
/// panel-lines &lt;name.panel.txt&gt;... [--line-model &lt;folder&gt;]: the Gatac line reader (LinePanelReader) on labelled
/// frames, each value against its label (mass, resistance, instability, SCU, and per row share, ore and quality), the
/// panel's validation, and the time per panel.
/// </summary>
public static class PanelLinesEval
{
    public static int Run(IReadOnlyList<string> labelFiles, string modelFolder)
    {
        using var model = LineTextModel.TryLoad(modelFolder, out var warning);
        if (model is null) { Console.WriteLine(warning); return 2; }
        var reader = new LinePanelReader(model, OreCatalog.Default);
        int right = 0, wrong = 0, missing = 0, valid = 0, panels = 0;
        var ms = new List<double>();
        var warm = new List<double>();
        foreach (var file in labelFiles)
        {
            var labels = File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var png = Path.ChangeExtension(Path.ChangeExtension(file, null), ".png");
            var frame = FrameLoader.FromPng(png);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = reader.Read(frame);
            ms.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            var again = reader.Read(frame);
            warm.Add(sw.Elapsed.TotalMilliseconds);
            Console.WriteLine($"{Path.GetFileName(png)} ({ms[^1]:0} ms, again {warm[^1]:0} ms, analysis {reader.LastLocateMs:0} ms{(again?.MassKg == r?.MassKg ? "" : ", DIFFERS")})");
            if (r is null) { Console.WriteLine("  no panel"); missing += labels.Count; continue; }
            panels++;
            void Check(string what, string expected, string? got)
            {
                var ok = got == expected;
                if (got is null) missing++; else if (ok) right++; else wrong++;
                if (!ok) Console.WriteLine($"  {what}: label '{expected}' read '{got ?? "(none)"}'");
            }
            string? F(double? v, string format) => v?.ToString(format, CultureInfo.InvariantCulture);
            string? Value(string prefix) => labels.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].Trim();
            if (Value("MASS:") is { } m) Check("mass", m, F(r.MassKg, "0"));
            if (Value("RESISTANCE:") is { } res) Check("resistance", res.TrimEnd('%'), F(r.ResistancePct, "0"));
            if (Value("INSTABILITY:") is { } ins) Check("instability", ins, F(r.Instability, "0.00"));
            if (Value("COMPOSITION") is { } comp) Check("scu", comp.Replace("SCU", "").Trim(), F(r.TotalScu, "0.00"));
            var rowLabels = labels.SkipWhile(l => !l.StartsWith("COMPOSITION", StringComparison.Ordinal)).Skip(1).ToList();
            for (var i = 0; i < rowLabels.Count; i++)
            {
                var parts = rowLabels[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var row = i < r.Rows.Count ? r.Rows[i] : null;
                Check($"row {i + 1} share", parts[0].TrimEnd('%'), F(row?.Percent, "0.00"));
                var labelOre = OreCatalog.Default.ResolvePanelName(string.Join(" ", parts.Skip(1).Take(parts.Length - 2)));
                var gotOre = row is null ? (ResolvedName?)null : OreCatalog.Default.ResolvePanelName(row.OreText);
                Check($"row {i + 1} ore", labelOre.IsInert ? "inert" : labelOre.Ore?.Name ?? "?",
                    gotOre is null ? null : gotOre.Value.IsInert ? "inert" : gotOre.Value.Ore?.Name ?? row!.OreText);
                Check($"row {i + 1} quality", parts[^1], row?.Quality.ToString(CultureInfo.InvariantCulture));
            }
            var v = PanelValidator.Validate(r, OreCatalog.Default);
            if (v.IsValid) valid++;
            Console.WriteLine($"  validation: {(v.IsValid ? "valid" : v.Reason)}");
            if (!v.IsValid || wrong > 0)
                foreach (var t in reader.LastTexts) Console.WriteLine("    | " + string.Join(" | ", t));
        }
        Console.WriteLine($"fields right {right}, wrong {wrong}, not read {missing}; panels found {panels}/{labelFiles.Count}, valid {valid}; ms per panel median {ms.Order().ElementAtOrDefault(ms.Count / 2):0}, the same frame again {warm.Order().ElementAtOrDefault(warm.Count / 2):0}");
        return 0;
    }
}
