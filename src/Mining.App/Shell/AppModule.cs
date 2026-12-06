using System.Windows;

namespace Mining.App.Shell;

/// <summary>Where a module's button stands in the rail: with the pages, or at the foot (settings and the like).</summary>
public enum ModuleZone { Main, Foot }

/// <summary>
/// One page of the app window. The shell knows nothing of what a page holds: a feature is added by adding a module to
/// <see cref="Modules"/> (its icon from the icon set, its title, where it stands and how to make its view) and nothing else.
/// <paramref name="Badge"/> gives a count to show on the button (0 or null = none).
/// </summary>
public sealed record AppModule(string Id, string Title, string Icon, ModuleZone Zone, Func<FrameworkElement> Create, Func<int>? Badge = null);
