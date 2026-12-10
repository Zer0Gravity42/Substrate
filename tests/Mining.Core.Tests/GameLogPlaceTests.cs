using Mining.Core.Logging;

namespace Mining.Core.Tests;

public class GameLogPlaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "place-" + Guid.NewGuid().ToString("N"));

    public GameLogPlaceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Request(string code, string time = "2026-12-09T23:45:39.830Z") =>
        $"<{time}> [Notice] <RequestLocationInventory> Player[Tester] requested inventory for Location[{code}] [Team_CoreGameplayFeatures][Inventory]";

    private static string Entered(string jurisdiction, string time) =>
        $"<{time}> [Notice] <SHUDEvent_OnNotification> Added notification \"Entered {jurisdiction} Jurisdiction: \" [0] to queue. New queue size: 1, MissionId: [0]";

    // Every kind of code seen in 337 of the owner's game logs (92 different ones), plus the neighbours the same rules cover.
    [Theory]
    [InlineData("RR_P3_L1", "Pyro")]
    [InlineData("RR_P6_LEO", "Pyro")]
    [InlineData("RR_P2_L4", "Pyro")]
    [InlineData("RR_MIC_L5", "Stanton")]
    [InlineData("RR_CRU_LEO", "Stanton")]
    [InlineData("RR_HUR_L4", "Stanton")]
    [InlineData("RR_ARC_L3", "Stanton")]
    [InlineData("RR_S4_L5", "Stanton")]
    [InlineData("RR_S2_L1", "Stanton")]
    [InlineData("RR_JP_PyroStanton", "Pyro")]
    [InlineData("RR_JP_StantonPyro", "Stanton")]
    [InlineData("RR_JP_PyroNyx", "Pyro")]
    [InlineData("RR_JP_NyxPyro", "Nyx")]
    [InlineData("RR_JP_NyxCastra", "Nyx")]
    [InlineData("RR_JP_StantonMagnus", "Stanton")]
    [InlineData("RR_JP_StantonTerra", "Stanton")]
    [InlineData("Nyx_Levski", "Nyx")]
    [InlineData("Nyx_Kaboos", "Nyx")]
    [InlineData("Nyx_TSG_QVExtractionStation_020", "Nyx")]
    [InlineData("AsteroidClusterBase_Nyx_Social_Keeger_002", "Nyx")]
    [InlineData("AsteroidClusterBase_Pyro_Dungeon_Executive_001b", "Pyro")]
    [InlineData("Pyro1_ASD_Monorail_LazarusTransportHub_Phoenix_1A", "Pyro")]
    [InlineData("Pyro4_Outpost_col_m_scrp_indy_001", "Pyro")]
    [InlineData("Pyro5a_Outpost_col_m_trdpst_otlw_001", "Pyro")]
    [InlineData("Stanton2_Orison", "Stanton")]
    [InlineData("Stanton3_Area18", "Stanton")]
    [InlineData("Stanton4_NewBabbage", "Stanton")]
    [InlineData("Stanton1_Lorville", "Stanton")]
    [InlineData("Stanton2b_ASD_Delve_Facility_003", "Stanton")]
    [InlineData("Stanton2b_ShubinMining_SCD1", "Stanton")]
    [InlineData("Outpost_PAF_Stanton1b_Vivere_3", "Stanton")]
    [InlineData("Outpost_OLP_Stanton2b_Lamina", "Stanton")]
    [InlineData("TheCollectorAsteroid_Stanton2", "Stanton")]
    [InlineData("PrisonMine_Stanton1b", "Stanton")]
    [InlineData("GrimHEX", "Stanton")]
    public void A_place_code_names_the_system_it_is_in(string code, string system) =>
        Assert.Equal(system, GameLogPlace.SystemOf(code));

    [Theory]
    [InlineData("INVALID_LOCATION_ID")]  // seen in the logs: no place at all
    [InlineData("RR_JP_TerraStanton")]   // a gateway in a system the app does not know
    [InlineData("RR_X9_L1")]             // a rest stop body nobody has seen
    [InlineData("Onyx_Outpost_001")]     // "Onyx" is not Nyx
    [InlineData("SomeNewPlace_Station")]
    [InlineData("")]
    public void A_code_that_does_not_say_is_left_alone_not_guessed(string code) =>
        Assert.Null(GameLogPlace.SystemOf(code));

    [Theory]
    [InlineData("RR_CRU_LEO", "Seraphim Station")]
    [InlineData("RR_HUR_LEO", "Everus Harbor")]
    [InlineData("RR_ARC_LEO", "Baijini Point")]
    [InlineData("RR_MIC_LEO", "Port Tressler")]
    [InlineData("RR_MIC_L5", "microTech L5")]
    [InlineData("RR_CRU_L1", "Crusader L1")]
    [InlineData("RR_P3_L1", "Bloom L1")]
    [InlineData("RR_P6_LEO", "Terminus low orbit")]
    [InlineData("RR_JP_PyroStanton", "Pyro to Stanton jump point")]
    [InlineData("RR_JP_StantonPyro", "Stanton to Pyro jump point")]
    [InlineData("Nyx_Levski", "Levski")]
    [InlineData("Stanton2_Orison", "Orison")]
    [InlineData("Stanton3_Area18", "Area 18")]
    [InlineData("Stanton4_NewBabbage", "New Babbage")]
    [InlineData("Stanton1_Lorville", "Lorville")]
    [InlineData("GrimHEX", "Grim HEX")]
    [InlineData("Stanton2b_ASD_Delve_Facility_003", "Daymar: ASD Delve Facility 003")]
    [InlineData("Pyro1_ASD_Monorail_LazarusTransportHub_Phoenix_1A", "Pyro I: ASD Monorail LazarusTransportHub Phoenix 1A")]
    [InlineData("Nyx_TSG_QVExtractionStation_020", "TSG QVExtractionStation 020")]
    public void A_place_code_reads_as_a_place_name(string code, string name) =>
        Assert.Equal(name, GameLogPlace.NameOf(code));

    [Fact]
    public void A_request_line_gives_the_place_and_its_system_and_other_lines_give_nothing()
    {
        var fix = GameLogPlace.Parse(Request("RR_MIC_L5"));
        Assert.NotNull(fix);
        Assert.Equal("RR_MIC_L5", fix!.Code);
        Assert.Equal("Stanton", fix.System);
        Assert.Equal("microTech L5", fix.Place);
        Assert.Equal(new DateTime(2026, 12, 9, 23, 45, 39, 830, DateTimeKind.Utc).ToLocalTime(), fix.At);

        Assert.Null(GameLogPlace.Parse(Request("INVALID_LOCATION_ID")));
        Assert.Null(GameLogPlace.Parse("<2026-12-09T23:45:39.830Z> [Notice] <Query Inventory> Request[13] Inventory[204100515872:Location:4001550471]"));
        Assert.Null(GameLogPlace.Parse(""));
    }

    [Fact]
    public void The_player_name_in_the_line_never_reaches_the_result()
    {
        var fix = GameLogPlace.Parse(Request("RR_P3_L1").Replace("Tester", "SomeHandle"))!;
        Assert.DoesNotContain("SomeHandle", fix.Code + fix.Place + fix.System);
    }

    [Fact]
    public void The_trip_from_pyro_to_stanton_is_followed_place_by_place()
    {
        var tracker = new GameLogLocation();
        File.WriteAllLines(Path.Combine(_dir, "Game.log"),
        [
            Entered("Rough & Ready", "2026-12-09T22:44:46.596Z"),
            Request("RR_P3_L1", "2026-12-09T22:44:46.845Z"),
        ]);
        var pyro = tracker.Poll(_dir)!;
        Assert.Equal("Pyro", pyro.System);
        Assert.Equal("Bloom L1", pyro.Place);

        File.AppendAllLines(Path.Combine(_dir, "Game.log"), [Entered("UEE", "2026-12-09T23:36:12.543Z"), Request("RR_JP_PyroStanton", "2026-12-09T23:36:20.519Z")]);
        var gateway = tracker.Poll(_dir)!;
        Assert.Equal("Pyro", gateway.System);
        Assert.Equal("Pyro to Stanton jump point", gateway.Place);

        File.AppendAllLines(Path.Combine(_dir, "Game.log"), [Request("RR_JP_StantonPyro", "2026-12-09T23:40:34.933Z"), Request("RR_MIC_L5", "2026-12-09T23:45:39.830Z")]);
        var stanton = tracker.Poll(_dir)!;
        Assert.Equal("Stanton", stanton.System);
        Assert.Equal("microTech L5", stanton.Place);
    }

    [Fact]
    public void The_newest_notice_wins_whichever_kind_it_is()
    {
        File.WriteAllLines(Path.Combine(_dir, "Game.log"),
        [
            Request("Nyx_Levski", "2026-12-09T20:00:00.000Z"),
            Entered("Crusader Industries", "2026-12-09T20:10:00.000Z"),
        ]);
        Assert.Equal("Stanton", new GameLogLocation().Poll(_dir)!.System);

        File.WriteAllLines(Path.Combine(_dir, "Game.log"),
        [
            Entered("Crusader Industries", "2026-12-09T20:10:00.000Z"),
            Request("Nyx_Levski", "2026-12-09T20:20:00.000Z"),
        ]);
        var nyx = new GameLogLocation().Poll(_dir)!;
        Assert.Equal("Nyx", nyx.System);
        Assert.Equal("Levski", nyx.Place);
    }

    [Fact]
    public void Pyro_and_nyx_jurisdictions_name_their_systems_and_the_shared_ones_still_do_not()
    {
        Assert.Equal("Pyro", GameLogLocation.SystemOf("Rough & Ready"));
        Assert.Equal("Nyx", GameLogLocation.SystemOf("People's Alliance"));
        Assert.Null(GameLogLocation.SystemOf("Ungoverned"));
        Assert.Null(GameLogLocation.SystemOf("UEE"));
        Assert.Null(GameLogLocation.SystemOf("Monitored Space"));
    }

    [Fact]
    public void A_place_that_says_nothing_does_not_replace_the_last_system()
    {
        File.WriteAllLines(Path.Combine(_dir, "Game.log"), [Request("RR_P3_L1", "2026-12-09T22:00:00.000Z"), Request("INVALID_LOCATION_ID", "2026-12-09T22:05:00.000Z"), Request("RR_JP_TerraStanton", "2026-12-09T22:06:00.000Z")]);
        var found = new GameLogLocation().Poll(_dir)!;
        Assert.Equal("Pyro", found.System);
    }
}

public class GameLogPlaceRouteTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "placeroute-" + Guid.NewGuid().ToString("N"));

    public GameLogPlaceRouteTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Request(string code, string time) =>
        $"<{time}> [Notice] <RequestLocationInventory> Player[Tester] requested inventory for Location[{code}] [Team_CoreGameplayFeatures][Inventory]";

    [Fact]
    public void The_places_arrived_at_go_into_the_route_by_their_codes_and_unknown_ones_do_not()
    {
        File.WriteAllLines(Path.Combine(_dir, "Game.log"),
        [
            Request("RR_P3_L1", "2026-12-09T22:44:46.845Z"),
            Request("RR_JP_PyroStanton", "2026-12-09T23:36:20.519Z"),
            Request("INVALID_LOCATION_ID", "2026-12-09T23:38:00.000Z"),
            Request("RR_JP_StantonPyro", "2026-12-09T23:40:34.933Z"),
            Request("RR_MIC_L5", "2026-12-10T00:05:39.830Z"),
        ]);
        var tracker = new GameLogLocation();
        tracker.Poll(_dir);
        var route = tracker.TakeRoute();
        Assert.Equal(
            [new RouteStep("2026-12-09", "RR_P3_L1"), new RouteStep("2026-12-09", "RR_JP_PyroStanton"), new RouteStep("2026-12-09", "RR_JP_StantonPyro"), new RouteStep("2026-12-10", "RR_MIC_L5")],
            route);
    }
}

public class GameLogBuildInfoTests
{
    private const string Head = """
        <2026-12-09T22:43:32.330Z> BackupNameAttachment=" Build(13220821) 09 Dec 26 (17 43 28)"  -- used by backup system
        <2026-12-09T22:43:32.330Z> Log started on Wed Dec  9 22:43:32 2026
        <2026-12-09T22:43:32.330Z> Built on Nov 18 2026 13:20:14
        <2026-12-09T22:43:32.330Z> Running 64 bit version
        <2026-12-09T22:43:32.330Z> Executable: C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Bin64\StarCitizen.exe
        <2026-12-09T22:43:32.330Z> FileVersion: 4.10.201.48085
        <2026-12-09T22:43:32.330Z> ProductVersion: 4.10.201.48085
        """;

    [Fact]
    public void The_head_of_the_log_gives_the_version_the_build_and_the_channel()
    {
        var info = GameLogBuild.ParseInfo(Head)!;
        Assert.Equal("4.10.201.48085", info.Version);
        Assert.Equal("13220821", info.Build);
        Assert.Equal("LIVE", info.Channel);
        Assert.Equal("4.10.201.48085 LIVE", info.Text);
    }

    [Fact]
    public void Only_the_channel_is_taken_from_the_executable_path()
    {
        var info = GameLogBuild.ParseInfo(Head.Replace(@"C:\Program Files\Roberts Space Industries", @"D:\Users\SomeName\Games"))!;
        Assert.Equal("LIVE", info.Channel);
        Assert.DoesNotContain("SomeName", info.Text);
        Assert.Equal("PTU", GameLogBuild.ParseInfo(Head.Replace(@"\LIVE\", @"\PTU\"))!.Channel);
        Assert.Null(GameLogBuild.ParseInfo(Head.Replace(@"\LIVE\", @"\My Odd Folder Name That Is Long\"))!.Channel);
    }

    [Fact]
    public void A_log_without_a_version_gives_nothing()
    {
        Assert.Null(GameLogBuild.ParseInfo("<2026-12-09T22:43:32.330Z> Log started"));
        Assert.Equal("4.10.201.48085", GameLogBuild.ParseInfo("ProductVersion: 4.10.201.48085")!.Text);
    }
}
