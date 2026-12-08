using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>A text reader that reads nothing, says whether it is available, and records being disposed.</summary>
internal sealed class FakeOcr(bool available, string? warning = null) : ITextReader, IDisposable
{
    public bool Available { get; } = available;
    public string? Warning { get; set; } = warning;
    public bool Disposed { get; private set; }
    public IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep) => [];
    public void Dispose() => Disposed = true;
}

/// <summary>
/// The ping reader mode the app picks at start-up (universal reader Task 6a): two-reader mode when the Blender Pro
/// fonts are found and Windows text recognition is available; otherwise exactly the v1 harvested-only reader, with the
/// reason in the warnings and the status lines.
/// </summary>
public class ReaderModeTests
{
    /// <summary>A glyph network path that does not exist: these tests are about the older readers, whatever models folder the build has.</summary>
    internal static readonly string NoNet = Path.Combine(Path.GetTempPath(), "mining-no-glyphnet.bin");

    /// <summary>Harvested digits 0-8 without <paramref name="missing"/>, the comma, and a rock icon, saved where the app reads them.</summary>
    private static AppPaths Harvested(TempDir dir, string missing = "49")
    {
        var paths = new AppPaths(dir.Path);
        var digits = new TemplateSet();
        foreach (var c in "0123456789,")
            if (!missing.Contains(c))
                digits.Add(new GlyphTemplate(c.ToString(), Shape(c)));
        digits.Save(paths.DigitTemplates);
        var icons = new TemplateSet();
        icons.Add(new GlyphTemplate("rock", Shape('r')));
        icons.Save(paths.IconTemplates);
        return paths;
    }

    private static bool[,] Shape(char seed)
    {
        var m = new bool[12, 8];
        for (var y = 0; y < 12; y++)
            for (var x = 0; x < 8; x++)
                m[y, x] = (x * 7 + y * 3 + seed) % 5 < 2;
        return m;
    }

    /// <summary>A stand-in for the font-synthesised digit set: one template per character.</summary>
    private static TemplateSet FontDigits(string folder)
    {
        var set = new TemplateSet();
        foreach (var c in "0123456789,") set.Add(new GlyphTemplate(c.ToString(), Shape((char)(c + 1))));
        return set;
    }

    private static ReaderSetup Load(AppPaths paths, string fonts, Func<string, TemplateSet> synth, Func<ITextReader> ocr) =>
        ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, null, new ReaderSetupOptions(fonts, ocr, synth, NoNet));

    [Fact]
    public void No_fonts_is_the_v1_path_and_says_why()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        var ocrAsked = false;
        var fonts = Path.Combine(dir.Path, "no-fonts-here");

        using var setup = Load(paths, fonts, _ => new TemplateSet(), () => { ocrAsked = true; return new FakeOcr(true); });

        Assert.False(setup.TwoReaderMode);
        Assert.Equal("v1 mode: fonts not found", setup.ModeText);
        Assert.Contains($"fonts not found in {fonts}: Hyun and other ships will not read until they are copied there", setup.Warnings);
        Assert.Contains(setup.Warnings, w => w.StartsWith("digit set incomplete: missing 4,9", StringComparison.Ordinal));
        Assert.False(ocrAsked); // nothing to agree with: text recognition is not started
        Assert.Equal(9, setup.PingDigitTemplates); // the harvested set alone (0-8 without 4, and the comma)
        Assert.Empty(setup.PingTemplates.FontOnlyDigits); // v1: no font template, nothing to widen
        Assert.Contains(setup.StatusLines, l => l == $"Fonts: not found in {fonts}");
        Assert.Contains(setup.StatusLines, l => l.StartsWith("Ping reader: v1 mode: fonts not found", StringComparison.Ordinal));
    }

    /// <summary>The smallest valid glyph network file: every weight zero.</summary>
    private static string ZeroNetFile(TempDir dir)
    {
        var floats = 16 * 9 + 16 + 32 * 16 * 9 + 32 + 48 * 32 * 9 + 48 + 96 * 435 + 96 + 12 * 96 + 12;
        var data = new byte[8 + floats * 4];
        "GNET"u8.CopyTo(data);
        data[4] = 1;
        var path = Path.Combine(dir.Path, "glyphnet.bin");
        File.WriteAllBytes(path, data);
        return path;
    }

    [Fact]
    public void The_plate_tag_reader_is_on_when_its_weights_are_there_and_says_so()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        using var setup = ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(Path.Combine(dir.Path, "no-fonts"), () => new FakeOcr(true), _ => new TemplateSet(), ZeroNetFile(dir)));

        Assert.Contains(setup.StatusLines, l => l.StartsWith("Plate tag reader (Argo, default FOV): glyph network loaded", StringComparison.Ordinal));
        Assert.False(setup.TwoReaderMode);   // the older readers' mode is unchanged: fonts were not found
        Assert.Equal("v1 mode: fonts not found", setup.ModeText);
    }

    [Fact]
    public void A_fresh_install_with_the_glyph_network_warns_about_nothing_the_network_reads()
    {
        // A new player's data folder: no harvested digits, no icons, no fonts. Pings come from the shipped network, so
        // "no ping can be read" and the font and digit warnings are not true for them and must not show.
        using var dir = new TempDir();
        var paths = new AppPaths(dir.Path);
        var fonts = Path.Combine(dir.Path, "no-fonts");
        using var setup = ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(fonts, () => new FakeOcr(true), _ => new TemplateSet(), ZeroNetFile(dir)));

        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("fonts not found", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("digit set incomplete", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("no icon templates", StringComparison.Ordinal));
        // The status lines still say what is missing, for anyone looking.
        Assert.Contains(setup.StatusLines, l => l == $"Fonts: not found in {fonts}");
    }

    [Fact]
    public void Without_the_weights_the_plate_tag_reader_is_off_with_the_reason_and_nothing_else_changes()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        var asked = false;
        using var setup = ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(Path.Combine(dir.Path, "no-fonts"), () => { asked = true; return new FakeOcr(true); }, _ => new TemplateSet(), NoNet));

        Assert.Contains(setup.StatusLines, l => l.StartsWith("Plate tag reader: off (no glyph network file", StringComparison.Ordinal));
        Assert.False(asked);   // text recognition is not started for the plate reader's sake when there is no plate reader
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("glyph network", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_recognition_unavailable_is_the_exact_v1_path_with_its_warning()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        var ocr = new FakeOcr(false, "Windows text recognition for en-US is not installed");

        using var setup = Load(paths, dir.Path, FontDigits, () => ocr);

        Assert.False(setup.TwoReaderMode);
        Assert.Equal("v1 mode: Windows text recognition unavailable", setup.ModeText);
        Assert.Equal(9, setup.PingDigitTemplates); // harvested only: no font template is used
        // Both warnings, each on its own line: neither hides the other.
        Assert.Contains("Windows text recognition for en-US is not installed", setup.Warnings);
        Assert.Contains(setup.Warnings, w => w.StartsWith("digit set incomplete: missing 4,9; interim reads are uniqueness-checked", StringComparison.Ordinal));
        Assert.Contains(setup.StatusLines, l => l == "Text recognition (OCR): unavailable: Windows text recognition for en-US is not installed");
    }

    [Fact]
    public void Fonts_and_text_recognition_together_are_two_reader_mode()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);

        using var setup = Load(paths, dir.Path, FontDigits, () => new FakeOcr(true));

        Assert.True(setup.TwoReaderMode);
        Assert.Equal("two-reader mode", setup.ModeText);
        Assert.Equal(9 + 11, setup.PingDigitTemplates); // harvested ∪ font digits
        Assert.Equal(['4', '9'], setup.UntrainedDigits);
        // Final review I1: a glyph whose runner-up is 4 or 9 (font templates only) needs the wider margin.
        Assert.Equal(['4', '9'], setup.PingTemplates.FontOnlyDigits.Order());
        Assert.StartsWith("Ping reader: two-reader mode", setup.StatusLines[0], StringComparison.Ordinal);
        Assert.Contains(setup.StatusLines, l => l == $"Fonts: found in {dir.Path} (11 font digit templates)");
        Assert.Contains(setup.StatusLines, l => l == "Text recognition (OCR): available");
        Assert.Contains(setup.StatusLines, l => l == "Digits from your screenshots: , 0 1 2 3 5 6 7 8; from the fonts only (read only when OCR agrees): 4 9");
        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("digit set incomplete", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("fonts not found", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("49", "4 9")]
    [InlineData("349", "3 4 9")]
    [InlineData("", "")]
    public void The_untrained_digits_are_those_with_no_harvested_template(string missing, string expected)
    {
        using var dir = new TempDir();
        var paths = Harvested(dir, missing);

        using var setup = Load(paths, dir.Path, FontDigits, () => new FakeOcr(true));

        Assert.Equal(expected, string.Join(" ", setup.UntrainedDigits));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Disposing_the_readers_disposes_text_recognition(bool available)
    {
        using var dir = new TempDir();
        var ocr = new FakeOcr(available);
        var setup = Load(Harvested(dir), dir.Path, FontDigits, () => ocr);

        Assert.False(ocr.Disposed);
        setup.Dispose();
        Assert.True(ocr.Disposed);
    }

    [Fact]
    public void A_text_recognition_warning_at_run_time_is_reported_live()
    {
        using var dir = new TempDir();
        var ocr = new FakeOcr(true);
        using var setup = Load(Harvested(dir), dir.Path, FontDigits, () => ocr);

        Assert.Null(setup.OcrWarning);
        ocr.Warning = "Windows text recognition did not finish within 5 s; reads are paused for 10 s.";
        Assert.Equal(ocr.Warning, setup.OcrWarning);
    }

    [Fact]
    public void Fonts_that_cannot_be_read_are_the_v1_path_not_a_crash()
    {
        using var dir = new TempDir();

        using var setup = Load(Harvested(dir), dir.Path, _ => throw new InvalidDataException("bad font"), () => new FakeOcr(true));

        Assert.False(setup.TwoReaderMode);
        Assert.Equal("v1 mode: fonts could not be read", setup.ModeText);
        Assert.Contains(setup.Warnings, w => w.Contains("could not be read (InvalidDataException: bad font)", StringComparison.Ordinal));
        Assert.Contains(setup.StatusLines, l => l == $"Fonts: could not be read in {dir.Path} (InvalidDataException: bad font)");
        Assert.DoesNotContain(setup.StatusLines, l => l.StartsWith("Fonts: not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Corrupt_font_files_are_reported_as_unreadable_with_the_reason_not_as_missing()
    {
        using var dir = new TempDir();
        var fonts = Path.Combine(dir.Path, "fonts");
        Directory.CreateDirectory(fonts);
        File.WriteAllText(Path.Combine(fonts, FontGlyphSynth.MediumFile), "this is not a font");
        File.WriteAllBytes(Path.Combine(fonts, FontGlyphSynth.BoldFile), [0, 1, 0, 0, 0, 7]); // a truncated header

        // The app's own font loading (no stand-in for the digit synthesis).
        using var setup = ReaderSetup.Load(Harvested(dir), new ReaderHealth(), OreCatalog.Default, null,
            new ReaderSetupOptions(fonts, () => new FakeOcr(true), null, NoNet));

        Assert.False(setup.TwoReaderMode);
        Assert.Equal("v1 mode: fonts could not be read", setup.ModeText);
        Assert.Contains(setup.Warnings, w => w.StartsWith($"fonts in {fonts} could not be read (InvalidDataException: {FontGlyphSynth.MediumFile} is not a readable font file", StringComparison.Ordinal));
        Assert.Contains(setup.StatusLines, l => l.StartsWith($"Fonts: could not be read in {fonts} (InvalidDataException: {FontGlyphSynth.MediumFile}", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("not found", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.StatusLines, l => l.Contains("not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Readers_start_off_the_calling_thread_and_reads_wait_for_them()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        using var gate = new ManualResetEventSlim();
        var ocr = new FakeOcr(true);
        var startup = new ReaderStartup(() => { gate.Wait(TimeSpan.FromSeconds(10)); return Load(paths, dir.Path, FontDigits, () => ocr); });

        // The constructor returned while the load is still blocked: the UI thread is never held up.
        Assert.False(startup.Loaded.IsCompleted);
        Assert.Null(startup.Setup);
        Assert.Null(startup.OcrWarning);
        var read = Task.Run(() => startup.PingReader.Read(Make.Frame()));
        Assert.False(read.Wait(100)); // a read waits for the readers (on the read thread)

        gate.Set();
        Assert.True(read.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(startup.Loaded.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(startup.Setup!.TwoReaderMode);
        Assert.Null(startup.PanelReader.Read(Make.Frame()));

        startup.Dispose();
        Assert.True(ocr.Disposed);
    }

    [Fact]
    public void Readers_disposed_before_they_finish_loading_are_disposed_once_loaded()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        using var gate = new ManualResetEventSlim();
        var ocr = new FakeOcr(true);
        var startup = new ReaderStartup(() => { gate.Wait(TimeSpan.FromSeconds(10)); return Load(paths, dir.Path, FontDigits, () => ocr); });

        startup.Dispose(); // shutdown while still starting
        gate.Set();

        Assert.True(SpinWait.SpinUntil(() => ocr.Disposed, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_load_that_fails_reads_nothing_and_reports_the_error()
    {
        var startup = new ReaderStartup(() => throw new InvalidOperationException("broken install"));

        Assert.Empty(startup.PingReader.Read(Make.Frame()));
        Assert.Null(startup.PanelReader.Read(Make.Frame()));
        Assert.True(startup.Loaded.IsFaulted);
        startup.Dispose();
    }

    [Fact]
    public void The_app_lowers_only_the_reader_work_never_the_process_or_the_UI_thread()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var processBefore = process.PriorityClass;
        var threadBefore = Thread.CurrentThread.Priority; // stands in for the UI thread
        var readerBefore = ReaderThreads.Priority;
        try
        {
            AppPriority.Apply();

            process.Refresh();
            Assert.Equal(processBefore, process.PriorityClass);
            Assert.Equal(threadBefore, Thread.CurrentThread.Priority);
            Assert.Equal(ThreadPriority.BelowNormal, ReaderThreads.Priority);

            // The read loop's tick runs below normal; the delivery afterwards, on the same pool, at its own priority again.
            ThreadPriority? inTick = null;
            ThreadPriority? inDelivery = null;
            var loop = new ReadLoop(() => { inTick = Thread.CurrentThread.Priority; return Make.State(EngineStatus.Active); },
                _ => inDelivery = Thread.CurrentThread.Priority, _ => { });
            Assert.True(loop.Pump());
            Assert.True(loop.Current!.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal(ThreadPriority.BelowNormal, inTick);
            Assert.Equal(ThreadPriority.Normal, inDelivery);
            Assert.Equal(threadBefore, Thread.CurrentThread.Priority);
        }
        finally
        {
            ReaderThreads.Priority = readerBefore;
        }
    }

    [Fact]
    public void The_status_and_both_warnings_show_in_the_app_window()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.StartsWith("Ping reader: starting", vm.ReaderStatusText, StringComparison.Ordinal);
        vm.ReaderStatusText = "Ping reader: two-reader mode\nFonts: found";
        vm.AddReaderWarning("digit set incomplete: missing 4,9; interim reads are uniqueness-checked");
        vm.AddReaderWarning("Windows text recognition for en-US is not installed");
        vm.OcrWarning = "Windows text recognition did not finish within 5 s; reads are paused for 10 s.";
        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(warning: "panel digit set incomplete: missing 9"));

        Assert.Contains(nameof(MainViewModel.ReaderStatusText), raised);
        Assert.Contains(nameof(MainViewModel.WarningText), raised);
        Assert.Equal("Ping reader: two-reader mode\nFonts: found", vm.ReaderStatusText);
        Assert.Contains("digit set incomplete: missing 4,9", vm.WarningText);
        Assert.Contains("Windows text recognition for en-US is not installed", vm.WarningText);
        Assert.Contains("did not finish within 5 s", vm.WarningText);
        Assert.Contains("panel digit set incomplete: missing 9", vm.WarningText);

        vm.OcrWarning = null; // recovered
        Assert.DoesNotContain("did not finish", vm.WarningText);
    }
}

/// <summary>
/// The app's reader set-up on the real fonts (tools/webfonts), harvested templates and screenshots (fixtures/): all
/// local only, so each test skips cleanly without them.
/// </summary>
public class ReaderModeFixtureTests
{
    private static string? Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "fixtures", "screens")) && File.Exists(Path.Combine(dir.FullName, "MiningOverlay.sln")))
                return dir.FullName;
        return null;
    }

    public sealed class FixturesAndFontsFactAttribute : FactAttribute
    {
        public FixturesAndFontsFactAttribute()
        {
            if (Root() is not { } root) Skip = "no fixtures/screens";
            else if (!File.Exists(Path.Combine(root, "tools", "webfonts", FontGlyphSynth.MediumFile))) Skip = "no Blender Pro fonts in tools/webfonts";
            else if (!Directory.Exists(Path.Combine(root, "fixtures", "templates", "digits"))) Skip = "no harvested templates in fixtures/templates";
        }
    }

    /// <summary>An app folder holding the fixture templates (copied into a temp folder, never into the user's).</summary>
    private static AppPaths App(TempDir dir)
    {
        var paths = new AppPaths(dir.Path);
        var templates = Path.Combine(Root()!, "fixtures", "templates");
        TemplateSet.Load(Path.Combine(templates, "digits")).Save(paths.DigitTemplates);
        TemplateSet.Load(Path.Combine(templates, "icons")).Save(paths.IconTemplates);
        return paths;
    }

    private static IEnumerable<(string Name, Frame Frame, Func<Frame, int> Height)> Screens()
    {
        foreach (var png in Directory.EnumerateFiles(Path.Combine(Root()!, "fixtures", "screens"), "*.png").Order(StringComparer.OrdinalIgnoreCase))
        {
            var json = Path.ChangeExtension(png, ".expected.json");
            var height = File.Exists(json) ? Expected.Load(json).ScreenHeight ?? 2160 : 2160;
            yield return (Path.GetFileNameWithoutExtension(png), FrameLoader.FromPng(png), _ => height);
        }
    }

    [FixturesAndFontsFact]
    public void Without_text_recognition_every_fixture_reads_exactly_as_v1()
    {
        using var dir = new TempDir();
        var paths = App(dir);
        var fonts = Path.Combine(Root()!, "tools", "webfonts");
        var harvested = TemplateSet.Load(paths.DigitTemplates);
        var icons = TemplateSet.Load(paths.IconTemplates);

        foreach (var (name, frame, height) in Screens().Where(s => File.Exists(Path.Combine(Root()!, "fixtures", "screens", s.Name + ".expected.json"))))
        {
            using var setup = ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, height,
                new ReaderSetupOptions(fonts, () => new FakeOcr(false, "no OCR"), null, ReaderModeTests.NoNet));
            var v1 = new ScaleAwarePingReader(new TemplatePingReader(harvested, icons), height);
            Assert.False(setup.TwoReaderMode);
            Assert.True(v1.Read(frame).SequenceEqual(setup.PingReader.Read(frame)), name);
        }
    }

    [FixturesAndFontsFact]
    public void Two_reader_mode_reads_the_hyun_21350_tag()
    {
        using var dir = new TempDir();
        var paths = App(dir);
        using var setup = ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, _ => 2160,
            new ReaderSetupOptions(Path.Combine(Root()!, "tools", "webfonts"), null, null, ReaderModeTests.NoNet));
        if (!setup.TwoReaderMode) return; // Windows text recognition (en-US) is not installed here: nothing to check

        var frame = FrameLoader.FromPng(Path.Combine(Root()!, "fixtures", "screens", "capture-20261203-044300.png"));
        var r = Assert.Single(setup.PingReader.Read(frame), p => p.Kind == PingReadKind.Number);
        Assert.Equal(21350, r.Number);
    }
}
