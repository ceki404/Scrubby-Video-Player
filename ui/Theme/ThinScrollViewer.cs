using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FramePlayer.Ui;

/// <summary>Shows a thin bar over the content only while the pointer is over it or it is scrolling.</summary>
public sealed class ThinScrollViewer : ScrollViewer
{
    public static readonly DependencyProperty IsScrollingProperty =
        DependencyProperty.Register(nameof(IsScrolling), typeof(bool), typeof(ThinScrollViewer), new PropertyMetadata(false));

    private readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(800) };

    public ThinScrollViewer() => _quiet.Tick += (_, _) =>
    {
        _quiet.Stop();
        IsScrolling = false;
    };

    public bool IsScrolling { get => (bool)GetValue(IsScrollingProperty); private set => SetValue(IsScrollingProperty, value); }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);
        if (e.VerticalChange == 0 || e.OriginalSource != this) return;
        IsScrolling = true;
        _quiet.Stop();
        _quiet.Start();
    }
}
