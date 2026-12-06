using System.Diagnostics;
using System.Net.Http;
using Mining.Core.Updates;

namespace Mining.App.Services;

/// <summary>
/// The app's side of updating from GitHub Releases: checks for a newer release, downloads and verifies it,
/// and hands over to the separate updater exe (Mining.Updater.exe, beside the app), which installs it once the app
/// has exited. Work files live in <see cref="DefaultWorkRoot"/> (temp), never in the user's data folder.
/// </summary>
public sealed class AppUpdater
{
    /// <summary>The updater's own files, copied to a temp folder and started from there so the update can replace them.</summary>
    public static readonly string[] UpdaterFiles =
        ["Mining.Updater.exe", "Mining.Updater.dll", "Mining.Updater.runtimeconfig.json", "Mining.Updater.deps.json"];

    private readonly UpdateChecker _checker;
    private readonly UpdateDownloader _downloader;
    private readonly Func<int> _processId;

    public AppUpdater(HttpClient http, UpdateSource source, string installFolder, string? runningVersion, string workRoot, Func<int>? processId = null)
        : this(new GitHubReleaseFeed(http), new UpdateDownloader(http), source, installFolder, runningVersion, workRoot, processId)
    {
    }

    public AppUpdater(IReleaseFeed feed, UpdateDownloader downloader, UpdateSource source, string installFolder, string? runningVersion,
        string workRoot, Func<int>? processId = null)
    {
        _checker = new UpdateChecker(feed, source);
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        InstallFolder = Path.GetFullPath(installFolder);
        RunningVersion = runningVersion;
        WorkRoot = Path.GetFullPath(workRoot);
        _processId = processId ?? (() => Environment.ProcessId);
    }

    public static string DefaultWorkRoot => Path.Combine(Path.GetTempPath(), "MiningOverlay-update");

    public string InstallFolder { get; }
    public string? RunningVersion { get; }
    public string WorkRoot { get; }
    public UpdateSource Source => _checker.Source;

    public string ResultFile => Path.Combine(WorkRoot, "result.txt");
    public string PackageFolder => Path.Combine(WorkRoot, "package");
    public string RunnerFolder => Path.Combine(WorkRoot, "runner");
    public string RollbackFolder => Path.Combine(WorkRoot, "rollback");

    /// <summary>The running version for people: <c>1.2.0</c> (the build's commit left off), or the raw text.</summary>
    public string RunningVersionText => SemVersion.Parse(RunningVersion)?.ToString() ?? RunningVersion ?? "unknown";

    public Task<UpdateDecision> CheckAsync(bool includePrereleases, CancellationToken cancel = default) =>
        _checker.CheckAsync(RunningVersion, includePrereleases, cancel);

    /// <summary>Why this copy of the app cannot install updates itself, or null when it can.</summary>
    public string? WhyCannotInstall()
    {
        if (!File.Exists(Path.Combine(InstallFolder, UpdatePackage.AppExeName)))
            return $"This copy of the app is not run from {UpdatePackage.AppExeName}, so it cannot update itself.";
        var missing = UpdaterFiles.Where(f => !File.Exists(Path.Combine(InstallFolder, f))).ToList();
        if (missing.Count > 0)
            return $"The updater ({missing[0]}) is missing beside the app. Download the zip from {Source.ReleasesPage} instead.";
        return null;
    }

    /// <summary>
    /// Downloads, verifies and unpacks the update, and readies the updater. Throws <see cref="UpdateException"/>
    /// (a plain message) on any problem; the installed app is untouched either way.
    /// </summary>
    public async Task<ProcessStartInfo> PrepareAsync(UpdateDecision decision, IProgress<string>? progress, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (WhyCannotInstall() is { } why)
            throw new UpdateException(why);
        Directory.CreateDirectory(WorkRoot);
        var staged = await _downloader.DownloadAndStageAsync(decision, PackageFolder, progress, cancel).ConfigureAwait(false);

        try
        {
            if (Directory.Exists(RunnerFolder))
                Directory.Delete(RunnerFolder, recursive: true);
            Directory.CreateDirectory(RunnerFolder);
            foreach (var file in UpdaterFiles)
                File.Copy(Path.Combine(InstallFolder, file), Path.Combine(RunnerFolder, file), overwrite: true);
            if (File.Exists(ResultFile))
                File.Delete(ResultFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException($"Could not get the updater ready: {ex.Message}", ex);
        }
        return StartInfo(decision.Latest?.ToString() ?? "?", staged);
    }

    /// <summary>The updater's command line (see Mining.Updater's InstallRequest).</summary>
    public ProcessStartInfo StartInfo(string version, string staged)
    {
        var info = new ProcessStartInfo(Path.Combine(RunnerFolder, UpdatePackage.UpdaterExeName))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = RunnerFolder,
        };
        foreach (var arg in new[]
                 {
                     "--pid", _processId().ToString(System.Globalization.CultureInfo.InvariantCulture),
                     "--source", staged,
                     "--target", InstallFolder,
                     "--exe", UpdatePackage.AppExeName,
                     "--rollback", RollbackFolder,
                     "--result", ResultFile,
                     "--version", version,
                 })
            info.ArgumentList.Add(arg);
        return info;
    }

    /// <summary>What the updater reported after the last install, as a line for the app window (and forgets it), or null.</summary>
    public string? TakeLastResult()
    {
        try
        {
            if (!File.Exists(ResultFile))
                return null;
            var lines = File.ReadAllLines(ResultFile);
            File.Delete(ResultFile);
            if (lines.Length < 3)
                return null;
            return lines[0] == "ok"
                ? $"Updated to version {lines[1]}."
                : $"The update to {lines[1]} did not install: {lines[2]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
