using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace FramePlayer.Ui;

/// Windows calls and messages the main window needs.
static partial class Win32
{
    public const int WmSize = 0x05, WmPaint = 0x0F, WmEraseBackground = 0x14, WmSetCursor = 0x20, WmDisplayChange = 0x7E, WmNcHitTest = 0x84,
        WmKeyDown = 0x100, WmKeyUp = 0x101, WmMouseMove = 0x200, WmLeftDown = 0x201, WmLeftUp = 0x202, WmLeftDoubleClick = 0x203,
        WmRightDown = 0x204, WmRightUp = 0x205, WmMouseWheel = 0x20A, WmCaptureChanged = 0x215;
    public const int HtTransparent = -1, HtClient = 1;
    public const int GwlStyle = -16;
    public const long WsOverlappedWindow = 0x00CF0000;
    public const uint SwpNoSize = 1, SwpNoMove = 2, SwpNoZOrder = 4, SwpNoActivate = 0x10, SwpFrameChanged = 0x20, SwpNoOwnerZOrder = 0x200;

    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public record struct Rect(int Left, int Top, int Right, int Bottom)
    {
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPlacement { public int Length, Flags, ShowCommand; public Point Minimised, Maximised; public Rect Normal; }


    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetClientRect(IntPtr hwnd, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ScreenToClient(IntPtr hwnd, ref Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ClientToScreen(IntPtr hwnd, ref Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(IntPtr hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AllowSetForegroundWindow(int process);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static partial long GetWindowLongPtr(IntPtr hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static partial long SetWindowLongPtr(IntPtr hwnd, int index, long value);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l);
    [LibraryImport("user32.dll")] public static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [LibraryImport("user32.dll")] public static partial IntPtr MonitorFromRect(ref Rect rect, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int vk);
    [LibraryImport("user32.dll")] public static partial IntPtr SetCursor(IntPtr cursor);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(IntPtr monitor, int kind, out uint dpiX, out uint dpiY);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);

    public static bool SetDwm(IntPtr hwnd, int attribute, int value) => DwmSetWindowAttribute(hwnd, attribute, ref value, 4) >= 0;

    /// Where Windows draws the caption buttons, in pixels from the window's corner. Empty when there are none.
    public static Rect CaptionButtons(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, 5 /* DWMWA_CAPTION_BUTTON_BOUNDS */, out Rect r, Marshal.SizeOf<Rect>()) >= 0 ? r : default;

    public static MonitorInfo MonitorOf(IntPtr hwnd) => Info(MonitorFromWindow(hwnd, 2 /* nearest */));

    public static IntPtr PrimaryMonitor() => MonitorFromWindow(0, 1 /* primary */);

    public static double ScaleOf(IntPtr monitor) => GetDpiForMonitor(monitor, 0, out uint dpi, out _) >= 0 ? dpi / 96.0 : 1;

    public static MonitorInfo Info(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref info);
        return info;
    }

    public static (int X, int Y) XY(IntPtr l) => ((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF));
}
