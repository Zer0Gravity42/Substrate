using System.Windows;
using System.Windows.Controls;
using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The career pip floating in the bottom right of the app window; its data context is the app's view-model (inherited). Click pulls the career panel up.</summary>
public partial class CareerPip : UserControl
{
    public CareerPip() => InitializeComponent();

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.ToggleCareerPanel();
    }
}
