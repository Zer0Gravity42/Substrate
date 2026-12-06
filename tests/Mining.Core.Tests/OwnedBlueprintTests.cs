using Mining.Core.Ores;

namespace Mining.Core.Tests;

public class OwnedBlueprintTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "owned-bp-" + Guid.NewGuid().ToString("N"));

    public OwnedBlueprintTests() => Directory.CreateDirectory(Path.Combine(_dir, "logbackups"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Received(string name, int id = 1) =>
        $"<2026-11-21T01:03:49.017Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: {name}: \" [{id}] to queue. New queue size: 3, MissionId: [0]";

    [Fact]
    public void Parse_takes_the_name_from_a_received_line_and_ignores_the_rest()
    {
        var lines = new[]
        {
            Received("Novian \"Wildshot\" Crossbow", 156),
            "<2026-11-21T01:04:06.665Z> [Notice] <UpdateNotificationItem> Notification \"Received Blueprint: Novian \"Wildshot\" Crossbow: \" [156], Action: Remove",
            Received("JS-400 [MIL-S2-A]", 157),
            Received("@item_Namebehr_rifle_ballistic_03", 158),
            "some other line",
        };
        Assert.Equal(["Novian \"Wildshot\" Crossbow", "JS-400 [MIL-S2-A]"], OwnedBlueprintBook.Parse(lines));
    }

    [Fact]
    public void Names_match_by_letters_and_digits_and_ignore_a_bracketed_grade()
    {
        var book = new OwnedBlueprintBook();
        File.WriteAllLines(Path.Combine(_dir, "Game.log"), [Received("JS-400 [MIL-S2-A]"), Received("Antium Core Maroon")]);
        book.Scan(_dir);
        Assert.True(book.Has("JS-400"));
        Assert.True(book.Has("js 400"));
        Assert.True(book.Has("Antium Core Maroon"));
        Assert.False(book.Has("Antium Core Storm"));
        Assert.False(book.Has(""));
    }

    [Fact]
    public void Scan_reads_backups_and_the_log_remembers_them_and_skips_unchanged_files()
    {
        var path = Path.Combine(_dir, "book.json");
        File.WriteAllLines(Path.Combine(_dir, "logbackups", "Game Build(1) a.log"), [Received("Argus Helmet")]);
        File.WriteAllLines(Path.Combine(_dir, "Game.log"), [Received("Arclight Pistol Battery (30 cap)")]);

        var book = new OwnedBlueprintBook(path);
        Assert.Equal(2, book.Scan(_dir));
        Assert.Equal(0, book.Scan(_dir)); // nothing changed

        File.AppendAllLines(Path.Combine(_dir, "Game.log"), [Received("Argus Legs")]);
        Assert.Equal(1, book.Scan(_dir));

        var again = new OwnedBlueprintBook(path);
        again.Load();
        Assert.Equal(3, again.Count);
        Assert.True(again.Has("Argus Helmet"));
        Assert.Equal(0, again.Scan(_dir)); // remembered which files it read
    }

    [Fact]
    public void A_quick_scan_reads_only_what_the_game_wrote_since_and_names_the_new_ones()
    {
        var log = Path.Combine(_dir, "Game.log");
        File.WriteAllLines(log, [Received("Argus Helmet"), "filler line"]);
        var book = new OwnedBlueprintBook();
        Assert.Equal(1, book.Scan(_dir, currentOnly: true));
        Assert.Equal(["Argus Helmet"], book.LastAdded);

        Assert.Equal(0, book.Scan(_dir, currentOnly: true));
        Assert.Empty(book.LastAdded);

        File.AppendAllLines(log, ["noise", Received("Argus Legs"), Received("Argus Helmet")]);
        Assert.Equal(1, book.Scan(_dir, currentOnly: true));
        Assert.Equal(["Argus Legs"], book.LastAdded);
    }

    [Fact]
    public void A_line_the_game_is_still_writing_is_read_once_it_is_finished()
    {
        var log = Path.Combine(_dir, "Game.log");
        var line = Received("Argus Helmet");
        File.WriteAllText(log, "first\n" + line[..40]); // cut off mid-line
        var book = new OwnedBlueprintBook();
        Assert.Equal(0, book.Scan(_dir, currentOnly: true));

        File.WriteAllText(log, "first\n" + line + "\n");
        Assert.Equal(1, book.Scan(_dir, currentOnly: true));
    }

    [Fact]
    public void A_new_game_log_that_is_shorter_than_the_last_is_read_from_the_start()
    {
        var log = Path.Combine(_dir, "Game.log");
        File.WriteAllLines(log, ["padding padding padding padding padding padding", "padding padding padding padding", Received("Argus Helmet")]);
        var book = new OwnedBlueprintBook();
        book.Scan(_dir, currentOnly: true);

        File.WriteAllLines(log, [Received("Argus Legs")]); // the game started again: a shorter file
        Assert.Equal(1, book.Scan(_dir, currentOnly: true));
        Assert.True(book.Has("Argus Legs"));
    }

    [Fact]
    public void A_log_whose_last_line_has_no_newline_still_counts_when_it_is_a_saved_log()
    {
        File.WriteAllText(Path.Combine(_dir, "logbackups", "Game Build(1) b.log"), "x\n" + Received("Argus Helmet"));
        Assert.Equal(1, new OwnedBlueprintBook().Scan(_dir));
    }

    [Fact]
    public void Scan_reads_a_log_the_game_still_has_open()
    {
        var log = Path.Combine(_dir, "Game.log");
        File.WriteAllLines(log, [Received("Argus Helmet")]);
        using var game = new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        var book = new OwnedBlueprintBook();
        Assert.Equal(1, book.Scan(_dir));
        Assert.Null(book.Problem);
    }

    [Fact]
    public void A_missing_folder_is_a_problem_not_a_crash_and_a_corrupt_file_is_set_aside()
    {
        var book = new OwnedBlueprintBook();
        Assert.Equal(0, book.Scan(Path.Combine(_dir, "nope")));
        Assert.NotNull(book.Problem);

        var path = Path.Combine(_dir, "bad.json");
        File.WriteAllText(path, "{ not json");
        var loaded = new OwnedBlueprintBook(path);
        loaded.Load();
        Assert.Equal(0, loaded.Count);
        Assert.NotNull(loaded.Problem);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void The_game_folder_is_found_under_a_drive_root_or_not_at_all()
    {
        Assert.Null(OwnedBlueprintBook.FindLiveFolder([Path.Combine(_dir, "empty")]));
        var live = Path.Combine(_dir, "Roberts Space Industries", "StarCitizen", "LIVE");
        Directory.CreateDirectory(live);
        Assert.Equal(live, OwnedBlueprintBook.FindLiveFolder([_dir]));
    }
}
