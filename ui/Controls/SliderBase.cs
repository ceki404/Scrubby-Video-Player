using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>What the sliders share: hand-drawn layers, the pointer, and colours that follow theme and dark scope.</summary>
public abstract class SliderBase : FrameworkElement
{
    private static readonly Dictionary<string, DependencyProperty> Paints = [];

    private readonly VisualCollection _layers;
    private bool _pointerDown, _lookingUp;

    protected SliderBase()
    {
        _layers = new VisualCollection(this);
        Focusable = true;
        FocusVisualStyle = null; // the ring goes around the thumb
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled) PointerUp();
            Redraw();
        };
    }

    public bool IsDragging => _pointerDown;

    /// <summary>Keyboard focus that was reached with the keyboard.</summary>
    protected bool ShowsRing => IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;

    protected override int VisualChildrenCount => _layers.Count;
    protected override Visual GetVisualChild(int index) => _layers[index];

    protected DrawingVisual AddLayer()
    {
        var layer = new DrawingVisual();
        _layers.Add(layer);
        return layer;
    }

    protected void AddLayer(Visual element) => _layers.Add(element);

    /// <summary>Everything again: size, colours, focus or enabled state changed.</summary>
    protected abstract void Redraw();

    protected abstract void OnPointerDown(double x);
    /// <summary>Pointer position, or null when it left. Also called while dragging.</summary>
    protected abstract void OnPointerMove(double? x);
    protected abstract void OnPointerUp();

    /// <summary>To the nearest device pixel, so edges stay sharp.</summary>
    protected double Snap(double value)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return Math.Round(value * scale) / scale;
    }

    /// <summary>
    /// The brush of a colour token where this slider stands (so the dark scope counts). It is looked up once; when
    /// theme, accent or scope change it, the slider is drawn again.
    /// </summary>
    protected Brush? Paint(string token)
    {
        if (!Paints.TryGetValue(token, out var property))
            Paints[token] = property = DependencyProperty.Register("Paint." + token, typeof(Brush), typeof(SliderBase),
                new PropertyMetadata(null, (d, _) => { if (!((SliderBase)d)._lookingUp) ((SliderBase)d).Redraw(); }));
        if (ReadLocalValue(property) == DependencyProperty.UnsetValue)
        {
            _lookingUp = true; // this is in the middle of a Redraw
            SetResourceReference(property, token);
            _lookingUp = false;
        }
        return (Brush?)GetValue(property);
    }

    protected void Bar(DrawingContext dc, string token, double left, double right, double middle, double thickness)
    {
        if (right > left) dc.DrawRoundedRectangle(Paint(token), null, new Rect(left, middle - thickness / 2, right - left, thickness), thickness / 2, thickness / 2);
    }

    // The handlers below only translate WPF events; tests call these directly.
    internal void PointerDown(double x)
    {
        if (!IsEnabled) return;
        _pointerDown = true;
        OnPointerDown(x);
    }

    internal void PointerMove(double? x)
    {
        if (IsEnabled) OnPointerMove(x);
    }

    internal void PointerUp()
    {
        if (!_pointerDown) return;
        _pointerDown = false;
        OnPointerUp();
    }

    /// <summary>Ends the drag without OnPointerUp.</summary>
    protected void Release()
    {
        _pointerDown = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        CaptureMouse();
        PointerDown(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => PointerMove(e.GetPosition(this).X);
    protected override void OnMouseEnter(MouseEventArgs e) => PointerMove(e.GetPosition(this).X);
    protected override void OnMouseLeave(MouseEventArgs e) => PointerMove(null);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        PointerUp();
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    /// <summary>Something else took the mouse, e.g. Alt+Tab: stay where the drag got to.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        PointerUp();
        if (!IsMouseOver) PointerMove(null);
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        Redraw();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Redraw();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Redraw();
    }
}
