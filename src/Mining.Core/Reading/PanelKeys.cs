using System.Globalization;
using System.Text;
using Mining.Core.Ores;

namespace Mining.Core.Reading;

/// <summary>Identity keys for panel readings, shared by the alert engine, the session log and read confirmation.</summary>
public static class PanelKeys
{
    /// <summary>
    /// The rock a panel shows: mass, total SCU and every row (ore, percent, quality). The panel's
    /// position on screen is left out, so HUD sway or a one-pixel rounding change is still the same rock. A row's ore is the
    /// catalogue's name for it, so one name read two ways is one rock: Quantainium's clipped red name snaps to QUANTAINIUM on
    /// one read and QUANTAINIUM (RAW) on the next, and each flip sounded CANNOT MINE again (owner, 2026-12-07).
    /// </summary>
    public static string Rock(PanelReading panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var sb = new StringBuilder();
        sb.Append(panel.MassKg?.ToString("R", CultureInfo.InvariantCulture) ?? "-").Append('|');
        sb.Append(panel.TotalScu?.ToString("R", CultureInfo.InvariantCulture) ?? "-");
        foreach (var row in panel.Rows ?? [])
        {
            sb.Append('|')
              .Append(OreOf(row.OreText)).Append(';')
              .Append(row.Percent.ToString("R", CultureInfo.InvariantCulture)).Append(';')
              .Append(row.Quality.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static string OreOf(string? printed)
    {
        var resolved = OreCatalog.Default.ResolvePanelName(printed ?? "");
        return resolved.Ore?.Name.ToUpperInvariant() ?? (resolved.IsInert ? "INERT" : (printed ?? "").Trim().ToUpperInvariant());
    }

    /// <summary>Everything the overlay and alerts use from a panel: <see cref="Rock"/> plus the badge.</summary>
    public static string Content(PanelReading panel) => $"{Rock(panel)}|{panel.Badge}";
}
