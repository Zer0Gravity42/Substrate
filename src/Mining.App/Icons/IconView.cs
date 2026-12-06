using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace Mining.App.Icons;

/// <summary>
/// Draws one of the Substrate icons (<see cref="IconData"/>, the owner's set in docs/mockups/icons) in
/// <see cref="Foreground"/>, scaled to fit its box from the 24 x 24 grid they are drawn on. A piece with its own colour (the
/// logo's gold seam) keeps it. Size it with Width and Height; with none it is 24.
/// </summary>
public sealed class IconView : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(IconView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(IconView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    private static readonly ConcurrentDictionary<string, (Geometry Geometry, Brush? Own)[]> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An optional thin outline round every piece (one unit of the 24 grid wide), so a colour reads on a busy or same-coloured ground.</summary>
    public Brush? Outline { get; set; }

    /// <summary>The icon's file name without .svg, e.g. "scan" or "substrate-mark".</summary>
    public string? Kind { get => (string?)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>The geometries of an icon (frozen, shared), or none for a name that is not in the set.</summary>
    internal static (Geometry Geometry, Brush? Own)[] Pieces(string kind) =>
        Cache.GetOrAdd(kind, k => IconData.All.TryGetValue(k, out var pieces)
            ? pieces.Select(p =>
            {
                var g = Geometry.Parse((p.EvenOdd ? "F0 " : "F1 ") + p.Data);
                g.Freeze();
                Brush? own = null;
                if (p.Colour is { } c)
                {
                    own = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c));
                    own.Freeze();
                }
                return (g, own);
            }).ToArray()
            : []);

    protected override Size MeasureOverride(Size available) => new(24, 24);

    protected override void OnRender(DrawingContext dc)
    {
        if (Kind is not { Length: > 0 } kind)
            return;
        var side = Math.Min(ActualWidth, ActualHeight);
        if (side <= 0)
            return;
        var scale = side / 24.0;
        dc.PushTransform(new TranslateTransform((ActualWidth - side) / 2, (ActualHeight - side) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var pen = Outline is { } outline ? new Pen(outline, 2.0) { LineJoin = PenLineJoin.Round } : null;
        foreach (var (geometry, own) in Pieces(kind))
            dc.DrawGeometry(own ?? Foreground, pen, geometry);
        dc.Pop();
        dc.Pop();
    }
}
