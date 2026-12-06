using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mining.Reader.Panel.Shape;

/// <summary>How a panel writes its numerals, in size-1 units.</summary>
public sealed record PanelFont(double DigitH, double Above, double Advance, double StopAdvance, double PctAdvance, double FirstCentre);

/// <summary>
/// One panel layout: the HUD and seat a label-column shape stands for, how its column is searched, and where its figures
/// stand, in size-1 units from the anchor (the labels' left edge, the MASS label's top). Loaded from panel-layouts.json.
/// </summary>
public sealed record PanelShapeLayout(
    char Letter, string Name, PanelInk Ink, IReadOnlyList<double> Sizes, double Bar,
    double ValueDx, double Pitch, double FirstBottom, double Shear, PanelFont Font,
    double LabelsCx, double LabelsCy, (double X, double Y)? Comp, (double X, double Y)? Scu, (double X, double Y)? Volume)
{
    /// <summary>Where row r's figure starts (x) and where its numerals' bottom is (y), in units from the anchor.</summary>
    public (double X, double Bottom) Figure(int row) => (ValueDx + Shear * row, FirstBottom + Pitch * row);
}

/// <summary>The layout table and the shared places (rock list, ore name).</summary>
public sealed class PanelLayouts
{
    public required double Inset { get; init; }
    public required double Trial { get; init; }
    public required (double Left, double Right, double Top, double Bottom) RockList { get; init; }
    public required (double Left, double Top, double Width, double Height) OreName { get; init; }
    public required IReadOnlyDictionary<char, PanelShapeLayout> ByLetter { get; init; }

    private static readonly Lazy<PanelLayouts> _default = new(() =>
    {
        using var s = typeof(PanelLayouts).Assembly.GetManifestResourceStream("Mining.Reader.Panel.Shape.panel-layouts.json")
            ?? throw new InvalidOperationException("panel-layouts.json is not embedded");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    });

    /// <summary>The table shipped with the reader.</summary>
    public static PanelLayouts Default => _default.Value;

    public static PanelLayouts Parse(string json)
    {
        var doc = JsonSerializer.Deserialize<Doc>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("empty layout table");
        var fonts = doc.Fonts.ToDictionary(kv => kv.Key,
            kv => new PanelFont(kv.Value.DigitH, kv.Value.Above, kv.Value.Advance, kv.Value.StopAdvance, kv.Value.PctAdvance, kv.Value.FirstCentre));
        static (double, double)? Pair(double[]? p) => p is [var x, var y] ? (x, y) : null;
        var layouts = doc.Layouts.Select(l => new PanelShapeLayout(
            l.Letter[0], l.Name, Enum.Parse<PanelInk>(l.Ink), l.Sizes, l.Bar,
            l.ValueDx, l.Pitch, l.FirstBottom, l.Shear, fonts[l.Font], l.LabelsCx, l.LabelsCy,
            Pair(l.Comp), Pair(l.Scu), Pair(l.Volume))).ToDictionary(l => l.Letter);
        return new PanelLayouts
        {
            Inset = doc.Inset,
            Trial = doc.Trial,
            RockList = (doc.RockList.Left, doc.RockList.Right, doc.RockList.Top, doc.RockList.Bottom),
            OreName = (doc.OreName.Left, doc.OreName.Top, doc.OreName.Width, doc.OreName.Height),
            ByLetter = layouts,
        };
    }

    private sealed class Doc
    {
        public double Inset { get; set; }
        public double Trial { get; set; }
        public Box RockList { get; set; } = new();
        public Box OreName { get; set; } = new();
        public Dictionary<string, FontDoc> Fonts { get; set; } = [];
        public List<LayoutDoc> Layouts { get; set; } = [];
    }

    private sealed class Box
    {
        public double Left { get; set; }
        public double Right { get; set; }
        public double Top { get; set; }
        public double Bottom { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    private sealed class FontDoc
    {
        public double DigitH { get; set; }
        public double Above { get; set; }
        public double Advance { get; set; }
        public double StopAdvance { get; set; }
        public double PctAdvance { get; set; }
        public double FirstCentre { get; set; }
    }

    private sealed class LayoutDoc
    {
        public string Letter { get; set; } = "";
        public string Name { get; set; } = "";
        public string Ink { get; set; } = "";
        public List<double> Sizes { get; set; } = [];
        public double Bar { get; set; }
        public double ValueDx { get; set; }
        public double Pitch { get; set; }
        public double FirstBottom { get; set; }
        public double Shear { get; set; }
        public string Font { get; set; } = "";
        public double LabelsCx { get; set; }
        public double LabelsCy { get; set; }
        public double[]? Comp { get; set; }
        public double[]? Scu { get; set; }
        public double[]? Volume { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Rest { get; set; }
    }
}
