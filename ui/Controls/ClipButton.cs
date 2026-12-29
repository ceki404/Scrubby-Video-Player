using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The Save clip button (DESIGN.md 4.7). While a clip is being saved it shows a progress ring with a small stop
/// square in place of its icon, and a click cancels. The ring is drawn anew when the whole per cent changes, at most
/// four times a second; it is not an animation.
/// </summary>
public sealed class ClipButton : IconButton
{
    private const int RedrawMs = 250;
    private const double Radius = 9, Line = 2, StopSize = 12;

    private static readonly DependencyProperty RingTrackProperty = DependencyProperty.Register("RingTrack", typeof(Brush), typeof(ClipButton), new PropertyMetadata(null, (d, _) => ((ClipButton)d).Draw()));
    private static readonly DependencyProperty RingDoneProperty = DependencyProperty.Register("RingDone", typeof(Brush), typeof(ClipButton), new PropertyMetadata(null, (d, _) => ((ClipButton)d).Draw()));

    private readonly DrawingVisual _ring = new();
    private readonly DispatcherTimer _later = new();
    private double? _progress;
    private int _shown = -1;
    private long _drawnAt;

    public ClipButton()
    {
        SetResourceReference(StyleProperty, "icon-button"); // a derived class gets no style by itself
        Icon = "save-clip";
        Action = PlayerAction.SaveClip;
        AddVisualChild(_ring);
        SetResourceReference(RingTrackProperty, "track");
        SetResourceReference(RingDoneProperty, "text");
        _later.Tick += (_, _) => ShowNow();
    }

    /// <summary>The ring shows another per cent, or the saving began or ended: time for a new tooltip.</summary>
    public event EventHandler? PercentShown;

    /// <summary>Null = no clip is being saved; otherwise the share that is done, 0 to 1.</summary>
    public double? Progress
    {
        get => _progress;
        set
        {
            bool was = IsSaving;
            _progress = value is { } share ? Math.Clamp(double.IsNaN(share) ? 0 : share, 0, 1) : null;
            if (IsSaving != was)
            {
                Icon = IsSaving ? null : "save-clip";
                ShowNow(); // beginning and end are shown at once
                return;
            }
            if (!IsSaving || Percent == _shown) return;
            long wait = RedrawMs - (Environment.TickCount64 - _drawnAt);
            if (wait <= 0) ShowNow();
            else if (!_later.IsEnabled)
            {
                _later.Interval = TimeSpan.FromMilliseconds(wait);
                _later.Start();
            }
        }
    }

    public bool IsSaving => _progress != null;

    /// <summary>The whole per cent of the newest Progress.</summary>
    public int Percent => (int)Math.Floor((_progress ?? 0) * 100);

    /// <summary>The per cent the ring and the tooltip show now; -1 while no clip is being saved.</summary>
    public int ShownPercent => _shown;

    /// <summary>For the tests: how often the ring was drawn.</summary>
    internal int Drawings { get; private set; }
    internal Rect RingBounds => _ring.ContentBounds;

    protected override int VisualChildrenCount => base.VisualChildrenCount + 1;
    protected override Visual GetVisualChild(int index) => index < base.VisualChildrenCount ? base.GetVisualChild(index) : _ring; // above the fills

    private void ShowNow()
    {
        _later.Stop();
        _drawnAt = Environment.TickCount64;
        _shown = IsSaving ? Percent : -1;
        Draw();
        PercentShown?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Full circle in "track", the done share in "text" from 12 o'clock clockwise, the stop square inside.</summary>
    private void Draw()
    {
        using var dc = _ring.RenderOpen();
        if (!IsSaving || GetValue(RingTrackProperty) is not Brush track || GetValue(RingDoneProperty) is not Brush done) return;
        Drawings++;
        var centre = new Point(Metrics.IconButton / 2, Metrics.IconButton / 2);
        dc.DrawEllipse(null, new Pen(track, Line), centre, Radius, Radius);
        double share = _shown / 100.0;
        if (share >= 1) dc.DrawEllipse(null, new Pen(done, Line), centre, Radius, Radius);
        else if (share > 0)
        {
            double angle = share * 2 * Math.PI;
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(new Point(centre.X, centre.Y - Radius), false, false);
                path.ArcTo(new Point(centre.X + Radius * Math.Sin(angle), centre.Y - Radius * Math.Cos(angle)), new Size(Radius, Radius), 0, share > 0.5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(done, Line), arc);
        }
        // The icon "stop", the whole drawing scaled from its 20 grid to 12.
        double scale = StopSize / Metrics.IconSize;
        dc.PushTransform(new TranslateTransform(centre.X - StopSize / 2, centre.Y - StopSize / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(done, new Pen(done, 1.5) { LineJoin = PenLineJoin.Round }, Theme.Icon("stop"));
        dc.Pop();
        dc.Pop();
    }
}
