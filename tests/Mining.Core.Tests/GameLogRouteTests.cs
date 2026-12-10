using Mining.Core.Logging;

namespace Mining.Core.Tests;

public class GameLogRouteTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "route-" + Guid.NewGuid().ToString("N"));

    public GameLogRouteTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // A real Game.log line (2026-12-08), including the ship's entity id and the rest of the line.
    private const string Real =
        "<2026-12-08T09:35:31.393Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][42924] | NOT AUTH | ARGO_MOLE_975592865284[975592865284]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|Player has selected point pyro6 as their destination, routing locally [Team_CGP4][QuantumTravel]";

    private static string Quantum(string place, string time = "2026-12-08T09:35:31.393Z") =>
        $"<{time}> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][1] | NOT AUTH | ARGO_MOLE_1[1]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|Player has selected point {place} as their destination, routing locally [Team_CGP4][QuantumTravel]";

    private static string Entered(string jurisdiction, string time) =>
        $"<{time}> [Notice] <SHUDEvent_OnNotification> Added notification \"Entered {jurisdiction} Jurisdiction: \" [0] to queue. New queue size: 1, MissionId: [0]";

    [Fact]
    public void A_quantum_target_line_gives_its_destination_and_the_utc_day()
    {
        Assert.Equal(new RouteStep("2026-12-08", "pyro6"), GameLogRoute.Parse(Real));
    }

    // Real quantum targets from a Game.log (2026-12-08): entity markers carry a long id that is the same every session.
    [Theory]
    [InlineData("PartyMemberMarker_932531272496")]
    [InlineData("UnattendedVehicleMarker_253092951778")]
    [InlineData("NavPoint_Dynamic_283461359071")]
    [InlineData("878932283168")]
    public void Entity_markers_and_bare_ids_are_dropped(string target)
    {
        Assert.Null(GameLogRoute.Parse(Quantum(target)));
        Assert.Null(GameLogRoute.Place(target));
    }

    [Fact]
    public void A_trailing_entity_id_is_cut_from_a_place()
    {
        Assert.Equal("MISSION_QT_Quantum_Beacon_TSG", GameLogRoute.Place("MISSION_QT_Quantum_Beacon_TSG_207777983621"));
    }

    [Fact]
    public void A_place_still_holding_a_long_number_is_dropped()
    {
        Assert.Null(GameLogRoute.Place("Beacon_207777983621_north"));
    }

    [Fact]
    public void Short_numbers_in_a_place_name_stay()
    {
        Assert.Equal("RegionA_1base_ab_pyro_final_set_encounter-003", GameLogRoute.Place("RegionA_1base_ab_pyro_final_set_encounter-003"));
    }

    [Fact]
    public void The_ship_entity_id_never_appears_in_the_step()
    {
        var step = GameLogRoute.Parse(Real)!;
        Assert.DoesNotContain("975592865284", step.Place + step.Day);
        Assert.DoesNotContain("ARGO_MOLE", step.Place + step.Day);
    }

    [Fact]
    public void A_player_name_elsewhere_on_the_line_never_reaches_the_step()
    {
        var line = Real.Replace("NOT AUTH", "Player[Bob] NOT AUTH");
        var step = GameLogRoute.Parse(line)!;
        Assert.Equal("pyro6", step.Place);
        Assert.DoesNotContain("Bob", step.Place + step.Day);
    }

    [Theory]
    [InlineData("Player[Bob]")]
    [InlineData("pyro6 (Bob)")]
    [InlineData(@"C:\Users\Bob")]
    [InlineData("bob@example.com")]
    public void A_destination_that_could_carry_a_name_or_path_is_dropped(string place)
    {
        Assert.Null(GameLogRoute.Parse(Quantum(place)));
    }

    [Fact]
    public void A_destination_longer_than_64_characters_is_dropped()
    {
        Assert.Null(GameLogRoute.Parse(Quantum(new string('a', 65))));
        Assert.NotNull(GameLogRoute.Parse(Quantum(new string('a', 64))));
    }

    [Fact]
    public void Destinations_with_underscores_and_hyphens_are_kept()
    {
        Assert.Equal("RegionA_1base_ab_pyro_final_set_encounter-003",
            GameLogRoute.Parse(Quantum("RegionA_1base_ab_pyro_final_set_encounter-003"))!.Place);
    }

    [Fact]
    public void A_line_that_is_not_a_quantum_target_gives_null()
    {
        Assert.Null(GameLogRoute.Parse("<2026-12-08T09:35:31.393Z> [Notice] something else Player has selected point x as their destination"));
        Assert.Null(GameLogRoute.Parse("no timestamp <Player Selected Quantum Target - Local> Player has selected point x as their destination"));
        Assert.Null(GameLogRoute.Parse(""));
    }

    [Fact]
    public void The_day_is_the_utc_day_not_the_local_day()
    {
        var step = GameLogRoute.Parse(Quantum("pyro6", "2026-12-08T23:59:59.000Z"))!;
        Assert.Equal("2026-12-08", step.Day);
    }

    [Fact]
    public void Poll_collects_destinations_and_system_jurisdictions_in_order_and_then_is_empty()
    {
        File.WriteAllLines(Path.Combine(_dir, "Game.log"),
        [
            Quantum("pyro6", "2026-12-08T09:00:00.000Z"),
            Entered("Hurston Dynamics", "2026-12-08T09:10:00.000Z"),
            Entered("Ungoverned", "2026-12-08T09:11:00.000Z"),
            Quantum("RegionA_1base", "2026-12-08T09:20:00.000Z"),
        ]);
        var tracker = new GameLogLocation();
        tracker.Poll(_dir);

        Assert.Equal(
            [new RouteStep("2026-12-08", "pyro6"), new RouteStep("2026-12-08", "Hurston Dynamics"), new RouteStep("2026-12-08", "RegionA_1base")],
            tracker.TakeRoute());
        Assert.Empty(tracker.TakeRoute());
    }
}
