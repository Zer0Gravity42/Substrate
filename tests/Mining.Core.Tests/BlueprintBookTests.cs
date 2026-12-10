using System.Text;
using Mining.Core.Crafting;

namespace Mining.Core.Tests;

public class BlueprintBookTests
{
    private static BlueprintBook Load(string json) => BlueprintBook.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    private const string Sample = """
        {
          "source": "test data",
          "properties": [
            { "key": "armour_damage_mitigation", "name": "Damage Mitigation", "lowerIsBetter": false },
            { "key": "recoil", "name": "Recoil", "lowerIsBetter": true }
          ],
          "blueprints": [
            {
              "id": "AAAA-1111",
              "name": "Aves Arms",
              "type": "Armour",
              "subtype": "Arms",
              "maker": "Aves",
              "seconds": 240,
              "noKnownSource": false,
              "isDefault": false,
              "slots": [
                {
                  "name": "Casing",
                  "ingredient": "Laranite",
                  "isOre": true,
                  "quantity": 0.03,
                  "minQuality": 0,
                  "effects": [
                    { "property": "armour_damage_mitigation", "additive": false,
                      "bands": [ { "start": 0, "end": 1000, "atStart": 0.9, "atEnd": 1.1 } ] }
                  ]
                },
                { "name": "", "ingredient": "" }
              ]
            },
            { "id": "BBBB-2222", "name": "" },
            { "id": "", "name": "No id" }
          ]
        }
        """;

    [Fact]
    public void Loads_blueprints_with_ingredients_and_effects_and_drops_unnamed_ones()
    {
        var book = Load(Sample);

        Assert.Equal("test data", book.Source);
        var only = Assert.Single(book.All);
        Assert.Equal("aaaa-1111", only.Id); // ids are kept lower case
        Assert.Equal("Aves Arms", only.Name);
        Assert.Equal(240, only.Seconds);
        var slot = Assert.Single(only.Slots); // a slot with no ingredient is dropped
        Assert.Equal("Laranite", slot.Ingredient);
        Assert.True(slot.IsOre);
        Assert.Equal(0.03, slot.Quantity);
        var effect = Assert.Single(slot.Effects);
        Assert.Equal("armour_damage_mitigation", effect.Property);
        Assert.False(effect.Additive);
        Assert.Equal(new QualityBand(0, 1000, 0.9, 1.1), Assert.Single(effect.Bands));
    }

    [Fact]
    public void Find_is_by_id_ignoring_case_and_returns_null_for_unknown()
    {
        var book = Load(Sample);
        Assert.Equal("Aves Arms", book.Find("AAAA-1111")?.Name);
        Assert.Equal("Aves Arms", book.Find("aaaa-1111")?.Name);
        Assert.Null(book.Find("cccc-3333"));
        Assert.Null(book.Find(null!));
    }

    [Fact]
    public void Property_gives_the_name_and_direction_and_unknown_keys_show_as_themselves()
    {
        var book = Load(Sample);
        Assert.Equal(new BlueprintProperty("recoil", "Recoil", true), book.Property("recoil"));
        Assert.Equal(new BlueprintProperty("mystery", "mystery", false), book.Property("mystery"));
    }

    [Fact]
    public void A_property_with_no_name_keeps_its_key_as_the_name()
    {
        var book = Load("""{ "properties": [ { "key": "fuel_burn", "name": " ", "lowerIsBetter": true } ], "blueprints": [] }""");
        Assert.Equal(new BlueprintProperty("fuel_burn", "fuel_burn", true), book.Property("fuel_burn"));
    }

    [Fact]
    public void Empty_or_wrongly_shaped_data_is_a_format_error()
    {
        Assert.Throws<FormatException>(() => Load("null"));
        Assert.ThrowsAny<Exception>(() => Load("[1, 2, 3]"));
    }

    [Fact]
    public void The_shipped_empty_book_has_no_blueprints_and_is_not_null()
    {
        Assert.Empty(BlueprintBook.Empty.All);
        Assert.Null(BlueprintBook.Empty.Find("anything"));
    }
}
