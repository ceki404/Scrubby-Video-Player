using System.Diagnostics;
using FramePlayer.Core;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FramePlayer.Engine;

/// One decoded frame in GPU memory (NV12 or P010): written through the decode device, drawn through the
/// render device's views of the same memory.
sealed class CachedTexture : IDisposable
{
    public readonly ID3D11Texture2D Texture; // decode device
    public readonly ID3D11ShaderResourceView Luma, Chroma; // render device
    public readonly int Width, Height; // rounded up to even, as the formats require
    public readonly bool TenBit;

    /// Decoder's fence mark after which the picture is complete. Set before the frame is published.
    public ulong Ready;
    /// Renderer's fence mark after which the last draw has finished reading it. Set by the render thread.
    public ulong LastDraw;
    /// Thrown out of the window while still on screen: goes back to the pool when another frame is shown.
    public bool Orphan;

    public CachedTexture(Gpu gpu, Format format, int width, int height)
    {
        (Width, Height, TenBit) = ((width + 1) & ~1, (height + 1) & ~1, format == Format.P010);
        Texture = gpu.Decode.CreateTexture2D(new Texture2DDescription(format, (uint)Width, (uint)Height, 1, 1, BindFlags.ShaderResource,
            miscFlags: gpu.TwoDevices ? ResourceOptionFlags.Shared : ResourceOptionFlags.None));
        ID3D11Texture2D drawn = Texture;
        try
        {
            if (gpu.TwoDevices)
            {
                using var resource = Texture.QueryInterface<IDXGIResource>();
                drawn = gpu.Render.OpenSharedResource<ID3D11Texture2D>(resource.SharedHandle);
            }
            Luma = gpu.Render.CreateShaderResourceView(drawn, new ShaderResourceViewDescription(
                drawn, ShaderResourceViewDimension.Texture2D, TenBit ? Format.R16_UNorm : Format.R8_UNorm, 0, 1));
            Chroma = gpu.Render.CreateShaderResourceView(drawn, new ShaderResourceViewDescription(
                drawn, ShaderResourceViewDimension.Texture2D, TenBit ? Format.R16G16_UNorm : Format.R8G8_UNorm, 0, 1));
        }
        catch // the card is full: leave nothing half-made behind
        {
            Luma?.Dispose();
            Texture.Dispose();
            throw;
        }
        finally { if (gpu.TwoDevices && drawn != Texture) drawn.Dispose(); } // the views keep it alive
    }

    public void Dispose() { Luma.Dispose(); Chroma.Dispose(); Texture.Dispose(); }
}

/// Sliding window of decoded frames [lo..hi] around the current frame, kept filled by one decoder thread.
///
/// Threads: only the render thread calls MoveTo. Everything else that changes the cache runs on the
/// decoder thread. _lock guards the window state and is never held during decoding or D3D calls.
/// The render thread may draw the texture MoveTo gave it until its next successful MoveTo: the texture on
/// screen is never recycled, even when a jump throws the whole window away.
sealed class FrameCache : IDisposable
{
    const int Guard = 3;          // neighbours of the current frame that are never evicted
    const int TurnSteps = 8;      // net steps the other way before the travel direction flips
    const int MinBackChunk = 30;  // join short keyframe groups so a backward fill is worth a seek
    const int MaxRetries = 3;     // keyframes to go back when a frame does not decode cleanly
    const ulong GpuQueue = 2;     // decoded frames allowed to be in flight on the GPU
    const int DropBatch = 2;      // textures destroyed in one go when the buffer shrinks: each costs both devices about 1 ms

    enum Job { None, Restart, Forward, Backward }

    readonly VideoIndex _index;
    readonly Gpu _gpu;
    readonly GpuFence _draws; // the renderer's fence
    readonly Decoder _decoder;
    readonly Thread _thread;
    readonly object _lock = new();

    // guarded by _lock
    readonly CachedTexture?[] _slots;
    readonly Stack<CachedTexture> _free = new();
    CachedTexture? _onScreen;
    CachedTexture? _before; // on screen before _onScreen: a save may still draw it, so it is never destroyed
    long _budget;           // the size asked for, in bytes
    bool _small, _resize;   // playback-only size; a new size or limit is waiting for the decoder thread
    int _limit = int.MaxValue; // frames the card had room for, once it has run out
    int _lo, _hi = -1, _current, _direction, _anchor;
    long _lastMove;
    bool _restart = true, _waiting = true, _stop, _idle;

    // decoder thread only
    readonly HashSet<CachedTexture> _all = [];
    readonly Queue<CachedTexture> _dropped = new(); // no room for them any more: destroyed a few at a time
    readonly GpuFence _decodes;
    volatile bool _resized;    // Resized is owed (written by the decoder thread only)
    int _retry;
    int _damaged = -1; // last frame that was accepted although damaged

    /// Frames the window may hold. Changed by the decoder thread only, under _lock.
    public int Capacity { get; private set; }
    public readonly long BytesPerFrame;
    /// The card ran out of memory before the size asked for was reached; Capacity is what it had room for.
    public bool OutOfMemory { get; private set; }
    /// Test only: creating a texture fails as if the card were full once this many exist.
    internal static int TestTextureLimit = int.MaxValue;
    /// Test only: textures that exist. Exact while the cache is idle. (An idle window can hold fewer frames: frames
    /// behind are fetched in whole keyframe groups.)
    internal int TestTextures => _all.Count;
    /// Test only: the playback-only size in frames, instead of BufferPlan.PlaybackFrames. 0 = off.
    internal static int TestSmallFrames;
    public readonly FillStats Forward = new(), Backward = new();

    /// While playing, frames ahead always come first: a group filled in behind would hold them up, and what
    /// has been played stays behind the current frame anyway. Stepping back after a pause finds it there.
    public volatile bool Playing;

    /// Raised on the decoder thread when the frame the render thread is waiting for has arrived.
    public event Action? FrameReady;
    /// Raised on the decoder thread when it has died.
    public event Action<Exception>? Failed;
    /// Raised on the decoder thread when a new size has been adopted and the frames it has no room for are gone.
    public event Action? Resized;
    /// Raised on the decoder thread each time a few textures have been destroyed. The other device frees its side
    /// of them when its queue is flushed; the listener sees to that before it returns, which paces the destruction.
    public event Action? Dropped;

    public (int Lo, int Hi) Window { get { lock (_lock) return (_lo, _hi); } }
    public bool Idle { get { lock (_lock) return _idle; } }
    public bool Hardware => _decoder.Hardware;
    /// A new size has been set and the frames there is no room for are not all gone yet.
    public bool Resizing { get { lock (_lock) return _resize || _resized; } }

    /// Opens the decoder, which can throw. No cache memory is used until Start.
    /// small = keep only what playback needs (BufferPlan.PlaybackFrames), whatever the size in bytes.
    public FrameCache(VideoIndex index, Gpu gpu, GpuFence draws, long budgetBytes, bool forceSoftware, bool small = false)
    {
        _index = index;
        _gpu = gpu;
        _draws = draws;
        _decoder = Decoder.Open(index, gpu.Decode, forceSoftware);
        _slots = new CachedTexture?[index.Count];
        BytesPerFrame = BufferPlan.BytesPerFrame(index.Width, index.Height, index.TenBit);
        (_budget, _small) = (budgetBytes, small);
        Capacity = WantedCapacity();
        _decodes = new GpuFence(gpu.Decode, gpu.Render);
        _thread = new Thread(Run) { IsBackground = true, Name = "decoder" };
    }

    public void Start() => _thread.Start();

    /// Any thread, at any time: change the size. Returns at once; the decoder thread adopts it between two pieces
    /// of work (at worst one keyframe group later), drops the frames furthest from the current one if there is less
    /// room, and fills up if there is more. The frame on screen and its neighbours are never touched.
    public void SetBudget(long bytes, bool small)
    {
        lock (_lock)
        {
            if ((bytes, small) == (_budget, _small)) return;
            (_budget, _small, _resize, _idle) = (bytes, small, true, false);
            OutOfMemory = false; // a new size is a new try
            _limit = int.MaxValue;
            Monitor.Pulse(_lock);
        }
    }

    /// Called under _lock.
    int WantedCapacity()
    {
        long frames = !_small ? _budget / BytesPerFrame : TestSmallFrames > 0 ? TestSmallFrames : BufferPlan.PlaybackFrames(_index.Fps);
        return (int)Math.Min(_limit, Math.Clamp(frames, BufferPlan.MinFrames, Math.Max(BufferPlan.MinFrames, _index.Count)));
    }

    /// Render thread: make this the current frame. Returns its texture, or null if it is not decoded yet
    /// (FrameReady follows). A jump outside the window throws the window away.
    public CachedTexture? MoveTo(int frame, bool jump = false)
    {
        lock (_lock)
        {
            _current = frame;
            _lastMove = Stopwatch.GetTimestamp();
            bool outside = frame < _lo || frame > _hi;
            _restart = outside && (jump || _restart);
            if (jump) { _direction = 0; _anchor = frame; }
            else TrackDirection(frame);
            CachedTexture? texture = outside ? null : _slots[frame];
            _waiting = texture == null;
            _idle = false;
            if (texture != null && texture != _onScreen)
            {
                if (_onScreen is { Orphan: true } old) { old.Orphan = false; _free.Push(old); }
                (_onScreen, _before) = (texture, _onScreen);
            }
            Monitor.Pulse(_lock);
            return texture;
        }
    }

    /// Render thread, while playing: decoding is too slow, so drop everything and carry on from this keyframe.
    public void SkipTo(int frame)
    {
        lock (_lock) { (_current, _restart, _idle) = (frame, true, false); Monitor.Pulse(_lock); }
    }

    /// Render thread, just before drawing: the GPU must not read the picture before it is complete.
    public void BeforeDraw(CachedTexture texture) => _decodes.GpuWait(texture.Ready);

    void TrackDirection(int frame)
    {
        // _anchor is the furthest point reached in the current direction.
        if (_direction > 0) _anchor = Math.Max(_anchor, frame);
        if (_direction < 0) _anchor = Math.Min(_anchor, frame);
        if (Math.Abs(frame - _anchor) < TurnSteps) return;
        _direction = Math.Sign(frame - _anchor);
        _anchor = frame;
    }

    // ---- decoder thread ----

    void Run()
    {
        try
        {
            while (true)
            {
                // Between two pieces of decoding, so that playing goes on while a large buffer is given back.
                if (_dropped.Count > 0) DestroySome();
                if (_resized && _dropped.Count == 0) { _resized = false; Resized?.Invoke(); }

                Job job = Job.None;
                lock (_lock)
                {
                    while (!_stop && !_resize && _dropped.Count == 0 && (job = Choose()) == Job.None)
                    {
                        _idle = true;
                        Forward.EndRun();
                        Monitor.Wait(_lock, 100); // timeout: notice when the user has gone idle
                    }
                    if (_stop) return;
                    if (_resize) Resize(); // the work is chosen afresh once the size is settled
                    else job = Choose();
                    _idle = false;
                }
                if (job == Job.None) continue;
                if (job != Job.Forward) Forward.EndRun();
                if (job == Job.Restart) Restart();
                else if (job == Job.Backward) FillBackward();
                else FillForwardOne();
            }
        }
        catch (Exception e) { Failed?.Invoke(e); }
    }

    /// The window we would like around the current frame, given the direction of travel.
    (int Lo, int Hi) Wanted()
    {
        // Most of the window lies on the earlier side whichever way we go. Frames ahead arrive one by one, so
        // a small reserve is enough; earlier frames arrive in whole groups decoded from a keyframe, and a
        // sudden turn at 90 steps/s on a 4K120 clip used to run out of them with less than half behind.
        double ahead = _direction > 0 ? 0.40 : _direction < 0 ? 0.28 : 0.5;
        // The playback-only size has nothing to spare for stepping back: all of it lies ahead, but for the neighbours.
        int forward = _small ? Capacity - 1 - Guard : (int)((Capacity - 1) * ahead);
        int hi = _current + forward, lo = hi - Capacity + 1, last = _index.Count - 1;
        if (hi > last) { lo -= hi - last; hi = last; }
        if (lo < 0) { hi = Math.Min(last, hi - lo); lo = 0; }
        return (lo, hi);
    }

    Job Choose()
    {
        if (_direction != 0 && Stopwatch.GetElapsedTime(_lastMove).TotalSeconds > 1) { _direction = 0; _anchor = _current; }
        if (_restart || _hi < _lo || _current < _lo - Capacity / 4 || _current > _hi + Capacity / 4) return Job.Restart;
        if (_current > _hi) return Job.Forward;
        if (_current < _lo) return Job.Backward;

        var want = Wanted();
        // Carrying on is free; having to seek first is only worth it for a decent number of frames.
        bool forward = _hi < want.Hi && (CanContinue(_hi + 1) || want.Hi == _index.Count - 1
            || want.Hi - _hi >= (want.Hi - _current) / 4);
        bool backward = !Playing && _lo > want.Lo && (BackwardKeyFrame(want.Lo) >= want.Lo
            || _lo - want.Lo >= (_current - want.Lo) / 2);
        if (_direction < 0) return backward ? Job.Backward : forward ? Job.Forward : Job.None;
        return forward ? Job.Forward : backward ? Job.Backward : Job.None;
    }

    bool CanContinue(int frame) => _decoder.Next >= 0 && _decoder.Next <= frame
        && (_retry > 0 || _index.Keys[_index.KeyIndexFor(frame)].Frame <= _decoder.Next);

    int BackwardKeyFrame(int wantLo)
    {
        int k = _index.KeyIndexFor(_lo - 1);
        while (k > 0 && _lo - _index.Keys[k].Frame < MinBackChunk && _index.Keys[k].Frame > wantLo) k--;
        return _index.Keys[k].Frame;
    }

    void Restart()
    {
        lock (_lock)
        {
            for (int i = _lo; i <= _hi; i++) Recycle(i);
            _restart = false;
            _lo = _index.Keys[_index.KeyIndexFor(_current)].Frame;
            _hi = _lo - 1;
        }
        _retry = 0;
        while (true)
        {
            FillForwardOne();
            lock (_lock) if (_stop || _restart || _hi >= _current) return; // the target may be far past its keyframe
        }
    }

    void FillForwardOne()
    {
        int want = _hi + 1; // only this thread changes _lo/_hi
        Forward.BeginRun();
        if (!CanContinue(want)) { _retry = 0; _decoder.Seek(_index.KeyIndexFor(want)); }
        int n = _decoder.Read();
        if (n >= 0 && n < want) { Skip(); return; }
        if (!Usable(n, want)) { SeekEarlier(want); return; }

        CachedTexture? texture = Acquire(evictLow: true);
        if (texture == null) { _decoder.ReleaseFrame(); return; }
        Copy(texture);
        _retry = 0;
        Forward.Count++;
        Commit(want, [texture]);
    }

    /// Fill the frames just below _lo: decode from a keyframe up to _lo - 1, then publish them all at
    /// once, because only the last one decoded touches the window.
    void FillBackward()
    {
        int from, to = _lo - 1;
        lock (_lock)
        {
            int wantLo = Wanted().Lo;
            from = Math.Max(wantLo, BackwardKeyFrame(wantLo));
        }
        if (from > to) return; // the user turned round between the choice of this work and its start
        Backward.BeginRun();
        _retry = 0;
        _decoder.Seek(_index.KeyIndexFor(from));
        var group = new List<CachedTexture>(to - from + 1);
        while (from + group.Count <= to)
        {
            bool abandon;
            lock (_lock) abandon = _stop || _restart;
            int want = from + group.Count;
            int n = abandon ? -1 : _decoder.Read();
            if (!abandon && n >= 0 && n < want) { Skip(); continue; }
            if (!abandon && !Usable(n, want)) { SeekEarlier(want); continue; }

            CachedTexture? texture = abandon ? null : Acquire(evictLow: false);
            if (texture == null)
            {
                _decoder.ReleaseFrame();
                lock (_lock) foreach (CachedTexture t in group) _free.Push(t);
                Backward.CancelRun();
                return;
            }
            Copy(texture);
            _retry = 0;
            group.Add(texture);
        }
        _decodes.Wait(group[^1].Ready); // so the measured fill speed is the GPU's, not the queue's
        Commit(from, group);
        Backward.Count += group.Count;
        Backward.EndRun();
    }

    /// Did the decoder deliver the wanted frame cleanly? If it stays flagged as damaged however early we
    /// start, the file itself is damaged there and the picture is shown as it is.
    bool Usable(int frame, int want)
    {
        if (frame != want) return false;
        if (!_decoder.Damaged) return true;
        bool accept = _retry >= MaxRetries || _index.KeyIndexFor(want) <= _retry || _damaged == want - 1;
        if (accept) _damaged = want;
        return accept;
    }

    /// A frame could not be produced from the keyframe we started at: start one keyframe earlier.
    void SeekEarlier(int frame)
    {
        _decoder.ReleaseFrame();
        int key = _index.KeyIndexFor(frame) - ++_retry;
        if (key < 0 || _retry > MaxRetries)
            throw new PlayerException($"Frame {frame} ({_index.Label(frame)}) cannot be decoded; the file is damaged there.");
        _decoder.Seek(key);
    }

    void Commit(int first, List<CachedTexture> textures)
    {
        bool ready;
        lock (_lock)
        {
            for (int i = 0; i < textures.Count; i++) _slots[first + i] = textures[i];
            if (first < _lo) _lo = first; else _hi = first + textures.Count - 1;
            ready = _waiting && _current >= _lo && _current <= _hi;
            if (ready) _waiting = false;
        }
        if (ready) FrameReady?.Invoke();
    }

    /// A texture to copy into: a free one, a new one while under budget, or the furthest frame at one end.
    /// One texture more than the window holds, because the one on screen may be an orphan.
    CachedTexture? Acquire(bool evictLow)
    {
        lock (_lock)
        {
            if (_free.Count == 0 && _all.Count > Capacity)
            {
                if (_hi < _lo) return null;
                if (evictLow && _lo < _current - Guard) Recycle(_lo++);
                else if (!evictLow && _hi > _current + Guard) Recycle(_hi--);
            }
            if (_free.TryPop(out CachedTexture? texture)) return texture;
            if (_all.Count > Capacity) return null;
        }
        try
        {
            if (_all.Count >= TestTextureLimit) throw new SharpGenException(Result.OutOfMemory);
            var made = new CachedTexture(_gpu, _decoder.TextureFormat, _index.Width, _index.Height);
            _all.Add(made);
            return made;
        }
        catch (SharpGenException e) when (e.ResultCode == Result.OutOfMemory)
        {
            if (_all.Count <= BufferPlan.MinFrames) throw new PlayerException("The graphics card has no memory left for this video. Closing other programs may help.");
            // The card is full. Make do with the frames it had room for (less the spare one), and say so.
            lock (_lock) { (_limit, _resize, OutOfMemory) = (_all.Count - 1, true, true); }
            return null;
        }
    }

    /// Decoder thread, under _lock, between two pieces of work: adopt the size asked for. The textures there is no
    /// room for any more go to _dropped. None of them can be on screen: only textures out of the window are given up.
    void Resize()
    {
        _resize = false;
        Capacity = WantedCapacity();
        if (_hi >= _lo)
        {
            var want = Wanted();
            while (_lo <= _hi && _lo < want.Lo) Recycle(_lo++);
            while (_hi >= _lo && _hi > want.Hi) Recycle(_hi--);
        }
        CachedTexture? spared = null;
        while (_all.Count > Capacity + 1 && _free.TryPop(out CachedTexture? texture))
        {
            if (texture == _before) { spared = texture; continue; }
            _all.Remove(texture);
            _dropped.Enqueue(texture);
        }
        if (spared != null) _free.Push(spared);
        _resized = true;
    }

    /// Destroying a 4K texture takes each device the better part of a millisecond, and the render device pays its
    /// part in the middle of drawing. A hundred at once would hold a step or a playing video up for a noticeable
    /// moment; a few at a time, with decoding in between, does not.
    void DestroySome()
    {
        for (int n = 0; n < DropBatch && _dropped.TryDequeue(out CachedTexture? texture); n++) texture.Dispose();
        _gpu.Decode.ImmediateContext.Flush(); // D3D frees memory only when the queue moves on
        Dropped?.Invoke();
    }

    /// Called under _lock.
    void Recycle(int frame)
    {
        CachedTexture texture = _slots[frame]!;
        _slots[frame] = null;
        if (texture == _onScreen) texture.Orphan = true; else _free.Push(texture);
    }

    void Copy(CachedTexture target)
    {
        _draws.GpuWait(target.LastDraw); // never overwrite a picture an earlier draw is still reading
        _decoder.CopyTo(_gpu.Decode.ImmediateContext, target.Texture);
        target.Ready = Throttle();
    }

    void Skip()
    {
        _decoder.Discard(_gpu.Decode);
        Throttle();
    }

    /// Keep the decode queue short, so that a jump does not wait behind a long row of decodes.
    ulong Throttle()
    {
        ulong mark = _decodes.Mark();
        if (mark >= GpuQueue) _decodes.Wait(mark - GpuQueue + 1);
        return mark;
    }

    /// The render thread must have stopped using this cache.
    public void Dispose()
    {
        lock (_lock) { _stop = true; Monitor.Pulse(_lock); }
        if (_thread.IsAlive) _thread.Join();
        foreach (CachedTexture t in _all) t.Dispose();
        foreach (CachedTexture t in _dropped) t.Dispose();
        _decodes.Dispose();
        _decoder.Dispose();
        _gpu.Decode.ImmediateContext.Flush(); // D3D frees memory only when the queue moves on
    }
}

/// Throughput of one kind of fill: frames added to the cache per second of continuous work,
/// including seeks and frames that had to be decoded only to be skipped.
sealed class FillStats
{
    const int MinRun = 20; // a trickle of single frames measures waiting, not throughput
    public int Count;
    int _startCount, _frames;
    long _start;
    double _seconds;
    readonly object _lock = new();

    /// Frames and seconds of continuous filling so far. Any thread.
    public (int Frames, double Seconds) Total { get { lock (_lock) return (_frames, _seconds); } }

    public void BeginRun() { if (_start == 0) { _start = Stopwatch.GetTimestamp(); _startCount = Count; } }
    public void CancelRun() => _start = 0;
    public void EndRun()
    {
        if (_start == 0) return;
        if (Count - _startCount >= MinRun)
            lock (_lock)
            {
                _seconds += Stopwatch.GetElapsedTime(_start).TotalSeconds;
                _frames += Count - _startCount;
            }
        _start = 0;
    }
    public override string ToString() => _frames == 0 ? "not exercised" : $"{_frames / _seconds:F0} frames/s ({_frames} frames)";
}
