using System.Windows;

namespace Mining.App.Views;

/// <summary>The first-time consent to share mining stats. Returns true only when the player agrees.</summary>
public partial class ShareStatsConsent : Window
{
    public ShareStatsConsent() => InitializeComponent();

    private void Agree_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Decline_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
