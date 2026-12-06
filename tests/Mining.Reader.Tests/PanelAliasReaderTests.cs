using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Reader.Panel;

namespace Mining.Reader.Tests;

/// <summary>Panel names that are catalog aliases ("RAW ICE" is Ice) are in the reader's vocabulary.</summary>
public class PanelAliasReaderTests
{
    private static readonly SyntheticPanel.Content RawIce = SyntheticPanel.Default(("83.52%", "RAW ICE", "0"), ("16.48%", "INERT MATERIALS", "0"));

    [Fact]
    public void RawIceRow_ReadsAsPrinted_AndValidates()
    {
        // Trained on the default panel (digits) and a Raw Ice panel (W, and the letters of RAW ICE).
        var training = new SyntheticPanel(900, 520);
        training.Draw(120, 40, SyntheticPanel.Default() with { Instability = "219.07" });
        var ice = new SyntheticPanel(900, 520);
        ice.Draw(120, 40, RawIce);
        var set = PanelHarvester.Harvest([
            new PanelHarvester.Labelled("training", training.Frame, SyntheticPanel.Labels(SyntheticPanel.Default() with { Instability = "219.07" })),
            new PanelHarvester.Labelled("ice", ice.Frame, SyntheticPanel.Labels(RawIce)),
        ]);
        var reader = new TemplatePanelReader(set);
        var p = new SyntheticPanel(1200, 560);
        p.Draw(300, 60, RawIce);

        var read = reader.Read(p.Frame)!;

        Assert.Equal(["RAW ICE", "INERT MATERIALS"], read.Rows.Select(r => r.OreText));
        Assert.Equal("Ice", OreCatalog.Default.ResolvePanelName(read.Rows[0].OreText).Ore?.Name);
        Assert.True(PanelValidator.Validate(read, OreCatalog.Default).IsValid);
    }
}
