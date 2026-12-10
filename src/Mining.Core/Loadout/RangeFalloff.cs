namespace Mining.Core.Loadout;

/// <summary>
/// How much of a head's power reaches a rock at a distance: all of it out to the head's optimal range, none from its maximum
/// range. The game files give only those two ranges, not the shape between them, so this takes a straight line, the simplest
/// thing that fits both; turret readings past a Hofstede-S2's optimal range fit it about as well as anything. This is the one
/// place to change once the shape is measured (one rock held at several distances on one head), and <see cref="MetresFor"/>
/// has to stay its inverse.
/// </summary>
public static class RangeFalloff
{
    /// <summary>The share of the head's power at this distance, 0 to 1.</summary>
    public static double Share(LaserHead head, double metres)
    {
        ArgumentNullException.ThrowIfNull(head);
        if (metres <= head.OptimalRange) return 1;
        if (metres >= head.MaxRange) return 0;
        var span = head.MaxRange - head.OptimalRange;
        return span <= 0 ? 1 : (head.MaxRange - metres) / span;
    }

    /// <summary>How far out the head still puts out this share of its power: its optimal range for a share of 1 or more.</summary>
    public static double MetresFor(LaserHead head, double share)
    {
        ArgumentNullException.ThrowIfNull(head);
        if (share >= 1) return head.OptimalRange;
        if (share <= 0) return head.MaxRange;
        return head.MaxRange - share * (head.MaxRange - head.OptimalRange);
    }
}
