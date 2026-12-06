using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Services;

/// <summary>Writes frames as PNG files and cuts rectangles out of them. Safe on any thread.</summary>
public static class FramePng
{
    public static void Save(Frame frame, string path)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            Write(frame, stream);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Encodes the frame as PNG into <paramref name="stream"/> (e.g. a file opened with FileMode.CreateNew).</summary>
    public static void Write(Frame frame, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(stream);
        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra, frame.Width * 4);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    /// <summary>The part of <paramref name="frame"/> inside <paramref name="rect"/> (clipped to the frame), or null when nothing is left.</summary>
    public static Frame? Crop(Frame frame, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var x0 = Math.Clamp(rect.X, 0, frame.Width);
        var y0 = Math.Clamp(rect.Y, 0, frame.Height);
        var x1 = Math.Clamp((long)rect.X + rect.Width, 0, frame.Width);
        var y1 = Math.Clamp((long)rect.Y + rect.Height, 0, frame.Height);
        var w = (int)(x1 - x0);
        var h = (int)(y1 - y0);
        if (w <= 0 || h <= 0)
            return null;

        var bgra = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(frame.Bgra, ((y0 + y) * frame.Width + x0) * 4, bgra, y * w * 4, w * 4);
        return new Frame(w, h, bgra);
    }
}
