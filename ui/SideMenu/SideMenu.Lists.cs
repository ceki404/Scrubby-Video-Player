using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>From the data to the rows of the three lists. Nothing here runs while a step key is held.</summary>
public sealed partial class SideMenu
{
    private const int DurationsPerTurn = 100;
    private const int MostSingleChanges = 100;
    private static readonly IReadOnlyList<TagDefinition> NoTags = [];
    private static readonly IReadOnlyDictionary<string, string> NoNotes = new Dictionary<string, string>();

    /// <summary>What a row of the shelf or the tree is to show.</summary>
    private readonly record struct RowSpec(string Key, RowKind Kind, string? PlaylistId, string? VideoId, string Path, string Title, string Second, string Duration, string Count, bool Missing, bool Expanded, bool HasNote = false);

    private readonly ConcurrentQueue<DurationResult> _durationsRead = new();
    private readonly Dictionary<string, RowModel> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _openPlaylists = [];
    private readonly DispatcherTimer _treeLater = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
    private ObservableCollection<RowModel> _folderRows = [], _likedRows = [], _treeRows = [];
    private IReadOnlyDictionary<string, IReadOnlyList<int>> _tagged = new Dictionary<string, IReadOnlyList<int>>();
    private FolderVideoList? _folder;
    private DurationQueue? _durations;
    private LikedShelf? _shelf;
    private PlaylistStore? _playlists;
    private TagStore? _tagStore;
    private NoteStore? _notes;
    private IReadOnlyDictionary<string, string> _noted = NoNotes;
    private TagSet _tagSet = TagSet.Default;
    private PlaySource _playing = PlaySource.Folder;
    private string? _shownFolder, _shownOpen;
    private int _durationsPending, _likedPending, _treePending, _tagsPending, _notesPending;

    /// <summary>The tags as they are set up (AppSettings.Tags): names and colours of the flags. Set it again when they change.</summary>
    public TagSet Tags
    {
        get => _tagSet;
        set
        {
            _tagSet = value;
            TagsChanged();
        }
    }

    /// <summary>The list the open video is played from: only there its row carries the marker (DESIGN.md 3.8).</summary>
    public PlaySource Playing
    {
        get => _playing;
        set
        {
            _playing = value;
            MarkOpen();
        }
    }

    /// <summary>The IDs of the playlists that show their videos. Setting it raises no event.</summary>
    public IReadOnlyCollection<string> OpenPlaylists
    {
        get => [.. _openPlaylists];
        set
        {
            _openPlaylists.Clear();
            _openPlaylists.UnionWith(value);
            PlaylistsChanged();
        }
    }

    /// <summary>Connects the menu to its data; call once. The caller keeps ownership of the objects. Without playlists, tags or notes those parts stay empty.</summary>
    public void Attach(FolderVideoList folder, DurationQueue durations, LikedShelf shelf, PlaylistStore? playlists = null, TagStore? tags = null, NoteStore? notes = null)
    {
        (_folder, _durations, _tagStore) = (folder, durations, tags);
        folder.Changed += OnFolderChanged;
        durations.DurationRead += OnDurationRead;
        _treeLater.Tick += (_, _) => PlaylistsChanged();
        if (tags != null) tags.Changed += OnTagsChanged;
        if (tags != null) _tagged = tags.ByPath();
        ShowFolder();
        SetLists(shelf, playlists, notes);
    }

    /// <summary>
    /// Another workspace: from now on the menu shows and changes these liked videos, playlists and notes. The caller
    /// disposes the old ones afterwards, and sets OpenPlaylists and Playing if they belong to the old lists.
    /// </summary>
    public void SetLists(LikedShelf shelf, PlaylistStore? playlists, NoteStore? notes)
    {
        DropLists();
        (_shelf, _playlists, _notes) = (shelf, playlists, notes);
        shelf.Changed += OnShelfChanged;
        if (playlists != null) playlists.Changed += OnPlaylistsChanged;
        if (notes != null) notes.Changed += OnNotesChanged;
        _noted = notes?.ByPath() ?? NoNotes;
        ShowLiked(byUser: false);
        ShowPlaylists();
        if (playlists is null) Sync(_treeList, ref _treeRows, []);
        ShowCounts();
        Recheck();
    }

    private void DropLists()
    {
        EndRename(save: false);
        EndNote(save: false);
        _treeLater.Stop();
        if (_shelf != null) _shelf.Changed -= OnShelfChanged;
        if (_playlists != null) _playlists.Changed -= OnPlaylistsChanged;
        if (_notes != null) _notes.Changed -= OnNotesChanged;
        (_shelf, _playlists, _notes) = (null, null, null);
    }

    /// <summary>Call before the objects are disposed.</summary>
    public void Detach()
    {
        if (_folder is null || _durations is null || _shelf is null) return;
        _folder.Changed -= OnFolderChanged;
        _durations.DurationRead -= OnDurationRead;
        if (_tagStore != null) _tagStore.Changed -= OnTagsChanged;
        DropLists();
        (_folder, _durations, _tagStore) = (null, null, null);
    }

    /// <summary>Missing entries are looked for again: when the window gets the focus and when the folder changes.</summary>
    private void Recheck()
    {
        _shelf?.RecheckAsync();
        _playlists?.RecheckAsync();
        _tagStore?.RecheckAsync();
        _notes?.RecheckAsync();
    }

    private void OnWindowActivated(object? sender, EventArgs e) => Recheck();

    // ---- Folder list ----

    /// <summary>After waiting input, and not while a step key is held.</summary>
    private void OnFolderChanged(object? sender, IReadOnlyList<FolderVideo> items) => Dispatcher.BeginInvoke(DispatcherPriority.Background, FolderChanged);

    private void FolderChanged()
    {
        if (Motion.PutOff(FolderChanged)) return;
        ShowFolder();
        Recheck(); // a renamed or deleted file may be a liked one, or one of a playlist
    }

    private void ShowFolder()
    {
        if (_folder is null) return;
        var items = _folder.Items;
        string? folder = _folder.Folder, open = items.FirstOrDefault(i => i.IsOpen)?.Path;
        var wanted = items.Select(i => i.Path).ToHashSet();
        int changes = wanted.Count(p => !_byPath.ContainsKey(p)) + _folderRows.Count(r => !wanted.Contains(r.Path));

        if (folder != _shownFolder || changes > MostSingleChanges)
        {
            _byPath.Clear();
            foreach (var item in items) _byPath[item.Path] = NewRow(item.Path);
            _folderRows = new ObservableCollection<RowModel>(items.Select(i => _byPath[i.Path]));
            _folderList.ItemsSource = _folderRows;
        }
        else if (changes > 0)
        {
            // Row by row, so the scroll position and the keyboard position stay.
            for (int i = _folderRows.Count - 1; i >= 0; i--)
            {
                if (wanted.Contains(_folderRows[i].Path)) continue;
                _byPath.Remove(_folderRows[i].Path);
                _folderRows.RemoveAt(i);
            }
            for (int i = 0; i < items.Count; i++)
            {
                if (i < _folderRows.Count && _folderRows[i].Path == items[i].Path) continue;
                _folderRows.Insert(i, _byPath[items[i].Path] = NewRow(items[i].Path));
            }
        }
        MarkFirst(_folderRows);

        Tip.SetText(_folderHeader, folder);
        bool scroll = open != null && (open != _shownOpen || folder != _shownFolder);
        (_shownFolder, _shownOpen) = (folder, open);
        MarkOpen();
        if (scroll) ScrollToOpen(_byPath[open!]);
        ShowCounts();
    }

    /// <summary>In a turn of its own, so that filling the list and scrolling it do not add up to one long pause.</summary>
    private void ScrollToOpen(RowModel row) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (row.IsOpen) _folderList.ScrollIntoView(row);
    });

    private RowModel NewRow(string path) => new(path) { Path = path, Duration = VideoFiles.FormatDuration(_durations?.Get(path)), Tags = TagsOf(path) };

    /// <summary>On the reading thread. Thousands may come at once: they are shown in small portions, after any input.</summary>
    private void OnDurationRead(object? sender, DurationResult result)
    {
        if (result.Duration is { } duration)
        {
            _shelf?.SetDuration(result.Path, duration);
            _playlists?.SetDuration(result.Path, duration);
        }
        _durationsRead.Enqueue(result);
        if (Interlocked.Exchange(ref _durationsPending, 1) == 0) Dispatcher.BeginInvoke(ShowDurations, DispatcherPriority.Background);
    }

    private void ShowDurations()
    {
        if (Motion.PutOff(ShowDurations)) return;
        Interlocked.Exchange(ref _durationsPending, 0);
        for (int i = 0; i < DurationsPerTurn && _durationsRead.TryDequeue(out var result); i++)
            if (_byPath.TryGetValue(result.Path, out var row)) row.Duration = VideoFiles.FormatDuration(result.Duration);
        if (!_durationsRead.IsEmpty && Interlocked.Exchange(ref _durationsPending, 1) == 0)
            Dispatcher.BeginInvoke(ShowDurations, DispatcherPriority.Background);
    }

    // ---- Liked ----

    /// <summary>Changes made on the interface thread come from the user: the list scrolls to what was added.</summary>
    private void OnShelfChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) LikedChangedByUser();
        else if (Interlocked.Exchange(ref _likedPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, LikedChanged);
    }

    private void LikedChangedByUser()
    {
        if (!Motion.PutOff(LikedChanged)) ShowLiked(byUser: true);
    }

    private void LikedChanged()
    {
        if (Motion.PutOff(LikedChanged)) return;
        Interlocked.Exchange(ref _likedPending, 0);
        ShowLiked(byUser: false);
    }

    private void ShowLiked(bool byUser)
    {
        if (_shelf is null) return;
        var wanted = _shelf.Items.Select(item => VideoSpec(item.Id, null, null, item, item.Duration)).ToList();
        var added = Sync(_likedList, ref _likedRows, wanted);
        MarkOpen();
        ShowCounts();
        if (byUser && added != null) _likedList.ScrollIntoView(added);
    }

    /// <summary>A video of the shelf or a playlist: its second line is the note, else the folder it is in.</summary>
    private RowSpec VideoSpec(string key, string? playlist, string? id, TrackedVideo video, TimeSpan? duration)
    {
        string? note = video.IsAvailable ? _noted.GetValueOrDefault(video.Path) : null;
        return new RowSpec(key, RowKind.Video, playlist, id, video.Path, "", !video.IsAvailable ? "Missing" : note ?? video.FolderPath,
            VideoFiles.FormatDuration(duration), "", !video.IsAvailable, false, note != null);
    }

    // ---- Notes ----

    private void OnNotesChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) NotesChanged();
        else if (Interlocked.Exchange(ref _notesPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, NotesChanged);
    }

    private void NotesChanged()
    {
        if (Motion.PutOff(NotesChanged)) return;
        Interlocked.Exchange(ref _notesPending, 0);
        _noted = _notes?.ByPath() ?? NoNotes;
        ShowLiked(byUser: false);
        ShowPlaylists();
    }

    // ---- Playlists ----

    /// <summary>
    /// A change the user made shows at once. Changes from other threads (durations being read, files found again) may
    /// come by the thousand: the tree, which can be 2,000 rows, is gone through for them at most five times a second.
    /// </summary>
    private void OnPlaylistsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) PlaylistsChanged();
        else if (Interlocked.Exchange(ref _treePending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, _treeLater.Start);
    }

    private void PlaylistsChanged()
    {
        if (Motion.PutOff(PlaylistsChanged)) return;
        _treeLater.Stop();
        Interlocked.Exchange(ref _treePending, 0);
        ShowPlaylists();
    }

    /// <summary>The tree as a flat list: each playlist, and under the open ones their videos in the order added.</summary>
    private void ShowPlaylists()
    {
        if (_playlists is null) return;
        var wanted = new List<RowSpec>();
        foreach (var list in _playlists.Items)
        {
            bool open = _openPlaylists.Contains(list.Id);
            wanted.Add(new RowSpec("p/" + list.Id, RowKind.Playlist, list.Id, null, "", list.Name, "", "", list.Videos.Count.ToString(), false, open));
            if (!open) continue;
            foreach (var video in list.Videos)
                wanted.Add(VideoSpec($"v/{list.Id}/{video.Id}", list.Id, video.Id, video, video.Duration));
            if (list.Videos.Count == 0) wanted.Add(new RowSpec("n/" + list.Id, RowKind.Note, list.Id, null, "", "No videos yet", "", "", "", false, false));
        }
        Sync(_treeList, ref _treeRows, wanted);
        MarkOpen();
        ShowCounts();
    }

    private void SetOpen(string playlistId, bool open)
    {
        if (!(open ? _openPlaylists.Add(playlistId) : _openPlaylists.Remove(playlistId))) return;
        ShowPlaylists();
        OpenPlaylistsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Tags ----

    private void OnTagsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) TagsChanged();
        else if (Interlocked.Exchange(ref _tagsPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, TagsChanged);
    }

    /// <summary>The flags of every row, after tags were given or taken, or their number, names or colours changed.</summary>
    private void TagsChanged()
    {
        if (Motion.PutOff(TagsChanged)) return;
        Interlocked.Exchange(ref _tagsPending, 0);
        if (_tagStore != null) _tagged = _tagStore.ByPath();
        foreach (var rows in new[] { _folderRows, _likedRows, _treeRows })
            foreach (var row in rows)
                if (row.Kind == RowKind.Video) row.Tags = TagsOf(row.Path);
    }

    private IReadOnlyList<TagDefinition> TagsOf(string path)
    {
        if (!_tagged.TryGetValue(path, out var indexes)) return NoTags;
        var tags = new List<TagDefinition>(indexes.Count);
        foreach (int index in indexes)
            if (_tagSet[index] is { } tag) tags.Add(tag);
        return tags;
    }

    // ---- Shared ----

    /// <summary>The open look on the open video's rows in every list; the marker only in the list being played.</summary>
    private void MarkOpen()
    {
        string? playlist = _playing.Kind == PlaySourceKind.Playlist ? _playing.PlaylistId : null;
        if (_folder != null)
            foreach (var item in _folder.Items)
                if (_byPath.TryGetValue(item.Path, out var row)) Mark(row, item.IsOpen, _playing.Kind == PlaySourceKind.Folder);
        foreach (var row in _likedRows) Mark(row, IsOpenVideo(row), _playing.Kind == PlaySourceKind.Liked);
        foreach (var row in _treeRows)
        {
            bool playing = playlist != null && row.PlaylistId == playlist;
            if (row.Kind == RowKind.Playlist) row.IsPlaying = playing;
            else if (row.Kind == RowKind.Video) Mark(row, IsOpenVideo(row), playing);
        }

        static void Mark(RowModel row, bool open, bool playedHere) => (row.IsOpen, row.IsPlaying) = (open, open && playedHere);
    }

    private bool IsOpenVideo(RowModel row) => !row.IsMissing && _shownOpen != null && string.Equals(row.Path, _shownOpen, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Makes the rows of a list those wanted, in that order. Rows that stay keep their model, so what is on screen,
    /// the scroll position and the keyboard position stay too; nothing is animated. Returns a row that was added.
    /// </summary>
    private RowModel? Sync(VideoListBox list, ref ObservableCollection<RowModel> rows, List<RowSpec> wanted)
    {
        var have = rows.ToDictionary(r => r.Key);
        var keys = wanted.Select(w => w.Key).ToHashSet();
        int changes = wanted.Count(w => !have.ContainsKey(w.Key)) + rows.Count(r => !keys.Contains(r.Key));
        RowModel? added = null;

        RowModel Make(RowSpec spec) => added = new RowModel(spec.Key) { Kind = spec.Kind, PlaylistId = spec.PlaylistId, VideoId = spec.VideoId };

        if (changes > MostSingleChanges)
        {
            // All at once, and back to where the list was.
            var scroller = Scroller(list);
            double offset = scroller?.VerticalOffset ?? 0;
            var selected = list.SelectedItem as RowModel;
            bool focused = list.IsKeyboardFocusWithin;
            rows = new ObservableCollection<RowModel>(wanted.Select(w => have.TryGetValue(w.Key, out var row) ? row : Make(w)));
            list.ItemsSource = rows;
            if (selected != null && keys.Contains(selected.Key))
            {
                list.SelectedItem = selected;
                if (focused) list.FocusRow(selected);
            }
            scroller?.ScrollToVerticalOffset(offset);
        }
        else
        {
            for (int i = rows.Count - 1; i >= 0; i--)
                if (!keys.Contains(rows[i].Key)) rows.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < rows.Count && rows[i].Key == wanted[i].Key) continue;
                if (have.TryGetValue(wanted[i].Key, out var old)) rows.Move(rows.IndexOf(old), i);
                else rows.Insert(i, Make(wanted[i]));
            }
        }

        bool notes = false;
        for (int i = 0; i < wanted.Count; i++)
        {
            notes |= rows[i].HasNote != wanted[i].HasNote;
            var (row, spec) = (rows[i], wanted[i]);
            (row.Path, row.Title, row.SecondLine, row.Duration, row.Count, row.IsMissing, row.IsExpanded, row.HasNote) = (spec.Path, spec.Title, spec.Second, spec.Duration, spec.Count, spec.Missing, spec.Expanded, spec.HasNote);
            if (spec.Kind == RowKind.Video) row.Tags = TagsOf(spec.Path);
        }
        if (notes) list.FitRows(); // the one under the pointer may have grown for a note that is gone
        MarkFirst(rows);
        return added;
    }

    /// <summary>Only the first row has no hairline above it.</summary>
    private static void MarkFirst(ObservableCollection<RowModel> rows)
    {
        for (int i = 0; i < rows.Count; i++) rows[i].IsFirst = i == 0;
    }

    private static ThinScrollViewer? Scroller(System.Windows.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ThinScrollViewer found) return found;
            if (Scroller(child) is { } deeper) return deeper;
        }
        return null;
    }
}
