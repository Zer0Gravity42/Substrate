using System.Windows.Input;
using Mining.Core.Stats;

namespace Mining.App.ViewModels;

/// <summary>
/// "Share mining stats": the switch (off until the player agrees, separate from sending frames), the random ID, the
/// preview of the next summary, the status line, and the one-time notice in the app window.
/// </summary>
public sealed partial class MainViewModel
{
    private string _shareStatus = "Off";
    private bool _statsNoticeHidden;
    private ICommand? _showStatsPreviewCommand, _newStatsIdCommand, _statsNoticeYesCommand, _statsNoticeLaterCommand, _statsNoticeNeverCommand;

    /// <summary>Raised (UI thread) when the player switches sharing on without having agreed to the current text. The window shows the consent and calls <see cref="AcceptShareConsent"/> if they agree.</summary>
    public event Action? ShareConsentRequested;

    /// <summary>Raised when sharing is switched off: the host deletes the summaries waiting to go.</summary>
    public event Action? ShareStatsSwitchedOff;

    /// <summary>Raised with a line of explanation and the summary's JSON, laid out for reading; the window shows it.</summary>
    public event Action<string, string>? StatsPreviewRequested;

    /// <summary>For the summary: the app version, the Windows version, the monitors and the display scale (set by the host).</summary>
    public string StatsAppVersion { get; set; } = "";
    public int StatsMonitors { get; set; } = -1;
    public double StatsDisplayScale { get; set; } = 1;

    /// <summary>Sharing is on, and the player agreed to the current consent text.</summary>
    public bool ShareStats
    {
        get => _get().ShareStats && _get().ShareStatsConsentVersion == StatsPolicy.ConsentVersion;
        set
        {
            if (value && _get().ShareStatsConsentVersion != StatsPolicy.ConsentVersion)
            {
                ShareConsentRequested?.Invoke();
                Raise(nameof(ShareStats));
                return;
            }
            Change(s =>
            {
                s.ShareStats = value;
                if (value && !IsInstallId(s.StatsInstallId)) s.StatsInstallId = NewInstallId();
            });
            _stats?.SetSharing(value);
            if (!value) ShareStatsSwitchedOff?.Invoke();
            RaiseShare();
        }
    }

    /// <summary>The player agreed to the sharing text: records the version, makes the random ID and turns sharing on.</summary>
    public void AcceptShareConsent()
    {
        Change(s =>
        {
            s.ShareStatsConsentVersion = StatsPolicy.ConsentVersion;
            s.ShareStats = true;
            s.StatsNoticeAtRocks = -1;
            if (!IsInstallId(s.StatsInstallId)) s.StatsInstallId = NewInstallId();
        });
        _stats?.SetSharing(true);
        RaiseShare();
    }

    /// <summary>The service's line: "Off", "Nothing new to send", "Sent a summary at 14:05", or why nothing went.</summary>
    public string ShareStatusText
    {
        get => _shareStatus;
        set { _shareStatus = value ?? ""; Raise(nameof(ShareStatusText)); }
    }

    public string StatsIdLine => IsInstallId(_get().StatsInstallId)
        ? $"Your random ID: {_get().StatsInstallId}"
        : "No random ID yet. One is made when you switch sharing on.";

    public ICommand ShowStatsPreviewCommand => _showStatsPreviewCommand ??= new RelayCommand(() =>
    {
        var intro = ShareStats
            ? "This is the next summary, exactly as it would be sent."
            : "Sharing is off, so nothing is being gathered. This shows only the parts that don't depend on mining.";
        StatsPreviewRequested?.Invoke(intro, StatsSummary.Indented(NextSummary()));
    });

    /// <summary>Drops the random ID and, while sharing is on, makes a new one.</summary>
    public ICommand NewStatsIdCommand => _newStatsIdCommand ??= new RelayCommand(() =>
    {
        Change(s => s.StatsInstallId = s.ShareStats ? NewInstallId() : null);
        Raise(nameof(StatsIdLine));
    });

    /// <summary>The next summary as it would be sent now (the buffer is left alone).</summary>
    public string NextSummary() =>
        StatsSummary.Build(_stats?.Share?.Pending ?? new ShareBuffer(), StatsEnvironmentNow(), _get().StatsInstallId, DateTime.UtcNow);

    public StatsEnvironment StatsEnvironmentNow() =>
        StatsEnvironment.From(_get(), StatsAppVersion, Environment.OSVersion.Version.ToString(), StatsMonitors, StatsDisplayScale);

    // ---------------------------------------------------------------- the one-time notice

    /// <summary>Offered once, quietly, after about 20 rocks were read, while sharing is off. "Not now" asks again 100 rocks later.</summary>
    public bool StatsNoticeVisible =>
        !_statsNoticeHidden && !ShareStats && _stats is { } stats && _get().StatsNoticeAtRocks is var at and >= 0 && stats.Lifetime.RocksScanned >= at;

    public ICommand StatsNoticeYesCommand => _statsNoticeYesCommand ??= new RelayCommand(() =>
    {
        _statsNoticeHidden = true;
        Raise(nameof(StatsNoticeVisible));
        ShareStats = true;
    });

    public ICommand StatsNoticeLaterCommand => _statsNoticeLaterCommand ??= new RelayCommand(() =>
    {
        var rocks = _stats?.Lifetime.RocksScanned ?? 0;
        Change(s => s.StatsNoticeAtRocks = rocks + 100);
        Raise(nameof(StatsNoticeVisible));
    });

    public ICommand StatsNoticeNeverCommand => _statsNoticeNeverCommand ??= new RelayCommand(() =>
    {
        Change(s => s.StatsNoticeAtRocks = -1);
        Raise(nameof(StatsNoticeVisible));
    });

    private void RaiseShare() => Raise(nameof(ShareStats), nameof(StatsIdLine), nameof(StatsNoticeVisible));

    private static bool IsInstallId(string? id) => id is { Length: 32 } && id.All(Uri.IsHexDigit) && id == id.ToLowerInvariant();

    private static string NewInstallId() => Guid.NewGuid().ToString("N");
}
