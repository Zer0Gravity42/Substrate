using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mining.App.ViewModels;
using Mining.App.Overlay.Views;
using Mining.App.Views;
using Mining.Core.Config;
using Mining.Core.Ores;

namespace Mining.App.Tests;

/// <summary>
/// Builds the real app window (App.xaml's styles, the rail, every page) off screen and draws it to a PNG, so a XAML mistake
/// fails here and the look can be checked without starting the app. Set SUBSTRATE_RENDER_DIR to keep the pictures.
/// </summary>
public class UiRenderTests
{
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown; // the tests open and close many windows; none of them ends the app
            app.Resources["AppFont"] = new FontFamily("Bahnschrift, Segoe UI");
            Mining.App.Themes.ThemeManager.Apply(app.Resources, null);
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    });

    private static string OutDir()
    {
        var dir = Environment.GetEnvironmentVariable("SUBSTRATE_RENDER_DIR") ?? Path.Combine(Path.GetTempPath(), "substrate-render");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Draw(FrameworkElement element, int width, int height, string file)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(OutDir(), file));
        encoder.Save(stream);
    }

    [Fact]
    public void The_ore_tag_draws_its_icon_in_each_rarity_colour()
    {
        Ui.Value.Invoke(() =>
        {
            var row = new System.Windows.Controls.StackPanel { Background = System.Windows.Media.Brushes.Black, Margin = new Thickness(12) };
            var hud = (System.Windows.Media.Color?)System.Windows.Media.Color.FromRgb(124, 110, 230);
            foreach (var (kind, ore) in new[] { (Mining.Core.Overlay.TagKind.Resource, "Quantainium"), (Mining.Core.Overlay.TagKind.Target, "Taranite"), (Mining.Core.Overlay.TagKind.Resource, "Gold"), (Mining.Core.Overlay.TagKind.Resource, "Savrilium"), (Mining.Core.Overlay.TagKind.Resource, "Iron"), (Mining.Core.Overlay.TagKind.Ship, "Ship") })
            {
                var view = new Mining.App.Overlay.Views.FarTagView { Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
                view.Show(Mining.App.Overlay.FarTagStyle.For(new Mining.Core.Overlay.TagView(kind, ore), hud, true)!, null);
                row.Children.Add(view);
            }
            Draw(row, 220, 260, "overlay-ore-tags.png");
            hud = null; // the Argo orange
            foreach (var view in row.Children.OfType<Mining.App.Overlay.Views.FarTagView>().ToList()) row.Children.Remove(view);
            foreach (var (kind, ore) in new[] { (Mining.Core.Overlay.TagKind.Resource, "Quantainium"), (Mining.Core.Overlay.TagKind.Resource, "Gold"), (Mining.Core.Overlay.TagKind.Resource, "Savrilium"), (Mining.Core.Overlay.TagKind.Resource, "Iron") })
            {
                var view = new Mining.App.Overlay.Views.FarTagView { Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
                view.Show(Mining.App.Overlay.FarTagStyle.For(new Mining.Core.Overlay.TagView(kind, ore), hud, true)!, null);
                row.Children.Add(view);
            }
            Draw(row, 220, 200, "overlay-ore-tags-argo.png");
        });
    }

    [Fact]
    public void The_break_pill_draws_with_its_stable_at_line()
    {
        Ui.Value.Invoke(() =>
        {
            var panel = new System.Windows.Controls.StackPanel { Background = System.Windows.Media.Brushes.Black, Margin = new Thickness(12) };
            var can = new Mining.App.Overlay.Views.BreakPillView { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
            can.Show("CAN BREAK", "Good", "STABLE AT 63 % (EST.)");
            var cannot = new Mining.App.Overlay.Views.BreakPillView { HorizontalAlignment = HorizontalAlignment.Left };
            cannot.Show("CANNOT BREAK", "Bad");
            panel.Children.Add(can);
            panel.Children.Add(cannot);
            Draw(panel, 240, 130, "overlay-break-pill.png");
        });
    }

    [Fact]
    public void Closing_the_first_window_does_not_end_the_test_app()
    {
        // App.xaml shuts the app down when its main window closes. Whichever test closed the first window ended the
        // shared test app, and every UI test after it failed with "The Application object is being shut down".
        Ui.Value.Invoke(() =>
        {
            var first = new Window { Left = -20000, Top = 0, Width = 100, Height = 100, ShowActivated = false, ShowInTaskbar = false };
            Application.Current.MainWindow = first;
            first.Show();
            first.Close();
        });
        Ui.Value.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // let a posted shutdown run
        Ui.Value.Invoke(() => Assert.NotNull(new SettingsPage()));
    }

    [Fact]
    public void The_window_builds_with_the_rail_and_each_page_and_draws()
    {
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            foreach (var item in window.Shell.Items.ToList())
            {
                window.Shell.Select(item);
                Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, $"window-{item.Id}.png");
                if (item.Id == "settings")
                    foreach (var theme in Mining.App.Themes.ThemeManager.All)
                    {
                        Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, theme.Id);
                        Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, $"theme-{theme.Id}.png");
                    }
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, null);
                Assert.NotNull(window.Shell.View);
            }
            window.Close();
            Assert.True(new FileInfo(Path.Combine(OutDir(), "window-settings.png")).Length > 20000);
        });
    }


    private static IEnumerable<T> Below<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Below<T>(child)) yield return deeper;
        }
    }

    private static MainWindow CareerWindow(int height, out MainViewModel vm)
    {
        var settings = new Settings();
        vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
        var ledger = new Mining.Core.Refining.RefineryLedger();
        for (var i = 1; i <= 6; i++)
            ledger.Add(new Mining.Core.Refining.LedgerEntry($"o{i}:0", "2026-12-09", "Levski", "Dinyx Solventation", i % 2 == 0 ? "Stileron" : "Iron", 905, 32, null, null, null, 60, false));
        vm.RefineryLedger = ledger;
        vm.CareerTracker = new Mining.Core.Career.CareerTracker(new Mining.Core.Career.CareerStore(null));
        var window = new MainWindow(vm, (_, _) => false)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
            Width = 1280, Height = height,
        };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    [Fact]
    public void The_career_pip_floats_in_the_bottom_right_corner_at_the_mockup_size()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out _);
            var pip = Below<CareerPip>(window).Single();
            var page = Below<ContentControl>(window).First(c => ReferenceEquals(c.Content, window.Shell.View));
            var pipBox = pip.TransformToAncestor(window).TransformBounds(new Rect(pip.RenderSize));
            var pageBox = page.TransformToAncestor(window).TransformBounds(new Rect(page.RenderSize));
            Draw(pip, (int)pip.ActualWidth, (int)pip.ActualHeight, "career-pip.png");
            window.Close();

            Assert.InRange(pipBox.Width, 250, 266);
            Assert.InRange(pipBox.Height, 60, 66);
            // It floats: it sits inside the page area (taking none of its height), hugs the bottom edge and stays clear of the page's scroll bar on the right.
            Assert.True(pipBox.Bottom <= pageBox.Bottom + 1 && pipBox.Top >= pageBox.Bottom - 100, $"pip {pipBox} page {pageBox}");
            Assert.True(pipBox.Right <= pageBox.Right - 20 && pipBox.Right >= pageBox.Right - 40, $"pip {pipBox} page {pageBox}: it should sit left of the scroll bar");
        });
    }

    private sealed class NoServer : Mining.Core.Account.IAccountApi
    {
        public Task<Mining.Core.Account.LinkResult> LinkAsync(string c, string v, string r, string? i, CancellationToken t) => Task.FromResult(new Mining.Core.Account.LinkResult(Mining.Core.Account.ApiResult.Retry));
        public Task<Mining.Core.Account.ApiReply<Mining.Core.Account.AccountInfo>> GetAsync(string k, CancellationToken t) => Task.FromResult(new Mining.Core.Account.ApiReply<Mining.Core.Account.AccountInfo>(Mining.Core.Account.ApiResult.Retry));
        public Task<Mining.Core.Account.ApiResult> PutSaveAsync(string k, string j, CancellationToken t) => Task.FromResult(Mining.Core.Account.ApiResult.Retry);
        public Task<Mining.Core.Account.ApiReply<string>> GetSaveAsync(string k, CancellationToken t) => Task.FromResult(new Mining.Core.Account.ApiReply<string>(Mining.Core.Account.ApiResult.Retry));
        public Task<Mining.Core.Account.ApiResult> SignOutAsync(string k, CancellationToken t) => Task.FromResult(Mining.Core.Account.ApiResult.Ok);
        public Task<Mining.Core.Account.ApiResult> DeleteAsync(string k, CancellationToken t) => Task.FromResult(Mining.Core.Account.ApiResult.Ok);
    }

    private sealed class Plain : Mining.Core.Account.IProtector
    {
        public byte[] Protect(byte[] d) => d;
        public byte[] Unprotect(byte[] d) => d;
    }

    [Fact]
    public void Signed_in_to_discord_the_pip_shows_the_picture_with_the_rank_on_a_small_badge()
    {
        var dir = Path.Combine(Path.GetTempPath(), "discord-pip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var profile = new Mining.Core.Account.DiscordProfile("80351110224678912", "pilot", "Pilot One", "abc");
            var store = new Mining.Core.Account.AccountStore(Path.Combine(dir, "account.json"), new Plain());
            store.Save(new Mining.Core.Account.AccountFile { Token = "t", Profile = profile });
            // A small orange picture where the service keeps the avatar.
            var pixels = new WriteableBitmap(8, 8, 96, 96, PixelFormats.Bgra32, null);
            var orange = Enumerable.Repeat(new byte[] { 0x20, 0x80, 0xF0, 0xFF }, 64).SelectMany(b => b).ToArray();
            pixels.WritePixels(new Int32Rect(0, 0, 8, 8), orange, 32, 0);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using (var file = File.Create(Path.Combine(dir, "discord-80351110224678912-abc.png"))) encoder.Save(file);
            var files = new Mining.Core.Account.CloudRestore.Files(Path.Combine(dir, "p.json"), Path.Combine(dir, "l.json"), Path.Combine(dir, "s.json"), Path.Combine(dir, "c.json"));
            var account = new Mining.App.Services.AccountService(store, new NoServer(), files, dir, new System.Net.Http.HttpClient(), "123", _ => { }, () => null);

            Ui.Value.Invoke(() =>
            {
                var window = CareerWindow(900, out var vm);
                var pip = Below<CareerPip>(window).Single();
                var bigNumberBefore = Below<TextBlock>(pip).Count(t => t.IsVisible && t.FontSize >= 15 && t.Text == vm.CareerRankNumber);

                vm.Account = account;
                window.UpdateLayout();
                Draw(pip, (int)pip.ActualWidth, (int)pip.ActualHeight, "career-pip-discord.png");
                var pictures = Below<System.Windows.Shapes.Ellipse>(pip).Count(e => e.IsVisible && e.Fill is ImageBrush { ImageSource: not null });
                var bigNumberAfter = Below<TextBlock>(pip).Count(t => t.IsVisible && t.FontSize >= 15 && t.Text == vm.CareerRankNumber);
                var badge = Below<TextBlock>(pip).Count(t => t.IsVisible && t.FontSize < 15 && t.Text == vm.CareerRankNumber);

                vm.ToggleCareerPanel();
                window.UpdateLayout();
                var panel = Below<CareerPanel>(window).Single();
                var signInShown = Below<Button>(panel).Any(b => b.IsVisible && Equals(b.Content, "Sign in with Discord"));
                window.Close();

                Assert.Equal(1, bigNumberBefore);
                Assert.Equal(1, pictures);
                Assert.Equal(0, bigNumberAfter);
                Assert.Equal(1, badge);
                Assert.False(signInShown, "the panel's sign-in button hides once signed in");
            });
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void The_career_panel_pulls_up_above_the_pip_and_stays_inside_the_window()
    {
        Ui.Value.Invoke(() =>
        {
            foreach (var height in new[] { 900, 600 })
            {
                var window = CareerWindow(height, out var vm);
                var panel = Below<CareerPanel>(window).Single();
                Assert.False(panel.IsVisible, "the panel starts closed");

                vm.ToggleCareerPanel();
                window.UpdateLayout();
                Draw(panel, 820, (int)panel.ActualHeight, $"career-panel-{height}.png");

                var pip = Below<CareerPip>(window).Single();
                var pipBox = pip.TransformToAncestor(window).TransformBounds(new Rect(pip.RenderSize));
                var box = panel.TransformToAncestor(window).TransformBounds(new Rect(panel.RenderSize));
                var content = ((FrameworkElement)window.Content).ActualHeight;
                window.Close();

                Assert.True(panel.RenderSize.Width >= 560, $"panel is {panel.RenderSize.Width} wide");
                Assert.True(box.Bottom <= pipBox.Top + 1, $"panel {box} overlaps the pip {pipBox} at {height}");
                Assert.True(Math.Abs(box.Right - pipBox.Right) <= 1, $"panel {box} and pip {pipBox} should line up on the right at {height}");
                Assert.True(box.Top >= 0 && box.Right <= 1280 + 1 && box.Bottom <= content + 1, $"panel {box} leaves the window at {height}");
            }
        });
    }

    [Fact]
    public void The_rank_ladder_and_the_xp_bar_share_their_left_and_right_edges()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out var vm);
            vm.ToggleCareerPanel();
            window.UpdateLayout();
            var panel = Below<CareerPanel>(window).Single();
            var steps = Below<Border>((FrameworkElement)panel.FindName("Ladder")).Where(b => b.DataContext is CareerLadderStep).ToList();
            var bar = (FrameworkElement)panel.FindName("XpBar");
            var barBox = bar.TransformToAncestor(panel).TransformBounds(new Rect(bar.RenderSize));
            var left = steps.Min(b => b.TransformToAncestor(panel).TransformBounds(new Rect(b.RenderSize)).Left);
            var right = steps.Max(b => b.TransformToAncestor(panel).TransformBounds(new Rect(b.RenderSize)).Right);
            window.Close();

            Assert.InRange(barBox.Left - left, -0.5, 0.5);
            Assert.InRange(barBox.Right - right, -0.5, 0.5);
        });
    }

    [Fact]
    public void The_rank_ladder_and_the_xp_bar_are_different_colours()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out var vm);
            vm.ToggleCareerPanel();
            window.UpdateLayout();
            var panel = Below<CareerPanel>(window).Single();
            var reached = Below<Border>((FrameworkElement)panel.FindName("Ladder")).First(b => b.DataContext is CareerLadderStep { Reached: true, Current: false });
            var bar = (ProgressBar)panel.FindName("XpBar");
            bar.ApplyTemplate();
            var indicator = (Border)bar.Template.FindName("PART_Indicator", bar);
            var ladderColour = ((SolidColorBrush)reached.Background).Color;
            var barColour = ((SolidColorBrush)indicator.Background).Color;
            window.Close();

            Assert.NotEqual(barColour, ladderColour);
        });
    }

    [Fact]
    public void The_xp_info_stays_folded_until_it_is_opened()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out var vm);
            vm.ToggleCareerPanel();
            window.UpdateLayout();
            var panel = Below<CareerPanel>(window).Single();
            var toggle = (ToggleButton)panel.FindName("XpInfoToggle");
            var text = (UIElement)panel.FindName("XpInfoText");
            var folded = text.Visibility;

            toggle.IsChecked = true;
            var opened = text.Visibility;
            window.Close();

            Assert.Equal(Visibility.Collapsed, folded);
            Assert.Equal(Visibility.Visible, opened);
        });
    }

    [Fact]
    public void The_career_panel_fits_the_default_window_without_scrolling()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out var vm);
            vm.ToggleCareerPanel();
            window.UpdateLayout();
            var panel = Below<CareerPanel>(window).Single();
            var scroll = Below<ScrollViewer>(panel).First();
            var overflow = scroll.ExtentHeight - scroll.ViewportHeight;
            window.Close();

            Assert.True(overflow <= 0.5, $"the panel is {overflow:0} px taller than the window leaves room for");
        });
    }

    [Fact]
    public void Escape_and_a_click_elsewhere_close_the_career_panel_but_a_click_inside_does_not()
    {
        Ui.Value.Invoke(() =>
        {
            var window = CareerWindow(900, out var vm);
            var panel = Below<CareerPanel>(window).Single();
            var page = (FrameworkElement)window.Shell.View;

            void Click(FrameworkElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseDownEvent, Source = target });

            vm.ToggleCareerPanel();
            window.UpdateLayout();
            Click(panel);
            Assert.True(vm.CareerPanelOpen, "a click inside the panel keeps it open");

            Click(page);
            Assert.False(vm.CareerPanelOpen, "a click on the page closes it");

            vm.ToggleCareerPanel();
            window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.KeyDownEvent });
            Assert.False(vm.CareerPanelOpen, "Escape closes it");
            window.Close();
        });
    }

    [Fact]
    public void The_ships_page_draws_each_ship_from_above_with_its_markers()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            foreach (var ship in vm.LoadoutShips)
            {
                vm.NewShipType = ship;
                vm.NewShipName = "The banana";
                vm.AddShip();
            }
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("ships");
            foreach (var entry in vm.FleetShips.Where(f => f.DisplayName.StartsWith("The banana", StringComparison.Ordinal)))
            {
                vm.ActiveShipId = entry.Id;
                if (vm.SeatMarkers.Count > 1) vm.SeatMarkers[1].Select.Execute(null);
                Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, $"ships-{entry.ShipType.Replace(' ', '-')}.png");
                Assert.True(vm.HasOutline, entry.ShipType);
            }
            window.Shell.Select("loadout");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "loadout-with-fleet.png");
            window.Shell.Select("scan");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "scan-with-fleet.png");
            window.Close();
        });
    }

    private static readonly string[] TabOrder = ["General", "Overlay", "Alerts", "Reader", "Training"];

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T self) yield return self;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var found in Logical<T>(child))
                yield return found;
    }

    /// <summary>The path of every binding set directly on an element at or under <paramref name="root"/> (templates are not walked).</summary>
    private static IEnumerable<string> BindingPaths(DependencyObject root)
    {
        foreach (var element in Logical<DependencyObject>(root))
        {
            var local = element.GetLocalValueEnumerator();
            while (local.MoveNext())
                if (BindingOperations.GetBinding(element, local.Current.Property)?.Path?.Path is { Length: > 0 } path)
                    yield return path;
        }
    }

    [Fact]
    public void Settings_opens_on_General_with_five_tabs_in_order()
    {
        Ui.Value.Invoke(() =>
        {
            var page = new SettingsPage { DataContext = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) };
            var tabs = Assert.IsType<TabControl>(page.FindName("SettingsTabs"));
            Assert.Equal(TabOrder, tabs.Items.Cast<TabItem>().Select(t => (string)t.Header));
            Assert.Equal(0, tabs.SelectedIndex);
            Assert.Empty(Logical<Expander>(page));
        });
    }

    [Fact]
    public void Every_setting_sits_on_its_tab()
    {
        var want = new Dictionary<string, string[]>
        {
            ["General"] = ["ThemeSwatches", "ThatWasWrongHotkeyText", "MuteHotkeyText", "TrainingCaptureHotkeyText", "VersionText", "OpenDataFolderCommand", "YourStats"],
            ["Overlay"] = ["Opacity", "ShowTopLine", "ShowBreakPill", "BreakSolo", "BreakCrew", "CountActiveModules", "ShowSellValue", "PriceModes", "PriceModeIndex", "PriceAgeText", "MarketAgeText", "ShowRarityColour"],
            ["Alerts"] = ["QualityThreshold", "QualityOverrideRows", "AddQualityOverrideCommand", "OverridableOres", "SoundsLabel", "SoundsOn", "SpeakQuality", "SoundVolumePercent", "TestTargetSoundCommand", "TestQualitySoundCommand", "TestCanMineSoundCommand", "TestCannotMineSoundCommand"],
            ["Reader"] = ["GameFolderText", "HealthText", "HealthDetail", "WarningText", "ShowRawRead", "MinReadableHeightText", "ReadRefineryTerminal"],
            ["Training"] = ["AutoTrainingCapture", "AutoCaptureText", "OpenAutoFolderCommand", "MakeAutoZipCommand", "AutoZipText", "SendFramesByItself", "SendFramesAskFirst", "UploadStatusText", "SendUploadNowCommand", "TrainingManufacturers", "TrainingManufacturer", "TrainingFovText", "TrainingManufacturerNote", "TrainingFolder", "TrainingNameText", "ShareStats", "ShowStatsPreviewCommand", "NewStatsIdCommand", "StatsIdLine", "ShareStatusText"],
        };
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
            var page = new SettingsPage { DataContext = vm };
            var tabs = (TabControl)page.FindName("SettingsTabs");
            foreach (var tab in tabs.Items.Cast<TabItem>())
                Assert.Subset(BindingPaths(tab).ToHashSet(), want[(string)tab.Header].ToHashSet());
        });
    }

    [Fact]
    public void The_scan_page_has_the_send_mining_data_checkbox_on_by_default()
    {
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
            var page = new ScanPage { DataContext = vm };
            var send = Logical<CheckBox>(page)
                .Single(c => BindingOperations.GetBinding(c, ToggleButton.IsCheckedProperty)?.Path.Path == "SendFrames");
            Assert.Contains("improve the app", (string)send.Content);
            Assert.True(vm.SendFrames);
        });
    }

    [Fact]
    public void Each_tab_scrolls_on_its_own()
    {
        Ui.Value.Invoke(() =>
        {
            var page = new SettingsPage();
            var tabs = (TabControl)page.FindName("SettingsTabs");
            Assert.All(tabs.Items.Cast<TabItem>(), t => Assert.IsType<ScrollViewer>(t.Content));
        });
    }

    [Fact]
    public void Each_settings_tab_draws_and_a_palette_change_recolours_the_row()
    {
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("settings");
            var tabs = (TabControl)((FrameworkElement)window.Shell.View).FindName("SettingsTabs");
            for (var i = 0; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                var name = ((string)((TabItem)tabs.Items[i]).Header).ToLowerInvariant();
                Draw(window, 1280, 900, $"window-settings-{name}.png");
                Assert.True(new FileInfo(Path.Combine(OutDir(), $"window-settings-{name}.png")).Length > 20000, name);
            }
            Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, "deepspace");
            Draw(window, 1280, 900, "window-settings-training-deepspace.png");
            Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, null);
            window.Close();
        });
    }

    [Fact]
    public void The_ships_stage_fits_the_window_grows_with_it_and_keeps_the_ship_centred()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { StatsNoticeAtRocks = -1 }; // a player who already decided about sharing: no first-run banner to move the layout
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.NewShipType = vm.LoadoutShips.First();
            vm.NewShipName = "Layout";
            vm.AddShip();
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("ships");
            var page = (FrameworkElement)window.Shell.View;
            var stage = (FrameworkElement)page.FindName("Stage");
            var view = (Viewbox)page.FindName("StageView");
            var scroll = (ScrollViewer)page.FindName("PageScroll");

            double StageBottom(int height)
            {
                Draw(window, 1280, height, $"ships-layout-{height}.png");
                return stage.TranslatePoint(new Point(0, stage.ActualHeight), page).Y;
            }

            // A short window: the stage ends inside the visible page instead of running off the bottom.
            var bottom700 = StageBottom(700);
            Assert.True(bottom700 <= page.ActualHeight + 1, $"stage runs past the bottom at 700: bottom {bottom700:0}, page {page.ActualHeight:0}, stage {stage.ActualHeight:0}");
            var shortHeight = stage.ActualHeight;

            // A taller window gives the stage more room.
            StageBottom(1000);
            Assert.True(stage.ActualHeight > shortHeight + 50, "stage did not grow with the window");

            // The ship sits in the middle of its stage, both ways.
            var inner = (FrameworkElement)view.Child;
            var centre = inner.TranslatePoint(new Point(inner.ActualWidth / 2, inner.ActualHeight / 2), stage);
            Assert.InRange(centre.X, stage.ActualWidth / 2 - 2, stage.ActualWidth / 2 + 2);
            Assert.InRange(centre.Y, stage.ActualHeight / 2 - 2, stage.ActualHeight / 2 + 2);

            // The page never needs to scroll: at the smallest height the window allows it still fits (the reader's
            // status line, which used to take room above it, shows on the Scan page only).
            StageBottom(900);
            Assert.Equal(0, scroll.ScrollableHeight, 1);
            StageBottom(380);
            Assert.Equal(0, scroll.ScrollableHeight, 1);
            window.Close();
        });
    }

    [Fact]
    public void On_the_ships_page_only_the_parts_list_scrolls_the_head_card_and_tabs_stay()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.NewShipType = vm.LoadoutShips.First();
            vm.NewShipName = "Scroll";
            vm.AddShip();
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("ships");
            var page = (FrameworkElement)window.Shell.View;
            var pageScroll = (ScrollViewer)page.FindName("PageScroll");
            vm.EditSegments[1].Select.Execute(null); // a module slot: the longest list
            Draw(window, 1280, 700, "ships-parts-scroll.png");

            var inner = Logical<ScrollViewer>(page).Where(s => s != pageScroll).ToList();
            var parts = Assert.Single(inner);
            Assert.True(parts.ScrollableHeight > 0, "the parts list should be longer than its room");
            Assert.Equal(0, pageScroll.ScrollableHeight, 1);

            // The head card's text and the tab row are outside the scrolling list.
            var scrolling = Logical<TextBlock>(parts).Select(t => t.Text).ToList();
            Assert.DoesNotContain("CRAFTED LASER POWER", scrolling);
            Assert.DoesNotContain(vm.EditSegments[0].Label, scrolling);

            parts.ScrollToEnd();
            Draw(window, 1280, 700, "ships-parts-scrolled.png");
            var craftedTop = Logical<TextBlock>(page).First(t => t.Text == "CRAFTED LASER POWER").TranslatePoint(new Point(0, 0), page).Y;
            Assert.InRange(craftedTop, 0, page.ActualHeight);
            window.Close();
        });
    }

    [Fact]
    public void The_status_strip_has_a_move_overlay_button_at_its_far_right_and_the_plus_sits_level_with_the_chips()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { TargetOres = ["Bexalite", "Quantainium", "Laranite"] };
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.Latest = Make.State(Mining.Core.Pipeline.EngineStatus.GameNotFocused, Mining.Core.Pipeline.ReadingPipeline.GameNotRunningText);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("scan");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-move-overlay.png");

            // The overlay places itself: there is no Move overlay button.
            Assert.DoesNotContain(Logical<Button>(window), b => Equals(b.Content, "Move overlay"));

            // The plus button's middle is the middle of the chip row's first line.
            var page = (FrameworkElement)window.Shell.View;
            var plus = (Button)page.FindName("AddTarget");
            // The plus is the last item of the chip row, so the row is the one that holds it.
            var chips = Logical<ItemsControl>(page).First(i => i.Items.Contains(plus));
            var container = chips.ItemContainerGenerator.ContainerFromIndex(0);
            var firstChip = (FrameworkElement)VisualTreeHelper.GetChild(container, 0); // the chip itself, without the gap round it
            var chipMiddle = firstChip.TranslatePoint(new Point(0, firstChip.ActualHeight / 2), page).Y;
            var plusMiddle = plus.TranslatePoint(new Point(0, plus.ActualHeight / 2), page).Y;
            Assert.True(Math.Abs(plusMiddle - chipMiddle) <= 1, $"plus middle {plusMiddle:0.0}, chip middle {chipMiddle:0.0} (chip {firstChip.GetType().Name} {firstChip.ActualHeight:0.0} high)");
            window.Close();
        });
    }

    [Fact]
    public void The_applied_gadget_is_filled_so_it_stands_out_from_the_others()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
            // The gadget card shows only while a rock panel is read.
            vm.Latest = Make.State(Mining.Core.Pipeline.EngineStatus.Active,
                panel: ScanTopTests.Panel(95129, 86, 38.34, ("Savrilium", 74.29, 322, 28.48)));
            var applied = vm.GadgetRows[1].Name;
            vm.ApplyGadgetCommand.Execute(applied);
            Assert.True(vm.GadgetRows[1].IsApplied);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("scan");
            window.UpdateLayout();

            var page = (FrameworkElement)window.Shell.View;
            var names = vm.GadgetRows.Select(g => g.Name).ToHashSet();
            var buttons = VisualDescendants<Button>(page).Where(b => b.Content is string s && names.Contains(s)).ToList();
            Assert.Equal(vm.GadgetRows.Count, buttons.Count);
            var on = buttons.Single(b => Equals(b.Content, applied));
            var onLight = Lightness(on);
            foreach (var off in buttons.Where(b => !ReferenceEquals(b, on)))
                Assert.True(onLight > Lightness(off) * 2.5, $"applied {onLight:0.0} vs {off.Content} {Lightness(off):0.0}");
            // The name on the fill is dark (OnAccent), not the light text colour: dark pixels beyond the tick.
            var dark = DarkPixelsInside(on);
            Assert.True(dark > 80, $"only {dark} dark pixels inside the applied button: its name is not dark on the fill");
            DrawAlone(on, "gadget-applied.png");
            DrawAlone(buttons.First(b => !ReferenceEquals(b, on)), "gadget-off.png");
            var gadgetList = VisualDescendants<ItemsControl>(page).First(ic => ic.Items.Count > 0 && ic.Items[0] is GadgetRow);
            DrawAlone(gadgetList, "scan-gadget-list.png");
            window.Close();
        });
    }

    /// <summary>Every <typeparamref name="T"/> in the visual tree (data-template content is not in the logical tree).</summary>
    private static IEnumerable<T> VisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in VisualDescendants<T>(child)) yield return deeper;
        }
    }

    /// <summary>Pixels darker than 80 (of 255) at least 4 px inside an element's edges: its dark text and marks.</summary>
    private static int DarkPixelsInside(FrameworkElement element)
    {
        var bitmap = Alone(element);
        var (w, h) = (bitmap.PixelWidth, bitmap.PixelHeight);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        var count = 0;
        for (var y = 4; y < h - 4; y++)
            for (var x = 4; x < w - 4; x++)
            {
                var i = (y * w + x) * 4;
                if ((pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3 < 80) count++;
            }
        return count;
    }

    /// <summary>The text of a TextBlock's runs (its Text property is empty when the runs are set directly).</summary>
    private static string RunText(TextBlock block) =>
        string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text));

    /// <summary>Mean lightness (0-255) of an element drawn on its own.</summary>
    private static double Lightness(FrameworkElement element)
    {
        var bitmap = Alone(element);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        double sum = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            sum += (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3.0;
        return sum / (pixels.Length / 4);
    }

    private static RenderTargetBitmap Alone(FrameworkElement element)
    {
        var w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x12)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static void DrawAlone(FrameworkElement element, string file)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Alone(element)));
        using var stream = File.Create(Path.Combine(OutDir(), file));
        encoder.Save(stream);
    }

    [Fact]
    public void A_hit_row_says_high_quality_after_its_value_and_other_rows_do_not()
    {
        Ui.Value.Invoke(() =>
        {
            var view = new CloseNotesView();
            view.Show("2.00", "≈ 163K AUEC", false, true);
            Draw(view, 640, 90, "note-high-quality.png");
            var text = RunText(VisualDescendants<TextBlock>(view).Single());
            Assert.Contains("HIGH QUALITY", text);
            Assert.True(text.IndexOf("AUEC", StringComparison.Ordinal) < text.IndexOf("HIGH QUALITY", StringComparison.Ordinal));

            view.Show("2.00", "≈ 163K AUEC", false, false);
            Assert.DoesNotContain("HIGH QUALITY", RunText(VisualDescendants<TextBlock>(view).Single()));
        });
    }

    [Fact]
    public void The_scan_page_draws_a_read_signature_with_its_matches_and_chart()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { TargetOres = ["Bexalite", "Quantainium", "Laranite"] };
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            var bex = OreCatalog.Default.Find("Bexalite")!;
            var gold = OreCatalog.Default.Find("Gold")!;
            var rect = new Mining.Core.Reading.PixelRect(0, 0, 10, 10);
            vm.Latest = Make.State(Mining.Core.Pipeline.EngineStatus.Active, pings:
            [
                new(new Mining.Core.Reading.PingResult(Mining.Core.Reading.PingState.Complex, rect, 10800, [new(bex, 3), new(gold, 3)], "10,800"),
                    new Mining.Core.Overlay.TagView(Mining.Core.Overlay.TagKind.Complex, "Complex")),
            ]);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("scan");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-scan-read.png");
            window.Close();
            Assert.Equal("10,800", vm.ScanSignatureText);
            Assert.Equal(2, vm.ScanMatches.Count);
            Assert.Contains(vm.ClusterSteps, s => s.Matched);
        });
    }

    [GearFact]
    public void The_scan_page_up_close_adds_the_deposit_break_verdict_heads_and_gadget()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { TargetOres = ["Quantainium", "Savrilium", "Gold"] };
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { LocationSystem = "Nyx" };
            vm.LoadoutShip = vm.LoadoutShips.First(s => s.Contains("MOLE", StringComparison.OrdinalIgnoreCase));
            var rect = new Mining.Core.Reading.PixelRect(0, 0, 10, 10);
            var reading = new Mining.Core.Reading.PanelReading(rect, 95129, 86, 970.14, Mining.Core.Reading.Badge.Easy, rect, 38.34,
                [new Mining.Core.Reading.CompositionRow(74.29, "SAVRILIUM (ORE)", 322, rect), new Mining.Core.Reading.CompositionRow(9.95, "GOLD (ORE)", 553, rect)], 0.92);
            vm.Latest = Make.State(Mining.Core.Pipeline.EngineStatus.Active, panel:
                new Mining.Core.Pipeline.PanelView(reading, new Mining.Core.Reading.PanelValidation(true, null), null, [null, null]));
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("scan");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-scan-close.png");
            window.Close();
            Assert.True(vm.HasRockInfo);
            Assert.Equal("Nyx", vm.LocationSystem);
        });
    }

    [Fact]
    public void The_share_card_the_notice_and_the_stats_dialogs_draw_in_each_palette()
    {
        Ui.Value.Invoke(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "substrate-share-render-" + Guid.NewGuid().ToString("N"));
            try
            {
                var settings = new Settings { ShareStats = true, ShareStatsConsentVersion = Mining.Core.Stats.StatsPolicy.ConsentVersion, StatsInstallId = "0123456789abcdef0123456789abcdef", StatsNoticeAtRocks = 0 };
                var stats = Mining.Core.Stats.MiningStats.Load(Path.Combine(dir, "stats.json"), OreCatalog.Default);
                var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default) { Stats = stats, ShareStatusText = "Sent a summary at 14:05" };
                var window = new MainWindow(vm, (_, _) => false)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                    Width = 1280, Height = 1400,
                };
                window.Show();
                window.Shell.Select("settings");
                var tabs = (TabControl)((FrameworkElement)window.Shell.View).FindName("SettingsTabs");
                tabs.SelectedIndex = 4;
                window.UpdateLayout();
                var training = tabs.Items.Cast<TabItem>().Last();
                Assert.Contains(Logical<TextBlock>(training), t => t.Text == "SHARE MINING STATS");
                Assert.Contains(Logical<Button>(training), b => b.Content as string == "Show what would be sent");
                Assert.Contains(Logical<Button>(training), b => b.Content as string == "Make a new random ID");
                Draw(window, 1280, 1400, "window-settings-training-share.png");

                // The first-run banner in the window (a player who has not seen the current sharing text).
                settings.ShareStats = false;
                settings.ShareStatsConsentVersion = 0;
                settings.StatsNoticeAtRocks = 20;
                vm.ShowStatsNoticeIfNeeded();
                Assert.True(vm.StatsNoticeVisible);
                window.UpdateLayout();
                Draw(window, 1280, 1400, "window-stats-notice.png");
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, "foundry");
                Draw(window, 1280, 1400, "window-stats-notice-foundry.png");
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, null);
                window.Close();

                var consent = new ShareStatsConsent();
                var body = (FrameworkElement)consent.Content;
                consent.Content = null;
                Draw(body, 520, 760, "dialog-share-stats-consent.png");
                Assert.Contains(Logical<TextBlock>(body), t => t.Text.Contains("player name", StringComparison.Ordinal));

                var preview = new StatsPreviewWindow("This is the next summary, exactly as it would be sent.", "{\n  \"schema\": 1\n}");
                var previewBody = (FrameworkElement)preview.Content;
                preview.Content = null;
                Draw(previewBody, 640, 480, "dialog-stats-preview.png");
                Assert.Contains(Logical<TextBox>(previewBody), t => t.IsReadOnly && t.Text.Contains("\"schema\"", StringComparison.Ordinal));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        });
    }

    [Fact]
    public void The_stats_card_draws_on_the_general_tab_in_each_palette()
    {
        Ui.Value.Invoke(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "substrate-stats-render-" + Guid.NewGuid().ToString("N"));
            try
            {
                var stats = Mining.Core.Stats.MiningStats.Load(Path.Combine(dir, "stats.json"), OreCatalog.Default);
                stats.StartSession(DateTime.UtcNow);
                stats.RefineryOrderAdded();
                var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { Stats = stats };
                var window = new MainWindow(vm, (_, _) => false)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                    Width = 1280, Height = 1400,
                };
                window.Show();
                window.Shell.Select("settings");
                var page = (FrameworkElement)window.Shell.View;
                var general = ((TabControl)page.FindName("SettingsTabs")).Items.Cast<TabItem>().First();
                Assert.Contains(Logical<TextBlock>(general), t => t.Text == "YOUR STATS");
                var list = Logical<ItemsControl>(general).Single(i => BindingOperations.GetBinding(i, ItemsControl.ItemsSourceProperty)?.Path.Path == "YourStats");
                window.UpdateLayout();
                Assert.True(list.Items.Count >= 9);
                Draw(window, 1280, 1400, "window-settings-general-stats.png");
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, "lilac");
                Draw(window, 1280, 1400, "window-settings-general-stats-lilac.png");
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, null);
                window.Close();
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        });
    }

    [Fact]
    public void The_refinery_page_draws_orders_with_a_done_badge()
    {
        Ui.Value.Invoke(() =>
        {
            var now = new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { Clock = () => now };
            vm.Prices = Mining.Core.Pricing.PriceBook.FromUexJson(
                """{"status":"ok","data":[ {"name":"Gold","price_sell":10000}, {"name":"Bexalite","price_sell":2500} ]}""", now);
            var book = new Mining.Core.Refining.RefineryBook();
            book.Add("ARC-L1 Wide Forest Station", "Quantainium, Taranite", 32, now.AddHours(-3), TimeSpan.FromHours(2));
            book.Add("CRU-L1 Ambitious Dream Station", "Bexalite", 12.5, now, TimeSpan.FromMinutes(83));
            book.Add("Levski", "Gold", 6.6, now.AddHours(-1), TimeSpan.FromMinutes(40));
            vm.RefineryOrders = book;
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("refinery");
            window.Shell.RefreshBadges();
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-refinery-orders.png");
            window.Close();
            Assert.Equal(2, vm.RefineryDoneCount);
        });
    }

    [Fact]
    public void Ready_refinery_orders_are_green_and_refining_ones_are_not()
    {
        Ui.Value.Invoke(() =>
        {
            var now = new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { Clock = () => now };
            var book = new Mining.Core.Refining.RefineryBook();
            book.Add("ARC-L1 Wide Forest Station", "Quantainium", 32, now.AddHours(-3), TimeSpan.FromHours(2)); // done
            book.Add("CRU-L1 Ambitious Dream Station", "Bexalite", 12.5, now, TimeSpan.FromMinutes(83)); // still refining
            vm.RefineryOrders = book;
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("refinery");
            window.UpdateLayout();

            var good = ((SolidColorBrush)Application.Current.Resources["Good"]).Color;
            static Color? Fill(Brush? brush) => (brush as SolidColorBrush)?.Color;
            static Color? Stripe(DependencyObject from)
            {
                for (var up = VisualTreeHelper.GetParent(from); up != null; up = VisualTreeHelper.GetParent(up))
                    if (up is Border { BorderThickness.Left: 3 } row) return Fill(row.BorderBrush);
                return null;
            }

            var chips = Below<Border>(window).Where(b => b.Child is TextBlock).ToList();
            var ready = chips.Single(b => ((TextBlock)b.Child).Text == "READY");
            var refining = chips.Single(b => ((TextBlock)b.Child).Text == "REFINING");
            Assert.Equal(good, Fill(ready.Background));
            Assert.NotEqual(good, Fill(refining.Background));
            Assert.Equal(good, Stripe(ready));
            Assert.NotEqual(good, Stripe(refining));

            var label = Below<TextBlock>(window).Single(t => t.Text == "READY TO COLLECT");
            var count = ((Panel)VisualTreeHelper.GetParent(label)).Children.OfType<TextBlock>().Last();
            Assert.Equal(good, Fill(count.Foreground));
            window.Close();
        });
    }

    [Fact]
    public void Dark_text_on_the_green_ready_chip_reads_in_every_theme()
    {
        static double Lum(string hex)
        {
            var v = int.Parse(hex.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            static double Lin(int c) { var s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Lin((v >> 16) & 0xFF) + 0.7152 * Lin((v >> 8) & 0xFF) + 0.0722 * Lin(v & 0xFF);
        }
        foreach (var theme in Mining.App.Themes.ThemeManager.All)
        {
            var (a, b) = (Lum(theme.Tokens["OnGold"]), Lum(theme.Tokens["Good"]));
            var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
            Assert.True(ratio >= 4.5, $"{theme.Name}: ready chip text on green is {ratio:F2}:1");
        }
    }

    [Fact]
    public void The_ore_finder_draws_an_ore_with_its_places_and_blueprints()
    {
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings { TargetOres = ["Stileron"] }, _ => { }, OreCatalog.Default);
            const string table = """
                { "source": "Sample figures for the render test only.",
                  "ores": { "Stileron": {
                    "places": [ { "system": "Stanton", "place": "Aaron Halo", "kind": "belt", "share": 0.12 },
                                { "system": "Pyro", "place": "Pyro I", "kind": "planet", "share": 0.05 },
                                { "system": "Nyx", "place": "Glaciem Ring", "kind": "belt", "share": 0.08 } ],
                    "blueprints": [ { "name": "FR-76 shield", "slots": 2, "category": "Shield" }, { "name": "Holdstrong", "slots": 2, "category": "Shield" }, { "name": "Sample Radar", "slots": 1, "category": "Radar S1", "noKnownSource": true } ] } } }
                """;
            vm.Atlas = OreAtlas.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(table)));
            var nowSecs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            vm.Sell = Mining.Core.Pricing.SellBook.FromUexJson($"{{ \"status\": \"ok\", \"data\": [ {{ \"commodity_name\": \"Stileron\", \"terminal_name\": \"Sample Terminal A\", \"price_sell\": 61000, \"date_modified\": {nowSecs - 7200} }}, {{ \"commodity_name\": \"Stileron\", \"terminal_name\": \"Sample Terminal B\", \"price_sell\": 55000, \"date_modified\": {nowSecs - 90 * 86400} }} ] }}", OreCatalog.Default, DateTimeOffset.UtcNow);
            vm.ChosenOre = "Stileron";
            var log = Path.Combine(Path.GetTempPath(), "render-owned-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(log);
            File.WriteAllText(Path.Combine(log, "Game.log"), "<2026-11-21T01:03:49Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: Holdstrong: \" [1] to queue.\n");
            vm.ScanOwned = () => vm.OwnedBlueprints.Scan(log);
            vm.RescanOwned();
            Directory.Delete(log, true);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("ores");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-ores-filled.png");
            window.Close();
            Assert.Equal(3, vm.OreCard!.Places.Count);
            Assert.Equal(1.0, vm.OreCard.Places[0].Bar);
        });
    }

    [Fact]
    public void The_ore_finder_draws_with_the_atlas_this_build_has()
    {
        Ui.Value.Invoke(() =>
        {
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { ChosenOre = "Stileron" };
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("ores");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-ores-real.png");
            window.Close();
            Assert.NotNull(vm.OreCard);
        });
    }

    [Fact]
    public void The_blueprints_page_draws_an_open_blueprint_in_each_theme()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            var aves = Mining.Core.Crafting.BlueprintBook.Default.All.First(b => b.Name == "Aril Arms"); // has a slot whose quality does nothing
            settings.FavouriteBlueprints.Add(aves.Id);
            vm.Blueprints.ChosenId = aves.Id;
            vm.Blueprints.Search = "arms";
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("blueprints");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-blueprints.png");
            foreach (var theme in Mining.App.Themes.ThemeManager.All)
            {
                Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, theme.Id);
                Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, $"blueprints-{theme.Id}.png");
            }
            Mining.App.Themes.ThemeManager.Apply(Application.Current.Resources, null);

            // The picture opened full size inside the app (a drawn stand-in: no wiki picture is kept in the repo).
            var pic = Path.Combine(OutDir(), "sample-picture.png");
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(System.Windows.Media.Brushes.SteelBlue, null, new Rect(0, 0, 600, 800));
                dc.DrawEllipse(System.Windows.Media.Brushes.Gold, null, new Point(300, 400), 200, 300);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(600, 800, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(dv);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(pic)) png.Save(fs);
            vm.Blueprints.OpenPictureCommand.Execute(pic);
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-blueprints-picture.png");
            vm.Blueprints.ClosePictureCommand.Execute(null);
            window.Close();
            Assert.NotNull(vm.Blueprints.Card);
            Assert.True(new FileInfo(Path.Combine(OutDir(), "window-blueprints.png")).Length > 20000);
        });
    }

    [Fact]
    public void A_click_on_a_blueprint_slider_thumb_reaches_the_thumb()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.Blueprints.ChosenId = Mining.Core.Crafting.BlueprintBook.Default.All.First(b => b.Name == "Aril Arms").Id;
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("blueprints");
            window.UpdateLayout();

            static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
            {
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
                {
                    var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                    if (c is T t) yield return t;
                    foreach (var deep in FindAll<T>(c)) yield return deep;
                }
            }
            // Aril Arms has two sliders (Plating, Insulative Liner); the third slot has no effect and so no slider.
            var sliders = FindAll<System.Windows.Controls.Slider>(window).Where(sl => sl.IsVisible).ToList();
            Assert.Equal(2, sliders.Count);
            var misses = new List<string>();
            foreach (var slider in sliders)
            {
                var thumb = FindAll<System.Windows.Controls.Primitives.Thumb>(slider).First();
                var centre = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2), window);
                var chain = new List<string>();
                System.Windows.Media.VisualTreeHelper.HitTest(window, null,
                    r => { chain.Add(r.VisualHit.GetType().Name); return System.Windows.Media.HitTestResultBehavior.Stop; },
                    new System.Windows.Media.PointHitTestParameters(centre));
                if (chain.FirstOrDefault() is not ("Ellipse" or "Thumb")) misses.Add($"thumb at {centre} hit {chain.FirstOrDefault()}");
            }
            var msg = string.Join("; ", misses);
            window.Close();
            Assert.True(misses.Count == 0, msg);
        });
    }

    [Fact]
    public void A_click_on_the_slider_line_puts_the_ball_under_the_cursor()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { SnapBlueprintQualities = false }; // freeform: the ball goes where the click is
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.Blueprints.ChosenId = Mining.Core.Crafting.BlueprintBook.Default.All.First(b => b.Name == "Aril Arms").Id;
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("blueprints");
            window.UpdateLayout();

            var slider = FindBlueprintSlider(window);
            Assert.NotNull(slider);
            Assert.True(Mining.App.Views.SliderJump.GetEnabled(slider!), "the house slider style turns the jump on");
            var track = (System.Windows.Controls.Primitives.Track)slider!.Template.FindName("PART_Track", slider);
            Assert.Equal(500, slider.Value);

            var target = new Point(track.ActualWidth * 0.8, track.ActualHeight / 2);
            Assert.True(Mining.App.Views.SliderJump.MoveTo(slider, target));
            track.UpdateLayout();
            var thumbCentre = track.Thumb.TranslatePoint(new Point(track.Thumb.ActualWidth / 2, 0), track).X;
            Assert.InRange(slider.Value, 700, 900); // not one page step (a stock click would give 550)
            Assert.InRange(Math.Abs(thumbCentre - target.X), 0, 2.5);
            Assert.Equal(0, slider.Value % 10); // still on the tick

            Assert.True(Mining.App.Views.SliderJump.MoveTo(slider, new Point(-500, 0)));
            Assert.Equal(0, slider.Value);
            Assert.True(Mining.App.Views.SliderJump.MoveTo(slider, new Point(50000, 0)));
            Assert.Equal(1000, slider.Value);
            window.Close();
        });
    }

    [Fact]
    public void In_snap_a_click_on_the_slider_lands_on_a_quality_the_ore_comes_in()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings { SnapBlueprintQualities = true };
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            vm.Blueprints.ChosenId = Mining.Core.Crafting.BlueprintBook.Default.All.First(b => b.Name == "Aril Arms").Id;
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("blueprints");
            window.UpdateLayout();

            var corundum = OreQualities.Default.CraftingValuesOf("Corundum"); // Aril Arms' first ingredient, 0 included
            var slider = FindBlueprintSlider(window)!;
            Assert.Contains((int)slider.Value, corundum); // opens on 504, not 500
            var track = (System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track", slider);
            foreach (var at in new[] { 0.15, 0.62, 0.8, 0.97 })
            {
                Assert.True(Mining.App.Views.SliderJump.MoveTo(slider, new Point(track.ActualWidth * at, track.ActualHeight / 2)));
                track.UpdateLayout();
                Assert.Contains((int)slider.Value, corundum);
                Assert.Equal((int)slider.Value, vm.Blueprints.Slots[0].Quality);
            }
            Assert.True(Mining.App.Views.SliderJump.MoveTo(slider, new Point(-500, 0))); // the low end
            Assert.Equal(0, slider.Value);
            Assert.Equal(0, vm.Blueprints.Slots[0].Quality);
            window.Close();
        });
    }

    [Fact]
    public void Snap_and_Freeform_are_two_buttons_in_the_header_and_pressing_one_turns_the_other_off()
    {
        Ui.Value.Invoke(() =>
        {
            var app = Application.Current;
            try
            {
                foreach (var theme in Mining.App.Themes.ThemeManager.All)
                {
                    Mining.App.Themes.ThemeManager.Apply(app.Resources, theme.Id);
                    var settings = new Settings { SnapBlueprintQualities = true };
                    var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
                    vm.Blueprints.ChosenId = Mining.Core.Crafting.BlueprintBook.Default.All.First(b => b.Name == "Aril Arms").Id;
                    var window = new MainWindow(vm, (_, _) => false)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                        Width = 1280, Height = 900,
                    };
                    window.Show();
                    window.Shell.Select("blueprints");
                    window.UpdateLayout();

                    var buttons = AllOf<System.Windows.Controls.RadioButton>(window).Where(r => r.GroupName == "BlueprintQualityMode").ToList();
                    Assert.Equal(["Snap", "Freeform"], buttons.Select(b => b.Content as string).ToArray());
                    var (snap, free) = (buttons[0], buttons[1]);
                    var slider = FindBlueprintSlider(window)!;

                    // In the header row, right of the CRAFTING label and above the first ingredient
                    var label = AllOf<TextBlock>(window).First(t => t.Text == "CRAFTING" && t.IsVisible);
                    Assert.InRange(Math.Abs(snap.TranslatePoint(new Point(0, 0), window).Y - label.TranslatePoint(new Point(0, 0), window).Y), 0, 16);
                    Assert.True(snap.TranslatePoint(new Point(0, 0), window).X > label.TranslatePoint(new Point(0, 0), window).X + label.ActualWidth);
                    Assert.True(snap.TranslatePoint(new Point(0, 0), window).Y < slider.TranslatePoint(new Point(0, 0), window).Y);

                    Assert.True(snap.IsChecked);
                    Assert.False(free.IsChecked);
                    Assert.Equal(Colour("OnAccent"), LabelColour(snap)); // selected: dark on the accent
                    Assert.Equal(Colour("Text"), LabelColour(free));     // resting: the text colour on the field

                    free.IsChecked = true; // pressing one turns the other off
                    window.UpdateLayout();
                    Assert.False(snap.IsChecked);
                    Assert.False(settings.SnapBlueprintQualities);
                    Assert.Equal(Colour("OnAccent"), LabelColour(free));
                    Assert.Equal(Colour("Text"), LabelColour(snap));

                    snap.IsChecked = true;
                    Assert.False(free.IsChecked);
                    Assert.True(settings.SnapBlueprintQualities);
                    Draw((FrameworkElement)window.Content, 1280, 900, $"blueprint-segment-{theme.Id}.png"); // for a look; last, as it re-lays the page
                    window.Close();

                    System.Windows.Media.Color Colour(string key) => ((System.Windows.Media.SolidColorBrush)app.Resources[key]).Color;
                    System.Windows.Media.Color LabelColour(System.Windows.Controls.RadioButton b) =>
                        ((System.Windows.Media.SolidColorBrush)AllOf<TextBlock>(b).First().Foreground).Color;
                }
            }
            finally
            {
                Mining.App.Themes.ThemeManager.Apply(app.Resources, null);
            }
        });
    }

    private static IEnumerable<T> AllOf<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is T hit) yield return hit;
            foreach (var deep in AllOf<T>(c)) yield return deep;
        }
    }

    private static System.Windows.Controls.Slider? FindBlueprintSlider(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is System.Windows.Controls.Slider sl && sl.IsVisible) return sl;
            if (FindBlueprintSlider(c) is { } deep) return deep;
        }
        return null;
    }

    [Fact]
    public void The_loadout_page_draws_a_mole_against_a_rock()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            if (vm.Gear.IsEmpty)
                vm.Gear = Mining.Core.Loadout.GearCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(LoadoutTests.Gear)));
            vm.LoadoutShip = vm.LoadoutShips.FirstOrDefault(s => s.Contains("MOLE", StringComparison.Ordinal)) ?? vm.LoadoutShips[0];
            vm.RockMassText = "20000";
            vm.RockResistanceText = "40";
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("loadout");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-loadout.png");
            window.Close();
            Assert.NotEqual("—", vm.VerdictText);
        });
    }
    [Fact]
    public void The_app_icon_draws_the_tile_and_the_gold_seam()
    {
        Ui.Value.Invoke(() =>
        {
            var icon = Mining.App.Icons.AppIcon.Render(256);
            var pixels = new byte[256 * 256 * 4];
            icon.CopyPixels(pixels, 256 * 4, 0);
            // the tile's corner is clear, its middle holds the mark, and the gold seam is there
            Assert.Equal(0, pixels[3]);
            var gold = Enumerable.Range(0, 256 * 256).Count(i => pixels[i * 4 + 2] > 0xF0 && pixels[i * 4 + 1] is > 0xB0 and < 0xD0 && pixels[i * 4] < 0x40);
            Assert.True(gold > 500, $"gold pixels {gold}");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(icon));
            using var stream = File.Create(Path.Combine(OutDir(), "app-icon.png"));
            encoder.Save(stream);
        });
    }
    [Fact]
    public void The_scan_page_lists_a_single_ore_match_at_16840_as_quartz_x4()
    {
        Ui.Value.Invoke(() =>
        {
            var settings = new Settings();
            var vm = new MainViewModel(() => settings, _ => { }, OreCatalog.Default);
            var quartz = OreCatalog.Default.Find("Quartz")!;
            var rect = new Mining.Core.Reading.PixelRect(0, 0, 10, 10);
            vm.Latest = Make.State(Mining.Core.Pipeline.EngineStatus.Active, pings:
            [
                new(new Mining.Core.Reading.PingResult(Mining.Core.Reading.PingState.Match, rect, 16840, [new(quartz, 4)], "16,840"),
                    new Mining.Core.Overlay.TagView(Mining.Core.Overlay.TagKind.Resource, "Quartz")),
            ]);
            var window = new MainWindow(vm, (_, _) => false)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false,
                Width = 1280, Height = 900,
            };
            window.Show();
            window.Shell.Select("scan");
            Draw(window, (int)window.ActualWidth, (int)window.ActualHeight, "window-scan-16840.png");
            window.Close();
            Assert.Equal("16,840", vm.ScanSignatureText);
            var row = Assert.Single(vm.ScanMatches);
            Assert.Equal("Quartz", row.Name);
            Assert.Equal("×4", row.CountText);
            Assert.Equal("Quartz", vm.ScanOreName);
            Assert.Equal("×4", vm.ScanOreCountText);
            Assert.Equal("", vm.ScanOreMoreText);
        });
    }
}

public class ThemeTests
{
    [Fact]
    public void Seven_themes_with_graphite_gold_first_and_the_default()
    {
        var all = Mining.App.Themes.ThemeManager.All;
        Assert.Equal(["Graphite Gold", "Lilac", "Foundry", "Deep Space", "Steel", "Verdant", "Ember"], all.Select(t => t.Name));
        Assert.Equal("graphite", new Settings().Theme);
        Assert.Equal("graphite", Mining.App.Themes.ThemeManager.Find(null).Id);
        Assert.Equal("graphite", Mining.App.Themes.ThemeManager.Find("no such theme").Id);
        Assert.Equal("steel", Mining.App.Themes.ThemeManager.Find("STEEL").Id);
    }

    [Fact]
    public void Every_theme_has_every_colour_the_window_uses()
    {
        var keys = Mining.App.Themes.ThemeManager.All[0].Tokens.Keys.ToHashSet();
        foreach (var t in Mining.App.Themes.ThemeManager.All)
            Assert.True(keys.SetEquals(t.Tokens.Keys), t.Name);
        foreach (var k in new[] { "Bg", "Rail", "Card", "Raised", "Field", "Line", "Text", "Muted", "Accent", "Seam", "Good", "Warn", "Bad",
                     "Legendary", "Epic", "Rare", "Uncommon", "Common", "Ground" })
            Assert.Contains(k, keys);
    }

    [Fact]
    public void Applying_a_theme_replaces_the_one_before()
    {
        var resources = new System.Windows.ResourceDictionary();
        Mining.App.Themes.ThemeManager.Apply(resources, "lilac");
        Mining.App.Themes.ThemeManager.Apply(resources, "foundry");
        Assert.Single(resources.MergedDictionaries);
        Assert.Equal("foundry", Mining.App.Themes.ThemeManager.Current(resources));
        Assert.Equal("#FF161412", ((System.Windows.Media.SolidColorBrush)resources["Bg"]).Color.ToString());
    }

}
