using System.Diagnostics;
using System.Windows.Input;
using FramePlayer.Engine;

namespace FramePlayer.Testing;

/// One thing the user can do with a key. Up is only needed by commands that act while the key is held.
/// IsStep = may be combined with Ctrl (3x scrub). Ctrl = only together with Ctrl.
sealed record Command(string Id, string Name, Key DefaultKey, Action Down, Action? Up = null, bool IsStep = false, bool Ctrl = false);

/// The fixed keys of the bare test window. The app itself uses KeyBindings and KeyRouter.
sealed class BareKeys
{
    readonly Player _player;
    readonly HashSet<Key> _held = []; // keys whose Up action is still owed

    public readonly List<Command> All;
    /// Key -> command id.
    public readonly Dictionary<Key, string> Keys;

    public BareKeys(Player player, Action close)
    {
        _player = player;
        All =
        [
            Step("step.forward", "Next frame", Key.Right, 1),
            Step("step.back", "Previous frame", Key.Left, -1),
            new("play.toggle", "Play / pause", Key.Space, () => { if (player.IsPlaying) player.Pause(); else player.Play(); }),
            new("sound.mute", "Mute", Key.M, () => player.Muted = !player.Muted),
            new("sound.up", "Volume up", Key.Up, () => player.Volume += 0.05, Ctrl: true),
            new("sound.down", "Volume down", Key.Down, () => player.Volume -= 0.05, Ctrl: true),
            new("view.rotate", "Rotate 90° clockwise", Key.R, player.RotateCw),
            new("view.resetZoom", "Reset zoom", Key.D0, player.ResetZoom),
            new("view.resetPan", "Reset pan", Key.P, player.ResetPan),
            new("app.close", "Close", Key.Escape, close),
        ];
        Keys = All.ToDictionary(c => c.DefaultKey, c => c.Id);
    }

    Command Step(string id, string name, Key key, int direction) => new(id, name, key,
        () => _player.HoldStep(direction, _ctrl, _eventTime), () => _player.ReleaseStep(direction), IsStep: true);

    bool _ctrl;
    long _eventTime;

    /// Returns true if the key did something. Windows key repeat is ignored.
    public bool KeyDown(Key key, bool ctrl, bool isRepeat)
    {
        _eventTime = Stopwatch.GetTimestamp();
        _ctrl = ctrl;
        if (key is Key.LeftCtrl or Key.RightCtrl) { _player.SetScrub(true); return false; }
        if (Find(key) is not { } command || ctrl != command.Ctrl && !command.IsStep) return false;
        if (isRepeat) return true;
        command.Down();
        if (command.Up != null) _held.Add(key);
        return true;
    }

    public void KeyUp(Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl) _player.SetScrub(false);
        else if (_held.Remove(key)) Find(key)?.Up?.Invoke();
    }

    /// The window lost the keyboard, so no key-up messages will come.
    public void ReleaseAll()
    {
        foreach (Key key in _held.ToList()) KeyUp(key);
    }

    Command? Find(Key key) => Keys.TryGetValue(key, out string? id) ? All.Find(c => c.Id == id) : null;
}
