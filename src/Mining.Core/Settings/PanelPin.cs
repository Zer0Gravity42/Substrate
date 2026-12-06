using System.Text.Json;
using System.Text.Json.Serialization;
using Mining.Core.Reading;

namespace Mining.Core.Config;

/// <summary>
/// Where the overlay draws the close-up scan panel group on one monitor (the game's panel is a fixed HUD
/// element, so it is pinned once instead of following every read). Frame pixels of a
/// <see cref="FrameWidth"/> x <see cref="FrameHeight"/> frame: the panel's bounds (the grey pill), the first
/// composition row (from the left-most row edge to the right-most, i.e. to the game's number column; row i
/// is it moved down by i x <see cref="RowPitch"/>), and the difficulty badge (null = not read yet).
/// <see cref="FirstRow"/> is null only for a session-only pin taken from an unclear panel.
/// <see cref="PitchGuessed"/>: the pin was taken from a one-row panel, so its pitch is an estimate from the row
/// height that the first validated read with two or more rows replaces, once.
/// </summary>
public sealed record PanelPin(PixelRect Bounds, PixelRect? FirstRow, int RowPitch, PixelRect? Badge, int FrameWidth, int FrameHeight,
    bool PitchGuessed = false)
{
    /// <summary>A pin that can be saved and drawn: real rectangles, a row and a positive pitch, a frame size.</summary>
    [JsonIgnore]
    public bool IsUsable =>
        Real(Bounds) && FirstRow is { } row && Real(row) && RowPitch > 0
        && (Badge is not { } badge || Real(badge)) && FrameWidth > 0 && FrameHeight > 0;

    /// <summary>Row <paramref name="index"/>: the first row moved down by index x pitch (null without a first row).</summary>
    public PixelRect? Row(int index) =>
        FirstRow is { } row ? row with { Y = (int)Math.Clamp(row.Y + (long)index * RowPitch, int.MinValue, int.MaxValue) } : null;

    private static bool Real(PixelRect r) => r.Width > 0 && r.Height > 0;
}

/// <summary>
/// Where the overlay's single far-scan tag pop-up is drawn on one monitor: the game tag's rectangle when the
/// first read number was drawn there, in frame pixels of a <see cref="FrameWidth"/> x <see cref="FrameHeight"/>
/// frame. It never follows the game's tag afterwards; only edit mode moves the pop-up (its layout offsets).
/// </summary>
public sealed record FarTagPin(PixelRect Anchor, int FrameWidth, int FrameHeight)
{
    /// <summary>A pin that can be saved and drawn: a real rectangle and a frame size.</summary>
    [JsonIgnore]
    public bool IsUsable => Anchor.Width > 0 && Anchor.Height > 0 && FrameWidth > 0 && FrameHeight > 0;
}

/// <summary>
/// Reads a pin dictionary (<see cref="Settings.PanelPins"/>, <see cref="Settings.FarTagPins"/>) entry by entry:
/// an entry that is not a valid pin is left out instead of making the whole settings file invalid (unusable
/// ones are dropped when the store normalises).
/// </summary>
internal sealed class TolerantPinsConverter<TPin> : JsonConverter<Dictionary<string, TPin>> where TPin : class
{
    public override Dictionary<string, TPin> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var pins = new Dictionary<string, TPin>();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return pins;
        }

        using var document = JsonDocument.ParseValue(ref reader);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Object)
                continue;
            try
            {
                if (entry.Value.Deserialize<TPin>(options) is { } pin)
                    pins[entry.Name] = pin;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NotSupportedException)
            {
                // A hand-edited or damaged pin: ignored; the next validated panel read pins again.
            }
        }
        return pins;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, TPin> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (key, pin) in value)
        {
            if (key is null || pin is null)
                continue;
            writer.WritePropertyName(key);
            JsonSerializer.Serialize(writer, pin, options);
        }
        writer.WriteEndObject();
    }
}
