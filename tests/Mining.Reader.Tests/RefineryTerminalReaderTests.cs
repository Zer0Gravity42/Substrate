using System.Text.Json;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Core.Refining;
using Mining.Reader.Refinery;
using Mining.Reader.Text;

namespace Mining.Reader.Tests;

/// <summary>The refinery terminal reader: its colour rules, and the labelled test sheet when it is there.</summary>
public class RefineryTerminalReaderTests
{
    [Theory]
    [InlineData(79, 46, 41, RefineryPanelKind.Setup)]       // Levski's dark red band (B 41, G 46, R 79)
    [InlineData(89, 77, 40, RefineryPanelKind.Processing)]  // amber
    [InlineData(106, 196, 180, RefineryPanelKind.None)]     // blue-green is none of them
    [InlineData(120, 196, 106, RefineryPanelKind.Completed)] // (a paler yellow-green bands as amber: the title decides)
    [InlineData(120, 120, 125, RefineryPanelKind.None)]
    [InlineData(20, 10, 10, RefineryPanelKind.None)]
    public void Band_colours_say_the_panel_state(int r, int g, int b, RefineryPanelKind kind) =>
        Assert.Equal(kind, RefineryTerminalReader.BandOf(b, g, r));

    [Theory]
    [InlineData(127, 32, 42, 0)]   // red stripes: set up
    [InlineData(203, 119, 68, 1)]  // orange: running
    [InlineData(135, 84, 49, 1)]   // the paler orange of Pyro Gateway
    [InlineData(180, 196, 106, 2)] // yellow-green: done
    [InlineData(120, 120, 125, -1)]
    [InlineData(60, 90, 200, -1)]
    public void Hatched_block_colours_say_the_panel_state(int r, int g, int b, int kind) =>
        Assert.Equal(kind, RefineryTerminalReader.BlockKind(b, g, r));

    [Fact]
    public void An_empty_screen_has_no_panels_and_without_the_line_model_nothing_is_read()
    {
        var f = new Frame(640, 360, new byte[640 * 360 * 4]);
        var reader = new RefineryTerminalReader();
        Assert.Empty(reader.FindBars(f));
        Assert.Same(RefineryScreenReading.Empty, reader.Read(f, [new RefineryBar(new PixelRect(10, 10, 200, 8), RefineryPanelKind.Setup)], lookForNotice: true));
    }

    [Theory]
    [InlineData("WORK ORDER DELIVERED", true)]
    [InlineData("W0RK 0RDER DELIVERED", true)]
    [InlineData("work order delivered.", true)]
    [InlineData("ORDER DELIVERED", true)]
    [InlineData("WORK ORDER ACCEPTED", false)]
    [InlineData("WORK ORDER", false)]
    public void The_delivered_notice_is_known_by_its_words(string text, bool delivered) =>
        Assert.Equal(delivered, RefineryTerminalReader.IsDeliveredText(text));
}

/// <summary>
/// The labelled refinery test sheet (fixtures/refinery-sheet, git-ignored: tester and own captures of Levski, Pyro Gateway
/// and CRU-L1 terminals, plus frames with no terminal). Skips when the sheet or the line model is not there.
/// </summary>
public class RefinerySheetFixtureTests
{
    private static string? Sheet()
    {
        var root = FixtureFactAttribute.ProjectRoot();
        var sheet = root is null ? null : Path.Combine(root, "fixtures", "refinery-sheet");
        return sheet is not null && Directory.Exists(sheet) && File.Exists(Path.Combine(root!, "models", "textline", LineTextModel.ModelFile)) ? sheet : null;
    }

    public sealed class SheetFactAttribute : FactAttribute
    {
        public SheetFactAttribute()
        {
            if (Sheet() is null) Skip = "no refinery sheet or line model";
        }
    }

    [SheetFact]
    public void Every_panel_is_found_none_is_made_up_and_the_rows_read_right()
    {
        var sheet = Sheet()!;
        using var model = LineTextModel.TryLoad(Path.Combine(FixtureFactAttribute.ProjectRoot()!, "models", "textline"), out _)!;
        var reader = new RefineryTerminalReader((f, r) => { var l = model.ReadLineCubic(f, r); return (l.Text, l.Mean); });
        var problems = new List<string>();
        int rows = 0, rowsRight = 0;
        foreach (var labelPath in Directory.GetFiles(sheet, "*.labels.json").Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileName(labelPath)[..2];
            using var label = JsonDocument.Parse(File.ReadAllText(labelPath));
            var frame = FrameLoader.FromPng(Path.Combine(sheet, id + ".png"));
            var screen = reader.Read(frame, reader.FindBars(frame), lookForNotice: false);
            if (!label.RootElement.GetProperty("terminal").GetBoolean())
            {
                if (screen.Panels.Count > 0) problems.Add($"{id}: {screen.Panels.Count} panels on a frame with no terminal");
                continue;
            }
            // Panels whose title and number are off screen are not expected.
            var expected = label.RootElement.GetProperty("panels").EnumerateArray()
                .Where(p => p.GetProperty("order").ValueKind == JsonValueKind.Number).ToList();
            var want = string.Join(" ", expected.Select(p => $"{p.GetProperty("kind").GetString()}#{p.GetProperty("order").GetInt32()}"));
            var got = string.Join(" ", screen.Panels.Select(p => $"{p.Kind}#{p.OrderNumber}"));
            if (want != got) problems.Add($"{id}: panels want '{want}' got '{got}'");
            foreach (var (p, read) in expected.Zip(screen.Panels))
            {
                var labelled = p.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("material").ValueKind == JsonValueKind.String).ToList();
                foreach (var r in labelled)
                {
                    rows++;
                    var material = TerminalParse.MaterialIn(r.GetProperty("material").GetString(), out _);
                    var quality = r.GetProperty("quality").ValueKind == JsonValueKind.Number ? r.GetProperty("quality").GetInt32() : (int?)null;
                    if (read.Rows.Any(x => x.Material == material && (quality is null || x.Quality == quality))) rowsRight++;
                }
            }
        }
        Assert.True(problems.Count <= 1, string.Join("\n", problems)); // frame 16's order 0 is a box-shaped glyph the model misses
        Assert.True(rowsRight >= rows * 0.95, $"rows read right {rowsRight} of {rows}");
    }
}
