namespace FramePlayer.Core;

/// <summary>The key rules, as plain functions over "action → key or none".</summary>
internal static class KeyRules
{
    public const string StepWithCtrl = "Step keys cannot include Ctrl. Ctrl with a step key is the 3× scrub.";
    public const string Reserved = "This key is reserved.";
    public const string WindowsOwned = "Windows uses this key.";

    public static readonly PlayerAction[] StepActions = [PlayerAction.NextFrame, PlayerAction.PreviousFrame];

    public static Dictionary<PlayerAction, KeyCombo?> Defaults() =>
        PlayerActions.All.ToDictionary(a => a.Action, a => a.DefaultKey);

    /// <summary>Why this action can never have this key, or null when it can.</summary>
    public static string? Refusal(PlayerAction action, KeyCombo combo)
    {
        if (UsedByWindows(combo)) return WindowsOwned;
        if (StepActions.Contains(action) && combo.HasCtrl) return StepWithCtrl;
        return IsReserved(combo) ? Reserved : null;
    }

    /// <summary>
    /// The actions that share a key with another one. The automatic 3× scrub counts: an action on Ctrl + a step key
    /// clashes with that step action.
    /// </summary>
    public static HashSet<PlayerAction> Clashes(IReadOnlyDictionary<PlayerAction, KeyCombo?> keys)
    {
        var uses = new List<(KeyCombo Key, PlayerAction Action)>();
        foreach (var (action, combo) in keys)
        {
            if (combo is not KeyCombo key) continue;
            uses.Add((key, action));
            if (StepActions.Contains(action)) uses.Add((key.WithCtrl, action));
        }
        return uses.GroupBy(u => u.Key).Where(g => g.Select(u => u.Action).Distinct().Count() > 1)
            .SelectMany(g => g.Select(u => u.Action)).ToHashSet();
    }

    /// <summary>
    /// Makes a complete, clash-free set from whatever was stored. Actions that are not in the file, or whose stored
    /// key is not allowed, get their default; where two want the same key, the user's stored one wins over a default.
    /// </summary>
    public static Dictionary<PlayerAction, KeyCombo?> Complete(IReadOnlyDictionary<PlayerAction, KeyCombo?> stored)
    {
        var keys = PlayerActions.All.ToDictionary(a => a.Action, _ => (KeyCombo?)null);
        var needDefault = new List<PlayerAction>();
        // Step keys first: what other actions may use depends on them.
        foreach (var action in StepActions.Concat(keys.Keys.Except(StepActions)).ToList())
        {
            if (!stored.TryGetValue(action, out var combo)) needDefault.Add(action);
            else if (combo is KeyCombo key && !Place(action, key)) needDefault.Add(action);
        }
        foreach (var action in needDefault)
            if (PlayerActions.Info(action).DefaultKey is KeyCombo key) Place(action, key);
        return keys;

        bool Place(PlayerAction action, KeyCombo key)
        {
            if (Vk.IsModifier(key.Vk) || Refusal(action, key) != null) return false;
            keys[action] = key;
            if (!Clashes(keys).Contains(action)) return true;
            keys[action] = null;
            return false;
        }
    }

    private static bool UsedByWindows(KeyCombo combo)
    {
        if (combo.Modifiers.HasFlag(KeyModifiers.Win) || Vk.IsWin(combo.Vk)) return true;
        if (combo.Modifiers.HasFlag(KeyModifiers.Alt)) return combo.Vk is Vk.F4 or Vk.Tab or Vk.Space or Vk.Esc;
        return combo.HasCtrl && combo.Vk == Vk.Esc; // Start menu, Task Manager
    }

    /// <summary>Esc always leaves fullscreen; Tab, the Menu key and Shift+F10 belong to moving around the window.</summary>
    private static bool IsReserved(KeyCombo combo)
    {
        if (Vk.IsNoKey(combo.Vk) || combo.Vk == Vk.Esc) return true;
        bool plainOrShift = combo.Modifiers is KeyModifiers.None or KeyModifiers.Shift;
        return (plainOrShift && combo.Vk is (Vk.Tab or Vk.Menu))
            || combo == new KeyCombo(Vk.F10, KeyModifiers.Shift);
    }
}
