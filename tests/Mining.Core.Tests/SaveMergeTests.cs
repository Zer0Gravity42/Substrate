using System.Text.Json.Nodes;
using Mining.Core.Account;
using Mining.Core.Career;
using Mining.Core.Ores;
using Mining.Core.Refining;
using Mining.Core.Stats;

namespace Mining.Core.Tests;

public sealed class SaveMergeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "save-merge-" + Guid.NewGuid().ToString("N"));

    public SaveMergeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static LedgerEntry Entry(string id, string material, double? scuOut = 10) =>
        new(id, "2026-12-09", "ARC-L1", "Dinyx", material, 500, 20, scuOut, 1000, 5000, 90, false);

    // The real files, written by the real classes, as they are on disk.
    private string LedgerText(string name, params LedgerEntry[] entries)
    {
        var path = Path.Combine(_dir, name + "-ledger.json");
        var ledger = new RefineryLedger(path);
        foreach (var e in entries) ledger.Add(e);
        return File.ReadAllText(path);
    }

    private string StatsText(string name, Action<MiningStats> fill)
    {
        var path = Path.Combine(_dir, name + "-stats.json");
        var stats = MiningStats.Load(path, OreCatalog.Default);
        fill(stats);
        stats.Save();
        return File.ReadAllText(path);
    }

    private string CareerText(string name, Action<CareerStore> fill)
    {
        var path = Path.Combine(_dir, name + "-career.json");
        var store = new CareerStore(path);
        fill(store);
        store.Save();
        return File.ReadAllText(path);
    }

    private IReadOnlyList<LedgerEntry> ReadLedger(string text)
    {
        var path = Path.Combine(_dir, "read-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        var ledger = new RefineryLedger(path);
        ledger.Load();
        Assert.Null(ledger.LoadProblem);
        return ledger.Entries;
    }

    private StatsCounters ReadStats(string text)
    {
        var path = Path.Combine(_dir, "read-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        return MiningStats.Load(path, OreCatalog.Default).Lifetime;
    }

    private CareerStore ReadCareer(string text)
    {
        var path = Path.Combine(_dir, "read-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, text);
        var store = new CareerStore(path);
        store.Load();
        Assert.Null(store.LoadProblem);
        return store;
    }

    private static CloudState Cloud(string? ledger, string? stats, string? career) =>
        CloudSave.Parse(CloudSave.Build(ledger, stats, career, "2026-12-09"))!;

    [Fact]
    public void Build_puts_each_file_in_as_json_with_the_version_and_day()
    {
        var ledger = LedgerText("a", Entry("o1:0", "Gold"));
        var stats = StatsText("a", s => s.RefineryOrderAdded());
        var career = CareerText("a", c => c.Counts.DistinctClusters = 3);

        var save = JsonNode.Parse(CloudSave.Build(ledger, stats, career, "2026-12-10"))!.AsObject();

        Assert.Equal(1, (int)save["version"]!);
        Assert.Equal("2026-12-10", (string)save["day"]!);
        Assert.Equal("o1:0", (string)save["ledger"]![0]!["id"]!);
        Assert.Equal(1, (int)save["stats"]!["Lifetime"]!["RefineryOrdersAdded"]!);
        Assert.Equal(3, (int)save["career"]!["counts"]!["distinctClusters"]!);
    }

    [Fact]
    public void Build_leaves_out_a_file_that_is_missing_or_not_valid()
    {
        var save = JsonNode.Parse(CloudSave.Build(null, "{ not json", "[]", "2026-12-10"))!.AsObject();

        Assert.False(save.ContainsKey("ledger"));
        Assert.False(save.ContainsKey("stats"));
        Assert.False(save.ContainsKey("career"));
    }

    [Fact]
    public void Parse_reads_back_what_build_made()
    {
        var ledger = LedgerText("a", Entry("o1:0", "Gold"));
        var cloud = CloudSave.Parse(CloudSave.Build(ledger, null, null, "2026-12-10"));

        Assert.NotNull(cloud);
        Assert.Equal("2026-12-10", cloud.Day);
        Assert.Equal("o1:0", ReadLedger(cloud.Ledger!).Single().Id);
        Assert.Null(cloud.Stats);
        Assert.Null(cloud.Career);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"day":"2026-12-10"}""")]
    [InlineData("""{"version":1}""")]
    public void Parse_refuses_a_save_it_cannot_use(string json)
    {
        Assert.Null(CloudSave.Parse(json));
    }

    [Fact]
    public void Ledger_entries_are_joined_by_id_and_local_wins_on_the_same_id()
    {
        var local = LedgerText("local", Entry("o1:0", "Gold", scuOut: 11), Entry("o2:0", "Iron"));
        var cloud = LedgerText("cloud", Entry("o1:0", "Gold", scuOut: 99), Entry("o3:0", "Quantanium"));

        var merged = SaveMerge.Merge(new LocalState(local, null, null), Cloud(cloud, null, null));

        var entries = ReadLedger(merged.Ledger!);
        Assert.Equal(["o1:0", "o2:0", "o3:0"], entries.Select(e => e.Id).ToArray());
        Assert.Equal(11, entries.Single(e => e.Id == "o1:0").ScuOut);
    }

    [Fact]
    public void Ledger_entries_without_an_id_are_never_dropped()
    {
        var merged = SaveMerge.Merge(
            new LocalState("""[{"day":"2026-12-01","note":"a"}]""", null, null),
            Cloud("""[{"day":"2026-12-02","note":"b"},{"day":"2026-12-01","note":"a"}]""", null, null));

        var arr = JsonNode.Parse(merged.Ledger!)!.AsArray();
        Assert.Equal(["a", "b"], arr.Select(n => (string)n!["note"]!).ToArray());
    }

    [Fact]
    public void Stats_counters_take_the_larger_value_per_field()
    {
        var local = StatsText("local", s =>
        {
            s.RefineryOrderAdded(); s.RefineryOrderAdded(); s.RefineryOrderAdded();
            s.RefineryOrderCompleted();
        });
        var cloud = StatsText("cloud", s =>
        {
            s.RefineryOrderAdded();
            s.RefineryOrderCompleted(); s.RefineryOrderCompleted();
            s.StartSession(DateTime.UtcNow);
        });

        var merged = ReadStats(SaveMerge.Merge(new LocalState(null, local, null), Cloud(null, cloud, null)).Stats!);

        Assert.Equal(3, merged.RefineryOrdersAdded);
        Assert.Equal(2, merged.RefineryOrdersCompleted);
        Assert.Equal(1, merged.Sessions);
    }

    [Fact]
    public void Per_key_and_per_day_counts_take_the_larger_value_for_each_key()
    {
        var local = """{"Version":1,"Lifetime":{"PingsByState":{"match":5,"ground":1},"ScansPerOre":{"Gold":2}}}""";
        var cloud = """{"Version":1,"Lifetime":{"PingsByState":{"match":3,"salvage":4},"ScansPerOre":{"Gold":7,"Iron":1}}}""";

        var merged = ReadStats(SaveMerge.Merge(new LocalState(null, local, null), Cloud(null, cloud, null)).Stats!);

        Assert.Equal(5, merged.PingsByState["match"]);
        Assert.Equal(1, merged.PingsByState["ground"]);
        Assert.Equal(4, merged.PingsByState["salvage"]);
        Assert.Equal(7, merged.ScansPerOre["Gold"]);
        Assert.Equal(1, merged.ScansPerOre["Iron"]);
    }

    [Fact]
    public void Career_days_counts_and_sets_merge_without_doubling()
    {
        var local = CareerText("local", c =>
        {
            c.Counts.DistinctClusters = 40;
            c.Counts.ClustersByDay["2026-12-08"] = 9;
            c.Counts.ClustersByDay["2026-12-09"] = 2;
            c.Counts.OreKinds.Add("Gold");
            c.Counts.RockXpTotal = 7.5;
        });
        var cloud = CareerText("cloud", c =>
        {
            c.Counts.DistinctClusters = 12;
            c.Counts.ClustersByDay["2026-12-09"] = 6;
            c.Counts.ClustersByDay["2026-12-10"] = 4;
            c.Counts.OreKinds.Add("Iron");
            c.Counts.OreKinds.Add("Gold");
            c.Counts.RockXpTotal = 9.25;
            c.Counts.RocksBackfilled = true;
        });

        var merged = ReadCareer(SaveMerge.Merge(new LocalState(null, null, local), Cloud(null, null, cloud)).Career!);

        Assert.Equal(40, merged.Counts.DistinctClusters);
        Assert.Equal(9, merged.Counts.ClustersByDay["2026-12-08"]);
        Assert.Equal(6, merged.Counts.ClustersByDay["2026-12-09"]);
        Assert.Equal(4, merged.Counts.ClustersByDay["2026-12-10"]);
        Assert.Equal(["Gold", "Iron"], merged.Counts.OreKinds.Order().ToArray());
        Assert.Equal(9.25, merged.Counts.RockXpTotal);
        Assert.True(merged.Counts.RocksBackfilled);
    }

    [Fact]
    public void Achievements_are_the_union_with_the_earliest_day()
    {
        var local = CareerText("local", c => { c.Unlocked["a01"] = "2026-12-09"; c.Unlocked["a02"] = "2026-12-01"; });
        var cloud = CareerText("cloud", c => { c.Unlocked["a01"] = "2026-12-03"; c.Unlocked["a03"] = "2026-12-05"; c.Unlocked["a02"] = "2026-12-04"; });

        var merged = ReadCareer(SaveMerge.Merge(new LocalState(null, null, local), Cloud(null, null, cloud)).Career!);

        Assert.Equal("2026-12-03", merged.Unlocked["a01"]);
        Assert.Equal("2026-12-01", merged.Unlocked["a02"]);
        Assert.Equal("2026-12-05", merged.Unlocked["a03"]);
    }

    [Fact]
    public void Unknown_members_on_either_side_are_kept()
    {
        var merged = SaveMerge.Merge(
            new LocalState(
                """[{"id":"o1:0","futureField":"x"}]""",
                """{"Version":1,"Lifetime":{"Sessions":1,"NewCounter":3},"LocalOnly":{"a":1}}""",
                """{"version":1,"counts":{"distinctClusters":1},"unlocked":{},"newPart":[1,2]}"""),
            Cloud(
                """[{"id":"o2:0","otherField":true}]""",
                """{"Version":1,"Lifetime":{"Sessions":2,"CloudCounter":8},"CloudOnly":"y"}""",
                """{"version":1,"counts":{"distinctClusters":2,"laterCount":5},"unlocked":{},"newPart":[2,3]}"""));

        var ledger = JsonNode.Parse(merged.Ledger!)!.AsArray();
        Assert.Equal("x", (string)ledger[0]!["futureField"]!);
        Assert.True((bool)ledger[1]!["otherField"]!);

        var stats = JsonNode.Parse(merged.Stats!)!.AsObject();
        Assert.Equal(2, (int)stats["Lifetime"]!["Sessions"]!);
        Assert.Equal(3, (int)stats["Lifetime"]!["NewCounter"]!);
        Assert.Equal(8, (int)stats["Lifetime"]!["CloudCounter"]!);
        Assert.Equal(1, (int)stats["LocalOnly"]!["a"]!);
        Assert.Equal("y", (string)stats["CloudOnly"]!);

        var career = JsonNode.Parse(merged.Career!)!.AsObject();
        Assert.Equal(5, (int)career["counts"]!["laterCount"]!);
        Assert.Equal([1, 2, 3], career["newPart"]!.AsArray().Select(n => (int)n!).ToArray());
    }

    [Fact]
    public void The_sharing_buffer_is_never_taken_from_the_cloud()
    {
        var local = StatsText("local", s => s.RefineryOrderAdded());
        var cloud = StatsText("cloud", s => { s.SetSharing(true); s.RefineryOrderAdded(); });

        var merged = JsonNode.Parse(SaveMerge.Merge(new LocalState(null, local, null), Cloud(null, cloud, null)).Stats!)!.AsObject();

        Assert.True(merged["Share"] is null);
    }

    [Fact]
    public void The_local_sharing_buffer_stays_as_it_was()
    {
        var local = StatsText("local", s => { s.SetSharing(true); s.RefineryOrderAdded(); });
        var cloud = StatsText("cloud", s => { s.SetSharing(true); for (var i = 0; i < 5; i++) s.RefineryOrderAdded(); });

        var merged = JsonNode.Parse(SaveMerge.Merge(new LocalState(null, local, null), Cloud(null, cloud, null)).Stats!)!.AsObject();

        Assert.Equal(1, (int)merged["Share"]!["Pending"]!["RefineryAdded"]!);
        Assert.Equal(5, (int)merged["Lifetime"]!["RefineryOrdersAdded"]!);
    }

    [Fact]
    public void A_newer_file_version_in_the_cloud_never_replaces_this_pcs_version()
    {
        // stats.json of another version is read as empty, so taking the larger version would lose every count.
        var merged = SaveMerge.Merge(
            new LocalState(null, """{"Version":1,"Lifetime":{"Sessions":1}}""", """{"version":1,"counts":{}}"""),
            Cloud(null, """{"Version":2,"Lifetime":{"Sessions":9}}""", """{"version":3,"counts":{}}"""));

        Assert.Equal(1, (int)JsonNode.Parse(merged.Stats!)!["Version"]!);
        Assert.Equal(1, (int)JsonNode.Parse(merged.Career!)!["version"]!);
        Assert.Equal(9, ReadStats(merged.Stats!).Sessions);
    }

    [Fact]
    public void An_empty_cloud_leaves_local_as_it_was()
    {
        var ledger = LedgerText("local", Entry("o1:0", "Gold"));
        var stats = StatsText("local", s => s.RefineryOrderAdded());
        var career = CareerText("local", c => c.Unlocked["a01"] = "2026-12-09");

        var merged = SaveMerge.Merge(new LocalState(ledger, stats, career), Cloud(null, null, null));

        Assert.Equal("o1:0", ReadLedger(merged.Ledger!).Single().Id);
        Assert.Equal(1, ReadStats(merged.Stats!).RefineryOrdersAdded);
        Assert.Equal("2026-12-09", ReadCareer(merged.Career!).Unlocked["a01"]);
    }

    [Fact]
    public void Nothing_local_takes_the_cloud_copy_whole()
    {
        var ledger = LedgerText("cloud", Entry("o1:0", "Gold"), Entry("o1:1", "Iron"));
        var stats = StatsText("cloud", s => { s.RefineryOrderAdded(); s.RefineryOrderCompleted(); });
        var career = CareerText("cloud", c => { c.Counts.Rocks = 77; c.Unlocked["a01"] = "2026-12-09"; });

        var merged = SaveMerge.Merge(new LocalState(null, null, null), Cloud(ledger, stats, career));

        Assert.Equal(2, ReadLedger(merged.Ledger!).Count);
        Assert.Equal(1, ReadStats(merged.Stats!).RefineryOrdersCompleted);
        Assert.Equal(77, ReadCareer(merged.Career!).Counts.Rocks);
    }

    [Fact]
    public void Nothing_on_either_side_gives_nothing_to_write()
    {
        var merged = SaveMerge.Merge(new LocalState(null, null, null), Cloud(null, null, null));

        Assert.Null(merged.Ledger);
        Assert.Null(merged.Stats);
        Assert.Null(merged.Career);
    }

    [Fact]
    public void A_local_file_that_is_not_valid_is_replaced_by_the_cloud_copy()
    {
        var career = CareerText("cloud", c => c.Counts.Rocks = 5);

        var merged = SaveMerge.Merge(new LocalState("{ broken", null, "{ broken"), Cloud(null, null, career));

        Assert.Null(merged.Ledger);
        Assert.Equal(5, ReadCareer(merged.Career!).Counts.Rocks);
    }

    [Fact]
    public void Clusters_found_on_different_days_on_two_pcs_are_counted_in_the_total()
    {
        var local = """{"version":1,"counts":{"distinctClusters":10,"clustersByDay":{"2026-12-01":10}}}""";
        var cloud = """{"version":1,"counts":{"distinctClusters":5,"clustersByDay":{"2026-12-02":5}}}""";

        var merged = SaveMerge.Merge(new LocalState(null, null, local), new CloudState("2026-12-02", null, null, cloud));

        Assert.Equal(15, JsonNode.Parse(merged.Career!)!["counts"]!["distinctClusters"]!.GetValue<int>());
    }

    [Fact]
    public void Clusters_counted_on_the_same_day_on_both_sides_are_not_doubled()
    {
        var both = """{"version":1,"counts":{"distinctClusters":10,"clustersByDay":{"2026-12-01":10}}}""";

        var merged = SaveMerge.Merge(new LocalState(null, null, both), new CloudState("2026-12-01", null, null, both));

        Assert.Equal(10, JsonNode.Parse(merged.Career!)!["counts"]!["distinctClusters"]!.GetValue<int>());
    }
}
