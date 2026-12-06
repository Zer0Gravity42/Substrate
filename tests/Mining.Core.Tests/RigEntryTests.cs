using Mining.Core.Loadout;

namespace Mining.Core.Tests;

public class RigEntryTests
{
    [Fact]
    public void An_old_entry_parses_with_no_bonus_and_formats_the_same()
    {
        var e = RigEntry.Parse("Helix I|Rieger-C3|");

        Assert.Equal("Helix I", e.Head);
        Assert.Equal(["Rieger-C3", ""], e.Modules);
        Assert.Equal(0, e.BonusPct);
        Assert.Equal("Helix I|Rieger-C3|", e.Format());
    }

    [Fact]
    public void The_bonus_is_the_last_part_and_is_not_a_module()
    {
        var e = RigEntry.Parse("Helix I|Rieger-C3||+21.72%");

        Assert.Equal(["Rieger-C3", ""], e.Modules);
        Assert.Equal(21.72, e.BonusPct, 6);
        Assert.Equal("Helix I|Rieger-C3||+21.72%", e.Format());
    }

    [Fact]
    public void A_negative_bonus_parses()
    {
        var e = RigEntry.Parse("Helix I||-8%");

        Assert.Equal([""], e.Modules);
        Assert.Equal(-8, e.BonusPct, 6);
    }

    [Fact]
    public void A_zero_bonus_is_not_written()
    {
        Assert.Equal("Helix I|Rieger-C3", RigEntry.Parse("Helix I|Rieger-C3").Format());
        Assert.Equal("Helix I", new RigEntry("Helix I", [], 0).Format());
    }

    [Fact]
    public void A_blank_or_missing_entry_is_an_empty_rig_seat()
    {
        var e = RigEntry.Parse(null);

        Assert.Equal("", e.Head);
        Assert.Empty(e.Modules);
        Assert.Equal(0, e.BonusPct);
    }
}
