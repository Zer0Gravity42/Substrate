using Mining.App.Views;

namespace Mining.App.Shell;

/// <summary>
/// The app window's modules, in rail order. To add a feature: write its page (a UserControl on the app's view-model, or its
/// own) and add one line here. Icons are names from the icon set (docs/mockups/icons).
/// </summary>
public static class Modules
{
    /// <param name="refineryDone">Refinery orders done and not collected, for the Refinery button's badge.</param>
    /// <param name="debug">Adds the Reader page, the reader's own debugging area. Off in the normal app.</param>
    public static IReadOnlyList<AppModule> Default(Func<int>? refineryDone = null, bool debug = false)
    {
        List<AppModule> modules =
        [
            new("scan", "Scan", "scan", ModuleZone.Main, () => new ScanPage()),
            new("ores", "Ore Finder", "ore-crystal", ModuleZone.Main, () => new OreFinderPage()),
            new("blueprints", "Blueprints", "ore-crystal", ModuleZone.Main, () => new BlueprintsPage()),
            new("loadout", "Loadout", "laser-head", ModuleZone.Main, () => new LoadoutPage()),
            new("ships", "Ships", "loadout-ship", ModuleZone.Main, () => new ShipEditorPage()),
            new("refinery", "Refinery", "refinery", ModuleZone.Main, () => new RefineryPage(), refineryDone),
        ];
        if (debug)
            modules.Add(new("reader", "Reader", "reader-ok", ModuleZone.Main, () => new ReaderPage()));
        modules.Add(new("settings", "Settings", "settings-gear", ModuleZone.Foot, () => new SettingsPage()));
        return modules;
    }

    /// <summary>True when the app was started with <c>--debug</c> or with the MINING_DEBUG environment variable set.</summary>
    public static bool DebugRequested() =>
        Environment.GetCommandLineArgs().Skip(1).Any(a => string.Equals(a, "--debug", StringComparison.OrdinalIgnoreCase))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MINING_DEBUG"));
}
