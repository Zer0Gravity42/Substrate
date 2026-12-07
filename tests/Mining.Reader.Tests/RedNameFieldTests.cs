using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Panel;

namespace Mining.Reader.Tests;

/// <summary>
/// A hazardous ore's name is drawn in red (QUANTAINIUM, about 240,60,30; gatac-fov85-0102). The colour split took red for
/// background, so the row lost its name and the read was thrown out (shares summing to 25%).
/// </summary>
public class RedNameFieldTests
{
    [Fact]
    public void Red_lettering_is_ink_of_its_own_colour()
    {
        Assert.Equal(ColourFields.InkColour.Red, ColourFields.Classify(30, 60, 240));
        Assert.Equal(ColourFields.InkColour.Red, ColourFields.Classify(20, 80, 230));
        Assert.Equal(ColourFields.InkColour.None, ColourFields.Classify(60, 90, 130)); // reddish-brown ground
    }

    [Fact]
    public void A_red_name_between_white_figures_is_a_field()
    {
        // "5.92%" white, "UANTAINIUM" red, "669" white, each a solid block on a dark ground.
        const int w = 300, h = 20;
        var f = new Frame(w, h, new byte[w * h * 4]);
        void Block(int x0, int x1, byte r, byte g, byte b)
        {
            for (var y = 3; y < 17; y++)
                for (var x = x0; x < x1; x++)
                {
                    var i = (y * w + x) * 4;
                    f.Bgra[i] = b; f.Bgra[i + 1] = g; f.Bgra[i + 2] = r; f.Bgra[i + 3] = 255;
                }
        }
        Block(10, 60, 235, 235, 235);
        Block(90, 200, 240, 60, 30);
        Block(240, 280, 235, 235, 235);
        var line = new PanelLine(new PixelRect(0, 3, w, 14), 3, 14, []);

        var fields = ColourFields.Of(f, line, 0, w - 1);

        Assert.Equal([(10, 59), (90, 199), (240, 279)], fields);
    }
}
