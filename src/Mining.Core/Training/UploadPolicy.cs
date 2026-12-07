namespace Mining.Core.Training;

/// <summary>When a tester's frames are sent: by itself, or only once the tester has approved them.</summary>
public enum UploadMode { AskFirst, SendByItself }

/// <summary>The caps and the consent rule for sending frames. Pure; the service asks it before every file.</summary>
public static class UploadPolicy
{
    /// <summary>Version of the consent text the app shows. Bump it when the text changes, so everyone is asked again.</summary>
    public const int ConsentVersion = 1;

    /// <summary>Largest file the server takes (its own limit is the same).</summary>
    public const long MaxFileBytes = 20_000_000;

    /// <summary>Files a tester may send in one UTC day.</summary>
    public const int DailyFiles = 300;

    /// <summary>Bytes a tester may send in one UTC day.</summary>
    public const long DailyBytes = 1_500_000_000;

    /// <summary>Whether a send may go ahead, and if not, why in plain words.</summary>
    public sealed record Gate(bool Send, string Why);

    /// <summary>
    /// Sending needs consent and an invite code. "Ask me first" also needs the tester's approval for the batch. Sending
    /// during play is allowed, so the game being on screen does not stop it.
    /// </summary>
    public static Gate Decide(UploadMode mode, bool consented, bool hasCode, bool approvedByTester)
    {
        if (!consented) return new Gate(false, "sending is off");
        if (!hasCode) return new Gate(false, "no invite code");
        if (mode == UploadMode.AskFirst && !approvedByTester) return new Gate(false, "waiting for your approval");
        return new Gate(true, "");
    }

    /// <summary>Whether another file of <paramref name="bytes"/> fits today's caps.</summary>
    public static bool WithinDailyCaps(UploadState state, DateOnly today, long bytes)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (files, used) = state.TodayFor(today);
        return files + 1 <= DailyFiles && used + bytes <= DailyBytes;
    }
}
