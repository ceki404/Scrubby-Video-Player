using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// One part of the app test, inside the real program and against its real window. Runs on its own thread, drives the
/// window with posted key and mouse messages and with UI Automation, prints one line per check, then closes the window.
sealed partial class AppTest(MainWindow window, Player player, string part, string data)
{
    // Virtual key codes; letters and digits are their characters.
    const int Tabulator = 0x09, Enter = 0x0D, CtrlVk = 0x11, Esc = 0x1B, Space = 0x20, PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26,
        Right = 0x27, Down = 0x28, Delete = 0x2E, Comma = 0xBC, LeftBracket = 0xDB, Backslash = 0xDC, RightBracket = 0xDD;
    // The default keys of 1.0.0 (core/PlayerActions.cs): A and D step, Q and E reset pan and zoom, Enter is fullscreen,
    // Up and Down change the volume without Ctrl. Left, Right, Page Up and Page Down belong to actions of 1.0.0.
    const int PreviousKey = 'A', NextKey = 'D', PanKey = 'Q', ZoomKey = 'E', FullscreenKey = Enter;
    // Repeat and Loop range on or off start without a key: the checks give them these.
    const int RepeatKey = 'T', LoopKey = 'G';

    public bool Passed { get; private set; } = true;

    string SaveFolder => AppTestRunner.SaveFolder(data);
    string ClipsFolder => AppTestRunner.ClipsFolder(data);
    static string Work => AppTestRunner.Work;
    ControlsBar Bar => window.Bar;

    public void Start()
    {
        string? problem = null;
        window.Dispatcher.UnhandledException += (_, e) => { problem = e.Exception.ToString(); e.Handled = true; };
        new Thread(() =>
        {
            // Someone may be working in another program: Windows then shows this window without making it the active one,
            // and keys sent to it would go nowhere. It becomes the active window of this program only; the other program
            // keeps the real keyboard.
            if (!Ui(() => window.IsActive))
            {
                Ui(() => Input.SetActiveWindow(window.Hwnd));
                Line($"  (another program is in front; this window is the active one of its own program: {Until(() => window.IsActive, 5)})");
            }
            // The same when the person clicks into another program while a part runs. What was being checked at that
            // moment may fail; what comes after it works again.
            Ui(() => window.Deactivated += (_, _) => window.Dispatcher.BeginInvoke(() =>
            {
                // Another window of this program has become the active one (settings, a pop-up with a text field): nothing to mend.
                if (window.IsActive || Input.GetActiveWindow() != 0 || PresentationSource.FromVisual(window) == null) return; // or the window has closed
                Line("  (another program came to the front; this window is made the active one of its own program again)");
                Input.SetActiveWindow(window.Hwnd);
            }));
            try { RunPart(); }
            catch (Exception e) { problem ??= e.ToString(); }
            if (problem != null) Expect(false, problem.ReplaceLineEndings(" | "));
            if (window.Dispatcher.HasShutdownStarted) return;
            try
            {
                Ui(() => { foreach (Window w in window.OwnedWindows.Cast<Window>().ToList()) if (w is SettingsWindow) w.Close(); });
                Ui(window.Close);
            }
            catch (TaskCanceledException) when (window.Dispatcher.HasShutdownStarted) { } // the part has closed the window itself, just now
        }) { IsBackground = false, Name = "app test" }.Start();
    }

    void RunPart()
    {
        switch (part)
        {
            case "start-empty": StartEmpty(); break;
            case "start-file": StartFile(); break;
            case "start-missing": StartFailed("not there.mp4", "not there.mp4 can't be found."); break;
            case "start-text": StartFailed("README.txt", "README.txt is damaged or not a video."); break;
            case "actions-1080p": Actions(AppTestRunner.Clip, AppTestRunner.OtherClip); break;
            case "actions-real": Actions(AppTestRunner.RealClip, AppTestRunner.Clip); break;
            case "steps" or "steps-real": Steps(); break;
            case "jump": JumpBox(); break;
            case "timeline": Timeline(); break;
            case "mouse": MouseOnVideo(); break;
            case "lists": Lists(); break;
            case "lists-again": ListsAgain(); break;
            case "playing": Playing(); break;
            case "playing-again": PlayingAgain(); break;
            case "loop": LoopAndClip(); break;
            case "more": MoreAndSubtitles(); break;
            case "settings": SettingsPart(); break;
            case "settings-again": SettingsAgain(); break;
            case "options": Options(); break;
            case "options-again": OptionsAgain(); break;
            case "workspaces": Workspaces(); break;
            case "workspaces-again": WorkspacesAgain(); break;
            case "workspaces-off": WorkspacesOff(); break;
            case "notes": NotesPart(); break;
            case "sizes": Sizes(); break;
            case "sizes-again": SizesAgain(); break;
            case "dropdowns": DropDowns(); break;
            case "place": Place(); break;
            case "place-again": PlaceAgain(); break;
            case "place-maximised": PlaceMaximised(); break;
            case "place-offscreen": PlaceOffscreen(); break;
            case "scaling": Scaling(); break;
            case "latency": Latency(); break;
            case "latency-wired": LatencyWired(); break;
            case "latency-workspaces": LatencyWorkspaces(); break;
            case "many": Many(); break;
            case "close-playing": Opened(); Tap(Space); Thread.Sleep(1000); Expect(player.IsPlaying, "playing when the window closes"); break;
            case "close-saving": CloseWhileSaving(); break;
            case "close-clip": CloseWhileSavingClip(); break;
            case "close-test": CloseWhileTesting(); break;
            case "close-keys": CloseWithUnsavedKeys(); break;
            case "close-keys-section": CloseAtSectionQuestion(); break;
            case "shots": Shots(); break;
            case "pictures": Pictures(); break;
            case "frontpage": FrontPage(); break;
            default: throw new ArgumentException($"No part {part}");
        }
    }

    // ---- helpers ----

    static void Line(string text) => Console.WriteLine(text);

    void Expect(bool ok, string what)
    {
        if (!ok) Passed = false;
        Line($"  {(ok ? "ok  " : "FAIL")} {what}");
    }

    void Same<T>(T value, T wanted, string what) =>
        Expect(EqualityComparer<T>.Default.Equals(value, wanted), what + (EqualityComparer<T>.Default.Equals(value, wanted) ? $" ({value})" : $": {value}, wanted {wanted}"));

    void Ui(Action action) => window.Dispatcher.Invoke(action);
    T Ui<T>(Func<T> read) => window.Dispatcher.Invoke(read);

    /// Everything that is waiting on the interface thread has happened.
    void Settle() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    bool Until(Func<bool> condition, double seconds = 10)
    {
        var clock = Stopwatch.StartNew();
        while (!Ui(condition))
        {
            if (clock.Elapsed.TotalSeconds > seconds) return false;
            Thread.Sleep(5);
        }
        return true;
    }

    void Opened(string? path = null)
    {
        if (!Until(() => window.OpenPath != null && (path == null || window.OpenPath == path) && window.Video.IsVisible && player.ShownFrame >= 0, 20))
            throw new TimeoutException($"{path} did not open");
        Settle();
    }

    /// The notice in the top bar says this (and has this detail). Spaces that do not break count as spaces.
    bool Notice(string text, string? detail = null, double seconds = 5) =>
        Until(() => window.TopBar.Notices.Current is { } n && n.Text == text && (detail == null || n.Detail?.Replace('\u00A0', ' ') == detail), seconds);

    string NoticeNow() => Ui(() => window.TopBar.Notices.Current is { } n ? $"\"{n.Text}{(n.Detail == null ? "" : " " + n.Detail)}\"" : "none");

    /// Gives an action a key, as Save in Settings → Keyboard shortcuts does.
    void Bind(PlayerAction action, int vk) => Ui(() =>
    {
        KeyDraft draft = window.Keys.StartDraft();
        draft.Set(action, new KeyCombo(vk));
        window.Keys.Save(draft);
    });

    void Set(Func<AppSettings, AppSettings> change)
    {
        Ui(() => window.Settings.Update(change));
        Settle();
    }

    void WaitForCache() => TestHooks.WaitUntil(() => player.Cache!.Idle, "the cache to fill", 60);

    void Shows(int frame, string what)
    {
        bool shown = Until(() => player.ShownFrame == frame, 5);
        Settle();
        Expect(shown && Ui(() => Bar.Readout.Label) == player.Label(frame) && ClockIsRight() && player.Misses == _misses,
            $"{what}: frame {player.ShownFrame}{(shown ? "" : $" instead of {frame}")}, read-out {Ui(() => $"{Bar.Readout.Label}, clock {Bar.RunningTime.Text} / {Bar.TimeLeft.Text}")}");
        _misses = player.Misses;
    }
    int _misses;

    /// Both clocks against the engine's frame on screen.
    bool ClockIsRight() => Ui(() =>
    {
        IFrameTimeline time = player.Index!.Timeline;
        int second = time.Locate(player.ShownFrame).Second, last = time.Locate(player.FrameCount - 1).Second;
        return Bar.RunningTime.Text == VideoFiles.FormatDuration(TimeSpan.FromSeconds(second))
            && Bar.TimeLeft.Text == "\u2212" + VideoFiles.FormatDuration(TimeSpan.FromSeconds(last - second));
    });

    void GoTo(int frame)
    {
        player.Jump(frame);
        if (!Until(() => player.ShownFrame == frame)) throw new TimeoutException($"frame {frame}");
        Settle();
        _misses = player.Misses;
    }

    // Keys: posted messages, with Ctrl set in the thread's key state where WPF looks for it.

    void Ctrl(bool down) => Ui(() =>
    {
        var state = new byte[256];
        Input.GetKeyboardState(state);
        state[0x11] = state[0xA2] = (byte)(down ? 0x80 : 0);
        Input.SetKeyboardState(state);
    });

    void KeyDown(int vk, bool repeat = false, IntPtr to = 0) =>
        Win32.PostMessage(to == 0 ? window.Hwnd : to, Win32.WmKeyDown, vk, Extended(vk) | (repeat ? 0x40000001 : 1));
    void KeyUp(int vk, IntPtr to = 0) =>
        Win32.PostMessage(to == 0 ? window.Hwnd : to, Win32.WmKeyUp, vk, unchecked((int)0xC0000001) | Extended(vk));
    static int Extended(int vk) => vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E ? 0x01000000 : 0;

    void Tap(int vk, bool ctrl = false, IntPtr to = 0)
    {
        if (ctrl) Ctrl(true);
        KeyDown(vk, to: to);
        Settle();
        KeyUp(vk, to: to);
        Settle();
        if (ctrl) Ctrl(false);
    }

    /// Ctrl itself goes down or up.
    void CtrlKey(bool down)
    {
        Ctrl(down);
        if (down) KeyDown(CtrlVk); else KeyUp(CtrlVk);
        Settle();
    }

    /// Through UI Automation, as a screen reader would press it. False when the button is disabled.
    bool Click(Button button)
    {
        bool done = Ui(() =>
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(button);
            if (!peer.IsEnabled() || !button.IsVisible) return false;
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            return true;
        });
        Settle();
        return done;
    }

    /// The WPF events of a click with the left button.
    void ClickOn(UIElement element)
    {
        Ui(() =>
        {
            foreach (RoutedEvent e in new[] { UIElement.PreviewMouseDownEvent, UIElement.MouseLeftButtonDownEvent, UIElement.PreviewMouseUpEvent, UIElement.MouseLeftButtonUpEvent })
                element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = e });
        });
        Settle();
    }

    /// Posted to the video's own window; x and y in its pixels.
    void VideoMouse(int message, int x, int y, int w = 0) => Win32.PostMessage(window.Video.Handle, message, w, (y << 16) | (x & 0xFFFF));

    void Wheel(int notches, int x, int y, bool ctrl)
    {
        var at = new Win32.Point { X = x, Y = y };
        Win32.ClientToScreen(window.Video.Handle, ref at);
        Win32.PostMessage(window.Video.Handle, Win32.WmMouseWheel, unchecked((notches * 120) << 16) | (ctrl ? 8 : 0), (at.Y << 16) | (at.X & 0xFFFF));
        Settle();
    }

    static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    Win32.Rect WindowRect() { Win32.GetWindowRect(window.Hwnd, out Win32.Rect r); return r; }
    Win32.Rect VideoRect() { Win32.GetWindowRect(window.Video.Handle, out Win32.Rect r); return r; }

    /// The main window in front of the program's other windows again, as after a click on it. (Not Activate(): Windows
    /// lets only the program the user is working in do that, and the tests may run behind another one.)
    bool ToFront()
    {
        Ui(() => Input.SetActiveWindow(window.Hwnd));
        return Until(() => window.IsActive && Keyboard.FocusedElement == window.Home, 5);
    }

    /// Where WPF has the video's place, in screen pixels.
    Win32.Rect VideoSlot() => Ui(() =>
    {
        Point a = window.Home.PointToScreen(new Point()), b = window.Home.PointToScreen(new Point(window.Home.ActualWidth, window.Home.ActualHeight));
        return new Win32.Rect((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
    });

    static partial class Input
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] public static extern bool CreateHardLinkW(string link, string file, IntPtr security);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetKeyboardState(byte[] state);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetKeyboardState(byte[] state);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetActiveWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Win32.Point point);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint SendInput(int count, MouseInput[] inputs, int size);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MouseInput { public IntPtr Type; public int X, Y, Data, Flags, Time; public IntPtr Extra; } // INPUT with its mouse part; Type is 0

        public const int LeftDown = 2, LeftUp = 4;

        /// Moves the pointer there and presses or releases the button, as one event: nothing the person does with the mouse comes between.
        public static void Mouse(Win32.Point at, int button)
        {
            int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79); // of all monitors
            var input = new MouseInput
            {
                X = (int)Math.Ceiling((at.X - left) * 65536.0 / width), Y = (int)Math.Ceiling((at.Y - top) * 65536.0 / height),
                Flags = 0x0001 | 0x4000 | 0x8000 | button, // move, over all monitors, absolute
            };
            if (SendInput(1, [input], System.Runtime.InteropServices.Marshal.SizeOf<MouseInput>()) != 1) throw new InvalidOperationException("Windows did not take the mouse event");
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    }
}
