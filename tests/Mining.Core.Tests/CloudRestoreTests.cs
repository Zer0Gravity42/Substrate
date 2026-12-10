using System.Text.Json.Nodes;
using Mining.Core.Account;

namespace Mining.Core.Tests;

public sealed class CloudRestoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cloud-restore-" + Guid.NewGuid().ToString("N"));
    private readonly CloudRestore.Files _files;

    public CloudRestoreTests()
    {
        Directory.CreateDirectory(_dir);
        _files = new CloudRestore.Files(
            Pending: Path.Combine(_dir, "restore-pending.json"),
            Ledger: Path.Combine(_dir, "refinery-ledger.json"),
            Stats: Path.Combine(_dir, "stats.json"),
            Career: Path.Combine(_dir, "career.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string CloudLedger = """[{"id":"cloud-1:a","day":"2026-12-01"}]""";
    private const string CloudCareer = """{"version":1,"counts":{"clusters":7},"unlocked":{"a01":"2026-12-01"}}""";

    private static string CloudJson() => CloudSave.Build(CloudLedger, null, CloudCareer, "2026-12-09");

    [Fact]
    public void Nothing_waiting_does_nothing()
    {
        Assert.Equal(CloudRestore.Outcome.None, CloudRestore.ApplyPending(_files));
        Assert.False(File.Exists(_files.Ledger));
    }

    [Fact]
    public void On_a_new_pc_the_cloud_files_are_written_and_the_waiting_save_is_removed()
    {
        CloudRestore.Stage(_files.Pending, CloudJson());

        Assert.Equal(CloudRestore.Outcome.Applied, CloudRestore.ApplyPending(_files));

        Assert.Contains("cloud-1:a", File.ReadAllText(_files.Ledger));
        Assert.Equal(7, JsonNode.Parse(File.ReadAllText(_files.Career))!["counts"]!["clusters"]!.GetValue<int>());
        Assert.False(File.Exists(_files.Pending));
        Assert.False(File.Exists(_files.Stats));
    }

    [Fact]
    public void With_local_files_the_two_are_merged_and_the_local_ones_are_kept_as_before_restore()
    {
        const string localLedger = """[{"id":"local-1:a","day":"2026-12-05"}]""";
        const string localCareer = """{"version":1,"counts":{"clusters":3},"unlocked":{"a02":"2026-12-05"}}""";
        File.WriteAllText(_files.Ledger, localLedger);
        File.WriteAllText(_files.Career, localCareer);
        CloudRestore.Stage(_files.Pending, CloudJson());

        Assert.Equal(CloudRestore.Outcome.Applied, CloudRestore.ApplyPending(_files));

        var ledger = File.ReadAllText(_files.Ledger);
        Assert.Contains("local-1:a", ledger);
        Assert.Contains("cloud-1:a", ledger);
        var career = JsonNode.Parse(File.ReadAllText(_files.Career))!;
        Assert.Equal(7, career["counts"]!["clusters"]!.GetValue<int>());
        Assert.NotNull(career["unlocked"]!["a01"]);
        Assert.NotNull(career["unlocked"]!["a02"]);
        Assert.Equal(localLedger, File.ReadAllText(_files.Ledger + ".before-restore"));
        Assert.Equal(localCareer, File.ReadAllText(_files.Career + ".before-restore"));
    }

    [Fact]
    public void A_waiting_save_that_cannot_be_read_is_set_aside_and_the_local_files_are_untouched()
    {
        File.WriteAllText(_files.Ledger, "[]");
        File.WriteAllText(_files.Pending, "not json");

        Assert.Equal(CloudRestore.Outcome.Bad, CloudRestore.ApplyPending(_files));

        Assert.Equal("[]", File.ReadAllText(_files.Ledger));
        Assert.False(File.Exists(_files.Pending));
        Assert.True(File.Exists(_files.Pending + ".bad"));
    }

    [Fact]
    public void A_local_file_that_cannot_be_read_stops_the_restore_and_keeps_the_waiting_save()
    {
        File.WriteAllText(_files.Ledger, "[]");
        CloudRestore.Stage(_files.Pending, CloudJson());
        using (File.Open(_files.Ledger, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(CloudRestore.Outcome.Failed, CloudRestore.ApplyPending(_files));
        }

        Assert.True(File.Exists(_files.Pending));
        Assert.Equal("[]", File.ReadAllText(_files.Ledger));
    }

    [Fact]
    public void The_upload_joins_this_pcs_files_with_the_cloud_so_another_pcs_save_is_not_lost()
    {
        var local = new LocalState("""[{"id":"local-1:a"}]""", null, """{"version":1,"counts":{"clusters":3}}""");

        var upload = CloudSave.Parse(CloudRestore.UploadJson(local, CloudJson(), "2026-12-10"))!;

        Assert.Equal("2026-12-10", upload.Day);
        Assert.Contains("local-1:a", upload.Ledger);
        Assert.Contains("cloud-1:a", upload.Ledger);
        Assert.Contains("\"clusters\":7", upload.Career);
    }

    [Fact]
    public void With_no_cloud_save_the_upload_is_this_pcs_files()
    {
        var local = new LocalState("""[{"id":"local-1:a"}]""", null, null);

        var upload = CloudSave.Parse(CloudRestore.UploadJson(local, null, "2026-12-10"))!;

        Assert.Contains("local-1:a", upload.Ledger);
        Assert.Null(upload.Career);
    }

    [Fact]
    public void Reading_the_local_files_gives_null_for_a_missing_one()
    {
        File.WriteAllText(_files.Stats, "{}");

        var local = CloudRestore.ReadLocal(_files);

        Assert.Null(local.Ledger);
        Assert.Equal("{}", local.Stats);
        Assert.Null(local.Career);
    }

    [Fact]
    public void A_waiting_save_with_a_repeated_key_is_set_aside_not_thrown()
    {
        File.WriteAllText(_files.Pending, """{"version":1,"day":"2026-12-09","version":1}""");

        Assert.Equal(CloudRestore.Outcome.Bad, CloudRestore.ApplyPending(_files));
        Assert.True(File.Exists(_files.Pending + ".bad"));
    }

    [Fact]
    public void The_sharing_buffer_in_stats_never_goes_into_a_save()
    {
        var save = CloudSave.Build(null, """{"version":1,"lifetime":{"rocksScanned":5},"share":{"pending":{"routes":["x"]}}}""", null, "2026-12-10");

        Assert.DoesNotContain("routes", save);
        Assert.Contains("rocksScanned", save);
    }
}
