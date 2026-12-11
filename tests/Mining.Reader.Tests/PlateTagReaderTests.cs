using System.Buffers.Binary;
using System.Text.Json;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;

namespace Mining.Reader.Tests;

/// <summary>Skips unless <c>models/glyphnet.bin</c> (git-ignored, trained locally) and the Python parity vectors exist.</summary>
public sealed class PlateModelFactAttribute : FactAttribute
{
    public static string? Weights()
    {
        var root = FixtureFactAttribute.ProjectRoot();
        var p = root is null ? null : Path.Combine(root, "models", "glyphnet.bin");
        return p is not null && File.Exists(p) ? p : null;
    }

    public const string ParityFile = @"C:\MiningTraining\ml\glyphnet-parity.json";

    public PlateModelFactAttribute()
    {
        if (Weights() is null || !File.Exists(ParityFile)) Skip = "no trained glyph network (models/glyphnet.bin) or parity vectors";
    }
}

/// <summary>Opt-in: reads the labelled frames of the folder named by MINING_PLATE_FRAMES (png + .expected.json).</summary>
public sealed class PlateFramesFactAttribute : FactAttribute
{
    public static string? Folder() => Environment.GetEnvironmentVariable("MINING_PLATE_FRAMES") is { Length: > 0 } f && Directory.Exists(f) ? f : null;

    public PlateFramesFactAttribute()
    {
        if (PlateModelFactAttribute.Weights() is null || Folder() is null) Skip = "set MINING_PLATE_FRAMES to a folder of labelled frames and train models/glyphnet.bin";
    }
}

public class PlateTagReaderTests
{
    private const int Tensors = 10;

    private static byte[] ZeroNet(int version = 1, int extra = 0)
    {
        // conv1 144+16, conv2 4608+32, conv3 13824+48, fc1 96*435+96, fc2 12*96+12 floats
        var floats = 16 * 9 + 16 + 32 * 16 * 9 + 32 + 48 * 32 * 9 + 48 + 96 * 435 + 96 + 12 * 96 + 12 + extra;
        var data = new byte[8 + floats * 4];
        "GNET"u8.CopyTo(data);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), version);
        return data;
    }

    // ---------------------------------------------------------------- GlyphNet

    [Fact]
    public void Weights_that_are_not_exactly_the_format_are_refused()
    {
        Assert.NotNull(GlyphNet.FromBytes(ZeroNet()));
        Assert.Throws<InvalidDataException>(() => GlyphNet.FromBytes(ZeroNet(extra: 1)));
        Assert.Throws<InvalidDataException>(() => GlyphNet.FromBytes(ZeroNet(version: 2)));
        var bad = ZeroNet(); bad[0] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => GlyphNet.FromBytes(bad));
        var nan = ZeroNet();
        BinaryPrimitives.WriteSingleLittleEndian(nan.AsSpan(8), float.NaN);
        Assert.Throws<InvalidDataException>(() => GlyphNet.FromBytes(nan));
        Assert.Throws<InvalidDataException>(() => GlyphNet.FromBytes([]));
    }

    [Fact]
    public void TryLoad_reports_a_missing_or_broken_file_without_throwing()
    {
        Assert.Null(GlyphNet.TryLoad(Path.Combine(Path.GetTempPath(), "nope-glyphnet.bin"), out var missing));
        Assert.Contains("no glyph network file", missing);
        var broken = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(broken, [1, 2, 3]);
        try
        {
            Assert.Null(GlyphNet.TryLoad(broken, out var why));
            Assert.Contains("could not be read", why);
        }
        finally { File.Delete(broken); }
    }

    [Fact]
    public void A_zero_network_gives_every_class_the_same_probability()
    {
        var p = GlyphNet.FromBytes(ZeroNet()).Predict(new float[GlyphNet.Window * GlyphNet.Window], new float[3]);
        Assert.Equal(GlyphNet.Classes, p.Length);
        Assert.All(p, v => Assert.Equal(1f / GlyphNet.Classes, v, 5));
    }

    [Fact]
    public void Predict_refuses_the_wrong_input_size()
    {
        var net = GlyphNet.FromBytes(ZeroNet());
        Assert.Throws<ArgumentException>(() => net.Predict(new float[10], new float[3]));
        Assert.Throws<ArgumentException>(() => net.Predict(new float[GlyphNet.Window * GlyphNet.Window], new float[2]));
    }

    [PlateModelFact]
    public void The_network_gives_the_same_probabilities_as_the_python_one_it_was_exported_from()
    {
        var net = GlyphNet.TryLoad(PlateModelFactAttribute.Weights()!, out _)!;
        using var doc = JsonDocument.Parse(File.ReadAllText(PlateModelFactAttribute.ParityFile));
        var windows = doc.RootElement.GetProperty("windows").EnumerateArray().ToList();
        var shapes = doc.RootElement.GetProperty("shapes").EnumerateArray().ToList();
        var probs = doc.RootElement.GetProperty("probs").EnumerateArray().ToList();
        Assert.NotEmpty(windows);
        for (var i = 0; i < windows.Count; i++)
        {
            var got = net.Predict(windows[i].EnumerateArray().Select(e => e.GetSingle()).ToArray(),
                shapes[i].EnumerateArray().Select(e => e.GetSingle()).ToArray());
            var want = probs[i].EnumerateArray().Select(e => e.GetSingle()).ToArray();
            for (var k = 0; k < want.Length; k++) Assert.Equal(want[k], got[k], 3);
        }
    }

    // ---------------------------------------------------------------- the pieces

    [Fact]
    public void Area_resize_keeps_a_flat_image_flat_and_averages_blocks()
    {
        var flat = Enumerable.Repeat(0.5f, 36).ToArray();
        Assert.All(PlateTagReader.Band.AreaResize(flat, 6, 3), v => Assert.Equal(0.5f, v, 5));
        var src = new float[16];
        for (var y = 0; y < 4; y++) for (var x = 0; x < 4; x++) src[y * 4 + x] = (y < 2 ? 0 : 1) + (x < 2 ? 0 : 2);
        var small = PlateTagReader.Band.AreaResize(src, 4, 2);
        Assert.Equal([0f, 2f, 1f, 3f], small);
        var same = PlateTagReader.Band.AreaResize(src, 4, 4);
        Assert.Equal(src, same);
    }

    [Fact]
    public void Percentile_is_numpys_linear_one()
    {
        float[] v = [10, 20, 30, 40, 50];
        Assert.Equal(30, PlateTagReader.Band.Percentile(v, 50), 6);
        Assert.Equal(10, PlateTagReader.Band.Percentile(v, 0), 6);
        Assert.Equal(26, PlateTagReader.Band.Percentile(v, 40), 6);
        Assert.Equal(50, PlateTagReader.Band.Percentile(v, 100), 6);
    }

    [Fact]
    public void Blobs_join_diagonal_neighbours_and_keep_separate_shapes_apart()
    {
        // a diagonal pair is one component (8-connectivity); a lone pixel two columns away is another
        bool[] mask =
        [
            true, false, false, false, true,
            false, true, false, false, false,
        ];
        var blobs = PlateTagReader.Blobs.Label(mask, 5, 2);
        Assert.Equal(2, blobs.Count);
        Assert.Contains(blobs, b => b.Area == 2 && b.W == 2 && b.H == 2);
        Assert.Contains(blobs, b => b.Area == 1 && b.X == 4);
    }

    [Theory]
    [InlineData(0, 100, 255, 12, 255, 255)]    // orange (R 255, G 100, B 0): hue 100/255*60/2... = 11.76 -> 12
    [InlineData(255, 255, 255, 0, 0, 255)]     // white
    [InlineData(0, 0, 0, 0, 0, 0)]             // black
    [InlineData(255, 0, 0, 120, 255, 255)]     // pure blue (B 255)
    public void Hsv_matches_opencv_for_known_colours(int b, int g, int r, int hue, int sat, int val)
    {
        PlateTagReader.Hsv.Of((byte)b, (byte)g, (byte)r, out var h, out var s, out var v);
        Assert.Equal((hue, sat, val), (h, s, v));
    }

    [Theory]
    [InlineData("21500", "21500", false)]   // the same
    [InlineData("21500", "", false)]        // OCR read nothing
    [InlineData("21500", null, false)]
    [InlineData("21500", "21", false)]      // a piece of the digits
    [InlineData("21500", "2500", false)]    // dropped digit, still in order
    [InlineData("21500", "21800", true)]    // a complete read that differs
    [InlineData("21500", "215000", true)]   // a longer read
    [InlineData("21500", "31", true)]       // a short read that is not a piece
    [InlineData("3400", "3400", false)]
    public void Text_recognition_only_vetoes_a_contradiction(string digits, string? ocr, bool contradicts)
    {
        Assert.Equal(contradicts, PlateTagReader.Contradicts(digits, ocr));
    }

    // ---------------------------------------------------------------- the reader on synthetic frames

    private static Frame Blank(int w = 3840, int h = 2160, byte b = 20, byte g = 20, byte r = 20)
    {
        var bgra = new byte[w * h * 4];
        for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = (b, g, r, 255);
        return new Frame(w, h, bgra);
    }

    private static void Fill(Frame f, int x, int y, int w, int h, byte b, byte g, byte r)
    {
        for (var yy = y; yy < y + h; yy++)
            for (var xx = x; xx < x + w; xx++)
            {
                var i = (yy * f.Width + xx) * 4;
                (f.Bgra[i], f.Bgra[i + 1], f.Bgra[i + 2]) = (b, g, r);
            }
    }

    private static PlateTagReader Reader() => new(GlyphNet.FromBytes(ZeroNet()));

    /// <summary>Three near-white digit-sized glyphs in a row: the least that looks like the start of a number.</summary>
    private static void DigitRow(Frame f, int x, int y)
    {
        for (var k = 0; k < 3; k++) Fill(f, x + k * 16, y, 10, 18, 235, 245, 230);
    }

    [Fact]
    public void A_frame_without_a_pin_has_no_reading_so_a_fallback_may_look()
    {
        Assert.Empty(Reader().Read(Blank()));
        var other = Blank();
        Fill(other, 100, 1900, 28, 34, 0, 100, 255);   // an orange blob outside the marker region
        Assert.Empty(Reader().Read(other));
    }

    [Fact]
    public void A_pin_washed_out_by_a_bright_sky_is_still_found_but_a_pale_blob_is_not()
    {
        // Measured 2026-12-04: over a bright blue sky the pin's saturation falls to about 60-80 (230 on a dark background).
        var washed = Blank();
        Fill(washed, 1883, 691, 20, 25, 180, 200, 255);       // b 180, g 200, r 255: orange, saturation 75
        DigitRow(washed, 1920, 700);
        Assert.Equal(PlateTagReader.ReasonGlyphCount, Assert.Single(Reader().Read(washed)).Reason);

        var pale = Blank();
        Fill(pale, 1883, 691, 20, 25, 230, 240, 255);         // saturation about 25: white-ish, not a pin
        Fill(pale, 1920, 700, 10, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(pale));
    }

    [Fact]
    public void An_orange_blob_taller_than_a_pin_is_scenery_not_a_tag()
    {
        // Measured 2026-12-04: rust edges and spark glare in a ship interior drew "Reading…" at a bulkhead; they were 39-41 px tall, real pins 23-34.
        var scenery = Blank();
        Fill(scenery, 1829, 640, 17, 41, 0, 100, 255);
        Fill(scenery, 1870, 650, 10, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(scenery));

        var cut = Blank();
        Fill(cut, 1851, 640, 20, 25, 0, 100, 255);     // touches the top edge of the search band: part of something bigger
        Fill(cut, 1890, 650, 10, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(cut));

        var pin = Blank();
        Fill(pin, 1883, 691, 17, 34, 0, 100, 255);     // the tallest real pin is about this
        DigitRow(pin, 1920, 700);
        Assert.Equal(PlateTagReader.ReasonGlyphCount, Assert.Single(Reader().Read(pin)).Reason);
    }

    [Fact]
    public void A_violet_pin_of_the_Gatac_HUD_is_found_but_its_signature_chip_icons_are_not_pins()
    {
        // Measured 2026-12-04 on 22 Gatac frames: the pin is lavender (hue about 125), 29-34 x 33-40 px; the icons of the signature chips
        // beside it (heat 25 x 24, power 20 x 27, cross-section 35 x 22) are the same family of colours and must not be taken for it.
        var pin = Blank();
        Fill(pin, 1870, 655, 30, 36, 255, 130, 150);
        DigitRow(pin, 1920, 662);
        Assert.Equal(PlateTagReader.ReasonGlyphCount, Assert.Single(Reader().Read(pin)).Reason);

        foreach (var (w, h) in new[] { (25, 24), (20, 27), (35, 22) })
        {
            var chip = Blank();
            Fill(chip, 1870, 655, w, h, 255, 130, 150);
            Fill(chip, 1920, 662, 10, 18, 235, 245, 230);
            Assert.Empty(Reader().Read(chip));
        }
    }

    [Fact]
    public void A_dimmed_pin_that_falls_apart_at_its_neck_is_still_one_pin()
    {
        // A powered-down HUD draws the pin dull magenta, and thresholding splits its head from its base by a pixel or two.
        var f = Blank();
        Fill(f, 1879, 661, 16, 24, 155, 60, 140);       // head
        Fill(f, 1873, 686, 29, 9, 155, 60, 140);        // base, one row below the head's last
        DigitRow(f, 1920, 662);
        Assert.Equal(PlateTagReader.ReasonGlyphCount, Assert.Single(Reader().Read(f)).Reason);
    }

    [Fact]
    public void Specks_and_a_second_tag_beside_the_number_are_cut_off_before_the_glyphs_are_named()
    {
        static PlateTagReader.Blob B(int x, int y, int w, int h) => new(x, y, w, h, w * h);
        // "6,400" with a speck far right and a small low box beyond the last digit: the digits and the comma stay
        var tidy = PlateTagReader.Band.Tidy(
            [B(8, 14, 14, 19), B(24, 29, 4, 7), B(29, 14, 15, 19), B(45, 14, 15, 19), B(61, 14, 16, 19), B(68, 36, 14, 10), B(130, 14, 15, 19)], 1.0);
        Assert.Equal([8, 24, 29, 45, 61], tidy.Select(b => b.X));
        // a small low box that is not between two digits is dropped, and a short box is not a digit
        Assert.Equal([8, 24, 29], PlateTagReader.Band.Tidy([B(8, 14, 14, 19), B(24, 29, 4, 7), B(29, 14, 15, 19), B(46, 36, 8, 8)], 1.0).Select(b => b.X));
        Assert.Equal([8, 24, 29], PlateTagReader.Band.Tidy([B(8, 14, 14, 19), B(24, 29, 4, 7), B(29, 14, 15, 19), B(45, 20, 15, 10)], 1.0).Select(b => b.X));
    }

    [Fact]
    public void A_pin_with_no_digits_beside_it_is_not_a_tag()
    {
        // Measured 2026-12-11 on tester frames at 1080p: the extraction and fracture mode arrows at the top centre are orange pins
        // by colour and size, and 41 of 46 reads of them came back "Reading…" with nothing beside them.
        var f = Blank();
        Fill(f, 1883, 691, 17, 24, 0, 100, 255);
        Assert.Empty(Reader().Read(f));
    }

    [Fact]
    public void A_pin_with_one_or_two_glyphs_beside_it_is_not_a_tag()
    {
        var one = Blank();
        Fill(one, 1883, 691, 17, 24, 0, 100, 255);
        Fill(one, 1920, 700, 10, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(one));

        var two = Blank();
        Fill(two, 1883, 691, 17, 24, 0, 100, 255);
        Fill(two, 1920, 700, 10, 18, 235, 245, 230);
        Fill(two, 1936, 700, 10, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(two));
    }

    [Fact]
    public void A_pin_with_a_narrow_stack_of_slivers_beside_it_is_not_a_tag()
    {
        // Three glyph-sized boxes, but all together about as wide as one is tall: laser streaks and edges, not a digit row.
        var f = Blank();
        Fill(f, 1883, 691, 17, 24, 0, 100, 255);
        for (var k = 0; k < 3; k++) Fill(f, 1920 + k * 6, 700, 4, 18, 235, 245, 230);
        Assert.Empty(Reader().Read(f));
    }

    [Fact]
    public void A_pin_with_a_short_digit_row_is_unclear_with_a_reason_and_a_box_to_show_Reading_at()
    {
        var f = Blank();
        Fill(f, 1883, 691, 17, 24, 0, 100, 255);       // the orange pin
        DigitRow(f, 1920, 700);                        // three digit-sized near-white glyphs: too few for a number
        var r = Assert.Single(Reader().Read(f));
        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Equal(PlateTagReader.ReasonGlyphCount, r.Reason);
        Assert.Null(r.Number);
        Assert.True(r.Bounds.Width > 0 && r.Bounds.X <= 1883 && r.Bounds.X + r.Bounds.Width > 1930);
    }

    [Fact]
    public void An_unsure_network_never_produces_a_number()
    {
        // five glyph blobs and a comma-sized one; the zero network gives every class 1/12, below every threshold
        var f = Blank();
        Fill(f, 1883, 691, 17, 24, 0, 100, 255);
        for (var i = 0; i < 5; i++) Fill(f, 1920 + i * 14 + (i >= 2 ? 6 : 0), 700, 9, 18, 235, 245, 230);
        Fill(f, 1949, 714, 3, 5, 235, 245, 230);
        var r = Assert.Single(Reader().Read(f));
        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Equal(PlateTagReader.ReasonUnsureGlyph, r.Reason);
        Assert.Null(r.Number);
    }

    [Fact]
    public void A_small_frame_or_a_reader_failure_is_no_reading_never_an_exception()
    {
        Assert.Empty(Reader().Read(new Frame(10, 10, new byte[400])));
        Assert.Empty(Reader().Read(new Frame(3840, 2160, new byte[16])));   // buffer shorter than the size claims
    }

    [Fact]
    public void The_fallback_reader_is_asked_only_when_the_primary_finds_nothing()
    {
        var found = new PingReading(PingReadKind.Unclear, new PixelRect(1, 2, 3, 4));
        var other = new PingReading(PingReadKind.Ship, new PixelRect(5, 6, 7, 8));
        var frame = Blank(64, 64);
        var asked = false;
        var fallback = new Stub(() => { asked = true; return [other]; });

        Assert.Equal([found], new FallbackPingReader(new Stub(() => [found]), fallback).Read(frame));
        Assert.False(asked);                                   // an Unclear marker is still "found"
        Assert.Equal([other], new FallbackPingReader(new Stub(() => []), fallback).Read(frame));
        Assert.True(asked);
    }

    private sealed class Stub(Func<IReadOnlyList<PingReading>> read) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => read();
    }

    // ---------------------------------------------------------------- the real frames (opt-in)

    [PlateFramesFact]
    public void Real_frames_read_every_labelled_number_and_nothing_on_tagless_frames()
    {
        var net = GlyphNet.TryLoad(PlateModelFactAttribute.Weights()!, out _)!;
        var reader = new PlateTagReader(net);
        int correct = 0, labelled = 0;
        foreach (var png in Directory.GetFiles(PlateFramesFactAttribute.Folder()!, "*.png"))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var reads = reader.Read(Mining.Reader.FrameLoader.FromPng(png));
            var number = reads.FirstOrDefault(r => r.Kind == PingReadKind.Number)?.Number;
            if (File.Exists(json))
            {
                labelled++;
                var want = Mining.Reader.Eval.Expected.Load(json).Pings.First().Number;
                Assert.True(number is null || number == want, $"{Path.GetFileName(png)}: read {number}, labelled {want}");
                if (number == want) correct++;
            }
            else
            {
                Assert.Null(number);   // a tagless frame never yields a number
            }
        }
        Assert.True(labelled == 0 || correct * 100 >= labelled * 95, $"only {correct} of {labelled} labelled tags were read");
    }
}
