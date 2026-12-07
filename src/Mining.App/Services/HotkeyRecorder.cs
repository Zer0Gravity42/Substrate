using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Mining.App.Services;

/// <summary>
/// A hotkey box that records the keys pressed in it: hold the modifiers, press the key, and the box shows "Alt+Shift+E" and
/// saves it (the view-model checks it as if typed). Tab still moves on; Backspace or Delete alone clears the box.
/// Set <c>HotkeyRecorder.Records="True"</c> on a TextBox.
/// </summary>
public static class HotkeyRecorder
{
    public static readonly DependencyProperty RecordsProperty = DependencyProperty.RegisterAttached(
        "Records", typeof(bool), typeof(HotkeyRecorder), new PropertyMetadata(false, OnRecordsChanged));

    public static bool GetRecords(DependencyObject o) => (bool)o.GetValue(RecordsProperty);

    public static void SetRecords(DependencyObject o, bool value) => o.SetValue(RecordsProperty, value);

    /// <summary>The text for a pressed combination, written the way the settings read it; null while only modifiers are down.</summary>
    public static string? Text(ModifierKeys modifiers, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.System or Key.None)
            return null;
        var flags = HotkeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control)) flags |= HotkeyModifiers.Ctrl;
        if (modifiers.HasFlag(ModifierKeys.Alt)) flags |= HotkeyModifiers.Alt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) flags |= HotkeyModifiers.Shift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) flags |= HotkeyModifiers.Win;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return vk == 0 ? null : new HotkeyCombo(flags, vk).ToString();
    }

    private static void OnRecordsChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBox box) return;
        box.PreviewKeyDown -= OnKey;
        if ((bool)e.NewValue)
        {
            box.PreviewKeyDown += OnKey;
            box.IsReadOnlyCaretVisible = false;
        }
    }

    private static void OnKey(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None && key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete)
        {
            box.Text = "";
            return;
        }
        if (Text(modifiers, key) is not { } text) return;
        box.Text = text;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        box.SelectAll();
    }
}
