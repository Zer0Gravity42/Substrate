using Mining.App.Services;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class ReadTraceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "read-trace-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 4, 18, 0, 0);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static Frame Blank() => new(400, 300, new byte[400 * 300 * 4]);

    private static PingReading Unclear(int x = 100, string reason = "glyph count", string? raw = null) =>
        new(PingReadKind.Unclear, new PixelRect(x, 100, 120, 40), Raw: raw, Confidence: 0.5, Reason: reason);

    [Fact]
    public void An_unclear_read_gets_a_line_and_a_crop_and_a_number_gets_nothing()
    {
        var trace = new ReadTrace(_dir, () => _now);
        trace.Offer(Blank(), [new PingReading(PingReadKind.Number, new PixelRect(10, 10, 100, 30), 21500, "21,500")]);
        Assert.Null(trace.FilePath);

        trace.Offer(Blank(), [Unclear(raw: "1,\"5")]);
        var lines = File.ReadAllLines(trace.FilePath!);
        Assert.Equal(ReadTrace.Header, lines[0]);
        Assert.StartsWith("18:00:00.000,glyph count,\"1,\"\"5\",0.50,100,100,120,40,no,", lines[1]);
        Assert.Single(Directory.GetFiles(_dir, "*.png"));
        Assert.Equal(1, trace.Written);
    }

    [Fact]
    public void The_same_tag_at_the_same_place_is_written_once_per_gap()
    {
        var trace = new ReadTrace(_dir, () => _now);
        trace.Offer(Blank(), [Unclear()]);
        _now = _now.AddSeconds(2);
        trace.Offer(Blank(), [Unclear(x: 101)]); // same place within the grid
        Assert.Equal(1, trace.Written);

        trace.Offer(Blank(), [Unclear(x: 300)]); // a different place
        trace.Offer(Blank(), [Unclear(reason: "unsure glyph")]); // a different reason
        Assert.Equal(3, trace.Written);

        _now = _now.AddSeconds(6);
        trace.Offer(Blank(), [Unclear()]);
        Assert.Equal(4, trace.Written);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_never_breaks_the_read()
    {
        var blocked = Path.Combine(_dir, "file");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(blocked, "x"); // a file where the folder should be
        var inner = new FixedReader([Unclear()]);
        var reader = new TracingPingReader(inner, new ReadTrace(blocked, () => _now));
        Assert.Single(reader.Read(Blank()));
    }

    private sealed class FixedReader(IReadOnlyList<PingReading> readings) : IPingReader
    {
        public IReadOnlyList<PingReading> Read(Frame f) => readings;
    }
}
