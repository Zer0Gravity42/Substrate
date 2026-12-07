using Mining.Core.Logging;

namespace Mining.Core.Tests;

public class GameLogShipTests
{
    // Lines as the game writes them (4.10.201), cut after the ship's own part.
    private const string Selected = "<2026-12-06T22:54:32.979Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][33924] | NOT AUTH | GAMA_Hyun_966909379827[966909379827]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|Player has selected point levski_all-001 as their destination, routing locally [Team_CGP4][QuantumTravel]";
    private const string Fuel = "<2026-12-06T22:54:33.100Z> [Notice] <Player Requested Fuel to Quantum Target - Server Routing> [ItemNavigation][CL][27904] | NOT AUTH | ARGO_MOLE_966669695763[966669695763]|CSCItemNavigation::OnPlayerRequestFuelToQuantumTarget|Player requested fuel [Team_CGP4][QuantumTravel]";
    private const string Rerouted = "<2026-12-06T22:59:48.205Z> [Notice] <Local Route Guard - Server Rerouted> [ItemNavigation][CL][20264] | NOT AUTH | GAMA_Hyun_974276791705[974276791705]|CSCItemNavigation::PostInitialize::<lambda_1>::operator ()|FinalStop=-1 [Team_CGP4][QuantumTravel]";
    private const string Released = "<2026-12-06T22:55:01.000Z> [Notice] <Vehicle Control Flow> CVehicleMovementBase::ClearDriver: Local client node [204100515872] releasing control token for 'GAMA_Hyun_972227242694' [972227242694] [Team_CGP4][Vehicle]";
    private const string Long = "<2026-12-06T22:59:48.205Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][1] | NOT AUTH | RSI_Constellation_Mk5_Centaurus_970783551400[970783551400]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|x [Team_CGP4]";

    [Fact]
    public void A_player_target_line_names_the_ship_the_player_is_in()
    {
        var s = GameLogShip.Parse(Selected)!;
        Assert.Equal("GAMA_Hyun", s.Class);
        Assert.Equal("966909379827", s.Id);
        Assert.False(s.Leaving);
    }

    [Fact]
    public void A_fuel_request_line_names_it_too()
    {
        Assert.Equal("ARGO_MOLE", GameLogShip.Parse(Fuel)!.Class);
    }

    [Fact]
    public void A_route_notice_about_another_ship_says_nothing_about_the_player()
    {
        Assert.Null(GameLogShip.Parse(Rerouted));
    }

    [Fact]
    public void Releasing_the_control_token_is_the_player_leaving_that_ship()
    {
        var s = GameLogShip.Parse(Released)!;
        Assert.Equal("GAMA_Hyun", s.Class);
        Assert.True(s.Leaving);
    }

    [Fact]
    public void A_class_with_underscores_keeps_them_and_loses_only_the_entity_id()
    {
        Assert.Equal("RSI_Constellation_Mk5_Centaurus", GameLogShip.Parse(Long)!.Class);
    }

    [Theory]
    [InlineData("GAMA_Hyun", true)]
    [InlineData("gama_hyun", true)]
    [InlineData("ARGO_MOLE", false)]
    [InlineData(null, false)]
    public void Only_the_hyun_is_the_hyun(string? cls, bool want) => Assert.Equal(want, GameLogShip.IsHyun(cls));

    [Theory]
    [InlineData("GAMA_Hyun", false, true)]
    [InlineData("ARGO_MOLE", true, false)]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    public void The_log_ship_wins_over_the_loadout_ship_when_it_names_one(string? logged, bool loadoutIsGatac, bool want) =>
        Assert.Equal(want, GameLogShip.HyunHud(logged, loadoutIsGatac));

    [Fact]
    public void Two_ships_of_one_type_are_one_class_with_two_ids()
    {
        var a = GameLogShip.Parse(Selected.Replace("966909379827", "111111111111"))!;
        var b = GameLogShip.Parse(Selected)!;
        Assert.Equal(a.Class, b.Class);
        Assert.NotEqual(a.Id, b.Id);
    }
}

public class GameLogShipWatcherTests
{
    private static string Line(string cls, string id) =>
        $"<2026-12-06T22:54:32.979Z> [Notice] <Player Selected Quantum Target - Local> [ItemNavigation][CL][1] | NOT AUTH | {cls}_{id}[{id}]|CSCItemNavigation::OnPlayerSelectedQuantumTarget|x [Team_CGP4]\n";

    [Fact]
    public void Polling_gives_the_newest_own_ship_and_then_only_what_is_new()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var log = Path.Combine(dir, "Game.log");
            File.WriteAllText(log, "<t> [Notice] <Other> something\n" + Line("ARGO_MOLE", "100000001") + Line("GAMA_Hyun", "200000002"));
            var w = new GameLogShipWatcher();
            Assert.Equal("GAMA_Hyun", w.Poll(dir)!.Class);
            Assert.Null(w.Poll(dir));
            File.AppendAllText(log, "<t> [Notice] <Local Route Guard - Server Rerouted> [x] | NOT AUTH | ARGO_MOLE_300000003[300000003]|CSCItemNavigation::PostInitialize\n");
            Assert.Null(w.Poll(dir));
            File.AppendAllText(log, Line("ARGO_MOLE", "400000004"));
            Assert.Equal("ARGO_MOLE", w.Poll(dir)!.Class);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_missing_log_is_no_ship_and_no_error()
    {
        Assert.Null(new GameLogShipWatcher().Poll(Path.Combine(Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid())));
    }
}
