using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;

namespace Mining.Reader.Tests;

/// <summary>
/// The tag finder on bold (Gatac Hyun) digits: a bold 4 whose crossbar runs past its stem, and tag digits
/// touching another HUD label drawn just below them.
/// </summary>
public class PingTagFinderTests
{
    private static string Shape(TextLine line) => string.Concat(line.Glyphs.Select(g => g.IsComma ? ',' : 'd'));

    private static Frame Reference(string png)
    {
        var json = Path.ChangeExtension(png, ".expected.json");
        var frame = FrameLoader.FromPng(png);
        var height = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? frame.Height : 2160;
        return FrameNormalizer.ToReference(frame, height).Frame;
    }

    private static bool Inside(PixelRect r, int x0, int y0, int x1, int y1) =>
        r.X >= x0 && r.Y >= y0 && r.X + r.Width <= x1 && r.Y + r.Height <= y1;

    // ---- Learned text mask: any HUD colour -----------------------------------------------------------

    private static (string Name, SyntheticTags.Palette Palette)[] Huds() =>
        [("Argo orange", SyntheticTags.Orange), ("Hyun indigo", SyntheticTags.Indigo), ("Anvil teal", SyntheticTags.Anvil)];

    /// <summary>
    /// The text is found by how it stands out, not by a fixed light colour: the Anvil's digits (weakest channel 0x7e) fail the
    /// fixed rule, and the finder still has to give every glyph and the icon, as it does on the other HUDs.
    /// </summary>
    [Theory]
    [InlineData(0, "11,700")]
    [InlineData(1, "11,700")]
    [InlineData(2, "11,700")]
    [InlineData(2, "3,400")]
    [InlineData(2, "21,350")]
    public void A_tag_is_found_in_any_hud_colour_by_the_learned_mask(int hud, string text)
    {
        var t = new SyntheticTags(palette: Huds()[hud].Palette);
        t.AddTag(20, 30, text);

        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.AnalyseLearned(t.Frame)));
        Assert.Equal(string.Concat(text.Select(c => c == ',' ? ',' : 'd')), Shape(tag.Text));
        Assert.True(Inside(tag.Bounds, 10, 20, 150, 60), $"tag at {tag.Bounds}");
    }

    [Fact]
    public void The_fixed_rule_misses_the_anvil_text_which_is_why_the_learned_mask_exists()
    {
        var t = new SyntheticTags(palette: SyntheticTags.Anvil);
        t.AddTag(20, 30, "11,700");
        Assert.Empty(PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)));
    }

    [Fact]
    public void Nothing_bright_on_a_flat_frame_gives_no_tags()
    {
        var t = new SyntheticTags(palette: SyntheticTags.Anvil);
        Assert.Empty(PingTagFinder.FindTags(PingTagFinder.AnalyseLearned(t.Frame)));
    }

    // ---- Synthetic -------------------------------------------------------------------------------

    /// <summary>
    /// A bold 4 is wider than 0.62 H, so the touching-glyph splitter tries it; cut at its stem, the crossbar's
    /// stub right of the stem is small and in the lower half, like a comma. It must stay one digit (a comma
    /// touching a digit hangs below the baseline: it reaches the component's bottom row, the stub does not).
    /// </summary>
    [Theory]
    [InlineData("14,000")]
    [InlineData("3,400")]
    [InlineData("44,410")]
    public void BoldDigits_FoundWithEveryGlyph(string text)
    {
        var t = new SyntheticTags(palette: SyntheticTags.Indigo);
        t.AddTag(20, 30, text, font: SyntheticTags.BoldGlyphs);

        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)));
        Assert.Equal(string.Concat(text.Select(c => c == ',' ? ',' : 'd')), Shape(tag.Text));
    }

    /// <summary>
    /// Another contact's label (its distance line) drawn just below a tag, touching the tag's digits: the
    /// touching digits and the label are one tall light component. The digits are still found, cut out of
    /// it along the line's own digit rows.
    /// </summary>
    [Fact]
    public void DigitsTouchingALabelBelow_StillFound()
    {
        var t = new SyntheticTags(palette: SyntheticTags.Indigo);
        t.AddTag(20, 30, "14,000", font: SyntheticTags.BoldGlyphs);
        // Text starts at (20 + 22 + 8, 30 + 7) and is 12 rows high: the label's top row touches its bottom row.
        // As on 044156, it welds the 1, the 4, the comma (hanging into it) and the first zeros; the last 0 stays free.
        t.AddBareText(50, 30 + 7 + 12, "1000", SyntheticTags.BoldGlyphs);

        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)));
        Assert.Equal("dd,ddd", Shape(tag.Text));
    }

    /// <summary>
    /// A tall light bar just right of a tag's digits, crossing the digit rows: cut along those rows it
    /// would look like a "1". It continues both above and below the digits, so it is no digit.
    /// </summary>
    [Fact]
    public void TallBarBesideTag_NotADigit()
    {
        var t = new SyntheticTags(palette: SyntheticTags.Indigo);
        t.AddTag(20, 30, "14,000", font: SyntheticTags.BoldGlyphs);
        // Text ends at 50 + 6+2+9+2+3+2+9+2+9+2+9 = 105; the bar starts 3 columns later.
        t.AddBar(108, 20, 2, 40);

        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)));
        Assert.Equal("dd,ddd", Shape(tag.Text));
    }

    /// <summary>
    /// "14,400" drawn 1.5x (digits 18 px high, as on the Argo FOV-85 frames), with the top row of "14,4" painted over
    /// in the box colour: those digits are 17 px high and the two zeros 18, as the game draws them on argo-fov85-0007
    /// (sub-pixel placement). Text starts at (75, 56) and is 18 rows high; "14,4" spans x 75-117, the first 0 starts at 122.
    /// </summary>
    internal static Frame UnevenLargeTag()
    {
        var t = new SyntheticTags(scale: 1.5);
        t.AddTag(20, 30, "14,400");
        var f = t.Frame;
        var (r, g, b) = SyntheticTags.Orange.Box;
        for (var x = 75; x < 118; x++)
        {
            var o = (56 * f.Width + x) * 4;
            (f.Bgra[o], f.Bgra[o + 1], f.Bgra[o + 2]) = (b, g, r);
        }
        return f;
    }

    /// <summary>
    /// argo-fov85-0007 and -0001 (14,400 and 11,700, digits 17-18 px high): at the x0.9 ladder step (digits up to 17.8 px)
    /// only the 17 px glyphs passed, and the finder made a tag of "14,4" (and "11,7"), which both readers then read as 144
    /// (117). A line with a digit-like glyph beside it, on the same rows, that is left out only for its height is cut
    /// short: it is no line at that step.
    /// </summary>
    [Fact]
    public void A_line_cut_short_by_the_height_range_is_not_a_line()
    {
        var a = PingTagFinder.Analyse(UnevenLargeTag());

        Assert.DoesNotContain(PingTagFinder.FindLines(a, 0.9), l => l.Bounds.X >= 70 && l.Bounds.X < 130);
        Assert.Empty(PingTagFinder.FindTags(a, 0.9));
    }

    /// <summary>The same tag at a step whose height range holds every digit is found whole.</summary>
    [Fact]
    public void An_uneven_large_tag_is_found_whole_where_every_digit_fits()
    {
        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(UnevenLargeTag()), 0.7));
        Assert.Equal("dd,ddd", Shape(tag.Text));
    }

    // ---- Fixtures --------------------------------------------------------------------------------

    private static string Screens => FixtureFactAttribute.ScreensDirectory()!;

    /// <summary>
    /// Hyun 044156 (14,000): the tag (pin at x 1891-1904, digits x 1913-1963, y 817-828) overlaps another
    /// contact's "31.0km" label, whose top row touches the digits' bottom row.
    /// </summary>
    [FixtureFact]
    public void Fixture_Hyun14000_Found()
    {
        var frame = Reference(Path.Combine(Screens, "capture-20261203-044156.png"));
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(frame));
        var tag = Assert.Single(tags, t => Inside(t.Text.Bounds, 1900, 805, 1975, 840));
        Assert.Equal("dd,ddd", Shape(tag.Text));
    }

    /// <summary>Hyun 044338 (3,400): a clean tag whose bold 4 was split into a digit and a fake comma.</summary>
    [FixtureFact]
    public void Fixture_Hyun3400_Found()
    {
        var frame = Reference(Path.Combine(Screens, "capture-20261203-044338.png"));
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(frame));
        var tag = Assert.Single(tags, t => Inside(t.Text.Bounds, 1900, 805, 1965, 835));
        Assert.Equal("d,ddd", Shape(tag.Text));
    }

    /// <summary>
    /// Every tag (rock and ship strip) the finder gave before the bold-digit fix, as "x,y,w,h:glyphs" at the
    /// 2160 reference ("S" = ship strip). Most are false candidates the reader refuses later; they are pinned
    /// so that a finder change shows up here. Update this table only on purpose.
    /// </summary>
    private static readonly Dictionary<string, string> Baseline = new()
    {
        ["capture-20261203-035817"] = "331,421,20,18:1",
        ["capture-20261203-035835"] = "1966,1112,30,17:1 2035,1039,27,24:1",
        ["capture-20261203-035852"] = "1934,1052,39,21:1 1932,994,49,32:2 2444,1232,112,16:12",
        ["capture-20261203-035907"] = "1897,831,56,22:5",
        ["capture-20261203-035913"] = "351,424,17,24:1 1554,1017,17,18:1 1896,833,57,22:6",
        ["capture-20261203-035919"] = "1397,1067,31,21:3 1894,832,59,22:6",
        ["capture-20261203-035927"] = "1896,834,60,21:6",
        ["capture-20261203-040011"] = "1423,484,24,27:1 1886,1333,27,25:1",
        ["capture-20261203-040022"] = "1196,667,24,16:2 1263,669,16,16:1 1291,755,23,14:3 1695,1271,30,19:1 1760,1283,19,17:1 1834,1234,25,19:5",
        ["capture-20261203-040045"] = "",
        ["capture-20261203-040114"] = "1169,663,19,16:1 1401,475,72,37:4 1794,1209,19,17:1 2019,961,25,27:1",
        ["capture-20261203-040121"] = "1765,1254,20,20:2 1768,1255,37,26:3 1882,805,24,27:4 1896,777,98,24:6",
        ["capture-20261203-040133"] = "1757,659,28,31:1",
        ["capture-20261203-040153"] = "1530,831,29,18:1",
        ["capture-20261203-040203"] = "1160,523,22,17:1 1727,1033,27,20:2 1802,995,18,22:1",
        ["capture-20261203-040222"] = "1910,985,20,18:2 1947,1035,38,24:4 2034,1266,30,17:1",
        ["capture-20261203-040225"] = "1639,904,23,16:1 1848,1031,21,21:1 1842,777,32,34:2",
        ["capture-20261203-040235"] = "",
        ["capture-20261203-040239"] = "1489,216,28,23:1 1881,1137,26,21:1",
        ["capture-20261203-041155"] = "1936,564,20,20:1 1954,557,32,24:1",
        ["capture-20261203-041658"] = "",
        ["capture-20261203-044156"] = "997,1687,25,17:1 1041,1615,25,19:1 2848,10,26,22:2 2887,6,20,15:1",
        ["capture-20261203-044300"] = "206,1068,29,20:2 465,463,30,33:2 900,23,40,21:2 969,13,40,18:3 1889,813,73,23:6 2440,5,26,16:2 S770,1493,58,15:5 S1605,931,49,14:3 S1889,813,73,22:6",
        ["capture-20261203-044338"] = "2844,1,23,23:1 S899,1436,34,20:4",
        ["capture-20261203-044353"] = "292,1068,20,16:2 885,37,43,22:3 1065,1675,38,23:2 1561,1148,47,25:3 1884,813,75,23:6 S782,1509,53,15:5 S1884,813,75,22:6",
        ["capture-20261203-044409"] = "275,1068,40,21:3 349,1970,21,16:2 391,529,22,21:1 466,419,34,29:2 474,433,31,29:2 1886,811,75,23:6 2835,2,32,26:2 S1323,1842,50,28:4 S1886,811,75,22:6",
        ["capture-20261203-044605"] = "1434,20,22,16:2 1937,1769,16,18:1 2414,1,22,22:1 2423,7,21,17:1 S770,1500,56,17:5",
        ["capture-20261203-044616"] = "",
        ["capture-20261203-045042"] = "996,1683,28,17:1 1300,906,35,24:4 1310,974,37,22:5 1337,977,18,18:1 S770,1498,56,14:5 S1441,1433,53,11:5 S1650,1314,32,11:4",
        ["capture-20261203-045058"] = "1066,1670,24,17:1 1156,1253,31,29:1 2517,9,26,17:2 S1439,1432,54,12:4 S2711,1572,47,17:4",
        ["capture-20261203-045110"] = "2439,1,28,16:2 3346,175,32,23:2",
        ["capture-20261203-045521"] = "165,1061,30,21:1 466,425,27,28:1 743,1314,27,17:2 994,1683,28,17:1 1043,1613,20,15:1 2828,6,32,19:2 S1787,814,78,16:6 S1891,813,72,17:6 S1990,816,74,14:5",
        ["capture-20261203-045729"] = "163,1062,27,21:1 3673,2001,19,18:2 S770,1491,56,14:5 S1789,813,78,15:6 S1893,812,72,16:6 S1991,815,72,14:5 S2337,1587,51,22:4",
        ["capture-20261203-045747"] = "S1788,813,78,15:8 S1892,812,73,17:6 S1991,815,74,14:6",
        ["snip-030422"] = "329,432,23,18:1 335,414,22,26:2 2817,653,38,21:4",
        ["snip-033009"] = "38,325,28,23:1 37,309,30,29:1 37,484,35,25:2 2026,488,24,23:1",
        ["snip-034833"] = "797,529,27,18:3 816,466,19,19:2 813,530,25,18:1",
    };

    /// <summary>
    /// The tags the bold-digit fix adds on purpose: the two Hyun tags (text regions as above). The Hyun rock pin
    /// is violet, so its line may also pass as a ship-strip candidate, as the Hyun 21,350 tag already does
    /// (044300 "1889,813" and "S1889,813"); the reader drops a strip candidate that overlaps a regular tag.
    /// </summary>
    private static bool IsIntendedNewTag(string name, TagCandidate t) => name switch
    {
        "capture-20261203-044156" => Inside(t.Text.Bounds, 1900, 805, 1975, 840),
        "capture-20261203-044338" => Inside(t.Text.Bounds, 1900, 805, 1965, 835),
        _ => false,
    };

    /// <summary>
    /// Every previously found tag (rock and ship strip) is still found with the same bounds and glyph count,
    /// and the only new tags are the two Hyun ones: no new false candidates, ship groups unchanged.
    /// </summary>
    [FixtureFact]
    public void Fixtures_PreviousTagsKept_NoNewTags()
    {
        var checkedFrames = 0;
        var problems = new List<string>();
        foreach (var (name, line) in Baseline)
        {
            var png = Path.Combine(Screens, name + ".png");
            if (!File.Exists(png)) continue;
            var a = PingTagFinder.Analyse(Reference(png));
            var found = PingTagFinder.FindTags(a).Concat(PingTagFinder.FindShipStripTags(a))
                .Select(t => (Key: $"{(t.ShipStrip ? "S" : "")}{t.Bounds.X},{t.Bounds.Y},{t.Bounds.Width},{t.Bounds.Height}:{t.Text.Glyphs.Count}", Tag: t))
                .ToList();
            var want = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var w in want.Where(w => !found.Any(f => f.Key == w)))
                problems.Add($"{name}: tag {w} no longer found (found {string.Join(" ", found.Select(f => f.Key))})");
            problems.AddRange(found.Where(f => !want.Contains(f.Key) && !IsIntendedNewTag(name, f.Tag)).Select(f => $"{name}: new tag {f.Key}"));
            checkedFrames++;
        }
        Assert.True(checkedFrames > 0);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
