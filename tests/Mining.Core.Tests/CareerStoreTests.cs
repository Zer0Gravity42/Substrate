using Mining.Core.Career;

namespace Mining.Core.Tests;

public sealed class CareerStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "career-store-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "career.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Round_trip_keeps_counts_and_unlocks()
    {
        var a = new CareerStore(FilePath);
        a.Counts.DistinctClusters = 41;
        a.Counts.OreKinds.Add("Gold");
        a.Counts.ClustersByDay["2026-12-09"] = 12;
        a.Counts.RockXpTotal = 7.5;
        a.Unlocked["a01"] = "2026-12-09";
        a.Save();

        var b = new CareerStore(FilePath);
        b.Load();

        Assert.Null(b.LoadProblem);
        Assert.Equal(41, b.Counts.DistinctClusters);
        Assert.Contains("Gold", b.Counts.OreKinds);
        Assert.Equal(12, b.Counts.ClustersByDay["2026-12-09"]);
        Assert.Equal(7.5, b.Counts.RockXpTotal);
        Assert.Equal("2026-12-09", b.Unlocked["a01"]);
    }

    [Fact]
    public void A_missing_file_starts_empty_with_no_problem()
    {
        var s = new CareerStore(FilePath);
        s.Load();
        Assert.Null(s.LoadProblem);
        Assert.Equal(0, s.Counts.DistinctClusters);
        Assert.Empty(s.Unlocked);
    }

    [Fact]
    public void A_corrupt_file_is_kept_as_bad_and_counts_start_empty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        var s = new CareerStore(FilePath);
        s.Load();

        Assert.NotNull(s.LoadProblem);
        Assert.True(File.Exists(FilePath + ".bad"));
        Assert.Equal(0, s.Counts.DistinctClusters);
    }

    [Fact]
    public void A_file_that_could_not_be_read_is_never_overwritten()
    {
        var a = new CareerStore(FilePath);
        a.Counts.DistinctClusters = 500;
        a.Save();
        var before = File.ReadAllText(FilePath);

        var b = new CareerStore(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            b.Load();
        Assert.NotNull(b.LoadProblem);
        b.Counts.DistinctClusters = 1;
        b.Save();

        Assert.Equal(before, File.ReadAllText(FilePath));
    }

    [Fact]
    public void With_no_path_it_lives_in_memory_only()
    {
        var s = new CareerStore(null);
        s.Load();
        s.Counts.Rocks = 3;
        s.Save();
        Assert.Equal(3, s.Counts.Rocks);
    }
}
