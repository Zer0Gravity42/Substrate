using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Reader;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>
/// The ping readers the app builds at start-up: the plate tag reader when its weights are there, the template reader over
/// the harvested digits, and the line model as the second look. Nothing depends on fonts or on Windows text recognition.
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

    private static ReaderSetup Load(AppPaths paths, string? net = null) =>
        ReaderSetup.Load(paths, new ReaderHealth(), OreCatalog.Default, null, new ReaderSetupOptions(net ?? NoNet));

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
    public void The_template_reader_reads_the_harvested_digits_and_says_which_are_missing()
    {
        using var dir = new TempDir();
        using var setup = Load(Harvested(dir));

        Assert.Equal(9, setup.PingDigitTemplates); // 0-8 without 4, and the comma
        Assert.Equal(['4', '9'], setup.UntrainedDigits);
        Assert.Contains(setup.Warnings, w => w.StartsWith("digit set incomplete: missing 4,9", StringComparison.Ordinal));
        Assert.Equal("Ping reader: template matching on harvested digits", setup.StatusLines[0]);
    }

    [Fact]
    public void Nothing_in_the_status_or_warnings_is_about_fonts_or_text_recognition()
    {
        using var dir = new TempDir();
        using var setup = Load(Harvested(dir));

        Assert.DoesNotContain(setup.StatusLines, l => l.Contains("Fonts", StringComparison.Ordinal) || l.Contains("ext recognition", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("fonts", StringComparison.OrdinalIgnoreCase) || w.Contains("text recognition", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_plate_tag_reader_is_on_when_its_weights_are_there_and_says_so()
    {
        using var dir = new TempDir();
        using var setup = Load(Harvested(dir), ZeroNetFile(dir));

        Assert.Contains(setup.StatusLines, l => l.StartsWith("Plate tag reader (Argo, default FOV): glyph network loaded", StringComparison.Ordinal));
    }

    [Fact]
    public void A_fresh_install_with_the_glyph_network_warns_about_nothing_the_network_reads()
    {
        // A new player's data folder: no harvested digits, no icons. Pings come from the shipped network, so "no ping can be
        // read" and the digit warnings are not true for them and must not show.
        using var dir = new TempDir();
        using var setup = Load(new AppPaths(dir.Path), ZeroNetFile(dir));

        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("digit set incomplete", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.StartsWith("no icon templates", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_the_weights_the_plate_tag_reader_is_off_with_the_reason_and_nothing_else_changes()
    {
        using var dir = new TempDir();
        using var setup = Load(Harvested(dir));

        Assert.Contains(setup.StatusLines, l => l.StartsWith("Plate tag reader: off (no glyph network file", StringComparison.Ordinal));
        Assert.DoesNotContain(setup.Warnings, w => w.Contains("glyph network", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("49", "4 9")]
    [InlineData("349", "3 4 9")]
    [InlineData("", "")]
    public void The_untrained_digits_are_those_with_no_harvested_template(string missing, string expected)
    {
        using var dir = new TempDir();
        using var setup = Load(Harvested(dir, missing));

        Assert.Equal(expected, string.Join(" ", setup.UntrainedDigits));
    }

    [Fact]
    public void Readers_start_off_the_calling_thread_and_reads_wait_for_them()
    {
        using var dir = new TempDir();
        var paths = Harvested(dir);
        using var gate = new ManualResetEventSlim();
        var startup = new ReaderStartup(() => { gate.Wait(TimeSpan.FromSeconds(10)); return Load(paths); });

        // The constructor returned while the load is still blocked: the UI thread is never held up.
        Assert.False(startup.Loaded.IsCompleted);
        Assert.Null(startup.Setup);
        var read = Task.Run(() => startup.PingReader.Read(Make.Frame()));
        Assert.False(read.Wait(100)); // a read waits for the readers (on the read thread)

        gate.Set();
        Assert.True(read.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(startup.Loaded.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotNull(startup.Setup);
        Assert.Null(startup.PanelReader.Read(Make.Frame()));
        startup.Dispose();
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
    public void The_status_and_the_warnings_show_in_the_app_window()
    {
        var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.StartsWith("Ping reader: starting", vm.ReaderStatusText, StringComparison.Ordinal);
        vm.ReaderStatusText = "Ping reader: template matching on harvested digits";
        vm.AddReaderWarning("digit set incomplete: missing 4,9; interim reads are uniqueness-checked");
        vm.Latest = Make.State(EngineStatus.Active, health: Make.Health(warning: "panel digit set incomplete: missing 9"));

        Assert.Contains(nameof(MainViewModel.ReaderStatusText), raised);
        Assert.Contains(nameof(MainViewModel.WarningText), raised);
        Assert.Equal("Ping reader: template matching on harvested digits", vm.ReaderStatusText);
        Assert.Contains("digit set incomplete: missing 4,9", vm.WarningText);
        Assert.Contains("panel digit set incomplete: missing 9", vm.WarningText);
    }
}
