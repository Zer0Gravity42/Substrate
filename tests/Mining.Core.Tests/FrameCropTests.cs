using System.Text.Json;
using Mining.Core.Training;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public class FrameCropTests
{
    private static JsonElement Sidecar(string json) => JsonDocument.Parse(json).RootElement;

    private const string Panel4K = """
        { "frameWidth": 3840, "frameHeight": 2160, "auto": "corrected",
          "panel": { "bounds": { "x": 2640, "y": 900, "width": 330, "height": 580 } } }
        """;

    [Fact]
    public void The_panel_crop_has_a_margin_scaled_to_a_4K_frame()
    {
        var crops = FrameCrop.For(Sidecar(Panel4K));
        var only = Assert.Single(crops);
        Assert.Equal("", only.Suffix);
        Assert.Equal(new PixelRect(2440, 700, 730, 980), only.Rect); // 200 px each side at 2160 high
    }

    [Fact]
    public void The_margin_shrinks_with_the_frame_height()
    {
        var json = """
            { "frameWidth": 1920, "frameHeight": 1080, "auto": "held",
              "panel": { "bounds": { "x": 1320, "y": 450, "width": 165, "height": 290 } } }
            """;
        var only = Assert.Single(FrameCrop.For(Sidecar(json)));
        Assert.Equal(new PixelRect(1220, 350, 365, 490), only.Rect); // 100 px each side at 1080 high
    }

    [Fact]
    public void Without_a_panel_the_reader_look_is_used()
    {
        var json = """
            { "frameWidth": 3840, "frameHeight": 2160, "auto": "no figures",
              "look": { "bounds": { "x": 2640, "y": 900, "width": 330, "height": 580 } } }
            """;
        var only = Assert.Single(FrameCrop.For(Sidecar(json)));
        Assert.Equal(new PixelRect(2440, 700, 730, 980), only.Rect);
    }

    [Fact]
    public void A_frame_with_no_bounds_gives_no_crop()
    {
        var json = """{ "frameWidth": 3840, "frameHeight": 2160, "auto": "corrected" }""";
        Assert.Empty(FrameCrop.For(Sidecar(json)));
    }

    [Fact]
    public void The_crop_is_clamped_to_the_frame()
    {
        var json = """
            { "frameWidth": 3840, "frameHeight": 2160, "auto": "corrected",
              "panel": { "bounds": { "x": 10, "y": 5, "width": 100, "height": 100 } } }
            """;
        var only = Assert.Single(FrameCrop.For(Sidecar(json)));
        Assert.Equal(new PixelRect(0, 0, 310, 305), only.Rect);
    }

    [Fact]
    public void A_ping_frame_gets_one_numbered_crop_per_unclear_ping_with_a_wider_margin()
    {
        var json = """
            { "frameWidth": 3840, "frameHeight": 2160, "auto": "unclear ping",
              "panel": { "bounds": { "x": 100, "y": 100, "width": 330, "height": 580 } },
              "pings": [
                { "state": "Unclear", "bounds": { "x": 2000, "y": 1000, "width": 60, "height": 60 } },
                { "state": "Match",   "bounds": { "x": 500,  "y": 500,  "width": 60, "height": 60 } },
                { "state": "Unclear", "bounds": { "x": 3000, "y": 300,  "width": 60, "height": 60 } }
              ] }
            """;
        var crops = FrameCrop.For(Sidecar(json));
        Assert.Equal(["-crop1", "-crop2"], crops.Select(c => c.Suffix));
        Assert.Equal(new PixelRect(1600, 600, 860, 860), crops[0].Rect); // ping box plus 400 px each side (twice the panel margin)
        Assert.Equal(new PixelRect(2600, 0, 860, 760), crops[1].Rect); // clipped at the top edge
    }

    [Fact]
    public void A_ping_frame_with_no_unclear_pings_gives_no_crop()
    {
        var json = """
            { "frameWidth": 3840, "frameHeight": 2160, "auto": "unclear ping",
              "pings": [ { "state": "Match", "bounds": { "x": 500, "y": 500, "width": 60, "height": 60 } } ] }
            """;
        Assert.Empty(FrameCrop.For(Sidecar(json)));
    }

    [Fact]
    public void A_frame_saved_for_its_pings_gets_a_crop_for_each_ping_up_to_four()
    {
        var pings = string.Join(",", Enumerable.Range(0, 6).Select(i =>
            "{ \"state\": \"Match\", \"bounds\": { \"x\": " + (200 + i * 300) + ", \"y\": 800, \"width\": 60, \"height\": 60 } }"));
        var json = "{ \"frameWidth\": 3840, \"frameHeight\": 2160, \"auto\": \"pings\", \"pings\": [ " + pings + " ] }";
        var crops = FrameCrop.For(Sidecar(json));
        Assert.Equal(["-crop1", "-crop2", "-crop3", "-crop4"], crops.Select(c => c.Suffix));
    }

    [Fact]
    public void A_refinery_frame_gets_one_crop_around_its_panels_and_the_station_name_above()
    {
        var json = """
            { "frameWidth": 3840, "frameHeight": 2160, "auto": "refinery terminal",
              "refinery": [
                { "kind": "Processing", "bounds": { "x": 700,  "y": 900, "width": 664, "height": 30 } },
                { "kind": "Processing", "bounds": { "x": 1500, "y": 900, "width": 664, "height": 30 } } ] }
            """;
        var only = Assert.Single(FrameCrop.For(Sidecar(json)));
        // Panels span x 700..2164 and y 900..2228 (twice the bar's width tall); 200 px at the sides and the bottom, 432 px
        // (0.20 of the frame's height) above for the station's name, then clipped to the frame at the bottom.
        Assert.Equal(new PixelRect(500, 468, 1864, 1692), only.Rect);
    }

    [Fact]
    public void A_refinery_frame_with_no_panels_in_its_sidecar_gives_no_crop()
    {
        Assert.Empty(FrameCrop.For(Sidecar("""{ "frameWidth": 3840, "frameHeight": 2160, "auto": "refinery terminal" }""")));
    }

    [Fact]
    public void A_frame_with_a_missing_or_zero_size_gives_no_crop()
    {
        var json = """{ "frameWidth": 0, "frameHeight": 0, "auto": "corrected", "panel": { "bounds": { "x": 1, "y": 1, "width": 5, "height": 5 } } }""";
        Assert.Empty(FrameCrop.For(Sidecar(json)));
    }
}
