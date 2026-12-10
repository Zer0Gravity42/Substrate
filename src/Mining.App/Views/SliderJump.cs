using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Mining.App.Views;

/// <summary>
/// Makes a slider take a click on its line at once: the ball moves to the cursor and keeps following it while the button is held.
/// The stock slider only steps one page toward the cursor and repeats while held.
/// </summary>
public static class SliderJump
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(SliderJump), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider) return;
        slider.PreviewMouseLeftButtonDown -= OnPreviewMouseDown;
        if (e.NewValue is true) slider.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider || !slider.IsEnabled) return;
        if (Track(slider) is not { Thumb: { } thumb } track) return;
        if (thumb.IsMouseOver) return; // on the ball already: the normal drag

        if (!MoveTo(slider, e.GetPosition(track))) return;

        // Hand the press to the ball, now under the cursor, so holding and moving drags it.
        track.UpdateLayout();
        thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            Source = thumb,
        });
        e.Handled = true;
    }

    /// <summary>Sets the slider to the value at a point on its track (snapped to its ticks, kept in range). False when the point has no value.</summary>
    public static bool MoveTo(Slider slider, Point pointOnTrack)
    {
        if (Track(slider) is not { } track) return false;
        var value = track.ValueFromPoint(pointOnTrack);
        if (double.IsNaN(value) || double.IsInfinity(value)) return false;
        if (slider.IsSnapToTickEnabled && slider.TickFrequency > 0)
            value = slider.Minimum + Math.Round((value - slider.Minimum) / slider.TickFrequency) * slider.TickFrequency;
        slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
        return true;
    }

    private static Track? Track(Slider slider) =>
        slider.Template?.FindName("PART_Track", slider) as Track;
}
