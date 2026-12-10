using System.Windows;
using System.Windows.Controls;
using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The career panel that pulls up over the page from the pip; its data context is the app's view-model (inherited).</summary>
public partial class CareerPanel : UserControl
{
    public CareerPanel() => InitializeComponent();

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.CloseCareerPanel();
    }

    // Hovering or focusing a badge says what it asks and how far along the player is.
    private void OnBadge(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CareerAchievementRow row }) return;
        DetailName.Text = row.Name + "  ";
        DetailRest.Text = row.Detail;
    }
}
