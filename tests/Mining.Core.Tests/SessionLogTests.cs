using System.Text;
using Mining.Core.Analysis;
using Mining.Core.Logging;
using Mining.Core.Ores;
using Mining.Core.Reading;

namespace Mining.Core.Tests;

public sealed class SessionLogTests : IDisposable
{
    private const string Header = "time,kind,signature,ore,count,state,percent,quality,scu,context";

    private static readonly PixelRect Box = new(10, 20, 30, 40);
    private static readonly Ore Savrilium = new("Savrilium", 1700);
    private static readonly Ore Gold = new("Gold", 3585);

    private readonly string _dir;
    private DateTime _now = new(2026, 12, 3, 14, 5, 9);

    public SessionLogTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"MiningOverlayTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private SessionLog NewLog() => new(_dir, () => _now);

    private static PingResult Ping(PingState state, int? number, params SignatureCandidate[] candidates) =>
        new(state, Box, number, candidates, number?.ToString());

    private static ScuRow Row(string ore, double percent, int quality, double scu, bool inert = false) =>
        new(ore, inert, percent, quality, scu, Box);

    private static PanelSummary Summary(params ScuRow[] rows) => new(rows, rows.FirstOrDefault(r => !r.IsInert));

    /// <summary>Reads the file while the writer still has it open.</summary>
    private static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string[] ReadLines(string path) =>
        ReadText(path).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    // ---- File ----

    [Fact]
    public void Constructor_CreatesNamedFileWithHeader()
    {
        using var log = NewLog();

        Assert.Equal(Path.Combine(_dir, "session-20261203-140509.csv"), log.FilePath);
        Assert.Equal(new[] { Header }, ReadLines(log.FilePath));
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Constructor_CreatesMissingFolder()
    {
        var nested = Path.Combine(_dir, "logs", "deeper");
        using var log = new SessionLog(nested, () => _now);

        Assert.True(File.Exists(log.FilePath));
        Assert.Equal(nested, Path.GetDirectoryName(log.FilePath));
    }

    [Fact]
    public void Writes_AreFlushedAndReadableWhileOpen()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Match, 1700, new SignatureCandidate(Savrilium, 1)));
        Assert.Equal(2, ReadLines(log.FilePath).Length);

        log.LogPing(Ping(PingState.NoMatch, 1234));
        Assert.Equal(3, ReadLines(log.FilePath).Length);
    }

    [Fact]
    public void Dispose_ClosesFile_AndLaterWritesThrow()
    {
        var log = NewLog();
        log.Dispose();
        log.Dispose();

        using (File.Open(log.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Assert.Throws<ObjectDisposedException>(() => log.LogPing(Ping(PingState.NoMatch, 1234)));
    }

    // ---- Pings ----

    [Fact]
    public void LogPing_Match_WritesOreCountAndSignature()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Match, 3400, new SignatureCandidate(Savrilium, 2)));

        Assert.Equal("2026-12-03 14:05:09,ping,3400,Savrilium,2,match,,,,", ReadLines(log.FilePath)[1]);
        var e = Assert.Single(log.Entries);
        Assert.Equal(new LogEntry(_now, "ping", "Savrilium", 2, 3400, "match", null, null, null, null), e);
    }

    [Fact]
    public void LogPing_NoMatch_WritesNoMatchWithNumber()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.NoMatch, 1234));

        Assert.Equal("2026-12-03 14:05:09,ping,1234,,,no_match,,,,", ReadLines(log.FilePath)[1]);
    }

    [Fact]
    public void LogPing_Unclear_WritesUnclear()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Unclear, null));

        Assert.Equal("2026-12-03 14:05:09,ping,,,,unclear,,,,", ReadLines(log.FilePath)[1]);
    }

    [Fact]
    public void LogPing_Complex_ListsCandidatesQuoted()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Complex, 7170,
            new SignatureCandidate(Gold, 2), new SignatureCandidate(Savrilium, 4)));

        Assert.Equal("2026-12-03 14:05:09,ping,7170,\"Gold x2, Savrilium x4\",,complex,,,,", ReadLines(log.FilePath)[1]);
    }

    [Fact]
    public void LogPing_Salvage_WritesSalvageWithNoOreOrCount()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Salvage, 2000));

        Assert.Equal("2026-12-03 14:05:09,ping,2000,,,salvage,,,,", ReadLines(log.FilePath)[1]);
        var e = Assert.Single(log.Entries);
        Assert.Equal(new LogEntry(_now, "ping", null, null, 2000, "salvage", null, null, null, null), e);
    }

    [Fact]
    public void LogPing_Salvage_IsNotPanelContext()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Salvage, 2000));
        log.LogPanel(Summary(Row("Gold", 40, 500, 1.5)));

        Assert.Null(log.Entries[1].Context);
    }

    [Fact]
    public void LogPing_Ship_WritesNothing()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Ship, null));

        Assert.Equal(new[] { Header }, ReadLines(log.FilePath));
        Assert.Empty(log.Entries);
    }

    // ---- Panels ----

    [Fact]
    public void LogPanel_WritesOneRowPerOreRow()
    {
        using var log = NewLog();

        log.LogPanel(Summary(
            Row("Bexalite", 9.39, 632, 1.26),
            Row("Gold", 2.16, 644, 0.29),
            Row(ScuCalculator.InertName, 52.35, 0, 7.04, inert: true)));

        var lines = ReadLines(log.FilePath);
        Assert.Equal(4, lines.Length);
        Assert.Equal("2026-12-03 14:05:09,panel,,Bexalite,,ore,9.39,632,1.26,", lines[1]);
        Assert.Equal("2026-12-03 14:05:09,panel,,Gold,,ore,2.16,644,0.29,", lines[2]);
        Assert.Equal("2026-12-03 14:05:09,panel,,Inert,,inert,52.35,0,7.04,", lines[3]);
        Assert.Equal(3, log.Entries.Count);
        Assert.Equal(new LogEntry(_now, "panel", "Gold", null, null, "ore", 2.16, 644, 0.29, null), log.Entries[1]);
    }

    [Fact]
    public void LogPanel_ContextIsLastMatchWithin60Seconds()
    {
        using var log = NewLog();
        log.LogPing(Ping(PingState.Match, 1700, new SignatureCandidate(Savrilium, 1)));

        _now = _now.AddSeconds(59);
        log.LogPanel(Summary(Row("Savrilium", 40.0, 700, 5.0)));

        Assert.Equal("Savrilium x1", log.Entries[^1].Context);
        Assert.EndsWith(",Savrilium x1", ReadLines(log.FilePath)[^1]);
    }

    [Fact]
    public void LogPanel_ContextIsEmptyAfter60Seconds()
    {
        using var log = NewLog();
        log.LogPing(Ping(PingState.Match, 1700, new SignatureCandidate(Savrilium, 1)));

        _now = _now.AddSeconds(61);
        log.LogPanel(Summary(Row("Savrilium", 40.0, 700, 5.0)));

        Assert.Null(log.Entries[^1].Context);
        Assert.EndsWith(",5,", ReadLines(log.FilePath)[^1]);
    }

    [Fact]
    public void LogPanel_ContextUsesMostRecentMatch_AndIgnoresOtherStates()
    {
        using var log = NewLog();
        log.LogPing(Ping(PingState.Match, 1700, new SignatureCandidate(Savrilium, 1)));
        _now = _now.AddSeconds(5);
        log.LogPing(Ping(PingState.Match, 7170, new SignatureCandidate(Gold, 2)));
        _now = _now.AddSeconds(5);
        log.LogPing(Ping(PingState.NoMatch, 1234));
        log.LogPing(Ping(PingState.Unclear, null));

        log.LogPanel(Summary(Row("Gold", 10.0, 500, 1.0)));

        Assert.Equal("Gold x2", log.Entries[^1].Context);
    }

    // ---- Quoting ----

    [Fact]
    public void FieldsWithCommaQuoteOrNewline_AreQuoted()
    {
        using var log = NewLog();

        log.LogPanel(Summary(
            Row("ODD, ORE", 1.0, 1, 0.1),
            Row("SAY \"HI\"", 1.0, 1, 0.1),
            Row("TWO\nLINES", 1.0, 1, 0.1)));

        var text = ReadText(log.FilePath);
        Assert.Contains(",panel,,\"ODD, ORE\",,ore,", text);
        Assert.Contains(",panel,,\"SAY \"\"HI\"\"\",,ore,", text);
        Assert.Contains(",panel,,\"TWO\nLINES\",,ore,", text);
    }

    [Fact]
    public void Numbers_UseInvariantCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            using var log = NewLog();
            log.LogPanel(Summary(Row("Gold", 2.16, 644, 0.29)));

            Assert.Equal("2026-12-03 14:05:09,panel,,Gold,,ore,2.16,644,0.29,", ReadLines(log.FilePath)[1]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void LogPing_Ground_WritesGroundWithNoOreOrCount()
    {
        using var log = NewLog();

        log.LogPing(Ping(PingState.Ground, 12000));

        Assert.Equal("2026-12-03 14:05:09,ping,12000,,,ground,,,,", ReadLines(log.FilePath)[1]);
        var e = Assert.Single(log.Entries);
        Assert.Equal(new LogEntry(_now, "ping", null, null, 12000, "ground", null, null, null, null), e);
    }
}
