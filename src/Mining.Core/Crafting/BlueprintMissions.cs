namespace Mining.Core.Crafting;

/// <summary>
/// A mission that can pay out a blueprint: its contractor, its title, the lowest rank it is offered at, where it is offered, and the
/// chance it pays out a blueprint from its pool at all (1 for most). <paramref name="Rank"/> is null when the game names none.
/// </summary>
public sealed record BlueprintMission(string Id, string Contractor, string Title, string? Rank, IReadOnlyList<string> Regions, double Chance, string Pool);

/// <summary>
/// The odds for one blueprint through one contractor's missions: the missions that pay out the same way from the same reward pool.
/// <paramref name="Chance"/> is per completed mission (the mission's payout chance); <paramref name="Odds"/> is the chance for this
/// one blueprint, which is Chance divided by the number of blueprints in the pool.
/// </summary>
public sealed record BlueprintSourceBlock(
    string Contractor, double Chance, string Pool, int PoolSize, double Odds, IReadOnlyList<BlueprintMission> Missions);
