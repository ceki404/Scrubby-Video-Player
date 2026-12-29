using System.Runtime.InteropServices;
using System.Windows.Interop;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// The child window the video is drawn into, hosted in WPF. It never takes the keyboard focus: keys
/// always go to the WPF window, so arrow keys work whether or not the video was clicked. Mouse input
/// over the video arrives here and drives zoom and pan.
sealed partial class VideoHost(Player player) : HwndHost
{
    const int WsChild = 0x40000000, WsVisible = 0x10000000, WsClipSiblings = 0x04000000;
    const double CoarseZoom = 1.25, FineZoom = 1.03; // per wheel notch

    bool _dragging, _hidePointer;
    int _lastX, _lastY;

    /// Any mouse button went down on the video: the keys belong to the player again.
    public event Action? Pressed;
    public event Action? PointerMoved;
    /// A video file was dropped here. Null while nobody listens = no drop target.
    public Action<string>? FileDropped { get; init; }

    /// Whether a screen point is on the edge that resizes the window: the mouse belongs to the window there.
    public Func<int, int, bool>? IsWindowEdge { get; init; }

    /// Fullscreen: no pointer over the video.
    public bool HidePointer
    {
        get => _hidePointer;
        set { if (value != _hidePointer) { _hidePointer = value; if (IsPointerHere()) ShowPointer(); } }
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        IntPtr hwnd = CreateWindowEx(0, "static", "", WsChild | WsVisible | WsClipSiblings, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception();
        player.AttachWindow(hwnd, 1, 1); // the real size follows with the first WM_SIZE
        if (FileDropped != null) new VideoDrop(FileDropped).AttachTo(hwnd);
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        if (FileDropped != null) VideoDrop.Detach(window.Handle);
        DestroyWindow(window.Handle);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        handled = true;
        var (x, y) = Win32.XY(l);
        switch (message)
        {
            case Win32.WmSize:
                player.Resize(x & 0xFFFF, y & 0xFFFF);
                return 0;
            case Win32.WmEraseBackground: return 1; // Direct3D owns every pixel
            case Win32.WmPaint: ValidateRect(hwnd, 0); return 0;
            case Win32.WmNcHitTest: return IsWindowEdge?.Invoke(x, y) == true ? Win32.HtTransparent /* the window's */ : Win32.HtClient; // a static control would otherwise let the mouse through
            case Win32.WmSetCursor: ShowPointer(); return 1;
            case Win32.WmLeftDown or Win32.WmLeftDoubleClick:
                (_dragging, _lastX, _lastY) = (true, x, y);
                SetCapture(hwnd);
                Pressed?.Invoke();
                return 0;
            case Win32.WmRightDown:
                Pressed?.Invoke();
                return 0;
            case Win32.WmRightUp: return 0; // no context menu
            case Win32.WmMouseMove:
                if (_dragging) player.Pan(x - _lastX, y - _lastY);
                (_lastX, _lastY) = (x, y);
                PointerMoved?.Invoke();
                return 0;
            case Win32.WmLeftUp:
                if (_dragging) ReleaseCapture();
                return 0;
            case Win32.WmCaptureChanged:
                _dragging = false;
                return 0;
            case Win32.WmMouseWheel:
                Wheel(w, l);
                return 0;
        }
        handled = false;
        return base.WndProc(hwnd, message, w, l, ref handled);
    }

    /// Handles a WM_MOUSEWHEEL message (screen coordinates) if the cursor is over the video. Windows sends
    /// the wheel to the video or to the main window depending on a user setting, so both pass it here.
    public bool Wheel(IntPtr w, IntPtr l)
    {
        var (x, y) = Win32.XY(l);
        var at = new Win32.Point { X = x, Y = y };
        if (!Win32.IsWindowVisible(Handle) || !Win32.ScreenToClient(Handle, ref at) || !Win32.GetClientRect(Handle, out Win32.Rect size)) return false;
        if (!size.Contains(at.X, at.Y)) return false;
        double notches = (short)((w >> 16) & 0xFFFF) / 120.0;
        bool ctrl = (w & 0x0008) != 0; // MK_CONTROL
        player.ZoomAt(Math.Pow(ctrl ? FineZoom : CoarseZoom, notches), at.X, at.Y);
        return true;
    }

    void ShowPointer() => Win32.SetCursor(_hidePointer ? 0 : LoadCursor(0, 32512 /* arrow */));

    bool IsPointerHere() => Win32.GetCursorPos(out Win32.Point at) && WindowFromPoint(at) == Handle;

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] private static partial IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [LibraryImport("user32.dll")] private static partial IntPtr WindowFromPoint(Win32.Point point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(IntPtr hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ValidateRect(IntPtr hwnd, IntPtr rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReleaseCapture();
    [LibraryImport("user32.dll")] private static partial IntPtr SetCapture(IntPtr hwnd);
}
