using System.Windows;

namespace Mining.App.Views;

/// <summary>Shows the next stats summary exactly as it would be sent, read-only.</summary>
public partial class StatsPreviewWindow : Window
{
    public StatsPreviewWindow(string intro, string json)
    {
        InitializeComponent();
        Intro.Text = intro;
        Json.Text = json;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
