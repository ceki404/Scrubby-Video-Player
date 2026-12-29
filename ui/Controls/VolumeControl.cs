using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Mute button and volume slider with their rules.</summary>
public sealed class VolumeControl : StackPanel
{
    private double _volume = 1;
    private bool _muted, _hasSound = true;

    public VolumeControl()
    {
        Orientation = Orientation.Horizontal;
        Background = System.Windows.Media.Brushes.Transparent; // the wheel also works in the gap
        MuteButton = new IconButton { Action = PlayerAction.Mute };
        Slider = new VolumeSlider { Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Children.Add(MuteButton);
        Children.Add(Slider);
        MuteButton.Click += (_, _) => ToggleMute();
        Slider.ValueChanging += (_, value) => Choose(value);
        Show();
    }

    public IconButton MuteButton { get; }
    public VolumeSlider Slider { get; }

    /// <summary>The user changed volume or mute: read Volume and IsMuted. Not raised when they are set by code.</summary>
    public event EventHandler? VolumeChanged;

    /// <summary>0 to 1; kept while muted.</summary>
    public double Volume { get => _volume; set { _volume = Math.Clamp(value, 0, 1); Show(); } }
    public bool IsMuted { get => _muted; set { _muted = value; Show(); } }
    /// <summary>False for a video without sound: both parts are disabled.</summary>
    public bool HasSound { get => _hasSound; set { _hasSound = value; Show(); } }

    /// <summary>False on a narrow bar: only the Mute button stands there; wheel and keys still change the volume.</summary>
    public bool ShowsSlider
    {
        get => Slider.Visibility == Visibility.Visible;
        set => Slider.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The Mute key and button. Unmuting from 0 % sets 50 %.</summary>
    public void ToggleMute()
    {
        if (!_hasSound) return;
        bool silent = _muted || Percent == 0;
        if (silent && Percent == 0) _volume = 0.5;
        _muted = !silent;
        Show();
        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The volume keys and the wheel: 5 % up (+1) or down (-1).</summary>
    public void Step(int direction)
    {
        if (_hasSound) Choose(Math.Round(Math.Clamp(_volume + 0.05 * direction, 0, 1), 2));
    }

    private int Percent => (int)Math.Round(_volume * 100);

    private void Choose(double volume)
    {
        bool muted = _muted && volume <= _volume; // raising the volume unmutes
        if (volume == _volume && muted == _muted) return;
        (_volume, _muted) = (volume, muted);
        Show();
        VolumeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Show()
    {
        Slider.Value = _volume;
        Slider.IsMuted = _muted;
        Slider.IsEnabled = MuteButton.IsEnabled = _hasSound;
        MuteButton.Icon = _muted || Percent == 0 ? "speaker-muted" : Percent < 50 ? "speaker-low" : "speaker-high";
        MuteButton.Label = !_hasSound ? "This video has no sound" : _muted || Percent == 0 ? "Unmute" : "Mute";
        MuteButton.Toggled = _muted || Percent == 0;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Step(Math.Sign(e.Delta));
        e.Handled = true;
    }
}
