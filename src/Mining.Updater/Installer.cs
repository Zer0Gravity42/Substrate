using System.Diagnostics;

namespace Mining.Updater;

/// <summary>What the app asks the updater to do (from its command line).</summary>
internal sealed record InstallRequest(int WaitPid, string Source, string Target, string ExeName, string Rollback, string ResultFile, string Version)
{
    public const string Usage =
        "Mining.Updater --pid <app process id> --source <unpacked update> --target <app folder> --exe <app exe name> " +
        "--rollback <folder for the old files> --result <result file> --version <new version>";

    public static InstallRequest? Parse(IReadOnlyList<string> args, out string error)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < args.Count; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unexpected argument \"{args[i]}\". {Usage}";
                return null;
            }
            map[args[i][2..]] = args[i + 1];
        }
        if (args.Count % 2 != 0)
        {
            error = $"Argument \"{args[^1]}\" has no value. {Usage}";
            return null;
        }
        string[] needed = ["pid", "source", "target", "exe", "rollback", "result", "version"];
        var missing = needed.Where(k => !map.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
        if (missing.Count > 0)
        {
            error = $"Missing {string.Join(", ", missing.Select(m => "--" + m))}. {Usage}";
            return null;
        }
        if (!int.TryParse(map["pid"], out var pid) || pid <= 0)
        {
            error = "--pid is not a process id.";
            return null;
        }
        var exe = map["exe"];
        if (exe != Path.GetFileName(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            error = "--exe must be a bare .exe file name.";
            return null;
        }
        error = "";
        return new InstallRequest(pid, Path.GetFullPath(map["source"]), Path.GetFullPath(map["target"]), exe,
            Path.GetFullPath(map["rollback"]), Path.GetFullPath(map["result"]), map["version"]);
    }
}

internal sealed record InstallResult(bool Ok, string Message);

/// <summary>
/// Replaces the app's files with the unpacked update. First the whole app folder is copied to the rollback
/// folder; then each file of the update is copied over. If any copy fails, every file already replaced is put
/// back from the rollback copy and every new file is removed, so the app is left as it was. Files in the app
/// folder that the update does not have are left alone. The user's data folder is refused as a target.
/// </summary>
internal sealed class Installer(Action<string> log, int copyAttempts = 20, int retryDelayMs = 250)
{
    /// <summary>Where the app keeps the user's settings and data; never an install target.</summary>
    public static string DefaultDataRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay");

    public InstallResult Install(InstallRequest request, string? dataRoot = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Check(request, dataRoot ?? DefaultDataRoot) is { } refused)
            return new InstallResult(false, refused);

        // 1. The rollback copy of the whole app folder, before anything changes.
        try
        {
            if (Directory.Exists(request.Rollback))
                Directory.Delete(request.Rollback, recursive: true);
            CopyTree(request.Target, request.Rollback);
            log($"rollback copy made in {request.Rollback}");
        }
        catch (Exception ex)
        {
            return new InstallResult(false, $"Could not make the rollback copy ({ex.Message}); nothing was changed.");
        }

        // 2. The new files over the old ones.
        var applied = new List<(string Relative, bool Existed)>();
        var createdDirs = new List<string>();
        try
        {
            foreach (var file in Directory.GetFiles(request.Source, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
            {
                var relative = Path.GetRelativePath(request.Source, file);
                var dest = Path.Combine(request.Target, relative);
                var dir = Path.GetDirectoryName(dest)!;
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                    createdDirs.Add(dir);
                }
                applied.Add((relative, File.Exists(dest)));
                CopyWithRetry(file, dest);
            }
            log($"installed {applied.Count} files");
            return new InstallResult(true, $"Updated to {request.Version}.");
        }
        catch (Exception ex)
        {
            log($"install failed: {ex}");
            var restoreProblems = Restore(request, applied, createdDirs);
            return new InstallResult(false, restoreProblems == 0
                ? $"The update could not be installed ({ex.Message}); the app was left as it was."
                : $"The update could not be installed ({ex.Message}) and {restoreProblems} file(s) could not be put back. " +
                  $"The old app is saved in {request.Rollback}: copy it over {request.Target} to restore it.");
        }
    }

    private static string? Check(InstallRequest r, string dataRoot)
    {
        var exe = Path.Combine(r.Source, r.ExeName);
        if (!File.Exists(exe))
            return $"The update has no {r.ExeName}; nothing was changed.";
        if (!File.Exists(Path.Combine(r.Target, r.ExeName)))
            return $"{r.Target} does not hold {r.ExeName}; nothing was changed.";
        if (Path.GetPathRoot(r.Target) is { } root && Same(root, r.Target))
            return "The app folder is a drive root; nothing was changed.";
        if (Inside(r.Target, dataRoot) || Inside(dataRoot, r.Target))
            return "The app folder overlaps the user's data folder; nothing was changed.";
        if (Inside(r.Source, r.Target) || Inside(r.Rollback, r.Target) || Inside(r.Target, r.Rollback) || Inside(r.Rollback, r.Source))
            return "The update, rollback and app folders overlap; nothing was changed.";
        return null;
    }

    private int Restore(InstallRequest request, List<(string Relative, bool Existed)> applied, List<string> createdDirs)
    {
        var problems = 0;
        foreach (var (relative, existed) in Enumerable.Reverse(applied))
        {
            var dest = Path.Combine(request.Target, relative);
            try
            {
                if (existed)
                {
                    var old = Path.Combine(request.Rollback, relative);
                    if (!SameContent(old, dest)) // the file that failed may never have been written
                        CopyWithRetry(old, dest);
                }
                else if (File.Exists(dest))
                    File.Delete(dest);
            }
            catch (Exception ex)
            {
                problems++;
                log($"could not restore {relative}: {ex.Message}");
            }
        }
        foreach (var dir in Enumerable.Reverse(createdDirs))
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch (IOException)
            {
            }
        }
        log(problems == 0 ? "restored the old files" : $"restore left {problems} problem(s)");
        return problems;
    }

    private void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            CopyWithRetry(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }

    /// <summary>Copies, retrying a while: the app's files can stay locked for a moment after it exits.</summary>
    private void CopyWithRetry(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Copy(from, to, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < copyAttempts)
            {
                Thread.Sleep(retryDelayMs);
            }
        }
    }

    private static bool SameContent(string a, string b)
    {
        try
        {
            using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fa.Length != fb.Length)
                return false;
            var ba = new byte[81920];
            var bb = new byte[81920];
            int read;
            while ((read = fa.Read(ba, 0, ba.Length)) > 0)
            {
                fb.ReadExactly(bb, 0, read);
                if (!ba.AsSpan(0, read).SequenceEqual(bb.AsSpan(0, read)))
                    return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    internal static bool Inside(string path, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return string.Equals(p, f, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The line the app reads at its next start: <c>ok</c> or <c>failed</c>, the version, and a plain message.</summary>
internal static class ResultFile
{
    public static void Write(string path, bool ok, string version, string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, [ok ? "ok" : "failed", version, message.Replace('\r', ' ').Replace('\n', ' ')]);
        }
        catch (Exception)
        {
            // Nowhere to report to; the app simply starts without a message.
        }
    }
}

internal static class AppProcess
{
    /// <summary>True once the process has exited (or was never there) within the time given.</summary>
    public static bool WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WaitForExit(timeout);
        }
        catch (ArgumentException)
        {
            return true; // not running
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    public static void Start(string exe, string folder)
    {
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder })?.Dispose();
    }
}
