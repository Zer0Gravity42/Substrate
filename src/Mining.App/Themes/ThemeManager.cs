using System.Windows;
using System.Windows.Media;

namespace Mining.App.Themes;

/// <summary>One look for the app window: its name and colour tokens (hex).</summary>
public sealed record ThemeInfo(string Id, string Name, IReadOnlyDictionary<string, string> Tokens);

/// <summary>
/// The app window's themes: the owner's five palettes (docs/mockups/palettes, 2026-12-04) and two added later. Graphite Gold is the default.
/// A theme is a dictionary of brushes merged into the application's resources under fixed keys (Bg, Rail, Card, Raised,
/// Field, Line, Text, Muted, Accent, OnAccent, Seam, Focus, Good, Warn, Bad, Unsure, Gold, OnGold, Logo and the rarity
/// tiers Legendary, Epic, Rare, Uncommon, Common, Ground). Pages use them as DynamicResource, so a switch repaints at once.
/// </summary>
public static class ThemeManager
{
    public const string DefaultId = "graphite";

    private static ThemeInfo T(string id, string name, string bg, string rail, string card, string raised, string field, string line,
        string text, string muted, string accent, string onAccent, string focus, string good, string warn, string bad, string unsure,
        string legendary, string epic, string rare, string uncommon, string common, string ground, string logo) =>
        new(id, name, new Dictionary<string, string>
        {
            ["Bg"] = bg, ["Rail"] = rail, ["Card"] = card, ["Raised"] = raised, ["Field"] = field, ["Line"] = line,
            ["Text"] = text, ["Muted"] = muted, ["Accent"] = accent, ["OnAccent"] = onAccent, ["Seam"] = accent, ["Focus"] = focus,
            ["Edge"] = Edge(card, field, muted),
            ["Good"] = good, ["Warn"] = warn, ["Bad"] = bad, ["Unsure"] = unsure, ["Gold"] = accent, ["OnGold"] = onAccent,
            ["Legendary"] = legendary, ["Epic"] = epic, ["Rare"] = rare, ["Uncommon"] = uncommon, ["Common"] = common,
            ["Ground"] = ground, ["Logo"] = logo,
        });

    /// <summary>
    /// The outline of a control (text box, check box, drop-down): the field colour moved toward the muted text until it
    /// stands off both the card and the field at 3:1, so an empty box or an unchecked check box is still seen.
    /// </summary>
    internal static string Edge(string card, string field, string muted)
    {
        var (f, m) = (Rgb(field), Rgb(muted));
        for (var t = 0.30; t < 1.0; t += 0.02)
        {
            var c = (Mix(f.R, m.R, t), Mix(f.G, m.G, t), Mix(f.B, m.B, t));
            var hex = $"#{c.Item1:X2}{c.Item2:X2}{c.Item3:X2}";
            if (Contrast(hex, card) >= 3.05 && Contrast(hex, field) >= 3.05) return hex;
        }
        return muted;

        static int Mix(int a, int b, double t) => (int)Math.Round(a + (b - a) * t);
    }

    private static (int R, int G, int B) Rgb(string hex)
    {
        var v = int.Parse(hex.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return ((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
    }

    private static double Luminance(string hex)
    {
        static double Lin(int c)
        {
            var s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        var (r, g, b) = Rgb(hex);
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Every theme, the default first.</summary>
    public static IReadOnlyList<ThemeInfo> All { get; } =
    [
        T("graphite", "Graphite Gold", "#121212", "#0C0C0C", "#1A1A1B", "#242426", "#1F1F21", "#333336", "#ECECEC", "#9D9DA4",
            "#FBC02D", "#1A1405", "#FFFFFF", "#66BB6A", "#F2A65A", "#EF6F6C", "#90CAF9",
            "#FF8A1F", "#B47CFF", "#4DA0FF", "#7BC74D", "#E8E8E8", "#94949A", "#ECECEC"),
        T("lilac", "Lilac", "#15161B", "#101115", "#1D1F26", "#262935", "#23252E", "#343745", "#DCE0EA", "#9096A7",
            "#A9A3F7", "#18153A", "#A9A3F7", "#5FC08C", "#E2B65A", "#EC7480", "#8EC5E8",
            "#F5973A", "#C58AF9", "#5AA2F8", "#8CCF52", "#E3E6EC", "#9298A6", "#ECECEC"),
        T("foundry", "Foundry", "#161412", "#100E0C", "#1F1C18", "#29251F", "#24201B", "#3B352D", "#EEE7DC", "#A69A8A",
            "#E0906A", "#200F06", "#F2B48F", "#79C28A", "#EDB95A", "#F0707A", "#9CC5E0",
            "#FF8A1C", "#C08AF5", "#5EA4F5", "#96CC57", "#E6E1D8", "#A09686", "#EEE7DC"),
        T("deepspace", "Deep Space", "#0D1118", "#090C12", "#141A23", "#1C2430", "#18202A", "#29333F", "#DDE6F1", "#8E9BAE",
            "#5CCFE6", "#03161C", "#5CCFE6", "#5FCB94", "#E7BB5E", "#F27A87", "#C4B5FD",
            "#FF9B3F", "#B98CFF", "#5596FF", "#88D45C", "#E3EAF3", "#8996A8", "#DDE6F1"),
        T("steel", "Steel", "#131518", "#0E1012", "#1B1E22", "#24282D", "#202327", "#33383F", "#E4E7EB", "#989FA9",
            "#9DB8D6", "#0F1925", "#9DB8D6", "#6DC391", "#E0B860", "#E87878", "#B9AEEB",
            "#FF9433", "#BC86F7", "#4C98FF", "#84CC52", "#E4E7EB", "#969CA6", "#E4E7EB"),
        // Added 2026-12-07 at the owner's ask: a jade green and an ember orange, each on a ground tinted toward it.
        T("verdant", "Verdant", "#101513", "#0B0F0D", "#17201C", "#1F2A25", "#1B2420", "#2C3A34", "#E2EDE7", "#93A69C",
            "#4FD1A5", "#05211A", "#4FD1A5", "#9AD25E", "#E8B95C", "#EE7579", "#93C3EE",
            "#FF9330", "#BE8AF7", "#56A0FA", "#8ACC55", "#E4EBE7", "#919F98", "#E2EDE7"),
        T("ember", "Ember", "#151110", "#0F0C0B", "#1F1916", "#29211D", "#241D19", "#3A2F2A", "#F0E6E0", "#A8978E",
            "#FF7A45", "#2A0E03", "#FFA27D", "#6FC48C", "#F0C060", "#E9607E", "#98C3EA",
            "#FFB02E", "#C38BF6", "#5DA2F6", "#8DCB55", "#E8E1DC", "#A1928A", "#F0E6E0"),
    ];

    /// <summary>The theme of an id, or the default for an unknown or blank one.</summary>
    public static ThemeInfo Find(string? id) =>
        All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>The brushes of a theme, frozen, as a dictionary to merge.</summary>
    public static ResourceDictionary Brushes(ThemeInfo theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var d = new ResourceDictionary();
        foreach (var (key, hex) in theme.Tokens)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            d[key] = brush;
        }
        // The accent as a colour too, for effects (the update notice glow) that take a colour rather than a brush.
        if (theme.Tokens.TryGetValue("Accent", out var accent))
            d["AccentColor"] = (Color)ColorConverter.ConvertFromString(accent);
        d[ThemeMarker] = theme.Id;
        return d;
    }

    private const string ThemeMarker = "ThemeId";

    /// <summary>The id of the theme now in <paramref name="resources"/>, or null.</summary>
    public static string? Current(ResourceDictionary resources) =>
        resources.MergedDictionaries.FirstOrDefault(m => m.Contains(ThemeMarker))?[ThemeMarker] as string;

    /// <summary>Puts a theme into <paramref name="resources"/> (the application's), replacing the one there.</summary>
    public static void Apply(ResourceDictionary resources, string? id)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var theme = Brushes(Find(id));
        var old = resources.MergedDictionaries.FirstOrDefault(m => m.Contains(ThemeMarker));
        if (old is not null)
            resources.MergedDictionaries[resources.MergedDictionaries.IndexOf(old)] = theme;
        else
            resources.MergedDictionaries.Insert(0, theme);
    }

    /// <summary>Puts a theme into the running application's resources; nothing without an application (tests).</summary>
    public static void Apply(string? id)
    {
        if (Application.Current is { } app)
            Apply(app.Resources, id);
    }
}
