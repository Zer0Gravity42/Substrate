using Mining.App.Services;
using Mining.Core.Crafting;

namespace Mining.App.ViewModels;

/// <summary>The Blueprints page: the game's blueprint data, owned marks from the log, favourites and targets in settings.</summary>
public sealed partial class MainViewModel
{
    private BlueprintsViewModel? _blueprints;

    private static readonly BlueprintImages Pictures = new(Path.Combine(AppPaths.Default.Root, "blueprint-images"));

    public BlueprintsViewModel Blueprints => _blueprints ??= new BlueprintsViewModel(
        BlueprintBook.Default, () => _owned, _get, _save, _catalog.Ores.Select(o => o.Name), Notify, SyncTargetMarks,
        (id, name, ct) => Pictures.PathForAsync(id, name, ct));

    /// <summary>Targets added from the Blueprints page: the Ore Finder's and the picker's marks follow the settings.</summary>
    private void SyncTargetMarks()
    {
        var targets = _get().TargetOres ?? [];
        foreach (var choice in Ores.Where(c => !c.IsTarget && targets.Contains(c.Name)))
            choice.IsTarget = true;
        Raise(nameof(TargetSummary), nameof(TargetChips), nameof(HasTargets), nameof(OreCard));
    }
}
