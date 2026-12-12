using System.Text.Json;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;
using Mining.Reader.Text;

namespace Mining.Reader.Tests;

public class LinePingReaderTests
{
    /// <summary>A line reader that answers the same text for every crop, and records the crops it was asked about.</summary>
    private sealed class FixedLine(string text, double mean)
    {
        public readonly List<PixelRect> Crops = [];
        public int Calls => Crops.Count;
        public (string, double) Read(Mining.Core.Pipeline.Frame f, PixelRect r) { Crops.Add(r); return (text, mean); }
    }

    private sealed class Clock
    {
        public DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    }

    private static (LinePingReader Reader, FixedLine Line, Clock Clock) Reader(string text, double mean = 0.96)
    {
        var line = new FixedLine(text, mean);
        var clock = new Clock();
        return (new LinePingReader(line.Read, now: () => clock.Now) { LearnedFinderEvery = 1 }, line, clock);
    }

    private static Mining.Core.Pipeline.Frame Tag(string text, SyntheticTags.Palette? palette = null)
    {
        var t = new SyntheticTags(palette: palette ?? SyntheticTags.Anvil);
        t.AddTag(40, 30, text);
        return t.Frame;
    }

    [Theory]
    [InlineData("11,700", 11700)]
    [InlineData("2,000", 2000)]
    [InlineData("21,350", 21350)]
    [InlineData("14.000", 14000)]       // the comma read as a full stop
    [InlineData("11,7O0", 11700)]       // a recogniser trained on words gives an O for a 0
    [InlineData("l1,700", 11700)]       // ...and an l for a 1
    [InlineData("11,700 SCU", 11700)]   // the number is found inside the line
    public void A_tag_read_as_a_grouped_known_signature_is_a_number(string text, int want)
    {
        var (reader, _, _) = Reader(text);
        var r = Assert.Single(reader.Read(Tag("11,700")));
        Assert.Equal((PingReadKind.Number, (int?)want), (r.Kind, r.Number));
        Assert.NotNull(r.TextBounds);
        Assert.Equal(LinePingReader.Alone, r.Reason);
    }

    [Fact]
    public void Tags_in_the_argo_colours_are_read_too()
    {
        var (reader, _, _) = Reader("11,700");
        var r = Assert.Single(reader.Read(Tag("11,700", SyntheticTags.Orange)));
        Assert.Equal(11700, r.Number);
    }

    [Theory]
    [InlineData("11700")]       // the HUD always sets the separator: a bare run of digits is a distance or a clock
    [InlineData("1,17,00")]
    [InlineData("CPLD")]
    [InlineData("1,001")]       // no rock, wreck or deposit has it
    public void A_line_with_no_known_grouped_number_gives_no_reading(string text)
    {
        if (text == "1,001")
            Assert.Equal(PingState.NoMatch, PingInterpreter.Interpret(new PingReading(PingReadKind.Number, default, 1001), OreCatalog.Default).State);
        var (reader, _, _) = Reader(text);
        Assert.Empty(reader.Read(Tag("11,700")));
    }

    [Fact]
    public void There_is_no_certainty_floor_repetition_is_the_guard()
    {
        var (reader, _, _) = Reader("11,700", mean: 0.5);
        Assert.Equal(11700, Assert.Single(reader.Read(Tag("11,700"))).Number);
    }

    [Fact]
    public void A_number_two_figures_shorter_than_the_row_lost_a_digit_and_is_not_taken()
    {
        var (reader, _, _) = Reader("2,000");
        var t = new SyntheticTags(width: 500, palette: SyntheticTags.Anvil);
        t.AddTag(40, 30, "112,000");     // six figures cut, four read
        Assert.Empty(reader.Read(t.Frame));

        var (one, _, _) = Reader("2,000");
        var u = new SyntheticTags(width: 500, palette: SyntheticTags.Anvil);
        u.AddTag(40, 30, "12,000");      // one more figure cut than read: the pin's tip or a comma blob, allowed
        Assert.Equal(2000, Assert.Single(one.Read(u.Frame)).Number);
    }

    [Fact]
    public void The_crop_has_room_by_the_digit_height_less_on_the_pin_side()
    {
        var (reader, line, _) = Reader("11,700");
        var r = Assert.Single(reader.Read(Tag("11,700")));
        var text = r.TextBounds!.Value;
        var crop = Assert.Single(line.Crops);
        var h = text.Height;
        Assert.Equal(text.X - (int)Math.Round(h * 0.3), crop.X);
        Assert.Equal(text.X + text.Width + (int)Math.Round(h * 0.6), crop.X + crop.Width);
        Assert.Equal(text.Y - (int)Math.Round(h * 0.3), crop.Y);
        Assert.Equal(text.Y + text.Height + (int)Math.Round(h * 0.3), crop.Y + crop.Height);
    }

    [Fact]
    public void A_line_model_read_alone_never_skips_the_second_matching_read()
    {
        var (reader, _, _) = Reader("11,700", mean: 1.0);
        var r = Assert.Single(reader.Read(Tag("11,700")));
        var result = PingInterpreter.Interpret(r, OreCatalog.Default);
        Assert.True(result.LineAlone);
        Assert.False(ReadConfirmer.SingleFrameProof(result));
    }

    [Fact]
    public void A_frame_with_no_tag_reads_nothing_and_asks_the_model_nothing()
    {
        var (reader, line, _) = Reader("11,700");
        for (var i = 0; i < 6; i++)
            Assert.Empty(reader.Read(new SyntheticTags(palette: SyntheticTags.Anvil).Frame));
        Assert.Equal(0, line.Calls);
    }

    [Fact]
    public void A_ship_pair_is_not_read_as_a_rock()
    {
        var (reader, _, _) = Reader("11,700");
        var t = new SyntheticTags(width: 600, height: 120, palette: SyntheticTags.Anvil);
        t.AddTag(20, 30, "1,250");
        t.AddTag(105, 30, "3,400");
        Assert.Equal(PingReadKind.Ship, Assert.Single(reader.Read(t.Frame)).Kind);
    }

    private static Mining.Core.Pipeline.Frame ManyTags()
    {
        var t = new SyntheticTags(width: 1200, height: 800, palette: SyntheticTags.Anvil);
        for (var row = 0; row < 8; row++)
            for (var col = 0; col < 4; col++)
                t.AddTag(20 + col * 290, 20 + row * 95, "11,700");
        return t.Frame;
    }

    [Fact]
    public void After_a_find_it_reads_at_most_two_rows_a_look()
    {
        var (reader, line, _) = Reader("11,700");
        var frame = ManyTags();
        reader.Read(frame);                       // idle at the start: one row
        Assert.Equal(1, line.Calls);
        reader.Read(frame);                       // it found one: two rows a look from now on
        Assert.Equal(1 + LinePingReader.RowsPerLook, line.Calls);
        Assert.Equal(2, LinePingReader.RowsPerLook);
    }

    [Fact]
    public void The_rows_nearest_the_middle_of_the_screen_are_read_first()
    {
        var (reader, line, _) = Reader("CPLD");
        var frame = ManyTags();
        for (var i = 0; i < 4; i++) reader.Read(frame);
        double D(PixelRect r) => Math.Pow(r.X + r.Width / 2.0 - frame.Width / 2.0, 2) + Math.Pow(r.Y + r.Height / 2.0 - frame.Height / 2.0, 2);
        var d = line.Crops.Select(D).ToList();
        Assert.Equal(4, d.Count);
        Assert.Equal(d.Order().ToList(), d);
        Assert.True(Math.Sqrt(d[0]) < 200, $"first row read {Math.Sqrt(d[0]):0} px from the middle");
    }
    [Fact]
    public void Idle_it_reads_one_new_row_a_look_and_rests_the_rows_it_found_empty()
    {
        var (reader, line, clock) = Reader("CPLD");
        var t = new SyntheticTags(width: 1200, height: 120, palette: SyntheticTags.Anvil);
        foreach (var x in new[] { 20, 420, 820 }) t.AddTag(x, 30, "11,700");
        var frame = t.Frame;

        for (var look = 1; look <= 3; look++)
        {
            reader.Read(frame);
            Assert.Equal(look, line.Calls);       // one new row each look
        }
        Assert.Equal(3, line.Crops.Distinct().Count());
        reader.Read(frame);
        Assert.Equal(3, line.Calls);              // every row rests
        clock.Now += TimeSpan.FromSeconds(LinePingReader.LookAgainSeconds + 0.1);
        reader.Read(frame);
        Assert.Equal(4, line.Calls);              // and is read again after a while
    }
}

public class SecondLookPingReaderTests
{
    private sealed class Canned(params PingReading[] reads) : IPingReader
    {
        public int Calls;
        public IReadOnlyList<PingReading> Read(Mining.Core.Pipeline.Frame f) { Calls++; return reads; }
    }

    private static readonly Mining.Core.Pipeline.Frame Blank = new(10, 10, new byte[400]);
    private static readonly PixelRect A = new(100, 100, 120, 30), B = new(600, 400, 120, 30);

    [Fact]
    public void The_first_readers_numbers_stand_and_the_second_fills_in_the_tags_it_left()
    {
        var first = new Canned(new PingReading(PingReadKind.Number, A, 11700), new PingReading(PingReadKind.Unclear, B));
        var second = new Canned(new PingReading(PingReadKind.Number, A with { X = 104 }, 99999), new PingReading(PingReadKind.Number, B, 21350));
        var reads = new SecondLookPingReader(first, second).Read(Blank);
        Assert.Equal(2, reads.Count);
        Assert.Contains(reads, r => r.Bounds == A && r.Number == 11700);
        Assert.Contains(reads, r => r.Bounds == B && r.Number == 21350);
    }

    [Fact]
    public void A_second_reading_that_is_the_firsts_digits_with_one_more_in_front_is_the_pin_and_is_dropped()
    {
        var first = new Canned(new PingReading(PingReadKind.Unclear, A, Raw: "6,800"));
        var second = new Canned(new PingReading(PingReadKind.Number, A, 26800));
        var r = Assert.Single(new SecondLookPingReader(first, second).Read(Blank));
        Assert.Equal(PingReadKind.Unclear, r.Kind);
    }

    [Fact]
    public void A_ship_from_the_first_reader_is_never_overwritten()
    {
        var first = new Canned(new PingReading(PingReadKind.Ship, A));
        var second = new Canned(new PingReading(PingReadKind.Number, A, 11700));
        var r = Assert.Single(new SecondLookPingReader(first, second).Read(Blank));
        Assert.Equal(PingReadKind.Ship, r.Kind);
    }

    [Fact]
    public void The_second_reader_is_not_asked_when_the_first_read_every_tag()
    {
        var first = new Canned(new PingReading(PingReadKind.Number, A, 11700));
        var second = new Canned(new PingReading(PingReadKind.Number, B, 21350));
        Assert.Single(new SecondLookPingReader(first, second).Read(Blank));
        Assert.Equal(0, second.Calls);
    }

    [Fact]
    public void With_nothing_from_the_first_the_seconds_reads_are_the_answer()
    {
        var second = new Canned(new PingReading(PingReadKind.Number, B, 21350), new PingReading(PingReadKind.Unclear, A));
        var reads = new SecondLookPingReader(new Canned(), second).Read(Blank);
        Assert.Equal(2, reads.Count);
    }
}

/// <summary>The line model reads the row of a number the first reader read (the reference's judge).</summary>
public class LineJudgeTests
{
    private sealed class Canned(params PingReading[] reads) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Mining.Core.Pipeline.Frame f) => reads;
    }

    private sealed class Line(string text, double mean)
    {
        public int Calls;
        public (string, double) Read(Mining.Core.Pipeline.Frame f, PixelRect r) { Calls++; return (text, mean); }
    }

    private static readonly Mining.Core.Pipeline.Frame Big = new(800, 600, new byte[800 * 600 * 4]);
    private static readonly PixelRect Tag = new(100, 100, 120, 30), Text = new(130, 108, 80, 14);

    private static PingReading First(int n, string raw) => new(PingReadKind.Number, Tag, n, raw, 0.95, TextBounds: Text);

    private static (PingReading Result, Line Line) Judge(PingReading first, string line, double mean)
    {
        var l = new Line(line, mean);
        var reader = new LinePingReader(l.Read);
        var r = Assert.Single(new SecondLookPingReader(new Canned(first), reader, reader).Read(Big));
        return (r, l);
    }

    private static PingReading Found(string raw) => new(PingReadKind.Unclear, Tag, Raw: raw, TextBounds: Text);

    [Fact]
    public void A_tag_the_first_reader_found_but_could_not_read_is_read_on_its_row_and_must_repeat()
    {
        var l = new Line("2,000", 0.97);
        var reader = new LinePingReader(l.Read);
        var r = Assert.Single(new SecondLookPingReader(new Canned(Found("????,??")), reader, reader).Read(Big));
        Assert.Equal((PingReadKind.Number, (int?)2000, PingReasons.LineModelAlone, Tag), (r.Kind, r.Number, r.Reason, r.Bounds));
        Assert.True(r.Confidence < ReadConfirmer.SingleFrameConfidence);
    }

    [Fact]
    public void A_found_tag_whose_row_holds_no_known_signature_stays_unclear()
    {
        var l = new Line("18,780", 0.97);
        var reader = new LinePingReader(l.Read);
        var r = Assert.Single(new SecondLookPingReader(new Canned(Found("1?,???")), reader, reader).Read(Big));
        Assert.Equal(PingReadKind.Unclear, r.Kind);
    }

    [Fact]
    public void An_unclear_tag_with_no_text_box_is_left_alone()
    {
        var l = new Line("2,000", 0.97);
        var reader = new LinePingReader(l.Read);
        var r = Assert.Single(new SecondLookPingReader(new Canned(new PingReading(PingReadKind.Unclear, Tag)), reader, reader).Read(Big));
        Assert.Equal(PingReadKind.Unclear, r.Kind);
        Assert.Equal(0, l.Calls);
    }

    [Fact]
    public void When_the_line_model_agrees_the_number_needs_one_read()
    {
        var (r, _) = Judge(First(11700, "11,700"), "11,700", 0.80);
        Assert.Equal((PingReadKind.Number, (int?)11700, PingReasons.BothReaders), (r.Kind, r.Number, r.Reason));
        var result = PingInterpreter.Interpret(r with { Confidence = 0.5 }, OreCatalog.Default);
        Assert.True(result.BothAgreed);
        Assert.True(ReadConfirmer.SingleFrameProof(result));
    }

    [Fact]
    public void A_sure_line_model_overrules_and_its_value_needs_three_reads()
    {
        Assert.Equal(0.93, LinePingReader.OverruleMean);
        var (r, _) = Judge(First(11700, "11,700"), "15,600", 0.95);
        Assert.Equal((PingReadKind.Number, (int?)15600, PingReasons.LineModelAlone), (r.Kind, r.Number, r.Reason));
    }

    [Fact]
    public void A_lost_digit_is_overruled_however_unsure_the_line_model_is()
    {
        var (r, _) = Judge(First(7080, "7,080"), "17,080", 0.50);
        Assert.Equal((int?)17080, r.Number);
        Assert.Equal(PingReasons.LineModelAlone, r.Reason);
    }

    [Fact]
    public void An_unsure_line_model_only_doubts_and_the_first_number_stands()
    {
        var (r, _) = Judge(First(11700, "11,700"), "15,600", 0.90);
        Assert.Equal((int?)11700, r.Number);
        Assert.Null(r.Reason);
    }

    [Fact]
    public void A_line_with_no_known_number_leaves_the_first_reading_alone()
    {
        var (r, _) = Judge(First(11700, "11,700"), "CPLD", 0.99);
        Assert.Equal((int?)11700, r.Number);
        Assert.Null(r.Reason);
    }

    [Fact]
    public void An_agreed_number_is_not_asked_about_again_where_it_stood()
    {
        var l = new Line("11,700", 0.9);
        var reader = new LinePingReader(l.Read);
        var look = new SecondLookPingReader(new Canned(First(11700, "11,700")), reader, reader);
        look.Read(Big);
        var again = Assert.Single(look.Read(Big));
        Assert.Equal(1, l.Calls);
        Assert.Equal(PingReasons.BothReaders, again.Reason);
    }
}

/// <summary>The line model (models/textline) and labelled frames in fixtures/line-pings, both local only: skips without them.</summary>
public sealed class LinePingFixtureFactAttribute : FactAttribute
{
    public LinePingFixtureFactAttribute()
    {
        if (!File.Exists(Path.Combine(LinePingFixtures.Model, LineTextModel.ModelFile))) Skip = "no line model in models/textline";
        else if (!Directory.Exists(LinePingFixtures.Frames) || !Directory.EnumerateFiles(LinePingFixtures.Frames, "*.expected.json").Any())
            Skip = "no labelled frames in fixtures/line-pings";
    }
}

public static class LinePingFixtures
{
    public static string Model => Path.Combine(FixtureFactAttribute.ProjectRoot() ?? "", "models", "textline");
    public static string Frames => Path.Combine(FixtureFactAttribute.ProjectRoot() ?? "", "fixtures", "line-pings");
}

public class LinePingReaderFixtureTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [LinePingFixtureFact]
    public void The_line_model_reads_the_labelled_pings_and_ships_with_no_templates_and_no_wrong_value()
    {
        using var model = LineTextModel.TryLoad(LinePingFixtures.Model, out var warning) ?? throw new InvalidOperationException(warning);
        int withNumber = 0, read = 0;
        var wrong = new List<string>();
        foreach (var json in Directory.EnumerateFiles(LinePingFixtures.Frames, "*.expected.json").Order())
        {
            var png = json[..^".expected.json".Length] + ".png";
            if (!File.Exists(png)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            var expected = doc.RootElement.GetProperty("pings").EnumerateArray()
                .Where(p => p.TryGetProperty("number", out var v) && v.ValueKind == JsonValueKind.Number)
                .Select(p => p.GetProperty("number").GetInt32()).ToHashSet();
            var reader = new LinePingReader((f, r) => { var l = model.ReadLine(f, r); return (l.Text, l.Mean); }) { LearnedFinderEvery = 1 };
            var frame = FrameLoader.FromPng(png);
            var reads = reader.Read(frame);
            var numbers = reads.Where(r => r.Kind == PingReadKind.Number).Select(r => r.Number!.Value).ToList();
            output.WriteLine($"{Path.GetFileName(png)} want [{string.Join(",", expected)}] read [{string.Join(",", reads.Select(r => $"{r.Kind}:{r.Raw}"))}]");
            var ship = doc.RootElement.GetProperty("pings").EnumerateArray().Any(p => p.GetProperty("kind").GetString() == "ship");
            if (ship != reads.Any(r => r.Kind == PingReadKind.Ship)) wrong.Add($"{Path.GetFileName(png)}: ship {(ship ? "missed" : "where there is none")}");
            wrong.AddRange(numbers.Where(n => !expected.Contains(n)).Select(n => $"{Path.GetFileName(png)}: {n}"));
            if (expected.Count == 0) continue;
            withNumber++;
            if (numbers.Any(expected.Contains)) read++;
        }
        Assert.Empty(wrong);
        Assert.True(withNumber >= 10, $"only {withNumber} labelled frames with a number");
        Assert.True(read == withNumber, $"read {read} of {withNumber}");
    }
}
