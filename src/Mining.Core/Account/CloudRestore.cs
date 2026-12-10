namespace Mining.Core.Account;

/// <summary>
/// Bringing an online save onto this PC, and making the save that goes up. While the app runs, the ledger, stats and career
/// are held in memory and written back over their files, so a restore cannot write them then. Instead the cloud save is
/// staged as a file, and <see cref="ApplyPending"/> merges it in at the next start, before those files are loaded. Each local
/// file is copied to "*.before-restore" first. Uploads always join this PC's files with what is online, so a save made on
/// another PC is never replaced by a smaller one.
/// </summary>
public static class CloudRestore
{
    public enum Outcome { None, Applied, Bad, Failed }

    /// <summary>The waiting save and the three career files it merges into.</summary>
    public sealed record Files(string Pending, string Ledger, string Stats, string Career);

    /// <summary>Keeps a cloud save to merge in at the next start.</summary>
    public static void Stage(string pendingPath, string cloudJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pendingPath);
        ArgumentNullException.ThrowIfNull(cloudJson);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pendingPath))!);
        WriteReplacing(pendingPath, cloudJson);
    }

    public static bool IsPending(string pendingPath) => File.Exists(pendingPath);

    /// <summary>
    /// Merges a waiting save into the career files. Never throws. A save that cannot be read is set aside as ".bad"; a local file
    /// that cannot be read stops the restore and keeps the save waiting for the next start.
    /// </summary>
    public static Outcome ApplyPending(Files files)
    {
        ArgumentNullException.ThrowIfNull(files);
        string text;
        try
        {
            if (!File.Exists(files.Pending)) return Outcome.None;
            text = File.ReadAllText(files.Pending);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Outcome.Failed; }

        if (CloudSave.Parse(text) is not { } cloud)
        {
            try { File.Move(files.Pending, files.Pending + ".bad", overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return Outcome.Bad;
        }

        try
        {
            var local = ReadLocal(files);
            var merged = SaveMerge.Merge(local, cloud);
            foreach (var (path, before, after) in new[] { (files.Ledger, local.Ledger, merged.Ledger), (files.Stats, local.Stats, merged.Stats), (files.Career, local.Career, merged.Career) })
            {
                if (after is null) continue;
                if (before is not null) File.Copy(path, path + ".before-restore", overwrite: true);
                WriteReplacing(path, after);
            }
            File.Delete(files.Pending);
            return Outcome.Applied;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Outcome.Failed; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or System.Text.Json.JsonException)
        {
            // Something in the save itself; it would fail the same way at every start, so it is set aside.
            try { File.Move(files.Pending, files.Pending + ".bad", overwrite: true); }
            catch (Exception m) when (m is IOException or UnauthorizedAccessException) { }
            return Outcome.Bad;
        }
    }

    /// <summary>The three files as they are on disk; null for a missing one. Throws when one exists but cannot be read.</summary>
    public static LocalState ReadLocal(Files files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new LocalState(ReadOrNull(files.Ledger), ReadOrNull(files.Stats), ReadOrNull(files.Career));
    }

    /// <summary>The save to send: this PC's files joined with the cloud save when there is one.</summary>
    public static string UploadJson(LocalState local, string? cloudJson, string day)
    {
        ArgumentNullException.ThrowIfNull(local);
        if (cloudJson is not null && CloudSave.Parse(cloudJson) is { } cloud)
        {
            var merged = SaveMerge.Merge(local, cloud);
            return CloudSave.Build(merged.Ledger ?? local.Ledger, merged.Stats ?? local.Stats, merged.Career ?? local.Career, day);
        }
        return CloudSave.Build(local.Ledger, local.Stats, local.Career, day);
    }

    private static string? ReadOrNull(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private static void WriteReplacing(string path, string text)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
