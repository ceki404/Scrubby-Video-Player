using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>What the main window knows about the keyboard focus when a key arrives.</summary>
/// <param name="OtherOwner">The settings window, a menu or a file dialog has the keyboard.</param>
public readonly record struct KeySituation(bool OtherOwner = false, bool JumpBoxOpen = false, bool DraggingTimeline = false, bool Fullscreen = false);

public enum KeyRouteKind
{
    /// <summary>Not for the player: do not mark the event as handled, the focused control may use it.</summary>
    LeaveToFocused,
    /// <summary>Used up without effect (auto-repeat): mark it as handled.</summary>
    Ignore,
    /// <summary>Run Action.</summary>
    RunAction,
    /// <summary>A step key went down: start stepping in Direction, fast or not. Replaces a step still running.</summary>
    StepDown,
    /// <summary>Ctrl went down or up while the step key stays held: continue in Direction with the new Fast.</summary>
    StepSpeed,
    /// <summary>The step key was released, or must count as released: stop stepping.</summary>
    StepUp,
    /// <summary>Esc: TimelineBar.CancelDrag.</summary>
    CancelDrag,
    /// <summary>Esc: leave fullscreen.</summary>
    LeaveFullscreen,
}

/// <param name="Direction">+1 forward, -1 back; for the Step kinds.</param>
/// <param name="Fast">Fast Scrub: 3 frames per step.</param>
public readonly record struct KeyRoute(KeyRouteKind Kind, PlayerAction? Action = null, int Direction = 0, bool Fast = false)
{
    /// <summary>What to put in KeyEventArgs.Handled. Ctrl itself stays unhandled: it changes speed but belongs to everyone.</summary>
    public bool Handled => Kind is not (KeyRouteKind.LeaveToFocused or KeyRouteKind.StepSpeed);
}

/// <summary>
/// Decides who gets a key press (DESIGN.md section 8). It remembers which step key is held, so keep one per main window
/// and send it every key down and key up: from the window's PreviewKeyDown/PreviewKeyUp and from the video child window.
/// </summary>
public sealed class KeyRouter(KeyBindings bindings)
{
    private const int VkCtrl = 0x11, VkLeftCtrl = 0xA2, VkRightCtrl = 0xA3, VkEsc = 0x1B;

    private int _heldVk; // 0 = no step key held
    private int _direction;
    private bool _fast;

    public bool IsStepKeyHeld => _heldVk != 0;

    public KeyRoute KeyDown(KeyEventArgs e, KeySituation situation) =>
        KeyDown(KeyConvert.VirtualKey(e), KeyConvert.Modifiers(e.KeyboardDevice.Modifiers), e.IsRepeat, situation);

    /// <summary>The key press is bound to a step, plain or fast: an open menu must not take it.</summary>
    public bool IsStepKey(KeyEventArgs e)
    {
        var command = bindings.Lookup(KeyConvert.VirtualKey(e), KeyConvert.Modifiers(e.KeyboardDevice.Modifiers));
        return command.Kind is KeyCommandKind.FastScrubForward or KeyCommandKind.FastScrubBack || command.Action is PlayerAction.NextFrame or PlayerAction.PreviousFrame;
    }

    public KeyRoute KeyUp(KeyEventArgs e) => KeyUp(KeyConvert.VirtualKey(e), KeyConvert.Modifiers(e.KeyboardDevice.Modifiers));

    /// <param name="modifiers">Held modifiers, including this key when it is one.</param>
    /// <param name="isRepeat">Windows' auto-repeat (bit 30 of lParam in WM_KEYDOWN).</param>
    public KeyRoute KeyDown(int vk, KeyModifiers modifiers, bool isRepeat, KeySituation situation)
    {
        if (situation.OtherOwner || situation.JumpBoxOpen) return default;
        if (IsCtrl(vk)) return ChangeSpeed(true);
        if (vk == VkEsc && modifiers == KeyModifiers.None)
        {
            if (isRepeat) return new KeyRoute(KeyRouteKind.Ignore);
            if (situation.DraggingTimeline) return new KeyRoute(KeyRouteKind.CancelDrag);
            return situation.Fullscreen ? new KeyRoute(KeyRouteKind.LeaveFullscreen) : default;
        }
        if (vk == _heldVk) return new KeyRoute(KeyRouteKind.Ignore);

        var command = bindings.Lookup(vk, modifiers);
        switch (command.Kind)
        {
            case KeyCommandKind.None: return default;
            case KeyCommandKind.FastScrubForward: return StartStep(vk, 1, true, isRepeat);
            case KeyCommandKind.FastScrubBack: return StartStep(vk, -1, true, isRepeat);
        }
        switch (command.Action)
        {
            case PlayerAction.NextFrame: return StartStep(vk, 1, false, isRepeat);
            case PlayerAction.PreviousFrame: return StartStep(vk, -1, false, isRepeat);
        }
        // Holding a key does its action once; only the volume keeps moving.
        bool repeats = command.Action is PlayerAction.VolumeUp or PlayerAction.VolumeDown;
        return isRepeat && !repeats ? new KeyRoute(KeyRouteKind.Ignore) : new KeyRoute(KeyRouteKind.RunAction, command.Action);
    }

    /// <summary>Works in every situation, so a held step key can always be let go.</summary>
    /// <param name="modifiers">Modifiers still held after this key went up.</param>
    public KeyRoute KeyUp(int vk, KeyModifiers modifiers)
    {
        if (IsCtrl(vk)) return ChangeSpeed(modifiers.HasFlag(KeyModifiers.Ctrl)); // the other Ctrl key may still be down
        return vk == _heldVk && vk != 0 ? ReleaseHeld() : default;
    }

    /// <summary>
    /// Call when the window loses the focus, and when the jump box, a menu, a dialog or the settings window opens.
    /// Returns StepUp when a step key was held; the key must then be pressed anew.
    /// </summary>
    public KeyRoute ReleaseHeld()
    {
        if (_heldVk == 0) return default;
        _heldVk = 0;
        return new KeyRoute(KeyRouteKind.StepUp, null, _direction, _fast);
    }

    private KeyRoute StartStep(int vk, int direction, bool fast, bool isRepeat)
    {
        if (isRepeat) return new KeyRoute(KeyRouteKind.Ignore);
        (_heldVk, _direction, _fast) = (vk, direction, fast);
        return new KeyRoute(KeyRouteKind.StepDown, null, direction, fast);
    }

    private KeyRoute ChangeSpeed(bool fast)
    {
        if (_heldVk == 0 || fast == _fast) return default;
        _fast = fast;
        return new KeyRoute(KeyRouteKind.StepSpeed, null, _direction, fast);
    }

    private static bool IsCtrl(int vk) => vk is VkCtrl or VkLeftCtrl or VkRightCtrl;
}
