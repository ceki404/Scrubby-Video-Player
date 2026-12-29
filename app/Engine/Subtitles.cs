using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FramePlayer.Engine;

/// Subtitle text as a texture, ready to draw: premultiplied alpha, laid out for a video area of AreaW x AreaH.
/// Pad = pixels around the text that hold only outline and shadow.
sealed record SubtitlePicture(ID3D11Texture2D Texture, ID3D11ShaderResourceView View, int Width, int Height, int Pad, int AreaW, int AreaH) : IDisposable
{
    public void Dispose() { View.Dispose(); Texture.Dispose(); }
}

/// The subtitles of the open video: which tracks there are, the cues of the chosen one, and the picture
/// that belongs on a frame.
///
/// Threads. The render thread only calls At, which takes no lock and waits for nothing: it looks into a
/// small ready-made table (_shown) of "from this time to that time, draw this picture". The table is made
/// by the subtitle thread, which does the lookups, the text layout, the drawing of the text and the upload
/// to the graphics card, for the time on screen and for the subtitles just before and after it, so that a
/// step onto a new subtitle normally finds it ready. When it is not, the frame is drawn without, and
/// again a moment later with it. Tracks are listed and read on threads of their own.
sealed class Subtitles : IDisposable
{
    const int Kept = 10; // pictures kept ready, the ones in use included

    /// Ready-made answers for the render thread. Times are the video's own clock in microseconds.
    sealed record Table((long From, long To, SubtitlePicture? Picture)[] Parts)
    {
        public SubtitlePicture? At(long time)
        {
            foreach (var (from, to, picture) in Parts)
                if (from <= time && time < to) return picture;
            return null;
        }
    }

    static readonly Table Nothing = new([]);

    readonly ID3D11Device _device;
    readonly Action _redraw, _changed;
    readonly Action<Action> _onRenderThread;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<SubtitlePicture> _retired = new();
    readonly object _lock = new();

    // guarded by _lock
    string? _video;
    List<SubtitleTrack> _tracks = [];
    bool _listed;                       // the tracks of _video have been looked up
    SubtitleTrack? _selected;
    SubtitleCues? _cues;
    SubtitleLoadState _state;
    CancellationTokenSource _reading = new(); // cancelled when the video or the track changes
    bool _on = true;
    long _delay;
    int _settings;                      // counts changes of all the above
    volatile bool _stop;
    volatile bool _active;              // a track is chosen and subtitles are on: only then is there work per frame

    volatile Table _shown = Nothing;

    // written by the render thread
    long _time = long.MinValue;         // of the frame on screen
    long _videoStart;                   // time of the video's first frame: where a subtitle file's clock begins
    volatile int _areaW, _areaH;
    volatile SubtitlePicture? _answer;  // what At said last ...
    long _answerTime = long.MinValue;   // ... and for which time (written after _answer)

    // Counters. _inputs: everything that can change what should be shown; _done: the value the subtitle thread has worked off.
    long _inputs, _done;
    internal int Released; // pictures given back to the graphics card
    internal int Asked, ReadyAtOnce, Made; // frames drawn / of those, with a subtitle picture on their very first draw / pictures drawn from text: for the tests
    internal bool Showing => _answer != null; // the last draw had a subtitle on it
    internal double DrawMs, UploadMs;   // time spent drawing text / handing pictures to the graphics card, in all
    internal string Font = "";

    /// redraw: ask the render thread to draw the frame again. onRenderThread: run something there.
    /// changed: the track list, the choice or the state of reading is different.
    public Subtitles(ID3D11Device device, Action redraw, Action<Action> onRenderThread, Action changed)
    {
        (_device, _redraw, _onRenderThread, _changed) = (device, redraw, onRenderThread, changed);
        _thread = new Thread(Work) { IsBackground = true, Name = "subtitles" };
        _thread.SetApartmentState(ApartmentState.STA); // WPF text layout wants it
        _thread.Start();
    }

    // ---- render thread ----

    /// The picture for the frame with this time in a video area of this size, or null. Never waits. A
    /// picture made for another area size is still returned (the renderer scales it) until the new one is there.
    public SubtitlePicture? At(long time, long videoStart, int areaW, int areaH)
    {
        if (time != _time || videoStart != _videoStart || areaW != _areaW || areaH != _areaH)
        {
            Volatile.Write(ref _videoStart, videoStart);
            Volatile.Write(ref _time, time);
            (_areaW, _areaH) = (areaW, areaH);
            if (_active) Wake();
        }
        bool first = time != _answerTime;
        SubtitlePicture? picture = _shown.At(time);
        _answer = picture;
        Volatile.Write(ref _answerTime, time);
        if (first) Asked++;
        if (first && picture != null) ReadyAtOnce++;
        return picture;
    }

    void Wake()
    {
        Interlocked.Increment(ref _inputs);
        _wake.Set();
    }

    // ---- settings, from any thread ----

    public IReadOnlyList<SubtitleTrack> Tracks { get { lock (_lock) return _tracks; } }
    public bool Listed { get { lock (_lock) return _listed; } }
    public SubtitleTrack? Selected { get { lock (_lock) return _selected; } }
    public SubtitleLoadState State { get { lock (_lock) return _state; } }
    internal SubtitleCues? Cues { get { lock (_lock) return _cues; } }

    public bool On
    {
        get { lock (_lock) return _on; }
        set { lock (_lock) { if (value == _on) return; _on = value; Changed(); } _redraw(); }
    }

    public long DelayUs
    {
        get { lock (_lock) return _delay; }
        set { lock (_lock) { if (value == _delay) return; _delay = value; Changed(); } _redraw(); }
    }

    /// Called under _lock after a setting changed: what was prepared for the old setting must not be drawn any more.
    /// (The redraw that takes it off the screen is asked for outside the lock.)
    void Changed()
    {
        _settings++;
        _shown = Nothing;
        _active = _on && _cues != null;
        Wake();
    }

    /// Another video is open (null: none). Its tracks are listed in the background; no track is chosen, the delay is 0.
    public void SetVideo(string? path)
    {
        CancellationToken cancel;
        lock (_lock)
        {
            _reading.Cancel();
            _reading = new CancellationTokenSource();
            cancel = _reading.Token;
            (_video, _tracks, _listed, _selected, _cues, _state, _delay) = (path, [], false, null, null, SubtitleLoadState.None, 0);
            Volatile.Write(ref _time, long.MinValue);
            Changed();
        }
        _changed();
        if (path == null) return;
        new Thread(() =>
        {
            List<SubtitleTrack> found;
            try { found = SubtitleReader.List(path, cancel); }
            catch (Exception) { found = []; } // a file that cannot be looked into has no subtitles
            lock (_lock)
            {
                if (cancel.IsCancellationRequested) return;
                _tracks = [.. found, .. _tracks.Where(t => !found.Contains(t))]; // files added by hand meanwhile stay
                _listed = true;
            }
            _changed();
        }) { IsBackground = true, Name = "subtitle list" }.Start();
    }

    /// Offer a subtitle file from anywhere as a track of the open video. Null if no video is open.
    public SubtitleTrack? AddFile(string file)
    {
        SubtitleTrack track;
        lock (_lock)
        {
            if (_video == null) return null;
            track = SubtitleReader.External(file, _video);
            if (_tracks.Contains(track)) return track;
            _tracks = [.. _tracks, track];
        }
        _changed();
        return track;
    }

    /// The track to show when the viewer has not chosen: a subtitle file first, else the first text track in the video.
    public SubtitleTrack? Default
    {
        get { lock (_lock) return _tracks.FirstOrDefault(t => t.External) ?? _tracks.FirstOrDefault(t => t.Supported); }
    }

    /// Show this track (null or one that cannot be shown: none). Its cues are read in the background and
    /// show up as they come.
    public void Select(SubtitleTrack? track)
    {
        if (track is { Supported: false }) track = null;
        lock (_lock)
        {
            if (track == _selected || _video == null) return;
            _reading.Cancel();
            _reading = new CancellationTokenSource();
            (_selected, _cues, _state) = (track, null, SubtitleLoadState.None);
            if (track != null)
            {
                var cues = _cues = new SubtitleCues();
                _state = SubtitleLoadState.Loading;
                CancellationToken cancel = _reading.Token;
                string file = track.FilePath ?? _video;
                long time = Volatile.Read(ref _time), near = time == long.MinValue ? 0 : time - Shift;
                new Thread(() => Read(file, track, near, cues, cancel)) { IsBackground = true, Name = "subtitle reader", Priority = ThreadPriority.BelowNormal }.Start();
            }
            Changed();
        }
        _redraw();
        _changed();
    }

    /// How much later than its own time a cue shows on the video's clock.
    long Shift => _delay + (_selected is { External: true } ? Volatile.Read(ref _videoStart) : 0);

    void Read(string file, SubtitleTrack track, long near, SubtitleCues cues, CancellationToken cancel)
    {
        SubtitleLoadState end = SubtitleLoadState.Ready;
        try
        {
            SubtitleReader.Read(file, track.Stream, track.Language, near, cue =>
            {
                cues.Add(cue);
                // Only a cue near the frame on screen changes what is prepared; the rest is found when the viewer gets there.
                // Without the lock, so not exact, and it need not be: this low thread must not hold what others wait for.
                long time = Volatile.Read(ref _time), shift = Shift;
                if (time != long.MinValue && cue.Start + shift < time + 60_000_000 && cue.End + shift > time - 60_000_000) Wake();
            }, cancel);
        }
        catch (Exception) { end = SubtitleLoadState.Failed; } // a damaged track: what was read stays
        lock (_lock)
        {
            if (cancel.IsCancellationRequested) return;
            _state = end;
            Wake();
        }
        _changed();
    }

    // ---- the subtitle thread ----

    /// Whether everything asked for so far has been worked off: what the render thread finds now is final.
    internal bool Settled => Interlocked.Read(ref _done) == Interlocked.Read(ref _inputs);

    void Work()
    {
        var raster = new SubtitleRaster();
        Font = raster.Font;
        var ready = new List<(string Text, SubtitlePicture Picture)>(); // most recently used last
        while (true)
        {
            _wake.WaitOne();
            if (_stop) break;
            long inputs = Interlocked.Read(ref _inputs);
            SubtitleCues? cues;
            long shift;
            int settings;
            lock (_lock) (cues, shift, settings) = (_on ? _cues : null, Shift, _settings);
            long time = Volatile.Read(ref _time);
            int areaW = _areaW, areaH = _areaH;

            try
            {
                if (cues == null || time == long.MinValue || areaW <= 0 || areaH <= 0) Publish(settings, []);
                else
                {
                // The stretch on screen first, and out with it at once; then its neighbours on both sides
                // (across a gap without text, since the next thing to prepare is the text after the gap).
                    var parts = new List<(long, long, SubtitlePicture?)>(5);
                    var now = cues.At(time - shift);
                    Add(now);
                    Publish(settings, parts);
                    var (before, after) = (now, now);
                    for (int i = 0; i < 2 && Interlocked.Read(ref _inputs) == inputs; i++)
                    {
                        if (after.To != long.MaxValue && (i == 0 || after.Text.Length == 0)) Add(after = cues.At(after.To));
                        if (before.From != long.MinValue && (i == 0 || before.Text.Length == 0)) Add(before = cues.At(before.From - 1));
                    }
                    Publish(settings, parts);

                    void Add((long From, long To, string Text) stretch)
                    {
                        long from = stretch.From == long.MinValue ? long.MinValue : stretch.From + shift;
                        long to = stretch.To == long.MaxValue ? long.MaxValue : stretch.To + shift;
                        parts.Add((from, to, stretch.Text.Length == 0 ? null : Picture(stretch.Text)));
                    }

                    SubtitlePicture? Picture(string text)
                    {
                        int at = ready.FindIndex(r => r.Text == text && (r.Picture.AreaW, r.Picture.AreaH) == (areaW, areaH));
                        SubtitlePicture? picture = at >= 0 ? ready[at].Picture : Make(raster, text, areaW, areaH);
                        if (at >= 0) ready.RemoveAt(at);
                        if (picture != null) ready.Add((text, picture));
                        return picture;
                    }
                }
            }
            catch (Exception) { Publish(settings, []); } // the graphics card is gone or the text cannot be drawn: no subtitle, and the player goes on

            // Let go of pictures not used for longest. The render thread may be drawing one right now, so it releases them.
            Table shown = _shown;
            for (int i = ready.Count - Kept - 1; i >= 0; i--)
            {
                if (shown.Parts.Any(p => p.Picture == ready[i].Picture)) continue;
                _retired.Enqueue(ready[i].Picture);
                ready.RemoveAt(i);
            }
            if (!_retired.IsEmpty) _onRenderThread(ReleaseRetired);
            Interlocked.Exchange(ref _done, inputs);
        }
        foreach (var (_, picture) in ready) _retired.Enqueue(picture);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
    }

    /// Put a new table in front of the render thread, unless the settings it was made for are no longer
    /// the current ones, and have the frame drawn again if that changes what belongs on it.
    void Publish(int settings, List<(long, long, SubtitlePicture?)> parts)
    {
        Table before, next = parts.Count == 0 ? Nothing : new Table([.. parts]);
        lock (_lock)
        {
            if (settings != _settings) return;
            before = _shown;
            _shown = next;
        }
        long time = Volatile.Read(ref _time);
        if (ReferenceEquals(next, before) || time == long.MinValue) return;
        SubtitlePicture? now = next.At(time);
        // The render thread may be in At this very moment with the old table: when in doubt, draw again.
        if (now != before.At(time) || Volatile.Read(ref _answerTime) != time || _answer != now) _redraw();
    }

    SubtitlePicture? Make(SubtitleRaster raster, string text, int areaW, int areaH)
    {
        long start = Stopwatch.GetTimestamp();
        if (raster.Draw(text, areaW, areaH) is not var (pixels, width, height, pad)) return null;
        long drawn = Stopwatch.GetTimestamp();
        DrawMs += Stopwatch.GetElapsedTime(start, drawn).TotalMilliseconds;
        // The graphics device is shared with the render thread. While this thread is inside it, it must not be
        // pushed aside by other work, or the render thread (which runs above it) would wait with it.
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        try
        {
            unsafe
            {
                fixed (byte* p = pixels)
                {
                    ID3D11Texture2D texture = _device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1,
                        BindFlags.ShaderResource, ResourceUsage.Immutable), [new SubresourceData(p, (uint)width * 4)]);
                    var picture = new SubtitlePicture(texture, _device.CreateShaderResourceView(texture), width, height, pad, areaW, areaH);
                    Made++;
                    UploadMs += Stopwatch.GetElapsedTime(drawn).TotalMilliseconds;
                    return picture;
                }
            }
        }
        finally
        {
            Thread.CurrentThread.Priority = ThreadPriority.Normal;
            SubtitleRaster.Return(pixels);
        }
    }

    void ReleaseRetired()
    {
        while (_retired.TryDequeue(out SubtitlePicture? picture))
        {
            picture.Dispose();
            Released++;
        }
    }

    /// Call when the render thread has stopped.
    public void Dispose()
    {
        lock (_lock) _reading.Cancel();
        _stop = true;
        _wake.Set();
        _thread.Join();
        ReleaseRetired();
    }
}
