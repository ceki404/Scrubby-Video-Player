namespace FramePlayer.Core;

/// <summary>The four reset keys: E, Q, W and \ by default.</summary>
public enum ResetKind { Zoom, Pan, PanAndZoom, All }

[Flags]
public enum ViewParts { None = 0, Zoom = 1, Pan = 2, Rotation = 4 }

/// <summary>
/// Zoom, pan and the user's rotation: the same four numbers as the engine's View. Scale 0 = the whole picture fits,
/// pan 0 = centred, rotation in degrees (0, 90, 180, 270).
/// </summary>
public readonly record struct ViewState(double Scale, double PanX, double PanY, int Rotation);

/// <summary>The view to show after a reset key. Restored = the earlier view came back; false = an ordinary reset.</summary>
public readonly record struct ResetAnswer(ViewState View, bool Restored);

/// <summary>
/// Smart reset (Settings → Playback): a reset key pressed a second time brings back the view from before the first
/// press, if what the key resets was not changed in between. One per window; use from the interface thread.
///
/// The rules:
/// - Each key remembers the view its reset took away. A press that changes nothing remembers nothing.
/// - A change of the zoom forgets what Zoom, Pan, PanAndZoom and All remember (the pan is measured at that zoom).
/// - A change of the pan forgets what Pan, PanAndZoom and All remember; Zoom still brings the zoom back, but no
///   longer the spot that was looked at.
/// - A rotation forgets only what All remembers; the others turn the remembered spot along.
/// - Changes made by another reset key count like the user's own. A key's own reset and restore do not count for it.
/// - After a restore the key has nothing remembered: the next press is an ordinary reset again.
/// </summary>
public sealed class SmartReset
{
    private readonly ViewState?[] _before = new ViewState?[4];
    private bool _spot; // what Zoom remembers still includes the pan
    private bool _enabled;

    /// <summary>The setting. While false every press is an ordinary reset and nothing is remembered.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (value != _enabled) Forget();
            _enabled = value;
        }
    }

    /// <summary>A reset key was pressed while the view is "now". Show the returned view.</summary>
    public ResetAnswer Press(ResetKind key, ViewState now)
    {
        ViewState reset = Plain(key, now), next = reset;
        bool restored = false;
        if (!Enabled) return new(reset, false);

        if (_before[(int)key] is { } before)
        {
            next = Restore(key, before, now);
            restored = true;
            _before[(int)key] = null;
        }
        else if (reset != now)
        {
            _before[(int)key] = now;
            if (key == ResetKind.Zoom) _spot = true;
        }
        Touch(Difference(now, next), key);
        return new(next, restored);
    }

    /// <summary>Whether this key's next press brings an earlier view back (its button stays usable at the reset value).</summary>
    public bool Remembers(ResetKind key) => _before[(int)key] != null;

    /// <summary>The user zoomed, panned or rotated. A wheel zoom is Zoom, a drag is Pan, the Rotate key is Rotation.</summary>
    public void UserChanged(ViewParts parts) => Touch(parts, null);

    /// <summary>Another video was opened (or pan and zoom were switched off): nothing is remembered any more.</summary>
    public void Forget() => Array.Clear(_before);

    /// <summary>The ordinary reset of each key, as the engine does it: resetting the zoom also centres the picture.</summary>
    public static ViewState Plain(ResetKind key, ViewState now) => key switch
    {
        ResetKind.Pan => now with { PanX = 0, PanY = 0 },
        ResetKind.All => default,
        _ => now with { Scale = 0, PanX = 0, PanY = 0 },
    };

    private ViewState Restore(ResetKind key, ViewState before, ViewState now)
    {
        if (key == ResetKind.All) return before;
        // The remembered spot turns with every 90° the picture was rotated since (as the engine's RotateCw does).
        double x = before.PanX, y = before.PanY;
        for (int turns = ((now.Rotation - before.Rotation) / 90 % 4 + 4) % 4; turns > 0; turns--) (x, y) = (-y, x);
        return key switch
        {
            ResetKind.Pan => now with { PanX = x, PanY = y },
            ResetKind.Zoom when !_spot => now with { Scale = before.Scale },
            _ => now with { Scale = before.Scale, PanX = x, PanY = y },
        };
    }

    private static ViewParts Difference(ViewState a, ViewState b) =>
        (a.Scale != b.Scale ? ViewParts.Zoom : 0)
        | (a.PanX != b.PanX || a.PanY != b.PanY ? ViewParts.Pan : 0)
        | (a.Rotation != b.Rotation ? ViewParts.Rotation : 0);

    /// <param name="by">The key whose own press made the change; what it remembers is left alone.</param>
    private void Touch(ViewParts parts, ResetKind? by)
    {
        bool zoom = parts.HasFlag(ViewParts.Zoom), pan = parts.HasFlag(ViewParts.Pan), rotation = parts.HasFlag(ViewParts.Rotation);
        if (zoom) Drop(ResetKind.Zoom);
        if (zoom || pan)
        {
            Drop(ResetKind.Pan);
            Drop(ResetKind.PanAndZoom);
            if (by != ResetKind.Zoom) _spot = false;
        }
        if (zoom || pan || rotation) Drop(ResetKind.All);

        void Drop(ResetKind key)
        {
            if (key != by) _before[(int)key] = null;
        }
    }
}
