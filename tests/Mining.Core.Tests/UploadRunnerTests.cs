using System.Net;
using System.Text.Json;
using Mining.Core.Reading;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public class UploadRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "upload-runner-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _auto;
    private readonly string _outbox;
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly byte[] Png = [0x89, 0x50, 0x4e, 0x47, 1, 2, 3, 4];

    public UploadRunnerTests()
    {
        _auto = Path.Combine(_root, "auto");
        _outbox = Path.Combine(_auto, "outbox");
        Directory.CreateDirectory(_auto);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Records every PUT and answers with the outcome the test chose for each file name.</summary>
    private sealed class FakeTransport(Func<string, UploadResult> answer) : IFrameTransport
    {
        public List<(string Path, byte[] Body, string Type, string Sha)> Calls { get; } = [];

        public Task<UploadResult> PutAsync(string path, byte[] body, string contentType, string sha256, CancellationToken cancel)
        {
            Calls.Add((path, body, contentType, sha256));
            return Task.FromResult(answer(path));
        }
    }

    private static UploadResult Accepted(string path) => new(UploadOutcome.Accepted, "stored", "luke/" + path);

    private static readonly CropWriter FakeCrop = (src, rect, dest) =>
    {
        File.WriteAllBytes(dest, File.ReadAllBytes(src));
        return true;
    };

    private UploadItem Capture(string name, string sidecar)
    {
        var png = Path.Combine(_auto, name);
        var json = Path.ChangeExtension(png, ".json");
        File.WriteAllBytes(png, Png);
        File.WriteAllText(json, sidecar);
        File.SetLastWriteTimeUtc(png, Now.AddMinutes(-5));
        File.SetLastWriteTimeUtc(json, Now.AddMinutes(-5));
        return new UploadItem(name, png, json, Now.AddMinutes(-5));
    }

    private const string PanelSidecar = """
        { "frameWidth": 3840, "frameHeight": 2160, "auto": "corrected",
          "panel": { "bounds": { "x": 2640, "y": 900, "width": 330, "height": 580 } } }
        """;

    private const string PingSidecar = """
        { "frameWidth": 3840, "frameHeight": 2160, "auto": "unclear ping",
          "pings": [
            { "state": "Unclear", "bounds": { "x": 2000, "y": 1000, "width": 60, "height": 60 } },
            { "state": "Unclear", "bounds": { "x": 300,  "y": 300,  "width": 60, "height": 60 } } ] }
        """;

    private Task<CaptureSend> Send(UploadItem item, IFrameTransport t, UploadState state, bool keep = false, CropWriter? crop = null) =>
        UploadRunner.SendAsync(item, t, state, _outbox, crop ?? FakeCrop, "s-test", Now, Today, deleteOriginals: !keep, default);

    [Fact]
    public async Task A_panel_capture_goes_as_one_png_and_sidecar_and_leaves_the_auto_folder()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var transport = new FakeTransport(Accepted);
        var state = new UploadState();

        var result = await Send(item, transport, state);

        Assert.True(result.Finished);
        Assert.Equal(1, result.Sent);
        Assert.Equal(["v1/frames/s-test/argo-fov86-0001.png", "v1/frames/s-test/argo-fov86-0001.json"], transport.Calls.Select(c => c.Path));
        Assert.Equal(["image/png", "application/json"], transport.Calls.Select(c => c.Type));
        Assert.True(state.Has("argo-fov86-0001.png"));
        Assert.False(File.Exists(item.PngPath));
        Assert.False(File.Exists(item.JsonPath));
        Assert.Empty(Directory.EnumerateFiles(_outbox));
    }

    [Fact]
    public async Task The_sidecar_sent_says_where_the_crop_came_from()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var transport = new FakeTransport(Accepted);
        await Send(item, transport, new UploadState());

        var json = JsonDocument.Parse(transport.Calls[1].Body).RootElement;
        Assert.Equal(2440, json.GetProperty("cropX").GetInt32());
        Assert.Equal(700, json.GetProperty("cropY").GetInt32());
        Assert.Equal(730, json.GetProperty("cropWidth").GetInt32());
        Assert.Equal(980, json.GetProperty("cropHeight").GetInt32());
        Assert.Equal("argo-fov86-0001.png", json.GetProperty("sourceFile").GetString());
        Assert.Equal(3840, json.GetProperty("frameWidth").GetInt32());
    }

    [Fact]
    public async Task A_ping_capture_sends_one_pair_per_unclear_ping()
    {
        var item = Capture("argo-fov86-0002.png", PingSidecar);
        var transport = new FakeTransport(Accepted);
        var state = new UploadState();

        var result = await Send(item, transport, state);

        Assert.True(result.Finished);
        Assert.Equal(2, result.Sent);
        Assert.Equal(
            ["argo-fov86-0002-crop1.png", "argo-fov86-0002-crop1.json", "argo-fov86-0002-crop2.png", "argo-fov86-0002-crop2.json"],
            transport.Calls.Select(c => Path.GetFileName(c.Path)));
        Assert.True(state.Has("argo-fov86-0002-crop1.png"));
        Assert.True(state.Has("argo-fov86-0002-crop2.png"));
    }

    [Fact]
    public async Task A_refused_png_stops_the_capture_and_keeps_it_locally()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var transport = new FakeTransport(_ => new UploadResult(UploadOutcome.Refused, "invite code not accepted"));
        var state = new UploadState();

        var result = await Send(item, transport, state);

        Assert.False(result.Finished);
        Assert.Equal(UploadOutcome.Refused, result.Stopped!.Outcome);
        Assert.Single(transport.Calls); // the sidecar is not sent after a refused PNG
        Assert.Empty(state.Sent);
        Assert.True(File.Exists(item.PngPath));
        Assert.True(File.Exists(item.JsonPath));
    }

    [Fact]
    public async Task A_rejected_sidecar_keeps_the_capture_and_records_nothing_as_sent()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var transport = new FakeTransport(path => path.EndsWith(".json")
            ? new UploadResult(UploadOutcome.Rejected, "not a JSON file")
            : Accepted(path));
        var state = new UploadState();

        var result = await Send(item, transport, state);

        Assert.Equal(UploadOutcome.Rejected, result.Stopped!.Outcome);
        Assert.Empty(state.Sent);
        Assert.True(File.Exists(item.PngPath));
    }

    [Fact]
    public async Task A_rejected_capture_is_not_offered_again_but_a_refused_one_is()
    {
        var rejected = Capture("argo-fov86-0001.png", PanelSidecar);
        var state = new UploadState();
        await Send(rejected, new FakeTransport(_ => new UploadResult(UploadOutcome.Rejected, "file too large")), state);
        Assert.Empty(UploadQueue.Scan(_auto, Now, state));

        var refused = Capture("argo-fov86-0002.png", PanelSidecar);
        await Send(refused, new FakeTransport(_ => new UploadResult(UploadOutcome.Refused, "invite code not accepted")), state);
        Assert.Single(UploadQueue.Scan(_auto, Now, state));
    }

    [Fact]
    public async Task A_crop_already_sent_is_not_sent_again()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var state = new UploadState();
        state.Record(new UploadState.SentRecord("argo-fov86-0001.png", "ab", "k", Now.ToString("O")));
        var transport = new FakeTransport(Accepted);

        var result = await Send(item, transport, state);

        Assert.True(result.Finished);
        Assert.Empty(transport.Calls);
    }

    [Fact]
    public async Task A_capture_with_nothing_to_crop_sends_nothing_and_is_kept()
    {
        var item = Capture("argo-fov86-0001.png", """{ "frameWidth": 3840, "frameHeight": 2160, "auto": "corrected" }""");
        var transport = new FakeTransport(Accepted);

        var result = await Send(item, transport, new UploadState());

        Assert.False(result.Finished);
        Assert.Equal(0, result.Sent);
        Assert.Empty(transport.Calls);
        Assert.True(File.Exists(item.PngPath));
    }

    [Fact]
    public async Task Keeping_originals_leaves_the_auto_folder_as_it_was()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var result = await Send(item, new FakeTransport(Accepted), new UploadState(), keep: true);
        Assert.True(result.Finished);
        Assert.True(File.Exists(item.PngPath));
    }

    [Fact]
    public async Task A_day_at_its_file_cap_stops_before_anything_is_sent()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var state = new UploadState();
        for (var i = 0; i < UploadPolicy.DailyFiles; i++) state.CountToday(Today, 1);
        var transport = new FakeTransport(Accepted);

        var result = await Send(item, transport, state);

        Assert.Equal(UploadOutcome.RateLimited, result.Stopped!.Outcome);
        Assert.Empty(transport.Calls);
    }

    [Fact]
    public async Task A_crop_that_cannot_be_cut_is_kept_and_nothing_is_sent()
    {
        var item = Capture("argo-fov86-0001.png", PanelSidecar);
        var transport = new FakeTransport(Accepted);
        var result = await Send(item, transport, new UploadState(), crop: (_, _, _) => false);
        Assert.Equal(UploadOutcome.Rejected, result.Stopped!.Outcome);
        Assert.Empty(transport.Calls);
        Assert.True(File.Exists(item.PngPath));
    }

    [Theory]
    [InlineData(UploadMode.AskFirst, true, true, false, "waiting for your approval")]
    [InlineData(UploadMode.AskFirst, true, true, true, "")]
    [InlineData(UploadMode.SendByItself, true, true, false, "")]
    [InlineData(UploadMode.SendByItself, false, true, false, "sending is off")]
    [InlineData(UploadMode.SendByItself, true, false, false, "no invite code")]
    public void The_gate_says_when_a_send_may_go_ahead(UploadMode mode, bool consented, bool hasCode, bool approved, string why)
    {
        var gate = UploadPolicy.Decide(mode, consented, hasCode, approved);
        Assert.Equal(why == "", gate.Send);
        Assert.Equal(why, gate.Why);
    }

    [Fact]
    public void The_daily_byte_cap_is_enforced()
    {
        var state = new UploadState();
        state.CountToday(Today, UploadPolicy.DailyBytes - 10);
        Assert.True(UploadPolicy.WithinDailyCaps(state, Today, 10));
        Assert.False(UploadPolicy.WithinDailyCaps(state, Today, 11));
    }
}
