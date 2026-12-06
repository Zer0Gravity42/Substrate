using System.Globalization;
using System.Text;

namespace Mining.Core.Reading;

/// <summary>Identity keys for panel readings, shared by the alert engine, the session log and read confirmation.</summary>
public static class PanelKeys
{
    /// <summary>
    /// The rock a panel shows: mass, total SCU and every row (ore text, percent, quality). The panel's
    /// position on screen is left out, so HUD sway or a one-pixel rounding change is still the same rock.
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
              .Append((row.OreText ?? "").Trim().ToUpperInvariant()).Append(';')
              .Append(row.Percent.ToString("R", CultureInfo.InvariantCulture)).Append(';')
              .Append(row.Quality.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Everything the overlay and alerts use from a panel: <see cref="Rock"/> plus the badge.</summary>
    public static string Content(PanelReading panel) => $"{Rock(panel)}|{panel.Badge}";
}
