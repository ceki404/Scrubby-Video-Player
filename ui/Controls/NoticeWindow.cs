using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// The fullscreen notice (DESIGN.md 2.15): a small window at the top centre of the screen that never becomes active,
/// and that lets clicks through unless the notice has a button. Always in the dark theme's colours. Create one with
/// the main window as Owner and keep it; it hides itself.
/// </summary>
public sealed class NoticeWindow : Window
{
    private const int ExStyle = -20;
    private const long ExTransparent = 0x20, ExToolWindow = 0x80, ExNoActivate = 0x08000000;
    private const uint NoSize = 1, NoZOrder = 4, NoActivate = 0x10;
    private const double BelowEdge = 24;

    private Int32Rect _area;

    public NoticeWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = FramePlayer.Core.AppInfo.Name;
        View.HorizontalAlignment = HorizontalAlignment.Stretch;
        View.MinHeight = Metrics.RowH - 2 * Metrics.Space2;
        View.IsPanel = false;
        var frame = new PopupFrame { Padding = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, Metrics.Space2), Content = View };
        Theme.KeepDark(frame);
        Content = frame;
        SetResourceReference(StyleProperty, "surface");
        View.Hidden += (_, _) => Hide();
        View.CurrentChanged += (_, _) =>
        {
            if (View.Current != null && !_area.IsEmpty) Present(); // also the progress notice that comes back by itself
        };
        SizeChanged += (_, _) => Place();
    }

    public NoticeView View { get; } = new();

    /// <summary>Shows a notice at the top centre of the video area, 24 below its upper edge: subtitles have the bottom.</summary>
    /// <param name="videoArea">In screen pixels, as Windows reports window rectangles.</param>
    public void Show(Notice notice, Int32Rect videoArea)
    {
        _area = videoArea;
        View.Show(notice);
    }

    /// <summary>The progress notice in fullscreen (NoticeView.ShowBase): null takes it away.</summary>
    public void ShowBase(Notice? notice, Int32Rect videoArea)
    {
        _area = videoArea;
        View.ShowBase(notice);
    }

    private void Present()
    {
        new WindowInteropHelper(this).EnsureHandle();
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        MaxWidth = Math.Max(_area.Width / scale, 100);
        FitStyle();
        if (!IsVisible) Show();
        UpdateLayout();
        Place();
    }

    /// <summary>Never active, and clicks go through unless the notice on show has a button.</summary>
    private void FitStyle()
    {
        nint handle = new WindowInteropHelper(this).Handle;
        if (handle == 0 || View.Current is not { } notice) return;
        long style = GetWindowLongPtr(handle, ExStyle) | ExNoActivate | ExToolWindow;
        style = notice.ButtonText is null && !notice.IsError ? style | ExTransparent : style & ~ExTransparent;
        SetWindowLongPtr(handle, ExStyle, style);
    }

    /// <summary>Hides at once, without fading. Call when a step key goes down.</summary>
    public void CloseNow()
    {
        View.DropNow(); // a progress notice comes back after the step
        Hide();
    }

    private void Place()
    {
        nint handle = new WindowInteropHelper(this).Handle;
        if (handle == 0 || _area.IsEmpty) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width = ActualWidth * scale;
        double x = _area.X + (_area.Width - width) / 2;
        double y = _area.Y + (BelowEdge - Metrics.ShadowRoom.Top) * scale;
        SetWindowPos(handle, 0, (int)Math.Round(x), (int)Math.Round(y), 0, 0, NoSize | NoZOrder | NoActivate);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern long SetWindowLongPtr(nint window, int index, long value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
