using System.Windows;
using System.Windows.Controls;

namespace Mining.App.Views;

/// <summary>The Scan module's page; its data context is the app's view-model (inherited).</summary>
public partial class ScanPage : UserControl
{
    private DateTime _pickerClosedAt = DateTime.MinValue;

    public ScanPage() => InitializeComponent();

    /// <summary>The plus opens the ore picker; pressing it while the picker is open closes it (the popup's own outside-click close would otherwise reopen it).</summary>
    private void OnAddTarget(object sender, RoutedEventArgs e)
    {
        if (DateTime.Now - _pickerClosedAt < TimeSpan.FromMilliseconds(250)) return;
        TargetPicker.IsOpen = true;
    }

    private void OnPickerClosed(object? sender, EventArgs e) => _pickerClosedAt = DateTime.Now;
}
