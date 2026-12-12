using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Panel;

/// <summary>
/// One region of a panel for the second reader. <see cref="Region"/> is in the read frame's pixels; nothing outside it
/// is read. <see cref="KeepColour"/> keeps the crop's colours (the badge, whose text sits on a coloured fill);
/// otherwise the crop is turned into its panel ink (see <see cref="PanelLocator.Ink"/>), stretched to white on black.
/// </summary>
public sealed record PanelOcrItem(PixelRect Region, bool KeepColour = false);

/// <summary>The panel's second reader: the text of each item, in order ("" for nothing read). Never throws.</summary>
public interface IPanelTextSource
{
    /// <summary>False when the recogniser could not be created.</summary>
    bool Available { get; }

    /// <summary>Why it is unavailable or failing; null when all is well.</summary>
    string? Warning { get; }

    /// <summary>The text read in each item's region, one entry per item.</summary>
    IReadOnlyList<string> Read(Frame f, IReadOnlyList<PanelOcrItem> items);
}
