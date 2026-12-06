namespace Mining.Reader.Panel.Shape;

/// <summary>The outcome of a size pin: the scale and anchor it gave, or why it did not pin.</summary>
public sealed record PinResult(bool Pinned, double Scale, double X, double Y, string Note);

/// <summary>
/// Stage 10 (the size pin): the label column is only some seventy units tall, and the size it
/// matches best wanders by a few per cent from look to look (the owner's turret frame 75: 1.829 where the panel stands at
/// about 1.88), which is several pixels by the time the volume is reached. COMP. (COMPOSITION on the long panels) and SCU
/// stand a fixed way off, up to about 190 units: found where the column's size puts them, the distances between the
/// three centres give the size to a fraction of a per cent. The words are our own shapes, cut from the owner's frames
/// (<c>ReaderEval panel-wordboot</c>, <c>&lt;layout&gt;-C.col</c> and <c>&lt;layout&gt;-U.col</c> beside the label columns).
/// </summary>
public static class PinWords
{
    /// <summary>Each word must match at least this well.</summary>
    public const double MinScore = 0.60;

    /// <summary>The three size estimates must agree within this share of the largest.</summary>
    public const double MaxSpread = 0.03;

    /// <summary>The pinned size may be at most this far from the column's own.</summary>
    public const double MaxChange = 0.08;

    /// <summary>The width (units) a layout's COMP. / COMPOSITION word is cut at.</summary>
    public static double CompWidth(char layout) => layout is 'Q' ? 84 : layout is 'W' ? 102 : 40;

    /// <summary>
    /// The ink a word is looked for in: COMP. in the labels' own ink; SCU follows the volume, written white beside the
    /// MOLE's orange labels, so the darkest channel.
    /// </summary>
    public static PanelInk InkOf(PanelShapeLayout layout, char word) => word == 'C' ? layout.Ink : PanelInk.Darkest;

    /// <summary>
    /// Pins the size of a column. <paramref name="ink"/> gives a plane of an ink over the panel area, whose (0,0) is the
    /// frame pixel (<paramref name="ox"/>, <paramref name="oy"/>); <paramref name="column"/> and its shape give the label
    /// centre.
    /// </summary>
    public static PinResult Pin(LabelColumn column, LabelColumnShape columnShape, PanelShapeLayout layout, double inset,
        LabelColumnShape? comp, LabelColumnShape? scu, Func<PanelInk, GreyPlane> ink, int ox, int oy)
    {
        var s0 = column.Scale;
        if (layout.Scu is not { } scuAt || scu is null) return new PinResult(false, s0, column.X, column.Y, "no SCU place or shape");
        // the label column's centre, units from the anchor and on the frame
        var lx = columnShape.Grey.Width / 2.0 - inset;
        var ly = columnShape.Grey.Height / 2.0 - inset;
        var cx = column.X + lx * s0;
        var cy = column.Y + ly * s0;

        (double X, double Y, double Score)? Find(LabelColumnShape shape, (double X, double Y) at, PanelInk which)
        {
            var templ = shape.At(s0);
            var ex = cx + (at.X - lx) * s0;
            var ey = cy + (at.Y - ly) * s0;
            var slack = Math.Max(4, (int)Math.Round(0.07 * 190 * s0));
            var plane = ink(which);
            var x0 = (int)Math.Round(ex - templ.Width / 2.0) - slack - ox;
            var y0 = (int)Math.Round(ey - templ.Height / 2.0) - slack - oy;
            return Ncc.Peak(plane, templ, x0, y0, templ.Width + 2 * slack, templ.Height + 2 * slack) is { } p
                ? (p.X + ox + templ.Width / 2.0, p.Y + oy + templ.Height / 2.0, p.Score)
                : null;
        }

        var u = Find(scu, scuAt, InkOf(layout, 'U'));
        if (u is not { } uf || uf.Score < MinScore)
            u = Find(scu, scuAt, PanelInk.Brightest);
        if (u is not { } us || us.Score < MinScore) return new PinResult(false, s0, column.X, column.Y, $"SCU {(u?.Score ?? -2):0.00}");
        (double X, double Y, double Score)? c = null;
        if (layout.Comp is { } compAt && comp is not null)
        {
            c = Find(comp, compAt, InkOf(layout, 'C'));
            if (c is not { } cs || cs.Score < MinScore) return new PinResult(false, s0, column.X, column.Y, $"COMP {(c?.Score ?? -2):0.00}");
        }

        var wx = scuAt.X - lx;
        var wyU = scuAt.Y - ly;
        var sx = (us.X - cx) / wx;
        var syU = (us.Y - cy) / wyU;
        var wyC = c is { } && layout.Comp is { } ca ? ca.Y - ly : 0;
        var syC = c is { } cc ? (cc.Y - cy) / wyC : syU;
        var lo = Math.Min(sx, Math.Min(syU, syC));
        var hi = Math.Max(sx, Math.Max(syU, syC));
        var note = $"SCU {us.Score:0.00}{(c is { } c2 ? $" COMP {c2.Score:0.00}" : "")}: x{sx:0.000} y{syU:0.000} y{syC:0.000}";
        if (lo <= 0 || hi - lo > MaxSpread * hi) return new PinResult(false, s0, column.X, column.Y, note + " disagree");
        var scale = (sx * wx + syU * wyU + syC * wyC) / (wx + wyU + wyC);
        if (Math.Abs(scale - s0) > MaxChange * s0) return new PinResult(false, s0, column.X, column.Y, note + $" {scale:0.000} too far from {s0:0.000}");
        return new PinResult(true, scale, cx - lx * scale, cy - ly * scale, note + $" -> x{scale:0.000}");
    }
}
