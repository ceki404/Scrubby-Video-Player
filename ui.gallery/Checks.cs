using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>--test. Each part prints its failures; the exit code is 0 only when everything passed.</summary>
internal static partial class Checks
{
    /// <summary>The icons of DESIGN.md section 8, in its order.</summary>
    public static readonly string[] IconNames =
        ["play", "pause", "previous", "next", "stop", "repeat", "repeat-one", "loop-range", "save-clip", "speaker-high", "speaker-low", "speaker-muted", "camera", "heart",
         "rotate", "reset-pan", "reset-zoom", "fullscreen", "fullscreen-exit", "more", "side-menu", "settings", "open", "folder", "folder-open", "flag", "marker", "search",
         "clear", "close", "chevron-right", "chevron-left", "chevron-down", "chevron-up", "check", "external", "info", "error", "check-circle", "warning", "reset", "plus",
         "minus", "lock", "subtitles", "film", "home", "work", "pc", "eye", "music", "game", "star", "travel", "tile-playback", "tile-appearance", "tile-performance", "tile-saving", "tile-keys", "tile-about"];

    private static int _passed, _failed;
    private static string _temp = "";
    private static string? _only; // --only TEXT: just the parts with this in their name

    public static async Task<int> Run(string temp, string? only = null)
    {
        _only = only;
        _temp = Dummy.FreshFolder(temp);
        Motion.Override = false; // parts that check motion switch it on
        var clock = Stopwatch.StartNew();
        await Part("Tokens, icons, metrics", () => Do(TokensMatchDesign));
        await Part("Themes and accents", () => Do(Themes));
        await Part("Fonts and type", () => Do(Fonts));
        await Part("Contrast of text", () => Do(TextContrast));
        await Part("Windows contrast theme", () => Do(ContrastTheme));
        await Part("No WPF animation", () => Do(NoAnimation));
        await Part("Motion", MotionRules);
        await Part("Buttons and tooltips", Buttons);
        await BarChecks(); // ChecksBar.cs: the controls bar and everything on it, and the notices
        await Part("Top bar and pane messages", () => Do(TopBarRules));
        await Part("Side menu: folder list", FolderList);
        await Part("Side menu: liked shelf", Liked);
        await Part("Side menu: layout and keys", SideLayout);
        await SettingsChecks();
        await MouseChecks(); // ChecksMouse.cs
        await SizeChecks(); // ChecksSizes.cs
        await WorkspaceChecks(); // ChecksWorkspaces.cs
        await SideChecks();
        await Part("Key router", () => Do(Router));
        await Part("Posted mouse and key messages", Posted);
        await Part("Base: block and rows", BlockAndRows);
        await Part("Base: switch, tick box, buttons", SwitchesAndButtons);
        await Part("Base: text field and search field", FieldRules);
        await Part("Base: drop-down", DropDownRules);
        await Part("Base: slider with safe zone", () => Do(SliderRules));
        await Part("Base: tabs", TabRules);
        await Part("Base: menu", MenuRules);
        await Part("Base: link, tile, flag, accent picker, prose", SmallRules);
        await Part("Gallery pages", PagesRules);
        await Part("No text or icon without a colour", NoForgottenColour);
        await Part("Gallery window", Gallery);
        await Part("Cheapness", Cheapness);
        Console.WriteLine($"\n{_passed} passed, {_failed} failed, {clock.Elapsed.TotalSeconds:0} s");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task Part(string name, Func<Task> run)
    {
        if (_only != null && !name.Contains(_only, StringComparison.OrdinalIgnoreCase)) return;
        if (Environment.GetEnvironmentVariable("GALLERY_PARTS") is { Length: > 0 } only && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return; // to run a few parts while working on them
        int passed = _passed, failed = _failed;
        try { await run(); }
        catch (Exception e) { Check(name + " ran to the end", false, e.ToString()); }
        Console.WriteLine($"{(_failed == failed ? "ok  " : "FAIL")} {name}: {_passed - passed} passed{(_failed == failed ? "" : $", {_failed - failed} failed")}");
    }

    private static Task Do(Action run)
    {
        run();
        return Task.CompletedTask;
    }

    private static void Check(string what, bool ok, object? detail = null)
    {
        if (ok) { _passed++; return; }
        _failed++;
        Console.WriteLine($"  FAILED: {what}{(detail is null ? "" : $" [{detail}]")}");
    }

    private static void Same<T>(string what, T actual, T expected) => Check(what, EqualityComparer<T>.Default.Equals(actual, expected), $"got '{actual}', expected '{expected}'");
    private static void SameList(string what, IEnumerable<string> actual, params string[] expected) => Same(what, string.Join(" | ", actual), string.Join(" | ", expected));

    private static async Task MotionRules()
    {
        var box = new Border { Opacity = 0 };
        var window = Drive.Host(box, 100, 100);
        Motion.To(box, UIElement.OpacityProperty, 1.0, 100);
        Check("animations off: at the end at once", box.Opacity == 1 && Motion.RunningCount == 0);
        Motion.Override = true;
        bool done = false;
        Motion.To(box, UIElement.OpacityProperty, 0.0, 1000, done: () => done = true);
        await Task.Delay(60);
        Check("animations on: running", Motion.RunningCount == 1 && box.Opacity is > 0 and < 1, box.Opacity);
        Motion.StepKeyHeld = true;
        Check("step key held: jumps to the end", box.Opacity == 0 && done && Motion.RunningCount == 0);
        Motion.To(box, UIElement.OpacityProperty, 1.0, 400);
        Check("step key held: none starts", box.Opacity == 1 && Motion.RunningCount == 0);
        Motion.StepKeyHeld = false;
        Motion.To(box, UIElement.OpacityProperty, 0.0, 80);
        Check("a finished animation leaves the end value", await Drive.Until(() => Motion.RunningCount == 0, 3000) && box.Opacity == 0, box.Opacity);
        Motion.Override = false;
        window.Close();
    }

    // ---- Buttons ----

    private static async Task Buttons()
    {
        var icon = new IconButton { Label = "Save Frame", Action = PlayerAction.SaveFrame, Icon = "camera" };
        var text = new KitButton { Content = "Open…" };
        var small = new KitButton { Content = "Undo", Style = Theme.Style("button-small") };
        int clicks = 0;
        icon.Click += (_, _) => clicks++;
        var panel = new StackPanel { Children = { icon, text, small }, HorizontalAlignment = HorizontalAlignment.Left };
        var window = Drive.Host(panel, 300, 200);
        Same("icon button size", icon.RenderSize, new Size(Metrics.IconButton, Metrics.IconButton));
        Same("text button height: control-h", text.ActualHeight, Metrics.ControlH);
        var label = Drive.Find<TextBlock>(text).First();
        Same("text button: 16 either side of its text", text.ActualWidth, label.ActualWidth + 2 * Metrics.Space4);
        Same("text button: body-strong", (label.FontSize, label.FontWeight), (15.0, FontWeights.Medium));
        Same("small button height", small.ActualHeight, Metrics.SmallButtonHeight);
        Check("Enter presses a focused button", Drive.Key(icon, System.Windows.Input.Key.Enter) && clicks == 1, clicks);
        Same("accessible name", System.Windows.Automation.AutomationProperties.GetName(icon), "Save Frame");
        window.Activate();
        text.Focus();
        icon.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Check("a mouse press does not take the focus", !icon.IsKeyboardFocused && icon.Focusable);
        icon.ReleaseMouseCapture();

        using var settings = NewSettings("tips");
        var keys = new KeyBindings(settings);
        Tip.Keys = keys;
        SameList("tooltip shows the key", TipTexts(icon), "Save Frame", "S");
        Dummy.Rebind(keys, PlayerAction.SaveFrame, new KeyCombo('X', KeyModifiers.Ctrl));
        SameList("tooltip follows rebinding", TipTexts(icon), "Save Frame", "Ctrl", "X");
        Dummy.Rebind(keys, PlayerAction.SaveFrame, null);
        SameList("no cap without a key", TipTexts(icon), "Save Frame");
        Same("tooltip delay", ToolTipService.GetInitialShowDelay(icon), 600);
        Same("tooltip follow-up", ToolTipService.GetBetweenShowDelay(icon), 300);
        Check("tooltip on disabled buttons", ToolTipService.GetShowOnDisabled(icon));

        var tip = (ToolTip)icon.ToolTip;
        Tip.Show(icon);
        Drive.Pump();
        Check("tooltip opens", tip.IsOpen);
        Tip.CloseOpen();
        Check("tooltip closes at once", !tip.IsOpen);
        // The ring lands on a control: its tooltip comes too (DESIGN.md 2.16), after the same delay.
        Drive.PostKey(window, 0x10); // any key: the keyboard was used last
        await Task.Delay(400);
        var clock = Stopwatch.StartNew();
        icon.Focus();
        Check("focus by keyboard: not at once", !tip.IsOpen);
        Check("focus by keyboard: the tooltip opens", await Drive.Until(() => tip.IsOpen, 3000));
        Check("after about 600 ms", clock.ElapsedMilliseconds is >= 550 and < 1500, clock.ElapsedMilliseconds);
        text.Focus();
        Check("focus gone: the tooltip too", !tip.IsOpen);
        icon.Focus();
        Check("back within 300 ms: it opens without the wait", await Drive.Until(() => tip.IsOpen, 200));
        Drive.Key(icon, System.Windows.Input.Key.F6);
        Check("any key closes it", !tip.IsOpen);
        text.Focus();
        await Task.Delay(400);
        icon.Focus();
        Tip.CloseOpen(); // what a key does before the 600 ms are over
        await Task.Delay(900);
        Check("a key before it shows: it stays away", !tip.IsOpen);
        text.Focus();
        await Task.Delay(400);
        Motion.StepKeyHeld = true;
        icon.Focus();
        await Task.Delay(900);
        Check("no tooltip opens while a step key is held", !tip.IsOpen);
        Motion.StepKeyHeld = false;
        text.Focus();
        var place = Tip.Place(icon, new Size(200, 60), new Size(32, 32));
        double scale = VisualTreeHelper.GetDpi(icon).DpiScaleX;
        Same("tooltip 6 above", place[0].Point.Y + 60 - Metrics.ShadowRoom.Bottom * scale, -6 * scale);
        Same("tooltip centred", place[0].Point.X, -84.0);

        icon.Flash("check", TimeSpan.FromMilliseconds(150));
        Check("icon flash on", icon.IsFlashing && icon.FlashIcon == "check");
        Check("icon flash ends", await Drive.Until(() => !icon.IsFlashing, 2000));
        window.Close();
    }

    private static string[] TipTexts(DependencyObject element)
    {
        var content = Tip.Content(element);
        Drive.Picture(content, 600, 60);
        return [.. Drive.Find<TextBlock>(content).Select(t => t.Text)];
    }

    private static SettingsStore NewSettings(string name)
    {
        string folder = Dummy.FreshFolder(_temp, name);
        Directory.CreateDirectory(Path.Combine(folder, "Pictures"));
        return new SettingsStore(folder, Dummy.Folders(folder));
    }

    private static void TopBarRules()
    {
        // The top bar itself: ChecksSide.cs.
        var pane = new PaneMessage();
        Drive.Picture(pane, 600, 400);
        SameList("no video", [pane.TitleText, pane.BodyText, (string)pane.OpenButton.Content], "Drop a video here", "or open one from your PC", "Open…");
        pane.ShowCannotOpen("x.mov is damaged.");
        SameList("can't open", [pane.TitleText, pane.BodyText], "Can't open this video", "x.mov is damaged.");
        pane.ShowOpening("x.mov");
        Check("opening", pane.TitleText == "Opening x.mov…" && pane.OpenButton.Visibility == Visibility.Collapsed);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long GetWindowLongPtr(nint window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out WindowRect rect);
    private struct WindowRect { public int Left, Top, Right, Bottom; }
}
