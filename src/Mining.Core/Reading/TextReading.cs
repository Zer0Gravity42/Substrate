using Mining.Core.Pipeline;

namespace Mining.Core.Reading;

/// <summary>One recognised line of text; <see cref="Bounds"/> are in the coordinates of the frame that was read.</summary>
public sealed record OcrLine(string Text, PixelRect Bounds);

/// <summary>
/// Preprocessing preset applied to the crop before recognition (measured in the font spike).
/// <list type="bullet">
/// <item><see cref="Tag"/>: grey, 3x upscale, padding (tag text: about 2 ms per crop).</item>
/// <item><see cref="Panel"/>: 3x upscale in colour, padding (best overall token recall on the 6 measured panel crops).</item>
/// </list>
/// </summary>
public enum OcrPrep { Tag, Panel }

/// <summary>
/// A text reader that does not depend on the ship's HUD font (the second, independent reader). Declared here, beside
/// <see cref="IPingReader"/>, so the readers that combine it with template matching (Mining.Reader) need no WinRT
/// reference; the Windows implementation is <c>Mining.Reader.Ocr.OcrTextReader</c>.
/// </summary>
public interface ITextReader
{
    /// <summary>False when the recogniser could not be created (language not installed, OCR missing).</summary>
    bool Available { get; }

    /// <summary>Why the reader is unavailable or is currently failing, for display; null when all is well.</summary>
    string? Warning { get; }

    /// <summary>
    /// Recognises the text in <paramref name="region"/> of <paramref name="f"/> (clipped to the frame).
    /// Synchronous; never throws: on any failure it returns an empty list.
    /// </summary>
    IReadOnlyList<OcrLine> ReadLines(Frame f, PixelRect region, OcrPrep prep);
}
