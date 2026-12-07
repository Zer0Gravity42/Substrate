using System.Text.Json;
using Mining.Core.Reading;

namespace Mining.Core.Training;

/// <summary>
/// The part of a training frame that gets sent: a crop around the scan panel (the reader's look when there is no panel),
/// or, for a ping frame, one crop per unclear ping with twice the margin so its tag fits. Margins scale with the frame's
/// height (<see cref="MarginAt2160"/> at 2160 high). Crops are clamped to the frame. Works on the sidecar's JSON, so it sees
/// only what the saved file says. An empty list means nothing in the frame is worth sending.
/// </summary>
public static class FrameCrop
{
    /// <summary>Pixels of margin on each side at a 2160-high frame.</summary>
    public const int MarginAt2160 = 200;

    /// <summary>The server takes at most two digits of crop number.</summary>
    public const int MaxPingCrops = 99;

    /// <summary>One crop: its name suffix (empty for the panel crop, "-crop1", "-crop2"... for pings) and its rectangle in full-frame pixels.</summary>
    public sealed record CropPlan(string Suffix, PixelRect Rect);

    public static IReadOnlyList<CropPlan> For(JsonElement sidecar)
    {
        if (sidecar.ValueKind != JsonValueKind.Object) return [];
        if (!TryInt(sidecar, "frameWidth", out var width) || !TryInt(sidecar, "frameHeight", out var height)) return [];
        if (width <= 0 || height <= 0) return [];

        var frame = new PixelRect(0, 0, width, height);
        var margin = (int)Math.Round(MarginAt2160 * (double)height / 2160);

        if (Text(sidecar, "auto") == AutoCaptureGate.UnclearPing)
        {
            var crops = new List<CropPlan>();
            if (sidecar.TryGetProperty("pings", out var pings) && pings.ValueKind == JsonValueKind.Array)
            {
                foreach (var ping in pings.EnumerateArray())
                {
                    if (crops.Count >= MaxPingCrops) break;
                    if (Text(ping, "state") != "Unclear" || BoundsOf(ping) is not { } box) continue;
                    if (Clip(Grow(box, 2 * margin), frame) is { } rect)
                        crops.Add(new CropPlan("-crop" + (crops.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), rect));
                }
            }
            return crops;
        }

        var panel = sidecar.TryGetProperty("panel", out var p) && p.ValueKind == JsonValueKind.Object ? BoundsOf(p) : null;
        var look = sidecar.TryGetProperty("look", out var l) && l.ValueKind == JsonValueKind.Object ? BoundsOf(l) : null;
        if ((panel ?? look) is not { } area) return [];
        return Clip(Grow(area, margin), frame) is { } closeup ? [new CropPlan("", closeup)] : [];
    }

    private static PixelRect Grow(PixelRect r, int by) => new(r.X - by, r.Y - by, r.Width + 2 * by, r.Height + 2 * by);

    private static PixelRect? Clip(PixelRect r, PixelRect frame)
    {
        var x0 = Math.Max(frame.X, r.X);
        var y0 = Math.Max(frame.Y, r.Y);
        var x1 = Math.Min(frame.X + frame.Width, r.X + r.Width);
        var y1 = Math.Min(frame.Y + frame.Height, r.Y + r.Height);
        return x1 <= x0 || y1 <= y0 ? null : new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>The "bounds" object of an element, when all four numbers are present.</summary>
    private static PixelRect? BoundsOf(JsonElement element)
    {
        if (!element.TryGetProperty("bounds", out var b) || b.ValueKind != JsonValueKind.Object) return null;
        if (!TryInt(b, "x", out var x) || !TryInt(b, "y", out var y) || !TryInt(b, "width", out var w) || !TryInt(b, "height", out var h)) return null;
        return w <= 0 || h <= 0 ? null : new PixelRect(x, y, w, h);
    }

    private static bool TryInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value);
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
