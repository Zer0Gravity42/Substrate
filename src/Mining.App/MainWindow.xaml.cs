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
        // The first-run notice for anonymous sharing shows when the window is actually displayed (see MainViewModel.ShowStatsNoticeIfNeeded).
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) viewModel.ShowStatsNoticeIfNeeded();
        };
        viewModel.ConfirmUnlink = () => MessageBox.Show(this,
            "This deletes your career, stats and refinery orders stored online for your Discord account, and signs you out. What's on this PC stays. This can't be undone.",
            "Unlink Discord", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        viewModel.ChooseExportPath = ChooseExportPath;
        viewModel.ChooseGameFolderPath = ChooseGameFolder;
        viewModel.RevealRequested = Reveal;
        // Enter commits a text field (they save on losing focus).
        AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), handledEventsToo: true);
        // The career panel goes away on a click anywhere else in the window.
        PreviewMouseDown += OnPreviewMouseDown;
    }

    /// <summary>The rail and the page beside it.</summary>
    public Mining.App.Shell.ShellViewModel Shell { get; }

    private readonly System.Windows.Threading.DispatcherTimer _orderTimer;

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

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox box)
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (e.Key == Key.Escape && DataContext is MainViewModel { CareerPanelOpen: true } vm)
        {
            vm.CloseCareerPanel();
            e.Handled = true;
        }
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // A click on the panel keeps it open, and so does one on the pip (which toggles it itself).
        if (DataContext is not MainViewModel { CareerPanelOpen: true } vm) return;
        if (e.OriginalSource is DependencyObject source && (IsInside<Views.CareerPanel>(source) || IsInside<Views.CareerPip>(source))) return;
        vm.CloseCareerPanel();
    }

    private static bool IsInside<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T) return true;
            node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return false;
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

    private string? ChooseGameFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the Star Citizen folder (or its LIVE or PTU folder)" };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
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
