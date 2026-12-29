using System.Diagnostics;
using FramePlayer.Core;

namespace FramePlayer.Engine;

/// What became of a buffer size that was asked for. Note is null if it was taken as it was; otherwise the size was
/// brought inside what the card allows, and Note says why in a sentence fit for the user.
public sealed record BufferChange(long RequestedBytes, long AppliedBytes, string? Note);

/// The buffer as it is now. Bytes: the size set (less may be in use while a clip is saved, see Player.SaveClip). Small: only what playback needs is kept (frame scrubbing off).
/// Frames, BytesPerFrame: what that comes to for the open video, 0 without one. OutOfMemory: the card had no room
/// for the size set, and Frames is what it did have room for.
public sealed record BufferStatus(long Bytes, bool Small, int Frames, long BytesPerFrame, bool OutOfMemory)
{
    /// Graphics memory the frames of the open video take when the buffer is full.
    public long BytesHeld => Frames * BytesPerFrame;
}

/// The size of the frame buffer, changeable at any time, and what is known about the graphics card.
public sealed partial class Player
{
    // guarded by _gate
    long _bufferBytes;
    bool _smallBuffer;
    int _clipSaves; // clips being saved
    BufferLimits _bufferLimits = BufferPlan.Limits(0, 0);

    /// The buffer has changed: a new size or mode was set, the decoder has adopted it, or the card ran out of memory.
    public event Action? BufferChanged;

    /// The graphics card, with the memory figures of this moment.
    public GpuFacts QueryGpu() => _gpu.Facts();

    /// The slider for this card: range, step, safe limit, default.
    public BufferLimits BufferLimits { get { lock (_gate) return _bufferLimits; } }

    /// The size set, in bytes of graphics memory.
    public long BufferBytes { get { lock (_gate) return _bufferBytes; } }

    public BufferStatus Buffer
    {
        get
        {
            lock (_gate)
                return _media?.Cache is { } cache
                    ? new BufferStatus(_bufferBytes, _smallBuffer, cache.Capacity, cache.BytesPerFrame, cache.OutOfMemory)
                    : new BufferStatus(_bufferBytes, _smallBuffer, 0, 0, false);
        }
    }

    /// Set the buffer size. Works at any moment, with or without a video, while stepping, scrubbing or playing: the
    /// frame on screen stays, frames there is no more room for are dropped from the far ends, and new room is filled
    /// around the current frame. Returns at once. A size outside BufferLimits.Min..Max is not refused but brought
    /// inside, and the answer says so.
    public BufferChange SetBuffer(long bytes)
    {
        lock (_gate)
        {
            BufferLimits limits = _bufferLimits;
            long applied = Math.Clamp(bytes, limits.Min, limits.Max);
            string? note = null;
            if (bytes > limits.Max)
            {
                GpuFacts card = _gpu.Facts();
                note = !limits.OnSharedMemory ? $"{card.Name} has {BufferPlan.NominalGb(card.DedicatedBytes):0.#} GB of memory, so the buffer cannot be larger than {Size(limits.Max)}."
                    : card.SharedBytes > 0 ? $"{card.Name} has no memory of its own and borrows the PC's ({BufferPlan.NominalGb(card.SharedBytes):0.#} GB), so the buffer cannot be larger than {Size(limits.Max)}."
                    : $"Windows does not say how much memory {card.Name} has, so the buffer cannot be larger than {Size(limits.Max)}.";
            }
            else if (bytes < limits.Min) note = $"The buffer cannot be smaller than {Size(limits.Min)}.";
            if (applied != _bufferBytes)
            {
                _bufferBytes = applied;
                ApplyBuffer(_media);
                _post(() => BufferChanged?.Invoke());
            }
            return new BufferChange(bytes, applied, note);
        }
    }

    /// Keep only the few frames playback needs (BufferPlan.PlaybackFrames), whatever size is set: for "frame
    /// scrubbing off". Playing, skipping and jumping work as ever; stepping still works but has to wait for the
    /// decoder when it goes backward. Switching it off brings the set size back.
    public bool SmallBuffer
    {
        get { lock (_gate) return _smallBuffer; }
        set
        {
            lock (_gate)
            {
                if (value == _smallBuffer) return;
                _smallBuffer = value;
                ApplyBuffer(_media);
                _post(() => BufferChanged?.Invoke());
            }
        }
    }

    static string Size(long bytes) => $"{bytes / (double)BufferPlan.Gb:0.##} GB";

    /// Constructor: the size to start with. 0 = the default for this card.
    void StartBuffer(long bytes)
    {
        GpuFacts card = _gpu.Facts();
        _bufferLimits = BufferPlan.Limits(card.DedicatedBytes, card.SharedBytes);
        _bufferBytes = bytes > 0 ? Math.Clamp(bytes, _bufferLimits.Min, _bufferLimits.Max) : _bufferLimits.Default;
    }

    /// Opening thread: the cache for a file, at the size set at this moment.
    FrameCache NewCache(VideoIndex index)
    {
        long bytes; bool small;
        lock (_gate) (bytes, small) = (BufferNow, _smallBuffer);
        var cache = new FrameCache(index, _gpu, _renderer.Draws, bytes, _forceSoftware, small);
        cache.Dropped += OnCacheDropped;
        cache.Resized += () => _post(() => BufferChanged?.Invoke());
        return cache;
    }

    /// Called under _gate: give this file's cache the size that is set (it may have changed while the file was opening).
    void ApplyBuffer(Media? media) => media?.Cache.SetBudget(BufferNow, _smallBuffer);

    // ---- saving a clip ----

    /// Called under _gate: the size to use at this moment. Less than the size set while a clip is saved, if the encoder
    /// would not have room next to it: frames pushed out of the card's memory make every step wait.
    long BufferNow => _clipSaves == 0 ? _bufferBytes : Math.Min(_bufferBytes, BufferPlan.WhileSavingClip(_bufferLimits));

    /// ClipExporter.Save next to this player: a very large buffer makes room for the encoder first, and has the size set
    /// again when the save is over, however it ends. Returns at once; stepping and playing go on meanwhile.
    public async Task<ClipResult> SaveClip(ClipRequest request, IProgress<double>? progress, CancellationToken cancel)
    {
        ChangeClipSaves(1);
        try
        {
            // The encoder must not start before the room is there. (Not for ever: the decoder may have ended.)
            var waiting = Stopwatch.StartNew();
            while (Cache is { Resizing: true } && !cancel.IsCancellationRequested && waiting.Elapsed.TotalSeconds < 5) await Task.Delay(10).ConfigureAwait(false);
            return await ClipExporter.Save(request, progress, cancel).ConfigureAwait(false);
        }
        finally { ChangeClipSaves(-1); }
    }

    void ChangeClipSaves(int by)
    {
        lock (_gate)
        {
            _clipSaves += by;
            if (!BufferTestRunning) ApplyBuffer(_media); // the test sets its own sizes, and brings back the right one when it ends
        }
    }

    /// Decoder thread: the cache has destroyed a few textures. The render device holds its own side of each and
    /// frees it only when its queue moves on, which in a paused player may be never: move it on. The decoder waits
    /// for that (not for long: the render thread may have ended), so that the render thread never has more than
    /// a few to free at a time.
    void OnCacheDropped()
    {
        var done = new TaskCompletionSource();
        OnRenderThread(() => { _gpu.Render.ImmediateContext.Flush(); done.TrySetResult(); });
        done.Task.Wait(50);
    }

    /// Test only: behave as if the card had this much memory of its own and on loan (null = the real card again),
    /// and start at that card's default size.
    internal void PretendCard((long Dedicated, long Shared)? card)
    {
        lock (_gate)
        {
            _gpu.Pretend = card;
            StartBuffer(0);
            ApplyBuffer(_media);
            _post(() => BufferChanged?.Invoke());
        }
    }
}
