using System.IO;
using FFmpeg.AutoGen;
using FramePlayer.Core;

namespace FramePlayer.Engine;

/// Which pictures one press of the save key writes. A video that is not HDR always gives the standard one only.
public enum SavePictures { Standard, Hdr, Both }

/// One picture of a save: Path on success, else Problem.
public sealed record SavedPicture(bool Hdr, string? Path, SaveProblem? Problem);

/// What one press of the save key wrote: one picture, or the standard and the HDR one of the same frame, in
/// that order. Frame = the frame saved, -1 if nothing was on screen (Pictures then holds the reason once).
public sealed record FrameSave(int Frame, IReadOnlyList<SavedPicture> Pictures)
{
    public bool AllSaved => Pictures.All(p => p.Path != null);
}

public sealed partial class Player
{
    readonly List<Task> _saves = []; // guarded by _gate; running ones, and finished ones not yet cleared out
    FrameSaver? _saver;              // render thread

    /// Save the frame that is on screen now as PNG: the whole frame at full video size, with all rotation
    /// applied. The standard picture (8 or 16 bits) goes into one folder; the HDR picture, named with _hdr, into
    /// the other; with Both they are pictures of the same frame and carry the same number. Returns at once; the
    /// task ends when every file is complete, and never fails (see FrameSave).
    public Task<FrameSave> SaveFrame(SavePictures pictures, int standardBits, string standardFolder, string hdrFolder)
    {
        var done = new TaskCompletionSource<FrameSave>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            (Media? media, int frame, int rotation) = (_media, _onScreen, _view.Rotation);
            if (media == null || frame < 0 || _stop) return Task.FromResult(Nothing(-1));
            _saves.RemoveAll(s => s.IsCompleted);
            _saves.Add(done.Task);
            _jobs.Enqueue(() =>
            {
                try { DrawForSaving(media, frame, rotation, pictures, standardBits, standardFolder, hdrFolder, done); }
                catch (Exception e) { done.TrySetResult(new FrameSave(frame, [new SavedPicture(false, null, SaveTarget.Describe(e))])); }
            });
            Monitor.Pulse(_gate);
        }
        return done.Task;
    }

    /// Blocks until every save asked for so far is finished. Must be called before Dispose.
    public void WaitForSaves()
    {
        Task[] saves;
        lock (_gate) saves = [.. _saves];
        Task.WaitAll(saves);
    }

    static FrameSave Nothing(int frame) => new(frame, [new SavedPicture(false, null, new SaveProblem(SaveFailure.Other, "no picture is on screen"))]);

    /// Render thread, straight after the call: jobs come before steps.
    void DrawForSaving(Media media, int frame, int rotation, SavePictures pictures, int standardBits, string standardFolder, string hdrFolder, TaskCompletionSource<FrameSave> done)
    {
        CachedTexture? texture = _texture;
        if (media != _media || texture == null) { done.SetResult(Nothing(frame)); return; }
        FrameCache cache = _textureFrom!;
        FrameCache? owner = _beforeFrom;
        if (frame != _onScreen)
        {
            // The next step was already being drawn when the key was pressed. The picture before it is still there:
            // the cache keeps the neighbours of the current frame. Only after a jump it may be gone; then the new
            // picture is saved, under its own number.
            if (!_askedIsJump && Math.Abs(frame - _onScreen) == 1 && _renderer.DrawnBefore is { } before && owner != null) (texture, cache) = (before, owner);
            else frame = _onScreen;
        }
        VideoIndex index = media.Index;
        var drawn = new List<PictureToSave>(2);
        try
        {
            // Both are drawn now, from the same decoded frame; reading them back and writing the files comes later.
            if (!index.IsHdr || pictures != SavePictures.Hdr)
                drawn.Add(new(_renderer.DrawForSaving(cache, texture, index, rotation, standardBits == 16 ? 16 : 8, false), false, standardFolder));
            if (index.IsHdr && pictures != SavePictures.Standard)
                drawn.Add(new(_renderer.DrawForSaving(cache, texture, index, rotation, 16, true), true, hdrFolder));
        }
        catch { foreach (PictureToSave picture in drawn) _renderer.Recycle(picture.Image); throw; }
        _saver ??= new FrameSaver(_gpu.Render, _renderer, job => RunOnRenderThread(() => { job(); return 0; }));
        int saved = frame;
        // Numbers of the primaries are the same in FFmpeg and in the PNG (ITU-T H.273). An HDR file that names none is BT.2020.
        byte primaries = index.Primaries == AVColorPrimaries.AVCOL_PRI_UNSPECIFIED ? (byte)AVColorPrimaries.AVCOL_PRI_BT2020 : (byte)index.Primaries;
        _saver.Add([.. drawn], primaries, System.IO.Path.GetFileName(index.Path), index.Label(frame), results =>
            done.SetResult(new FrameSave(saved, [.. results.Select((r, i) => new SavedPicture(drawn[i].Hdr, r.Path, r.Problem))])));
    }
}
