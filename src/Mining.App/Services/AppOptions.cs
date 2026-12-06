using System.Globalization;

namespace Mining.App.Services;

/// <summary>
/// Command line: none for live play, or <c>--replay &lt;folder&gt;</c> to cycle the PNGs in a folder instead
/// of capturing the game. In replay the screenshots' UI height is <see cref="DefaultReplayUiHeight"/>
/// (right for fixtures/screens, crops and corners of 4K screens) unless <c>--ui-height &lt;px&gt;</c>
/// gives another, or <c>--ui-height own</c> uses each screenshot's own height. Live mode always uses
/// the captured frame's own height (<see cref="UiHeight"/> null). Bad arguments give
/// <see cref="Error"/> and live mode, never an exception.
/// Replay only: <c>--overlay-debug</c> shows the overlay in a normal (not click-through) window over the
/// replayed frame; <c>--overlay-shots &lt;folder&gt;</c> (implies debug) also saves one composite PNG per
/// distinct frame there; <c>--settings &lt;file&gt;</c> uses that settings file instead of the user's;
/// <c>--fonts &lt;folder&gt;</c> reads the Blender Pro fonts from that folder instead of the app's fonts folder (e.g. the
/// repo's tools\webfonts, so a replay check never needs them copied anywhere);
/// <c>--edit-demo</c> (implies debug) enters edit mode on the first frame, moves the far tag by (40, -30)
/// and scales the top line by 1.25 (saving the layout) and, with --overlay-shots, writes edit-mode.png
/// there: a scripted check of edit mode and of the saved layout.
/// </summary>
public sealed record AppOptions(string? ReplayFolder, string? Error, int? UiHeight = null, bool OverlayDebug = false, string? OverlayShots = null,
    string? SettingsFile = null, bool EditDemo = false, string? FontsFolder = null)
{
    public const int DefaultReplayUiHeight = 2160;

    public const string Usage =
        "usage: Mining.App [--replay <folder of PNG screenshots> [--ui-height <px> | own] [--overlay-debug] [--overlay-shots <folder>] [--settings <file>] [--fonts <folder>] [--edit-demo]] " +
        "(replay assumes a 2160 px UI; \"own\" uses each screenshot's own height)";

    public static AppOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? replay = null;
        int? uiHeight = DefaultReplayUiHeight;
        var uiHeightGiven = false;
        var overlayDebug = false;
        string? overlayShots = null;
        string? settingsFile = null;
        string? fontsFolder = null;
        var editDemo = false;
        for (var i = 0; i < args.Count; i++)
        {
            var hasValue = i + 1 < args.Count && !string.IsNullOrWhiteSpace(args[i + 1]);
            if (string.Equals(args[i], "--replay", StringComparison.OrdinalIgnoreCase) && hasValue)
            {
                replay = Path.GetFullPath(args[++i]);
            }
            else if (string.Equals(args[i], "--overlay-debug", StringComparison.OrdinalIgnoreCase))
            {
                overlayDebug = true;
            }
            else if (string.Equals(args[i], "--edit-demo", StringComparison.OrdinalIgnoreCase))
            {
                editDemo = true;
                overlayDebug = true;
            }
            else if (string.Equals(args[i], "--overlay-shots", StringComparison.OrdinalIgnoreCase) && hasValue)
            {
                overlayShots = Path.GetFullPath(args[++i]);
                overlayDebug = true;
            }
            else if (string.Equals(args[i], "--fonts", StringComparison.OrdinalIgnoreCase) && hasValue)
            {
                fontsFolder = Path.GetFullPath(args[++i]);
            }
            else if (string.Equals(args[i], "--settings", StringComparison.OrdinalIgnoreCase) && hasValue)
            {
                settingsFile = Path.GetFullPath(args[++i]);
            }
            else if (string.Equals(args[i], "--ui-height", StringComparison.OrdinalIgnoreCase) && hasValue
                     && string.Equals(args[i + 1], "own", StringComparison.OrdinalIgnoreCase))
            {
                uiHeight = null;
                uiHeightGiven = true;
                i++;
            }
            else if (string.Equals(args[i], "--ui-height", StringComparison.OrdinalIgnoreCase) && hasValue
                     && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var h) && h > 0)
            {
                uiHeight = h;
                uiHeightGiven = true;
                i++;
            }
            else
            {
                return Fail($"Unknown or incomplete argument \"{args[i]}\".");
            }
        }
        if (replay is null)
        {
            if (overlayDebug || settingsFile is not null || fontsFolder is not null)
                return Fail("--overlay-debug, --overlay-shots, --settings, --fonts and --edit-demo only apply to --replay.");
            return uiHeightGiven ? Fail("--ui-height only applies to --replay.") : new AppOptions(null, null);
        }
        return new AppOptions(replay, null, uiHeight, overlayDebug, overlayShots, settingsFile, editDemo, fontsFolder);
    }

    private static AppOptions Fail(string why) => new(null, $"{why} {Usage} Starting in live mode.");
}
