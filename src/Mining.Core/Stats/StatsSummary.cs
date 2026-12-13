using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mining.Core.Ores;

namespace Mining.Core.Stats;

/// <summary>
/// The app's side of a summary: its version, the Windows version, the number of monitors, the Windows display scale, the
/// options the player has on (theme, price source, break mode), and the player's career: the rank number and the codes of
/// the achievements earned, and whether the Discord link and the profile card are on. These go with every summary but never make one due on their own.
/// </summary>
public sealed record StatsEnvironment(string AppVersion, string Windows, int Monitors, double DisplayScale, string Palette, string PriceSource, string BreakMode,
    int CareerRank = 0, IReadOnlyList<string>? CareerAchievements = null, bool DiscordLinked = false, bool DiscordPresence = false)
{
    /// <summary>The environment with the options read from the settings.</summary>
    public static StatsEnvironment From(Config.Settings s, string appVersion, string windows, int monitors, double displayScale)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new StatsEnvironment(appVersion, windows, monitors, displayScale, s.Theme, s.PriceMode.ToString(),
            s.BreakMode switch { Loadout.BreakMode.Crew => "crew", Loadout.BreakMode.Auto => "auto", _ => "solo" });
    }
}

/// <summary>
/// Builds the one JSON document a shared summary is. Pure. Every text field is checked against a short list of safe
/// characters (letters, digits, space, dot, brackets, plus, minus) and dropped when it does not fit, so a path, an email
/// address or a player handle in "Player[...]" form can never get through; ore names must be catalog names. Days are
/// yyyy-MM-dd only. The server checks the same shape (server/upload-worker).
/// </summary>
public static partial class StatsSummary
{
    public const int SchemaVersion = 2;

    /// <summary>The server's limit for one summary.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>Kept under <see cref="MaxBytes"/> with room to spare.</summary>
    private const int TargetBytes = 240 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9 ._()+-]{1,64}$")]
    private static partial Regex SafeText();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DayText();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex ShipText();

    [GeneratedRegex(@"^[0-9a-f]{32}$")]
    private static partial Regex IdText();

    [GeneratedRegex(@"^a(0[1-9]|[12][0-9]|30)$")]
    private static partial Regex CareerCode();

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    /// <summary>
    /// The summary of <paramref name="buffer"/> as compact JSON, trimmed to fit the server's limit: route places first, then
    /// refinery rows, then rocks, then pings. What was left out is counted in the summary.
    /// </summary>
    public static string Build(ShareBuffer buffer, StatsEnvironment env, string? installId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(env);
        var rocks = buffer.Rocks.ToList();
        var pings = buffer.Pings.ToList();
        var rows = buffer.RefineryRows.ToList();
        var routes = RouteDays(buffer, out var placesLeftOut);
        var leftOut = buffer.RocksLeftOut;
        var rowsLeftOut = buffer.RefineryRowsLeftOut;
        while (true)
        {
            var json = Node(buffer, rocks, leftOut, pings, rows, rowsLeftOut, routes, placesLeftOut, env, installId, nowUtc).ToJsonString();
            if (Encoding.UTF8.GetByteCount(json) <= TargetBytes || (rocks.Count == 0 && pings.Count == 0 && rows.Count == 0 && routes.Count == 0)) return json;
            if (routes.Count > 0)
            {
                // The oldest day's places go first.
                var drop = Math.Max(1, routes.Sum(r => r.Places.Count) / 10);
                while (drop > 0 && routes.Count > 0)
                {
                    var take = Math.Min(drop, routes[0].Places.Count);
                    routes[0].Places.RemoveRange(0, take);
                    placesLeftOut += take;
                    drop -= take;
                    if (routes[0].Places.Count == 0) routes.RemoveAt(0);
                }
            }
            else if (rows.Count > 0)
            {
                var drop = Math.Max(1, rows.Count / 10);
                rows.RemoveRange(rows.Count - drop, drop);
                rowsLeftOut += drop;
            }
            else if (rocks.Count > 0)
            {
                var drop = Math.Max(1, rocks.Count / 10);
                rocks.RemoveRange(rocks.Count - drop, drop);
                leftOut += drop;
            }
            else
            {
                pings.RemoveRange(pings.Count - Math.Max(1, pings.Count / 10), Math.Max(1, pings.Count / 10));
            }
        }
    }

    /// <summary>One day of a route: the places in the order they were flown to.</summary>
    private sealed record RouteDay(string Day, List<string> Places);

    /// <summary>
    /// The buffer's routes as sent: valid days only (the newest <see cref="ShareBuffer.MaxRouteDays"/>), valid place names only,
    /// at most <see cref="ShareBuffer.MaxRoutePlaces"/> a day. <paramref name="leftOut"/> counts the places not sent.
    /// </summary>
    private static List<RouteDay> RouteDays(ShareBuffer buffer, out int leftOut)
    {
        leftOut = buffer.RoutePlacesLeftOut;
        var days = new List<RouteDay>();
        foreach (var (day, places) in buffer.Routes.Where(r => r.Key is not null && DayText().IsMatch(r.Key)).OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var valid = (places ?? []).Select(Logging.GameLogRoute.Place).Where(p => p is not null).Select(p => p!).ToList();
            leftOut += (places?.Count ?? 0) - valid.Count + Math.Max(0, valid.Count - ShareBuffer.MaxRoutePlaces);
            if (valid.Count > 0) days.Add(new RouteDay(day, valid.Take(ShareBuffer.MaxRoutePlaces).ToList()));
        }
        while (days.Count > ShareBuffer.MaxRouteDays)
        {
            leftOut += days[0].Places.Count;
            days.RemoveAt(0);
        }
        return days;
    }

    /// <summary>The same summary laid out for reading (the "Show what would be sent" window).</summary>
    public static string Indented(string json) => JsonNode.Parse(json)!.ToJsonString(Pretty);

    private static JsonObject Node(ShareBuffer b, List<RockRecord> rocks, int leftOut, List<PingCount> pings, List<Refining.LedgerEntry> rows, int rowsLeftOut,
        List<RouteDay> routes, int placesLeftOut, StatsEnvironment env, string? installId, DateTime nowUtc)
    {
        var screen = b.ScreenWidth > 0 && b.ScreenHeight > 0 ? $"{b.ScreenWidth}x{b.ScreenHeight}" : null;
        return new JsonObject
        {
            ["schema"] = SchemaVersion,
            ["installId"] = installId is not null && IdText().IsMatch(installId) ? installId : null,
            ["day"] = Day(nowUtc),
            ["app"] = new JsonObject
            {
                ["version"] = Safe(env.AppVersion),
                ["windows"] = Safe(env.Windows),
                ["screen"] = screen,
                ["uiScale"] = Num(env.DisplayScale, 2),
                ["monitors"] = env.Monitors >= 0 ? env.Monitors : null,
                ["gameBuild"] = Digits(b.GameBuild),
                ["capture"] = b.Capture is "wgc" or "gdi" ? b.Capture : null,
            },
            ["usage"] = new JsonObject
            {
                ["sessions"] = b.Sessions,
                ["minutes"] = b.SessionMinutes,
                ["openedDays"] = new JsonArray(b.OpenedDays.Where(d => d is not null && DayText().IsMatch(d)).Distinct().Order(StringComparer.Ordinal)
                    .TakeLast(ShareBuffer.MaxOpenedDays).Select(d => (JsonNode?)d).ToArray()),
                ["pages"] = Counts(b.Pages.Take(ShareBuffer.MaxPages).Select(p => (p.Key, (long)p.Value))),
                ["options"] = new JsonObject
                {
                    ["palette"] = Safe(env.Palette),
                    ["priceSource"] = Safe(env.PriceSource),
                    ["breakMode"] = Safe(env.BreakMode),
                },
            },
            ["rocks"] = new JsonArray(rocks.Take(ShareBuffer.MaxRocks).Where(r => r is not null && DayText().IsMatch(r.Day ?? "")).Select(Rock).ToArray()),
            ["rocksLeftOut"] = leftOut,
            ["pings"] = new JsonArray(pings.Take(ShareBuffer.MaxPingRows).Where(p => DayText().IsMatch(p.Day ?? "") && Safe(p.State) is not null)
                .Select(p => (JsonNode?)new JsonObject
                {
                    ["day"] = p.Day,
                    ["signature"] = p.Signature,
                    ["state"] = Safe(p.State),
                    ["ore"] = p.Ore is null ? null : OreName(p.Ore),
                    ["count"] = p.Count,
                    ["n"] = p.N,
                }).ToArray()),
            ["reader"] = new JsonArray(b.Reader.Take(ShareBuffer.MaxReaderRows).Select(r => (JsonNode?)new JsonObject
            {
                ["hud"] = Safe(r.Hud),
                ["fov"] = r.Fov,
                ["height"] = r.Height,
                ["mode"] = Safe(r.Mode),
                ["attempted"] = r.Attempted,
                ["succeeded"] = r.Succeeded,
                ["unclear"] = r.Unclear,
                ["reasons"] = Counts(r.Reasons.Select(p => (p.Key, p.Value))),
            }).ToArray()),
            ["loadouts"] = new JsonArray(b.Loadouts.Take(ShareBuffer.MaxLoadoutRows).Where(l => DayText().IsMatch(l.Day ?? "")).Select(l => (JsonNode?)new JsonObject
            {
                ["day"] = l.Day,
                ["ship"] = Safe(l.Ship),
                ["heads"] = Names(l.Heads),
                ["modules"] = Names(l.Modules),
                ["gadget"] = Safe(l.Gadget),
                ["n"] = l.N,
            }).ToArray()),
            ["refinery"] = new JsonObject { ["added"] = b.RefineryAdded, ["completed"] = b.RefineryCompleted },
            ["refineryRows"] = new JsonArray(rows.Take(ShareBuffer.MaxRefineryRows).Where(r => r is not null && DayText().IsMatch(r.Day ?? "")).Select(RefineryRow).ToArray()),
            ["refineryRowsLeftOut"] = rowsLeftOut,
            ["resources"] = new JsonArray(b.Resources.Take(ShareBuffer.MaxResourceRows).Where(r => r is not null && DayText().IsMatch(r.Day ?? "") && r.Scu >= 0)
                .Select(r => (JsonNode?)new JsonObject { ["day"] = r.Day, ["material"] = OreName(r.Material), ["scu"] = Num(r.Scu, 2) }).ToArray()),
            ["routes"] = new JsonArray(routes.Select(r => (JsonNode?)new JsonObject
            {
                ["day"] = r.Day,
                ["places"] = new JsonArray(r.Places.Select(p => (JsonNode?)p).ToArray()),
            }).ToArray()),
            ["routePlacesLeftOut"] = placesLeftOut,
            ["career"] = new JsonObject
            {
                ["ranksReached"] = Math.Clamp(env.CareerRank, 0, Career.CareerRules.Ranks.Count),
                ["achievements"] = new JsonArray((env.CareerAchievements ?? []).Where(c => c is not null && CareerCode().IsMatch(c)).Distinct()
                    .Order(StringComparer.Ordinal).Select(c => (JsonNode?)c).ToArray()),
            },
            ["usageDays"] = new JsonArray(b.UsageDays.Take(ShareBuffer.MaxUsageDays).Where(u => u is not null && DayText().IsMatch(u.Day ?? "")).OrderBy(u => u.Day, StringComparer.Ordinal)
                .Select(u => (JsonNode?)new JsonObject { ["day"] = u.Day, ["minutes"] = Math.Max(0, u.Minutes), ["sessions"] = Math.Max(0, u.Sessions), ["gameMinutes"] = Math.Max(0, u.GameMinutes) }).ToArray()),
            ["shipMinutes"] = new JsonArray(b.ShipMinutes.Take(ShareBuffer.MaxShipRows).Where(r => r is not null && DayText().IsMatch(r.Day ?? "") && r.Ship is not null && ShipText().IsMatch(r.Ship))
                .Select(r => (JsonNode?)new JsonObject { ["day"] = r.Day, ["ship"] = r.Ship, ["minutes"] = Math.Max(0, r.Minutes) }).ToArray()),
            ["economy"] = new JsonObject { ["priceLookups"] = Math.Max(0, b.PriceLookups), ["priceFailures"] = Math.Max(0, b.PriceFailures) },
            ["features"] = new JsonObject
            {
                ["hotkeys"] = Counts(b.Hotkeys.Take(ShareBuffer.MaxHotkeyNames).Select(p => (p.Key, (long)p.Value))),
                ["settingsChanged"] = Counts(b.SettingsChanged.Take(ShareBuffer.MaxSettingNames).Select(p => (p.Key, (long)p.Value))),
            },
            ["updater"] = new JsonObject { ["noticeShown"] = b.UpdateNoticeShown, ["accepted"] = b.UpdateAccepted, ["failed"] = b.UpdateFailed },
            ["discord"] = new JsonObject
            {
                ["linked"] = env.DiscordLinked,
                ["presence"] = env.DiscordPresence,
                ["events"] = Counts(b.AccountEvents.Take(ShareBuffer.MaxAccountEvents).Select(p => (p.Key, (long)p.Value))),
            },
            ["crashes"] = new JsonArray(b.Crashes.Take(ShareBuffer.MaxCrashRows).Where(c => Safe(c.Type) is not null).Select(c => (JsonNode?)new JsonObject
            {
                ["type"] = Safe(c.Type),
                ["stack"] = c.Stack is not null && Regex.IsMatch(c.Stack, "^[0-9a-f]{16}$") ? c.Stack : null,
                ["n"] = c.N,
            }).ToArray()),
        };
    }

    private static JsonNode Rock(RockRecord r) => new JsonObject
    {
        ["day"] = r.Day,
        ["build"] = Digits(r.Build),
        ["system"] = r.System is "Stanton" or "Pyro" or "Nyx" ? r.System : null,
        ["ship"] = Safe(r.Ship),
        ["hud"] = Safe(r.Hud),
        ["ores"] = new JsonArray((r.Ores ?? []).Take(12).Select(o => (JsonNode?)new JsonObject
        {
            ["ore"] = OreName(o.Ore),
            ["pct"] = Num(o.Pct, 3),
            ["q"] = o.Quality,
        }).ToArray()),
        ["mass"] = Num(r.Mass, 1),
        ["resistance"] = Num(r.Resistance, 2),
        ["instability"] = Num(r.Instability, 2),
        ["scu"] = Num(r.Scu, 2),
        ["badge"] = Safe(r.Badge),
        ["ping"] = r.Ping,
        ["verdict"] = r.Verdict is "can" or "cannot" or "unsure" ? r.Verdict : null,
        ["breakMode"] = r.BreakMode is "solo" or "crew" or "auto" ? r.BreakMode : null,
        ["confident"] = r.Confident,
    };

    private static JsonNode RefineryRow(Refining.LedgerEntry e) => new JsonObject
    {
        ["day"] = e.Day,
        ["station"] = Safe(e.Station),
        ["method"] = Safe(e.Method),
        ["material"] = OreName(e.Material),
        ["quality"] = e.Quality is >= 0 and <= 1000 ? e.Quality : null,
        ["scuIn"] = NonNegative(Num(e.ScuIn, 2)),
        ["scuOut"] = NonNegative(Num(e.ScuOut, 2)),
        ["costAuec"] = NonNegative(Num(e.CostAuec, 0)),
        ["valueAuec"] = NonNegative(Num(e.ValueAuec, 0)),
        ["minutes"] = Math.Clamp(e.Minutes, 0, 100000),
        ["source"] = e.Typed ? "typed" : "terminal",
    };

    private static double? NonNegative(double? value) => value is >= 0 ? value : null;

    /// <summary>A catalog ore name, "Inert", or "Unknown".</summary>
    private static string OreName(string? name) =>
        name is "Inert" or "Unknown" ? name : name is not null && OreCatalog.Default.Find(name) is { } ore ? ore.Name : "Unknown";

    private static JsonArray Names(IEnumerable<string>? names) =>
        new((names ?? []).Select(Safe).Where(n => n is not null).Take(12).Select(n => (JsonNode?)n).ToArray());

    private static JsonObject Counts(IEnumerable<(string Key, long Value)> counts)
    {
        var o = new JsonObject();
        foreach (var (key, value) in counts)
            if (Safe(key) is { } k && !o.ContainsKey(k)) o[k] = value;
        return o;
    }

    private static string? Safe(string? text) => text is not null && SafeText().IsMatch(text) ? text : null;

    private static string? Digits(string? text) => text is not null && Regex.IsMatch(text, @"^\d{4,12}$") ? text : null;

    private static double? Num(double? value, int digits) =>
        value is { } v && double.IsFinite(v) ? Math.Round(v, digits, MidpointRounding.AwayFromZero) : null;

    private static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Where a player stands on sharing: off, on, or not yet shown the notice (nothing is gathered or sent until it was).</summary>
public enum SharingState { Off, NeedsNotice, On }

/// <summary>When summaries are made and how many may wait. Pure.</summary>
public static class StatsPolicy
{
    /// <summary>Version of the sharing text (the first-run notice and the consent window). Bump it when the text changes, so everyone is shown it again.</summary>
    public const int ConsentVersion = 4;

    /// <summary>
    /// Sharing is on by default after a first-run notice, and the player can turn it off. A player who said No or Never before
    /// (the offer was closed and sharing is off) stays off. Anyone who has not seen the current text, including someone who was
    /// on under an older one, needs the notice first: nothing is gathered or sent until it was shown.
    /// </summary>
    public static SharingState Decide(Config.Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.StatsNoticeAtRocks == -1 && !s.ShareStats) return SharingState.Off;
        if (s.ShareStatsConsentVersion != ConsentVersion) return SharingState.NeedsNotice;
        return s.ShareStats ? SharingState.On : SharingState.Off;
    }

    /// <summary>
    /// While the app runs, at most one new summary per this long. A pass at start-up sends what waited (anything gathered more
    /// than this long ago goes then), and closing the app sends what is new at once (<c>StatsService.FlushOnClose</c>).
    /// </summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>Summaries that may wait on this PC for the server; the oldest go first when there are more.</summary>
    public const int MaxQueued = 10;

    /// <summary>A new summary is due when there is something new and the last was made at least <see cref="Interval"/> ago.</summary>
    public static bool SummaryDue(DateTime? lastSummaryUtc, DateTime nowUtc, bool hasNew)
    {
        if (!hasNew) return false;
        if (lastSummaryUtc is not { } last || last > nowUtc) return true;
        return nowUtc - last >= Interval;
    }
}
