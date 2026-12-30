using System.IO;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// The loop range of the open video and saving it as a clip (SPEC V5).
sealed partial class MainWindow
{
    /// Null when this PC can save clips, else why not. Asking tries the encoders, so not on the interface thread.
    readonly Task<string?> _noEncoder = Task.Run(ClipExporter.Unavailable);
    LoopRange _loop = LoopRange.None(0);
    CancellationTokenSource? _clipCancel; // not null = a clip is being saved
    Task? _clipWork;

    void ConnectLoop()
    {
        _bar.LoopRangeClicked += (_, _) => Run(PlayerAction.LoopRange);
        _bar.SaveClipClicked += (_, _) => Run(PlayerAction.SaveClip);
        _bar.CancelClipClicked += (_, _) => _clipCancel?.Cancel();
        _bar.Timeline.LoopChanged += (_, range) => SetLoop(range, dragged: true);
        _bar.CanSaveClips = false;
        _noEncoder.ContinueWith(probe => Dispatcher.BeginInvoke(() => _bar.CanSaveClips = probe.Result == null));
    }

    /// <param name="dragged">By a handle on the timeline: the bar shows it already.</param>
    void SetLoop(LoopRange range, bool dragged = false)
    {
        _loop = range;
        if (!dragged) _bar.Loop = range;
        if (range.IsOn) _player.SetLoopRange(range.Start, range.End); else _player.ClearLoopRange();
    }

    /// The Loop range button or key: on and off. The range itself is kept.
    void SwitchLoop(bool byKey)
    {
        SetLoop(_loop.Toggle(Math.Max(_player.ShownFrame, 0)));
        if (byKey) Notify(Notice.LoopRange(_loop.IsOn));
    }

    /// The keys for the start and the end of the range: at the frame on screen, and the range is on.
    void SetLoopEnd(bool start)
    {
        if (_player.Index is not { } index) return;
        int frame = Math.Max(_player.ShownFrame, 0);
        SetLoop(start ? _loop.SetStart(frame) : _loop.SetEnd(frame));
        Notify(start ? Notice.LoopStart(PositionLabel.Format(index.Timeline, _loop.Start)) : Notice.LoopEnd(PositionLabel.Format(index.Timeline, _loop.End)));
    }

    /// The Save clip button or key: the range as a new video file in the clips folder. One clip at a time; the clip
    /// keeps the range it started with. Stepping and playing go on meanwhile.
    async void SaveClip(bool byKey)
    {
        if (_clipCancel != null) return;
        var cancel = _clipCancel = new CancellationTokenSource();
        if (await _noEncoder != null) { _clipCancel = null; if (byKey) Notify(Notice.NoEncoder()); return; }
        if (_closed || _open is not { } source || _player.Index is not { } index || !_loop.IsOn)
        {
            _clipCancel = null;
            if (byKey && !_closed) Notify(Notice.SetLoopRangeFirst());
            return;
        }
        (int first, int last) = (_loop.Start, _loop.End);
        string folder = _workspaces.ActiveFolders.Clips, from = PositionLabel.Format(index.Timeline, first), to = PositionLabel.Format(index.Timeline, last);
        int turns = _player.View.Rotation / 90;
        void Show(double share)
        {
            if (_clipCancel != cancel || _closed) return; // a late report of a clip that is over, or of a window that is gone
            _bar.ClipProgress = share;
            NotifyProgress(Notice.SavingClip(share, cancel.Cancel));
        }
        var progress = new Progress<double>(Show); // reports arrive here later, on this thread: the clip never waits for the interface
        Show(0);
        // The name and the file are made off this thread: both use the disk.
        Task<(SaveProblem? Problem, ClipResult? Result)> work = Task.Run(async () =>
        {
            SaveReservation place = ClipName.Reserve(folder, source, from, to);
            if (place.Path == null) return (place.Problem, (ClipResult?)null);
            place.Cancel(); // only the name is wanted: the file appears there when the clip is complete
            return ((SaveProblem?)null, await _player.SaveClip(new ClipRequest(source, first, last, place.Path, turns), progress, cancel.Token));
        });
        _clipWork = work;
        (SaveProblem? problem, ClipResult? result) = await work;
        if (_closed) return;
        (_clipCancel, _clipWork) = (null, null);
        NotifyProgress(null);
        if (result is { Outcome: ClipOutcome.Saved, Path: { } path })
        {
            _bar.ShowClipSaved();
            Notify(Notice.ClipSaved(Path.GetFileName(path), () => ShowFile(path)));
            return;
        }
        _bar.ClipProgress = null;
        problem ??= result?.Problem;
        if (problem != null) Notify(Notice.ClipFailed(Notice.Reason(problem), problem.FolderIsTheCause ? ShowSavingSettings : null));
        else if (result!.Outcome == ClipOutcome.Cancelled) Notify(Notice.ClipNotSaved());
        else Notify(Notice.ClipFailed(result.Message ?? "", null));
    }

    /// The window closes: a clip that is being saved is given up, and its half-written file is gone before the app is.
    void StopClip()
    {
        _clipCancel?.Cancel();
        try { _clipWork?.Wait(); } catch (AggregateException) { }
    }

    // ---- for the app test ----

    internal LoopRange Loop => _loop;
    internal bool IsSavingClip => _clipCancel != null;
}
