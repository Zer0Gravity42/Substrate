using System.Globalization;
using System.Text.RegularExpressions;
using Mining.Core.Reading;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// The composition line's volume as the line model reads it, set beside the numeral shapes' reading. The shapes
/// are cut for the digits and know no unit: a rock under one SCU prints "512.75m SCU" (milli-SCU), and the "m"
/// pushes the digits a letter's width left of where the shapes look. The line model sees the whole line, so it
/// settles what the shapes cannot: the unit, and a volume the shapes missed.
/// </summary>
public static partial class VolumeLine
{
    /// <summary>
    /// The first volume in a line's text, anywhere in it ("COMPOSITION512.75mSCU"): one to three digits, a point and two
    /// places, with the milli mark when an m follows. The HUD's 0 read as O and 1 as I or l is taken as digits.
    /// </summary>
    public static (double Number, bool Milli)? In(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var m = Shape().Match(line);
        if (!m.Success) return null;
        var number = double.Parse(LineFigures.Digits(m.Groups[1].Value + "." + m.Groups[2].Value), CultureInfo.InvariantCulture);
        return (number, m.Groups[3].Success);
    }

    /// <summary>
    /// The volume (SCU) to go on: the line's when the shapes read none, or when the line shows the milli mark and the
    /// mass fits it, or when the shapes' value cannot be a rock's mass over it; else the shapes'. A line that lost its m
    /// is repaired only when the shapes have nothing that fits and the milli reading is the one that fits.
    /// </summary>
    public static double? Choose(double? shape, (double Number, bool Milli)? line, double massKg)
    {
        if (line is not { } l) return shape;
        var shown = l.Milli ? l.Number / 1000 : l.Number;
        var shownFits = PanelValidator.MassFitsScu(massKg, shown);
        var shapeFits = shape is { } s && PanelValidator.MassFitsScu(massKg, s);
        if (l.Milli && shownFits) return shown;
        if (shapeFits) return shape;
        if (shownFits) return shown;
        if (!l.Milli && PanelValidator.MassFitsScu(massKg, l.Number / 1000)) return l.Number / 1000;
        return shape;
    }

    [GeneratedRegex(@"(?<![\dOIl])([\dOIl]{1,3})[.,]([\dOIl]{2})(?![\dOIl])\s*([mM])?")]
    private static partial Regex Shape();
}
