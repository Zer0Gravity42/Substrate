using Mining.Core.Crafting;

namespace Mining.Core.Tests;

public class CraftKindsAndOresTests
{
    private static readonly string[] Ores = ["Ice", "Quantainium", "Laranite", "Aluminum"];

    [Theory]
    [InlineData("Shield", "size4", "Shield S4")]
    [InlineData("Shield", "S4", "Shield S4")]
    [InlineData("Mining Laser", "size0", "Mining Laser S0")]
    [InlineData("Armour", null, "Armour")]
    [InlineData("Armour", "", "Armour")]
    [InlineData("Armour", "Arms", "Armour")] // a subtype that is not a size is left out
    [InlineData(null, null, "Mission item")]
    [InlineData("  ", "size2", "Mission item")]
    public void Kinds_read_with_their_size_or_as_mission_items(string? type, string? subtype, string expected)
    {
        Assert.Equal(expected, BlueprintKinds.Label(type, subtype));
    }

    [Theory]
    [InlineData("Pressurized Ice", "Ice")]
    [InlineData("Quantanium", "Quantainium")]
    [InlineData("laranite", "Laranite")]
    [InlineData("Aluminum", "Aluminum")]
    public void Ingredients_map_to_the_app_ore_names(string ingredient, string expected)
    {
        Assert.Equal(expected, CraftOres.TargetName(ingredient, Ores));
    }

    [Theory]
    [InlineData("Gemstone Sample")]    // not an ore in our list
    [InlineData("Insulative Liner")]   // an item
    [InlineData("")]
    public void Non_ore_ingredients_have_no_target(string ingredient)
    {
        Assert.Null(CraftOres.TargetName(ingredient, Ores));
    }
}
