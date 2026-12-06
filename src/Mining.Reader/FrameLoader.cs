using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Mining.Core.Pipeline;

namespace Mining.Reader;

public static class FrameLoader
{
    /// <summary>Loads an image file as a 32-bit BGRA, top-down <see cref="Frame"/>.</summary>
    public static Frame FromPng(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        using var source = new Bitmap(path);
        using var bmp = source.PixelFormat == PixelFormat.Format32bppArgb
            ? (Bitmap)source.Clone()
            : source.Clone(new Rectangle(0, 0, source.Width, source.Height), PixelFormat.Format32bppArgb);

        var width = bmp.Width;
        var height = bmp.Height;
        var rowBytes = width * 4;
        var bgra = new byte[rowBytes * height];

        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            // Stride may be padded, and negative for bottom-up bitmaps: Scan0 is always row 0 (the top).
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + (nint)y * data.Stride, bgra, y * rowBytes, rowBytes);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        return new Frame(width, height, bgra);
    }
}
