using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;
using Mining.Reader.Templates;

namespace Mining.Reader.Tests;

/// <summary>The panel's second reader (<see cref="OcrPanelText"/>) and the panel matcher's pruning bound.</summary>
public class PanelOcrTests
{
    /// <summary>Records every image it is given and answers with fixed lines.</summary>
    private sealed class RecordingReader(Func<Frame, IReadOnlyList<OcrLine>> answer) : ITextReader
    {
        public List<Frame> Seen { get; } = [];
        public bool Available => true;
        public string? Warning => null;

        public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep)
        {
            Seen.Add(f);
            return answer(f);
        }
    }

    /// <summary>A dark frame with one bright block (the "ink") inside each region.</summary>
    private static Frame FrameWith(params PixelRect[] ink)
    {
        const int w = 400, h = 200;
        var bgra = new byte[w * h * 4];
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        foreach (var r in ink.Select(r => new PixelRect(r.X + 3, r.Y + 4, r.Width - 6, r.Height - 8)))
            for (var y = r.Y; y < r.Y + r.Height; y++)
                for (var x = r.X; x < r.X + r.Width; x++)
                {
                    var o = (y * w + x) * 4;
                    bgra[o] = bgra[o + 1] = bgra[o + 2] = 240;
                }
        return new Frame(w, h, bgra);
    }

    [Theory]
    [InlineData("597 597", "597")]
    [InlineData("8.41% 8.41%", "8.41%")]
    [InlineData("GOLD (ORE) GOLD (ORE)", "GOLD (ORE)")]
    [InlineData("597597", "")]           // copies run together are not split (a dropped copy would pass as half a number)
    [InlineData("5353", "")]             // e.g. one copy of 5353 read, the other dropped: never "53"
    [InlineData("53 53", "53")]          // words alone cannot tell two copies of 53 from one 5353 cut in two: Read checks positions
    [InlineData("597 598", "")]          // the copies disagree: nothing read
    [InlineData("597", "")]              // one copy read, the other not: nothing read
    [InlineData("", "")]
    public void Consistent_IsTheFirstOfNIdenticalWordRuns(string ocr, string expected) =>
        Assert.Equal(expected, OcrPanelText.Consistent(ocr, 2));

    /// <summary>
    /// "53 53" read over the first copy only (one copy of 5353 cut in two words, the second copy dropped) is nothing;
    /// the same words over both copies are one copy's "53".
    /// </summary>
    [Fact]
    public void RepeatedCrop_CountsOnlyWhenARecognisedLineLiesOverEveryCopy()
    {
        var field = new PixelRect(20, 20, 30, 16);
        var firstCopyOnly = new RecordingReader(f => [new OcrLine("53 53", new PixelRect(0, 0, f.Width / 2, f.Height))]);
        var eachCopy = new RecordingReader(f => [new OcrLine("53", new PixelRect(0, 0, f.Width / 2, f.Height)), new OcrLine("53", new PixelRect(f.Width / 2, 0, f.Width - f.Width / 2, f.Height))]);

        Assert.Equal([""], new OcrPanelText(firstCopyOnly).Read(FrameWith(field), [new PanelOcrItem(field)]));
        Assert.Equal(["53"], new OcrPanelText(eachCopy).Read(FrameWith(field), [new PanelOcrItem(field)]));
    }

    [Theory]
    [InlineData(0, 100, true)]     // one line over both copies
    [InlineData(0, 30, false)]     // over the first copy only
    [InlineData(40, 60, false)]    // over the second copy only
    [InlineData(10, 8, false)]     // over the first copy's margin only, not its text
    public void EveryCopyRead_ByLinePosition(int x, int width, bool expected)
    {
        // Two copies 30 px wide, 6 px apart, from x = 10: middle thirds 20-30 and 56-66.
        Assert.Equal(expected, OcrPanelText.EveryCopyRead([new OcrLine("53 53", new PixelRect(x, 0, width, 10))], 10, 30, 6, 2));
    }

    [Fact]
    public void ShortCrops_AreDrawnTwice_LongOnesOnce_InOneCall()
    {
        // A short field (3 cap heights) and a long one (12), cap height about 10 px (cell rows 16).
        var shortField = new PixelRect(20, 20, 30, 16);
        var longField = new PixelRect(20, 80, 120, 16);
        var reader = new RecordingReader(_ => []);
        var source = new OcrPanelText(reader);

        source.Read(FrameWith(shortField, longField), [new PanelOcrItem(shortField), new PanelOcrItem(longField)]);

        var stacked = Assert.Single(reader.Seen);
        var rowsWithInk = Enumerable.Range(0, stacked.Height).Where(y => Enumerable.Range(0, stacked.Width).Any(x => stacked.Bgra[(y * stacked.Width + x) * 4] > 128)).ToList();
        int InkRuns(int y)
        {
            var runs = 0;
            for (var x = 0; x < stacked.Width; x++)
                if (stacked.Bgra[(y * stacked.Width + x) * 4] > 128 && (x == 0 || stacked.Bgra[(y * stacked.Width + x - 1) * 4] <= 128)) runs++;
            return runs;
        }
        Assert.Equal(2, InkRuns(rowsWithInk.First()));   // the short crop, twice
        Assert.Equal(1, InkRuns(rowsWithInk.Last()));    // the long crop, once
    }

    [Fact]
    public void RepeatedCrop_IsReadOnce_WhenBothCopiesAgree()
    {
        var field = new PixelRect(20, 20, 30, 16);
        var reader = new RecordingReader(f => [new OcrLine("553 553", new PixelRect(0, 0, f.Width, f.Height))]);

        var texts = new OcrPanelText(reader).Read(FrameWith(field), [new PanelOcrItem(field)]);

        Assert.Equal(["553"], texts);
    }

    /// <summary>The profile bound used to skip templates is never below the similarity it stands for.</summary>
    [Fact]
    public void ProfileBound_IsAnUpperBoundOfTheSimilarity()
    {
        var rng = new Random(7);
        var cells = new List<float[]>();
        for (var k = 0; k < 60; k++)
        {
            var cell = new bool[12 + rng.Next(8), 4 + rng.Next(10)];
            for (var r = 0; r < cell.GetLength(0); r++)
                for (var c = 0; c < cell.GetLength(1); c++)
                    cell[r, c] = rng.NextDouble() < 0.4;
            cells.Add(PanelMatcher.Normalize(cell));
        }
        foreach (var a in cells)
            foreach (var b in cells)
                Assert.True(PanelMatcher.Profile.Bound(PanelMatcher.Profile.Of(a), PanelMatcher.Profile.Of(b)) + 1e-5 >= PanelMatcher.Similarity(a, b));
    }
}
