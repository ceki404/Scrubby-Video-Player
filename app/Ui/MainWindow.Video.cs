using System.IO;
using System.Windows;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// Opening videos, what the pane shows meanwhile, and saving frames.
sealed partial class MainWindow
{
    readonly DispatcherTimer _slowOpening = new() { Interval = TimeSpan.FromSeconds(2) };
    string? _open;    // the video that is open
    string? _opening; // the one asked for last, until it is open or has failed
    bool _playWhenOpen; // the one being opened starts playing: Previous and Next keep the play state

    /// Open a video, to be played from its folder. Returns at once.
    public void Open(string path) => Open(path, PlaySource.Folder);

    /// <param name="source">The list it is played from: the one it was opened from.</param>
    void Open(string path, PlaySource source, bool play = false)
    {
        if (_closed) return;
        path = Path.GetFullPath(path);
        ReleaseSteps();
        _player.Pause();
        ShowClosed();
        (_opening, _playWhenOpen) = (path, play);
        _tidyMemory = false; // not while the new one appears: that comes at the rest after its first picture
        _subtitles.Forget();
        _subtitlesWanted = false;
        PlayFrom(source);
        ShowName(path);
        _message.ShowNothing();
        _slowOpening.Start();
        _player.Open(path);
    }

    /// Open it when the program the file was dropped from has been answered.
    void OpenSoon(string path) => Dispatcher.BeginInvoke(() => Open(path));

    /// The state without a video: black or a message in the pane, the controls greyed out.
    void ShowClosed()
    {
        (_open, _opening, _playWhenOpen) = (null, null, false);
        _slowOpening.Stop();
        _bar.SetVideo(null);
        _loop = LoopRange.None(0);
        _moreMenu.VideoPath = null; // closes the menu
        _smart.Forget();
        ShowName(null);
        ShowNeighbours();
        _performance.TellChanged();
        _message.ShowNoVideo();
        _message.Visibility = Visibility.Visible;
        _video.Visibility = Visibility.Hidden;
    }

    void OnSlowOpening(object? sender, EventArgs e)
    {
        _slowOpening.Stop();
        if (Path.GetFileName(_opening) is { } name) _top.OpeningName = name;
    }

    void OnFileOpened()
    {
        if (_opening == null || _player.Index is not { } index || index.Path != _opening) return; // another one was asked for since
        (_open, _opening) = (_opening, null);
        _top.OpeningName = null;
        _bar.SetVideo(index.Timeline, _player.HasAudio);
        _loop = LoopRange.None(index.Count);
        (_moreMenu.VideoPath, _moreMenu.VideoDuration) = (_open, _durations.Get(_open));
        _touches = _player.ViewTouches;
        CheckLiked();
        _folder.SetOpenVideo(_open);
        ShowNeighbours();
        _performance.TellChanged();
        if (_player.ShownFrame >= 0) ShowVideo();
        if (_playWhenOpen) _player.Play();
        _playWhenOpen = false;
    }

    /// The first picture is there.
    void ShowVideo()
    {
        _slowOpening.Stop();
        _video.Visibility = Visibility.Visible;
        _message.Visibility = Visibility.Collapsed;
        _tidyMemory = true;
        _afterStepping.Stop();
        _afterStepping.Start();
    }

    async void OnOpenFailed(string path, string reason)
    {
        if (path != _opening) return;
        string text = await Task.Run(() => WhyNot(path, reason)); // looks at the file: a dead network drive takes its time
        if (path == _opening && !_closed) ShowFailure(path, text);
    }

    /// The open file broke off: it became unreadable, or the graphics card gave up.
    void OnPlayerFailed(string reason)
    {
        if (!_closed && (_open ?? _opening) is { } path) ShowFailure(path, WhyNot(path, reason));
    }

    void ShowFailure(string path, string reason)
    {
        _player.Close(); // after a failed opening the engine still has the video before it
        ShowClosed();
        ShowName(path);
        _message.ShowCannotOpen(reason);
        _folder.SetOpenVideo(path); // its neighbours stay within reach
    }

    /// One line with the file name.
    static string WhyNot(string path, string reason)
    {
        string name = Path.GetFileName(path);
        try { File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException) { return $"{name} can't be found."; }
        catch (UnauthorizedAccessException) { return $"Windows does not let you read {name}."; }
        catch (IOException) { return $"{name} can't be read. Another program may be using it, or the drive is gone."; }
        if (reason.StartsWith("Cannot open")) return $"{name} is damaged or not a video.";
        if (reason.StartsWith("No video")) return $"{name} has no picture in it.";
        string line = reason.Split('\n')[0].Trim().Replace(path, name);
        return line.Contains(name) ? line : $"{name}: {line}";
    }

    void ShowName(string? path)
    {
        _top.OpeningName = null;
        _top.FileName = Path.GetFileName(path);
        Title = _top.WindowTitle;
    }

    /// The open file got another name in its folder.
    void FollowRename()
    {
        if (_open == null || _folder.OpenPath is not { } now || now == _open) return;
        _open = now;
        _moreMenu.VideoPath = now;
        ShowName(now);
        CheckLiked();
    }

    /// Whether the open video is on the shelf. Looks at the file, so not on this thread.
    async void CheckLiked()
    {
        if (_open is not { } path) return;
        LikedShelf shelf = _shelf;
        bool liked = await Task.Run(() => shelf.IsLiked(path));
        if (path == _open && shelf == _shelf && _bar.IsLiked != liked) _bar.IsLiked = liked;
    }

    // ---- saving ----

    /// One press: the standard picture, the HDR picture or both of the frame on screen (SPEC V11).
    async void SaveFrame()
    {
        AppSettings settings = _settings.Current;
        SavePictures pictures = settings.SaveMode switch { SaveMode.Hdr => SavePictures.Hdr, SaveMode.Both => SavePictures.Both, _ => SavePictures.Standard };
        SaveFolders folders = _workspaces.ActiveFolders;
        Task<FrameSave> save = _player.SaveFrame(pictures, (int)settings.StandardDepth, folders.Pictures, folders.Hdr);
        if (await Task.WhenAny(save, Task.Delay(300)) != save && !_closed) Notify(Notice.Saving());
        FrameSave result = await save;
        if (_closed) return;
        if (result.Pictures.FirstOrDefault(p => p.Path == null) is { } failed)
            Notify(Notice.SaveFailed(Notice.Reason(failed.Problem!), failed.Problem!.FolderIsTheCause ? ShowSavingSettings : null));
        else
        {
            string path = result.Pictures[0].Path!; // of two, the standard picture
            _bar.ShowSaved();
            Notify(Notice.Saved(Path.GetFileName(path), () => ShowFile(path), standardAndHdr: result.Pictures.Count == 2));
        }
    }

    /// The folders of the workspace in use: those of the default one are in the section itself.
    void ShowSavingSettings()
    {
        OpenSettings();
        if (_workspaces.Active is { IsDefault: false } active)
        {
            _settingsWindow!.WorkspacesPage!.Select(active.Id);
            _settingsWindow.OpenWorkspaces();
        }
        else _settingsWindow!.Open(SettingsSection.Saving);
    }
}
