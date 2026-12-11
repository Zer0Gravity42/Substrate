using System.Text.Json;
using Mining.App.Services;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Reading;
using Mining.Core.Training;
using Mining.Reader;
using Mining.Reader.Templates;

namespace Mining.App.Tests;

/// <summary>
/// The ping scoreboard: every tester frame in fixtures/verified (git-ignored) where the app confirmed a ping number is read again by
/// a fresh install's reader (line model, no templates, text recognition off), crops pasted back into a full-size frame. A wrong
/// number is the one thing that must never happen; a miss costs a read. Skips without the fixtures or the models.
/// </summary>
public class PingScoreboardTests
{
    private static string? Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "MiningOverlay.sln"))) return d.FullName;
        return null;
    }

    public sealed class NeedsFixturesFactAttribute : FactAttribute
    {
        public NeedsFixturesFactAttribute()
        {
            var root = Root() ?? "";
            if (!Directory.Exists(Path.Combine(root, "fixtures", "verified"))) Skip = "no fixtures/verified";
            else if (!Directory.Exists(Path.Combine(root, "models", "textline"))) Skip = "no models/textline";
        }
    }

    [NeedsFixturesFact]
    public void Confirmed_pings_read_back_to_the_same_number_and_never_to_another()
    {
        var root = Root()!;
        var dir = Path.Combine(Path.GetTempPath(), "scoreboard-" + Guid.NewGuid().ToString("N"));
        var models = Path.Combine(dir, "models");
        Directory.CreateDirectory(Path.Combine(models, "panel"));
        Directory.CreateDirectory(Path.Combine(models, "textline"));
        try
        {
            foreach (var f in Directory.GetFiles(Path.Combine(root, "models", "textline")))
                File.Copy(f, Path.Combine(models, "textline", Path.GetFileName(f)));
            var net = Path.Combine(root, "models", "glyphnet.bin");
            using var setup = ReaderSetup.Load(new AppPaths(dir), new ReaderHealth(), OreCatalog.Default, null,
                new ReaderSetupOptions(Path.Combine(dir, "no-fonts"), () => null!, _ => new TemplateSet(), net, Path.Combine(models, "panel"),
                    GatacHud: () => false, TextRecognition: false));

            int right = 0, wrong = 0, missed = 0;
            var misses = new List<string>();
            foreach (var jsonPath in Directory.EnumerateFiles(Path.Combine(root, "fixtures", "verified"), "*.json", SearchOption.AllDirectories))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                var j = doc.RootElement;
                if (!j.TryGetProperty("pings", out var pings)) continue;
                var confirmed = pings.EnumerateArray()
                    .Where(p => p.GetProperty("state").GetString() is "Match" or "Salvage" or "NoMatch" or "Ground")
                    .Select(p => p.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : (int?)null)
                    .Where(n => n is not null).Select(n => n!.Value).ToList();
                if (confirmed.Count != 1) continue; // one real tag per frame keeps the check unambiguous
                var png = Path.ChangeExtension(jsonPath, ".png");
                if (!File.Exists(png)) continue;

                var frame = FrameLoader.FromPng(png);
                if (j.TryGetProperty("cropX", out var cx) && j.TryGetProperty("cropWidth", out var cw) && frame.Width == cw.GetInt32())
                    frame = CropReplay.Embed(frame, j.GetProperty("frameWidth").GetInt32(), j.GetProperty("frameHeight").GetInt32(), cx.GetInt32(), j.GetProperty("cropY").GetInt32());

                var read = setup.PingReader.Read(frame).Where(r => r.Kind == PingReadKind.Number).Select(r => r.Number!.Value).ToList();
                if (read.Contains(confirmed[0])) right++;
                else if (read.Count > 0) { wrong++; misses.Add($"{Path.GetFileName(png)}: read {string.Join(",", read)}, confirmed {confirmed[0]}"); }
                else missed++;
            }

            Assert.True(right + wrong + missed > 0, "no confirmed pings found");
            Assert.True(wrong == 0, $"wrong numbers: {string.Join("; ", misses)}");
            Assert.True(right >= 0.8 * (right + missed), $"read {right} of {right + missed} confirmed pings");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
