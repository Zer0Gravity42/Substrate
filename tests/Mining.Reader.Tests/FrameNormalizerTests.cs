using System.Text.Json;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;

namespace Mining.Reader.Tests;

public class FrameNormalizerTests
{
    private static Frame Blank(int width, int height) => new(width, height, new byte[width * height * 4]);

    /// <summary>A black frame with one opaque white square.</summary>
    private static Frame WithSquare(int width, int height, int x, int y, int side)
    {
        var f = Blank(width, height);
        for (var row = y; row < y + side; row++)
            for (var col = x; col < x + side; col++)
                Array.Fill(f.Bgra, (byte)255, (row * width + col) * 4, 4);
        return f;
    }

    /// <summary>Brightness-weighted centroid in pixel-centre coordinates.</summary>
    private static (double X, double Y) Centroid(Frame f)
    {
        double sum = 0, sx = 0, sy = 0;
        for (var y = 0; y < f.Height; y++)
            for (var x = 0; x < f.Width; x++)
            {
                var w = f.Bgra[(y * f.Width + x) * 4];
                sum += w; sx += w * x; sy += w * y;
            }
        return (sx / sum, sy / sum);
    }

    [Fact]
    public void Frame_at_reference_height_is_returned_unchanged()
    {
        var f = Blank(64, 2160);

        var n = FrameNormalizer.ToReference(f, 2160);

        Assert.Same(f, n.Frame);
        Assert.Equal(1.0, n.Factor);
    }

    [Fact]
    public void Resize_by_one_returns_the_same_frame()
    {
        var f = Blank(10, 10);
        Assert.Same(f, FrameNormalizer.Resize(f, 1.0));
    }

    [Theory]
    [InlineData(1080, 2.0, 2160)]
    [InlineData(4320, 0.5, 2160)]
    public void Frame_normalises_to_the_reference_height(int height, double factor, int expectedHeight)
    {
        var n = FrameNormalizer.ToReference(Blank(32, height), height);

        Assert.Equal(factor, n.Factor);
        Assert.Equal(expectedHeight, n.Frame.Height);
        Assert.Equal((int)(32 * factor), n.Frame.Width);
    }

    [Fact]
    public void Ultrawide_keeps_its_aspect_ratio()
    {
        var n = FrameNormalizer.ToReference(Blank(5120, 1440), 1440);

        Assert.Equal(7680, n.Frame.Width);
        Assert.Equal(2160, n.Frame.Height);
        Assert.Equal(7680 * 2160 * 4, n.Frame.Bgra.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_ui_height_throws(int uiHeight)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameNormalizer.ToReference(Blank(4, 4), uiHeight));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.5)]
    [InlineData(double.NaN)]
    public void Non_positive_factor_throws(double factor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameNormalizer.Resize(Blank(4, 4), factor));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.667)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void ToSource_maps_back_within_one_pixel_and_rounds_outward(double factor)
    {
        var nf = new NormalizedFrame(Blank(1, 1), factor);
        for (var n = 0; n < 50; n++)
        {
            var normalised = new PixelRect(301 + n, 157 + 3 * n, 47 + n, 23 + 2 * n);
            // The exact (fractional) source edges.
            var left = normalised.X / factor;
            var top = normalised.Y / factor;
            var right = (normalised.X + normalised.Width) / factor;
            var bottom = (normalised.Y + normalised.Height) / factor;

            var back = nf.ToSource(normalised);

            // Outward: never inside the exact edges, and less than 1 px beyond them.
            Assert.InRange(left - back.X, -1e-6, 1 - 1e-9);
            Assert.InRange(top - back.Y, -1e-6, 1 - 1e-9);
            Assert.InRange(back.X + back.Width - right, -1e-6, 1 - 1e-9);
            Assert.InRange(back.Y + back.Height - bottom, -1e-6, 1 - 1e-9);
        }
    }

    [Fact]
    public void ToSource_rounds_a_fractional_rectangle_outward()
    {
        // At 1.5x, normalised (1, 1, 1, 1) is source (0.667, 0.667) .. (1.333, 1.333).
        var back = new NormalizedFrame(Blank(1, 1), 1.5).ToSource(new PixelRect(1, 1, 1, 1));

        Assert.Equal(new PixelRect(0, 0, 2, 2), back);
    }

    [Fact]
    public void ToSource_is_exact_when_the_division_is_exact()
    {
        var back = new NormalizedFrame(Blank(1, 1), 2160.0 / 3240).ToSource(new PixelRect(200, 400, 20, 40));

        Assert.Equal(new PixelRect(300, 600, 30, 60), back);
    }

    [Theory]
    [InlineData(2160, 2160)]
    [InlineData(2160, 1440)]
    [InlineData(2160, 1080)]
    [InlineData(1080, 2160)]
    public void Square_centroid_survives_resize(int fromHeight, int toHeight)
    {
        var f = WithSquare(300, fromHeight, 137, 611, 20);
        var factor = (double)toHeight / fromHeight;
        var (cx, cy) = Centroid(f);

        var r = FrameNormalizer.Resize(f, factor);
        var (rx, ry) = Centroid(r);

        Assert.Equal(toHeight, r.Height);
        Assert.InRange(rx, (cx + 0.5) * factor - 0.5 - 1, (cx + 0.5) * factor - 0.5 + 1);
        Assert.InRange(ry, (cy + 0.5) * factor - 0.5 - 1, (cy + 0.5) * factor - 0.5 + 1);
    }

    [Fact]
    public void Odd_factor_rounds_the_size_with_a_minimum_of_one()
    {
        Assert.Equal((7, 2), Size(FrameNormalizer.Resize(Blank(10, 3), 0.667)));
        Assert.Equal((1, 1), Size(FrameNormalizer.Resize(Blank(3, 1), 0.01)));
        static (int, int) Size(Frame f) => (f.Width, f.Height);
    }

    [Fact]
    public void Shrinking_a_flat_colour_keeps_the_colour()
    {
        var f = Blank(9, 9);
        for (var i = 0; i < f.Bgra.Length; i += 4) { f.Bgra[i] = 10; f.Bgra[i + 1] = 120; f.Bgra[i + 2] = 200; f.Bgra[i + 3] = 255; }

        var r = FrameNormalizer.Resize(f, 0.37);

        for (var i = 0; i < r.Bgra.Length; i += 4)
            Assert.Equal(new byte[] { 10, 120, 200, 255 }, r.Bgra[i..(i + 4)]);
    }

    // ---- decorators ----

    private sealed class FakePingReader(PixelRect rect) : IPingReader
    {
        public (int W, int H)? Seen;
        public IReadOnlyList<PingReading> Read(Frame f)
        {
            Seen = (f.Width, f.Height);
            return [new PingReading(PingReadKind.Number, rect, 3200, "3200", 0.9)];
        }
    }

    private sealed class FakePanelReader(PixelRect bounds, PixelRect badge, PixelRect row) : IPanelReader
    {
        public (int W, int H)? Seen;
        public PanelReading? Read(Frame f)
        {
            Seen = (f.Width, f.Height);
            return new PanelReading(bounds, 1000, 10, 1, Badge.Easy, badge, 30.5,
                [new CompositionRow(40, "BEXALITE (RAW)", 512, row)], 0.8);
        }
    }

    [Fact]
    public void Ping_decorator_reads_the_normalised_frame_and_maps_back()
    {
        var inner = new FakePingReader(new PixelRect(200, 100, 40, 20));
        var reader = new ScaleAwarePingReader(inner);

        var result = reader.Read(Blank(960, 1080));

        Assert.Equal((1920, 2160), inner.Seen);
        var p = Assert.Single(result);
        Assert.Equal(new PixelRect(100, 50, 20, 10), p.Bounds);
        Assert.Equal((PingReadKind.Number, 3200, "3200", 0.9), (p.Kind, p.Number, p.Raw, p.Confidence));
    }

    [Fact]
    public void Ping_decorator_uses_the_given_ui_height_for_a_crop()
    {
        // A 400x300 crop of a 4320-high screen: factor 0.5.
        var inner = new FakePingReader(new PixelRect(10, 10, 10, 10));
        var reader = new ScaleAwarePingReader(inner, _ => 4320);

        var p = Assert.Single(reader.Read(Blank(400, 300)));

        Assert.Equal((200, 150), inner.Seen);
        Assert.Equal(new PixelRect(20, 20, 20, 20), p.Bounds);
    }

    [Fact]
    public void Panel_decorator_maps_every_rectangle_back()
    {
        var inner = new FakePanelReader(new PixelRect(300, 600, 900, 1200), new PixelRect(330, 630, 60, 30), new PixelRect(330, 900, 600, 45));
        var reader = new ScaleAwarePanelReader(inner, _ => 1440);

        var p = reader.Read(Blank(2560, 1440));

        Assert.Equal((3840, 2160), inner.Seen);
        Assert.NotNull(p);
        Assert.Equal(new PixelRect(200, 400, 600, 800), p.Bounds);
        Assert.Equal(new PixelRect(220, 420, 40, 20), p.BadgeBounds);
        var row = Assert.Single(p.Rows);
        Assert.Equal(new PixelRect(220, 600, 400, 30), row.Bounds);
        Assert.Equal((40.0, "BEXALITE (RAW)", 512), (row.Percent, row.OreText, row.Quality));
        Assert.Equal((1000.0, 30.5, Badge.Easy, 0.8), (p.MassKg, p.TotalScu, p.Badge, p.MinConfidence));
    }

    [Fact]
    public void Decorators_return_nothing_for_a_tiny_frame()
    {
        var pingInner = new FakePingReader(new PixelRect(0, 0, 1, 1));
        var panelInner = new FakePanelReader(default, default, default);

        Assert.Empty(new ScaleAwarePingReader(pingInner).Read(Blank(1, 1)));
        Assert.Null(new ScaleAwarePanelReader(panelInner).Read(Blank(1, 1)));
        Assert.Null(pingInner.Seen);
        Assert.Null(panelInner.Seen);
    }

    [Fact]
    public void Decorators_return_nothing_for_a_non_positive_ui_height()
    {
        Assert.Empty(new ScaleAwarePingReader(new FakePingReader(default), _ => 0).Read(Blank(64, 64)));
        Assert.Null(new ScaleAwarePanelReader(new FakePanelReader(default, default, default), _ => -1).Read(Blank(64, 64)));
    }

    // ---- Expected.ScreenHeight ----

    private static Expected LoadJson(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"evl-{Guid.NewGuid():N}.expected.json");
        File.WriteAllText(path, json);
        try { return Expected.Load(path); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Expected_with_screen_height_round_trips()
    {
        var e = LoadJson("""{ "screenHeight": 1440, "pings": [ { "kind": "number", "number": 3200 } ] }""");
        Assert.Equal(1440, e.ScreenHeight);

        var json = JsonSerializer.Serialize(e, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Contains("\"screenHeight\":1440", json);
        var again = LoadJson(json);

        Assert.Equal(1440, again.ScreenHeight);
        Assert.Equal(new ExpectedPing("number", 3200), Assert.Single(again.Pings));
    }

    [Fact]
    public void Expected_without_screen_height_round_trips_as_null()
    {
        var e = LoadJson("""{ "pings": [] }""");
        Assert.Null(e.ScreenHeight);

        var again = LoadJson(JsonSerializer.Serialize(e, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        Assert.Null(again.ScreenHeight);
        Assert.Empty(again.Pings);
    }

    // ---- ReaderEval --resample ----

    [Fact]
    public void Resample_heights_parse()
    {
        Assert.Equal([2160, 1440, 1080], Resampling.ParseHeights("2160,1440,1080"));
        Assert.Equal([1080], Resampling.ParseHeights(" 1080 "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("2160,,1080")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-1080")]
    public void Bad_resample_heights_throw(string spec)
    {
        Assert.Throws<FormatException>(() => Resampling.ParseHeights(spec));
    }

    [Fact]
    public void Resample_shrinks_the_frame_and_the_screen_height_together()
    {
        var (frame, screenHeight) = Resampling.ResampleCase(Blank(3840, 2160), null, 1080);

        Assert.Equal((1920, 1080, 1080), (frame.Width, frame.Height, screenHeight));
    }

    [Fact]
    public void Resample_of_a_crop_scales_by_the_screen_height()
    {
        // A 400x300 crop of a 2160 screen resampled to 1440: factor 2/3.
        var (frame, screenHeight) = Resampling.ResampleCase(Blank(400, 300), 2160, 1440);

        Assert.Equal((267, 200, 1440), (frame.Width, frame.Height, screenHeight));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(2160)]
    public void Resample_never_enlarges(int target)
    {
        var f = Blank(2560, 1440);

        var (frame, screenHeight) = Resampling.ResampleCase(f, 1440, target);

        Assert.Same(f, frame);
        Assert.Equal(1440, screenHeight);
    }

    [Fact]
    public void The_same_frame_at_the_same_ui_height_is_normalised_once_for_the_ping_and_panel_readers()
    {
        var f = Blank(1920, 1080);

        var first = FrameNormalizer.ToReference(f, 1080);
        var second = FrameNormalizer.ToReference(f, 1080);

        Assert.Same(first, second);
        Assert.Equal(3840, first.Frame.Width);
    }

    [Fact]
    public void A_different_frame_or_ui_height_is_normalised_afresh()
    {
        var a = Blank(1920, 1080);
        var b = Blank(1920, 1080);

        var first = FrameNormalizer.ToReference(a, 1080);

        Assert.NotSame(first, FrameNormalizer.ToReference(b, 1080));
        Assert.NotSame(FrameNormalizer.ToReference(b, 1080), FrameNormalizer.ToReference(b, 1440));
    }}

/// <summary>The scale wrapper passes the pipeline's rest permission and the reader's rest through.</summary>
public class ScaleAwarePanelRestTests
{
    private sealed class Paced : IPacedPanelReader
    {
        public bool MayRest { get; set; } = true;
        public bool LastLookRested { get; set; }
        public PanelReading? Read(Frame f) => null;
    }

    [Fact]
    public void The_wrapper_forwards_may_rest_and_last_look_rested()
    {
        var inner = new Paced();
        IPacedPanelReader wrapper = new ScaleAwarePanelReader(inner, _ => 2160);
        wrapper.MayRest = false;
        Assert.False(inner.MayRest);
        inner.LastLookRested = true;
        Assert.Null(wrapper.Read(new Frame(64, 64, new byte[64 * 64 * 4])));
        Assert.True(wrapper.LastLookRested);
    }
}
