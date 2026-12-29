using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Settings window, key router, posted messages, timing.</summary>
internal static partial class Checks
{
    private static void Router()
    {
        using var settings = NewSettings("router");
        var keys = new KeyBindings(settings);
        var router = new KeyRouter(keys);
        const int next = 'D', previous = 'A', free = 'Z', ctrl = 0xA2, rightCtrl = 0xA3, esc = 0x1B, down = 0x28, enter = 0x0D, space = 0x20, up = 0x26;
        const KeyModifiers none = KeyModifiers.None, withCtrl = KeyModifiers.Ctrl;
        KeyRoute Down(int vk, KeyModifiers m = none, bool repeat = false, KeySituation s = default) => router.KeyDown(vk, m, repeat, s);
        var leave = default(KeyRoute);
        KeyRoute Step(KeyRouteKind kind, int direction, bool fast) => new(kind, null, direction, fast);
        KeyRoute RunIt(PlayerAction action) => new(KeyRouteKind.RunAction, action);

        Same("Space plays", Down(space), RunIt(PlayerAction.PlayPause));
        Same("S saves", Down('S'), RunIt(PlayerAction.SaveFrame));
        Same("holding S saves once", Down('S', repeat: true).Kind, KeyRouteKind.Ignore);
        Same("holding Up goes on", Down(up, none, true), RunIt(PlayerAction.VolumeUp));
        Same("Ctrl+O opens", Down('O', withCtrl), RunIt(PlayerAction.Open));
        Same("unbound: left alone", Down(free), leave);
        Same("Enter is fullscreen", Down(enter), RunIt(PlayerAction.Fullscreen));
        Same("Ctrl+S is not S: it saves a clip", Down('S', withCtrl), RunIt(PlayerAction.SaveClip));
        Same("Ctrl with a key that has no such shortcut: left alone", Down('M', withCtrl), leave);

        Same("step down", Down(next), Step(KeyRouteKind.StepDown, 1, false));
        Same("auto-repeat ignored", Down(next, repeat: true).Kind, KeyRouteKind.Ignore);
        Same("Ctrl while held: fast", Down(ctrl, withCtrl), Step(KeyRouteKind.StepSpeed, 1, true));
        Same("Ctrl auto-repeat: nothing", Down(ctrl, withCtrl, true), leave);
        Same("repeat with Ctrl ignored", Down(next, withCtrl, true).Kind, KeyRouteKind.Ignore);
        Same("Ctrl up while held: normal", router.KeyUp(ctrl, none), Step(KeyRouteKind.StepSpeed, 1, false));
        Same("step up", router.KeyUp(next, none), Step(KeyRouteKind.StepUp, 1, false));
        Same("second up: nothing", router.KeyUp(next, none), leave);
        Same("Ctrl first, then step", Down(previous, withCtrl), Step(KeyRouteKind.StepDown, -1, true));
        Same("the other Ctrl still down: stays fast", router.KeyUp(rightCtrl, withCtrl), leave);
        Same("other step key takes over", Down(next, withCtrl), Step(KeyRouteKind.StepDown, 1, true));
        Same("up of the old one: nothing", router.KeyUp(previous, withCtrl), leave);
        Check("still held", router.IsStepKeyHeld);
        Same("focus lost: released", router.ReleaseHeld(), Step(KeyRouteKind.StepUp, 1, true));
        Same("focus lost again: nothing", router.ReleaseHeld(), leave);
        Same("repeat after that does not restart", Down(next, repeat: true).Kind, KeyRouteKind.Ignore);
        Same("Ctrl alone: left alone", Down(ctrl, withCtrl), leave);

        var box = new KeySituation(JumpBoxOpen: true);
        foreach (int vk in new[] { space, next, 'S', esc, ctrl }) Same($"jump box gets {vk:X}", Down(vk, s: box), leave);
        var other = new KeySituation(OtherOwner: true, Fullscreen: true);
        foreach (int vk in new[] { space, next, 'S', esc }) Same($"menu, dialog or settings gets {vk:X}", Down(vk, s: other), leave);
        Down(next);
        Same("key up works in any situation", router.KeyUp(next, none).Kind, KeyRouteKind.StepUp);

        Same("Esc: drag first", Down(esc, s: new(DraggingTimeline: true, Fullscreen: true)).Kind, KeyRouteKind.CancelDrag);
        Same("Esc: then fullscreen", Down(esc, s: new(Fullscreen: true)).Kind, KeyRouteKind.LeaveFullscreen);
        Same("Esc held: once", Down(esc, repeat: true, s: new(Fullscreen: true)).Kind, KeyRouteKind.Ignore);
        Same("Esc: else nothing", Down(esc), leave);

        Dummy.Rebind(keys, PlayerAction.NextFrame, new KeyCombo(down));
        Same("rebound to Down: the player wins", Down(down), Step(KeyRouteKind.StepDown, 1, false));
        router.KeyUp(down, none);
        Same("fast scrub follows", Down(down, withCtrl), Step(KeyRouteKind.StepDown, 1, true));
        router.KeyUp(down, withCtrl);
        Same("the old key is free", Down(next), leave);
        Check("Handled", Step(KeyRouteKind.StepDown, 1, false).Handled && !leave.Handled && new KeyRoute(KeyRouteKind.Ignore).Handled);
    }

    /// <summary>Real window messages instead of made-up events: the whole way through WPF's input system.</summary>
    private static async Task Posted()
    {
        using var settings = NewSettings("posted");
        var keys = new KeyBindings(settings);
        var router = new KeyRouter(keys);
        var routes = new List<string>();
        var bar = Shots.Bar(_ => { });
        var home = new Border { Focusable = true };
        var window = Drive.Host(new DockPanel { Children = { home } }, 1000, 200);
        ((DockPanel)window.Content).Children.Insert(0, bar);
        DockPanel.SetDock(bar, Dock.Bottom);
        window.PreviewKeyDown += (_, e) =>
        {
            var route = router.KeyDown(e, new KeySituation(JumpBoxOpen: bar.Readout.IsJumpBoxOpen));
            e.Handled = route.Handled;
            if (route.Kind == KeyRouteKind.RunAction && route.Action == PlayerAction.JumpToPosition) bar.Readout.OpenJumpBox();
            routes.Add($"{route.Kind}{route.Action}{(route.Direction == 0 ? "" : $"{route.Direction}{(route.Fast ? " fast" : "")}")}");
        };
        window.PreviewKeyUp += (_, e) =>
        {
            var route = router.KeyUp(e);
            if (route.Kind != KeyRouteKind.LeaveToFocused) routes.Add($"{route.Kind}{route.Direction}");
        };
        window.UpdateLayout();
        bool active = window.Activate();
        home.Focus();
        await Task.Delay(100);
        Check("the window can have the focus", home.IsKeyboardFocused, $"activate {active}");

        async Task Press(int vk, bool up = false)
        {
            Drive.PostKey(window, vk, up);
            await Task.Delay(40);
            Drive.Pump();
        }
        await Press('D');
        Drive.HoldCtrl(true);
        await Press(0x11);
        Drive.HoldCtrl(false);
        await Press(0x11, up: true);
        await Press('D', up: true);
        SameList("step key and Ctrl through real key messages", routes, "StepDown1", "StepSpeed1 fast", "StepSpeed1", "StepUp1");
        routes.Clear();
        await Press('J');
        Check("J opens the jump box", bar.Readout.IsJumpBoxOpen);
        await Press('S');
        await Press(0x20);
        SameList("the box swallows everything", routes, "RunActionJumpToPosition", "LeaveToFocused", "LeaveToFocused");
        Same("the typed text replaced the selection", bar.Readout.JumpBox.Text, "s ");
        await Press(0x1B);
        Check("Esc closes it", !bar.Readout.IsJumpBoxOpen);

        // The mouse can only be driven with made-up events while the PC is locked: WPF ignores posted mouse messages.
        var drags = new List<string>();
        bar.Timeline.DragStarted += (_, _) => drags.Add("start");
        bar.Timeline.DragCompleted += (_, _) => drags.Add("done");
        void MouseEvent(RoutedEvent e) => bar.Timeline.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = e });
        home.Focus();
        MouseEvent(UIElement.MouseLeftButtonDownEvent);
        Check("mouse down: dragging, mouse captured, focus stays", bar.Timeline.IsDragging && bar.Timeline.IsMouseCaptured && home.IsKeyboardFocused);
        MouseEvent(UIElement.MouseLeftButtonUpEvent);
        Check("mouse up: done", !bar.Timeline.IsDragging && !bar.Timeline.IsMouseCaptured);
        MouseEvent(UIElement.MouseLeftButtonDownEvent);
        bar.Timeline.CancelDrag();
        Check("Esc lets the mouse go", !bar.Timeline.IsMouseCaptured);
        MouseEvent(UIElement.MouseLeftButtonDownEvent);
        bar.Timeline.ReleaseMouseCapture();
        SameList("losing the mouse ends the drag where it is", drags, "start", "done", "start", "start", "done");
        window.Close();
    }

    private static async Task Gallery()
    {
        var window = new GalleryWindow(Dummy.FreshFolder(_temp, "gallery")) { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        Drive.Pump();
        var side = Drive.Find<SideMenu>(window).Single();
        var bar = Drive.Find<ControlsBar>(window).Single();
        Check("opens with its dummy folder", await Drive.Until(() => side.FolderRows.Count == 41));
        Drive.Click(bar.PlayPauseButton);
        Check("the fake video plays", await Drive.Until(() => bar.Timeline.Value > 20) && bar.Readout.Label != "m00s00f000");
        Drive.Click(bar.PlayPauseButton);
        Drive.Click(bar.LikeButton);
        Check("like reaches the shelf", side.LikedRows.Count == 1 && bar.IsLiked);
        Drive.Click(bar.SaveFrameButton);
        Check("save notice", Drive.Find<NoticeView>(window).Single().Current is { Text: "Frame saved", Detail: var file } && file!.StartsWith("IMG_7_m00s"));
        window.Close();
    }

    private static async Task Cheapness()
    {
        var results = await Perf.Run(Path.Combine(_temp, "perf"), 5, null);
        Motion.Override = false;
        foreach (var r in results)
        {
            Check($"{r.Name}: updates really ran at 120/s", r.Updates is > 550 and < 700, r.Updates);
            Check($"{r.Name}: one update p95 under 0.5 ms", Perf.Percentile(r.UpdateMs, 0.95) < 0.5, Perf.Percentile(r.UpdateMs, 0.95));
            // Scrolling 120 times a second is only printed: nobody does that while stepping.
            if (!r.Name.Contains("scrolled")) Check($"{r.Name}: key handled within 2 ms, 95 of 100", Perf.Percentile(r.KeyMs, 0.95) < 2, Perf.Percentile(r.KeyMs, 0.95));
        }
        Same("no layout caused by updates", results[0].Layouts, 0);
        // Things that happen once. A step key pressed at that moment waits this long at most; the limits are far above
        // what was measured, to catch a change that makes one of them ten times slower.
        Same("one-off actions measured", Perf.OneOffs.Count, 15);
        foreach (var (name, ms) in Perf.OneOffs)
        {
            int limit = name.StartsWith("theme") || name.StartsWith("accent") || name.EndsWith("first time") ? 250 : 60;
            Check($"{name}: the interface thread is free again within {limit} ms", ms < limit, ms.ToString("0.0"));
        }
    }
}
