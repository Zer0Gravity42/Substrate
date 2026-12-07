using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Mining.Core.Reading;

namespace Mining.Core.Training;

/// <summary>Cuts a rectangle out of <paramref name="sourcePng"/> into <paramref name="destPng"/>. False when it cannot.</summary>
public delegate bool CropWriter(string sourcePng, PixelRect rect, string destPng);

/// <summary>What sending one capture came to: how many crops the server took, what stopped it (if anything), and whether every crop went.</summary>
public sealed record CaptureSend(string Name, int Sent, UploadResult? Stopped, bool Finished);

/// <summary>
/// Sends one capture: each crop as a PNG and its sidecar (PNG first), in that order, each pair recorded only after the
/// server accepts both. The original PNG and sidecar leave the auto folder only when every crop went
/// (<paramref name="deleteOriginals"/>). A refusal, rejection, pause or limit stops the capture and leaves it for next time.
/// A capture with nothing to crop is left alone and sends nothing.
/// </summary>
public static class UploadRunner
{
    public static async Task<CaptureSend> SendAsync(UploadItem item, IFrameTransport transport, UploadState state, string outbox,
        CropWriter crop, string session, DateTime nowUtc, DateOnly today, bool deleteOriginals, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(crop);

        var sidecarText = File.ReadAllText(item.JsonPath);
        using var doc = System.Text.Json.JsonDocument.Parse(sidecarText);
        var plans = FrameCrop.For(doc.RootElement);
        if (plans.Count == 0) return new CaptureSend(item.Name, 0, null, false);

        Directory.CreateDirectory(outbox);
        var stem = Path.GetFileNameWithoutExtension(item.Name);
        var sent = 0;
        foreach (var plan in plans)
        {
            var pngName = stem + plan.Suffix + ".png";
            var jsonName = stem + plan.Suffix + ".json";
            if (state.Has(pngName)) { sent++; continue; }

            var outPng = Path.Combine(outbox, pngName);
            var outJson = Path.Combine(outbox, jsonName);
            if (!crop(item.PngPath, plan.Rect, outPng))
                return Stop(item, sent, state, new UploadResult(UploadOutcome.Rejected, "could not cut the crop"));

            var side = (JsonObject)JsonNode.Parse(sidecarText)!;
            side["cropX"] = plan.Rect.X;
            side["cropY"] = plan.Rect.Y;
            side["cropWidth"] = plan.Rect.Width;
            side["cropHeight"] = plan.Rect.Height;
            side["sourceFile"] = item.Name;
            File.WriteAllText(outJson, side.ToJsonString());

            var pngBytes = File.ReadAllBytes(outPng);
            var jsonBytes = File.ReadAllBytes(outJson);
            var total = (long)pngBytes.Length + jsonBytes.Length;
            if (pngBytes.Length > UploadPolicy.MaxFileBytes || jsonBytes.Length > UploadPolicy.MaxFileBytes)
                return Stop(item, sent, state, new UploadResult(UploadOutcome.Rejected, "file too large"));
            if (!UploadPolicy.WithinDailyCaps(state, today, total))
                return Stop(item, sent, state, new UploadResult(UploadOutcome.RateLimited, "daily limit reached", RetryAfter: TimeSpan.FromHours(1)));

            var pngResult = await transport.PutAsync($"v1/frames/{session}/{pngName}", pngBytes, "image/png", Sha256Hex(pngBytes), cancel);
            if (pngResult.Outcome != UploadOutcome.Accepted) return Stop(item, sent, state, pngResult);

            var jsonResult = await transport.PutAsync($"v1/frames/{session}/{jsonName}", jsonBytes, "application/json", Sha256Hex(jsonBytes), cancel);
            if (jsonResult.Outcome != UploadOutcome.Accepted) return Stop(item, sent, state, jsonResult);

            state.Record(new UploadState.SentRecord(pngName, Sha256Hex(pngBytes), pngResult.Key ?? "", nowUtc.ToString("O")));
            state.CountToday(today, total);
            sent++;
            File.Delete(outPng);
            File.Delete(outJson);
        }

        if (deleteOriginals)
        {
            File.Delete(item.PngPath);
            File.Delete(item.JsonPath);
        }
        return new CaptureSend(item.Name, sent, null, true);
    }

    /// <summary>Ends the capture. A rejection is remembered so the capture is not tried again.</summary>
    private static CaptureSend Stop(UploadItem item, int sent, UploadState state, UploadResult why)
    {
        if (why.Outcome == UploadOutcome.Rejected) state.MarkRejected(item.Name);
        return new CaptureSend(item.Name, sent, why, false);
    }

    public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
