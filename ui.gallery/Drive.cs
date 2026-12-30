using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FramePlayer.Ui.Gallery;

/// <summary>Drives controls without a real mouse or keyboard, and takes pictures of them.</summary>
internal static class Drive
{
    public const int WmKeyDown = 0x100, WmKeyUp = 0x101, WmMouseMove = 0x200, WmLeftDown = 0x201, WmLeftUp = 0x202;

    /// <summary>Lets everything that is waiting on the interface thread happen.</summary>
    public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    /// <summary>A length as a window shows it: on whole pixels of the screen, which at 125 or 150 % scaling is not a whole number.</summary>
    public static double OnPixels(double length, Visual shown)
    {
        double scale = VisualTreeHelper.GetDpi(shown).DpiScaleY;
        return Math.Round(length * scale) / scale;
    }

    public static async Task<bool> Until(Func<bool> condition, int ms = 5000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > ms) return false;
            await Task.Delay(10);
        }
        return true;
    }

    /// <summary>Through UI Automation, like a screen reader; refuses disabled buttons.</summary>
    public static bool Click(Button button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        if (!peer.IsEnabled()) return false;
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        Pump();
        return true;
    }

    /// <summary>The WPF key events, sent straight to an element. No modifiers.</summary>
    public static bool Key(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("Not in a window.");
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) { Pump(); return true; }
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = UIElement.KeyDownEvent };
        target.RaiseEvent(down);
        Pump();
        return down.Handled;
    }

    /// <summary>Key down and key up: what Space needs to press a button.</summary>
    public static void Press(UIElement target, Key key)
    {
        Key(target, key);
        var source = PresentationSource.FromVisual(target)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = UIElement.KeyUpEvent });
        Pump();
    }

    /// <summary>The left button goes down or up on an element: the event a real click sends, which bubbles as that one does. The button of the real mouse stays up, so nothing captures it.</summary>
    public static void MouseButton(UIElement target, bool down)
    {
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = down ? Mouse.MouseDownEvent : Mouse.MouseUpEvent });
        Pump();
    }

    /// <summary>Typed characters, as they arrive after the keys.</summary>
    public static void Type(UIElement target, string text)
    {
        foreach (char c in text)
            target.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, target, c.ToString())) { RoutedEvent = UIElement.TextInputEvent });
        Pump();
    }

    /// <summary>A window with the keyboard focus, in which the keyboard was the last thing used: focus rings show.</summary>
    public static async Task<Window> HostActive(FrameworkElement content, double width, double height)
    {
        var window = Host(content, width, height);
        window.Activate();
        PostKey(window, 0x10);
        await Task.Delay(100);
        return window;
    }

    /// <summary>A window that is really shown, but far outside the screen.</summary>
    public static Window Host(FrameworkElement content, double width, double height)
    {
        var window = new Window
        {
            Content = content, Width = width, Height = height, Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        window.SetResourceReference(Control.BackgroundProperty, "bg");
        window.SetResourceReference(FrameworkElement.StyleProperty, "surface");
        window.Show();
        Pump();
        return window;
    }

    public static nint Handle(Window window) => new WindowInteropHelper(window).Handle;

    public static void Post(Window window, int message, nint wParam, nint lParam) => PostMessageW(Handle(window), message, wParam, lParam);

    public static void PostKey(Window window, int vk, bool up = false) =>
        Post(window, up ? WmKeyUp : WmKeyDown, vk, up ? unchecked((nint)0xC0000001) : 1);

    /// <summary>What Windows would report for this thread; lets posted keys come with Ctrl held.</summary>
    public static void HoldCtrl(bool down)
    {
        var state = new byte[256];
        GetKeyboardState(state);
        state[0x11] = state[0xA2] = (byte)(down ? 0x80 : 0);
        SetKeyboardState(state);
    }

    public static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    /// <summary>Lays an element out without a window, at any scaling, and returns the picture.</summary>
    public static RenderTargetBitmap Picture(FrameworkElement content, double width, double height, double scale = 1, string background = "bg", Action? prepare = null)
    {
        var root = new Border { Child = content, Width = width, Height = height };
        root.SetResourceReference(Border.BackgroundProperty, background);
        root.SetResourceReference(FrameworkElement.StyleProperty, "surface");
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        void Layout()
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            Pump();
        }
        Layout();
        Layout();
        prepare?.Invoke();
        Layout();
        var picture = Photo(root, width, height, scale);
        root.Child = null;
        return picture;
    }

    /// <summary>A picture of one element as it is shown in its window, wherever it stands in it.</summary>
    public static RenderTargetBitmap Shot(FrameworkElement element, double scale = 1)
    {
        var root = Window.GetWindow(element)!;
        var at = element.TranslatePoint(new Point(0, 0), root);
        // The window is moved so that the element's corner is the picture's corner.
        var moved = new DrawingVisual();
        using (var dc = moved.RenderOpen())
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X, at.Y, element.ActualWidth, element.ActualHeight), AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        return Photo(moved, element.ActualWidth, element.ActualHeight, scale);
    }

    public static RenderTargetBitmap Photo(Visual visual, double width, double height, double scale)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    public static void Save(BitmapSource picture, string path)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>One pixel as #RRGGBB.</summary>
    public static string Pixel(BitmapSource picture, int x, int y)
    {
        var bytes = new byte[4];
        picture.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
        return $"#{bytes[2]:X2}{bytes[1]:X2}{bytes[0]:X2}";
    }

    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);
    public static void PostRaw(nint window, int message, nint wParam) => PostMessageW(window, message, wParam, 1);

    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
}
