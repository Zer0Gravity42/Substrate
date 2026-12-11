using Mining.Core.Pipeline;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public sealed class CropReplayTests
{
    private static Frame Solid(int w, int h, byte b, byte g, byte r)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = (b, g, r, 255);
        return new Frame(w, h, px);
    }

    private static (byte B, byte G, byte R) At(Frame f, int x, int y)
    {
        var i = (y * f.Width + x) * 4;
        return (f.Bgra[i], f.Bgra[i + 1], f.Bgra[i + 2]);
    }

    [Fact]
    public void A_crop_lands_where_it_was_cut_from_and_the_rest_is_black()
    {
        var full = CropReplay.Embed(Solid(4, 3, 10, 20, 30), frameWidth: 20, frameHeight: 10, cropX: 5, cropY: 2);

        Assert.Equal((20, 10), (full.Width, full.Height));
        Assert.Equal((10, 20, 30), At(full, 5, 2));
        Assert.Equal((10, 20, 30), At(full, 8, 4));
        Assert.Equal((0, 0, 0), At(full, 4, 2));
        Assert.Equal((0, 0, 0), At(full, 9, 2));
        Assert.Equal((0, 0, 0), At(full, 5, 5));
        Assert.Equal(255, full.Bgra[(2 * 20 + 5) * 4 + 3]);
    }

    [Fact]
    public void A_crop_that_runs_past_the_frame_is_clipped_not_thrown()
    {
        var full = CropReplay.Embed(Solid(6, 6, 1, 2, 3), frameWidth: 8, frameHeight: 8, cropX: 5, cropY: 5);

        Assert.Equal((1, 2, 3), At(full, 7, 7));
        Assert.Equal((0, 0, 0), At(full, 4, 4));
    }
}
