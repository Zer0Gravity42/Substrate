using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mining.App.ViewModels;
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


    [Fact]
    public void The_ships_page_draws_each_ship_from_above_with_its_markers()
    {
        if (Mining.Core.Loadout.GearCatalog.Default.IsEmpty) return; // the game-data gear table is not in this build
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
    public void The_refinery_page_draws_orders_with_a_done_badge()
    {
        Ui.Value.Invoke(() =>
        {
            var now = new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);
            var vm = new MainViewModel(() => new Settings(), _ => { }, OreCatalog.Default) { Clock = () => now };
            var book = new Mining.Core.Refining.RefineryBook();
            book.Add("ARC-L1 Wide Forest Station", "Quantainium, Taranite", 32, now.AddHours(-3), TimeSpan.FromHours(2));
            book.Add("CRU-L1 Ambitious Dream Station", "Bexalite", 12.5, now, TimeSpan.FromMinutes(83));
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
            Assert.Equal(1, vm.RefineryDoneCount);
        });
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
                    "blueprints": [ { "name": "FR-76 shield", "slots": 2, "category": "Shield" }, { "name": "Holdstrong", "slots": 2, "category": "Shield" } ] } } }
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
    public void Five_themes_with_graphite_gold_first_and_the_default()
    {
        var all = Mining.App.Themes.ThemeManager.All;
        Assert.Equal(["Graphite Gold", "Lilac", "Foundry", "Deep Space", "Steel"], all.Select(t => t.Name));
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
