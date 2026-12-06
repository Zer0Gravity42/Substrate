using Mining.Reader.Templates;

namespace Mining.Reader.Ping;

public enum TagIcon { Unknown, Rock, Heat, Em }

/// <summary>
/// Names a tag's icon by its best icon template ("rock", "heat", "em"). The decision is on shape alone: the
/// icon mask (<see cref="TagCandidate.Icon"/>) holds the pixels that stand out from the tag's own box colour,
/// so the same rock pin drawn orange on the Argo's dark box and light grey on the Hyun's blue box gives the same
/// mask, and one template set serves every HUD colour. A part of an icon (a pin head whose base a label hides)
/// does not match a whole-icon template and stays Unknown.
/// </summary>
public static class TagIconClassifier
{
    /// <summary>Unknown when there is no icon template, the best one scores under <paramref name="floor"/>, or its name is not an icon name.</summary>
    public static (TagIcon Icon, double Score) Classify(bool[,] icon, TemplateSet icons, double floor)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentNullException.ThrowIfNull(icons);
        var best = icons.Best(icon, out var score);
        if (best is null || score < floor) return (TagIcon.Unknown, score);
        var kind = best.Name.ToLowerInvariant() switch
        {
            "rock" => TagIcon.Rock,
            "heat" => TagIcon.Heat,
            "em" => TagIcon.Em,
            _ => TagIcon.Unknown,
        };
        return (kind, score);
    }
}
