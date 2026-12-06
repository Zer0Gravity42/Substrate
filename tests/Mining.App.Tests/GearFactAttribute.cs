using Mining.Core.Loadout;

namespace Mining.App.Tests;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself when the mining gear table is empty. The app's own table is empty; the
/// real one (Data/mining-gear.local.json) is git-ignored game data that only the owner's build carries.
/// </summary>
public sealed class GearFactAttribute : FactAttribute
{
    public GearFactAttribute()
    {
        if (GearCatalog.Default.IsEmpty) Skip = "needs the local mining gear table (Data/mining-gear.local.json)";
    }
}
