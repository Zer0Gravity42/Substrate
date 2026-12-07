using Mining.Core.Training;

namespace Mining.Core.Tests;

public class UploadQueueTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "upload-queue-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    public UploadQueueTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private void Pair(string name, DateTime written, string json = """{"frameWidth":3840,"frameHeight":2160}""")
    {
        var png = Path.Combine(_dir, name);
        var side = Path.ChangeExtension(png, ".json");
        File.WriteAllBytes(png, [0x89, 0x50, 0x4e, 0x47]);
        File.WriteAllText(side, json);
        File.SetLastWriteTimeUtc(png, written);
        File.SetLastWriteTimeUtc(side, written);
    }

    [Fact]
    public void Finished_pairs_come_oldest_first()
    {
        Pair("argo-fov86-0002.png", Now.AddMinutes(-5));
        Pair("argo-fov86-0001.png", Now.AddMinutes(-9));
        var items = UploadQueue.Scan(_dir, Now, new UploadState());
        Assert.Equal(["argo-fov86-0001.png", "argo-fov86-0002.png"], items.Select(i => i.Name));
    }

    [Fact]
    public void A_capture_still_being_written_waits()
    {
        Pair("argo-fov86-0001.png", Now.AddSeconds(-10));
        Assert.Empty(UploadQueue.Scan(_dir, Now, new UploadState()));
        Assert.Single(UploadQueue.Scan(_dir, Now.AddSeconds(25), new UploadState()));
    }

    [Fact]
    public void A_png_without_its_sidecar_or_with_a_broken_one_is_skipped()
    {
        File.WriteAllBytes(Path.Combine(_dir, "argo-fov86-0001.png"), [1]);
        Pair("argo-fov86-0002.png", Now.AddMinutes(-5), json: "{not json");
        Assert.Empty(UploadQueue.Scan(_dir, Now, new UploadState()));
    }

    [Fact]
    public void Files_not_named_like_a_capture_are_skipped()
    {
        Pair("evil.png", Now.AddMinutes(-5));
        Pair("argo-fov86-0001-crop1.png", Now.AddMinutes(-5));
        Assert.Empty(UploadQueue.Scan(_dir, Now, new UploadState()));
    }

    [Fact]
    public void Captures_already_sent_are_skipped()
    {
        Pair("argo-fov86-0001.png", Now.AddMinutes(-5));
        var state = new UploadState();
        state.Record(new UploadState.SentRecord("argo-fov86-0001.png", "ab", "luke/2026-12-07/s/argo-fov86-0001.png", Now.ToString("O")));
        Assert.Empty(UploadQueue.Scan(_dir, Now, state));
    }

    [Fact]
    public void A_missing_folder_gives_nothing()
    {
        Assert.Empty(UploadQueue.Scan(Path.Combine(_dir, "nope"), Now, new UploadState()));
    }

    [Fact]
    public void State_survives_a_save_and_load()
    {
        var path = Path.Combine(_dir, UploadState.FileName);
        var state = new UploadState();
        state.Record(new UploadState.SentRecord("argo-fov86-0001.png", "ab", "k", Now.ToString("O")));
        state.CountToday(new DateOnly(2026, 12, 7), 900);
        state.Save(path);

        var back = UploadState.Load(path);
        Assert.True(back.Has("argo-fov86-0001.png"));
        Assert.Equal((1, 900L), back.TodayFor(new DateOnly(2026, 12, 7)));
    }

    [Fact]
    public void A_corrupt_state_file_loads_empty_rather_than_stopping_uploads()
    {
        var path = Path.Combine(_dir, UploadState.FileName);
        File.WriteAllText(path, "{{{");
        var back = UploadState.Load(path);
        Assert.Empty(back.Sent);
    }

    [Fact]
    public void The_daily_count_starts_again_on_a_new_day()
    {
        var state = new UploadState();
        state.CountToday(new DateOnly(2026, 12, 7), 500);
        state.CountToday(new DateOnly(2026, 12, 8), 300);
        Assert.Equal((0, 0L), state.TodayFor(new DateOnly(2026, 12, 7)));
        Assert.Equal((1, 300L), state.TodayFor(new DateOnly(2026, 12, 8)));
    }
}
