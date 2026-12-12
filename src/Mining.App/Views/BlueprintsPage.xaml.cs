using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The Blueprints module's page; its data context is the app's view-model (inherited).</summary>
public partial class BlueprintsPage : UserControl
{
    public BlueprintsPage() => InitializeComponent();

    /// <summary>Typing in a quality box is done: the box shows the quality in use (the snapped value, in Snap).</summary>
    private void QualityBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BlueprintSlotRow row) row.Commit();
    }

    private void QualityBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (sender as FrameworkElement)?.DataContext is BlueprintSlotRow row) row.Commit();
    }
}
