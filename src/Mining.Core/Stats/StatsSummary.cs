using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mining.Core.Ores;

namespace Mining.Core.Stats;

/// <summary>
/// The app's side of a summary: its version, the Windows version, the number of monitors, the Windows display scale, and
/// the options the player has on (theme, price source, break mode).
/// </summary>
public sealed record StatsEnvironment(string AppVersion, string Windows, int Monitors, double DisplayScale, string Palette, string PriceSource, string BreakMode)
{
    /// <summary>The environment with the options read from the settings.</summary>
    public static StatsEnvironment From(Config.Settings s, string appVersion, string windows, int monitors, double displayScale)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new StatsEnvironment(appVersion, windows, monitors, displayScale, s.Theme, s.PriceMode.ToString(),
            s.BreakMode == Loadout.BreakMode.Crew ? "crew" : "solo");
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
    public const int SchemaVersion = 1;

    /// <summary>The server's limit for one summary.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>Kept under <see cref="MaxBytes"/> with room to spare.</summary>
    private const int TargetBytes = 240 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9 ._()+-]{1,64}$")]
    private static partial Regex SafeText();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DayText();

    [GeneratedRegex(@"^[0-9a-f]{32}$")]
    private static partial Regex IdText();

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    /// <summary>The summary of <paramref name="buffer"/> as compact JSON, trimmed (rocks, then pings) to fit the server's limit.</summary>
    public static string Build(ShareBuffer buffer, StatsEnvironment env, string? installId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(env);
        var rocks = buffer.Rocks.ToList();
        var pings = buffer.Pings.ToList();
        var leftOut = buffer.RocksLeftOut;
        while (true)
        {
            var json = Node(buffer, rocks, leftOut, pings, env, installId, nowUtc).ToJsonString();
            if (Encoding.UTF8.GetByteCount(json) <= TargetBytes || (rocks.Count == 0 && pings.Count == 0)) return json;
            if (rocks.Count > 0)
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

    /// <summary>The same summary laid out for reading (the "Show what would be sent" window).</summary>
    public static string Indented(string json) => JsonNode.Parse(json)!.ToJsonString(Pretty);

    private static JsonObject Node(ShareBuffer b, List<RockRecord> rocks, int leftOut, List<PingCount> pings, StatsEnvironment env, string? installId, DateTime nowUtc)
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
            ["updater"] = new JsonObject { ["noticeShown"] = b.UpdateNoticeShown, ["accepted"] = b.UpdateAccepted, ["failed"] = b.UpdateFailed },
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
        ["breakMode"] = r.BreakMode is "solo" or "crew" ? r.BreakMode : null,
        ["confident"] = r.Confident,
    };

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

/// <summary>When summaries are made and how many may wait. Pure.</summary>
public static class StatsPolicy
{
    /// <summary>Version of the sharing consent text. Bump it when the text changes, so everyone is asked again.</summary>
    public const int ConsentVersion = 1;

    /// <summary>At most one new summary per this long.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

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
