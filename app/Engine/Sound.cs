using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace FramePlayer.Engine;

/// The sound of one open file, and the clock that playback follows: the position the sound device has
/// really played. Without sound (no usable track, no device) the clock simply runs.
///
/// The sound can go round (repeat, loop range): on reaching one file time it carries on at an earlier one,
/// without a gap, and the clock goes round with it at the very sample. See SetWraps.
///
/// Threads: Start, Stop, Time and Gain may be used from any thread and return at once. The "sound" thread
/// owns the device; the "sound reader" thread decodes about a second ahead, so that a slow disk is not
/// heard. All shared state is guarded by _gate, which is never held during device or file calls.
sealed class Sound : IDisposable
{
    const double RampSeconds = 0.005; // every change of volume is spread over this time; a sudden one clicks
    const double ShortLap = 0.1;      // a stretch that comes round more often than ten times a second would only buzz: it stays silent

    readonly SoundReader? _reader;
    readonly Thread? _device, _decoder;
    readonly AutoResetEvent _wake = new(false);
    readonly object _gate = new();
    volatile float _gain = 1;

    // guarded by _gate
    bool _on, _stop, _deviceChanged;
    int _run;               // counts Starts
    double _clockTime;      // the clock's reading ...
    long _clockAt;          // ... at this Stopwatch time, 0 = the clock stands still
    int _readRun;           // counts requests to the reader
    double _readFrom;
    // The reading is the file time as long as the sound has not gone round; after that it simply counts on.
    (double At, double To)[] _wraps = []; // on reaching file time At the sound carries on at To; in the order of At
    int _wrapsVersion;
    readonly Queue<(double At, double To)> _turns = new(); // decoded but not heard yet: at the reading At the file time is To
    double _lapAt, _lapTime; // the stretch being heard began at the reading _lapAt, which was file time _lapTime
    int _laps;               // turns since Start
    bool _free;              // nothing is played: the clock runs by itself, and turns by itself
    double _readHead;        // file time of the next sample the reader will deliver
    float[] _ring = [];     // decoded samples waiting for the device, interleaved stereo
    int _ringStart, _ringCount; // in samples per channel

    // sound thread only
    float _level, _target, _step; // gain of the last sample written, where it is going, change per sample
    float[] _piece = [];

    /// Times the device ran dry, for the tests. / The last device problem. / What plays where.
    public volatile int Underruns;
    public volatile string? Trouble;
    public volatile string Output = "no output device used yet";
    public string Track => _reader?.Description ?? "none";

    public Sound(string path)
    {
        _reader = SoundReader.Open(path);
        if (_reader == null) return;
        _device = new Thread(RunDevice) { IsBackground = true, Name = "sound" };
        _decoder = new Thread(RunReader) { IsBackground = true, Name = "sound reader", Priority = ThreadPriority.AboveNormal };
        _device.Start();
        _decoder.Start();
    }

    public bool HasAudio => _reader != null;

    /// Factor applied to the samples, 0 to 1. Changes are ramped.
    public float Gain { set => _gain = value; }

    /// Play from this file time. The clock stands there until the first sample is heard.
    public void Start(double time)
    {
        lock (_gate)
        {
            (_on, _clockTime, _clockAt) = (true, time, _reader == null ? Stopwatch.GetTimestamp() : 0);
            (_lapAt, _lapTime, _laps, _free) = (time, time, 0, _reader == null);
            _turns.Clear();
            _run++;
            Monitor.PulseAll(_gate);
        }
    }

    /// The clock stops now; the sound as soon as the device's small buffer has run out.
    public void Stop()
    {
        lock (_gate)
        {
            Settle(Stopwatch.GetTimestamp());
            (_on, _clockAt) = (false, 0);
            Monitor.PulseAll(_gate);
        }
        _wake.Set();
    }

    /// File time at a Stopwatch time close to now. running = false while the device is still starting.
    public double Time(long now, out bool running) => Time(now, out running, out _, out _);

    /// laps = how often the sound has gone round since Start; lapFrom = the file time the last turn went to.
    public double Time(long now, out bool running, out int laps, out double lapFrom)
    {
        lock (_gate)
        {
            running = _clockAt != 0;
            double time = TimeAt(now);
            (laps, lapFrom) = (_laps, _lapTime);
            return time;
        }
    }

    /// Where the sound goes round: on reaching file time At it carries on at To (At later than To), in the order
    /// of At. The first one that lies ahead counts; sound started behind all of them plays on. Can be changed
    /// while playing. False if sound already decoded ahead does not fit the new rules (or the device is only
    /// just starting): nothing has changed then, and the caller stops and starts the sound afresh.
    public bool SetWraps((double At, double To)[] wraps)
    {
        lock (_gate)
        {
            if (wraps.AsSpan().SequenceEqual(_wraps)) return true;
            long now = Stopwatch.GetTimestamp();
            if (_on && !_free)
            {
                if (_clockAt == 0 || _turns.Count > 0 || Next(wraps, TimeAt(now)) is { } first && first.At <= _readHead + 0.001) return false;
            }
            else if (_on) Settle(now); // the clock turns by the new rules from where it is now
            (_wraps, _wrapsVersion) = (wraps, _wrapsVersion + 1);
            return true;
        }
    }

    /// The first turn that lies more than 'ahead' seconds after a file time.
    static (double At, double To)? Next((double At, double To)[] wraps, double time, double ahead = 0.0001)
    {
        foreach (var wrap in wraps)
            if (wrap.At > time + ahead && wrap.At - wrap.To > 0.001) return wrap;
        return null;
    }

    /// Called under _gate. Follows the turns that have been reached by now.
    double TimeAt(long now)
    {
        double reading = _clockAt == 0 ? _clockTime : _clockTime + (now - _clockAt) / (double)Stopwatch.Frequency;
        while (true)
        {
            (double At, double To)? turn = !_free ? (_turns.Count > 0 ? _turns.Peek() : null)
                : Next(_wraps, _lapTime) is { } wrap ? (_lapAt + wrap.At - _lapTime, wrap.To) : null;
            if (turn is not { } next || reading < next.At) break;
            if (!_free) _turns.Dequeue();
            (_lapAt, _lapTime) = next;
            _laps++;
        }
        return _lapTime + Math.Max(0, reading - _lapAt); // the device may correct the clock backwards a little
    }

    /// Called under _gate: from now on the reading is the file time again, as after Start. Returns it.
    double Settle(long now)
    {
        double time = TimeAt(now);
        (_clockTime, _lapAt, _lapTime) = (time, time, time);
        if (_clockAt != 0) _clockAt = now;
        _turns.Clear();
        return time;
    }

    /// Called under _gate.
    bool Wanted(int run) => _on && _run == run && !_stop;

    /// Tests: as if Windows had reported another default device.
    internal void DeviceChanged() { lock (_gate) { _deviceChanged = true; Monitor.PulseAll(_gate); } _wake.Set(); }

    // ---- sound thread ----

    void RunDevice()
    {
        Native.UseAudioPriority();
        MMDeviceEnumerator? devices = null;
        var watcher = new DefaultDeviceWatcher(DeviceChanged);
        bool watching = false;
        SoundOutput? output = null;
        int done = 0;
        while (true)
        {
            int run;
            lock (_gate)
            {
                while (!_stop && (!_on || _run == done)) Monitor.Wait(_gate);
                if (_stop) break;
                run = _run;
            }
            while (true)
            {
                double from;
                bool fresh;
                lock (_gate)
                {
                    if (!Wanted(run)) break;
                    (fresh, _deviceChanged) = (_deviceChanged, false);
                }
                try
                {
                    devices ??= new MMDeviceEnumerator();
                    if (!watching) watching = devices.RegisterEndpointNotificationCallback(watcher) == 0;
                    if (fresh) { output?.Dispose(); output = null; }
                    output ??= SoundOutput.Open(devices);
                    if (output != null)
                    {
                        Output = output.Description;
                        // On a second device the sound carries on where the clock is by now.
                        lock (_gate)
                        {
                            if (!Wanted(run)) break;
                            from = Settle(Stopwatch.GetTimestamp());
                            (_clockAt, _free) = (0, false);
                        }
                        Play(output, run, from);
                        continue;
                    }
                    Output = "no output device";
                }
                catch (Exception e) // the device is gone or refuses: never a reason to stop the video
                {
                    Trouble = e.Message;
                    try { output?.Dispose(); } catch (Exception) { }
                    output = null;
                }
                lock (_gate)
                {
                    if (Wanted(run) && !_free) // carry on in silence; what was decoded ahead will not be heard
                    {
                        long now = Stopwatch.GetTimestamp();
                        Settle(now);
                        (_clockAt, _free) = (now, true);
                    }
                    if (Wanted(run) && !_deviceChanged) Monitor.Wait(_gate, 1000);          // and try again now and then
                }
            }
            done = run;
        }
        if (watching) devices!.UnregisterEndpointNotificationCallback(watcher);
        try { output?.Dispose(); } catch (Exception) { }
        devices?.Dispose();
    }

    /// Plays until the run is over or the default device changes, and fades out.
    void Play(SoundOutput output, int run, double from)
    {
        lock (_gate)
        {
            if (_ring.Length != output.Rate * 2) _ring = new float[output.Rate * 2]; // one second
            (_readFrom, _readHead, _ringStart, _ringCount) = (from, from, 0, 0);
            _turns.Clear();
            _readRun++;
            Monitor.PulseAll(_gate);
            while (Wanted(run) && _ringCount < output.BufferFrames) Monitor.Wait(_gate);
            if (!Wanted(run)) return;
        }
        (_level, _target) = (0, 0);
        Write(output, output.BufferFrames, false);
        output.Start();
        WaitHandle[] signals = [output.Ready, _wake];
        bool over = false;
        while (true)
        {
            if (WaitHandle.WaitAny(signals, 1000) == WaitHandle.WaitTimeout) throw new TimeoutException("The sound device stopped taking samples.");
            int padding = output.Padding;
            lock (_gate) over |= !Wanted(run) || _deviceChanged;
            if (over && _level == 0)
            {
                if (padding > 0) continue;
                output.Stop();
                return;
            }
            if (!over)
            {
                if (padding == 0) Underruns++;
                double played = output.Played(out long when);
                lock (_gate) if (played > 0 && Wanted(run)) (_clockTime, _clockAt) = (from + played, when);
            }
            Write(output, output.BufferFrames - padding, over);
        }
    }

    /// Hand the device up to this many samples. If the reader is late there are fewer: the clock then waits,
    /// so that sound and picture stay together.
    void Write(SoundOutput output, int count, bool fadeOut)
    {
        if (_piece.Length < output.BufferFrames * 2) _piece = new float[output.BufferFrames * 2];
        lock (_gate)
        {
            if (fadeOut && _ringCount == 0) _level = 0; // nothing left to fade
            count = Math.Min(count, _ringCount);
            for (int i = 0; i < count * 2; i++) _piece[i] = _ring[(_ringStart * 2 + i) % _ring.Length];
            _ringStart = (_ringStart + count) % (_ring.Length / 2);
            _ringCount -= count;
            Monitor.PulseAll(_gate);
        }
        if (count == 0) return;
        float target = fadeOut ? 0 : _gain;
        if (target != _target) (_target, _step) = (target, (float)((target - _level) / (RampSeconds * output.Rate)));
        for (int i = 0; i < count; i++)
        {
            _level = Math.Abs(_target - _level) <= Math.Abs(_step) ? _target : _level + _step;
            _piece[i * 2] *= _level;
            _piece[i * 2 + 1] *= _level;
        }
        output.Write(_piece, count);
    }

    // ---- reader thread ----

    void RunReader()
    {
        float[] block = [];
        int run = 0, fadeIn = 0;
        long position = 0, lapStart = 0; // samples delivered in this run; where the stretch being read began ...
        double lapTime = 0;              // ... and its file time
        bool silent = false, again = false;
        while (true)
        {
            double from;
            bool seek;
            int rate, version;
            (double At, double To)? wrap;
            lock (_gate)
            {
                while (!_stop && (_readRun == 0 || !_on || _free || _readRun == run && _ring.Length / 2 - _ringCount < _ring.Length / 100)) Monitor.Wait(_gate);
                if (_stop) return;
                (seek, run, from, rate, version) = (_readRun != run, _readRun, _readFrom, _ring.Length / 2, _wrapsVersion);
                if (seek) (position, lapStart, lapTime, silent, fadeIn) = (0, 0, from, false, 0);
                else if (again) (seek, from) = (true, lapTime + (position - lapStart) / (double)rate); // what was read last was not used
                // The turn that has just been reached to the sample is still the next one.
                wrap = Next(_wraps, lapTime + (position - lapStart) / (double)rate, -1.0 / rate);
            }
            again = false;
            int size = rate / 100, ramp = (int)(RampSeconds * rate);
            if (block.Length != size * 4) block = new float[size * 4];
            long left = wrap is { } w ? lapStart + (long)Math.Round((w.At - lapTime) * rate) - position : long.MaxValue;
            if (left <= 0)
            {
                // The sound goes round here: the next sample comes from the other place.
                var turn = wrap!.Value;
                lock (_gate)
                {
                    if (_readRun != run || _wrapsVersion != version) continue;
                    _turns.Enqueue((_readFrom + position / (double)rate, turn.To));
                    _readHead = turn.To;
                }
                (lapStart, lapTime, silent, fadeIn) = (position, turn.To, turn.At - turn.To < ShortLap, ramp);
                if (!silent) _reader!.Seek(turn.To, rate);
                continue;
            }
            if (seek && !silent) _reader!.Seek(from, rate);
            // The last piece before a turn is read in one go, so that it is long enough to fade out in.
            int count = (int)Math.Min(left < size * 2 ? left : size, size * 2);
            Span<float> piece = block.AsSpan(0, count * 2);
            if (silent) piece.Clear(); else _reader!.Read(piece);
            // A turn must not click: the sound fades out before it and in again after it.
            for (int i = 0; i < count && fadeIn > 0 && !silent; i++, fadeIn--)
            {
                piece[i * 2] *= 1 - fadeIn / (float)ramp;
                piece[i * 2 + 1] *= 1 - fadeIn / (float)ramp;
            }
            for (int i = Math.Max(0, count - ramp); i < count && left == count && !silent; i++)
            {
                piece[i * 2] *= (count - 1 - i) / (float)ramp;
                piece[i * 2 + 1] *= (count - 1 - i) / (float)ramp;
            }
            lock (_gate)
            {
                if (_readRun != run) continue; // overtaken by another Start
                if (_wrapsVersion != version) { again = true; continue; } // the rules changed meanwhile: decide again
                int end = (_ringStart + _ringCount) * 2;
                for (int i = 0; i < piece.Length; i++) _ring[(end + i) % _ring.Length] = piece[i];
                _ringCount += count;
                position += count;
                _readHead = lapTime + (position - lapStart) / (double)rate;
                Monitor.PulseAll(_gate);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate) { (_stop, _on) = (true, false); Monitor.PulseAll(_gate); }
        _wake.Set();
        _device?.Join(3000); // a device driver that hangs must not take the player with it
        _decoder?.Join();
        _reader?.Dispose();
    }
}
