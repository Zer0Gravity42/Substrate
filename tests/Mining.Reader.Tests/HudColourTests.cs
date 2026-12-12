using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;
using Mining.Reader.Hud;
using Mining.Reader.Ping;
using Mining.Reader.Templates;
using Xunit.Abstractions;

namespace Mining.Reader.Tests;

/// <summary>
/// HUD colour sampling (the game tag's box colour), ship-change detection and the colour fallback
/// chain, on synthetic frames; plus the measurement of the Argo orange on the user's fixtures.
/// </summary>
public class HudColourTests(ITestOutputHelper output)
{
    private static readonly Rgb Sky = new(8, 12, 24);
    private static readonly Rgb Indigo = new(92, 92, 220);

    private static Frame Fill(int w, int h, Rgb c)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            px[i * 4] = c.B;
            px[i * 4 + 1] = c.G;
            px[i * 4 + 2] = c.R;
            px[i * 4 + 3] = 255;
        }
        return new Frame(w, h, px);
    }

    private static void Paint(Frame f, int x0, int y0, int w, int h, Rgb c)
    {
        for (var y = y0; y < y0 + h; y++)
            for (var x = x0; x < x0 + w; x++)
            {
                var o = (y * f.Width + x) * 4;
                f.Bgra[o] = c.B;
                f.Bgra[o + 1] = c.G;
                f.Bgra[o + 2] = c.R;
            }
    }

    private static Rgb Blend(Rgb top, Rgb under, double alpha) => new(
        (byte)Math.Round(top.R * alpha + under.R * (1 - alpha)),
        (byte)Math.Round(top.G * alpha + under.G * (1 - alpha)),
        (byte)Math.Round(top.B * alpha + under.B * (1 - alpha)));

    /// <summary>A 200 x 60 dark sky with a 40 x 12 box of <paramref name="box"/> at <paramref name="alpha"/> (default: the game alpha) at (100, 24); the tag (icon + text) inside it.</summary>
    private static (Frame Frame, PixelRect Tag) BoxFrame(Rgb box, bool withTextAndIcon = false, double alpha = HudColourSampler.GameAlpha)
    {
        var f = Fill(200, 60, Sky);
        Paint(f, 100, 24, 40, 12, Blend(box, Sky, alpha));
        var tag = new PixelRect(105, 25, 32, 10);
        if (withTextAndIcon)
        {
            Paint(f, 105, 25, 7, 10, new Rgb(150, 110, 245));       // violet icon
            for (var x = 116; x < 136; x += 4)
                Paint(f, x, 27, 2, 7, new Rgb(0xe0, 0xf0, 0xff)); // near-white digit strokes
        }
        return (f, tag);
    }

    private static void Near(Rgb expected, Rgb? actual, int tolerance)
    {
        Assert.NotNull(actual);
        var a = actual.Value;
        Assert.True(Math.Abs(a.R - expected.R) <= tolerance && Math.Abs(a.G - expected.G) <= tolerance && Math.Abs(a.B - expected.B) <= tolerance,
            $"expected {expected} within {tolerance}, got {a}");
    }

    [Fact]
    public void A_box_tinting_at_the_game_alpha_samples_to_its_colour()
    {
        var (f, tag) = BoxFrame(Indigo);
        Near(Indigo, HudColourSampler.Sample(f, tag), 12);
    }

    /// <summary>
    /// A 50 % box (the brief's original case) un-blended at the game alpha overshoots by
    /// (0.5 / alpha - 1) x its distance from the sky: about 36 per channel for indigo over a dark sky at
    /// alpha 0.35 (it comes out about (128, 126, 255)), so the looser tolerance is 40. Un-blended at its
    /// own 50 % it is recovered within 12.
    /// </summary>
    [Fact]
    public void A_half_transparent_box_is_recovered_within_a_looser_tolerance()
    {
        var (f, tag) = BoxFrame(Indigo, alpha: 0.5);
        Near(Indigo, HudColourSampler.Sample(f, tag), 40);
        Near(Indigo, HudColourSampler.Sample(f, tag, 0.5), 12);
    }

    [Fact]
    public void A_near_grey_result_samples_null()
    {
        var (f, tag) = BoxFrame(new Rgb(150, 150, 160));
        Assert.Null(HudColourSampler.Sample(f, tag));
    }

    [Fact]
    public void The_recovered_colour_is_clamped()
    {
        // A box brighter than the model allows (as if over-exposed) clamps at 255 instead of wrapping.
        var f = Fill(200, 60, Sky);
        Paint(f, 100, 24, 40, 12, new Rgb(120, 40, 30));
        var c = HudColourSampler.Sample(f, new PixelRect(105, 25, 32, 10));
        static byte U(int inside, int sky) => (byte)Math.Clamp((int)Math.Round(sky + (inside - sky) / HudColourSampler.GameAlpha), 0, 255);
        Assert.Equal(255, c!.Value.R);
        Assert.Equal(new Rgb(255, U(40, 12), U(30, 24)), c);
    }

    [Fact]
    public void Text_and_icon_pixels_are_left_out()
    {
        var (f, tag) = BoxFrame(Indigo, withTextAndIcon: true);
        Near(Indigo, HudColourSampler.Sample(f, tag), 12);
    }

    [Fact]
    public void No_box_samples_null()
    {
        Assert.Null(HudColourSampler.Sample(Fill(200, 60, Sky), new PixelRect(105, 25, 32, 10)));
    }

    [Fact]
    public void A_box_that_cannot_be_told_from_the_sky_samples_null()
    {
        var (f, tag) = BoxFrame(new Rgb(14, 16, 26));
        Assert.Null(HudColourSampler.Sample(f, tag));
    }

    [Fact]
    public void A_tag_off_the_frame_or_degenerate_samples_null_without_throwing()
    {
        var (f, _) = BoxFrame(Indigo);
        Assert.Null(HudColourSampler.Sample(f, new PixelRect(190, 50, 32, 10)));
        Assert.Null(HudColourSampler.Sample(f, new PixelRect(-50, -50, 32, 10)));
        Assert.Null(HudColourSampler.Sample(f, new PixelRect(105, 25, 0, 0)));
        Assert.Null(HudColourSampler.Sample(f, new PixelRect(105, 25, -4, 10)));
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void Sampling_works_at_other_resolutions(double factor)
    {
        var (f, tag) = BoxFrame(Indigo, withTextAndIcon: true);
        var scaled = FrameNormalizer.Resize(f, factor);
        var r = new PixelRect((int)Math.Round(tag.X * factor), (int)Math.Round(tag.Y * factor),
            (int)Math.Round(tag.Width * factor), (int)Math.Round(tag.Height * factor));
        Near(Indigo, HudColourSampler.Sample(scaled, r), 12);
    }

    // Ship change: a 384 x 216 frame is a 3840 x 2160 screen at 10 %; the default region maps to (320, 8, 56, 42).
    private static Frame LabelFrame(int stripes)
    {
        var f = Fill(384, 216, Sky);
        for (var i = 0; i < stripes; i++)
            Paint(f, 324 + i * 8, 20, 4, 6, new Rgb(230, 230, 240));
        return f;
    }

    [Fact]
    public void Identical_frames_are_no_ship_change()
    {
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(LabelFrame(3)));
        Assert.False(d.Changed(LabelFrame(3)));
    }

    /// <summary>The frame index (1-based, after the first) at which Changed first reports true, or 0.</summary>
    private static int FirstChange(ShipChangeDetector d, IEnumerable<Frame> frames)
    {
        var i = 0;
        foreach (var f in frames)
        {
            i++;
            if (d.Changed(f)) return i;
        }
        return 0;
    }

    [Fact]
    public void A_persistent_label_change_is_a_ship_change_after_the_confirm_frames()
    {
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(LabelFrame(3)));
        Assert.Equal(ShipChangeDetector.ConfirmFrames, FirstChange(d, Enumerable.Range(0, 30).Select(_ => LabelFrame(6))));
        // Once confirmed, the new label is the reference: no further change.
        Assert.Equal(0, FirstChange(d, Enumerable.Range(0, 30).Select(_ => LabelFrame(6))));
        // And back to the old label is a change again, within the same bound.
        Assert.Equal(ShipChangeDetector.ConfirmFrames, FirstChange(d, Enumerable.Range(0, 30).Select(_ => LabelFrame(3))));
    }

    [Fact]
    public void A_transient_label_change_is_no_ship_change()
    {
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(LabelFrame(3)));
        var frames = Enumerable.Range(0, ShipChangeDetector.ConfirmFrames - 1).Select(_ => LabelFrame(6))
            .Append(LabelFrame(3))
            .Concat(Enumerable.Range(0, ShipChangeDetector.ConfirmFrames - 1).Select(_ => LabelFrame(6)));
        Assert.Equal(0, FirstChange(d, frames));
    }

    /// <summary>
    /// Live scene moving behind the region (sky brightness, stars, a beam or a planet edge sweeping
    /// through): every frame differs from the last, and from the reference, by many cells. Never a change.
    /// </summary>
    [Fact]
    public void Background_drift_inside_the_region_is_no_ship_change()
    {
        var rng = new Random(19);
        Frame Scene(int t)
        {
            var f = LabelFrame(3);
            // Sky brightness pulsing and a bright band (planet edge / beam) sweeping across the region.
            var sky = (byte)(20 + 60 * (t % 3));
            Paint(f, 320, 30, 56, 20, new Rgb(sky, (byte)(sky + 20), (byte)Math.Min(255, sky + 60)));
            Paint(f, 320 + (t * 7) % 56, 8, 6, 42, new Rgb(250, 240, 220));
            for (var s = 0; s < 12; s++) // stars
                Paint(f, 320 + rng.Next(54), 8 + rng.Next(40), 2, 2, new Rgb(255, 255, 255));
            return f;
        }
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(LabelFrame(3)));
        Assert.Equal(0, FirstChange(d, Enumerable.Range(0, 200).Select(Scene)));
    }

    [Fact]
    public void A_change_outside_the_label_region_is_no_ship_change()
    {
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        var a = LabelFrame(3);
        var b = LabelFrame(3);
        Paint(b, 10, 100, 100, 50, new Rgb(250, 120, 40));
        Assert.False(d.Changed(a));
        Assert.False(d.Changed(b));
    }

    [Fact]
    public void The_label_region_follows_the_resolution()
    {
        // The same screen at 1920 x 1080 (the 10 % frame enlarged 5x): the region maps to the same screen area.
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(FrameNormalizer.Resize(LabelFrame(3), 5)));
        Assert.False(d.Changed(FrameNormalizer.Resize(LabelFrame(3), 5)));
        var six = FrameNormalizer.Resize(LabelFrame(6), 5);
        Assert.Equal(ShipChangeDetector.ConfirmFrames, FirstChange(d, Enumerable.Repeat(six, 20)));
    }

    [Fact]
    public void A_new_frame_size_is_a_ship_change()
    {
        var d = new ShipChangeDetector(ShipChangeDetector.DefaultRegion);
        Assert.False(d.Changed(LabelFrame(3)));
        Assert.True(d.Changed(FrameNormalizer.Resize(LabelFrame(3), 2)));
    }

    [Fact]
    public void Known_colours()
    {
        Assert.Null(KnownShipColours.ByShipLabel("unknown"));
        Assert.Null(KnownShipColours.ByShipLabel(""));
        Assert.Null(KnownShipColours.ByShipLabel(null));
        Assert.Equal(KnownShipColours.GatacHyun, KnownShipColours.ByShipLabel("GATAC HYUN"));
        Assert.Equal(KnownShipColours.GatacHyun, KnownShipColours.ByShipLabel("Gatac Hyun"));
        Assert.Equal(KnownShipColours.Default, KnownShipColours.ByShipLabel("Argo MOLE"));
        // The Argo orange, measured with the sampler on the four Argo tag fixtures (median; see task-19-report.md).
        Assert.Equal(new Rgb(213, 128, 55), KnownShipColours.Default);
    }

    // The tracker: sampled, else last, else by ship label, else default.

    [Fact]
    public void Tracker_falls_back_to_the_default_then_takes_the_sample_and_keeps_it()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion));
        Assert.Equal(KnownShipColours.Default, t.Current);

        var (f, tag) = BoxFrame(Indigo);
        Near(Indigo, t.Observe(f, [tag]), 12);

        // A later frame without a box (same ship) keeps the colour; nothing is resampled.
        var sampled = t.Current;
        Assert.Equal(sampled, t.Observe(Fill(200, 60, Sky), [tag]));
        Assert.False(t.Pending);
    }

    [Fact]
    public void The_hyun_colour_is_the_cobalt_measured_on_the_hyun_tags()
    {
        // The sampler's reading of the Hyun tag captures capture-20261203-044353 (#5E68FF) and -044409 (#6170FF): their median.
        Assert.Equal(new Rgb(0x60, 0x6C, 0xFF), KnownShipColours.GatacHyun);
    }

    [Fact]
    public void Tracker_uses_the_ship_label_before_the_default()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion), () => "Gatac Hyun");
        Assert.Equal(KnownShipColours.GatacHyun, t.Current);
        Assert.Equal(KnownShipColours.GatacHyun, t.Observe(Fill(200, 60, Sky), [new PixelRect(105, 25, 32, 10)]));
    }

    [Fact]
    public void Tracker_keeps_a_known_ships_colour_whatever_the_sky_samples_as()
    {
        // Over a bright teal sky the box is hard to tell from the sky, and the sample comes out as the sky's colour.
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion), () => "GAMA_Hyun");
        var (f, tag) = BoxFrame(new Rgb(0, 127, 176));

        Assert.Equal(KnownShipColours.GatacHyun, t.Observe(f, [tag]));
        Assert.Equal(KnownShipColours.GatacHyun, t.Current);
    }

    [Fact]
    public void Tracker_follows_the_ship_label_when_it_changes()
    {
        var label = "GAMA_Hyun";
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion), () => label);
        Assert.Equal(KnownShipColours.GatacHyun, t.Current);

        label = "ARGO_MOLE";

        Assert.Equal(KnownShipColours.Default, t.Current);
    }

    [Fact]
    public void Tracker_samples_a_ship_it_does_not_know()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion), () => "MISC_Prospector");
        var (f, tag) = BoxFrame(Indigo);

        Near(Indigo, t.Observe(f, [tag]), 12);
    }

    [Fact]
    public void Tracker_resamples_after_a_ship_change_and_keeps_the_last_colour_when_that_fails()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion));
        var (f, tag) = BoxFrame(Indigo);
        var first = t.Observe(f, [tag]);
        Assert.False(t.Pending);

        // A new frame size counts as a ship change: sampling is due again; no box there keeps the last colour.
        var other = Fill(300, 80, Sky);
        Assert.Equal(first, t.Observe(other, [tag]));
        Assert.True(t.Pending);

        // A different colour replaces the old one only when a second sample agrees with it.
        var orange = new Rgb(200, 110, 40);
        var g = Fill(300, 80, Sky);
        Paint(g, 100, 24, 40, 12, Blend(orange, Sky, HudColourSampler.GameAlpha));
        Assert.Equal(first, t.Observe(g, [tag]));
        Assert.True(t.Pending);
        Near(orange, t.Observe(g, [tag]), 12);
        Assert.False(t.Pending);
    }

    [Fact]
    public void One_stray_sample_never_replaces_the_colour()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion));
        var (f, tag) = BoxFrame(Indigo);
        var first = t.Observe(f, [tag]);

        // Ship change (new size); then samples that disagree with each other: the colour stays.
        Assert.Equal(first, t.Observe(Fill(300, 80, Sky), [tag]));
        foreach (var c in new[] { new Rgb(200, 110, 40), new Rgb(40, 200, 90), new Rgb(220, 40, 160) })
        {
            var g = Fill(300, 80, Sky);
            Paint(g, 100, 24, 40, 12, Blend(c, Sky, HudColourSampler.GameAlpha));
            Assert.Equal(first, t.Observe(g, [tag]));
        }

        // A sample that agrees with the current colour ends the resample without a change.
        var same = Fill(300, 80, Sky);
        Paint(same, 100, 24, 40, 12, Blend(Indigo, Sky, HudColourSampler.GameAlpha));
        Assert.Equal(first, t.Observe(same, [tag]));
        Assert.False(t.Pending);
    }

    [Fact]
    public void Tracker_never_throws()
    {
        var t = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion), () => throw new InvalidOperationException("boom"));
        Assert.Equal(KnownShipColours.Default, t.Observe(new Frame(4, 4, new byte[3]), [new PixelRect(0, 0, 100, 100)]));
        Assert.Equal(KnownShipColours.Default, t.Observe(null, []));
    }

    /// <summary>
    /// Measures the tag box colour on the four Argo tag fixtures (the widest tag the tag finder finds
    /// in each: 2,000 / 11,700 / 17,080 / 15,600) and on the Hyun tag fixtures, for the report; asserts
    /// the Argo median is the hard-coded default and every Argo sample is orange (red well above blue).
    /// </summary>
    [FixtureFact]
    public void Fixtures_ArgoOrange()
    {
        if (MissingFrames(ArgoTagFrames))
        {
            output.WriteLine("skipped: the Argo tag captures are absent");
            return;
        }
        var screens = FixtureFactAttribute.ScreensDirectory()!;
        string[] argo = ["capture-20261203-035907", "capture-20261203-035913", "capture-20261203-035919", "capture-20261203-035927"];
        var samples = new List<Rgb>();
        foreach (var name in argo)
        {
            var s = Measure(Path.Combine(screens, name + ".png"));
            output.WriteLine($"[argo] {name}: {string.Join("; ", s.Select(x => $"{x.Tag} -> {x.Colour?.ToString() ?? "null"}"))}");
            var widest = s.OrderByDescending(x => x.Tag.Width).First();
            Assert.NotNull(widest.Colour);
            samples.Add(widest.Colour!.Value);
            Assert.True(widest.Colour!.Value.R > widest.Colour.Value.B + 80, $"{name}: {widest.Colour} is not orange");
        }
        var median = new Rgb(Median(samples.Select(c => c.R)), Median(samples.Select(c => c.G)), Median(samples.Select(c => c.B)));
        output.WriteLine($"[argo] median {median}; spread R {samples.Min(c => c.R)}-{samples.Max(c => c.R)}, G {samples.Min(c => c.G)}-{samples.Max(c => c.G)}, B {samples.Min(c => c.B)}-{samples.Max(c => c.B)}");
        Assert.Equal(median, KnownShipColours.Default);

        foreach (var name in new[] { "capture-20261203-044156", "capture-20261203-044300", "capture-20261203-044338", "capture-20261203-044353", "capture-20261203-044409" })
        {
            var path = Path.Combine(screens, name + ".png");
            if (!File.Exists(path)) continue;
            output.WriteLine($"[hyun] {name}: {string.Join("; ", Measure(path).Select(x => $"{x.Tag} -> {x.Colour?.ToString() ?? "null"}"))}");
        }
    }

    /// <summary>
    /// The reader and tracker together: the template ping reader (fixture templates, UI height 2160) on the
    /// Argo tag frames, then the Hyun tag frames; the tracker sees every non-ship reading's bounds. (The app
    /// passes only Resource and Complex tags, see AppHost.GameTags; with today's incomplete digit set most of
    /// these tags read Unclear, so this test feeds them all to exercise sampling on real tags.) The colour
    /// must be warm on Argo and blue-violet on Hyun: the frame size change between the groups is a ship
    /// change, and the Hyun colour replaces the Argo one once two Hyun samples agree.
    /// </summary>
    [FixtureFact]
    public void Fixtures_ReadPath_TakesArgoThenHyunColour()
    {
        var root = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates");
        if (!Directory.Exists(Path.Combine(root, "digits")) || !Directory.Exists(Path.Combine(root, "icons"))
            || MissingFrames([.. ArgoTagFrames, .. HyunTagFrames, "capture-20261203-044156", "capture-20261203-044338"]))
        {
            output.WriteLine("skipped: fixtures/templates or the Argo/Hyun tag captures are absent");
            return;
        }
        var reader = new ScaleAwarePingReader(new TemplatePingReader(
            TemplateSet.Load(Path.Combine(root, "digits")), TemplateSet.Load(Path.Combine(root, "icons"))), _ => 2160);
        var tracker = new HudColourTracker(new ShipChangeDetector(ShipChangeDetector.DefaultRegion, _ => 2160));
        var screens = FixtureFactAttribute.ScreensDirectory()!;
        Rgb Run(string name)
        {
            var f = FrameLoader.FromPng(Path.Combine(screens, name + ".png"));
            var reads = reader.Read(f);
            var c = tracker.Observe(f, reads.Where(r => r.Kind != PingReadKind.Ship).Select(r => r.Bounds));
            output.WriteLine($"{name}: {string.Join(", ", reads.Select(r => $"{r.Kind} '{r.Raw}' {r.Bounds}"))} -> {c} (sampled {tracker.Sampled?.ToString() ?? "none"})");
            return c;
        }
        foreach (var name in new[] { "capture-20261203-035907", "capture-20261203-035913", "capture-20261203-035919", "capture-20261203-035927" })
        {
            var c = Run(name);
            Assert.True(c.R > c.B, $"{name}: {c} is not warm");
        }
        foreach (var name in new[] { "capture-20261203-044156", "capture-20261203-044300", "capture-20261203-044338", "capture-20261203-044353", "capture-20261203-044409" })
            Run(name);
        var hyun = tracker.Current;
        Assert.True(hyun.B > hyun.R + 60 && hyun.B > hyun.G + 60, $"Hyun colour {hyun} is not blue-violet");
    }

    private static readonly string[] ArgoTagFrames = ["capture-20261203-035907", "capture-20261203-035913", "capture-20261203-035919", "capture-20261203-035927"];
    private static readonly string[] HyunTagFrames = ["capture-20261203-044300", "capture-20261203-044353", "capture-20261203-044409"];

    /// <summary>True when any of these captures is not in fixtures/screens (the fixture tests then skip cleanly).</summary>
    private static bool MissingFrames(IEnumerable<string> names)
    {
        var screens = FixtureFactAttribute.ScreensDirectory();
        return screens is null || names.Any(n => !File.Exists(Path.Combine(screens, n + ".png")));
    }

    /// <summary>The box's inside/outside medians on each fixture: the widest tag the finder finds (the read ping tag in every one).</summary>
    private static List<(string Name, (int R, int G, int B) Inside, (int R, int G, int B) Outside)> Boxes(string[] names)
    {
        var screens = FixtureFactAttribute.ScreensDirectory()!;
        var list = new List<(string, (int, int, int), (int, int, int))>();
        foreach (var name in names)
        {
            var f = FrameLoader.FromPng(Path.Combine(screens, name + ".png"));
            var tag = PingTagFinder.FindTags(PingTagFinder.Analyse(f)).OrderByDescending(t => t.Bounds.Width).First().Bounds;
            if (HudColourSampler.MeasureBox(f, tag) is { } m) list.Add((name, m.Inside, m.Outside));
        }
        return list;
    }

    /// <summary>
    /// Picks the game alpha: for each alpha 0.10-0.60 the un-blended (unclamped) colour of every Argo and
    /// Hyun tag, and the spread (per-channel max - min, summed over channels, Argo plus Hyun). The alpha
    /// with the least spread must be <see cref="HudColourSampler.GameAlpha"/> (within one step).
    /// </summary>
    [FixtureFact]
    public void Fixtures_AlphaSweep()
    {
        if (MissingFrames([.. ArgoTagFrames, .. HyunTagFrames]))
        {
            output.WriteLine("skipped: the Argo/Hyun tag captures are absent");
            return;
        }
        var argo = Boxes(ArgoTagFrames);
        var hyun = Boxes(HyunTagFrames);
        foreach (var (name, i, o) in argo.Concat(hyun))
            output.WriteLine($"{name}: inside {i}, outside {o}");
        static double U(int inside, int outside, double a) => outside + (inside - outside) / a;
        static double Spread(List<(string, (int R, int G, int B) I, (int R, int G, int B) O)> group, double a) =>
            group.Count < 2 ? 0 :
            new Func<(int R, int G, int B), int>[] { c => c.R, c => c.G, c => c.B }.Sum(ch =>
            {
                var v = group.Select(x => U(ch(x.I), ch(x.O), a)).ToList();
                return v.Max() - v.Min();
            });
        var best = (Alpha: 0.0, Spread: double.MaxValue);
        for (var step = 10; step <= 60; step++)
        {
            var a = step / 100.0;
            var s = Spread(argo, a) + Spread(hyun, a);
            output.WriteLine($"alpha {a:0.00}: spread argo {Spread(argo, a):0} + hyun {Spread(hyun, a):0} = {s:0}");
            if (s < best.Spread) best = (a, s);
        }
        output.WriteLine($"least spread at alpha {best.Alpha:0.00} ({best.Spread:0})");
        Assert.InRange(HudColourSampler.GameAlpha, best.Alpha - 0.011, best.Alpha + 0.011);
    }

    private static List<(PixelRect Tag, Rgb? Colour)> Measure(string png)
    {
        var f = FrameLoader.FromPng(png);
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(f));
        return tags.Select(t => (t.Bounds, HudColourSampler.Sample(f, t.Bounds))).ToList();
    }

    private static byte Median(IEnumerable<byte> values)
    {
        var v = values.Order().ToList();
        return v.Count % 2 == 1 ? v[v.Count / 2] : (byte)((v[v.Count / 2 - 1] + v[v.Count / 2] + 1) / 2);
    }
}
