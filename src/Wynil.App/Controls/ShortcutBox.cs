using System.Windows;
using System.Windows.Input;
using Wynil.Core.Runtime;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Wynil.App.Controls;

/// <summary>A button that records the next key combination. Escape cancels, Delete removes the shortcut.</summary>
public sealed class ShortcutBox : System.Windows.Controls.Button
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(nameof(Keys), typeof(string), typeof(ShortcutBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, _) => ((ShortcutBox)sender).Refresh()));
    public static readonly DependencyProperty IsRecordingProperty = DependencyProperty.Register(nameof(IsRecording), typeof(bool), typeof(ShortcutBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (sender, _) => ((ShortcutBox)sender).Refresh()));

    public ShortcutBox()
    {
        SetResourceReference(StyleProperty, "BaseButton");
        MinWidth = 150;
        Refresh();
    }

    public string Keys { get => (string)GetValue(KeysProperty); set => SetValue(KeysProperty, value); }
    public bool IsRecording { get => (bool)GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }

    protected override void OnClick()
    {
        IsRecording = !IsRecording;
        base.OnClick();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        IsRecording = false;
        base.OnLostKeyboardFocus(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            if (e.Key is Key.Delete or Key.Back) { Keys = string.Empty; e.Handled = true; }
            base.OnPreviewKeyDown(e);
            return;
        }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key is Key.Escape or Key.Tab) { IsRecording = false; return; }
        var modifiers = ShortcutModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ShortcutModifiers.Win;
        if (modifiers == ShortcutModifiers.None && key is Key.Delete or Key.Back) { Keys = string.Empty; IsRecording = false; return; }
        var shortcut = new Shortcut(modifiers, KeyInterop.VirtualKeyFromKey(key));
        if (!shortcut.IsUsable) { Content = "Use two of Ctrl, Alt, Shift"; return; }
        Keys = shortcut.ToString();
        IsRecording = false;
    }

    private void Refresh() => Content = IsRecording ? "Press the keys…" : string.IsNullOrEmpty(Keys) ? "Not set" : Keys.Replace("+", " + ", StringComparison.Ordinal);
}
