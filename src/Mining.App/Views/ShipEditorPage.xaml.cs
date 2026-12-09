using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The Ships module's page: the fleet, and the top-down editor for the active ship; its data context is the app's view-model (inherited).</summary>
public partial class ShipEditorPage : UserControl
{
    public ShipEditorPage()
    {
        InitializeComponent();
        // Picking a seat or a slot puts the cursor in the search box, so the next keys find a laser or module.
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: EditSegmentVm or SeatMarkerVm })
            Dispatcher.BeginInvoke(() => PartSearchBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
}
