using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Overlay;

/// <summary>
/// Salvage: a salvage marker or a ground ROC or hand field (the number says which kinds it fits), drawn grey; never an ore and
/// never an alert.
/// Ship: a group of two or more adjacent signature tags (e.g. the targeted-ship strip), drawn as a grey
/// "SHIP" label above the group; its numbers are ignored, and it is never an ore, an alert or a log row.
/// </summary>
public enum TagKind { None, Resource, Target, Complex, ComplexTarget, Unsure, NoMatch, Salvage, Ship }

/// <summary>Text is "" for None.</summary>
public sealed record TagView(TagKind Kind, string Text);

public static class TagDecider
{
    private static readonly TagView NoTag = new(TagKind.None, "");

    /// <summary>
    /// Ore names are compared case-insensitively here; the set's own comparer is not relied on.
    /// </summary>
    public static TagView Decide(PingResult result, IReadOnlySet<string> targetOreNames)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(targetOreNames);

        switch (result.State)
        {
            case PingState.Match:
                var name = result.Candidates[0].Ore.Name;
                return new TagView(IsTarget(name, targetOreNames) ? TagKind.Target : TagKind.Resource, name);

            case PingState.Complex:
                var hasTarget = result.Candidates.Any(c => IsTarget(c.Ore.Name, targetOreNames));
                return new TagView(hasTarget ? TagKind.ComplexTarget : TagKind.Complex, "Complex");

            case PingState.Unclear:
                return new TagView(TagKind.Unsure, "Reading…");

            case PingState.NoMatch:
                return new TagView(TagKind.NoMatch, "No match");

            case PingState.Salvage:
                return new TagView(TagKind.Salvage, "Salvage");

            case PingState.Ground:
                return new TagView(TagKind.Salvage, GroundMatcher.TagText(result.Ground));

            case PingState.Ship:
                // The group's numbers are ignored: the label never depends on them or on the targets.
                return new TagView(TagKind.Ship, "Ship");

            default:
                return NoTag;
        }
    }

    private static bool IsTarget(string oreName, IReadOnlySet<string> targetOreNames)
    {
        foreach (var target in targetOreNames)
        {
            if (string.Equals(target, oreName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
