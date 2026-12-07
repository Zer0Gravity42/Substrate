using System.Windows;

namespace Mining.App.Views;

/// <summary>The first-time consent to send frames. Returns true only when the tester agrees.</summary>
public partial class SendFramesConsent : Window
{
    public SendFramesConsent() => InitializeComponent();

    private void Agree_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Decline_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
