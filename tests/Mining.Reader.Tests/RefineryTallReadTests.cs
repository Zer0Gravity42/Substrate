using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Refinery;

namespace Mining.Reader.Tests;

/// <summary>
/// The Windows recogniser enlarges what it reads three times only while the piece stays under its size limit. A whole
/// terminal panel (664 x 1332 px at 4K) is over it, so it was read at 1x and the small table numbers came out wrong
/// (first real captures, 2026-12-07). The panel is read in overlapping slices instead.
/// </summary>
public class RefineryTallReadTests
{
    private static readonly PixelRect Panel = new(1000, 400, 664, 1332);

    private sealed class SlicingText(IReadOnlyList<OcrLine> lines) : ITextReader
    {
        public List<PixelRect> Asked { get; } = [];
        public bool Available => true;
        public string? Warning => null;

        // Like the real thing: the lines inside the piece, those crossing its edge cut off at it.
        public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep)
        {
            Asked.Add(region);
            var found = new List<OcrLine>();
            foreach (var l in lines)
            {
                var x0 = Math.Max(l.Bounds.X, region.X);
                var y0 = Math.Max(l.Bounds.Y, region.Y);
                var x1 = Math.Min(l.Bounds.X + l.Bounds.Width, region.X + region.Width);
                var y1 = Math.Min(l.Bounds.Y + l.Bounds.Height, region.Y + region.Height);
                if (x1 > x0 && y1 > y0) found.Add(new OcrLine(l.Text, new PixelRect(x0, y0, x1 - x0, y1 - y0)));
            }
            return found;
        }
    }

    private static OcrLine Line(string text, int y, int h = 20) => new(text, new PixelRect(1020, y, 200, h));

    [Fact]
    public void No_slice_is_taller_than_the_recogniser_can_enlarge_and_the_slices_cover_the_panel()
    {
        var text = new SlicingText([]);
        RefineryTerminalReader.ReadTall(text, new Frame(1, 1, new byte[4]), Panel);

        Assert.All(text.Asked, r => Assert.True(r.Height <= 0.6 * Panel.Width + 1, $"slice {r} is too tall"));
        Assert.Equal(Panel.Y, text.Asked.Min(r => r.Y));
        Assert.Equal(Panel.Y + Panel.Height, text.Asked.Max(r => r.Y + r.Height));
        for (var i = 1; i < text.Asked.Count; i++)
            Assert.True(text.Asked[i].Y < text.Asked[i - 1].Y + text.Asked[i - 1].Height, "slices must overlap");
    }

    [Fact]
    public void A_line_is_read_once_whole_wherever_it_stands_even_across_a_slice_edge()
    {
        // Every 35 px a line, so some stand in an overlap and some across an edge.
        var all = Enumerable.Range(0, 36).Select(i => Line($"LINE {i}", 410 + i * 35)).ToList();
        var text = new SlicingText(all);

        var read = RefineryTerminalReader.ReadTall(text, new Frame(1, 1, new byte[4]), Panel);

        Assert.Equal(all.Select(l => l.Text).Order().ToList(), read.Select(l => l.Text).Order().ToList());
        Assert.All(read, l => Assert.Equal(20, l.Bounds.Height)); // none of them cut
    }

    [Fact]
    public void A_tall_value_at_the_edge_of_a_slice_is_kept_whole()
    {
        var big = Line("3h 31m", 960, h: 46);
        var read = RefineryTerminalReader.ReadTall(new SlicingText([big]), new Frame(1, 1, new byte[4]), Panel);
        Assert.Equal([big], read);
    }
}
