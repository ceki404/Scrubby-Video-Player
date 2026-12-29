using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace FramePlayer.Testing;

/// Records what the default output device is really given to play, together with the time of every sample.
sealed class Loopback : IDisposable
{
    readonly MMDevice _device;
    readonly AudioClient _client;
    readonly Thread _thread;
    readonly List<(long At, float[] Left, bool Gap, long Position)> _pieces = []; // Stopwatch time of the first sample
    volatile bool _stop;

    public int Rate { get; }
    public string Description => $"{_device.FriendlyName}, {_client.MixFormat}";

    public Loopback()
    {
        using var devices = new MMDeviceEnumerator();
        _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        _client = _device.AudioClient;
        Rate = _client.MixFormat.SampleRate;
        _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback, 5_000_000, 0, _client.MixFormat, Guid.Empty);
        _client.Start();
        _thread = new Thread(Record) { IsBackground = true, Name = "loopback" };
        _thread.Start();
    }

    void Record()
    {
        int channels = _client.MixFormat.Channels;
        if (_client.MixFormat.BitsPerSample != 32) throw new NotSupportedException("The device does not mix in 32-bit float.");
        using AudioCaptureClient capture = _client.AudioCaptureClient;
        while (!_stop)
        {
            Thread.Sleep(5);
            while (capture.GetNextPacketSize() > 0)
            {
                IntPtr data = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags, out long position, out long at);
                var all = new float[frames * channels];
                if (!flags.HasFlag(AudioClientBufferFlags.Silent)) Marshal.Copy(data, all, 0, all.Length);
                capture.ReleaseBuffer(frames);
                var left = new float[frames];
                for (int i = 0; i < frames; i++) left[i] = all[i * channels];
                lock (_pieces) _pieces.Add(((long)(at * (Stopwatch.Frequency / 1e7)), left, flags.HasFlag(AudioClientBufferFlags.DataDiscontinuity), position));
            }
        }
    }

    /// The samples between two Stopwatch times. The device sends nothing while nobody plays: that is silence.
    public float[] Between(long from, long to)
    {
        Thread.Sleep(150); // let it arrive
        double perTick = Rate / (double)Stopwatch.Frequency;
        var samples = new float[(int)((to - from) * perTick)];
        long next = long.MinValue, nextPosition = -1;
        lock (_pieces)
            foreach (var (at, left, _, position) in _pieces)
            {
                long start = (long)Math.Round((at - from) * perTick);
                // The stamps wobble, now and then by more than 5 ms. The device's sample count tells which packets follow each other.
                if (position == nextPosition && Math.Abs(start - next) < Rate / 20) start = next;
                (next, nextPosition) = (start + left.Length, position + left.Length);
                for (long i = Math.Max(0, start); i < Math.Min(next, samples.Length); i++) samples[i] = left[i - start];
            }
        return samples;
    }

    /// Packets that do not follow the one before, by the device's own sample count: sound the recorder
    /// itself has lost. And how far its time stamps wobble.
    public string Holes
    {
        get
        {
            lock (_pieces)
            {
                var pairs = _pieces.Zip(_pieces.Skip(1), (a, b) => (
                    Lost: b.Position - a.Position - a.Left.Length,
                    StampOff: Math.Abs((b.At - a.At) * 1000.0 / Stopwatch.Frequency - a.Left.Length * 1000.0 / Rate))).ToList();
                var lost = pairs.Where(p => p.Lost != 0).ToList();
                return $"{lost.Count} holes{(lost.Count > 0 ? $" ({string.Join(", ", lost.Select(p => p.Lost))} samples)" : "")}, "
                    + $"time stamps off by up to {pairs.Where(p => p.StampOff < 50).Select(p => p.StampOff).DefaultIfEmpty().Max():F1} ms";
            }
        }
    }

    /// The recorder's own packets next to a moment, to tell a click in the sound from a hole in the recording.
    public string PiecesAround(long at)
    {
        lock (_pieces)
        {
            int i = Math.Max(0, _pieces.FindLastIndex(p => p.At <= at));
            double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;
            return "recorded packets, start from here/length in ms: " + string.Join(", ", _pieces.Skip(Math.Max(0, i - 2)).Take(5)
                .Select(p => $"{Ms(at, p.At):F2}/{p.Left.Length * 1000.0 / Rate:F2}{(p.Gap ? " DISCONTINUITY" : "")}"));
        }
    }

    /// Where the test clips' 1760 Hz beeps begin, in seconds from the first sample: the moments at which its
    /// strength in a 5 ms window passes half of the full strength.
    public List<double> Beeps(float[] samples)
    {
        int window = Rate / 200, step = Rate / 4000;
        var strength = new List<double>();
        for (int s = 0; s + window <= samples.Length; s += step)
        {
            double re = 0, im = 0;
            for (int i = 0; i < window; i++)
            {
                double angle = 2 * Math.PI * 1760 * i / Rate;
                re += samples[s + i] * Math.Cos(angle);
                im += samples[s + i] * Math.Sin(angle);
            }
            strength.Add(Math.Sqrt(re * re + im * im));
        }
        double half = strength.DefaultIfEmpty(0).Max() / 2;
        var beeps = new List<double>();
        for (int i = 1; i < strength.Count; i++)
        {
            double at = (i * step + window / 2.0) / Rate;
            if (strength[i - 1] < half && strength[i] >= half && (beeps.Count == 0 || at - beeps[^1] > 0.1)) beeps.Add(at);
        }
        return beeps;
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join();
        _client.Dispose();
        _device.Dispose();
    }
}
