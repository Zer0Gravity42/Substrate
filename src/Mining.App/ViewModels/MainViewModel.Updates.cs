using System.Windows.Input;
using Mining.Core.Updates;

namespace Mining.App.ViewModels;

/// <summary>
/// Updates: a quiet notice in the app window when a newer release is out (nothing on the overlay, no sound, no
/// focus taken), "Download and restart" or "Later"; and in Settings a check button and two options. The app sets
/// <see cref="CheckForUpdatesAction"/> and <see cref="InstallUpdateAction"/>; this class only keeps the state.
/// </summary>
public sealed partial class MainViewModel
{
    private UpdateDecision? _update;
    private bool _updateDismissed;
    private bool _updateBusy;
    private string _updateStatus = "";
    private string _updateCheckText = "";
    private ICommand? _installUpdateCommand;
    private ICommand? _dismissUpdateCommand;
    private ICommand? _checkUpdatesCommand;

    /// <summary>Checks GitHub; true = asked from Settings (the answer is shown even when there is nothing new).</summary>
    public Func<bool, Task>? CheckForUpdatesAction { get; set; }

    /// <summary>Downloads, verifies and hands over to the updater (which restarts the app); throws with a plain message on failure.</summary>
    public Func<UpdateDecision, IProgress<string>, Task>? InstallUpdateAction { get; set; }

    /// <summary>The running version, for the Settings card.</summary>
    public string RunningVersionText { get; set; } = "";

    public ICommand InstallUpdateCommand => _installUpdateCommand ??= new RelayCommand(() => _ = InstallUpdateAsync());
    public ICommand DismissUpdateCommand => _dismissUpdateCommand ??= new RelayCommand(DismissUpdate);
    public ICommand CheckUpdatesCommand => _checkUpdatesCommand ??= new RelayCommand(() => _ = CheckUpdatesAsync(manual: true));

    public bool CheckForUpdates
    {
        get => _get().CheckForUpdates;
        set { Change(s => s.CheckForUpdates = value); Raise(); }
    }

    public bool IncludePrereleases
    {
        get => _get().IncludePrereleases;
        set { Change(s => s.IncludePrereleases = value); Raise(); }
    }

    public bool UpdateNoticeVisible => _update is { Outcome: UpdateOutcome.Available } && (!_updateDismissed || _updateBusy);

    public string UpdateTitle => _update is { Outcome: UpdateOutcome.Available } u
        ? $"Version {u.Latest} is available (you have {u.Current})"
        : "";

    public string UpdateNotes => UpdateDecider.ShortNotes(_update?.Release?.Notes);

    public bool HasUpdateNotes => UpdateNotes.Length > 0;

    /// <summary>Progress or the last failure, under the notice.</summary>
    public string UpdateStatus
    {
        get => _updateStatus;
        private set
        {
            if (_updateStatus == value) return;
            _updateStatus = value;
            Raise(nameof(UpdateStatus), nameof(HasUpdateStatus));
        }
    }

    public bool HasUpdateStatus => UpdateStatus.Length > 0;

    public bool UpdateBusy => _updateBusy;

    public bool UpdateCanAct => !_updateBusy;

    /// <summary>The Settings card's line: the running version and the last check's answer.</summary>
    public string UpdateCheckText => $"This is version {RunningVersionText}." + (_updateCheckText.Length > 0 ? " " + _updateCheckText : "");

    /// <summary>Shows a check's answer. An automatic check stays silent unless there is an update; a manual one always answers.</summary>
    public void ShowUpdateDecision(UpdateDecision decision, bool manual)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (_updateBusy)
            return;
        var at = Clock().ToString("HH:mm", Inv);
        _updateCheckText = decision.Outcome switch
        {
            UpdateOutcome.UpToDate => $"Up to date (checked {at}).",
            UpdateOutcome.Available => $"Version {decision.Latest} is available (checked {at}).",
            _ => decision.Message,
        };
        var newVersion = decision.Outcome == UpdateOutcome.Available && !Equals(_update?.Latest, decision.Latest);
        if (decision.Outcome == UpdateOutcome.Available || _update?.Outcome != UpdateOutcome.Available)
            _update = decision;
        if (newVersion)
            _stats?.UpdateNoticeShown();
        if (newVersion || manual)
        {
            _updateDismissed = false; // a new version, or asked for: show the notice again
            UpdateStatus = "";
        }
        if (manual && decision.Outcome is not (UpdateOutcome.Available or UpdateOutcome.UpToDate))
            Notify(decision.Message);
        RaiseUpdate();
    }

    public async Task CheckUpdatesAsync(bool manual)
    {
        if (CheckForUpdatesAction is not { } check || _updateBusy)
            return;
        if (manual)
        {
            _updateCheckText = "Checking…";
            RaiseUpdate();
        }
        try
        {
            await check(manual);
        }
        catch (Exception ex)
        {
            _updateCheckText = $"Update check failed: {ex.Message}";
            RaiseUpdate();
        }
    }

    public async Task InstallUpdateAsync()
    {
        if (_updateBusy || _update is not { Outcome: UpdateOutcome.Available } update || InstallUpdateAction is not { } install)
            return;
        _updateBusy = true;
        _stats?.UpdateAccepted();
        UpdateStatus = "Starting the download…";
        RaiseUpdate();
        try
        {
            await install(update, new Progress<string>(text => UpdateStatus = text));
            UpdateStatus = "Restarting to finish the update…";
        }
        catch (Exception ex)
        {
            UpdateStatus = $"Update failed: {ex.Message} The installed app is unchanged.";
            _stats?.UpdateFailed();
            _updateBusy = false;
        }
        RaiseUpdate();
    }

    private void DismissUpdate()
    {
        if (_updateBusy)
            return;
        _updateDismissed = true;
        RaiseUpdate();
    }

    private void RaiseUpdate() =>
        Raise(nameof(UpdateNoticeVisible), nameof(UpdateTitle), nameof(UpdateNotes), nameof(HasUpdateNotes), nameof(UpdateBusy),
            nameof(UpdateCanAct), nameof(UpdateCheckText), nameof(RunningVersionText));
}
