using System.Collections.ObjectModel;
using System.Windows;
using Mining.App.ViewModels;

namespace Mining.App.Shell;

/// <summary>One button of the rail.</summary>
public sealed class RailItem : ObservableObject
{
    private bool _selected;
    private int _badge;

    public RailItem(AppModule module) => Module = module;

    public AppModule Module { get; }
    public string Id => Module.Id;
    public string Title => Module.Title;
    public string Icon => Module.Icon;

    public bool IsSelected
    {
        get => _selected;
        internal set
        {
            if (_selected == value) return;
            _selected = value;
            Raise();
        }
    }

    /// <summary>The count on the button; 0 hides it.</summary>
    public int Badge
    {
        get => _badge;
        internal set
        {
            if (_badge == value) return;
            _badge = value;
            Raise(nameof(Badge), nameof(BadgeText), nameof(HasBadge));
        }
    }

    public bool HasBadge => _badge > 0;
    public string BadgeText => _badge > 99 ? "99+" : _badge.ToString();
}

/// <summary>The rail and the page beside it: which module is showing, and its view (made on first use, then kept).</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly Dictionary<string, FrameworkElement> _views = new(StringComparer.Ordinal);
    private RailItem? _current;

    public ShellViewModel(IEnumerable<AppModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var m in modules)
        {
            if (Items.Any(i => i.Id == m.Id))
                throw new ArgumentException($"two modules called {m.Id}");
            Items.Add(new RailItem(m));
        }
        if (Items.Count == 0)
            throw new ArgumentException("no modules");
        foreach (var i in Items.Where(i => i.Module.Zone == ModuleZone.Main))
            Main.Add(i);
        foreach (var i in Items.Where(i => i.Module.Zone == ModuleZone.Foot))
            Foot.Add(i);
        Select(Main.FirstOrDefault() ?? Items[0]);
    }

    public ObservableCollection<RailItem> Items { get; } = [];
    public ObservableCollection<RailItem> Main { get; } = [];
    public ObservableCollection<RailItem> Foot { get; } = [];

    public RailItem Current => _current!;

    /// <summary>The reader's status line ("Game not focused") is about scanning, so only the Scan page shows it.</summary>
    public bool ShowsReaderStatus => _current?.Id == "scan";

    /// <summary>The showing module's view.</summary>
    public FrameworkElement View => ViewOf(Current);

    public void Select(RailItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_current == item) return;
        if (_current is not null) _current.IsSelected = false;
        _current = item;
        item.IsSelected = true;
        Raise(nameof(Current), nameof(View), nameof(ShowsReaderStatus));
    }

    public bool Select(string id)
    {
        var item = Items.FirstOrDefault(i => i.Id == id);
        if (item is null) return false;
        Select(item);
        return true;
    }

    /// <summary>Refreshes the buttons' counts (call when something a count shows changes).</summary>
    public void RefreshBadges()
    {
        foreach (var i in Items)
            i.Badge = Math.Max(0, i.Module.Badge?.Invoke() ?? 0);
    }

    private FrameworkElement ViewOf(RailItem item)
    {
        if (!_views.TryGetValue(item.Id, out var view))
            _views[item.Id] = view = item.Module.Create();
        return view;
    }
}
