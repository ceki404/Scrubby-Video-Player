using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using FramePlayer.Core;
using Microsoft.Win32;

namespace FramePlayer.Ui;

/// The window itself: merged title bar with Windows' own caption buttons, where it stands, fullscreen.
sealed partial class MainWindow
{
    const double DefaultWidth = 1280, DefaultHeight = 800, ResizeEdge = 6;
    // DwmSetWindowAttribute
    const int Corners = 33, BorderColour = 34, Backdrop = 38;
    const int ColourDefault = -1, ColourNone = -2, BackdropNone = 1, CornersDefault = 0, CornersSquare = 1;
    static readonly TimeSpan PointerRest = TimeSpan.FromSeconds(2);

    readonly WindowChrome _chrome = new() { GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = true, CornerRadius = default };
    readonly DispatcherTimer _pointerTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    IntPtr _hwnd;

    bool _fullscreen;
    Win32.WindowPlacement _placeBefore; // before fullscreen
    Win32.Rect _rectBefore;
    long _styleBefore;

    Win32.Point _pointerAt;
    long _pointerMoved;

    /// Test hook: the messages of the main window.
    internal IntPtr Hwnd => _hwnd;
    internal VideoHost Video => _video;
    internal bool IsFullscreen => _fullscreen;

    void ConnectFrame()
    {
        (MinWidth, MinHeight) = (640, 480);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent; // the caption buttons show through where nothing is painted
        WindowChrome.SetWindowChrome(this, _chrome);
        StateChanged += (_, _) => FitChrome();
        ContentRendered += (_, _) => FitChrome(); // only now Windows knows where its caption buttons are
        DpiChanged += (_, _) => FitChrome();
        SystemEvents.UserPreferenceChanged += OnWindowsSetting;
        Theme.Changed += ShowBackdrop;
        Closed += (_, _) => { SystemEvents.UserPreferenceChanged -= OnWindowsSetting; Theme.Changed -= ShowBackdrop; };
        _pointerTimer.Tick += (_, _) => WatchPointer();
        PreviewMouseMove += (_, _) => WatchPointer();
        _video.PointerMoved += WatchPointer;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)!.AddHook(OnMessage);
        ShowBackdrop();
        RestorePlace();
        FitChrome();
    }

    IntPtr OnMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message == Win32.WmMouseWheel) handled = !_testing && _video.Wheel(w, l);
        if (message == Win32.WmDisplayChange && _fullscreen) Dispatcher.BeginInvoke(() => { if (_fullscreen) CoverMonitor(); });
        return 0;
    }

    /// From a second start of the program: come to the front, and open its file if it had one.
    public void Receive(string? file)
    {
        if (_closed) return;
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Activate();
        if (file != null) Open(file);
    }

    // ---- look ----

    void OnWindowsSetting(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(ShowBackdrop);

    /// No material behind the window; the theme gives the title bar its colour and its dark or light caption buttons.
    void ShowBackdrop()
    {
        Win32.SetDwm(_hwnd, Backdrop, BackdropNone);
        Theme.FitWindow(this);
    }

    /// A maximised window reaches beyond the screen by its frame; what it shows must not.
    void FitChrome()
    {
        if (_hwnd == 0 || WindowState == WindowState.Minimized) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double over = 0;
        if (WindowState == WindowState.Maximized && !_fullscreen)
        {
            const int frame = 32, padding = 92; // SM_CXSIZEFRAME, SM_CXPADDEDBORDER
            uint dpi = (uint)Math.Round(96 * scale);
            over = (Win32.GetSystemMetricsForDpi(frame, dpi) + Win32.GetSystemMetricsForDpi(padding, dpi)) / scale;
        }
        ((FrameworkElement)Content).Margin = new Thickness(over);
        _chrome.ResizeBorderThickness = new Thickness(_fullscreen ? 0 : ResizeEdge);
        _chrome.CaptionHeight = _fullscreen ? 0 : Metrics.TopBarHeight + over - ResizeEdge; // counted from below the resize edge
        Win32.Rect buttons = Win32.CaptionButtons(_hwnd);
        if (!_fullscreen && buttons.Width > 0 && Win32.GetWindowRect(_hwnd, out Win32.Rect window))
            _top.CaptionButtonsWidth = Math.Max(Metrics.CaptionButtonsWidth, (window.Width - buttons.Left) / scale - over);
    }

    bool IsResizeEdge(int x, int y)
    {
        if (_fullscreen || WindowState != WindowState.Normal || !Win32.GetWindowRect(_hwnd, out Win32.Rect window)) return false;
        double edge = ResizeEdge * VisualTreeHelper.GetDpi(this).DpiScaleX;
        return x < window.Left + edge || x >= window.Right - edge || y >= window.Bottom - edge;
    }

    // ---- where the window stands: kept in screen pixels, which mean the same on every monitor ----

    void RestorePlace()
    {
        WindowBounds? saved = _settings.Current.Window;
        if (saved == null || !IsReachable(saved))
        {
            Win32.Rect work = Win32.Info(Win32.PrimaryMonitor()).Work;
            double scale = Win32.ScaleOf(Win32.PrimaryMonitor());
            double width = Math.Min(DefaultWidth * scale, work.Width), height = Math.Min(DefaultHeight * scale, work.Height);
            saved = new WindowBounds(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);
        }
        // Twice: on a monitor with another scale Windows resizes the window after the first time.
        for (int i = 0; i < 2; i++)
            Win32.SetWindowPos(_hwnd, 0, (int)saved.Left, (int)saved.Top, (int)saved.Width, (int)saved.Height, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        if (_settings.Current.WindowMaximised) WindowState = WindowState.Maximized;
    }

    /// Enough of its top bar lies on a connected monitor to take hold of it.
    static bool IsReachable(WindowBounds at)
    {
        if (at.Width < 100 || at.Height < 100) return false;
        var bar = new Win32.Rect((int)(at.Left + at.Width / 4), (int)at.Top + 10, (int)(at.Left + at.Width * 3 / 4), (int)at.Top + 30);
        return Win32.MonitorFromRect(ref bar, 0) != 0;
    }

    void RememberPlace()
    {
        if (_hwnd == 0) return;
        bool maximised = _fullscreen ? _placeBefore.ShowCommand == ShowMaximised : WindowState == WindowState.Maximized;
        Win32.WindowPlacement place = _fullscreen ? _placeBefore : PlaceNow();
        // A window that is neither maximised nor minimised may be snapped: then its real rectangle counts.
        Win32.Rect rect = place.Normal;
        if (place.ShowCommand == ShowNormal) { if (_fullscreen) rect = _rectBefore; else Win32.GetWindowRect(_hwnd, out rect); }
        else
        {
            // Windows counts this one from the corner of the work area.
            Win32.MonitorInfo monitor = Win32.Info(Win32.MonitorFromRect(ref rect, 2));
            var (dx, dy) = (monitor.Work.Left - monitor.Monitor.Left, monitor.Work.Top - monitor.Monitor.Top);
            rect = new Win32.Rect(rect.Left + dx, rect.Top + dy, rect.Right + dx, rect.Bottom + dy);
        }
        _settings.Update(s => s with { Window = new WindowBounds(rect.Left, rect.Top, rect.Width, rect.Height), WindowMaximised = maximised });
    }

    const int ShowNormal = 1, ShowMaximised = 3;

    Win32.WindowPlacement PlaceNow()
    {
        var place = new Win32.WindowPlacement { Length = Marshal.SizeOf<Win32.WindowPlacement>() };
        Win32.GetWindowPlacement(_hwnd, ref place);
        return place;
    }

    // ---- fullscreen ----

    void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        if (on)
        {
            _placeBefore = PlaceNow();
            Win32.GetWindowRect(_hwnd, out _rectBefore);
            _styleBefore = Win32.GetWindowLongPtr(_hwnd, Win32.GwlStyle);
        }
        _fullscreen = on;
        _bar.IsFullscreen = on;
        _top.Notices.Dismiss();
        _noticeWindow?.CloseNow();
        if (IsSavingClip) NotifyProgress(null); // the progress notice moves: its next value shows in the other place
        Win32.SetDwm(_hwnd, Corners, on ? CornersSquare : CornersDefault);
        Win32.SetDwm(_hwnd, BorderColour, on ? ColourNone : ColourDefault);
        FitChrome();
        ShowParts();
        if (on)
        {
            Win32.SetWindowLongPtr(_hwnd, Win32.GwlStyle, _styleBefore & ~Win32.WsOverlappedWindow);
            CoverMonitor();
            _pointerMoved = Stopwatch.GetTimestamp();
            _pointerTimer.Start();
            if (!_settings.Current.FullscreenControls)
            {
                UpdateLayout(); // the notice goes to the top of the video area
                Notify(Notice.LeaveFullscreen(_keys[PlayerAction.ShowControlsInFullscreen]?.ToString()));
            }
        }
        else
        {
            _pointerTimer.Stop();
            HidePointer(false);
            Win32.SetWindowLongPtr(_hwnd, Win32.GwlStyle, _styleBefore);
            const uint flags = Win32.SwpNoZOrder | Win32.SwpNoOwnerZOrder | Win32.SwpFrameChanged;
            if (_placeBefore.ShowCommand == ShowMaximised)
            {
                Win32.SetWindowPlacement(_hwnd, ref _placeBefore);
                Win32.SetWindowPos(_hwnd, 0, 0, 0, 0, 0, flags | Win32.SwpNoMove | Win32.SwpNoSize);
            }
            else Win32.SetWindowPos(_hwnd, 0, _rectBefore.Left, _rectBefore.Top, _rectBefore.Width, _rectBefore.Height, flags);
        }
        _home.Focus();
    }

    void CoverMonitor()
    {
        Win32.Rect all = Win32.MonitorOf(_hwnd).Monitor;
        Win32.SetWindowPos(_hwnd, 0, all.Left, all.Top, all.Width, all.Height, Win32.SwpNoOwnerZOrder | Win32.SwpFrameChanged);
    }

    /// In fullscreen the pointer hides after 2 seconds of rest, but never while a button is down or the "…" menu is open.
    void WatchPointer()
    {
        if (!_fullscreen || !Win32.GetCursorPos(out Win32.Point at)) return;
        bool moved = at.X != _pointerAt.X || at.Y != _pointerAt.Y;
        _pointerAt = at;
        if (moved || _moreOpen || IsDown(1) || IsDown(2) || IsDown(4)) _pointerMoved = Stopwatch.GetTimestamp();
        HidePointer(Stopwatch.GetElapsedTime(_pointerMoved) >= PointerRest);

        static bool IsDown(int button) => Win32.GetAsyncKeyState(button) < 0;
    }

    void HidePointer(bool hide)
    {
        if (hide == _video.HidePointer) return;
        _video.HidePointer = hide;
        ForceCursor = hide; // also over the controls bar
        Cursor = hide ? Cursors.None : null;
    }
}
