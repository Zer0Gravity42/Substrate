using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mining.App.Icons;

/// <summary>The app's tile: the logo on its dark rounded square (the owner's substrate-mark-256), drawn at any size.</summary>
public static class AppIcon
{
    public static BitmapSource Render(int size)
    {
        var tile = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x12));
        var upper = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xEC));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var scale = size / 256.0;
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawRoundedRectangle(tile, null, new Rect(0, 0, 256, 256), 56, 56);
            // the mark is drawn on 24 units; on the tile it stands at 8x, inset 32
            dc.PushTransform(new TranslateTransform(32, 32));
            dc.PushTransform(new ScaleTransform(8, 8));
            foreach (var (geometry, own) in IconView.Pieces("substrate-mark"))
                dc.DrawGeometry(own ?? upper, null, geometry);
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
