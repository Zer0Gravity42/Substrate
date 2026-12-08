using System.Globalization;
using System.Text.RegularExpressions;

namespace Mining.Core.Training;

/// <summary>
/// Training captures: full frames saved as <c>&lt;manufacturer&gt;-fov&lt;fov&gt;-&lt;seq&gt;.png</c> (plus a <c>.json</c>
/// sidecar with the same stem) in a training folder. <c>seq</c> is 4 digits (more past 9999): 1 + the highest number
/// already used by that prefix, PNG or sidecar. Files are created with <see cref="FileMode.CreateNew"/>, so a capture
/// can never overwrite one: when a name is taken between the scan and the write, the next number is used. Frames may
/// show other players' chat names, so a folder inside a git repository is refused.
/// </summary>
public static partial class TrainingCapture
{
    /// <summary>HUD manufacturers sampled (the manufacturer, not the ship).</summary>
    public static IReadOnlyList<string> Manufacturers { get; } = ["argo", "gatac", "misc", "drake"];

    public const string DefaultManufacturer = "argo";

    /// <summary>The user's FOV; 86 is the game's own default (community wiki, not confirmed in game).</summary>
    public const int DefaultFov = 86;

    public const int MinFov = 50;
    public const int MaxFov = 140;

    /// <summary>Where captures go unless the settings say otherwise: the app's own data folder, %LOCALAPPDATA%\MiningOverlay\training.</summary>
    public static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay", "training");

    public const string PngExtension = ".png";
    public const string SidecarExtension = ".json";

    /// <summary>How many taken names in a row <see cref="Reserve"/> skips before giving up.</summary>
    private const int MaxAttempts = 1000;

    public static bool IsValidFov(int fov) => fov is >= MinFov and <= MaxFov;

    public static bool IsManufacturer(string? name) => name is not null && Manufacturers.Contains(name, StringComparer.Ordinal);

    /// <summary>
    /// The HUD manufacturer a ship name starts with (Argo MOLE: argo, MISC Prospector: misc, Drake Golem: drake, Gatac Hyūn: gatac),
    /// or null when the first word is not one of them.
    /// </summary>
    public static string? ManufacturerOfShip(string? ship)
    {
        if (string.IsNullOrWhiteSpace(ship))
            return null;
        var first = ship.Trim().Split(' ', 2)[0].ToLowerInvariant();
        return IsManufacturer(first) ? first : null;
    }

    /// <summary>
    /// The manufacturer a capture is saved under: the one the ship picked on the Loadout page names, else the Settings choice
    /// (or the default when that is not a manufacturer either).
    /// </summary>
    public static string ManufacturerFor(string? loadoutShip, string? settingsChoice) =>
        ManufacturerOfShip(loadoutShip) ?? (IsManufacturer(settingsChoice) ? settingsChoice! : DefaultManufacturer);

    public static string Prefix(string manufacturer, int fov) => $"{manufacturer}-fov{fov.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>True for <c>&lt;manufacturer&gt;-fov&lt;fov&gt;</c> with a known manufacturer and a valid FOV, nothing else.</summary>
    public static bool IsValidPrefix(string? prefix)
    {
        if (prefix is null || PrefixPattern().Match(prefix) is not { Success: true } m)
            return false;
        return IsManufacturer(m.Groups[1].Value)
               && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var fov) && IsValidFov(fov);
    }

    public static string FileName(string prefix, int seq, string extension) =>
        $"{prefix}-{seq.ToString("0000", CultureInfo.InvariantCulture)}{extension}";

    /// <summary>1 + the highest number used by <paramref name="prefix"/> in the folder (PNG or sidecar); 1 when none or no folder.</summary>
    public static int NextSeq(string folder, string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        if (!Directory.Exists(folder))
            return 1;
        var pattern = new Regex("^" + Regex.Escape(prefix) + @"-(\d{4,9})\.(png|json)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var highest = 0;
        foreach (var path in Directory.EnumerateFiles(folder, prefix + "-*"))
        {
            var m = pattern.Match(Path.GetFileName(path));
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seq))
                highest = Math.Max(highest, seq);
        }
        return highest + 1;
    }

    /// <summary>
    /// The nearest folder at or above <paramref name="folder"/> that holds a <c>.git</c> entry (a repository), or null.
    /// The folder itself need not exist yet.
    /// </summary>
    public static string? RepositoryAbove(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        for (var dir = new DirectoryInfo(Path.GetFullPath(folder)); dir is not null; dir = dir.Parent)
        {
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
                return dir.FullName;
        }
        return null;
    }

    /// <summary>
    /// Why frames must not be written to <paramref name="folder"/> (relative path, or inside a repository), or null.
    /// </summary>
    public static string? FolderProblem(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
            return $"\"{folder}\" is not a full path (e.g. {DefaultFolder})";
        if (RepositoryAbove(folder) is { } repo)
            return $"{folder} is inside the git repository {repo}; captures are full frames and stay out of repositories";
        return null;
    }

    /// <summary>
    /// Claims the next free name for <paramref name="prefix"/> in <paramref name="folder"/> (created if missing) and opens
    /// the PNG, and the sidecar when asked, with <see cref="FileMode.CreateNew"/>: never an existing file. Starts at
    /// <paramref name="firstSeq"/> (default: <see cref="NextSeq"/>) and moves on while a name is taken; when the sidecar's
    /// name is taken, the PNG just created is released and the next number tried. Throws <see cref="IOException"/> for a
    /// folder that is relative, inside a repository or not writable.
    /// </summary>
    public static TrainingReservation Reserve(string folder, string prefix, bool withSidecar, int? firstSeq = null) =>
        Reserve(folder, prefix, withSidecar, firstSeq, afterPngCreated: null);

    /// <param name="afterPngCreated">
    /// Test seam: called with the number and the sidecar's path after that number's PNG was created and before its sidecar
    /// is, where another writer could take the sidecar's name.
    /// </param>
    internal static TrainingReservation Reserve(string folder, string prefix, bool withSidecar, int? firstSeq, Action<int, string>? afterPngCreated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        if (FolderProblem(folder) is { } problem)
            throw new IOException(problem);
        Directory.CreateDirectory(folder);
        var seq = Math.Max(1, firstSeq ?? NextSeq(folder, prefix));
        for (var attempt = 0; attempt < MaxAttempts; attempt++, seq++)
        {
            var pngPath = Path.Combine(folder, FileName(prefix, seq, PngExtension));
            var sidecarPath = Path.Combine(folder, FileName(prefix, seq, SidecarExtension));
            if (withSidecar && (File.Exists(sidecarPath) || Directory.Exists(sidecarPath)))
                continue;
            var png = TryCreateNew(pngPath);
            if (png is null)
                continue;
            if (!withSidecar)
                return new TrainingReservation(seq, pngPath, png, null, null);
            afterPngCreated?.Invoke(seq, sidecarPath);
            var sidecar = TryCreateNew(sidecarPath);
            if (sidecar is not null)
                return new TrainingReservation(seq, pngPath, png, sidecarPath, sidecar);
            // The sidecar's name was taken after our PNG was made: release that PNG (ours, still empty) and try the next pair.
            png.Dispose();
            File.Delete(pngPath);
        }
        throw new IOException($"no free name for {prefix} in {folder} after {MaxAttempts} tries");
    }

    /// <summary>
    /// Opens a new file for writing, or null when the name is already taken (by a file or a directory). Never touches an
    /// existing file. Any other failure (a folder that may not be written, a missing folder) is thrown.
    /// </summary>
    public static FileStream? TryCreateNew(string path)
    {
        try
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        // A directory of that name gives UnauthorizedAccessException, not IOException: taken all the same.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && (File.Exists(path) || Directory.Exists(path)))
        {
            return null;
        }
    }

    [GeneratedRegex(@"^([a-z]+)-fov(\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixPattern();
}

/// <summary>
/// A claimed training-capture name: the open PNG (and sidecar) streams. Dispose to close them;
/// <see cref="Abandon"/> instead deletes the files this reservation created (a write failed half way).
/// </summary>
public sealed class TrainingReservation : IDisposable
{
    internal TrainingReservation(int seq, string pngPath, FileStream png, string? sidecarPath, FileStream? sidecar)
    {
        Seq = seq;
        PngPath = pngPath;
        Png = png;
        SidecarPath = sidecarPath;
        Sidecar = sidecar;
    }

    public int Seq { get; }
    public string PngPath { get; }
    public FileStream Png { get; }
    public string? SidecarPath { get; }
    public FileStream? Sidecar { get; }

    /// <summary>Closes and deletes the files this reservation created; they were new, so nothing else is lost.</summary>
    public void Abandon()
    {
        Dispose();
        TryDelete(PngPath);
        if (SidecarPath is { } sidecar)
            TryDelete(sidecar);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        Png.Dispose();
        Sidecar?.Dispose();
    }
}
