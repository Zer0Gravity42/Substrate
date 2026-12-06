using System.Text.Json;

namespace Mining.Reader.Eval;

/// <summary>A hand-labelled ping. Kind (case-insensitive): "number" (with Number), "salvage" (with Number) or "ship".</summary>
public sealed record ExpectedPing(string Kind, int? Number);

/// <summary>A hand-labelled composition row. Ore is the catalog name, or "Inert Materials".</summary>
public sealed record ExpectedRow(double Percent, string Ore, int Quality);

/// <summary>A hand-labelled close-up scan panel. Badge: "easy", "impossible" or as printed.</summary>
public sealed record ExpectedPanel(double MassKg, double TotalScu, string Badge, IReadOnlyList<ExpectedRow> Rows);

/// <summary>
/// The labels for one screenshot, stored as &lt;name&gt;.expected.json beside &lt;name&gt;.png.
/// Property names are camelCase (matched case-insensitively), e.g.
/// <c>{ "pings": [ { "kind": "number", "number": 3200 }, { "kind": "ship" } ],
///   "panel": { "massKg": 12000, "totalScu": 30.5, "badge": "easy",
///              "rows": [ { "percent": 40.0, "ore": "Bexalite", "quality": 512 } ] } }</c>.
/// "panel" may be omitted or null when no panel is on screen. "screenHeight" is the height of the
/// full game frame the PNG shows; omitted or null means the PNG's own height. "ship" names the
/// mining ship whose HUD the capture shows (e.g. "argo", "hyun"); omitted or null means the Argo
/// MOLE the templates were harvested from.
/// </summary>
public sealed record Expected(IReadOnlyList<ExpectedPing> Pings, ExpectedPanel? Panel, int? ScreenHeight = null, string? Ship = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static Expected Load(string path)
    {
        var e = JsonSerializer.Deserialize<Expected>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty.");
        // JSON may omit the lists; the records promise non-null ones.
        var panel = e.Panel is { } p ? p with { Rows = p.Rows ?? [] } : null;
        return e with { Pings = e.Pings ?? [], Panel = panel };
    }
}
