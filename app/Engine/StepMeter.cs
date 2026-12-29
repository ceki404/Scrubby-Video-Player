using System.Diagnostics;

namespace FramePlayer.Engine;

/// What a run of steps cost: every frame drawn with its times, and how many steps found their frame missing
/// from the buffer and had to wait for the decoder.
sealed class StepRun
{
    public readonly List<DrawnStep> Drawn = [];
    public int Misses, From, To;
    public double Seconds;

    public double Percentile95(Func<DrawnStep, double> value) =>
        Drawn.Select(value).Order().ElementAt((int)Math.Ceiling(Drawn.Count * 0.95) - 1);

    /// Average, 95th percentile and maximum, as the self-test prints them.
    public string Stats(Func<DrawnStep, double> value) =>
        $"{Drawn.Average(value),7:F2}{Percentile95(value),7:F2}{Drawn.Max(value),7:F2}";
}

/// Measures steps: used by the self-test and by the buffer test the user can run.
static class StepMeter
{
    /// Run 'steps' (which gives the player its commands) and record what was drawn until the last step is on
    /// screen. 'each' is called on the render thread for every frame drawn. One measurement at a time.
    public static StepRun Measure(Player player, Action steps, Action<DrawnStep>? each = null, double timeoutSeconds = 20)
    {
        var run = new StepRun { From = player.CurrentFrame };
        int missesBefore = player.Misses;
        player.StepDrawn = d => { run.Drawn.Add(d); each?.Invoke(d); };
        try
        {
            var clock = Stopwatch.StartNew();
            steps();
            var waiting = Stopwatch.StartNew();
            while (player.ShownFrame != player.CurrentFrame)
            {
                if (waiting.Elapsed.TotalSeconds > timeoutSeconds) throw new TimeoutException($"Waited {timeoutSeconds} s for the last step");
                Thread.Sleep(1);
            }
            run.Seconds = clock.Elapsed.TotalSeconds;
            Thread.Sleep(5); // the last StepDrawn call
        }
        finally { player.StepDrawn = null; }
        run.Misses = player.Misses - missesBefore;
        run.To = player.CurrentFrame;
        return run;
    }
}

/// Waits for evenly spaced moments: sleeps for most of the gap, spins for the last bit.
sealed class Pacer(double perSecond)
{
    long _next = Stopwatch.GetTimestamp();

    public void WaitNext()
    {
        _next += (long)(Stopwatch.Frequency / perSecond);
        while (true)
        {
            double ms = (_next - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency;
            if (ms <= 0) return;
            if (ms > 2) Thread.Sleep(1); else Thread.SpinWait(100);
        }
    }
}
