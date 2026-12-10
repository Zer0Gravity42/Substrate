namespace Mining.Core.Training;

/// <summary>
/// Stops automatic captures once the auto folder holds <see cref="MaxBytes"/>: with capture on by default, a tester who
/// declines sending (or has no invite code) would otherwise fill the disk with full frames. The size is counted at most
/// once per <see cref="Recheck"/>. Not thread-safe: the read thread owns it.
/// </summary>
public sealed class AutoFolderBudget
{
    public const long MaxBytes = 3_000_000_000;
    public static readonly TimeSpan Recheck = TimeSpan.FromMinutes(2);

    private DateTimeOffset? _counted;
    private bool _full;

    /// <summary>Whether the folder is at its limit; a missing or unreadable folder is not.</summary>
    public bool Exceeded(string autoFolder, DateTimeOffset now)
    {
        if (_counted is { } at && now >= at && now - at < Recheck) return _full;
        _counted = now;
        _full = Size(autoFolder) >= MaxBytes;
        return _full;
    }

    private static long Size(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return 0;
            long total = 0;
            foreach (var file in Directory.EnumerateFiles(folder))
                total += new FileInfo(file).Length;
            return total;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
