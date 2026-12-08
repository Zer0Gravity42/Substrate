using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using Mining.App.ViewModels;

namespace Mining.App;

/// <summary>The app window: settings, status, health and the full breakdown of what was read.</summary>
public partial class MainWindow : Window
{
    private readonly Func<int, nint, bool> _onMessage;

    public MainWindow(MainViewModel viewModel, Func<int, nint, bool> onMessage)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _onMessage = onMessage ?? throw new ArgumentNullException(nameof(onMessage));
        Shell = new(Mining.App.Shell.Modules.Default(() => viewModel.RefineryDoneCount, Mining.App.Shell.Modules.DebugRequested()));
        viewModel.OpenPage = id => Shell.Select(id);
        // Which pages get used (kept only while stats sharing is on).
        Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Shell.Current)) viewModel.Stats?.PageUsed(Shell.Current.Id);
        };
        // Refinery orders count down once a second; the Refinery button shows how many are done.
        _orderTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _orderTimer.Tick += (_, _) => { viewModel.TickOrders(); Shell.RefreshBadges(); };
        _orderTimer.Start();
        Closed += (_, _) => _orderTimer.Stop();
        InitializeComponent();
        // Fit the window to the screen's work area: its size is in device-independent pixels, so at
        // 150 % scaling 900 px is taller than a 1080-line screen and the top edge would be off-screen.
        var work = SystemParameters.WorkArea;
        Height = Math.Min(Height, Math.Max(300, work.Height - 16));
        Width = Math.Min(Width, Math.Max(400, work.Width - 16));
        MinHeight = Math.Min(MinHeight, Height);
        MinWidth = Math.Min(MinWidth, Width);
        DataContext = viewModel;
        Icon = Mining.App.Icons.AppIcon.Render(256);
        // Stats sharing asks here (the notice lives in this window; the Settings page may not exist yet).
        Action askShare = () =>
        {
            if (new Views.ShareStatsConsent { Owner = this }.ShowDialog() == true) viewModel.AcceptShareConsent();
        };
        Action<string, string> preview = (intro, json) => new Views.StatsPreviewWindow(intro, json) { Owner = this }.ShowDialog();
        viewModel.ShareConsentRequested += askShare;
        viewModel.StatsPreviewRequested += preview;
        Closed += (_, _) =>
        {
            viewModel.ShareConsentRequested -= askShare;
            viewModel.StatsPreviewRequested -= preview;
        };
        viewModel.ChooseExportPath = ChooseExportPath;
        viewModel.RevealRequested = Reveal;
        // Frame sending is on by default; ask once, before anything is sent.
        ContentRendered += (_, _) =>
        {
            if (_askedConsent || !viewModel.NeedsUploadConsent) return;
            _askedConsent = true;
            var dialog = new Mining.App.Views.SendFramesConsent { Owner = this };
            if (dialog.ShowDialog() == true) viewModel.AcceptUploadConsent();
            else viewModel.DeclineUploadConsent();
        };
        // Enter commits a text field (they save on losing focus).
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
    }

    /// <summary>The rail and the page beside it.</summary>
    public Mining.App.Shell.ShellViewModel Shell { get; }

    private readonly System.Windows.Threading.DispatcherTimer _orderTimer;
    private bool _askedConsent;

    private void OnRailClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Mining.App.Shell.RailItem item })
            Shell.Select(item);
    }

    /// <summary>The window handle (valid after Show); hotkeys are registered on it.</summary>
    public nint Handle { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(Handle)?.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_onMessage(msg, wParam))
            handled = true;
        return 0;
    }

    private static void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox box)
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    /// <summary>Shows a folder in Explorer, or a file selected in its folder.</summary>
    private static void Reveal(string path)
    {
        try
        {
            var args = System.IO.File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Explorer could not start: the line next to the button still says where the files are.
        }
    }

    private string? ChooseExportPath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export session log",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"mining-session-{DateTime.Now:yyyyMMdd-HHmm}.csv",
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
