namespace FramePlayer.Engine;

/// How often the user has zoomed, panned and rotated since the program started. The resets, SetView, opening a
/// file and switching pan and zoom off change the view without counting. Two readings with the same number
/// mean: the user has not touched that part in between.
public readonly record struct ViewTouches(int Zoom, int Pan, int Rotation);

/// Zoom, pan and rotation: what the mouse and the keys ask for, the resets, and reading and setting the whole view.
public sealed partial class Player
{
    // guarded by _gate
    ViewTouches _touches;
    bool _panZoom = true;

    /// The complete view as a value. SetView puts it back.
    public View View { get { lock (_gate) return _view; } }
    public ViewTouches ViewTouches { get { lock (_gate) return _touches; } }
    /// Whether the picture is centred / whether the whole frame fits the window: ResetPan / ResetZoom would do nothing more.
    public bool IsPanReset { get { lock (_gate) return _view is { PanX: 0, PanY: 0 }; } }
    public bool IsZoomReset { get { lock (_gate) return _view.Scale == 0; } }
    public Placement Placement { get { lock (_gate) return _media == null ? default : _view.Place(Sizes()); } }

    /// Off: zoom and pan requests are ignored and the whole picture is shown. Rotation still works. Kept from file to file.
    public bool PanZoomEnabled
    {
        get { lock (_gate) return _panZoom; }
        set
        {
            lock (_gate) _panZoom = value;
            if (!value) ChangeView((v, _) => v.ResetZoom());
        }
    }

    /// Off: an HDR video is shown in standard colours on an HDR monitor too, converted exactly as a saved standard
    /// picture is. Can be changed at any time; takes effect with the next picture drawn, which is at once.
    public bool ViewInHdr
    {
        get => _renderer.ViewInHdr;
        set
        {
            _renderer.ViewInHdr = value;
            lock (_gate) { _redraw = true; Monitor.Pulse(_gate); }
        }
    }

    /// Zoom by a factor around a window pixel.
    public void ZoomAt(double factor, double x, double y) => ChangeView((v, s) => v.ZoomAt(s, factor, x, y), new(1, 0, 0));
    public void Pan(double dx, double dy) => ChangeView((v, s) => v.Pan(s, dx, dy), new(0, 1, 0));
    public void RotateCw() => ChangeView((v, s) => v.RotateCw(s), new(0, 0, 1));

    public void ResetPan() => ChangeView((v, _) => v.ResetPan());
    /// The whole picture. It is centred too: a picture that fits the window has nowhere else to be.
    public void ResetZoom() => ChangeView((v, _) => v.ResetZoom());
    /// The same view as ResetZoom gives; a name of its own because the user has a key of its own for it.
    public void ResetPanAndZoom() => ChangeView((v, _) => v.ResetZoom());
    /// Zoom, pan and rotation: the picture as the file wants it shown.
    public void ResetView() => ChangeView((_, _) => default);

    /// Put back a view read from View earlier, exactly as it was. ViewChanged follows if it differs from the
    /// present one. With pan and zoom switched off only its rotation is used.
    public void SetView(View view)
    {
        static double Number(double value) => double.IsFinite(value) ? value : 0;
        view = new View(Math.Clamp(Number(view.Scale), 0, View.MaxScale), Number(view.PanX), Number(view.PanY), ((view.Rotation / 90 * 90) % 360 + 360) % 360);
        ChangeView((_, _) => _panZoom ? view : view.ResetZoom());
    }

    /// touch: what the user did, if it was the user and it has to do with the pan and zoom switch.
    internal void ChangeView(Func<View, Sizes, View> change, ViewTouches touch = default)
    {
        lock (_gate)
        {
            if (_media == null || _windowW == 0 || _windowH == 0) return;
            if (!_panZoom && (touch.Zoom | touch.Pan) != 0) return;
            View before = _view;
            _view = change(_view, Sizes());
            if (_view == before) return;
            _touches = new(_touches.Zoom + touch.Zoom, _touches.Pan + touch.Pan, _touches.Rotation + touch.Rotation);
            _post(() => ViewChanged?.Invoke());
            _redraw = true;
            Monitor.Pulse(_gate);
        }
    }

    Sizes Sizes()
    {
        VideoIndex i = _media!.Index;
        return i.RotationCw % 180 == 0
            ? new Sizes(_windowW, _windowH, i.DisplayWidth, i.DisplayHeight)
            : new Sizes(_windowW, _windowH, i.DisplayHeight, i.DisplayWidth);
    }

    /// Tests: see Renderer.WindowDraws.
    internal (int Draws, int Mode) WindowDrawn => (_renderer.WindowDraws, _renderer.WindowMode);

    /// Tests: the picture the window is given for the frame on screen, read back from the window's own buffer.
    internal Task<WindowPicture?> ReadWindow()
    {
        var done = new TaskCompletionSource<WindowPicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnRenderThread(() =>
        {
            try
            {
                Media? media; Placement place = default; int width, height;
                lock (_gate)
                {
                    (media, width, height) = (_media, _windowW, _windowH);
                    if (media != null) place = _view.Place(Sizes());
                }
                if (_texture == null || media == null) { done.SetResult(null); return; }
                _renderer.Resize(width, height);
                _renderer.Draw(_textureFrom, _texture, media.Index, place);
                WindowPicture picture = _renderer.ReadWindow();
                _renderer.Present();
                done.SetResult(picture);
            }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }
}
