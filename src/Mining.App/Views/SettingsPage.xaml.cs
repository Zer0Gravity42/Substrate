using System.Windows;
using System.Windows.Controls;

using Mining.App.ViewModels;

namespace Mining.App.Views;

/// <summary>The Settings module's page; its data context is the app's view-model (inherited).</summary>
public partial class SettingsPage : UserControl
{
    private MainViewModel? _vm;

    public SettingsPage()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) _vm.UploadConsentRequested -= OnUploadConsentRequested;
            _vm = e.NewValue as MainViewModel;
            if (_vm is not null) _vm.UploadConsentRequested += OnUploadConsentRequested;
        };
    }

    /// <summary>Asks before sending is switched on; the switch stays off unless the tester agrees.</summary>
    private void OnUploadConsentRequested()
    {
        var dialog = new SendFramesConsent { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) _vm?.AcceptUploadConsent();
    }
}
