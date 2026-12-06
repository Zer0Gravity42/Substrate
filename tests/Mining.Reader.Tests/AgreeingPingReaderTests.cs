using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;

namespace Mining.Reader.Tests;

/// <summary>
/// The two-reader rule for ping numbers, with fake readers: a Number only when the template read is a Number and
/// OCR's digits on the tag's text equal it exactly (commas and spaces ignored, nothing else); otherwise Unclear with
/// a reason. One reader alone never accepts, except the v1 fallback when OCR is unavailable (uniqueness gate on).
/// </summary>
public class AgreeingPingReaderTests
{
    private static readonly Frame AnyFrame = new(640, 480, new byte[640 * 480 * 4]);
    private static readonly PixelRect Tag = new(100, 200, 80, 26);
    private static readonly PixelRect Text = new(130, 207, 44, 15);

    private static PingReading Number(int n, string raw, PixelRect? bounds = null, PixelRect? text = null) =>
        new(PingReadKind.Number, bounds ?? Tag, n, raw, 0.93, TextBounds: text ?? Text);

    private sealed class FakePingReader(params PingReading[] reads) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => reads;
    }

    /// <summary>OCR that returns a fixed text per call (null = no line at all) and records the regions it was asked for.</summary>
    private sealed class FakeTextReader(bool available = true, params string?[] texts) : ITextReader
    {
        private int _next;
        public List<PixelRect> Regions { get; } = [];
        public List<Frame> Frames { get; } = [];
        public bool Available => available;
        public string? Warning => available ? null : "fake OCR off";

        public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep)
        {
            Regions.Add(region);
            Frames.Add(f);
            Assert.Equal(OcrPrep.Tag, prep);
            var text = texts.Length == 0 ? null : texts[Math.Min(_next++, texts.Length - 1)];
            return text is null ? [] : [new OcrLine(text, region)];
        }
    }

    private static PingReading ReadOne(PingReading template, FakeTextReader ocr, bool gate = false, string untrained = "", Frame? frame = null) =>
        Assert.Single(new AgreeingPingReader(new FakePingReader(template), ocr, gate, untrained.ToCharArray()).Read(frame ?? AnyFrame));

    [Theory]
    [InlineData("17,080")]
    [InlineData("17080")]   // commas ignored
    [InlineData("17, 080")] // spaces ignored
    public void Readers_agreeing_give_the_number(string ocrText)
    {
        var template = Number(17080, "17,080");

        var r = ReadOne(template, new FakeTextReader(true, ocrText));

        Assert.Equal(template, r);
    }

    [Theory]
    [InlineData("17,086")]  // one digit differs
    [InlineData("17,0800")] // an extra digit
    [InlineData("1,708")]   // a lost digit
    [InlineData("17,O80")]  // a letter where a digit should be
    [InlineData("I7,080")]
    [InlineData("17,080 km")]
    [InlineData("-17,080")]
    [InlineData("17.080")]  // only commas (and spaces) are ignored: a full stop is a disagreement
    public void Any_other_text_is_readers_disagree(string ocrText)
    {
        var r = ReadOne(Number(17080, "17,080"), new FakeTextReader(true, ocrText));

        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Null(r.Number);
        Assert.Equal(AgreeingPingReader.ReadersDisagree, r.Reason);
        Assert.Equal("17,080", r.Raw);
        Assert.Equal(Tag, r.Bounds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Nothing_read_by_ocr_is_ocr_empty(string? ocrText)
    {
        var r = ReadOne(Number(17080, "17,080"), new FakeTextReader(true, ocrText));

        Assert.Equal((PingReadKind.Unclear, (int?)null, AgreeingPingReader.OcrEmpty), (r.Kind, r.Number, r.Reason));
    }

    [Fact]
    public void Ocr_unavailable_with_the_gate_on_keeps_a_number_v1_would_accept()
    {
        // 7,680 with 4 and 9 untrained: no alternative is an ore number or a salvage multiple (v1 reads it).
        var template = Number(7680, "7,680");
        var ocr = new FakeTextReader(available: false);

        var r = ReadOne(template, ocr, gate: true, untrained: "49");

        Assert.Equal(template, r);
        Assert.Empty(ocr.Regions);
    }

    [Fact]
    public void Ocr_unavailable_with_the_gate_on_refuses_what_v1_would_refuse()
    {
        // 2,000 with 4 and 9 untrained: 4,000 is a salvage multiple, so v1 keeps it Unclear.
        var r = ReadOne(Number(2000, "2,000"), new FakeTextReader(available: false), gate: true, untrained: "49");

        Assert.Equal((PingReadKind.Unclear, (int?)null, TemplatePingReader.PossibleUntrainedDigit), (r.Kind, r.Number, r.Reason));
    }

    [Theory]
    [InlineData(3400, "3,400")]   // a true 3,900 misread by the synthetic templates would look like this
    [InlineData(19000, "19,000")]
    [InlineData(7690, "7,690")]
    public void Ocr_unavailable_with_the_gate_on_refuses_a_number_with_a_digit_v1_cannot_read(int n, string raw)
    {
        // 4 and 9 have no harvested template: only the synthetic templates read them, and one reader alone never
        // accepts. v1 (harvested only) could never have returned such a number.
        var r = ReadOne(Number(n, raw), new FakeTextReader(available: false), gate: true, untrained: "49");

        Assert.Equal((PingReadKind.Unclear, (int?)null, AgreeingPingReader.OcrUnavailable), (r.Kind, r.Number, r.Reason));
    }

    [Fact]
    public void Untrained_digits_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => new AgreeingPingReader(new FakePingReader(), new FakeTextReader(), true, null!));
    }

    /// <summary>A 640x480 frame of <paramref name="background"/> with single pixels painted.</summary>
    private static Frame Painted(byte background, params (int X, int Y, byte Value)[] pixels)
    {
        var bgra = new byte[640 * 480 * 4];
        Array.Fill(bgra, background);
        foreach (var (x, y, v) in pixels)
            for (var c = 0; c < 3; c++) bgra[(y * 640 + x) * 4 + c] = v;
        return new Frame(640, 480, bgra);
    }

    private static byte Pixel(Frame f, int x, int y) => f.Bgra[(y * f.Width + x) * 4];

    [Fact]
    public void Ocr_never_sees_content_outside_the_tag_box()
    {
        // A tag box tight around its text (as at a ladder step), and something bright just right of it, inside the
        // text margin. OCR gets the margin painted the tag's background, and the text pixels as they are.
        var tag = new PixelRect(120, 205, 56, 18);
        var frame = Painted(20, (177, 212, 250), (131, 210, 200));
        var ocr = new FakeTextReader(true, "17,080");

        ReadOne(Number(17080, "17,080", tag, Text), ocr, frame: frame);

        var crop = Assert.Single(ocr.Frames);
        var region = AgreeingPingReader.OcrRegion(Text); // (126, 203, 52, 21)
        Assert.Equal((region.Width, region.Height), (crop.Width, crop.Height));
        Assert.Equal(new PixelRect(0, 0, crop.Width, crop.Height), Assert.Single(ocr.Regions));
        Assert.Equal(20, Pixel(crop, 177 - region.X, 212 - region.Y)); // outside the tag: background, not 250
        Assert.Equal(200, Pixel(crop, 131 - region.X, 210 - region.Y)); // inside: kept
        for (var y = 0; y < crop.Height; y++)
            for (var x = 0; x < crop.Width; x++)
                if (!(region.X + x >= tag.X && region.X + x < tag.X + tag.Width && region.Y + y >= tag.Y && region.Y + y < tag.Y + tag.Height))
                    Assert.Equal(20, Pixel(crop, x, y));
    }

    [Fact]
    public void Ocr_unavailable_with_the_gate_off_never_accepts_one_reader_alone()
    {
        var r = ReadOne(Number(7680, "7,680"), new FakeTextReader(available: false), gate: false);

        Assert.Equal((PingReadKind.Unclear, (int?)null, AgreeingPingReader.OcrUnavailable), (r.Kind, r.Number, r.Reason));
    }

    [Fact]
    public void Gate_on_still_refuses_an_agreed_number_with_a_valid_untrained_alternative()
    {
        var r = ReadOne(Number(2000, "2,000"), new FakeTextReader(true, "2,000"), gate: true, untrained: "49");

        Assert.Equal((PingReadKind.Unclear, TemplatePingReader.PossibleUntrainedDigit), (r.Kind, r.Reason));
    }

    [Fact]
    public void Gate_off_accepts_an_agreed_number_the_uniqueness_check_would_refuse()
    {
        var r = ReadOne(Number(2000, "2,000"), new FakeTextReader(true, "2,000"), gate: false, untrained: "49");

        Assert.Equal((PingReadKind.Number, (int?)2000), (r.Kind, r.Number));
    }

    [Fact]
    public void Ship_and_unclear_pass_through_unchanged_without_asking_ocr()
    {
        var ship = new PingReading(PingReadKind.Ship, new PixelRect(10, 10, 200, 26), Raw: "20,000 20,100");
        var unclear = new PingReading(PingReadKind.Unclear, Tag, Raw: "17,0?0", Confidence: 0.8, TextBounds: Text);
        var unknownIcon = new PingReading(PingReadKind.Unclear, Tag, Raw: "14,000", UnknownIcon: true, TextBounds: Text);
        var ocr = new FakeTextReader(true, "17,080");

        var reads = new AgreeingPingReader(new FakePingReader(ship, unclear, unknownIcon), ocr, keepUniquenessGate: false, untrainedDigits: []).Read(AnyFrame);

        Assert.Equal([ship, unclear, unknownIcon], reads);
        Assert.Empty(ocr.Regions); // OCR alone never turns an Unclear template read into a number
    }

    [Fact]
    public void Each_number_is_checked_on_its_own_text()
    {
        var a = Number(17080, "17,080", new PixelRect(100, 200, 80, 26), new PixelRect(130, 207, 44, 15));
        var b = Number(11700, "11,700", new PixelRect(400, 300, 80, 26), new PixelRect(430, 307, 44, 15));
        var frame = Painted(0, (140, 212, 101), (440, 312, 202)); // one marker in each tag's text
        var ocr = new FakeTextReader(true, "17,080", "11,780");

        var reads = new AgreeingPingReader(new FakePingReader(a, b), ocr, keepUniquenessGate: false, untrainedDigits: []).Read(frame);

        Assert.Equal(a, reads[0]);
        Assert.Equal((PingReadKind.Unclear, AgreeingPingReader.ReadersDisagree), (reads[1].Kind, reads[1].Reason));
        Assert.Equal(2, ocr.Frames.Count);
        Assert.Contains((byte)101, ocr.Frames[0].Bgra);
        Assert.DoesNotContain((byte)202, ocr.Frames[0].Bgra);
        Assert.Contains((byte)202, ocr.Frames[1].Bgra);
    }

    [Fact]
    public void Ocr_reads_the_text_with_a_small_margin_not_the_icon()
    {
        var region = AgreeingPingReader.OcrRegion(Text);
        Assert.True(Contains(region, Text), $"OCR region {region} does not contain the text {Text}");
        Assert.InRange(Text.X - region.X, 1, 5);                                       // less than the 8 px icon gap
        Assert.InRange(region.X + region.Width - (Text.X + Text.Width), 1, 6);
        Assert.InRange(Text.Y - region.Y, 1, 6);
        Assert.InRange(region.Y + region.Height - (Text.Y + Text.Height), 1, 6);

        var ocr = new FakeTextReader(true, "17,080");
        ReadOne(Number(17080, "17,080"), ocr);
        var crop = Assert.Single(ocr.Frames);
        Assert.Equal((region.Width, region.Height), (crop.Width, crop.Height));
    }

    [Fact]
    public void A_number_without_text_bounds_is_never_accepted()
    {
        // The text region is what OCR must read; without it the reader cannot check the number.
        var template = new PingReading(PingReadKind.Number, Tag, 17080, "17,080");

        var r = ReadOne(template, new FakeTextReader(true, "17,080"));

        Assert.Equal((PingReadKind.Unclear, (int?)null), (r.Kind, r.Number));
    }

    [Fact]
    public void Unchecked_ocr_digits_helper_keeps_only_separators_out()
    {
        Assert.Equal("17080", AgreeingPingReader.OcrDigits([new OcrLine("17,080", Text)]));
        Assert.Equal("17080", AgreeingPingReader.OcrDigits([new OcrLine("17", Text), new OcrLine("080", Text with { X = Text.X + 20 })]));
        Assert.Null(AgreeingPingReader.OcrDigits([new OcrLine("17,O80", Text)]));
        Assert.Equal("", AgreeingPingReader.OcrDigits([]));
    }

    private static bool Contains(PixelRect outer, PixelRect inner) =>
        inner.X >= outer.X && inner.Y >= outer.Y && inner.X + inner.Width <= outer.X + outer.Width && inner.Y + inner.Height <= outer.Y + outer.Height;

    [Fact]
    public void Default_catalog_is_used_for_the_gate()
    {
        // 17,080 with 3, 4 and 9 untrained has 13,480 (a valid signature): refused by the gate with the default catalog.
        var r = ReadOne(Number(17080, "17,080"), new FakeTextReader(true, "17,080"), gate: true, untrained: "349");
        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.True(TemplatePingReader.HasValidUntrainedAlternative(17080, "349".ToCharArray(), OreCatalog.Default));
    }
}
