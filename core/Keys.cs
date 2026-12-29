using System.Runtime.InteropServices;

namespace FramePlayer.Core;

[Flags]
public enum KeyModifiers { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

/// <summary>A key: Windows virtual-key code plus modifiers. Win is only there so such combinations can be refused.</summary>
public readonly record struct KeyCombo(int Vk, KeyModifiers Modifiers = KeyModifiers.None)
{
    public bool HasCtrl => Modifiers.HasFlag(KeyModifiers.Ctrl);
    public KeyCombo WithCtrl => this with { Modifiers = Modifiers | KeyModifiers.Ctrl };

    /// <summary>One line of text, e.g. "Ctrl+O".</summary>
    public override string ToString() => string.Join("+", KeyNames.Caps(this));
}

/// <summary>Windows virtual-key codes used by name in this library.</summary>
internal static class Vk
{
    public const int Tab = 0x09, Enter = 0x0D, Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Esc = 0x1B, Space = 0x20;
    public const int PageUp = 0x21, PageDown = 0x22, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28;
    public const int Menu = 0x5D, F4 = 0x73, F10 = 0x79, Comma = 0xBC;
    /// <summary>The [ \ ] keys of the US keyboard (VK_OEM_4, VK_OEM_5, VK_OEM_6).</summary>
    public const int LeftBracket = 0xDB, Backslash = 0xDC, RightBracket = 0xDD;
    public const int LeftWin = 0x5B, RightWin = 0x5C;

    public static bool IsWin(int vk) => vk is LeftWin or RightWin;
    public static bool IsModifier(int vk) => vk is Shift or Ctrl or Alt or (>= 0xA0 and <= 0xA5);

    /// <summary>Mouse buttons, input-method keys and out-of-range codes: not real keys.</summary>
    public static bool IsNoKey(int vk) => vk is <= 0x07 or 0xE5 or 0xE7 or >= 0xFF;
}

/// <summary>Names for key caps.</summary>
public static class KeyNames
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "Backspace", [Vk.Tab] = "Tab", [0x0C] = "Clear", [Vk.Enter] = "Enter",
        [Vk.Shift] = "Shift", [Vk.Ctrl] = "Ctrl", [Vk.Alt] = "Alt", [0x13] = "Pause", [0x14] = "Caps Lock",
        [Vk.Esc] = "Esc", [Vk.Space] = "Space", [Vk.PageUp] = "Page Up", [Vk.PageDown] = "Page Down", [0x23] = "End", [0x24] = "Home",
        [Vk.Left] = "Left", [Vk.Up] = "Up", [Vk.Right] = "Right", [Vk.Down] = "Down", // words: Roboto has no arrows
        [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete",
        [Vk.LeftWin] = "Win", [Vk.RightWin] = "Win", [Vk.Menu] = "Menu",
        [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num ,", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
        [0x90] = "Num Lock", [0x91] = "Scroll Lock",
        [0xA6] = "Browser Back", [0xA7] = "Browser Forward",
        [0xAD] = "Volume Mute", [0xAE] = "Volume Down", [0xAF] = "Volume Up",
        [0xB0] = "Next Track", [0xB1] = "Previous Track", [0xB2] = "Media Stop", [0xB3] = "Media Play",
    };

    /// <summary>One text per cap: Ctrl+O gives "Ctrl", "O".</summary>
    public static IReadOnlyList<string> Caps(KeyCombo combo) => [.. ModifierCaps(combo.Modifiers), Name(combo.Vk)];

    /// <summary>Caps for modifiers held while waiting for the main key.</summary>
    public static IReadOnlyList<string> ModifierCaps(KeyModifiers modifiers)
    {
        var caps = new List<string>();
        if (modifiers.HasFlag(KeyModifiers.Win)) caps.Add("Win");
        if (modifiers.HasFlag(KeyModifiers.Ctrl)) caps.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Alt)) caps.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Shift)) caps.Add("Shift");
        return caps;
    }

    /// <summary>Name of a single key; punctuation is the character on the current keyboard layout.</summary>
    public static string Name(int vk)
    {
        if (Names.TryGetValue(vk, out var name)) return name;
        if (vk is >= '0' and <= '9' or >= 'A' and <= 'Z') return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return $"Num {vk - 0x60}";
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";

        // The low word is the character without Shift; the top bit only marks dead keys such as ^ or ´.
        const uint virtualKeyToCharacter = 2;
        char c = (char)(MapVirtualKeyEx((uint)vk, virtualKeyToCharacter, GetKeyboardLayout(0)) & 0xFFFF);
        return c > ' ' && !char.IsControl(c) ? char.ToUpperInvariant(c).ToString() : $"Key {vk}";
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, nint layout);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
}
