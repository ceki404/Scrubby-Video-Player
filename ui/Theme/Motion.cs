using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace FramePlayer.Ui;

/// <summary>
/// All movement goes through here, and there is little of it (DESIGN.md 12): fades of 120 ms and the switch, all
/// linear. A plain timer sets the property. WPF's own animations are not used: whenever its
/// animation clock starts or stops, the window waits up to 100 ms for WPF's drawing thread, and a step key with it.
/// </summary>
public static class Motion
{
    /// <param name="At">The value at a share (0 to 1) of the time.</param>
    private sealed record Running(DependencyObject Target, DependencyProperty Property, object End, int Ms, Action? Done, Func<double, object> At)
    {
        public long StartedAt { get; } = Stopwatch.GetTimestamp();
    }

    private static readonly List<Running> Active = [];
    private static readonly List<Action> Waiting = [];
    private static readonly DispatcherTimer Timer = NewTimer();
    private static bool _stepKeyHeld;

    /// <summary>Set while a step key is held: running animations jump to their end and none starts.</summary>
    public static bool StepKeyHeld
    {
        get => _stepKeyHeld;
        set
        {
            _stepKeyHeld = value;
            if (value) { FinishAll(); return; }
            foreach (var work in Waiting) Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, work);
            Waiting.Clear();
        }
    }

    /// <summary>Work on the lists that takes a millisecond or more: put off while a step key is held. True when it was.</summary>
    internal static bool PutOff(Action work)
    {
        if (_stepKeyHeld && !Waiting.Contains(work)) Waiting.Add(work);
        return _stepKeyHeld;
    }

    /// <summary>False when Windows "Animation effects" is off, or a step key is held.</summary>
    public static bool Enabled => !_stepKeyHeld && (Override ?? SystemParameters.ClientAreaAnimation);

    /// <summary>For tests and pictures: null = follow Windows.</summary>
    internal static bool? Override { get; set; }

    internal static int RunningCount => Active.Count;

    /// <summary>Moves a double or colour property to a value.</summary>
    public static void To(DependencyObject target, DependencyProperty property, object value, int ms, Action? done = null)
    {
        object from = target.GetValue(property);
        Stop(target, property);
        if (ms == 0 || Equals(from, value) || !Enabled)
        {
            target.SetValue(property, value);
            done?.Invoke();
            return;
        }
        Start(new Running(target, property, value, ms, done, share =>
            value is Color to ? Mix((Color)from, to, (float)share) : (double)from + ((double)value - (double)from) * share));
    }

    /// <summary>Where the property is or is on its way to.</summary>
    internal static object Goal(DependencyObject target, DependencyProperty property) =>
        Active.Find(r => r.Target == target && r.Property == property)?.End ?? target.GetValue(property);

    internal static bool IsRunning(DependencyObject target, DependencyProperty property) => Active.Exists(r => r.Target == target && r.Property == property);

    /// <summary>Drops a running animation; the property stays where it is.</summary>
    internal static void Stop(DependencyObject target, DependencyProperty property) =>
        Active.RemoveAll(r => r.Target == target && r.Property == property);

    /// <summary>Every fade there is takes this long (DESIGN.md 12), linear.</summary>
    public const int FadeMs = 120;

    /// <summary>The fade of tooltips, menus, drop-down lists, bubbles, notices and the question as they appear.</summary>
    public static void FadeIn(UIElement element)
    {
        element.Opacity = 0;
        To(element, UIElement.OpacityProperty, 1.0, FadeMs);
    }

    public static void FinishAll()
    {
        while (Active.Count > 0) Finish(Active[^1]);
    }

    private static void Finish(Running running)
    {
        Active.Remove(running);
        running.Target.SetValue(running.Property, running.End);
        running.Done?.Invoke();
    }

    private static void Start(Running running)
    {
        Active.Add(running);
        Timer.Start();
    }

    private static void Tick()
    {
        foreach (var running in Active.ToArray())
        {
            if (!Active.Contains(running)) continue; // ended by another one's Done
            double share = Stopwatch.GetElapsedTime(running.StartedAt).TotalMilliseconds / running.Ms;
            if (share >= 1) Finish(running);
            else running.Target.SetValue(running.Property, running.At(share));
        }
        if (Active.Count == 0) Timer.Stop();
    }

    private static DispatcherTimer NewTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) => Tick();
        return timer;
    }

    private static Color Mix(Color from, Color to, float share)
    {
        return Color.FromArgb(Part(from.A, to.A), Part(from.R, to.R), Part(from.G, to.G), Part(from.B, to.B));
        byte Part(byte a, byte b) => (byte)MathF.Round(a + (b - a) * share);
    }
}
