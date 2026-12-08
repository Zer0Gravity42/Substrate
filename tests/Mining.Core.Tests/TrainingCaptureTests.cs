using System.Text;
using Mining.Core.Training;

namespace Mining.Core.Tests;

/// <summary>A fresh folder under the temp directory (never the training folder), deleted on dispose.</summary>
internal sealed class TrainingTempDir : IDisposable
{
    public TrainingTempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MiningCoreTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Touch(string name, string content = "x") => System.IO.File.WriteAllText(File(name), content);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public class TrainingCaptureNamingTests
{
    [Fact]
    public void Defaults_are_argo_fov_86_and_the_training_folder()
    {
        Assert.Equal(["argo", "gatac", "misc", "drake"], TrainingCapture.Manufacturers);
        Assert.Equal("argo", TrainingCapture.DefaultManufacturer);
        Assert.Equal(86, TrainingCapture.DefaultFov);
        // In the app's own data folder, not a new folder at the root of C: (capture is on by default)
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay", "training"),
            TrainingCapture.DefaultFolder);
        Assert.Equal("argo-fov116", TrainingCapture.Prefix("argo", 116));
        Assert.Equal("drake-fov86-0012.png", TrainingCapture.FileName("drake-fov86", 12, ".png"));
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(116, true)]
    [InlineData(140, true)]
    [InlineData(49, false)]
    [InlineData(141, false)]
    [InlineData(0, false)]
    public void Fov_must_be_50_to_140(int fov, bool valid) => Assert.Equal(valid, TrainingCapture.IsValidFov(fov));

    [Theory]
    [InlineData("argo-fov116", true)]
    [InlineData("drake-fov50", true)]
    [InlineData("gatac-fov140", true)]
    [InlineData("misc-fov86", true)]
    [InlineData("rsi-fov116", false)] // not a manufacturer we sample
    [InlineData("argo-fov200", false)]
    [InlineData("argo-fov", false)]
    [InlineData("argo", false)]
    [InlineData("..\\argo-fov116", false)]
    [InlineData("ARGO-fov116", false)]
    [InlineData("", false)]
    public void Prefix_must_be_a_known_manufacturer_and_a_valid_fov(string prefix, bool valid) =>
        Assert.Equal(valid, TrainingCapture.IsValidPrefix(prefix));

    [Fact]
    public void Empty_or_missing_folder_starts_at_0001()
    {
        using var dir = new TrainingTempDir();
        Assert.Equal(1, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
        Assert.Equal(1, TrainingCapture.NextSeq(dir.File("not-there"), "argo-fov116"));
    }

    [Fact]
    public void Existing_0001_to_0007_gives_0008()
    {
        using var dir = new TrainingTempDir();
        for (var i = 1; i <= 7; i++)
            dir.Touch($"argo-fov116-{i:0000}.png");
        Assert.Equal(8, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
    }

    [Fact]
    public void Gaps_continue_after_the_highest_number()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0001.png");
        dir.Touch("argo-fov116-0005.png");
        Assert.Equal(6, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
    }

    [Fact]
    public void A_sidecar_without_its_png_still_counts()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0003.png");
        dir.Touch("argo-fov116-0009.json");
        Assert.Equal(10, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
    }

    [Fact]
    public void Other_prefixes_and_other_names_are_ignored()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0002.png");
        dir.Touch("argo-fov86-0040.png");
        dir.Touch("drake-fov116-0090.png");
        dir.Touch("xargo-fov116-0070.png");
        dir.Touch("argo-fov1160-0080.png");
        dir.Touch("argo-fov116-0050-copy.png");
        dir.Touch("argo-fov116-12.png");
        dir.Touch("argo-fov116-0060.txt");
        Assert.Equal(3, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
    }

    [Fact]
    public void Numbers_past_9999_keep_counting()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-9999.png");
        Assert.Equal(10000, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
        Assert.Equal("argo-fov116-10000.png", TrainingCapture.FileName("argo-fov116", 10000, ".png"));
    }
}

public class TrainingReserveTests
{
    [Fact]
    public void Reserve_creates_the_png_and_json_of_the_next_number_and_the_folder()
    {
        using var dir = new TrainingTempDir();
        var folder = dir.File("raw");
        using (var r = TrainingCapture.Reserve(folder, "argo-fov116", withSidecar: true))
        {
            Assert.Equal(1, r.Seq);
            Assert.Equal(Path.Combine(folder, "argo-fov116-0001.png"), r.PngPath);
            Assert.Equal(Path.Combine(folder, "argo-fov116-0001.json"), r.SidecarPath);
            Assert.NotNull(r.Sidecar);
        }
        using (var r = TrainingCapture.Reserve(folder, "argo-fov116", withSidecar: true))
            Assert.Equal(2, r.Seq);
    }

    [Fact]
    public void A_file_created_between_scan_and_write_takes_the_next_number()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0007.png");
        var scanned = TrainingCapture.NextSeq(dir.Path, "argo-fov116");
        Assert.Equal(8, scanned);
        dir.Touch("argo-fov116-0008.png", "someone else's"); // appears after the scan

        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true, firstSeq: scanned);

        Assert.Equal(9, r.Seq);
        Assert.Equal("someone else's", File.ReadAllText(dir.File("argo-fov116-0008.png")));
    }

    [Fact]
    public void A_sidecar_collision_releases_the_png_and_takes_the_next_number()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0004.json", "keep");

        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true, firstSeq: 4);

        Assert.Equal(5, r.Seq);
        Assert.False(File.Exists(dir.File("argo-fov116-0004.png")));
        Assert.Equal("keep", File.ReadAllText(dir.File("argo-fov116-0004.json")));
    }

    [Fact]
    public void A_sidecar_that_appears_after_the_png_was_created_releases_that_png_and_takes_the_next_pair()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0003.png", "older png");
        var hookCalls = new List<int>();

        // The race the pre-check cannot see: the sidecar name is taken after our PNG was created.
        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true, firstSeq: null,
            afterPngCreated: (seq, sidecarPath) =>
            {
                hookCalls.Add(seq);
                if (seq == 4)
                    File.WriteAllText(sidecarPath, "someone else's sidecar");
            });

        Assert.Equal([4, 5], hookCalls); // the PNG of 0004 was created before the clash
        Assert.False(File.Exists(dir.File("argo-fov116-0004.png"))); // (a) released
        Assert.Equal(5, r.Seq); // (b) the next pair, both present
        Assert.Equal(dir.File("argo-fov116-0005.png"), r.PngPath);
        Assert.Equal(dir.File("argo-fov116-0005.json"), r.SidecarPath);
        Assert.True(File.Exists(r.PngPath));
        Assert.True(File.Exists(r.SidecarPath));
        Assert.Equal("older png", File.ReadAllText(dir.File("argo-fov116-0003.png")));
        Assert.Equal("someone else's sidecar", File.ReadAllText(dir.File("argo-fov116-0004.json"))); // (c)
    }

    [Fact]
    public void Parallel_saves_get_distinct_numbers_and_never_overwrite_each_other()
    {
        using var dir = new TrainingTempDir();
        const int n = 16;
        var results = new (int Seq, string Png, string Sidecar)[n];
        using var start = new Barrier(n);
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        var threads = Enumerable.Range(0, n).Select(i => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                using var r = TrainingCapture.Reserve(dir.Path, "drake-fov116", withSidecar: true);
                r.Png.Write(Encoding.UTF8.GetBytes($"png of thread {i}"));
                r.Sidecar!.Write(Encoding.UTF8.GetBytes($"json of thread {i}"));
                results[i] = (r.Seq, r.PngPath, r.SidecarPath!);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        })).ToList();
        foreach (var t in threads)
            t.Start();
        foreach (var t in threads)
            t.Join();

        Assert.Empty(errors);
        Assert.Equal(Enumerable.Range(1, n), results.Select(x => x.Seq).Order());
        for (var i = 0; i < n; i++)
        {
            Assert.Equal($"png of thread {i}", File.ReadAllText(results[i].Png));
            Assert.Equal($"json of thread {i}", File.ReadAllText(results[i].Sidecar));
        }
        Assert.Equal(2 * n, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void A_five_digit_name_continues_at_the_next_five_digit_number()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0042.png");
        dir.Touch("argo-fov116-10000.png", "ten thousand");
        Assert.Equal(10001, TrainingCapture.NextSeq(dir.Path, "argo-fov116"));
        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true);
        Assert.Equal(10001, r.Seq);
        Assert.Equal(dir.File("argo-fov116-10001.png"), r.PngPath);
        Assert.Equal(dir.File("argo-fov116-10001.json"), r.SidecarPath);
        Assert.False(File.Exists(dir.File("argo-fov116-010001.png")));
        Assert.Equal("ten thousand", File.ReadAllText(dir.File("argo-fov116-10000.png")));
    }

    [Fact]
    public void A_directory_with_the_png_name_counts_as_taken()
    {
        using var dir = new TrainingTempDir();
        Directory.CreateDirectory(dir.File("argo-fov116-0001.png"));
        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true);
        Assert.Equal(2, r.Seq);
        Assert.True(Directory.Exists(dir.File("argo-fov116-0001.png")));
    }

    [Fact]
    public void A_directory_with_the_sidecar_name_counts_as_taken()
    {
        using var dir = new TrainingTempDir();
        Directory.CreateDirectory(dir.File("argo-fov116-0001.json"));
        using var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true, firstSeq: 1);
        Assert.Equal(2, r.Seq);
        Assert.False(File.Exists(dir.File("argo-fov116-0001.png")));
        Assert.True(Directory.Exists(dir.File("argo-fov116-0001.json")));
    }

    [Fact]
    public void A_real_error_on_a_free_name_is_not_treated_as_taken()
    {
        using var dir = new TrainingTempDir();
        // The parent is missing: an I/O error that is not a taken name must surface, not be skipped.
        Assert.Throws<DirectoryNotFoundException>(() => TrainingCapture.TryCreateNew(dir.File(Path.Combine("missing", "a.png"))));
    }

    [Fact]
    public void Never_overwrites_a_second_save_leaves_the_first_unchanged()
    {
        using var dir = new TrainingTempDir();
        using (var first = TrainingCapture.Reserve(dir.Path, "misc-fov116", withSidecar: false))
            first.Png.Write("first"u8);

        // Even when told to start at the same number, the first file is untouched.
        using (var second = TrainingCapture.Reserve(dir.Path, "misc-fov116", withSidecar: false, firstSeq: 1))
        {
            second.Png.Write("second"u8);
            Assert.Equal(2, second.Seq);
        }

        Assert.Equal("first", File.ReadAllText(dir.File("misc-fov116-0001.png")));
        Assert.Equal("second", File.ReadAllText(dir.File("misc-fov116-0002.png")));
    }

    [Fact]
    public void Abandon_deletes_only_the_files_this_reservation_created()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0001.png", "keep");
        var r = TrainingCapture.Reserve(dir.Path, "argo-fov116", withSidecar: true);
        r.Abandon();
        Assert.False(File.Exists(dir.File("argo-fov116-0002.png")));
        Assert.False(File.Exists(dir.File("argo-fov116-0002.json")));
        Assert.Equal("keep", File.ReadAllText(dir.File("argo-fov116-0001.png")));
    }

    [Fact]
    public void A_folder_inside_a_git_repository_is_refused()
    {
        using var dir = new TrainingTempDir();
        Directory.CreateDirectory(dir.File(".git"));
        var inside = dir.File(Path.Combine("sub", "raw"));
        Assert.NotNull(TrainingCapture.RepositoryAbove(inside));
        Assert.Throws<IOException>(() => TrainingCapture.Reserve(inside, "argo-fov116", withSidecar: true));
        Assert.False(Directory.Exists(inside));
    }

    [Fact]
    public void A_relative_folder_is_refused()
    {
        Assert.Throws<IOException>(() => TrainingCapture.Reserve("raw", "argo-fov116", withSidecar: true));
    }
}

public class CaptureOnceArgsTests
{
    [Fact]
    public void File_form_parses()
    {
        var a = CaptureOnceArgs.Parse(["StarCitizen", @"C:\x\a.png"], out var error);
        Assert.Null(error);
        Assert.NotNull(a);
        Assert.Equal("StarCitizen", a.Process);
        Assert.Equal(@"C:\x\a.png", a.OutFile);
        Assert.False(a.Overwrite);
        Assert.Null(a.Prefix);
    }

    [Fact]
    public void Folder_and_prefix_form_parses()
    {
        var a = CaptureOnceArgs.Parse(["StarCitizen", @"C:\x", "--prefix", "gatac-fov86"], out var error);
        Assert.Null(error);
        Assert.Equal(@"C:\x", a!.Folder);
        Assert.Equal("gatac-fov86", a.Prefix);
        Assert.Null(a.OutFile);
    }

    [Theory]
    [InlineData("StarCitizen")]
    [InlineData("StarCitizen", "a.png", "b.png")]
    [InlineData("StarCitizen", @"C:\x", "--prefix")]
    [InlineData("StarCitizen", @"C:\x", "--prefix", "rsi-fov116")]
    [InlineData("StarCitizen", @"C:\x", "--prefix", "argo-fov116", "--overwrite")]
    [InlineData("StarCitizen", "a.png", "--bogus")]
    public void Bad_arguments_are_refused_with_a_reason(params string[] args)
    {
        Assert.Null(CaptureOnceArgs.Parse(args, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void An_existing_file_is_refused_without_overwrite_and_left_unchanged()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("shot.png", "precious");
        var a = CaptureOnceArgs.Parse(["StarCitizen", dir.File("shot.png")], out _)!;

        var why = a.Precheck();
        Assert.NotNull(why);
        Assert.Contains("--overwrite", why);
        Assert.Throws<IOException>(() => a.Open());
        Assert.Equal("precious", File.ReadAllText(dir.File("shot.png")));
    }

    [Fact]
    public void Overwrite_replaces_an_existing_file_when_asked()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("shot.png", "old");
        var a = CaptureOnceArgs.Parse(["StarCitizen", dir.File("shot.png"), "--overwrite"], out _)!;
        Assert.True(a.Overwrite);
        Assert.Null(a.Precheck());
        var (stream, path) = a.Open();
        using (stream)
            stream.Write("new"u8);
        Assert.Equal(dir.File("shot.png"), path);
        Assert.Equal("new", File.ReadAllText(path));
    }

    [Fact]
    public void A_new_file_is_created()
    {
        using var dir = new TrainingTempDir();
        var a = CaptureOnceArgs.Parse(["StarCitizen", dir.File(Path.Combine("sub", "shot.png"))], out _)!;
        Assert.Null(a.Precheck());
        var (stream, path) = a.Open();
        stream.Dispose();
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Folder_and_prefix_auto_number_like_the_hotkey()
    {
        using var dir = new TrainingTempDir();
        dir.Touch("argo-fov116-0003.png", "keep");
        var a = CaptureOnceArgs.Parse(["StarCitizen", dir.Path, "--prefix", "argo-fov116"], out _)!;
        Assert.Null(a.Precheck());

        var (s1, p1) = a.Open();
        s1.Dispose();
        var (s2, p2) = a.Open();
        s2.Dispose();

        Assert.Equal(dir.File("argo-fov116-0004.png"), p1);
        Assert.Equal(dir.File("argo-fov116-0005.png"), p2);
        Assert.Equal("keep", File.ReadAllText(dir.File("argo-fov116-0003.png")));
    }

    [Fact]
    public void A_file_inside_a_git_repository_is_refused()
    {
        using var dir = new TrainingTempDir();
        Directory.CreateDirectory(dir.File(".git"));
        var a = CaptureOnceArgs.Parse(["StarCitizen", dir.File("shot.png")], out _)!;
        Assert.Contains("repository", a.Precheck());
        Assert.Throws<IOException>(() => a.Open());
        Assert.False(File.Exists(dir.File("shot.png")));
    }
}

public class TrainingManufacturerFromShipTests
{
    [Theory]
    [InlineData("Argo MOLE", "argo")]
    [InlineData("MISC Prospector", "misc")]
    [InlineData("Drake Golem", "drake")]
    [InlineData("Gatac Hyūn", "gatac")]
    [InlineData("  gatac hyun ", "gatac")]
    [InlineData("Mustang Alpha", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_ship_names_its_manufacturer_by_its_first_word(string? ship, string? expected) =>
        Assert.Equal(expected, Mining.Core.Training.TrainingCapture.ManufacturerOfShip(ship));

    [Fact]
    public void The_ship_wins_and_the_settings_choice_is_the_fallback()
    {
        Assert.Equal("gatac", Mining.Core.Training.TrainingCapture.ManufacturerFor("Gatac Hyūn", "argo"));
        Assert.Equal("misc", Mining.Core.Training.TrainingCapture.ManufacturerFor("", "misc"));
        Assert.Equal("drake", Mining.Core.Training.TrainingCapture.ManufacturerFor("Mustang Alpha", "drake"));
        Assert.Equal("argo", Mining.Core.Training.TrainingCapture.ManufacturerFor("Mustang Alpha", "bogus"));
    }
}
