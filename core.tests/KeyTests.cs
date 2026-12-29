using static FramePlayer.Core.Tests.T;
using A = FramePlayer.Core.PlayerAction;
using M = FramePlayer.Core.KeyModifiers;

namespace FramePlayer.Core.Tests;

internal static class KeyTests
{
    private const int Tab = 9, Enter = 13, Esc = 27, Space = 32, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
        Win = 0x5B, Menu = 0x5D, F4 = 0x73, F10 = 0x79;

    public static void Run()
    {
        int number = 0;
        void With(string name, Action<KeyBindings, KeyDraft> body) => Test("keys: " + name, () =>
        {
            using var store = new SettingsStore(Path.Combine(Tmp, $"keys{++number}"), new DefaultFolders(@"C:\x", @"C:\x\HDR", @"C:\v"));
            var keys = new KeyBindings(store);
            body(keys, keys.StartDraft());
        });
        void Refused(KeyDraft d, A action, KeyCombo combo, string message)
        {
            var before = d[action];
            Equal(new KeySetResult(KeySetOutcome.Refused, message), d.Set(action, combo), $"{action} {combo}");
            Equal(before, d[action], "nothing changed");
        }
        KeyCommand Act(A action) => new(KeyCommandKind.Action, action);

        With("table equals SPEC V12", (k, _) => Same(
        [
            "Playback/Play or pause/Space", "Playback/Skip back/Left", "Playback/Skip forward/Right", "Playback/Previous video/Page Up",
            "Playback/Next video/Page Down", "Playback/Repeat/",
            "Frames/Previous frame/A", "Frames/Next frame/D", "Frames/Jump to position/J",
            "Sound and subtitles/Volume up/Up", "Sound and subtitles/Volume down/Down", "Sound and subtitles/Mute/M",
            "Sound and subtitles/Subtitles on or off/C", "Sound and subtitles/Subtitles earlier/O", "Sound and subtitles/Subtitles later/P",
            "View/Reset pan and zoom/W", "View/Reset pan/Q", "View/Reset zoom/E", "View/Rotate/R",
            @"View/Reset whole view/\", "View/Fullscreen/Enter", "View/Controls in fullscreen/H", "View/Side menu/B",
            "Saving and clips/Save frame/S", "Saving and clips/Like/L", "Saving and clips/Loop range start/[", "Saving and clips/Loop range end/]",
            "Saving and clips/Loop range on or off/", "Saving and clips/Save clip/Ctrl+S",
            "App/Open video/Ctrl+O", "App/Settings/Ctrl+,",
        ], PlayerActions.All.Select(a => $"{a.Group}/{a.Name}/{k[a.Action]}")));
        With("every action is listed once, in the order of the groups; the defaults have no clash", (k, d) =>
        {
            Same(Enum.GetValues<A>().Order(), PlayerActions.All.Select(a => a.Action).Order());
            Same(PlayerActions.Groups, PlayerActions.All.Select(a => a.Group).Distinct());
            Equal((0, true, false, false), (d.Clashes().Count, d.CanSave, d.AnyChanged, d.HasUnsavedChanges));
            Same([A.Repeat, A.LoopRange], PlayerActions.All.Where(a => a.DefaultKey is null).Select(a => a.Action));
        });
        With("every default key finds its action", (k, _) =>
        {
            foreach (var a in PlayerActions.All)
                if (a.DefaultKey is KeyCombo key) Equal(Act(a.Action), k.Lookup(key.Vk, key.Modifiers));
            Equal(Act(A.ResetAll), k.Lookup(0xDC, M.None));
            Equal(Act(A.LoopStart), k.Lookup(0xDB, M.None));
            Equal(Act(A.LoopEnd), k.Lookup(0xDD, M.None));
            Equal(default, k.Lookup('X', M.None));
            Equal(default, k.Lookup('S', M.Shift));
            Equal(default, k.Lookup('D', M.Ctrl | M.Shift));
        });
        With("3× scrub is Ctrl + the step keys and follows them", (k, d) =>
        {
            Equal(KeyCommandKind.FastScrubForward, k.Lookup('D', M.Ctrl).Kind);
            Equal(KeyCommandKind.FastScrubBack, k.Lookup('A', M.Ctrl).Kind);
            d.Set(A.NextFrame, new('N'));
            d.Set(A.PreviousFrame, new('A', M.Shift));
            Equal((new KeyCombo('N', M.Ctrl), new KeyCombo('A', M.Ctrl | M.Shift)), (d.FastScrubForward!.Value, d.FastScrubBack!.Value));
            Equal(KeyCommandKind.FastScrubForward, k.Lookup('D', M.Ctrl).Kind, "not before Save");
            True(k.Save(d), "saved");
            Equal(KeyCommandKind.FastScrubForward, k.Lookup('N', M.Ctrl).Kind);
            Equal(Act(A.NextFrame), k.Lookup('N', M.None));
            Equal(default, k.Lookup('D', M.Ctrl));
            Equal(KeyCommandKind.FastScrubBack, k.Lookup('A', M.Ctrl | M.Shift).Kind);
            d.Clear(A.NextFrame);
            k.Save(d);
            Equal((null, null), (k.FastScrubForward, d.FastScrubForward));
            Equal(default, k.Lookup('N', M.Ctrl));
        });
        With("draft: set, clear, reset one, reset all", (k, d) =>
        {
            Equal(new KeySetResult(KeySetOutcome.Ok), d.Set(A.Rotate, new('T')));
            d.Clear(A.Mute);
            d.Set(A.Repeat, new('Y'));
            Equal((new KeyCombo('T'), null, new KeyCombo('Y')), (d[A.Rotate], d[A.Mute], d[A.Repeat]));
            Same(["T"], d.Caps(A.Rotate));
            Same([], d.Caps(A.Mute));
            Equal((true, true, true, false), (d.IsChanged(A.Rotate), d.IsChanged(A.Mute), d.IsChanged(A.Repeat), d.IsChanged(A.Like)));
            Equal((new KeyCombo('R'), null), (KeyDraft.Default(A.Rotate), KeyDraft.Default(A.Repeat)));
            Equal((true, true), (d.AnyChanged, d.HasUnsavedChanges));
            d.Reset(A.Rotate);
            Equal((new KeyCombo('R'), false), (d[A.Rotate], d.IsChanged(A.Rotate)));
            d.Reset(A.Repeat);
            Equal(null, d[A.Repeat], "back to no key");
            d.ResetAll();
            Equal((new KeyCombo('M'), false, false), (d[A.Mute], d.AnyChanged, d.HasUnsavedChanges));
        });
        With("draft: nothing is saved until Save; one event per real save", (k, d) =>
        {
            int events = 0;
            k.Changed += (_, _) => events++;
            True(k.Save(d), "an untouched draft can be saved");
            Equal(0, events);
            d.Set(A.Rotate, new('T'));
            d.Clear(A.Like);
            Equal((new KeyCombo('R'), new KeyCombo('L'), 0), (k[A.Rotate], k[A.Like], events));
            True(k.Save(d), "saved");
            Equal((new KeyCombo('T'), null, 1, false), (k[A.Rotate], k[A.Like], events, d.HasUnsavedChanges));
            Equal(Act(A.Rotate), k.Lookup('T', M.None));
            Equal(default, k.Lookup('R', M.None));
            True(k.StartDraft().IsChanged(A.Rotate), "a new draft starts from the saved keys");
            d.ResetAll();
            Equal((true, true), (d.HasUnsavedChanges, k.Save(d)));
            Equal((new KeyCombo('R'), 2), (k[A.Rotate], events));
        });
        With("draft: a clash is allowed, shown on both lines, and cannot be saved", (k, d) =>
        {
            Equal(KeySetOutcome.Ok, d.Set(A.Rotate, new('S')).Outcome);
            Equal((new KeyCombo('S'), new KeyCombo('S')), (d[A.Rotate], d[A.SaveFrame]));
            Same([A.Rotate, A.SaveFrame], d.Clashes().Order());
            Equal((false, null, false), (d.CanSave, d.Save(), k.Save(d)));
            Equal(new KeyCombo('R'), k[A.Rotate], "saved keys untouched");
            d.Set(A.Mute, new('S'));
            Same([A.Mute, A.Rotate, A.SaveFrame], d.Clashes().Order());
            d.Clear(A.SaveFrame);
            d.Reset(A.Mute);
            Equal((0, true), (d.Clashes().Count, d.CanSave));
            True(k.Save(d), "saved once the clash is gone");
            Equal((new KeyCombo('S'), null), (k[A.Rotate], k[A.SaveFrame]));
        });
        With("draft: two actions without a key do not clash", (k, d) =>
        {
            d.Clear(A.Mute);
            d.Clear(A.Like);
            Equal((0, true), (d.Clashes().Count, d.CanSave));
        });
        With("draft: Ctrl + a step key clashes with that step action", (k, d) =>
        {
            d.Set(A.Rotate, new('D', M.Ctrl));
            Same([A.NextFrame, A.Rotate], d.Clashes().Order());
            Equal(false, d.CanSave);
            d.Set(A.NextFrame, new('N'));
            Equal((0, true), (d.Clashes().Count, d.CanSave));

            d.Set(A.PreviousFrame, new('O')); // O is Subtitle delay earlier, Ctrl+O is Open
            Same([A.PreviousFrame, A.Open, A.SubtitlesEarlier], d.Clashes().Order());
            d.Clear(A.SubtitlesEarlier);
            Same([A.PreviousFrame, A.Open], d.Clashes().Order());
            d.Reset(A.PreviousFrame);
            Equal(0, d.Clashes().Count);

            d.Set(A.NextFrame, new('A')); // both step keys the same: also their 3× scrub
            Same([A.NextFrame, A.PreviousFrame], d.Clashes().Order());
        });
        With("step keys can't include Ctrl", (k, d) =>
        {
            const string message = "Step keys cannot include Ctrl. Ctrl with a step key is the 3× scrub.";
            Refused(d, A.NextFrame, new('D', M.Ctrl), message);
            Refused(d, A.PreviousFrame, new('D', M.Ctrl | M.Shift), message);
            Refused(d, A.NextFrame, new(Right, M.Ctrl), message);
            Equal(KeySetOutcome.Ok, d.Set(A.NextFrame, new(Right, M.Shift)).Outcome);
        });
        With("reserved keys; Enter is an ordinary key now", (k, d) =>
        {
            foreach (var combo in new KeyCombo[] { new(Esc), new(Esc, M.Shift), new(Tab), new(Tab, M.Shift), new(Menu), new(F10, M.Shift), new(0), new(255) })
            {
                Refused(d, A.Rotate, combo, "This key is reserved.");
                Refused(d, A.NextFrame, combo, "This key is reserved.");
            }
            foreach (var combo in new KeyCombo[] { new(F10), new(Enter, M.Ctrl), new(Enter, M.Shift), new(Enter) })
                Equal(KeySetOutcome.Ok, d.Set(A.Rotate, combo).Outcome, combo.ToString());
            Same([A.Rotate, A.Fullscreen], d.Clashes().Order());
        });
        With("keys Windows owns", (k, d) =>
        {
            foreach (var combo in new KeyCombo[] { new('E', M.Win), new(Win), new(F4, M.Alt), new(Tab, M.Alt), new(Tab, M.Alt | M.Shift), new(Space, M.Alt), new(Esc, M.Ctrl) })
                Refused(d, A.Rotate, combo, "Windows uses this key.");
            Equal(KeySetOutcome.Ok, d.Set(A.Rotate, new(F4)).Outcome);
        });
        With("a modifier alone keeps waiting", (k, d) =>
        {
            foreach (int vk in new[] { 0x10, 0x11, 0x12, 0xA2 }) Equal(new KeySetResult(KeySetOutcome.Incomplete), d.Set(A.Rotate, new(vk)));
            Equal(new KeyCombo('R'), d[A.Rotate]);
            Same(["Ctrl", "Shift"], KeyNames.ModifierCaps(M.Shift | M.Ctrl));
        });
        Test("keys: cap names", () =>
        {
            Same(["Space", "Left", "Right", "Up", "Down", "Page Up", "Page Down", "Num 5", "Num +", "F1", "F24", "7", "K", "Delete", "Enter"],
                new[] { Space, Left, Right, Up, Down, 0x21, 0x22, 0x65, 0x6B, 0x70, 0x87, '7', 'K', 0x2E, Enter }.Select(KeyNames.Name));
            Same(["Ctrl", "Alt", "Shift", "O"], KeyNames.Caps(new('O', M.Ctrl | M.Shift | M.Alt)));
            Equal(",", KeyNames.Name(0xBC));
            Equal(".", KeyNames.Name(0xBE));
            Same(["[", @"\", "]"], new[] { 0xDB, 0xDC, 0xDD }.Select(KeyNames.Name)); // on a US keyboard
            Equal("Key 255", KeyNames.Name(255));
        });
    }
}
