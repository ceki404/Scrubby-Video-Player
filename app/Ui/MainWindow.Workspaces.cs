using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// Workspaces (SPEC W2): the selector in the top bar, and the liked videos, playlists and notes of the one in use.
/// With workspaces off that is always the default one, whose lists lie in the data folder itself.
sealed partial class MainWindow
{
    readonly WorkspaceStore _workspaces;
    LikedShelf _shelf;
    PlaylistStore _playlists;
    NoteStore _notes;
    string? _wantedWorkspace; // chosen in the selector, and not yet the active one

    internal WorkspaceStore Workspaces => _workspaces;
    internal NoteStore Notes => _notes;

    void ConnectWorkspaces()
    {
        _workspaces.Changed += (_, _) => ShowWorkspaces();
        _workspaces.ActiveChanged += (_, _) => SwapLists();
        _top.WorkspaceChosen += (_, id) =>
        {
            ReleaseSteps();
            _wantedWorkspace = id;
            ChooseWorkspace();
        };
        WatchLists();
    }

    /// Reads and writes files and fills lists: not before the stepping has been over for a while.
    void ChooseWorkspace()
    {
        if (_closed || _wantedWorkspace is not { } id || Motion.PutOff(ChooseWorkspace)) return;
        _wantedWorkspace = null;
        _workspaces.Choose(id); // raises ActiveChanged
    }

    /// The selector; there is none while workspaces are off.
    void ShowWorkspaces() => _top.ShowWorkspaces(_settings.Current.WorkspacesOn ? _workspaces.Items : null, _workspaces.Active.Id);

    (LikedShelf, PlaylistStore, NoteStore) OpenLists()
    {
        string folder = _workspaces.ListsFolder(_workspaces.Active.Id);
        return (new LikedShelf(folder), new PlaylistStore(folder), new NoteStore(folder));
    }

    void WatchLists()
    {
        _shelf.Changed += OnShelfChanged;
        _playlists.Changed += OnListChanged;
    }

    /// Another workspace is the active one: by the selector, or by the settings window, which took the keyboard and so
    /// ended any stepping. The open video stays as it is. The old lists are closed when this returns: a workspace that
    /// is being deleted loses its files right after.
    void SwapLists()
    {
        var (shelf, playlists, notes) = (_shelf, _playlists, _notes);
        shelf.Changed -= OnShelfChanged;
        playlists.Changed -= OnListChanged;
        _more.Close();
        (_shelf, _playlists, _notes) = OpenLists();
        WatchLists();
        _moreMenu.Playlists = _playlists;
        _side.SetLists(_shelf, _playlists, _notes); // which playlists are open goes by their IDs, those of all workspaces together
        if (_source.Kind != PlaySourceKind.Folder) PlayFrom(PlaySource.Folder); // it was a list of the old workspace
        _top.Notices.Dismiss(); // its Undo would go to the old lists
        ShowWorkspaces();
        CheckLiked();
        shelf.Dispose();
        playlists.Dispose();
        notes.Dispose();
        if (_open == null) return;
        _tidyMemory = true; // what the lists leave behind, at the next rest
        _afterStepping.Stop();
        _afterStepping.Start();
    }

    // The lists may change on other threads. After waiting input.
    void OnShelfChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(CheckLiked);
        OnListChanged(sender, e);
    }

    void OnListChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNeighbours);
}
