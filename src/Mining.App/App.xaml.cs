using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Mining.App.Audio;
using Mining.App.Overlay;
using Mining.App.Services;

namespace Mining.App;

/// <summary>
/// Starts the app: <c>Mining.App</c> reads the game live; <c>Mining.App --replay &lt;folder&gt;</c> cycles
/// the screenshots in a folder instead (no game needed). Nothing at start-up or later may take the
/// app down: unhandled UI exceptions and unobserved task faults become messages in the window.
/// </summary>
public partial class App : Application
{
    private AppHost? _host;
    private MediaSoundSink? _sounds;
    private SingleInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = AppOptions.Parse(e.Args);
        if (options.ReplayFolder is null)
        {
            // One live copy: a second one would answer the same hotkeys and draw a second overlay.
            _instance = SingleInstance.TryClaim(SingleInstance.LiveName);
            if (_instance is null)
            {
                if (!SingleInstance.ShowOther())
                    MessageBox.Show("Substrate is already running.", "Substrate", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
        }
        Themes.ThemeManager.Apply(Resources, null); // the default look until the settings are read
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();
        AppPriority.Apply(); // the reader work only; the process, this UI thread and the keyboard listener's thread stay Normal

        var paths = AppPaths.Default;
        Resources["AppFont"] = FontLoader.Load(paths.Fonts, FontLoader.MediumFile); // the app window: Blender Pro Medium or the fallbacks

        try
        {
            _host = new AppHost(options, paths, Dispatcher);
            Themes.ThemeManager.Apply(Resources, _host.Settings.Theme);

            var window = new MainWindow(_host.ViewModel, _host.HandleWindowMessage)
            {
                Title = _host.IsReplay ? "Substrate (replay)" : "Substrate",
            };
            MainWindow = window;
            window.Show();
            _host.Start(window.Handle);
            StartSounds(_host);
            StartOverlay(_host, options);
            StartUpdates(_host);
        }
        catch (Exception ex)
        {
            // Only a broken install gets here (every runtime failure is handled inside the host).
            MessageBox.Show($"Mining Overlay could not start:\n\n{ex}", "Mining Overlay", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>
    /// Updates from GitHub Releases: the last install's result as a message, then (when on in Settings) a quiet
    /// check a little after start. Live mode only. Nothing here can stop the app or interrupt reading.
    /// </summary>
    private void StartUpdates(AppHost host)
    {
        if (host.IsReplay)
            return;
        try
        {
            var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            var updater = new AppUpdater(http, Mining.Core.Updates.UpdateSource.Default, AppContext.BaseDirectory,
                TrainingCaptureSaver.AppVersion(typeof(App).Assembly), AppUpdater.DefaultWorkRoot);
            var vm = host.ViewModel;
            vm.RunningVersionText = updater.RunningVersionText;
            if (updater.TakeLastResult() is { } result)
            {
                vm.Notify(result);
                if (!result.StartsWith("Updated", StringComparison.Ordinal))
                    vm.Stats?.UpdateFailed(); // the updater could not install it and put the old version back
            }

            vm.CheckForUpdatesAction = async manual =>
            {
                var decision = await updater.CheckAsync(host.Settings.IncludePrereleases);
                vm.ShowUpdateDecision(decision, manual);
            };
            vm.InstallUpdateAction = async (decision, progress) =>
            {
                var start = await updater.PrepareAsync(decision, progress);
                using (System.Diagnostics.Process.Start(start))
                {
                }
                Shutdown(); // the updater waits for this process to exit, installs, and starts the app again
            };

            if (host.Settings.CheckForUpdates)
            {
                // A little after start, so the readers and prices load first.
                var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(8) };
                timer.Tick += async (_, _) =>
                {
                    timer.Stop();
                    await vm.CheckUpdatesAsync(manual: false);
                };
                timer.Start();
            }
            else
            {
                vm.ShowUpdateDecision(new Mining.Core.Updates.UpdateDecision(Mining.Core.Updates.UpdateOutcome.NotConfigured,
                    "Not checked at start (off below)."), manual: false);
            }
        }
        catch (Exception ex)
        {
            host.ViewModel.Notify($"Updates unavailable: {ex.Message}");
        }
    }

    /// <summary>
    /// Alert sounds (positive.mp3 / negative.mp3 beside the exe) and the optional voice, for every new
    /// alert and for the app window's test buttons. A failure here leaves the app silent, not down.
    /// </summary>
    private void StartSounds(AppHost host)
    {
        try
        {
            _sounds = new MediaSoundSink(AppContext.BaseDirectory, () => host.Settings, host.ViewModel.Notify, Dispatcher);
            var player = new AlertPlayer(_sounds, () => host.Settings);
            host.AlertsRaised += player.Play;
            host.ViewModel.TestSoundRequested += alert => player.Play([alert]);
        }
        catch (Exception ex)
        {
            host.ViewModel.Notify($"Sounds could not start: {ex.Message}");
        }
    }

    /// <summary>
    /// The overlay: live, over the game (shown only while reading); replay with --overlay-debug, in a
    /// normal window over each screenshot. A failure here leaves the app window running.
    /// </summary>
    private void StartOverlay(AppHost host, AppOptions options)
    {
        if (host.IsReplay && !options.OverlayDebug)
            return; // replay has no game window to draw over
        try
        {
            var overlay = new OverlayWindow(options.OverlayDebug, options.OverlayShots);
            overlay.Warning += host.ViewModel.AddReaderWarning;
            overlay.ShotSaved += host.ViewModel.Notify;
            host.OverlayUpdated += (state, info) => overlay.Update(state, host.Settings, info);
            overlay.DraggingChanged += dragging =>
            {
                host.ReadsPaused = dragging; // no reads while an element is dragged
                host.MarkStall(dragging ? "drag start" : "drag end");
            };
            overlay.DragTimed += host.LogDragTiming;
            overlay.FollowTimed += host.LogFollowTiming;
            if (host.CaptureRegion is { } capture)
                overlay.AttachFollower(capture); // the panel group follows the game's panel every display frame

            // Edit mode (Alt+Shift+E): the layout is saved per monitor through the app's settings store.
            var edit = overlay.AttachEditMode(() => host.Settings, host.SaveSettings);
            edit.SaveFailed += host.ViewModel.AddReaderWarning;
            overlay.EditNotice += host.ViewModel.Notify;
            edit.ActiveChanged += active => host.ViewModel.Notify(active
                ? $"Edit overlay: drag to move, wheel to scale, right-click to reset; Esc or {host.ViewModel.EditModeHotkeyText} saves and leaves"
                : "Edit overlay: layout saved");
            host.EditModeRequested += () =>
            {
                try
                {
                    overlay.ToggleEdit();
                }
                catch (Exception ex)
                {
                    host.ViewModel.Notify($"Edit mode failed: {ex.Message}");
                }
            };

            if (options.EditDemo)
            {
                // Replay check: edit mode on the first frame that shows a read scan panel (so the sample sits on the
                // remembered real anchors), or on the 400th frame drawn when none does (the fallback sample).
                Action<Mining.Core.Pipeline.OverlayState, OverlayFrameInfo>? once = null;
                var framesSeen = 0;
                once = (state, info) =>
                {
                    if (info.Frame is null)
                        return;
                    if (state.Panel is not { Summary: not null } and not { Pending: true } && ++framesSeen < 400)
                        return;
                    host.OverlayUpdated -= once;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, overlay.RunEditDemo);
                };
                host.OverlayUpdated += once;
            }

            if (overlay.IsDebug)
                overlay.Show();
        }
        catch (Exception ex)
        {
            host.ViewModel.Notify($"Overlay could not start: {ex.Message}");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _sounds?.Dispose();
        _host?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        try
        {
            _host?.ViewModel.Stats?.RecordCrash(e.Exception);
            _host?.ViewModel.Notify($"Unexpected error (the app keeps running): {e.Exception.Message}");
        }
        catch (Exception)
        {
        }
    }
}
