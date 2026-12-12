using Mining.Core.Pipeline;
using Mining.Reader.Panel.Shape;
using Mining.Reader.Templates;

namespace Mining.Reader.Tests;

/// <summary>
/// The owner's two live frames (2026-12-04, saved with Ctrl+Alt+W) and the label-column shapes cut from the owner's
/// frames (models\panel-columns, git-ignored); skips when either is missing.
/// </summary>
public sealed class LivePanelFactAttribute : FactAttribute
{
    public static string Misreads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay", "misreads");
    public static string Pilot => Path.Combine(Misreads, "20261204-045034-419", "frame.png");
    public static string Mining => Path.Combine(Misreads, "20261204-045318-204", "frame.png");
    public static string? Models => FixtureFactAttribute.ProjectRoot() is { } root ? Path.Combine(root, "models") : null;

    public LivePanelFactAttribute()
    {
        if (!File.Exists(Pilot) || !File.Exists(Mining)) Skip = "the live misread frames are not on this machine";
        else if (Models is not { } m || !File.Exists(Path.Combine(m, "panel-columns", "Q.col")) || !File.Exists(Path.Combine(m, "panel-columns", "W.col")))
            Skip = "no label-column shapes in models\\panel-columns";
    }
}

public class ShapePanelTests
{
    [Fact]
    public void The_rows_share_one_right_edge_so_glare_behind_one_row_does_not_move_it()
    {
        // argo-fov85-0092 (2026-12-08): a bright rock-lit background on the panel's right half counted as text, the rows' ink
        // ran to 3488 instead of 3418, the right-aligned quality was cut in the wrong place, never placed, and the whole panel was refused.
        Assert.Equal(3418 + 4, ShapePanelReader.SharedRightEdge([3418, 3488, 3419, 3488], slack: 4));
        Assert.Equal(3418 + 4, ShapePanelReader.SharedRightEdge([3418, 3419], slack: 4));
    }

    [Fact]
    public void One_row_alone_cannot_tell_glare_from_text_so_nothing_is_cut()
    {
        Assert.Equal(int.MaxValue, ShapePanelReader.SharedRightEdge([3488], slack: 4));
        Assert.Equal(int.MaxValue, ShapePanelReader.SharedRightEdge([], slack: 4));
    }

    [Fact]
    public void Ncc_finds_a_pattern_where_it_was_put()
    {
        var rng = new Random(7);
        var image = new GreyPlane(200, 150);
        for (var i = 0; i < image.Data.Length; i++) image.Data[i] = rng.Next(40);
        var templ = new GreyPlane(20, 12);
        for (var i = 0; i < templ.Data.Length; i++) templ.Data[i] = rng.Next(256);
        for (var y = 0; y < 12; y++)
            for (var x = 0; x < 20; x++)
                image.Data[(53 + y) * 200 + 81 + x] = templ.Data[y * 20 + x] * 0.5f + 30;
        var p = Ncc.Peak(image, templ, 0, 0, 200, 150)!.Value;
        Assert.Equal(81, p.X, 0.5);
        Assert.Equal(53, p.Y, 0.5);
        Assert.True(p.Score > 0.99);
    }

    [Fact]
    public void Layouts_load_with_the_measured_mole_places()
    {
        var l = PanelLayouts.Default;
        var q = l.ByLetter['Q'];
        var w = l.ByLetter['W'];
        Assert.Equal(PanelInk.RedOverBlue, q.Ink);
        Assert.Equal((114.8, 8.6), q.Figure(0));
        Assert.Equal((114.8, 58.6), q.Figure(2));
        Assert.Equal(115.8 - 2 * 2.2, w.Figure(2).X, 6);
        Assert.Equal(10.9 + 2 * 24.3, w.Figure(2).Bottom, 6);
        Assert.Equal(0.72, q.Bar);
        Assert.Equal(0.85, w.Bar);
        Assert.Equal(10, l.ByLetter.Count);
        var a = l.ByLetter['A'];
        Assert.Equal(0.72, a.Bar);
        Assert.Equal((116.2, 9.6), a.Figure(0));
    }

    [Fact]
    public void Finder_names_the_seat_and_size_of_a_column_drawn_on_a_frame()
    {
        // A made-up column shape (not the game's), drawn in red over blue at the pilot seat's place and size.
        var rng = new Random(3);
        var grey = new GreyPlane(78, 70);
        for (var y = 0; y < 70; y += 5)
            for (var x = 0; x < 78; x++)
                if ((x / 6 + y / 5) % 3 != 0) for (var k = 0; k < 3 && y + k < 70; k++) grey.Data[(y + k) * 78 + x] = 230;
        var shape = new LabelColumnShape('Q', grey, 1);
        const double scale = 1.47, ax = 2669, ay = 1020;
        var f = new Frame(3840, 2160, new byte[3840 * 2160 * 4]);
        for (var i = 0; i < f.Bgra.Length; i += 4) { var v = (byte)rng.Next(60); f.Bgra[i] = v; f.Bgra[i + 1] = v; f.Bgra[i + 2] = v; }
        var sized = shape.At(scale);
        var (x0, y0) = ((int)Math.Round(ax - 3 * scale), (int)Math.Round(ay - 3 * scale));
        for (var y = 0; y < sized.Height; y++)
            for (var x = 0; x < sized.Width; x++)
            {
                var i = ((y0 + y) * 3840 + x0 + x) * 4;
                f.Bgra[i] = 20;
                f.Bgra[i + 2] = (byte)Math.Min(255, 20 + sized[x, y]);
            }
        var found = new LabelColumnFinder([shape]).Search(f);
        var c = Assert.Single(found);
        Assert.Equal('Q', c.Letter);
        Assert.True(c.Score > 0.9, $"score {c.Score}");
        Assert.Equal(scale, c.Scale, 0.05);
        Assert.Equal(ax, c.X, 2.0);
        Assert.Equal(ay, c.Y, 2.0);
    }

    private static ShapePanelReader LiveReader(bool lineReader = false)
    {
        var models = LivePanelFactAttribute.Models!;
        var line = lineReader ? Mining.Reader.Text.LineTextModel.TryLoad(Path.Combine(models, "textline"), out _) : null;
        return new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")), LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")),
            NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")),
            words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")),
            lineText: line is null ? null : new Mining.Reader.Panel.LineModelPanelText(line));
    }

    private static void AssertLindinium(Mining.Core.Reading.PanelReading? r, double resistance)
    {
        Assert.NotNull(r);
        Assert.Equal(19772, r!.MassKg);
        Assert.Equal(resistance, r.ResistancePct);
        Assert.Equal(260.39, r.Instability!.Value, 3);
        Assert.Equal(17.85, r.TotalScu!.Value, 3);
        Assert.Equal(["13.74% LINDINIUM (ORE) 585", "38.55% LINDINIUM (ORE) 305", "9.17% TUNGSTEN (ORE) 530", "38.51% INERT MATERIALS 0"],
            r.Rows.Select(x => $"{x.Percent:0.00}% {x.OreText} {x.Quality}").ToList());
    }

    [LivePanelFact]
    public void Live_pilot_frame_reads_every_field()
    {
        var reader = LiveReader(lineReader: true);
        AssertLindinium(reader.Read(Frame(LivePanelFactAttribute.Pilot)), 60);
    }

    [LivePanelFact]
    public void Live_mining_frame_reads_every_field_with_its_green_resistance_and_impossible_badge()
    {
        var reader = LiveReader(lineReader: true);
        var r = reader.Read(Frame(LivePanelFactAttribute.Mining));
        AssertLindinium(r, 42);
        Assert.Equal(Mining.Core.Reading.Badge.Impossible, r!.Badge);
    }

    [Fact]
    public void Formats_hold_the_panel_figures_only()
    {
        Assert.True(ShapeRowReader.WholeFormat("19772"));
        Assert.False(ShapeRowReader.WholeFormat("01772"));
        Assert.True(ShapeRowReader.PercentFormat("0%"));
        Assert.False(ShapeRowReader.PercentFormat("060%"));
        Assert.True(ShapeRowReader.TwoPlacesFormat("260.39"));
        Assert.False(ShapeRowReader.TwoPlacesFormat("260.3"));
        Assert.False(ShapeRowReader.TwoPlacesFormat("0260.39"));
    }

    [Theory]
    [InlineData("ANTAINIUM (RAW", "QUANTAINIUM (RAW)")]
    [InlineData("HEPHAESTANITE (F", "HEPHAESTANITE")]
    [InlineData("RAW SILICON", "RAW SILICON")]
    public void A_name_the_panel_clips_is_known_by_its_stretch(string read, string name)
    {
        var vocabulary = Mining.Reader.Panel.PanelNames.Vocabulary(Mining.Core.Ores.OreCatalog.Default);
        var got = Mining.Reader.Panel.PanelNames.Match(read, vocabulary, out _) ?? Mining.Reader.Panel.PanelNames.MatchWindow(read, vocabulary, out _);
        Assert.Equal(name, got);
    }

    [Theory]
    [InlineData("AN")]
    [InlineData("ITE (RAW)")]
    public void A_stretch_that_fits_several_names_is_refused(string read)
    {
        var vocabulary = Mining.Reader.Panel.PanelNames.Vocabulary(Mining.Core.Ores.OreCatalog.Default);
        Assert.Null(Mining.Reader.Panel.PanelNames.MatchWindow(read, vocabulary, out _));
    }

    private static Frame Frame(string path) => FrameLoader.FromPng(path);

    [LivePanelFact]
    public void Live_pilot_frame_is_the_pilot_seat_with_its_figures_where_the_layout_puts_them()
    {
        var reader = LiveReader();
        reader.Read(Frame(LivePanelFactAttribute.Pilot));
        var t = reader.LastStages;
        Assert.Equal('Q', t.Column!.Letter);
        Assert.True(t.Column.Score >= 0.85, $"score {t.Column.Score}");
        Assert.Equal(1.47, t.Column.Scale, 0.03);
        Assert.Equal(2669, t.Column.X, 3.0);
        Assert.Equal(1020, t.Column.Y, 3.0);
        // Stage 11: the mass's numerals (measured 2840-2900, rows 1022-1036) lie inside the mass field's box.
        var mass = t.Fields.First(f => f.Name == "mass").Box;
        Assert.InRange(mass.X, 2815, 2840);
        Assert.InRange(mass.Y, 1000, 1021);
        Assert.InRange(mass.Y + mass.Height, 1033, 1045);
    }

    [LivePanelFact]
    public void Live_mining_frame_is_the_turret_with_its_sheared_rows_and_the_impossible_bar_between()
    {
        var reader = LiveReader();
        var r = reader.Read(Frame(LivePanelFactAttribute.Mining));
        var t = reader.LastStages;
        Assert.Equal('W', t.Column!.Letter);
        Assert.True(t.Column.Score >= 0.85, $"score {t.Column.Score}");
        Assert.Equal(1.905, t.Column.Scale, 0.04);
        // Rows start further left each row down (measured: mass 3258, instability 3251).
        var mass = t.Fields.First(f => f.Name == "mass").Box;
        var inst = t.Fields.First(f => f.Name == "instability").Box;
        Assert.InRange(mass.X - inst.X, 6, 11);
        Assert.InRange(inst.Y + inst.Height, 1012, 1028);
        Assert.Equal(Mining.Core.Reading.Badge.Impossible, r!.Badge);
    }

    [LivePanelFact]
    public void Live_frames_pin_their_size_with_composition_and_scu()
    {
        var reader = LiveReader();
        foreach (var (path, scale) in new[] { (LivePanelFactAttribute.Pilot, 1.47), (LivePanelFactAttribute.Mining, 1.905) })
        {
            reader.Read(Frame(path));
            var t = reader.LastStages;
            Assert.True(t.Pinned, t.PinNote);
            Assert.Equal(scale, t.Column!.Scale, 0.01);
        }
    }

    [LivePanelFact]
    public void A_swaying_turret_panel_is_pinned_to_its_size_and_its_volume_reads()
    {
        // The owner's turret frame with the HUD swayed: the column matches at 1.829, the panel stands at about 1.85.
        var path = Path.Combine(@"C:\MiningTraining", "raw", "argo-fov85-0075.png");
        if (!File.Exists(path)) return; // the capture is the owner's, not in the repository
        var reader = LiveReader(lineReader: true);
        var r = reader.Read(Frame(path));
        Assert.True(reader.LastStages.Pinned, reader.LastStages.PinNote);
        Assert.InRange(reader.LastStages.Column!.Scale, 1.84, 1.87);
        Assert.Equal(3.32, r!.TotalScu!.Value, 3);
        Assert.Equal(4253, r.MassKg);
    }
}

public class LivePanelTrackerTests
{
    private static Frame Shifted(Frame f, int dx, int dy)
    {
        var o = new Frame(f.Width, f.Height, new byte[f.Bgra.Length]);
        for (var y = 0; y < f.Height; y++)
        {
            var sy = y - dy;
            if (sy < 0 || sy >= f.Height) continue;
            for (var x = 0; x < f.Width; x++)
            {
                var sx = x - dx;
                if (sx < 0 || sx >= f.Width) continue;
                Array.Copy(f.Bgra, (sy * f.Width + sx) * 4, o.Bgra, (y * f.Width + x) * 4, 4);
            }
        }
        return o;
    }

    private static Frame Piece(Frame f, Mining.Core.Reading.PixelRect r)
    {
        var p = new Frame(r.Width, r.Height, new byte[r.Width * r.Height * 4]);
        for (var y = 0; y < r.Height; y++)
            Array.Copy(f.Bgra, ((r.Y + y) * f.Width + r.X) * 4, p.Bgra, y * r.Width * 4, r.Width * 4);
        return p;
    }

    [LivePanelFact]
    public void With_no_panel_the_search_rests_and_a_glance_at_the_last_place_brings_the_full_look_back()
    {
        var models = LivePanelFactAttribute.Models!;
        var now = TimeSpan.Zero;
        var reader = new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")), LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")),
            NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")), words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")))
        { SearchRest = TimeSpan.FromSeconds(1.5), Clock = () => now };
        var panel = FrameLoader.FromPng(LivePanelFactAttribute.Pilot);
        var blank = new Mining.Core.Pipeline.Frame(panel.Width, panel.Height, new byte[panel.Bgra.Length]);

        Assert.NotNull(reader.Read(panel));
        now += TimeSpan.FromSeconds(0.2);
        Assert.Null(reader.Read(blank)); // the panel went: one full look finds nothing
        Assert.False(reader.LastStages.Reject?.StartsWith("resting", StringComparison.Ordinal) ?? false);
        now += TimeSpan.FromSeconds(0.2);
        Assert.Null(reader.Read(blank));
        Assert.StartsWith("resting", reader.LastStages.Reject);
        now += TimeSpan.FromSeconds(0.2);
        Assert.NotNull(reader.Read(panel)); // back where it stood: the glance calls the full look within the rest
        Assert.Equal('Q', reader.Read(panel)!.Seat);
    }

    [LivePanelFact]
    public void Both_seats_panels_are_followed_frame_to_frame_in_a_few_milliseconds()
    {
        var models = LivePanelFactAttribute.Models!;
        var reader = new Mining.Reader.Frames.ScaleAwarePanelReader(new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")),
            LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")), NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")),
            words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns"))));
        foreach (var path in new[] { LivePanelFactAttribute.Pilot, LivePanelFactAttribute.Mining })
        {
            var frame = FrameLoader.FromPng(path);
            var r = reader.Read(frame)!;
            Assert.True(r.Anchored);
            var tracker = PanelTracker.From(frame, r.Bounds)!;
            var moved = Shifted(frame, 9, -6);
            var at = tracker.SearchRect();
            var piece = Piece(moved, at);
            var times = new List<double>();
            TrackShift? shift = null;
            for (var i = 0; i < 15; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                shift = tracker.Track(piece, at);
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Assert.NotNull(shift);
            Assert.Equal(9, shift!.Value.Dx, 0.6);
            Assert.Equal(-6, shift.Value.Dy, 0.6);
            Assert.True(shift.Value.Score > 0.9, $"score {shift.Value.Score}");
            Assert.True(times[7] < 8, $"median {times[7]:0.0} ms over a {at.Width}x{at.Height} piece");
        }
    }
}

/// <summary>The Hyun's label column (models\panel-columns\A.col, cut from the owner's Hyun frames) and a Hyun frame; skips when either is missing.</summary>
public sealed class HyunColumnFactAttribute : FactAttribute
{
    public static string Raw => @"C:\MiningTraining\raw";
    public static string Hyun => Path.Combine(Raw, "gatac-fov85-0086.png");

    public HyunColumnFactAttribute()
    {
        if (LivePanelFactAttribute.Models is not { } m || !File.Exists(Path.Combine(m, "panel-columns", "A.col"))) Skip = "no Hyun label column in models/panel-columns";
        else if (!File.Exists(Hyun)) Skip = "no Hyun frame in " + Raw;
    }
}

public class HyunColumnTests
{
    private static LabelColumnFinder Finder() =>
        new(LabelColumnShape.LoadFolder(Path.Combine(LivePanelFactAttribute.Models!, "panel-columns")));

    [HyunColumnFact]
    public void Hyun_frame_column_is_A()
    {
        var best = Finder().Search(FrameLoader.FromPng(HyunColumnFactAttribute.Hyun))[0];
        Assert.Equal('A', best.Letter);
        Assert.True(best.Score >= 0.72, $"score {best.Score}");
    }

    [HyunColumnFact]
    public void Argo_frame_with_the_hyun_preferred_still_finds_the_pilot_seat()
    {
        if (!File.Exists(LivePanelFactAttribute.Pilot)) return;
        var best = Finder().Search(FrameLoader.FromPng(LivePanelFactAttribute.Pilot), new HashSet<char> { 'A' })[0];
        Assert.Equal('Q', best.Letter);
    }

    [HyunColumnFact]
    public void Hyun_frame_with_the_argo_preferred_still_finds_the_hyun()
    {
        var best = Finder().Search(FrameLoader.FromPng(HyunColumnFactAttribute.Hyun), new HashSet<char> { 'Q', 'W' })[0];
        Assert.Equal('A', best.Letter);
    }

    [HyunColumnFact]
    public void Noise_gives_no_column_at_its_bar()
    {
        var rng = new Random(11);
        var f = new Frame(3840, 2160, new byte[3840 * 2160 * 4]);
        rng.NextBytes(f.Bgra);
        var layouts = PanelLayouts.Default;
        Assert.DoesNotContain(Finder().Search(f), c => c.Score >= layouts.ByLetter[c.Letter].Bar - layouts.Trial);
    }
}

public class LookWindowTests
{
    private static readonly LabelColumn Last = new('Q', 2669, 1020, 1.47, 0.9, PanelInk.RedOverBlue);

    [Fact]
    public void The_window_is_around_the_last_labels()
    {
        var (x, y, w, h) = LabelColumnFinder.WindowFor(3840, 2160, Last, pass: 1);
        Assert.InRange(Last.X, x, x + w);
        Assert.InRange(Last.Y, y, y + h);
        Assert.Equal((int)Math.Round(700 * 1.47), w);
        Assert.Equal((int)Math.Round(520 * 1.47), h);
    }

    [Fact]
    public void Every_twelfth_pass_looks_at_the_whole_frame_and_none_without_a_last_column_looks_at_the_band()
    {
        Assert.Equal((0, 0, 3840, 2160), LabelColumnFinder.WindowFor(3840, 2160, Last, pass: 11));
        Assert.Equal(LabelColumnFinder.HudBand(3840, 2160), LabelColumnFinder.WindowFor(3840, 2160, null, pass: 1));
        Assert.Equal(LabelColumnFinder.HudBand(3840, 2160), LabelColumnFinder.WindowFor(3840, 2160, null, pass: 11));
    }

    [LivePanelFact]
    public void A_glance_finds_the_column_moved_by_40_pixels()
    {
        var finder = new LabelColumnFinder(LabelColumnShape.LoadFolder(Path.Combine(LivePanelFactAttribute.Models!, "panel-columns")));
        var f = FrameLoader.FromPng(LivePanelFactAttribute.Pilot);
        var first = finder.Search(f)[0];
        var moved = new Frame(f.Width, f.Height, new byte[f.Bgra.Length]);
        for (var y = 0; y < f.Height; y++)
            Array.Copy(f.Bgra, y * f.Width * 4, moved.Bgra, (y * f.Width + 40) * 4, (f.Width - 40) * 4);
        var glance = finder.Glance(moved, first);
        Assert.NotNull(glance);
        Assert.Equal('Q', glance!.Letter);
        Assert.Equal(first.X + 40, glance.X, 2.0);
        Assert.Equal(first.Scale, glance.Scale, 3);
    }

    /// <summary>A warm glance costs a few milliseconds (timing run only: MINING_TIMING=1, -c Release, nothing else running).</summary>
    [GlanceTimingFact]
    public void A_warm_glance_takes_under_ten_milliseconds()
    {
        if (!File.Exists(LivePanelFactAttribute.Pilot) || LivePanelFactAttribute.Models is not { } models) return;
        var finder = new LabelColumnFinder(LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")));
        var f = FrameLoader.FromPng(LivePanelFactAttribute.Pilot);
        var first = finder.Search(f)[0];
        finder.Glance(f, first);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10; i++) finder.Glance(f, first);
        Assert.True(watch.Elapsed.TotalMilliseconds / 10 < 10, $"glance took {watch.Elapsed.TotalMilliseconds / 10:0.0} ms");
    }
}

/// <summary>A timing run of the glance alone: MINING_TIMING=1 and the live frames and shapes.</summary>
public sealed class GlanceTimingFactAttribute : FactAttribute
{
    public GlanceTimingFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MINING_TIMING") != "1") Skip = "timing run: set MINING_TIMING=1 (use -c Release)";
        else if (new LivePanelFactAttribute().Skip is { } why) Skip = why;
    }
}

/// <summary>The rest between searches is the pipeline's to allow: while a panel is up every look is a full one.</summary>
public class ShapePanelRestTests
{
    private static ShapePanelReader Resting(Func<TimeSpan> clock)
    {
        var models = LivePanelFactAttribute.Models!;
        return new ShapePanelReader(TemplateSet.Load(Path.Combine(models, "panel")), LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns")),
            NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals")),
            words: LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")))
        { SearchRest = TimeSpan.FromSeconds(1.5), Clock = clock };
    }

    [LivePanelFact]
    public void An_empty_screen_rests_between_searches_and_says_so_unless_the_pipeline_forbids_it()
    {
        var now = TimeSpan.Zero;
        var reader = Resting(() => now);
        var empty = new Mining.Core.Pipeline.Frame(3840, 2160, new byte[3840 * 2160 * 4]);

        Assert.Null(reader.Read(empty));
        Assert.False(reader.LastLookRested); // the first look searches
        now += TimeSpan.FromMilliseconds(200);
        Assert.Null(reader.Read(empty));
        Assert.True(reader.LastLookRested);

        reader.MayRest = false;
        now += TimeSpan.FromMilliseconds(200);
        Assert.Null(reader.Read(empty));
        Assert.False(reader.LastLookRested); // a full search
    }
}
