namespace FramePlayer.Core;

public enum KeyCommandKind { None, Action, FastScrubForward, FastScrubBack }

/// <summary>What a key press means. Action is set only when Kind is Action.</summary>
public readonly record struct KeyCommand(KeyCommandKind Kind, PlayerAction? Action = null);

public enum KeySetOutcome
{
    /// <summary>The draft has the key now.</summary>
    Ok,
    /// <summary>Only a modifier so far: keep waiting.</summary>
    Incomplete,
    /// <summary>This key can never be used for this action: show Message. Nothing changed.</summary>
    Refused,
}

/// <param name="Message">The line to show for Refused; otherwise null.</param>
public readonly record struct KeySetResult(KeySetOutcome Outcome, string? Message = null);

/// <summary>The saved keys, kept in the settings store; they never contain a clash. Use from the interface thread.</summary>
public sealed partial class KeyBindings(SettingsStore settings)
{
    /// <summary>Raised after the saved keys changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The action's key, or null when it has none.</summary>
    public KeyCombo? this[PlayerAction action] => Keys[action];

    /// <summary>Caps to draw for an action; empty when it has no key.</summary>
    public IReadOnlyList<string> Caps(PlayerAction action) => this[action] is KeyCombo key ? KeyNames.Caps(key) : [];

    /// <summary>Ctrl + the Next frame key, or null when that has no key.</summary>
    public KeyCombo? FastScrubForward => this[PlayerAction.NextFrame]?.WithCtrl;

    /// <summary>Ctrl + the Previous frame key, or null when that has no key.</summary>
    public KeyCombo? FastScrubBack => this[PlayerAction.PreviousFrame]?.WithCtrl;

    /// <summary>What a key press means right now.</summary>
    public KeyCommand Lookup(int vk, KeyModifiers modifiers)
    {
        var pressed = new KeyCombo(vk, modifiers);
        if (pressed == FastScrubForward) return new KeyCommand(KeyCommandKind.FastScrubForward);
        if (pressed == FastScrubBack) return new KeyCommand(KeyCommandKind.FastScrubBack);
        foreach (var (action, key) in Keys)
            if (key == pressed) return new KeyCommand(KeyCommandKind.Action, action);
        return default;
    }

    /// <summary>A draft of the saved keys for the Keyboard shortcuts section. Nothing changes until Save.</summary>
    public KeyDraft StartDraft() => new(Keys);

    /// <summary>The Save button: the draft's keys become the saved ones. False (and nothing changes) while the draft has a clash.</summary>
    public bool Save(KeyDraft draft)
    {
        if (draft.Save() is not { } keys) return false;
        Store(keys);
        return true;
    }

    private IReadOnlyDictionary<PlayerAction, KeyCombo?> Keys => settings.Current.Keys;

    private void Store(IReadOnlyDictionary<PlayerAction, KeyCombo?> keys)
    {
        if (keys.Count == Keys.Count && keys.All(k => Keys[k.Key] == k.Value)) return;
        settings.Update(s => s with { Keys = keys });
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// The keys while they are being edited in Settings → Keyboard shortcuts. Two actions may share a key here (both
/// lines turn red), but such a draft cannot be saved.
/// </summary>
public sealed class KeyDraft
{
    private readonly Dictionary<PlayerAction, KeyCombo?> _keys;
    private IReadOnlyDictionary<PlayerAction, KeyCombo?> _saved;

    /// <param name="saved">The saved keys the draft starts from (AppSettings.Keys).</param>
    public KeyDraft(IReadOnlyDictionary<PlayerAction, KeyCombo?> saved)
    {
        _saved = saved;
        _keys = PlayerActions.All.ToDictionary(a => a.Action, a => saved.TryGetValue(a.Action, out var key) ? key : null);
    }

    /// <summary>The action's key in the draft, or null when it has none.</summary>
    public KeyCombo? this[PlayerAction action] => _keys[action];

    /// <summary>Caps to draw for an action; empty when it has no key.</summary>
    public IReadOnlyList<string> Caps(PlayerAction action) => this[action] is KeyCombo key ? KeyNames.Caps(key) : [];

    /// <summary>For the fixed 3× scrub line: Ctrl + the draft's Next frame key, or null.</summary>
    public KeyCombo? FastScrubForward => this[PlayerAction.NextFrame]?.WithCtrl;

    /// <summary>For the fixed 3× scrub line: Ctrl + the draft's Previous frame key, or null.</summary>
    public KeyCombo? FastScrubBack => this[PlayerAction.PreviousFrame]?.WithCtrl;

    /// <summary>The original key, for the grey "Default: A"; null when the action starts without one.</summary>
    public static KeyCombo? Default(PlayerAction action) => PlayerActions.Info(action).DefaultKey;

    /// <summary>
    /// Gives the action this key, also when another action has it (see Clashes). Refused only for keys that can never
    /// be used: Windows' own, Esc, Tab, and Ctrl in a step key.
    /// </summary>
    public KeySetResult Set(PlayerAction action, KeyCombo combo)
    {
        if (Vk.IsModifier(combo.Vk)) return new(KeySetOutcome.Incomplete);
        if (KeyRules.Refusal(action, combo) is string refusal) return new(KeySetOutcome.Refused, refusal);
        _keys[action] = combo;
        return new(KeySetOutcome.Ok);
    }

    /// <summary>Leaves the action without a key.</summary>
    public void Clear(PlayerAction action) => _keys[action] = null;

    /// <summary>The round reset button of a line: back to the original key.</summary>
    public void Reset(PlayerAction action) => _keys[action] = Default(action);

    /// <summary>"Reset all": every action back to its original key.</summary>
    public void ResetAll()
    {
        foreach (var info in PlayerActions.All) _keys[info.Action] = info.DefaultKey;
    }

    /// <summary>Whether the action's key differs from its original: show "Default: …" and the reset button.</summary>
    public bool IsChanged(PlayerAction action) => _keys[action] != Default(action);

    /// <summary>Whether any key differs from its original: enables "Reset all".</summary>
    public bool AnyChanged => PlayerActions.All.Any(a => IsChanged(a.Action));

    /// <summary>Whether the draft differs from the saved keys: enables Save, and asks Save / Discard on leaving.</summary>
    public bool HasUnsavedChanges => _keys.Any(k => (_saved.TryGetValue(k.Key, out var saved) ? saved : null) != k.Value);

    /// <summary>
    /// The actions whose lines are red: each shares its key with another action. An action on Ctrl + a step key
    /// clashes with that step action, because that combination is the automatic 3× scrub.
    /// </summary>
    public IReadOnlySet<PlayerAction> Clashes() => KeyRules.Clashes(_keys);

    /// <summary>False while any clash exists.</summary>
    public bool CanSave => KeyRules.Clashes(_keys).Count == 0;

    /// <summary>
    /// The new keys to store (KeyBindings.Save does that), or null while any clash exists. From then on they are what
    /// HasUnsavedChanges compares with.
    /// </summary>
    public IReadOnlyDictionary<PlayerAction, KeyCombo?>? Save() => CanSave ? _saved = new Dictionary<PlayerAction, KeyCombo?>(_keys) : null;
}
