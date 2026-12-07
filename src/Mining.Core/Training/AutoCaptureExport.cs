using System.Globalization;
using System.IO.Compression;

namespace Mining.Core.Training;

/// <summary>What making the zip of automatic captures did: the zip and how many frames are in it, or why none was made.</summary>
public sealed record AutoCaptureZip(string? Path, int Frames, string? Reason)
{
    public bool Ok => Path is not null;
}

/// <summary>
/// Helps a tester hand their automatic captures over: where they are, and one zip of them (each PNG with its JSON sidecar)
/// beside the auto folder, named by the minute it was made. Nothing is sent anywhere; the player sends the zip themself.
/// </summary>
public static class AutoCaptureExport
{
    /// <summary>The folder automatic captures go to: "auto" inside the training folder.</summary>
    public static string AutoFolder(string trainingFolder) => Path.Combine(trainingFolder, "auto");

    /// <summary>Zips the frames in the auto folder of <paramref name="trainingFolder"/>. Never throws for I/O: a problem becomes the reason.</summary>
    public static AutoCaptureZip Zip(string trainingFolder, DateTime now)
    {
        var auto = AutoFolder(trainingFolder);
        string[] files;
        try
        {
            files = Directory.Exists(auto)
                ? Directory.GetFiles(auto).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".json").ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AutoCaptureZip(null, 0, $"could not read {auto}: {ex.Message}");
        }
        if (files.Length == 0)
            return new AutoCaptureZip(null, 0, $"no frames in {auto} yet");

        var stamp = now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        for (var n = 0; n < 100; n++)
        {
            var path = Path.Combine(trainingFolder, n == 0 ? $"auto-frames-{stamp}.zip" : $"auto-frames-{stamp}-{n + 1}.zip");
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                    foreach (var file in files.Order(StringComparer.Ordinal))
                        zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
                var frames = files.Count(f => Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase));
                return new AutoCaptureZip(path, frames, null);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Taken: try the next name.
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new AutoCaptureZip(null, 0, $"could not write {path}: {ex.Message}");
            }
        }
        return new AutoCaptureZip(null, 0, "too many zips with this name");
    }
}
