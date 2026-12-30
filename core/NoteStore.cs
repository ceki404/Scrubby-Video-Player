using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>
/// The user's short notes on videos, kept in notes.json in the workspace's lists folder (see WorkspaceStore.ListsFolder);
/// nothing is written into video files. Methods may be called from any thread. A video with a note is followed by the
/// same rules as a liked video (see Tracking). A note stays when its video leaves the lists, and is back with it.
/// </summary>
public sealed class NoteStore : IDisposable
{
    public const int MaxLength = 80;

    private sealed record Noted : TrackedVideo
    {
        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public Noted(TrackedVideo file, string text) : base(file) => Text = text;

        public string Text { get; init; }
    }

    private readonly object _gate = new();
    private readonly DelayedSave _save;
    private readonly BackgroundCheck _check;
    private readonly List<Noted> _items;

    /// <summary>Loads the notes with the states last known. Call RecheckAsync next.</summary>
    public NoteStore(string listsFolder)
    {
        string path = Path.Combine(listsFolder, "notes.json");
        _items = Load(path);
        _save = new DelayedSave(path, 50, ToJson);
        _check = new BackgroundCheck(Recheck);
    }

    /// <summary>Raised after any change. Comes on the calling thread, or a background one from RecheckAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>The note on this file, or null. Looks at the file, so it also knows it under a new name.</summary>
    public string? NoteOf(string path)
    {
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        lock (_gate) return Tracking.IndexOf(_items, path, facts) is >= 0 and int index ? _items[index].Text : null;
    }

    /// <summary>
    /// Adds or changes the note; an empty text removes it. Line breaks become spaces, anything past MaxLength is cut off.
    /// False when nothing changed: it was so already, or the file has no note yet and cannot be opened.
    /// </summary>
    public bool Set(string path, string? text)
    {
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        string? clean = Clean(text);
        lock (_gate)
        {
            int index = Tracking.IndexOf(_items, path, facts);
            if (index < 0)
            {
                if (clean is null || facts is null) return false;
                _items.Add(new Noted(Tracking.New(path, facts), clean));
            }
            else if (clean == _items[index].Text) return false;
            else if (clean is null) _items.RemoveAt(index);
            else _items[index] = _items[index] with { Text = clean };
        }
        Commit();
        return true;
    }

    /// <summary>False when there was no note.</summary>
    public bool Remove(string path) => Set(path, null);

    /// <summary>
    /// For drawing the lists: every note by its video's path (capital letters do not matter), without missing videos.
    /// No file is touched; the paths are as up to date as the last RecheckAsync.
    /// </summary>
    public IReadOnlyDictionary<string, string> ByPath()
    {
        var byPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (var item in _items)
                if (item.IsAvailable) byPath[item.Path] = item.Text;
        }
        return byPath;
    }

    /// <summary>
    /// Checks all videos with a note in the background: follows moved files and notes missing ones.
    /// Returns at once; overlapping calls are combined. The task ends when the store is up to date.
    /// </summary>
    public Task RecheckAsync() => _check.Run();

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose() => _save.Dispose();

    private void Recheck()
    {
        List<Noted> before;
        lock (_gate) before = [.. _items];
        var after = Tracking.ResolveAll(before); // the slow part, without holding the lock
        bool changed;
        lock (_gate) changed = Tracking.TakeOver(_items, before, after) | Tracking.DropDoubles(_items);
        if (changed) Commit();
    }

    /// <summary>One trimmed line of at most MaxLength characters; null when nothing is left.</summary>
    private static string? Clean(string? text)
    {
        string clean = string.Join(' ', (text ?? "").Split(['\r', '\n', '\t', '\u2028', '\u2029'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (clean.Length > MaxLength)
            clean = clean[..(char.IsHighSurrogate(clean[MaxLength - 1]) ? MaxLength - 1 : MaxLength)].TrimEnd(); // never half an emoji
        return clean.Length > 0 ? clean : null;
    }

    private void Commit()
    {
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private JsonObject ToJson()
    {
        var entries = new JsonArray();
        List<Noted> items;
        lock (_gate) items = [.. _items];
        foreach (var item in items)
        {
            var entry = Tracking.ToJson(item);
            entry["note"] = item.Text;
            entries.Add(entry);
        }
        return new JsonObject { ["version"] = 1, ["notes"] = entries };
    }

    private static List<Noted> Load(string path)
    {
        if (SafeFile.Read(path) is not { } file) return [];
        var items = new List<Noted>();
        bool damaged = file["notes"] is not JsonArray;
        foreach (var node in file["notes"] as JsonArray ?? [])
        {
            if (Tracking.FromJson(node) is { } entry && Clean(Tracking.Value<string>((JsonObject)node!, "note")) is { } text && items.All(i => i.Id != entry.Id))
                items.Add(new Noted(entry, text));
            else damaged = true;
        }
        if (damaged) SafeFile.KeepAside(path); // the next save would drop what could not be read
        return items;
    }
}
