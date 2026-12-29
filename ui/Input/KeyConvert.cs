using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>From WPF's keys to the library's virtual-key codes.</summary>
public static class KeyConvert
{
    /// <summary>The key itself, also when Alt or an input method hides it.</summary>
    public static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    public static int VirtualKey(KeyEventArgs e) => KeyInterop.VirtualKeyFromKey(RealKey(e));

    public static KeyModifiers Modifiers(ModifierKeys keys)
    {
        var result = KeyModifiers.None;
        if (keys.HasFlag(ModifierKeys.Control)) result |= KeyModifiers.Ctrl;
        if (keys.HasFlag(ModifierKeys.Shift)) result |= KeyModifiers.Shift;
        if (keys.HasFlag(ModifierKeys.Alt)) result |= KeyModifiers.Alt;
        if (keys.HasFlag(ModifierKeys.Windows)) result |= KeyModifiers.Win;
        return result;
    }

    /// <summary>The modifiers held right now.</summary>
    public static KeyModifiers CurrentModifiers => Modifiers(Keyboard.Modifiers);
}
