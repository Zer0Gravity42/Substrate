using System.Windows;
using System.Windows.Controls;
using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The Career module's page; its data context is the app's view-model (inherited). Opening it clears the pip's dot.</summary>
public partial class CareerPage : UserControl
{
    public CareerPage() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.CareerOpened();
    }
}
