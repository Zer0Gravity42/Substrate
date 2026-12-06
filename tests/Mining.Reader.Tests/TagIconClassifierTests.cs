using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// The rock-icon decision is made on the icon's shape only: the finder's icon mask is the pixels that stand
/// out from the tag's own box colour, so the HUD colour never reaches the classifier. One template set, no
/// per-ship or per-colour path.
/// </summary>
public class TagIconClassifierTests(ITestOutputHelper output)
{
    private const double Floor = TemplatePingReader.ConfidenceFloor;

    /// <summary>Argo MOLE look: orange pin (and orange unknown icon) on the dark translucent box.</summary>
    private static readonly SyntheticTags.Palette OrangeOnDark = SyntheticTags.Orange with { Alien = SyntheticTags.Orange.Pin };

    /// <summary>Gatac Hyun look: a grey pin (and grey unknown icon) on the indigo box.</summary>
    private static readonly SyntheticTags.Palette GreyOnIndigo = SyntheticTags.Indigo with { Pin = (0xa8, 0xa8, 0xb4), Alien = (0xa8, 0xa8, 0xb4) };

    /// <summary>The one icon template set: a rock pin harvested from an orange (Argo) tag, as the real one was.</summary>
    private static TemplateSet OrangeRockTemplates()
    {
        var t = new SyntheticTags(palette: SyntheticTags.Orange);
        var box = t.AddTag(10, 10, "1,234");
        var icons = new TemplateSet();
        icons.Add(TemplateHarvester.HarvestIcon(t.Frame, box, "rock"));
        return icons;
    }

    private static TagCandidate OnlyTag(SyntheticTags t) => Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(t.Frame)));

    public static TheoryData<string> Palettes => new() { "orange-on-dark", "grey-on-indigo" };

    private static SyntheticTags.Palette PaletteNamed(string name) => name == "orange-on-dark" ? OrangeOnDark : GreyOnIndigo;

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Rock_pin_is_rock_in_either_hud_colour(string palette)
    {
        var t = new SyntheticTags(palette: PaletteNamed(palette));
        t.AddTag(40, 30, "2,150");

        var (icon, score) = TagIconClassifier.Classify(OnlyTag(t).Icon, OrangeRockTemplates(), Floor);

        Assert.Equal(TagIcon.Rock, icon);
        Assert.True(score >= Floor, $"{palette}: {score:F3}");
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Non_rock_icon_is_not_rock_in_either_hud_colour(string palette)
    {
        var t = new SyntheticTags(palette: PaletteNamed(palette));
        t.AddTag(40, 30, "2,150", rockIcon: false);

        Assert.Equal(TagIcon.Unknown, TagIconClassifier.Classify(OnlyTag(t).Icon, OrangeRockTemplates(), Floor).Icon);
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Reader_gives_the_same_reading_in_either_hud_colour(string palette)
    {
        var digits = new TemplateSet();
        var training = new SyntheticTags(palette: SyntheticTags.Orange);
        foreach (var g in TemplateHarvester.HarvestText(training.Frame, training.AddTag(10, 10, "1,234,567,890"), "1,234,567,890"))
            digits.Add(g);
        var reader = new TemplatePingReader(digits, OrangeRockTemplates());
        var t = new SyntheticTags(width: 500, palette: PaletteNamed(palette));
        t.AddTag(20, 30, "2,150");
        t.AddTag(260, 30, "2,150", rockIcon: false);

        var reads = reader.Read(t.Frame).OrderBy(r => r.Bounds.X).ToList();

        Assert.Equal(2, reads.Count);
        Assert.Equal((PingReadKind.Number, (int?)2150, false), (reads[0].Kind, reads[0].Number, reads[0].UnknownIcon));
        Assert.Equal((PingReadKind.Unclear, (int?)null, true), (reads[1].Kind, reads[1].Number, reads[1].UnknownIcon));
    }

    private static bool[,] Mask(string[] rows, int from = 0, int count = -1)
    {
        if (count < 0) count = rows.Length - from;
        var m = new bool[count, rows[0].Length];
        for (var y = 0; y < count; y++)
            for (var x = 0; x < rows[0].Length; x++)
                m[y, x] = rows[from + y][x] == '#';
        return m;
    }

    /// <summary>
    /// A pin head alone (a ring over a point: what is left when a label hides the pin's base) is not the rock
    /// icon: rings with a tail are common (a 9, a 6, an O, a Q), so the head is no evidence of a rock.
    /// </summary>
    [Fact]
    public void Pin_head_alone_and_head_like_shapes_are_not_rock()
    {
        var icons = OrangeRockTemplates();
        var shapes = new Dictionary<string, bool[,]>
        {
            ["pin head (rows 0-11)"] = Mask(SyntheticTags.PinIcon, 0, 12),
            ["pin head with a stub of the base (rows 0-16)"] = Mask(SyntheticTags.PinIcon, 0, 17),
            ["digit 0"] = Mask(SyntheticTags.Glyphs['0']),
            ["digit 9"] = Mask(SyntheticTags.Glyphs['9']),
            ["digit 6"] = Mask(SyntheticTags.Glyphs['6']),
            ["bold 0"] = Mask(SyntheticTags.BoldGlyphs['0']),
            ["strip icon"] = Mask(SyntheticTags.StripIcon),
            ["alien icon"] = Mask(SyntheticTags.AlienIcon),
        };
        foreach (var (name, mask) in shapes)
        {
            var (icon, score) = TagIconClassifier.Classify(mask, icons, Floor);
            output.WriteLine($"{name}: {icon} {score:F3}");
            Assert.True(icon == TagIcon.Unknown, $"{name} classified {icon} at {score:F3}");
        }
    }

    // ---- Fixtures --------------------------------------------------------------------------------

    private static string Screens => FixtureFactAttribute.ScreensDirectory()!;

    private static TemplateSet FixtureIcons() =>
        TemplateSet.Load(Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", "icons"));

    private static Frame Reference(string png)
    {
        var json = Path.ChangeExtension(png, ".expected.json");
        var frame = FrameLoader.FromPng(png);
        var height = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? frame.Height : 2160;
        return FrameNormalizer.ToReference(frame, height).Frame;
    }

    /// <summary>
    /// Every tag classified Rock on any fixture, at any HUD-scale ladder step (1.0, x0.9, x1.1), as "frame:x,y" of
    /// the tag at the 2160 reference: the Argo rock tags (035907/913/919/927) and the Hyun ones whose pin shows
    /// whole (044300, 044338, 044353, 044409), with the one icon template harvested from an Argo tag. Nothing
    /// else, so ship strips and tagless frames get no Rock.
    /// </summary>
    private static readonly HashSet<string> RockTags =
    [
        "capture-20261203-035907:1897,831", "capture-20261203-035913:1896,833",
        "capture-20261203-035919:1894,832", "capture-20261203-035927:1896,834",
        "capture-20261203-044300:1889,813", "capture-20261203-044338:1885,809",
        "capture-20261203-044353:1884,813", "capture-20261203-044409:1886,811",
    ];

    [FixtureFact]
    public void Fixtures_rock_icon_found_in_both_hud_colours_and_nowhere_else()
    {
        var icons = FixtureIcons();
        var rocks = new Dictionary<string, HashSet<double>>();
        foreach (var png in Directory.EnumerateFiles(Screens, "*.png").Order(StringComparer.Ordinal))
        {
            var a = PingTagFinder.Analyse(Reference(png));
            foreach (var factor in new[] { 1.0, 0.9, 1.1 })
                foreach (var tag in PingTagFinder.FindTags(a, factor))
                {
                    var (icon, score) = TagIconClassifier.Classify(tag.Icon, icons, Floor);
                    if (icon == TagIcon.Unknown) continue;
                    var key = $"{Path.GetFileNameWithoutExtension(png)}:{tag.Bounds.X},{tag.Bounds.Y}";
                    output.WriteLine($"{key} x{factor}: {icon} {score:F3}");
                    Assert.Equal(TagIcon.Rock, icon);
                    if (!rocks.TryGetValue(key, out var factors)) rocks[key] = factors = [];
                    factors.Add(factor);
                }
        }
        Assert.Equal(RockTags.Order(), rocks.Keys.Order());
        // At every ladder step, not only at 1.0.
        Assert.All(rocks, r => Assert.Equal(3, r.Value.Count));
    }

    /// <summary>
    /// Hyun 044156 (14,000): another contact's "31.0km" label is welded to the digits and hides the pin's base, so
    /// the icon mask is the pin head with label fragments (10 x 14 px). Measured: 0.187 against the rock template
    /// (and 0.625 against the template's head alone): far under the floor, and a head is no evidence of a rock
    /// anyway (see <see cref="Pin_head_alone_and_head_like_shapes_are_not_rock"/>). Its icon is Unknown, and the
    /// tag reads Unclear with UnknownIcon: never a number, never a ship.
    /// </summary>
    [FixtureFact]
    public void Fixture_Hyun14000_head_only_icon_is_unknown()
    {
        var png = Path.Combine(Screens, "capture-20261203-044156.png");
        var frame = Reference(png);
        var tag = Assert.Single(PingTagFinder.FindTags(PingTagFinder.Analyse(frame)),
            t => t.Text.Bounds.X >= 1900 && t.Text.Bounds.X + t.Text.Bounds.Width <= 1975 && t.Text.Bounds.Y >= 805);
        Assert.True(tag.Welded);
        Assert.True(tag.Icon.GetLength(0) < 16, $"icon is {tag.Icon.GetLength(1)}x{tag.Icon.GetLength(0)}: no longer head-only?");

        var (icon, score) = TagIconClassifier.Classify(tag.Icon, FixtureIcons(), Floor);
        output.WriteLine($"044156 head-only icon: {icon} {score:F3}");
        Assert.Equal(TagIcon.Unknown, icon);

        var digits = TemplateSet.Load(Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates", "digits"));
        var reads = new TemplatePingReader(digits, FixtureIcons()).Read(frame);
        var r = Assert.Single(reads, x => x.Bounds.X <= 1913 && x.Bounds.X + x.Bounds.Width >= 1963 && x.Bounds.Y <= 817);
        Assert.Equal((PingReadKind.Unclear, true), (r.Kind, r.UnknownIcon));
        Assert.DoesNotContain(reads, x => x.Kind is PingReadKind.Number or PingReadKind.Ship);
    }
}
