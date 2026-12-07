using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using Mining.Core.Training;

namespace Mining.Core.Stats;

/// <summary>One POST of one summary. The real implementation is <see cref="StatsUploader"/>; tests supply their own.</summary>
public interface IStatsTransport
{
    Task<UploadResult> PostAsync(string json, CancellationToken cancel);
}

/// <summary>
/// Posts a summary to the upload Worker: POST v1/stats with the JSON body and the schema version in X-Stats-Schema. No
/// invite code: the route is public and checks the summary's shape itself. Answers map like a frame upload's
/// (<see cref="FrameUploader"/>); network trouble is a retry, never a throw.
/// </summary>
public sealed class StatsUploader : IStatsTransport
{
    private readonly HttpClient _http;
    private readonly Uri _base;

    public StatsUploader(HttpClient http, Uri baseUri)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _base = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
    }

    public async Task<UploadResult> PostAsync(string json, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, "v1/stats"))
        {
            Content = new StringContent(json, new UTF8Encoding(false), "application/json"),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-Stats-Schema", StatsSummary.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        try
        {
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            return FrameUploader.Map(response.StatusCode, response.Headers.RetryAfter, text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return new UploadResult(UploadOutcome.Retry, "no answer from the server: " + ex.Message);
        }
    }
}

/// <summary>
/// Summaries made and not sent yet, one JSON file each in a folder, written through a temporary file. At most
/// <see cref="StatsPolicy.MaxQueued"/> wait; the oldest are dropped first. Exists only while sharing is on.
/// </summary>
public sealed class StatsOutbox(string folder)
{
    public string Folder { get; } = folder ?? throw new ArgumentNullException(nameof(folder));

    public void Add(string json, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(json);
        Directory.CreateDirectory(Folder);
        var name = "summary-" + nowUtc.Ticks.ToString("D19", CultureInfo.InvariantCulture);
        var path = Path.Combine(Folder, name + ".json");
        for (var n = 1; File.Exists(path); n++) path = Path.Combine(Folder, $"{name}-{n}.json");
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path);
        var waiting = Pending();
        foreach (var old in waiting.Take(Math.Max(0, waiting.Count - StatsPolicy.MaxQueued)))
            TryDelete(old);
    }

    /// <summary>The waiting summaries, oldest first.</summary>
    public IReadOnlyList<string> Pending()
    {
        try
        {
            return Directory.Exists(Folder)
                ? Directory.EnumerateFiles(Folder, "summary-*.json").Order(StringComparer.Ordinal).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Remove(string path) => TryDelete(path);

    /// <summary>Deletes every waiting summary (sharing was switched off).</summary>
    public void Clear()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var file in Pending()) TryDelete(file);
        }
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
}

/// <summary>What one sending pass came to: summaries accepted, summaries the server refused (dropped), and what stopped it.</summary>
public sealed record StatsSendResult(int Sent, int Dropped, UploadResult? Stopped);

/// <summary>Sends the waiting summaries oldest first. A refused one is dropped; a pause, a limit or no answer stops the pass and keeps the rest.</summary>
public static class StatsSender
{
    /// <param name="stillSharing">Asked before every summary: once sharing is off nothing more goes.</param>
    public static async Task<StatsSendResult> SendAsync(StatsOutbox outbox, IStatsTransport transport, Func<bool> stillSharing, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(stillSharing);
        var sent = 0;
        var dropped = 0;
        foreach (var path in outbox.Pending())
        {
            cancel.ThrowIfCancellationRequested();
            if (!stillSharing()) break;
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            var result = await transport.PostAsync(json, cancel).ConfigureAwait(false);
            switch (result.Outcome)
            {
                case UploadOutcome.Accepted:
                    outbox.Remove(path);
                    sent++;
                    break;
                case UploadOutcome.Rejected:
                    outbox.Remove(path); // it will never pass; trying again would only repeat the refusal
                    dropped++;
                    break;
                default:
                    return new StatsSendResult(sent, dropped, result);
            }
        }
        return new StatsSendResult(sent, dropped, null);
    }
}
