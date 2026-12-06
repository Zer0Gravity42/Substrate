using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Updates;
using Mining.Updater;

namespace Mining.App.Tests;

public sealed class UpdateInstallerTests
{
    private readonly List<string> _log = [];

    [Fact]
    public void Replaces_the_app_files_keeps_a_rollback_and_leaves_other_files()
    {
        var (request, dataRoot) = Setup();
        var result = new Installer(_log.Add, 2, 1).Install(request, dataRoot);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("new exe", Read(request.Target, "Mining.App.exe"));
        Assert.Equal("new a", Read(request.Target, "a.dll"));
        Assert.Equal("new model", Read(request.Target, "models", "glyphnet.bin"));
        Assert.Equal("mine", Read(request.Target, "keep-me.txt"));
        Assert.Equal("old exe", Read(request.Rollback, "Mining.App.exe"));
        Assert.Equal("old model", Read(request.Rollback, "models", "glyphnet.bin"));
    }

    [Fact]
    public void A_failed_copy_puts_every_file_back()
    {
        var (request, dataRoot) = Setup();
        var before = Snapshot(request.Target);
        using (new FileStream(Path.Combine(request.Target, "b.dll"), FileMode.Open, FileAccess.Read, FileShare.Read)) // readable, not writable
        {
            var result = new Installer(_log.Add, 2, 1).Install(request, dataRoot);
            Assert.False(result.Ok);
            Assert.Contains("left as it was", result.Message);
        }
        Assert.Equal(before, Snapshot(request.Target));
        Assert.False(File.Exists(Path.Combine(request.Target, "a-new.dll")));
        Assert.False(Directory.Exists(Path.Combine(request.Target, "aa")));
    }

    [Fact]
    public void Refuses_an_update_without_the_app_exe()
    {
        var (request, dataRoot) = Setup();
        File.Delete(Path.Combine(request.Source, "Mining.App.exe"));
        var before = Snapshot(request.Target);
        var result = new Installer(_log.Add, 2, 1).Install(request, dataRoot);
        Assert.False(result.Ok);
        Assert.Equal(before, Snapshot(request.Target));
        Assert.False(Directory.Exists(request.Rollback));
    }

    [Fact]
    public void Refuses_the_users_data_folder_as_a_target()
    {
        var (request, _) = Setup();
        var result = new Installer(_log.Add, 2, 1).Install(request, dataRoot: request.Target);
        Assert.False(result.Ok);
        Assert.Contains("data folder", result.Message);
        var inside = new Installer(_log.Add, 2, 1).Install(request, dataRoot: Path.GetDirectoryName(request.Target)!);
        Assert.False(inside.Ok);
    }

    [Fact]
    public void Refuses_overlapping_folders()
    {
        var (request, dataRoot) = Setup();
        var result = new Installer(_log.Add, 2, 1).Install(request with { Rollback = Path.Combine(request.Target, "rollback") }, dataRoot);
        Assert.False(result.Ok);
        Assert.Contains("overlap", result.Message);
    }

    [Fact]
    public void Parses_its_command_line()
    {
        var r = InstallRequest.Parse(["--pid", "42", "--source", @"C:\t\staged", "--target", @"D:\App", "--exe", "Mining.App.exe",
            "--rollback", @"C:\t\rollback", "--result", @"C:\t\result.txt", "--version", "1.2.0"], out var error);
        Assert.NotNull(r);
        Assert.Equal(42, r!.WaitPid);
        Assert.Equal(@"D:\App", r.Target);
        Assert.Equal("", error);

        Assert.Null(InstallRequest.Parse(["--pid", "42"], out error));
        Assert.Contains("--source", error);
        Assert.Null(InstallRequest.Parse(["--pid", "x", "--source", "s", "--target", "t", "--exe", "a.exe", "--rollback", "r", "--result", "f", "--version", "1"], out _));
        Assert.Null(InstallRequest.Parse(["--pid", "1", "--source", "s", "--target", "t", "--exe", @"..\evil.exe", "--rollback", "r", "--result", "f", "--version", "1"], out _));
    }

    private static (InstallRequest Request, string DataRoot) Setup()
    {
        var root = Path.Combine(Path.GetTempPath(), "mining-updater-tests", Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "app");
        var source = Path.Combine(root, "work", "staged");
        Put(target, "Mining.App.exe", "old exe");
        Put(target, "a.dll", "old a");
        Put(target, "b.dll", "old b");
        Put(target, "keep-me.txt", "mine");
        Put(Path.Combine(target, "models"), "glyphnet.bin", "old model");
        Put(source, "Mining.App.exe", "new exe");
        Put(source, "a.dll", "new a");
        Put(source, "a-new.dll", "added");
        Put(Path.Combine(source, "aa"), "x.bin", "added in a new folder");
        Put(source, "b.dll", "new b");
        Put(Path.Combine(source, "models"), "glyphnet.bin", "new model");
        var request = new InstallRequest(1, source, target, "Mining.App.exe", Path.Combine(root, "work", "rollback"),
            Path.Combine(root, "work", "result.txt"), "1.2.0");
        return (request, Path.Combine(root, "data"));
    }

    private static void Put(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(parts));

    private static string Snapshot(string folder) => string.Join("\n",
        Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(folder, p) + (File.Exists(p) ? "=" + File.ReadAllText(p) : "/")));
}

public sealed class AppUpdaterTests
{
    private const string ZipName = "MiningOverlay-1.2.0-win-x64.zip";

    [Fact]
    public void Says_why_a_copy_without_the_updater_cannot_install()
    {
        var install = Folder();
        File.WriteAllText(Path.Combine(install, "Mining.App.exe"), "");
        var updater = Make(install, Folder(), new HttpClient(new FakeHandler(_ => throw new InvalidOperationException())));
        Assert.Contains("Mining.Updater.exe", updater.WhyCannotInstall());
        Assert.Contains("Mining.App.exe", Make(Folder(), Folder(), new HttpClient()).WhyCannotInstall());
    }

    [Fact]
    public async Task Prepare_downloads_verifies_and_readies_the_updater_from_a_temp_copy()
    {
        var install = Folder();
        foreach (var f in AppUpdater.UpdaterFiles.Append("Mining.App.exe"))
            File.WriteAllText(Path.Combine(install, f), f);
        var work = Folder();
        var (zip, sums) = Package();
        var updater = Make(install, work, new HttpClient(Serve(zip, sums)));

        var start = await updater.PrepareAsync(Decision(zip.Length), progress: null);

        Assert.Equal(Path.Combine(work, "runner", "Mining.Updater.exe"), start.FileName);
        foreach (var f in AppUpdater.UpdaterFiles)
            Assert.True(File.Exists(Path.Combine(work, "runner", f)), f);
        var args = start.ArgumentList.ToList();
        Assert.Equal("4242", args[args.IndexOf("--pid") + 1]);
        Assert.Equal(install, args[args.IndexOf("--target") + 1]);
        Assert.Equal(Path.Combine(work, "package", "staged"), args[args.IndexOf("--source") + 1]);
        Assert.Equal("1.2.0", args[args.IndexOf("--version") + 1]);
        Assert.True(File.Exists(Path.Combine(work, "package", "staged", "Mining.App.exe")));
        Assert.Equal("Mining.App.exe", File.ReadAllText(Path.Combine(install, "Mining.App.exe")), StringComparer.Ordinal); // untouched
    }

    [Fact]
    public async Task Prepare_refuses_a_bad_checksum_and_readies_nothing()
    {
        var install = Folder();
        foreach (var f in AppUpdater.UpdaterFiles.Append("Mining.App.exe"))
            File.WriteAllText(Path.Combine(install, f), f);
        var work = Folder();
        var (zip, _) = Package();
        var updater = Make(install, work, new HttpClient(Serve(zip, Encoding.ASCII.GetBytes($"{new string('1', 64)}  {ZipName}"))));

        await Assert.ThrowsAsync<UpdateException>(() => updater.PrepareAsync(Decision(zip.Length), null));
        Assert.False(Directory.Exists(Path.Combine(work, "runner")));
        Assert.False(Directory.Exists(Path.Combine(work, "package", "staged")));
    }

    [Fact]
    public void Reads_and_forgets_the_last_result()
    {
        var work = Folder();
        var updater = Make(Folder(), work, new HttpClient());
        Assert.Null(updater.TakeLastResult());
        File.WriteAllLines(updater.ResultFile, ["ok", "1.2.0", "Updated to 1.2.0."]);
        Assert.Equal("Updated to version 1.2.0.", updater.TakeLastResult());
        Assert.Null(updater.TakeLastResult());
        File.WriteAllLines(updater.ResultFile, ["failed", "1.2.0", "The app did not close in time."]);
        Assert.Equal("The update to 1.2.0 did not install: The app did not close in time.", updater.TakeLastResult());
    }

    [Fact]
    public void Shows_the_running_version_without_the_commit() =>
        Assert.Equal("1.0.0", Make(Folder(), Folder(), new HttpClient(), "1.0.0+3c2e3d3").RunningVersionText);

    private static AppUpdater Make(string install, string work, HttpClient http, string version = "1.0.0+abc") =>
        new(new NoFeed(), new UpdateDownloader(http), UpdateSource.FromText("a/b"), install, version, work, () => 4242);

    private static string Folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mining-appupdater-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static UpdateDecision Decision(long zipSize) =>
        new(UpdateOutcome.Available, "", SemVersion.Parse("1.0.0"), new ReleaseInfo("v1.2.0", "", "", false, false, []),
            new ReleaseAsset(ZipName, "https://example.test/zip", zipSize), new ReleaseAsset("checksums.txt", "https://example.test/sums", 0));

    private static (byte[] Zip, byte[] Sums) Package()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(archive.CreateEntry("Mining.App.exe").Open()))
            writer.Write("new app");
        var zip = buffer.ToArray();
        return (zip, Encoding.ASCII.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(zip))}  {ZipName}\n"));
    }

    private static FakeHandler Serve(byte[] zip, byte[] sums) => new(r => r.RequestUri!.AbsolutePath switch
    {
        "/zip" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip) },
        "/sums" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sums) },
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    });

    private sealed class NoFeed : IReleaseFeed
    {
        public Task<IReadOnlyList<ReleaseInfo>> GetReleasesAsync(UpdateSource source, CancellationToken cancel) =>
            throw new InvalidOperationException("no check expected");
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}

public sealed class UpdateNoticeTests
{
    private readonly Settings _settings = new();

    private MainViewModel Vm() => new(() => _settings, _ => { }, OreCatalog.Default) { RunningVersionText = "1.0.0" };

    private static UpdateDecision Available(string version = "1.2.0", string notes = "- Faster reads") =>
        new(UpdateOutcome.Available, "", SemVersion.Parse("1.0.0"),
            new ReleaseInfo("v" + version, "", notes, false, false, []),
            new ReleaseAsset("z.zip", "https://example.test/z", 1), new ReleaseAsset("checksums.txt", "https://example.test/c", 1));

    [Fact]
    public void An_available_update_shows_a_notice_with_version_and_notes()
    {
        var vm = Vm();
        Assert.False(vm.UpdateNoticeVisible);
        vm.ShowUpdateDecision(Available(), manual: false);
        Assert.True(vm.UpdateNoticeVisible);
        Assert.Equal("Version 1.2.0 is available (you have 1.0.0)", vm.UpdateTitle);
        Assert.Equal("Faster reads", vm.UpdateNotes);
        Assert.Contains("1.2.0 is available", vm.UpdateCheckText);
    }

    [Fact]
    public void Later_hides_it_until_a_newer_version_or_a_manual_check()
    {
        var vm = Vm();
        vm.ShowUpdateDecision(Available(), false);
        vm.DismissUpdateCommand.Execute(null);
        Assert.False(vm.UpdateNoticeVisible);

        vm.ShowUpdateDecision(Available(), false);
        Assert.False(vm.UpdateNoticeVisible);
        vm.ShowUpdateDecision(Available("1.3.0"), false);
        Assert.True(vm.UpdateNoticeVisible);

        vm.DismissUpdateCommand.Execute(null);
        vm.ShowUpdateDecision(Available("1.3.0"), manual: true);
        Assert.True(vm.UpdateNoticeVisible);
    }

    [Fact]
    public void Nothing_new_shows_no_notice_and_a_failed_automatic_check_stays_quiet()
    {
        var vm = Vm();
        vm.ShowUpdateDecision(new UpdateDecision(UpdateOutcome.UpToDate, "Up to date (1.0.0)."), false);
        Assert.False(vm.UpdateNoticeVisible);
        Assert.Contains("Up to date", vm.UpdateCheckText);
        vm.ShowUpdateDecision(new UpdateDecision(UpdateOutcome.Failed, "Update check failed: no connection to GitHub"), false);
        Assert.Empty(vm.Notices);
        Assert.Contains("no connection", vm.UpdateCheckText);
        vm.ShowUpdateDecision(new UpdateDecision(UpdateOutcome.Failed, "Update check failed: no connection to GitHub"), manual: true);
        Assert.Single(vm.Notices);
    }

    [Fact]
    public void A_failed_check_keeps_an_offered_update()
    {
        var vm = Vm();
        vm.ShowUpdateDecision(Available(), false);
        vm.ShowUpdateDecision(new UpdateDecision(UpdateOutcome.Failed, "Update check failed: x"), false);
        Assert.True(vm.UpdateNoticeVisible);
    }

    [Fact]
    public async Task A_failed_install_says_so_plainly_and_can_be_tried_again()
    {
        var vm = Vm();
        vm.ShowUpdateDecision(Available(), false);
        vm.InstallUpdateAction = (_, _) => throw new UpdateException("The download of z.zip does not match its checksum; not installing.");
        await vm.InstallUpdateAsync();
        Assert.True(vm.UpdateNoticeVisible);
        Assert.True(vm.UpdateCanAct);
        Assert.Equal("Update failed: The download of z.zip does not match its checksum; not installing. The installed app is unchanged.", vm.UpdateStatus);
    }

    [Fact]
    public async Task Install_hands_the_offered_update_over()
    {
        var vm = Vm();
        vm.ShowUpdateDecision(Available(), false);
        UpdateDecision? given = null;
        vm.InstallUpdateAction = (d, _) =>
        {
            given = d;
            return Task.CompletedTask;
        };
        await vm.InstallUpdateAsync();
        Assert.Equal("1.2.0", given?.Latest?.ToString());
        Assert.True(vm.UpdateBusy);
        Assert.False(vm.UpdateCanAct);
    }

    [Fact]
    public void The_two_options_are_saved_in_settings()
    {
        var vm = Vm();
        Assert.True(vm.CheckForUpdates);
        Assert.False(vm.IncludePrereleases);
        vm.CheckForUpdates = false;
        vm.IncludePrereleases = true;
        Assert.False(_settings.CheckForUpdates);
        Assert.True(_settings.IncludePrereleases);
    }
}
