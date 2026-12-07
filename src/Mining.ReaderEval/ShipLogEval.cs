using Mining.Core.Logging;

namespace Mining.ReaderEval;

/// <summary>
/// <c>ship-log &lt;Game.log | folder&gt;...</c>: the ships the player's own log lines name (see <see cref="GameLogShip"/>), per log:
/// each class with how many ids and lines, and what the log ends on. Checks the parser against real logs.
/// </summary>
internal static class ShipLogEval
{
    public static int Run(IReadOnlyList<string> paths)
    {
        var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.log") : [p]).OrderBy(f => f, StringComparer.Ordinal).ToList();
        int logs = 0, named = 0, multi = 0, hyun = 0;
        foreach (var file in files)
        {
            logs++;
            var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            OwnShip? last = null;
            try
            {
                foreach (var line in File.ReadLines(file))
                    if (GameLogShip.Parse(line) is { } s)
                    {
                        if (!s.Leaving) last = s;
                        if (!seen.TryGetValue(s.Class, out var ids)) seen[s.Class] = ids = [];
                        ids.Add(s.Id);
                    }
            }
            catch (IOException) { continue; }
            if (seen.Count == 0) continue;
            named++;
            if (seen.Values.Any(i => i.Count > 1)) multi++;
            if (last is not null && GameLogShip.IsHyun(last.Class)) hyun++;
            Console.WriteLine($"{Path.GetFileName(file)}: {string.Join(", ", seen.Select(p => $"{p.Key} x{p.Value.Count}"))}; ends in {last?.Class ?? "-"}");
        }
        Console.WriteLine($"logs {logs}; naming a ship {named}; with two ids of one class {multi}; ending in the Hyun {hyun}");
        return 0;
    }
}
