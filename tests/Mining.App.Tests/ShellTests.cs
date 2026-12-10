using System.Windows;
using System.Windows.Controls;
using Mining.App.Icons;
using Mining.App.Shell;

namespace Mining.App.Tests;

internal static class StaRunner
{
    public static void Run(Action test)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

public class ShellTests
{
    private static AppModule M(string id, ModuleZone zone = ModuleZone.Main, Func<int>? badge = null, Func<FrameworkElement>? make = null) =>
        new(id, id.ToUpperInvariant(), "scan", zone, make ?? (() => new Border()), badge);

    [Fact]
    public void The_first_page_module_shows_first_and_the_foot_keeps_its_own_list()
    {
        var shell = new ShellViewModel([M("settings", ModuleZone.Foot), M("scan"), M("refinery")]);

        Assert.Equal("scan", shell.Current.Id);
        Assert.True(shell.Current.IsSelected);
        Assert.Equal(["scan", "refinery"], shell.Main.Select(i => i.Id));
        Assert.Equal(["settings"], shell.Foot.Select(i => i.Id));
    }

    [Fact]
    public void Choosing_a_module_selects_it_alone_and_makes_its_view_once() => StaRunner.Run(() =>
    {
        var made = 0;
        var shell = new ShellViewModel([M("scan"), M("refinery", make: () => { made++; return new Border(); })]);
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(shell.Select("refinery"));
        var first = shell.View;
        shell.Select("scan");
        shell.Select("refinery");

        Assert.Same(first, shell.View);
        Assert.Equal(1, made);
        Assert.Equal(["refinery"], shell.Items.Where(i => i.IsSelected).Select(i => i.Id));
        Assert.Contains(nameof(ShellViewModel.View), changed);
    });

    [Fact]
    public void A_view_is_not_made_until_its_page_is_shown()
    {
        var made = 0;
        _ = new ShellViewModel([M("scan"), M("later", make: () => { made++; return new Border(); })]);
        Assert.Equal(0, made);
    }

    [Fact]
    public void An_unknown_module_is_refused_and_nothing_changes()
    {
        var shell = new ShellViewModel([M("scan")]);
        Assert.False(shell.Select("nope"));
        Assert.Equal("scan", shell.Current.Id);
    }

    [Fact]
    public void Two_modules_of_one_id_or_none_at_all_is_a_mistake()
    {
        Assert.Throws<ArgumentException>(() => new ShellViewModel([M("scan"), M("scan")]));
        Assert.Throws<ArgumentException>(() => new ShellViewModel([]));
    }

    [Fact]
    public void A_badge_shows_its_count_and_hides_at_zero()
    {
        var n = 3;
        var shell = new ShellViewModel([M("scan"), M("refinery", badge: () => n)]);
        shell.RefreshBadges();
        var item = shell.Items[1];
        Assert.True(item.HasBadge);
        Assert.Equal("3", item.BadgeText);
        n = 250;
        shell.RefreshBadges();
        Assert.Equal("99+", item.BadgeText);
        n = 0;
        shell.RefreshBadges();
        Assert.False(item.HasBadge);
    }

    [Fact]
    public void The_apps_modules_are_the_pages_it_has_today()
    {
        var shell = new ShellViewModel(Modules.Default());
        Assert.Equal(["scan", "ores", "blueprints", "loadout", "ships", "refinery"], shell.Main.Select(i => i.Id));
        Assert.Equal(["settings"], shell.Foot.Select(i => i.Id));
        Assert.All(shell.Items, i => Assert.True(IconData.All.ContainsKey(i.Icon), i.Icon));
    }

    [Fact]
    public void The_reader_page_is_only_there_in_debug_mode()
    {
        var shell = new ShellViewModel(Modules.Default(debug: true));
        Assert.Equal(["scan", "ores", "blueprints", "loadout", "ships", "refinery", "reader"], shell.Main.Select(i => i.Id));
        Assert.All(shell.Items, i => Assert.True(IconData.All.ContainsKey(i.Icon), i.Icon));
    }
}

public class IconSetTests
{
    [Fact]
    public void The_whole_set_is_here_the_36_icons_and_the_logo()
    {
        Assert.Equal(37, IconData.All.Count); // 36 icons and the logo
        Assert.Contains("substrate-mark", IconData.All.Keys);
        Assert.Contains("settings-gear", IconData.All.Keys);
    }

    [Fact]
    public void Every_piece_parses_and_lies_on_the_24_unit_grid()
    {
        foreach (var (name, pieces) in IconData.All)
        {
            Assert.NotEmpty(pieces);
            foreach (var (geometry, _) in IconView.Pieces(name))
            {
                var b = geometry.Bounds;
                Assert.False(b.IsEmpty, name);
                Assert.InRange(b.Left, 0, 24);
                Assert.InRange(b.Top, 0, 24);
                Assert.InRange(b.Right, 0, 24);
                Assert.InRange(b.Bottom, 0, 24);
            }
        }
    }

    [Fact]
    public void The_logo_keeps_its_gold_seam()
    {
        var pieces = IconView.Pieces("substrate-mark");
        Assert.Contains(pieces, p => p.Own is not null);
        Assert.Contains(pieces, p => p.Own is null);
    }
}
