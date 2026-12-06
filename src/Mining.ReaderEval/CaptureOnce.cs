using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using Mining.Core.Training;
using Mining.Reader.Capture;

namespace Mining.ReaderEval;

/// <summary>
/// Throwaway manual check for the live capture: captures the process's window client area once,
/// prints where it is and saves it as a PNG. Run with the game up in borderless windowed. Never overwrites a file
/// unless --overwrite is given; with a folder and --prefix it auto-numbers (see <see cref="CaptureOnceArgs"/>).
/// </summary>
internal static class CaptureOnce
{
    public static int Run(CaptureOnceArgs args)
    {
        // Refuse before capturing: an existing file is never overwritten without --overwrite.
        if (args.Precheck() is { } problem)
        {
            Console.Error.WriteLine($"capture-once: {problem}");
            return 3;
        }

        var processName = args.Process;
        var source = new GdiFrameSource(processName);
        var frame = source.Capture();
        var window = source.GameWindow;

        if (window is { } w)
        {
            var r = w.ScreenRect;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"window: client {r.Width}x{r.Height} at ({r.X},{r.Y}) on {w.MonitorDeviceName}, scale {w.DpiScale:0.##}"));
        }
        else
        {
            Console.WriteLine($"window: no capturable window for process '{processName}' (absent, minimised or zero-sized)");
        }

        if (frame is null)
        {
            Console.Error.WriteLine("capture: null (no window, or the copy was all black: exclusive fullscreen?)");
            return 1;
        }

        using var bmp = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, frame.Width, frame.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var rowBytes = frame.Width * 4;
            for (var y = 0; y < frame.Height; y++)
                Marshal.Copy(frame.Bgra, y * rowBytes, data.Scan0 + (nint)y * data.Stride, rowBytes);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        FileStream stream;
        string full;
        try
        {
            // CreateNew (or the next free number with --prefix): a file made since the check above is still not overwritten.
            (stream, full) = args.Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"capture-once: not saved: {ex.Message}");
            return 3;
        }
        try
        {
            using (stream)
                bmp.Save(stream, ImageFormat.Png);
        }
        catch (Exception ex) when (!args.Overwrite)
        {
            File.Delete(full); // new and half written: nothing else is lost
            Console.Error.WriteLine($"capture-once: not saved: {ex.Message}");
            return 3;
        }
        Console.WriteLine($"capture: {frame.Width}x{frame.Height} saved to {full}");
        return 0;
    }
}
