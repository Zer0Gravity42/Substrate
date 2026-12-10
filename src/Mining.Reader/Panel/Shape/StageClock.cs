using System.Collections.Concurrent;
using System.Diagnostics;

namespace Mining.Reader.Panel.Shape;

/// <summary>
/// What each stage of a panel look costs, summed until <see cref="Report"/> (for the harness's --stages). Off by default:
/// a stage then costs one branch.
/// </summary>
public static class StageClock
{
    private static readonly ConcurrentDictionary<string, (double Ms, int Calls)> Totals = new();

    public static bool On { get; set; }

    /// <summary>Times the stage until the returned value is disposed.</summary>
    public static Timer Time(string stage) => new(On ? stage : null);

    public readonly struct Timer : IDisposable
    {
        private readonly string? _stage;
        private readonly long _start;

        internal Timer(string? stage)
        {
            _stage = stage;
            _start = stage is null ? 0 : Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (_stage is null) return;
            var ms = Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            Totals.AddOrUpdate(_stage, (ms, 1), (_, t) => (t.Ms + ms, t.Calls + 1));
        }
    }

    /// <summary>Each stage's milliseconds a look over <paramref name="looks"/> looks, dearest first; then forgets them.</summary>
    public static IEnumerable<string> Report(int looks)
    {
        var lines = Totals.OrderByDescending(k => k.Value.Ms)
            .Select(k => $"    {k.Key,-34}{k.Value.Ms / Math.Max(1, looks),8:0.0} ms a look  ({k.Value.Calls} calls, {k.Value.Ms / Math.Max(1, k.Value.Calls):0.00} ms each)")
            .ToList();
        Totals.Clear();
        return lines;
    }
}
