using System.Globalization;
using Mining.App.Themes;

namespace Mining.App.Tests;

public class ThemeContrastTests
{
    public static TheoryData<string> Ids()
    {
        var data = new TheoryData<string>();
        foreach (var t in ThemeManager.All) data.Add(t.Id);
        return data;
    }

    private static double Luminance(string hex)
    {
        static double Lin(int c)
        {
            var s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        var v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return 0.2126 * Lin((v >> 16) & 0xFF) + 0.7152 * Lin((v >> 8) & 0xFF) + 0.0722 * Lin(v & 0xFF);
    }

    private static double Distance(string a, string b)
    {
        static (int R, int G, int B) Rgb(string h)
        {
            var v = int.Parse(h.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return ((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
        }
        var (x, y) = (Rgb(a), Rgb(b));
        return Math.Sqrt(Math.Pow(x.R - y.R, 2) + Math.Pow(x.G - y.G, 2) + Math.Pow(x.B - y.B, 2));
    }

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Control_outlines_stand_off_the_card_and_the_field(string id)
    {
        var t = ThemeManager.Find(id).Tokens;
        Assert.True(Contrast(t["Edge"], t["Card"]) >= 3, $"{id}: Edge on Card {Contrast(t["Edge"], t["Card"]):F2}");
        Assert.True(Contrast(t["Edge"], t["Field"]) >= 3, $"{id}: Edge on Field {Contrast(t["Edge"], t["Field"]):F2}");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_accent_is_not_the_text_colour_and_reads_on_the_card(string id)
    {
        var t = ThemeManager.Find(id).Tokens;
        // Looks different from the text: far apart as colours (the old Graphite accent was off-white on off-white).
        Assert.True(Distance(t["Accent"], t["Text"]) >= 80, $"{id}: Accent vs Text {Distance(t["Accent"], t["Text"]):F0}");
        Assert.True(Contrast(t["Accent"], t["Card"]) >= 4.5, $"{id}: Accent on Card {Contrast(t["Accent"], t["Card"]):F2}");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void A_segment_button_label_reads_selected_resting_and_under_the_mouse(string id)
    {
        var t = ThemeManager.Find(id).Tokens;
        // Selected: OnAccent on the accent fill. Resting: Text on the Field. Hovered: Text on Raised.
        Assert.True(Contrast(t["OnAccent"], t["Accent"]) >= 4.5, $"{id}: OnAccent on Accent {Contrast(t["OnAccent"], t["Accent"]):F2}");
        Assert.True(Contrast(t["Text"], t["Field"]) >= 4.5, $"{id}: Text on Field {Contrast(t["Text"], t["Field"]):F2}");
        Assert.True(Contrast(t["Text"], t["Raised"]) >= 4.5, $"{id}: Text on Raised {Contrast(t["Text"], t["Raised"]):F2}");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_key_colour_follows_the_themes_accent(string id)
    {
        var t = ThemeManager.Find(id).Tokens;
        Assert.Equal(t["Accent"], t["Gold"]);
        Assert.Equal(t["Accent"], t["Seam"]);
        Assert.Equal(t["OnAccent"], t["OnGold"]);
    }

    [Fact]
    public void Graphite_gold_is_gold()
    {
        Assert.Equal("#FBC02D", ThemeManager.Find("graphite").Tokens["Accent"]);
    }
}
