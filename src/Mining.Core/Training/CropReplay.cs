using Mining.Core.Pipeline;

namespace Mining.Core.Training;

/// <summary>
/// Puts a saved crop back where it was cut from, on a black frame of the original size, so the full-frame readers can be run
/// on it. Most ping captures are crops of the unclear tag's neighbourhood (see <see cref="FrameCrop"/>): the sidecar keeps
/// the frame's size and the crop's place, and the readers look at fixed places in the frame.
/// </summary>
public static class CropReplay
{
    public static Frame Embed(Frame crop, int frameWidth, int frameHeight, int cropX, int cropY)
    {
        ArgumentNullException.ThrowIfNull(crop);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameHeight);
        var bgra = new byte[frameWidth * frameHeight * 4];
        for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
        for (var y = 0; y < crop.Height; y++)
        {
            var fy = cropY + y;
            if (fy < 0 || fy >= frameHeight) continue;
            var x0 = Math.Max(0, -cropX);
            var x1 = Math.Min(crop.Width, frameWidth - cropX);
            if (x1 <= x0) continue;
            Buffer.BlockCopy(crop.Bgra, (y * crop.Width + x0) * 4, bgra, (fy * frameWidth + cropX + x0) * 4, (x1 - x0) * 4);
        }
        return new Frame(frameWidth, frameHeight, bgra);
    }
}
