using System.Windows;
using System.Windows.Controls;

namespace Mining.App.Views;

/// <summary>The career pip in the bottom right of the app window; its data context is the app's view-model (inherited).</summary>
public partial class CareerPip : UserControl
{
    public CareerPip() => InitializeComponent();

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window) window.Shell.Select("career");
    }
}
