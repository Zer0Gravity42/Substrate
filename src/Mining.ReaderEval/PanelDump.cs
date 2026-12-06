using Mining.Core.Pipeline;
using Mining.Reader.Panel;

namespace Mining.ReaderEval;

/// <summary>Prints what the panel locator finds in a normalised frame: header, rule and each line's glyphs.</summary>
internal static class PanelDump
{
    public static void Print(Frame f, bool cells)
    {
        if (Environment.GetEnvironmentVariable("DUMP_PIX") is { } pix)
        {
            var n = pix.Split(',').Select(int.Parse).ToArray();
            for (var y = n[1]; y < n[1] + n[3]; y++)
            {
                Console.Write($"{y,5} ");
                for (var x = n[0]; x < n[0] + n[2]; x++)
                {
                    var o = (y * f.Width + x) * 4;
                    Console.Write($"{f.Bgra[o + 2]:x2}{f.Bgra[o + 1]:x2}{f.Bgra[o]:x2} ");
                }
                Console.WriteLine();
            }
            return;
        }
        var a = PanelLocator.Analyse(f);
        Console.WriteLine($"{a.ComponentCount} components");
        if (Environment.GetEnvironmentVariable("DUMP_REGION") is { } region)
        {
            var n = region.Split(',').Select(int.Parse).ToArray();
            foreach (var c in a.ComponentsIn(n[0], n[1], n[2], n[3]))
                Console.WriteLine($"  comp {c}");
        }
        // The reader's own search range (the app's), not the narrow default: the Argo's header is 18 px at FOV 85.
        var panels = PanelLocator.Find(a, Mining.Reader.Panel.TemplatePanelReader.SearchMinScale * Mining.Reader.Panel.TemplatePanelReader.ReferenceCapHeight,
            Mining.Reader.Panel.TemplatePanelReader.SearchMaxScale * Mining.Reader.Panel.TemplatePanelReader.ReferenceCapHeight);
        Console.WriteLine($"{panels.Count} panel(s)");
        foreach (var p in panels)
        {
            Console.WriteLine($"panel {p.Bounds}  header H={p.GlyphHeight} {p.Header.Bounds}  rule {p.Rule}");
            foreach (var line in new[] { p.Header }.Concat(p.Lines))
            {
                Console.WriteLine($"  line top {line.Top} h {line.Height} x {line.Bounds.X}: {line.Glyphs.Count} glyphs  "
                    + string.Concat(line.Glyphs.Select(g => (g.SpaceBefore ? " " : "") + g.Bounds.Width.ToString() + "|")));
                if (Environment.GetEnvironmentVariable("DUMP_SET") is { } setFolder)
                {
                    var text = new PanelText(Mining.Reader.Templates.TemplateSet.Load(setFolder), TemplatePanelReader.ConfidenceFloor, TemplatePanelReader.AmbiguityMargin);
                    Console.WriteLine("    read: " + PanelText.Describe(text.Read(line)));
                    Console.WriteLine("    " + text.Explain(line));
                }
                if (!cells) continue;
                var rows = line.Glyphs[0].Cell.GetLength(0);
                for (var r = 0; r < rows; r++)
                    Console.WriteLine("    " + string.Join(" ", line.Glyphs.Select(g =>
                        new string(Enumerable.Range(0, g.Cell.GetLength(1)).Select(c => g.Cell[r, c] ? '#' : '.').ToArray()))));
            }
        }
    }
}
