using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The window of the engine tests: the video fills it, information goes in the title. The app itself uses Ui.MainWindow.
sealed class BareWindow : Window
{
    readonly VideoHost _video;
    readonly DispatcherTimer _titleTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public Player Player { get; }
    public VideoHost Video => _video;
    public BareKeys Commands { get; }

    public BareWindow(Player player)
    {
        Player = player;
        Commands = new BareKeys(player, Close);
        Title = "FramePlayer";
        (Width, Height) = (1600, 900);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Black;
        Focusable = true;
        Content = _video = new VideoHost(player);
        _video.Pressed += () => Focus();

        Loaded += (_, _) => Focus();
        PreviewKeyDown += (_, e) =>
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = Commands.KeyDown(key, Keyboard.Modifiers.HasFlag(ModifierKeys.Control), e.IsRepeat);
        };
        PreviewKeyUp += (_, e) => Commands.KeyUp(e.Key == Key.System ? e.SystemKey : e.Key);
        Deactivated += (_, _) => Commands.ReleaseAll();
        _titleTimer.Tick += (_, _) => UpdateTitle();
        _titleTimer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(
            (IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (message == Win32.WmMouseWheel) handled = _video.Wheel(w, l);
                return 0;
            });
    }

    void UpdateTitle()
    {
        if (Player.Index is not { } index || Player.Cache is not { } cache) return;
        int frame = Player.CurrentFrame;
        var (lo, hi) = cache.Window;
        Title = $"{index.Label(frame)}  |  frame {frame} / {index.Count}  |  cache [{lo}..{hi}] {(hi - lo + 1) * cache.BytesPerFrame / 1048576} MB" +
            $"  |  {(Player.Hdr ? "HDR" : "SDR")}  |  last step {Player.LastStepMs:F2} ms  |  misses {Player.Misses}" +
            $"  |  {(Player.IsPlaying ? "playing" : "paused")}, skipped {Player.Skipped}  |  {(!Player.HasAudio ? "no sound" : Player.Muted ? "muted" : $"volume {Player.Volume:P0}")}";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _titleTimer.Stop();
        Player.Dispose(); // stops drawing while the video window still exists
    }
}
