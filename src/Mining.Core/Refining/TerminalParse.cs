namespace Mining.Core.Refining;

/// <summary>
/// The refinery terminal's fields as the line model reads them, parsed: counts, amounts, percents, times, the workload
/// sentence, the refining method and the material. Every parser forgives the model's usual slips (O for 0, I or l for
/// 1, S for 5, B for 8, stray marks at the edges) and gives -1 or "" rather than guess. Materials come back in the
/// catalogue's names ("Copper", "Ice"); the inert part of a load as "Inert Materials".
/// </summary>
public static class TerminalParse
{
    public const string InertMaterials = "Inert Materials";

    /// <summary>The refining methods, as the terminal names them.</summary>
    public static IReadOnlyList<string> Methods { get; } =
    [
        "Dinyx Solventation", "Ferron Exchange", "Pyrometric Chromalysis", "Thermonatic Deposition", "Electrostarolysis",
        "Gaskin Process", "Kazen Winnowing", "Cormack Method", "XCR Reaction",
    ];

    /// <summary>What a refinery takes, as SETUP writes it.</summary>
    internal static IReadOnlyList<string> RefineryMaterials { get; } =
    [
        "Agricium (Ore)", "Aluminum (Ore)", "Aslarite (Raw)", "Beryl (Raw)", "Bexalite (Raw)", "Borase (Ore)",
        "Construction Rubble", "Construction Salvage", "Copper (Ore)", "Corundum (Raw)", "Gold (Ore)", "Hephaestanite",
        "Iron (Ore)", "Laranite (Raw)", "Lindinium (Ore)", "Ouratite (Raw)", "Quantainium (Raw)", "Quartz (Raw)", "Raw Ice",
        "Raw Silicon", "Riccite (Ore)", "Savrilium (Ore)", "Stileron (Ore)", "Taranite (Raw)", "Tin (Ore)", "Titanium (Ore)",
        "Torite (Ore)", "Tungsten (Ore)",
    ];

    /// <summary>The eight values each ore's quality comes out at.</summary>
    private static readonly Dictionary<string, int[]> OreBands = new(StringComparer.Ordinal)
    {
        ["Agricium"] = [346, 588, 667, 796, 852, 943, 971, 1000],
        ["Aluminium"] = [318, 511, 614, 783, 896, 919, 953, 1000],
        ["Aslarite"] = [287, 575, 602, 741, 854, 927, 963, 1000],
        ["Beryl"] = [324, 547, 677, 717, 860, 937, 955, 1000],
        ["Bexalite"] = [302, 597, 632, 756, 875, 941, 959, 1000],
        ["Borase"] = [359, 584, 676, 743, 892, 903, 976, 1000],
        ["Copper"] = [359, 593, 652, 742, 855, 917, 958, 1000],
        ["Corundum"] = [309, 504, 665, 793, 886, 904, 971, 1000],
        ["Gold"] = [264, 553, 644, 786, 864, 916, 959, 1000],
        ["Hephaestanite"] = [330, 572, 692, 758, 896, 916, 975, 1000],
        ["Ice"] = [322, 561, 659, 714, 873, 922, 966, 1000],
        ["Iron"] = [325, 521, 664, 710, 874, 907, 970, 1000],
        ["Laranite"] = [298, 510, 698, 707, 858, 910, 975, 1000],
        ["Lindinium"] = [305, 585, 618, 729, 853, 930, 954, 1000],
        ["Ouratite"] = [310, 523, 647, 779, 860, 912, 960, 1000],
        ["Quantainium"] = [344, 514, 669, 762, 852, 901, 974, 1000],
        ["Quartz"] = [330, 522, 641, 710, 899, 914, 969, 1000],
        ["Riccite"] = [325, 525, 671, 743, 870, 942, 965, 1000],
        ["Savrilium"] = [322, 580, 636, 776, 878, 905, 967, 1000],
        ["Silicon"] = [310, 510, 672, 782, 889, 926, 968, 1000],
        ["Stileron"] = [330, 517, 681, 747, 874, 947, 972, 1000],
        ["Taranite"] = [310, 525, 646, 718, 853, 925, 957, 1000],
        ["Tin"] = [340, 537, 664, 704, 880, 940, 964, 1000],
        ["Titanium"] = [295, 516, 622, 784, 866, 916, 959, 1000],
        ["Torite"] = [262, 528, 661, 785, 873, 944, 951, 1000],
        ["Tungsten"] = [363, 530, 662, 787, 858, 902, 964, 1000],
    };

    /// <summary>Letters only, upper case: "IRON (ORE)" is "IRONORE".</summary>
    public static string Letters(string? s)
    {
        var b = new System.Text.StringBuilder();
        foreach (var c in s ?? "")
            if (c < 0x80 && char.IsLetter(c)) b.Append(char.ToUpperInvariant(c));
        return b.ToString();
    }

    public static int EditDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>The edits that make <paramref name="a"/> a piece of <paramref name="b"/>, wherever in it.</summary>
    public static int PieceDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev.Min();
    }

    /// <summary>The digit a reader of words gives for a numeral it took for a letter.</summary>
    internal static char AsDigit(char c) => c switch
    {
        'O' or 'o' or 'D' or 'Q' => '0',
        'I' or 'l' or '|' or 'i' or 'L' => '1',
        'Z' or 'z' => '2',
        'S' or 's' => '5',
        'B' => '8',
        'G' => '6',
        _ => c,
    };

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    /// <summary>A whole number in a cell; -1 for "--" or anything but figures inside it.</summary>
    public static int ParseCount(string? input)
    {
        var s = input ?? "";
        static bool Edge(char c) => c >= 0x80 || !char.IsAsciiLetterOrDigit(c);
        int from = 0, to = s.Length;
        while (from < to && Edge(s[from])) from++;
        while (to > from && Edge(s[to - 1])) to--;
        var digits = new System.Text.StringBuilder();
        for (var i = from; i < to; i++)
        {
            var c = s[i];
            if (c is ' ' or ',') continue;
            var d = AsDigit(c);
            if (!IsAsciiDigit(d)) return -1;
            digits.Append(d);
        }
        if (digits.Length == 0 || digits.Length > 7) return -1;
        return int.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>An amount such as "194.00aUEC" or "26.65 cSCU": the number up to its unit; -1 for none.</summary>
    public static double ParseAmount(string? text)
    {
        var t = new System.Text.StringBuilder();
        foreach (var c in text ?? "")
        {
            if (c is ',' or ' ') continue;
            var d = AsDigit(c);
            if (IsAsciiDigit(d) || c == '.') t.Append(IsAsciiDigit(d) ? d : c);
            else if (t.Length > 0) break;
        }
        var s = t.ToString();
        if (s.Length == 0 || s == "." || s.Count(c => c == '.') > 1) return -1;
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1;
    }

    /// <summary>The figure right before the % sign; -1 for none.</summary>
    public static int ParsePercent(string? text)
    {
        var s = text ?? "";
        var sign = s.IndexOf('%');
        if (sign < 0) sign = s.IndexOf('％');
        if (sign < 0) return -1;
        var digits = "";
        for (var i = sign; i > 0; i--)
        {
            var c = s[i - 1];
            if (c == ' ' && digits.Length == 0) continue;
            var d = AsDigit(c);
            if (!IsAsciiDigit(d)) break;
            digits = d + digits;
        }
        if (digits.Length == 0 || digits.Length > 6) return -1;
        return int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The refinery's workload from its sentence: light 0, moderate 1, heavy 2, extreme 3; -1 for none.</summary>
    public static int WorkloadIn(string? text)
    {
        var t = Letters(text);
        bool Has(string word)
        {
            var n = word.Length;
            for (var len = n - 1; len <= n + 1; len++)
                for (var i = 0; i + len <= t.Length; i++)
                    if (EditDistance(t.Substring(i, len), word) <= 1) return true;
            return false;
        }
        // The workload's word first; the surcharge's size where the word was misread. "has an" is extreme's alone.
        if (Has("EXTREME") || t.Contains("ANEXT", StringComparison.Ordinal)) return 3;
        if (Has("HEAVY")) return 2;
        if (Has("LIGHT") || Has("NOSURCHARGE")) return 0;
        if (Has("MODERATEWORK")) return 1;
        if (Has("LARGESURCH")) return 3;
        if (Has("SMALLSURCH")) return 1;
        if (Has("MODERATESURCH")) return 2;
        if (Has("MODERATE")) return 1;
        return -1;
    }

    /// <summary>"7m 22s", "1h 2m 3s", "45s", "2d 3h" in seconds; -1 for anything else.</summary>
    public static int ParseTime(string? text)
    {
        int total = 0, value = -1, parts = 0;
        foreach (var c in text ?? "")
        {
            if (c == ' ') continue;
            var d = c is 'm' or 's' or 'h' or 'd' ? c : AsDigit(c);
            if (IsAsciiDigit(d))
            {
                value = (value < 0 ? 0 : value * 10) + (d - '0');
                if (value > 100000) return -1;
                continue;
            }
            if (value < 0) return -1;
            switch (d)
            {
                case 'd': total += value * 86400; break;
                case 'h': total += value * 3600; break;
                case 'm': total += value * 60; break;
                case 's': total += value; break;
                default: return -1;
            }
            value = -1;
            parts++;
        }
        return value >= 0 || parts == 0 ? -1 : total;
    }

    /// <summary>The refining method named, compared with as much of each name as was read; "" for none.</summary>
    public static string MethodIn(string? text)
    {
        var t = Letters(text);
        if (t.Length < 4) return "";
        var best = int.MaxValue;
        var name = "";
        foreach (var m in Methods)
        {
            var want = Letters(m);
            var d = EditDistance(t, t.Length < want.Length ? want[..Math.Min(want.Length, t.Length)] : want);
            if (d < best)
            {
                best = d;
                name = m;
            }
        }
        return best <= Math.Max(1, t.Length / 4) ? name : "";
    }

    /// <summary>
    /// The material a row names, in the catalogue's name; "" for a line that names none. Salvage's forms are matched by
    /// any ten letters in a row of their names, as SETUP scrolls them through the column and PROCESSING cuts them short.
    /// </summary>
    public static string MaterialIn(string? text, out bool inert)
    {
        inert = false;
        var t = Letters(text);
        if (t.Length < 3) return "";
        if (EditDistance(t, "INERTMATERIALS") <= 3 || EditDistance(t, "NERTMATERIALS") <= 2 || t.StartsWith("INERT", StringComparison.Ordinal))
        {
            inert = true;
            return InertMaterials;
        }
        if (t.Length >= 10)
        {
            (string Name, string Material)[] forms =
            [
                ("CONSTRUCTIONMATERIALS", "Construction Salvage"), ("CONSTRUCTIONSALVAGE", "Construction Salvage"),
                ("CONSTRUCTIONRUBBLE", "Construction Rubble"), ("CONSTRUCTIONPIECES", "Construction Pieces"),
            ];
            int best = int.MaxValue, other = int.MaxValue;
            var name = "";
            foreach (var f in forms)
            {
                var d = PieceDistance(t, f.Name);
                if (d < best)
                {
                    if (name.Length > 0 && name != f.Material) other = best;
                    best = d;
                    name = f.Material;
                }
                else if (name != f.Material)
                {
                    other = Math.Min(other, d);
                }
            }
            if (best <= (t.Length >= 15 ? 2 : 1) && other > best) return name;
        }
        // What comes out named for itself: PROCESSING lists raw ice as PRESSURIZED ICE, raw silicon as SILICON.
        foreach (var (want, material) in new[] { ("PRESSURIZEDICE", "Raw Ice"), ("SILICON", "Raw Silicon") })
            if (EditDistance(t, want) <= Math.Max(1, want.Length / 5)) return CatalogueName(material);
        var least = int.MaxValue;
        var found = "";
        foreach (var material in RefineryMaterials)
        {
            var paren = material.IndexOf(" (", StringComparison.Ordinal);
            var bare = paren >= 0 ? material[..paren] : material;
            foreach (var want in new[] { Letters(material), Letters(bare) })
            {
                var d = EditDistance(t, want);
                if (d < least)
                {
                    least = d;
                    found = material;
                }
            }
        }
        return least <= Math.Max(1, t.Length / 5) ? CatalogueName(found) : "";
    }

    /// <summary>"Copper (Ore)" is "Copper", "Raw Ice" is "Ice": the catalogue's names; salvage keeps its own.</summary>
    internal static string CatalogueName(string material)
    {
        if (material == "Raw Ice") return "Ice";
        if (material == "Raw Silicon") return "Silicon";
        var paren = material.IndexOf(" (", StringComparison.Ordinal);
        return paren >= 0 ? material[..paren] : material;
    }

    public static bool IsSalvage(string material) =>
        material is "Construction Salvage" or "Construction Rubble" or "Construction Pieces";

    /// <summary>Whether <paramref name="quality"/> is one its ore comes in (true for what has no bands, such as salvage).</summary>
    public static bool QualityFits(string material, int quality)
    {
        var ore = CatalogueName(material);
        if (ore == "Aluminum") ore = "Aluminium";
        return !OreBands.TryGetValue(ore, out var bands) || bands.Contains(quality);
    }
}
