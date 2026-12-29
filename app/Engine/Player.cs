using System.Diagnostics;

namespace FramePlayer.Engine;

/// What a drawn step cost, for the self-test. Times in ms since the key event (or since a held step was due).
public readonly record struct DrawnStep(int Frame, long Time, double PickedUp, double Issued, double GpuDone, double Present);

/// The player: opens files, moves between frames, changes the view. Playback is in PlayerPlayback.cs.
///
/// Threads. Public methods may be called from any thread and return at once; none waits for the GPU or
/// the decoder. They only change the state guarded by _gate and wake the render thread, which alone
/// decides which frame is on screen, talks to the cache, draws and presents. Opening and closing files
/// happens on worker threads, one at a time. Events are raised through the 'post' function given to the
/// constructor (the app passes the UI thread's dispatcher).
public sealed partial class Player : IDisposable
{
    sealed record Media(VideoIndex Index, FrameCache Cache, Sound Sound) : IDisposable
    {
        public FrameCache? Spare; // see Player.Loop.cs
        public void Dispose() { Sound.Dispose(); Cache.Dispose(); Spare?.Dispose(); }
    }

    readonly Action<Action> _post;
    readonly bool _forceSoftware, _forceSdr;
    readonly Gpu _gpu;
    readonly Renderer _renderer;
    readonly Thread _thread;
    readonly SemaphoreSlim _opening = new(1, 1);
    readonly object _gate = new();
    DisplayWatcher? _watcher;
    int _openRequest;

    // guarded by _gate
    readonly Queue<Action> _jobs = new(); // to run on the render thread
    readonly HeldSteps _held = new();
    Media? _media;
    View _view;
    int _windowW, _windowH;
    int _target;            // the frame the user wants to see
    bool _targetIsJump;
    long _since;            // when the oldest step not yet shown was asked for, 0 if none
    bool _attached, _redraw, _frameReady, _shownPosted, _stop;

    // render thread only (guarded by nothing; _onScreen and _asked are also read under _gate by that thread)
    CachedTexture? _texture; // the picture on screen, kept by the cache until the next one
    int _asked = -1;         // frame last requested from the cache
    bool _waiting, _askedIsJump; // the cache did not have it yet
    volatile int _onScreen = -1;
    volatile int _misses;
    bool _broken;            // drawing failed for good (graphics card removed, for example): only jobs still run

    /// A new file is open; its first frame follows. / Opening failed (the old file stays) or decoding died.
    public event Action? FileOpened;
    public event Action<string>? Failed;
    /// Opening this path failed: path, reason. While nobody listens, Failed is raised instead.
    public event Action<string, string>? OpenFailed;
    /// Another frame is on screen. If frames change faster than the receiver runs, only the newest is reported.
    public event Action<int>? FrameShown;
    /// Zoom, pan or rotation has changed.
    public event Action? ViewChanged;

    // Self-test hooks. StepDrawn is called on the render thread.
    internal volatile bool MeasureGpu;
    internal volatile Action<DrawnStep>? StepDrawn;

    /// cacheBytes: the buffer size to start with (see Player.Buffer.cs); 0 = the default for this graphics card.
    public Player(Action<Action> post, long cacheBytes, bool forceSoftware = false, bool forceSdr = false, bool oneDevice = false)
    {
        (_post, _forceSoftware, _forceSdr) = (post, forceSoftware, forceSdr);
        _gpu = new Gpu(oneDevice);
        StartBuffer(cacheBytes);
        _renderer = new Renderer(_gpu);
        _subs = new Subtitles(_gpu.Render, RedrawSubtitles, OnRenderThread, () => _post(() => SubtitlesChanged?.Invoke()));
        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "render", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // ---- information ----

    /// The open file, or null.
    public string? Path => Index?.Path;
    public VideoIndex? Index { get { lock (_gate) return _media?.Index; } }
    public int FrameCount => Index?.Count ?? 0;
    /// The frame the user is at: the newest one asked for, on screen as soon as it is decoded.
    public int CurrentFrame { get { lock (_gate) return _target; } }
    /// The frame really on screen, or -1.
    public int ShownFrame => _onScreen;
    public string Label(int frame) => Index?.Label(frame) ?? "";
    public bool Hdr => _renderer.Hdr;
    /// The monitor the window is on, as last looked at (twice a second); null before the window is attached.
    internal volatile DisplayState? Display;
    /// Display has changed: HDR switched, another monitor, another brightness.
    public event Action? DisplayChanged;
    /// Steps whose frame was not in the cache.
    public int Misses => _misses;

    internal FrameCache? Cache { get { lock (_gate) return _media?.Cache; } }
    internal string OutputInfo => _renderer.OutputInfo;
    internal string GpuInfo => $"{_gpu.AdapterName}, {_gpu.PriorityInfo}";
    internal ulong GpuMemoryUsed => _gpu.MemoryUsed;

    // ---- window ----

    /// Start drawing into this window. Call once.
    public void AttachWindow(IntPtr hwnd, int width, int height)
    {
        _watcher = new DisplayWatcher(hwnd, display =>
        {
            Display = display;
            OnRenderThread(() => { _renderer.SetDisplay(display); Redraw(); });
            _post(() => DisplayChanged?.Invoke());
        });
        DisplayState initial = Display = _watcher.Initial;
        OnRenderThread(() =>
        {
            _renderer.AttachWindow(hwnd, width, height, initial, _forceSdr);
            lock (_gate)
            {
                if (_windowW == 0) (_windowW, _windowH) = (width, height); // else it was resized since
                (_attached, _redraw) = (true, true);
            }
        });
    }

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return; // minimised
        lock (_gate) { (_windowW, _windowH) = (width, height); _redraw = true; Monitor.Pulse(_gate); }
    }

    // ---- files ----

    /// Open a file and show its first frame. FileOpened or Failed follows. If several opens are requested
    /// in a row, only the last one is carried out.
    public void Open(string path) => ChangeFile(path);
    public void Close() => ChangeFile(null);

    void ChangeFile(string? path)
    {
        int request = Interlocked.Increment(ref _openRequest);
        Task.Run(() =>
        {
            _opening.Wait();
            Media? made = null;
            FrameCache? cache = null;
            try
            {
                if (request != Volatile.Read(ref _openRequest)) return;
                if (path != null)
                {
                    var index = new VideoIndex(path);
                    cache = NewCache(index);
                    made = new Media(index, cache, new Sound(path));
                    made.Cache.FrameReady += OnFrameReady;
                    made.Cache.Failed += OnDecoderDied;
                }
                Media? old = RunOnRenderThread(() => Swap(made));
                old?.Dispose(); // before the new cache starts, so that both never fill memory together
                RunOnRenderThread(() => { _renderer.ReleaseFrame(); return 0; });
                if (made == null) return;
                made.Cache.Start();
                _post(() => FileOpened?.Invoke());
            }
            catch (Exception e) { if (made != null) made.Dispose(); else cache?.Dispose(); ReportOpening(path, e); }
            finally { _opening.Release(); }
        });
    }

    /// Render thread: replace the open file. Returns the old one, which nothing uses any more.
    Media? Swap(Media? media)
    {
        lock (_gate)
        {
            Media? old = _media;
            StopPlaying();
            if (_view != default) _post(() => ViewChanged?.Invoke());
            (_media, _view, _target, _targetIsJump, _since) = (media, default, 0, true, 0);
            ApplyBuffer(media);
            (_texture, _asked, _waiting, _onScreen, _misses, _frameReady) = (null, -1, false, -1, 0, false);
            _held.Cancel();
            _skipped = 0;
            _subs.SetVideo(media?.Index.Path);
            LeaveFile();
            SetGain();
            _redraw = media == null; // otherwise the old picture stays until the new one is there
            return old;
        }
    }

    void OnFrameReady() { lock (_gate) { _frameReady = true; Monitor.Pulse(_gate); } }

    void OnDecoderDied(Exception e) { Pause(); Report(e); }

    void Report(Exception e) => _post(() => Failed?.Invoke(Describe(e)));

    void ReportOpening(string? path, Exception e) => _post(() =>
    {
        if (path != null && OpenFailed is { } listener) listener(path, Describe(e));
        else Failed?.Invoke(Describe(e));
    });

    static string Describe(Exception e) => e is PlayerException ? e.Message : e.ToString();

    // ---- moving ----

    // Stepping, holding a step key and jumping all pause playback first.

    /// Move by n frames, stopping at the ends. eventTime = Stopwatch time of the key press, for the latency figures.
    public void Step(int n, long eventTime = 0)
    {
        lock (_gate) { StopPlaying(); _held.Cancel(); MoveTarget(n, eventTime != 0 ? eventTime : Stopwatch.GetTimestamp()); Monitor.Pulse(_gate); }
    }

    void MoveTarget(int n, long since)
    {
        if (_media == null) return;
        int to = (int)Math.Clamp((long)_target + n, 0, _media.Index.Count - 1);
        if (to == _target) return;
        _target = to;
        if (to == _onScreen) _since = 0; // back again before anything was drawn
        else if (_since == 0) _since = since;
    }

    /// Go to exactly this frame. Can be called at any rate (a dragged timeline): a jump being decoded is
    /// finished, so that something is seen while dragging, and then only the newest request is carried out.
    public void Jump(int frame)
    {
        lock (_gate)
        {
            if (_media == null) return;
            StopPlaying();
            _held.Cancel();
            frame = Math.Clamp(frame, 0, _media.Index.Count - 1);
            if (frame == _target) return;
            _target = frame;
            _targetIsJump = true;
            if (_since == 0) _since = Stopwatch.GetTimestamp();
            Monitor.Pulse(_gate);
        }
    }

    /// A step key went down: direction +1 or -1, scrub = Ctrl is held. See HeldSteps for what follows.
    public void HoldStep(int direction, bool scrub, long eventTime)
    {
        lock (_gate) { StopPlaying(); _held.Press(direction, scrub, eventTime); Monitor.Pulse(_gate); }
    }

    /// Ctrl went down or up while a step key may be held.
    public void SetScrub(bool scrub) { lock (_gate) _held.SetScrub(scrub); }

    public void ReleaseStep(int direction) { lock (_gate) _held.Release(direction); }

    // ---- pictures ----

    /// The frame on screen as an 8-bit SDR picture: the whole frame at full video size with all rotation
    /// applied, or exactly what the window shows. Null if nothing is on screen.
    public Task<(int Frame, PictureData Picture)?> Capture(bool asShownInWindow = false)
    {
        var done = new TaskCompletionSource<(int, PictureData)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnRenderThread(() =>
        {
            try
            {
                if (_texture == null) { done.SetResult(null); return; }
                Media media; View view; Sizes sizes;
                lock (_gate) (media, view, sizes) = (_media!, _view, Sizes());
                VideoIndex index = media.Index;
                int width = sizes.WindowW, height = sizes.WindowH;
                Placement place = view.Place(sizes);
                if (!asShownInWindow)
                {
                    bool turned = (index.RotationCw + view.Rotation) % 180 != 0;
                    (width, height) = turned ? (index.Height, index.Width) : (index.Width, index.Height);
                    place = new Placement(0, 0, width, height, view.Rotation);
                }
                SubtitlePicture? subtitle = asShownInWindow ? SubtitleFor(media, _onScreen, width, height) : null;
                done.SetResult((_onScreen, _renderer.Capture(_textureFrom!, _texture, index, width, height, place, subtitle)));
            }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    // ---- render thread ----

    void OnRenderThread(Action job) { lock (_gate) { _jobs.Enqueue(job); Monitor.Pulse(_gate); } }

    /// For worker threads only: run on the render thread and wait for the result.
    T RunOnRenderThread<T>(Func<T> job)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnRenderThread(() => { try { done.SetResult(job()); } catch (Exception e) { done.SetException(e); } });
        return done.Task.Result;
    }

    void Redraw() { lock (_gate) _redraw = true; }

    void RenderLoop()
    {
        while (true)
        {
            Action? job = null;
            Media? media = null;
            int frame = -1, width = 0, height = 0;
            bool jump = false, redraw = false;
            long since = 0;
            Placement place = default;
            double spinUntil = 0;
            lock (_gate)
            {
                if (_stop) return;
                if (!_jobs.TryDequeue(out job))
                {
                    long now = Stopwatch.GetTimestamp();
                    bool settled = _media != null && !_waiting && _onScreen == _target;
                    // Held steps advance one shown frame at a time: none is skipped, however slow decoding is.
                    if (settled && _held.Take(now, out int by, out long due)) MoveTarget(by, due);
                    long? next = _playing ? Advance(now) : null;

                    frame = NextFrame(out jump);
                    redraw = _redraw && _attached;
                    if (frame < 0 && !redraw)
                    {
                        if (!_playing && settled) next = _held.Due;
                        double ms = next is { } t ? (t - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency : double.MaxValue;
                        // Sleep until shortly before the next held step, then spin: sleeping is only good to about 1 ms.
                        if (next == null) Monitor.Wait(_gate);
                        else if (ms > 2.5) Monitor.Wait(_gate, (int)(ms - 1.5));
                        else spinUntil = ms;
                    }
                    else
                    {
                        (media, width, height, since) = (_media, _windowW, _windowH, _since);
                        if (media != null) place = _view.Place(Sizes());
                        _redraw = false;
                        if (frame >= 0) (_frameReady, _targetIsJump) = (false, _targetIsJump && frame != _target);
                    }
                }
            }
            try
            {
                if (job != null) job();
                else if (spinUntil > 0) Thread.SpinWait(50);
                else if (!_broken && (frame >= 0 || redraw)) Show(media, frame, jump, redraw, since, width, height, place);
            }
            catch (Exception e) { _broken = true; Pause(); Report(e); }
        }
    }

    /// Called under _gate: the frame to ask the cache for now, or -1 if there is nothing to do.
    int NextFrame(out bool jump)
    {
        jump = false;
        if (_media == null || !_attached || _broken) return -1;
        if (_waiting && _frameReady) return _asked; // it has arrived
        if (_waiting && _askedIsJump) return -1;    // let the running jump finish first
        if (_target == _asked) return -1;
        jump = _targetIsJump;
        return _target;
    }

    void Show(Media? media, int frame, bool jump, bool redraw, long since, int width, int height, Placement place)
    {
        bool step = false;
        long pickedUp = Stopwatch.GetTimestamp();
        if (frame >= 0)
        {
            bool isNew = frame != _asked;
            if (isNew) (_asked, _askedIsJump) = (frame, jump);
            CachedTexture? texture = Fetch(media!, frame, jump, out FrameCache from);
            _waiting = texture == null;
            if (_waiting && isNew && !jump) _misses++; // playing only asks for frames that are there
            if (texture != null) (_texture, _textureFrom, _beforeFrom, step) = (texture, from, texture == _texture ? _beforeFrom : _textureFrom, true);
            else if (!redraw) return;
        }
        _renderer.Resize(width, height);
        _renderer.Draw(_textureFrom, _texture, media?.Index, place);
        _renderer.DrawSubtitle(SubtitleFor(media, step ? frame : _onScreen, width, height));
        long issued = Stopwatch.GetTimestamp();
        bool measure = step && MeasureGpu;
        if (measure) _renderer.WaitForGpu();
        long done = Stopwatch.GetTimestamp();
        _renderer.Present();
        if (!step) return;

        _onScreen = frame;
        long presented = Stopwatch.GetTimestamp();
        if (since == 0) since = pickedUp; // the first frame of a file
        bool post;
        lock (_gate)
        {
            if (_target == frame) _since = 0;
            (post, _shownPosted) = (!_shownPosted, true);
        }
        LastStepMs = Ms(since, issued);
        StepDrawn?.Invoke(new DrawnStep(frame, issued, Ms(since, pickedUp), LastStepMs, Ms(since, done), Ms(done, presented)));
        if (post) _post(() =>
        {
            lock (_gate) _shownPosted = false;
            if (_onScreen is >= 0 and var shown) FrameShown?.Invoke(shown);
        });
    }

    /// Key event to draw call of the last step, in ms.
    public double LastStepMs { get; private set; }

    static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

    /// Waits for everything to stop. Call before the window is destroyed.
    public void Dispose()
    {
        WaitForSaves();                           // a save still being written is finished first
        FinishSpareWork();
        Interlocked.Increment(ref _openRequest); // cancel opens that have not started
        _opening.Wait();                          // let a running one finish
        _watcher?.Dispose();
        lock (_gate) { _stop = true; Monitor.Pulse(_gate); }
        _thread.Join();
        _subs.Dispose();
        _texture = null;
        _media?.Dispose();
        _renderer.Dispose();
        _gpu.Dispose();
    }
}
