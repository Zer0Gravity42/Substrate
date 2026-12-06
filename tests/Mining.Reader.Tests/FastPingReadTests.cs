using Mining.Core.Health;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.Reader.Tests;

/// <summary>
/// The full-frame speed measures of the template ping reader (universal reader Task 6a) never change a reading:
/// glyph cells matched in parallel, the finder's tags for every ladder step found once per frame (in the background,
/// shared by the ladder and the hidden-icon look-ahead), and glyph matches kept across frames. Each measure is checked
/// against the reader with every measure off (the pre-6a reader), reading for reading.
/// </summary>
public class FastPingReadTests
{
    private const string TrainingText = "1,234,567,890";

    private static (TemplateSet Digits, TemplateSet Icons) Train()
    {
        var t = new SyntheticTags();
        var box = t.AddTag(10, 10, TrainingText);
        var digits = new TemplateSet();
        foreach (var g in TemplateHarvester.HarvestText(t.Frame, box, TrainingText))
            digits.Add(g);
        var icons = new TemplateSet();
        icons.Add(TemplateHarvester.HarvestIcon(t.Frame, box, "rock"));
        return (digits, icons);
    }

    /// <summary>The reader as it was before Task 6a: one thread, no finder prefetch, matches kept for one frame only.</summary>
    private static TemplatePingReader Reference(TemplateSet digits, TemplateSet icons, ReaderHealth? health = null) =>
        new(digits, icons, health) { ParallelMatching = false, PrefetchFinder = false, KeepMatchesAcrossFrames = false };

    /// <summary>Synthetic frames covering numbers, unclear and refused reads, a ship pair, an unknown icon, the ladder and a blank frame.</summary>
    private static List<Frame> Frames()
    {
        var frames = new List<Frame>();

        var a = new SyntheticTags(width: 600, height: 160);
        a.AddTag(20, 20, "7,680");
        a.AddTag(250, 20, "11,700");
        a.AddTag(20, 90, "2,000", rockIcon: false);
        frames.Add(a.Frame);

        var ship = new SyntheticTags(width: 600, height: 120);
        ship.AddTag(20, 30, "1,250");
        ship.AddTag(20 + 140, 30, "3,400");
        frames.Add(ship.Frame);

        var strip = new SyntheticTags(width: 600, height: 120);
        strip.AddStripTag(20, 20, "1,234");
        strip.AddStripTag(140, 20, "5,678");
        strip.AddTag(20, 70, "17,080");
        frames.Add(strip.Frame);

        var big = new SyntheticTags(width: 400, height: 120, scale: 1.4); // read at x0.9 on the ladder
        big.AddTag(20, 30, "15,600");
        frames.Add(big.Frame);

        frames.Add(new SyntheticTags().Frame); // nothing to read

        var bar = new SyntheticTags(width: 500, height: 120);
        bar.AddTag(20, 30, "38,400");
        bar.AddBar(200, 34, 60, 30);
        frames.Add(bar.Frame);
        return frames;
    }

    [Fact]
    public void Every_speed_measure_together_reads_exactly_as_the_reference_reader()
    {
        var (digits, icons) = Train();
        var reference = Reference(digits, icons);
        var fast = new TemplatePingReader(digits, icons);
        var frames = Frames();

        // Twice through, so the second pass reads every cell from the kept matches.
        foreach (var f in frames.Concat(frames))
            Assert.Equal(reference.Read(f), fast.Read(f));
        Assert.Equal(reference.Scales.Factor, fast.Scales.Factor);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Each_speed_measure_alone_reads_exactly_as_the_reference_reader(bool parallel, bool prefetch, bool keep)
    {
        var (digits, icons) = Train();
        var reference = Reference(digits, icons);
        var measured = new TemplatePingReader(digits, icons) { ParallelMatching = parallel, PrefetchFinder = prefetch, KeepMatchesAcrossFrames = keep };

        foreach (var f in Frames().Concat(Frames()))
            Assert.Equal(reference.Read(f), measured.Read(f));
    }

    [Fact]
    public void A_cell_matched_on_an_earlier_frame_is_not_matched_again()
    {
        var (digits, icons) = Train();
        var reader = new TemplatePingReader(digits, icons);
        var frame = Frames()[0];

        var first = reader.Read(frame);
        var matched = reader.CellsMatched;
        var second = reader.Read(frame);

        Assert.True(matched > 0);
        Assert.Equal(matched, reader.CellsMatched); // the still scene's second read matched nothing
        Assert.Equal(first, second);
    }

    [Fact]
    public void Without_kept_matches_every_frame_matches_its_cells_again()
    {
        var (digits, icons) = Train();
        var reader = new TemplatePingReader(digits, icons) { KeepMatchesAcrossFrames = false };
        var frame = Frames()[0];

        reader.Read(frame);
        var matched = reader.CellsMatched;
        reader.Read(frame);

        Assert.Equal(2 * matched, reader.CellsMatched);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_thread_cap_is_honoured_and_changes_no_reading(int cap)
    {
        var (digits, icons) = Train();
        var reference = Reference(digits, icons);
        var capped = new TemplatePingReader(digits, icons) { MaxThreads = cap, KeepMatchesAcrossFrames = false };

        for (var pass = 0; pass < 5; pass++)
            foreach (var f in Frames())
                Assert.Equal(reference.Read(f), capped.Read(f));

        Assert.InRange(capped.PeakThreads, 1, cap);
    }

    [Fact]
    public void The_default_thread_cap_is_a_quarter_of_the_processors_from_2_to_4()
    {
        Assert.Equal(Math.Clamp(Environment.ProcessorCount / 4, 2, 4), TemplatePingReader.DefaultMaxThreads);
        Assert.Equal(TemplatePingReader.DefaultMaxThreads, new TemplatePingReader(new TemplateSet(), new TemplateSet()).MaxThreads);
    }

    [Fact]
    public void Kept_matches_are_bounded()
    {
        var (digits, icons) = Train();
        var reader = new TemplatePingReader(digits, icons);
        foreach (var f in Frames()) reader.Read(f);

        Assert.InRange(reader.KeptMatches, 1, TemplatePingReader.MaxKeptMatches);
    }

    [Fact]
    public void Hidden_icon_refusal_still_holds_with_the_finder_prefetched()
    {
        // The look-ahead reads the prefetched tags of the steps not yet visited: the refusal must still hold. The
        // CandidateSource seam goes through the same prefetching worker (prefetch stays on in the fast reader).
        var (digits, icons) = Train();
        var t = new SyntheticTags(width: 500, height: 120);
        t.AddTag(20, 30, "2,150");
        var reference = Reference(digits, icons);
        var fast = new TemplatePingReader(digits, icons);
        foreach (var r in new[] { reference, fast })
        {
            // Step x1.0 reads the rock; the welded unknown-icon tag beside it is seen only at x0.9 and x1.1.
            r.CandidateSource = (analysis, factor) =>
            {
                var tags = TemplatePingReader.Candidates(analysis, factor);
                if (factor == 1.0 || tags.Count == 0) return tags;
                var rock = tags[0];
                var hidden = rock with
                {
                    Bounds = rock.Bounds with { X = rock.Bounds.X + rock.Bounds.Width + 4 },
                    Icon = new bool[rock.Icon.GetLength(0), rock.Icon.GetLength(1)],
                    Welded = true,
                };
                return [rock, hidden];
            };
        }

        var expected = reference.Read(t.Frame);
        Assert.Equal(expected, fast.Read(t.Frame));
        Assert.DoesNotContain(expected, r => r.Kind == PingReadKind.Number);
    }

    /// <summary>The labelled ping frames, two-reader template set: every reading identical (the slow check covers every frame and both sets).</summary>
    [FontsAndFixturesFact]
    public void Labelled_ping_frames_read_exactly_as_the_reference_reader() => FixturesReadAsReference(all: false);

    /// <summary>Opt-in (MINING_SLOW=1): every fixture frame, labelled or not, harvested-only and two-reader template sets.</summary>
    [SlowFact(fonts: true)]
    public void Every_fixture_frame_reads_exactly_as_the_reference_reader() => FixturesReadAsReference(all: true);

    private static void FixturesReadAsReference(bool all)
    {
        var templates = Path.Combine(FixtureFactAttribute.ProjectRoot()!, "fixtures", "templates");
        if (!Directory.Exists(Path.Combine(templates, "digits"))) return; // no harvested templates: nothing to compare
        var harvested = TemplateSet.Load(Path.Combine(templates, "digits"));
        var icons = TemplateSet.Load(Path.Combine(templates, "icons"));
        var union = TemplateSet.Load(Path.Combine(templates, "digits"));
        foreach (var t in FontGlyphSynth.Digits(FontsFactAttribute.FontsFolder()!).Templates) union.Add(t);

        var screens = FixtureFactAttribute.ScreensDirectory()!;
        var frames = new List<Frame>();
        foreach (var png in Directory.EnumerateFiles(screens, "*.png").Order(StringComparer.OrdinalIgnoreCase))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var labelled = File.Exists(json) ? Expected.Load(json) : null;
            if (!all && labelled is not { Pings.Count: > 0 }) continue;
            var raw = FrameLoader.FromPng(png);
            frames.Add(FrameNormalizer.ToReference(raw, labelled?.ScreenHeight ?? 2160).Frame);
        }
        Assert.NotEmpty(frames);

        foreach (var set in all ? new[] { harvested, union } : [union])
        {
            var reference = Reference(set, icons);
            var fast = new TemplatePingReader(set, icons);
            foreach (var f in frames.Concat(frames))
                Assert.Equal(reference.Read(f), fast.Read(f));
        }
    }
}
