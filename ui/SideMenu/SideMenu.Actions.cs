using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>What the rows do: clicks, their own keys, right-click menus (DESIGN.md 3.9), renaming a playlist, typing a note.</summary>
public sealed partial class SideMenu
{
    private static readonly TimeSpan UndoTime = TimeSpan.FromSeconds(6);

    private RowModel? _renaming;
    private IInputElement? _focusBeforeRename;

    private (VideoListBox List, RowModel Row, VideoRow Container, IInputElement? FocusBefore)? _noting;

    /// <summary>The field in which a note is being typed; null when none is.</summary>
    internal TextField? NoteField { get; private set; }

    /// <summary>The field in which a playlist is being renamed; null when none is.</summary>
    internal TextField? RenameField { get; private set; }

    // ---- Clicks and keys ----

    /// <summary>A click or Enter on a video. The open video does nothing, unless it is played from another list.</summary>
    private void Open(RowModel row, PlaySource from)
    {
        if (row.Kind != RowKind.Video || row.IsMissing) return;
        if (!row.IsOpen) OpenRequested?.Invoke(this, new OpenRequest(row.Path, from));
        else if (from != _playing) PlaySourceChosen?.Invoke(this, from);
    }

    private void ActivateTreeRow(RowModel row)
    {
        if (row.Kind == RowKind.Playlist) SetOpen(row.PlaylistId!, !row.IsExpanded);
        else Open(row, PlaySource.Playlist(row.PlaylistId!));
    }

    /// <summary>The tree's own keys: Left closes or goes to the playlist, Right opens, F2 renames, Delete removes.</summary>
    private bool TreeKey(RowModel row, Key key)
    {
        bool isList = row.Kind == RowKind.Playlist;
        switch (key)
        {
            case Key.Left when isList && row.IsExpanded:
                SetOpen(row.PlaylistId!, false);
                return true;
            case Key.Left when !isList && _treeRows.FirstOrDefault(r => r.Kind == RowKind.Playlist && r.PlaylistId == row.PlaylistId) is { } parent:
                _treeList.FocusRow(parent);
                return true;
            case Key.Right when isList && !row.IsExpanded:
                SetOpen(row.PlaylistId!, true);
                return true;
            case Key.F2 when isList:
                BeginRename(row);
                return true;
            case Key.Delete when isList:
                KeepRing(_treeList, () => DeletePlaylist(row));
                return true;
            case Key.Delete when row.Kind == RowKind.Video:
                KeepRing(_treeList, () => RemoveFromPlaylist(row));
                return true;
            default:
                return false;
        }
    }

    /// <summary>When the row with the ring goes away, the ring moves to the row that takes its place.</summary>
    private static void KeepRing(VideoListBox list, Action remove)
    {
        int index = list.SelectedIndex;
        bool focused = list.IsKeyboardFocusWithin;
        remove();
        if (!focused || list.Items.Count == 0 || list.SelectedItem != null) return;
        for (int i = Math.Min(index, list.Items.Count - 1); i >= 0; i--)
            if (list.Items[i] is RowModel { Kind: not RowKind.Note } next) { list.FocusRow(next); return; }
    }

    // ---- Menus ----

    internal ContextMenu FolderMenu(RowModel row)
    {
        bool liked = _shelf?.IsLiked(row.Path) == true;
        return Menu(row.Path,
            [OpenItem(row, PlaySource.Folder), liked ? Menus.Item("Unlike", () => _shelf?.Unlike(row.Path)) : Menus.Item("Like", () => _shelf?.Like(row.Path, _durations?.Get(row.Path)))],
            [Menus.Item("Show in File Explorer", () => ShowInExplorer(row.Path))]);
    }

    internal ContextMenu LikedMenu(RowModel row) => row.IsMissing
        ? Menus.Menu(Menus.Item("Locate…", () => LocateLiked(row)), Menus.Item("Remove", () => RemoveLiked(row)))
        : Menu(row.Path,
            [OpenItem(row, PlaySource.Liked), Menus.Item("Unlike", () => RemoveLiked(row))],
            [.. NoteItems(_likedList, row), Menus.Item("Show in File Explorer", () => ShowInExplorer(row.Path))]);

    internal ContextMenu? TreeMenu(RowModel row) => row.Kind switch
    {
        // After the menu has closed and the focus is back where it was.
        RowKind.Playlist => Menus.Menu(Menus.Item("Rename", () => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => BeginRename(row))), Menus.Danger("Delete", () => DeletePlaylist(row))),
        RowKind.Video when row.IsMissing => Menus.Menu(Menus.Item("Locate…", () => LocateInPlaylist(row)), Menus.Item("Remove from playlist", () => RemoveFromPlaylist(row))),
        RowKind.Video => Menu(row.Path,
            [OpenItem(row, PlaySource.Playlist(row.PlaylistId!))],
            [.. NoteItems(_treeList, row), Menus.Item("Show in File Explorer", () => ShowInExplorer(row.Path)), Menus.Item("Remove from playlist", () => RemoveFromPlaylist(row))]),
        _ => null,
    };

    private MenuItem OpenItem(RowModel row, PlaySource from)
    {
        var item = Menus.Item("Open", () => Open(row, from));
        item.IsEnabled = !row.IsOpen;
        return item;
    }

    /// <summary>
    /// First items · — · one item per tag that is set up, with its flag and a tick · — · last items. Choosing a tag
    /// ticks or unticks it and closes the menu. With no tags set up the tag items and both dividers are left out.
    /// </summary>
    private ContextMenu Menu(string path, MenuItem[] first, MenuItem[] last)
    {
        var tags = _tagStore is null ? [] : _tagSet.Active;
        var has = tags.Count == 0 ? [] : _tagStore!.TagsOf(path);
        var items = new List<Control>(first);
        if (tags.Count > 0)
        {
            items.Add(Menus.Separator());
            foreach (var tag in tags)
                items.Add(Menus.Tick(tag.Name, has.Contains(tag.Index), on => _tagStore?.Set(path, tag.Index, on), staysOpen: false, flag: TagFlags.ColorName(tag.Colour)));
            items.Add(Menus.Separator());
        }
        items.AddRange(last);
        return Menus.Menu([.. items]);
    }

    // ---- Liked ----

    private void OnRowButton(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not KitButton { DataContext: RowModel row, Tag: string what }) return;
        e.Handled = true;
        if (what == "locate") LocateLiked(row); else RemoveLiked(row);
    }

    /// <summary>Unlike or Remove on the shelf: at once, with Undo.</summary>
    private bool RemoveLiked(RowModel row, bool fromKeyboard = false)
    {
        void Remove()
        {
            // Undo belongs to this shelf, also after a change of workspace.
            if (_shelf is { } shelf && shelf.Remove(row.Key)) NoticeRequested?.Invoke(this, Undoable("Removed from Liked", () => shelf.UndoRemove()));
        }
        if (fromKeyboard) KeepRing(_likedList, Remove); else Remove();
        return true;
    }

    private void LocateLiked(RowModel row)
    {
        if (Choose(row) is { } chosen) _shelf?.Locate(row.Key, chosen);
    }

    /// <summary>The file dialog, in the folder the video was last seen in if that exists, else the open video's folder.</summary>
    private string? Choose(RowModel row)
    {
        string? folder = Path.GetDirectoryName(row.Path);
        return ChooseVideo(Directory.Exists(folder) ? folder : _folder?.Folder);
    }

    // ---- Playlists ----

    /// <summary>At once, with Undo: that brings the playlist back with its videos and its place.</summary>
    private void DeletePlaylist(RowModel row)
    {
        if (_renaming == row) EndRename(save: false);
        if (_playlists is { } lists && lists.Delete(row.PlaylistId!))
            NoticeRequested?.Invoke(this, Undoable("Playlist deleted", () => lists.UndoDelete(), row.Name));
    }

    /// <summary>At once, with Undo. Undo puts an available video back at the end of the playlist; a missing one cannot be put back.</summary>
    private void RemoveFromPlaylist(RowModel row)
    {
        if (_playlists is not { } lists || row.VideoId is null || lists.Find(row.PlaylistId!)?.Videos.FirstOrDefault(v => v.Id == row.VideoId) is not { } video) return;
        if (!lists.RemoveVideo(row.PlaylistId!, video.Id)) return;
        string list = row.PlaylistId!;
        NoticeRequested?.Invoke(this, Undoable("Removed from playlist", video.IsAvailable ? () => lists.Add(list, video.Path, video.Duration) : null));
    }

    /// <summary>Points a missing video of a playlist to a file the user chose. A file the playlist already has: the two become one.</summary>
    private void LocateInPlaylist(RowModel row)
    {
        if (_playlists is not { } lists || row.VideoId is null || Choose(row) is not { } chosen) return;
        lists.Add(row.PlaylistId!, chosen, _durations?.Get(chosen));
        if (lists.Containing(chosen).Contains(row.PlaylistId!)) lists.RemoveVideo(row.PlaylistId!, row.VideoId);
    }

    /// <summary>
    /// The name becomes a text field in place, all selected. Enter saves, Esc or a click elsewhere gives up. An empty
    /// name or the name of another playlist is refused: the field turns "danger" and stays open.
    /// </summary>
    internal void BeginRename(RowModel row)
    {
        EndRename(save: false);
        EndNote(save: false);
        if (row.Kind != RowKind.Playlist || _playlists is null) return;
        var before = Keyboard.FocusedElement;
        if (_treeList.DressedRowOf(row) is not { } container || container.Part<Decorator>("RenameHost") is not { } host) return;

        var field = RowField(row.Name, "Playlist name", 80, EndRename);
        (_renaming, RenameField, _focusBeforeRename) = (row, field, before);
        host.Child = field;
        if (container.NameText is { } name) name.Visibility = Visibility.Hidden;
        container.UpdateLayout();
        field.Box.Focus();
        field.Box.SelectAll();
    }

    /// <summary>A text field inside a row. Enter ends it with save, Esc or a click elsewhere without.</summary>
    private static TextField RowField(string text, string name, int maxLength, Action<bool, bool> end)
    {
        var field = new TextField { Text = text };
        (field.ErrorElement.Height, field.ErrorElement.Margin) = (0, default); // a row has no room for the sentence: screen readers get it
        field.Field.SetResourceReference(HeightProperty, "small-button-h");
        field.Box.Padding = new Thickness(Metrics.Space2 - 2, 0, Metrics.Space2 - 2, 0);
        field.Box.MaxLength = maxLength;
        AutomationProperties.SetName(field.Box, name);
        field.Submitted += (_, _) => end(true, true);
        field.Cancelled += (_, _) => end(false, true);
        field.Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return; // also with nothing typed: Esc always gives up
            e.Handled = true;
            end(false, true);
        };
        field.Box.LostKeyboardFocus += (_, _) => end(false, false); // a click elsewhere
        field.Unloaded += (_, _) => end(false, false); // its row went away
        return field;
    }

    internal void EndRename(bool save, bool refocus = true)
    {
        if (_renaming is not { } row || RenameField is not { } field) return;
        if (save && _playlists is { } lists)
        {
            string name = field.Text.Trim();
            string? refused = name.Length == 0 ? "Type a name."
                : lists.Items.Any(p => p.Id != row.PlaylistId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ? "There is already a playlist with this name."
                : null;
            if (refused != null)
            {
                field.Error = refused; // the edge turns "danger"; the next keystroke clears it
                AutomationProperties.SetHelpText(field.Box, refused);
                return;
            }
            lists.Rename(row.PlaylistId!, name);
        }

        var before = _focusBeforeRename;
        bool typing = field.Box.IsKeyboardFocused;
        (_renaming, RenameField, _focusBeforeRename) = (null, null, null);
        if (field.Parent is Decorator host) host.Child = null;
        if (_treeList.RowOf(row) is { NameText: { } shown }) shown.Visibility = Visibility.Visible;
        if (!refocus || !typing) return;
        // Back to where the keyboard was: the playlist's row after F2, else whatever had the focus.
        if (_treeList.SelectedItem == row && _treeRows.Contains(row)) _treeList.FocusRow(row);
        else before?.Focus();
    }

    // ---- Notes ----

    private MenuItem[] NoteItems(VideoListBox list, RowModel row)
    {
        if (_notes is null) return [];
        // After the menu has closed and the focus is back where it was.
        MenuItem Type(string text) => Menus.Item(text, () => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => BeginNote(list, row)));
        return row.HasNote ? [Type("Edit note…"), Menus.Item("Remove note", () => RemoveNote(row))] : [Type("Add note…")];
    }

    /// <summary>At once, with Undo.</summary>
    private void RemoveNote(RowModel row)
    {
        string note = row.SecondLine, path = row.Path;
        if (_notes is { } notes && notes.Remove(path)) NoticeRequested?.Invoke(this, Undoable("Note removed", () => notes.Set(path, note)));
    }

    /// <summary>The row grows by a text field below its two lines. Enter saves, an empty note is none; Esc or a click elsewhere gives up.</summary>
    internal void BeginNote(VideoListBox list, RowModel row)
    {
        EndRename(save: false);
        EndNote(save: false);
        if (_notes is null || row.IsMissing || row.Kind != RowKind.Video) return;
        var before = Keyboard.FocusedElement;
        if (list.DressedRowOf(row) is not { } container || container.Part<Decorator>("NoteHost") is not { } host) return;

        var field = RowField(row.HasNote ? row.SecondLine : "", "Note", NoteStore.MaxLength, EndNote);
        field.Placeholder = "What is in this video?";
        (_noting, NoteField) = ((list, row, container, before), field);
        host.Child = field;
        container.IsTyping = true;
        container.UpdateLayout();
        container.BringIntoView();
        field.Box.Focus();
        field.Box.SelectAll();
    }

    internal void EndNote(bool save, bool refocus = true)
    {
        if (_noting is not { } noting || NoteField is not { } field) return;
        bool typing = field.Box.IsKeyboardFocused;
        (_noting, NoteField) = (null, null);
        if (field.Parent is Decorator host) host.Child = null;
        noting.Container.IsTyping = false;
        if (save && _notes is { } notes && !notes.Set(noting.Row.Path, field.Text) && !noting.Row.HasNote && field.Text.Trim().Length > 0)
            NoticeRequested?.Invoke(this, new Notice("Couldn’t save the note. The video can’t be opened."));
        if (!refocus || !typing) return;
        if (noting.List.SelectedItem == noting.Row && noting.List.Items.Contains(noting.Row)) noting.List.FocusRow(noting.Row);
        else noting.FocusBefore?.Focus();
    }

    private static Notice Undoable(string text, Action? undo, string? detail = null) =>
        new(text, ButtonText: undo is null ? null : "Undo", ButtonAction: undo, Time: UndoTime, Detail: detail);
}
