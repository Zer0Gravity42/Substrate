using System.IO.Compression;

namespace Mining.Core.Updates;

/// <summary>
/// Downloads a release's zip and checksums.txt into a work folder, checks the zip's SHA-256 and unpacks it to
/// <c>staged</c>. Any problem throws <see cref="UpdateException"/> with a plain message and leaves no staged
/// folder, so nothing can be installed from a bad download. The installed app is never touched here.
/// </summary>
public sealed class UpdateDownloader(HttpClient http)
{
    /// <summary>checksums.txt is a few lines; anything bigger is not ours.</summary>
    public const long MaxChecksumsBytes = 64 * 1024;

    /// <summary>A sanity cap on the zip (today's app is far smaller).</summary>
    public const long MaxZipBytes = 1024L * 1024 * 1024;

    public async Task<string> DownloadAndStageAsync(UpdateDecision decision, string workFolder, IProgress<string>? progress = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(workFolder);
        if (decision.Outcome != UpdateOutcome.Available || decision.Zip is not { } zip || decision.Checksums is not { } sums)
            throw new UpdateException("There is no update to download.");
        if (zip.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || zip.Name.Contains("..", StringComparison.Ordinal))
            throw new UpdateException("The release's zip has an unusable name.");

        var staged = Path.Combine(workFolder, "staged");
        var download = Path.Combine(workFolder, "download");
        TryDelete(staged);
        TryDelete(download);
        Directory.CreateDirectory(download);
        try
        {
            progress?.Report("Downloading checksums…");
            var sumsText = await GetTextAsync(sums.DownloadUrl, MaxChecksumsBytes, cancel).ConfigureAwait(false);

            progress?.Report($"Downloading {zip.Name}…");
            var zipPath = Path.Combine(download, zip.Name);
            await DownloadFileAsync(zip.DownloadUrl, zipPath, zip.Size, progress, cancel).ConfigureAwait(false);

            progress?.Report("Checking the download…");
            Checksums.Verify(zipPath, zip.Name, sumsText);

            progress?.Report("Unpacking…");
            var unpacking = staged + ".part";
            TryDelete(unpacking);
            try
            {
                ZipFile.ExtractToDirectory(zipPath, unpacking); // refuses entries that would land outside the folder
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                TryDelete(unpacking);
                throw new UpdateException($"The update zip could not be unpacked: {ex.Message}", ex);
            }
            if (!File.Exists(Path.Combine(unpacking, UpdatePackage.AppExeName)))
            {
                TryDelete(unpacking);
                throw new UpdateException($"The update zip has no {UpdatePackage.AppExeName} at its top level; not installing.");
            }
            Directory.Move(unpacking, staged);
            return staged;
        }
        catch (OperationCanceledException)
        {
            TryDelete(staged);
            throw;
        }
        catch (UpdateException)
        {
            TryDelete(staged);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(staged);
            throw new UpdateException(ex is HttpRequestException ? "The download failed (no connection to GitHub?)." : $"The download failed: {ex.Message}", ex);
        }
        finally
        {
            TryDelete(download);
        }
    }

    private async Task<string> GetTextAsync(string url, long maxBytes, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        UpdateHttp.AddUserAgent(request);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new UpdateException($"Downloading checksums.txt failed: {(int)response.StatusCode} {response.ReasonPhrase}.");
        await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await CopyCappedAsync(body, buffer, maxBytes, null, 0, cancel).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private async Task DownloadFileAsync(string url, string path, long expectedSize, IProgress<string>? progress, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        UpdateHttp.AddUserAgent(request);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new UpdateException($"Downloading the update failed: {(int)response.StatusCode} {response.ReasonPhrase}.");
        var total = response.Content.Headers.ContentLength ?? (expectedSize > 0 ? expectedSize : 0);
        await using (var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
        await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await CopyCappedAsync(body, file, MaxZipBytes, progress, total, cancel).ConfigureAwait(false);
        }
        var length = new FileInfo(path).Length;
        if (expectedSize > 0 && length != expectedSize)
            throw new UpdateException($"The download is incomplete ({length:N0} of {expectedSize:N0} bytes); not installing.");
    }

    private static async Task CopyCappedAsync(Stream from, Stream to, long maxBytes, IProgress<string>? progress, long total, CancellationToken cancel)
    {
        var buffer = new byte[81920];
        long done = 0;
        var lastPercent = -1;
        int read;
        while ((read = await from.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            done += read;
            if (done > maxBytes)
                throw new UpdateException("The download is larger than expected; not installing.");
            await to.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
            if (progress is not null && total > 0)
            {
                var percent = (int)Math.Min(100, done * 100 / total);
                if (percent / 10 != lastPercent / 10)
                {
                    lastPercent = percent;
                    progress.Report($"Downloading… {percent} %");
                }
            }
        }
    }

    internal static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
