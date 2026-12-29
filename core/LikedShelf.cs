using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>One video on the Liked shelf. An unchanging snapshot.</summary>
public sealed record LikedVideo : TrackedVideo
{
    public LikedVideo() { }

    [SetsRequiredMembers]
    internal LikedVideo(TrackedVideo file) : base(file) { }

    public DateTime LikedUtc { get; init; }
}

public enum LocateResult
{
    /// <summary>The entry now points to the chosen file.</summary>
    Repaired,
    /// <summary>The chosen file was already on the shelf; the two entries became one.</summary>
    Merged,
    /// <summary>The chosen file cannot be opened, or the entry is gone. Nothing changed.</summary>
    Failed,
}

/// <summary>
/// The liked videos, newest like first, kept in liked.json in the app's data folder. Methods may be called from any
/// thread. Like, Unlike, IsLiked, Toggle and Locate look at one file; checking all entries runs in the background.
/// Which file an entry means: see Tracking.
/// </summary>
public sealed class LikedShelf : IDisposable
{
    private readonly object _gate = new();
    private readonly DelayedSave _save;
    private List<LikedVideo> _items;
    private (LikedVideo Item, int Index)? _removed;
    private readonly BackgroundCheck _check;

    /// <summary>Loads the shelf with the states last known. Call RecheckAsync next.</summary>
    public LikedShelf(string dataFolder)
    {
        string path = Path.Combine(dataFolder, "liked.json");
        _items = Load(path);
        _save = new DelayedSave(path, 50, ToJson);
        _check = new BackgroundCheck(Recheck);
    }

    /// <summary>Raised after any change; read Items. Comes on the calling thread, or a background one from RecheckAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>Newest like first.</summary>
    public IReadOnlyList<LikedVideo> Items { get { lock (_gate) return [.. _items]; } }

    public bool CanUndoRemove { get { lock (_gate) return _removed != null; } }

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>Whether this file is on the shelf, also under an earlier name.</summary>
    public bool IsLiked(string path)
    {
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        lock (_gate) return IndexOf(path, facts) >= 0;
    }

    /// <summary>Puts the file at the top of the shelf. False when it already was there or cannot be opened.</summary>
    public bool Like(string path, TimeSpan? duration = null)
    {
        path = Path.GetFullPath(path);
        if (FileProbe.Read(path) is not { } facts) return false;
        lock (_gate)
        {
            if (IndexOf(path, facts) >= 0) return false;
            _items.Insert(0, new LikedVideo(Tracking.New(path, facts, duration)) { LikedUtc = DateTime.UtcNow });
        }
        Commit();
        return true;
    }

    /// <summary>Takes the file off the shelf; can be undone with UndoRemove. False when it was not there.</summary>
    public bool Unlike(string path)
    {
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        lock (_gate)
        {
            int index = IndexOf(path, facts);
            if (index < 0) return false;
            RemoveAt(index);
        }
        Commit();
        return true;
    }

    /// <summary>The Like button. Returns whether the file is liked now.</summary>
    public bool Toggle(string path, TimeSpan? duration = null) => !Unlike(path) && Like(path, duration);

    /// <summary>Takes an entry off the shelf, available or missing.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            int index = _items.FindIndex(i => i.Id == id);
            if (index < 0) return false;
            RemoveAt(index);
        }
        Commit();
        return true;
    }

    /// <summary>Puts back the entry removed last, in its old place.</summary>
    public bool UndoRemove()
    {
        lock (_gate)
        {
            if (_removed is not { } removed) return false;
            _removed = null;
            // Liked again in the meantime? Then the old entry takes over, so the file is not listed twice.
            _items.RemoveAll(i => Tracking.IsSameVideo(i, removed.Item));
            _items.Insert(Math.Min(removed.Index, _items.Count), removed.Item);
        }
        Commit();
        return true;
    }

    /// <summary>Points an entry to a file the user chose.</summary>
    public LocateResult Locate(string id, string chosenPath)
    {
        chosenPath = Path.GetFullPath(chosenPath);
        if (FileProbe.Read(chosenPath) is not { } facts) return LocateResult.Failed;
        bool merged = false;
        lock (_gate)
        {
            int index = _items.FindIndex(i => i.Id == id);
            if (index < 0) return LocateResult.Failed;
            int other = IndexOf(chosenPath, facts);
            merged = other >= 0 && other != index;

            var repaired = Tracking.PointTo(_items[index], chosenPath, facts);
            if (merged)
                repaired = repaired with { Duration = _items[other].Duration ?? repaired.Duration };
            else if (facts.Size != _items[index].Size)
                repaired = repaired with { Duration = null }; // another file: its duration is not known yet

            // The surviving entry keeps the place and date of the newer like.
            int place = merged ? Math.Min(index, other) : index;
            _items[place] = repaired with { LikedUtc = _items[place].LikedUtc };
            if (merged) _items.RemoveAt(Math.Max(index, other));
        }
        Commit();
        return merged ? LocateResult.Merged : LocateResult.Repaired;
    }

    /// <summary>Remembers a duration for the shelf, if this path is on it. Does not touch the video file.</summary>
    public void SetDuration(string path, TimeSpan duration)
    {
        lock (_gate)
        {
            int index = _items.FindIndex(i => i.IsAvailable && Tracking.SamePath(i.Path, path));
            if (index < 0 || _items[index].Duration == duration) return;
            _items[index] = _items[index] with { Duration = duration };
        }
        Commit();
    }

    /// <summary>
    /// Checks all entries in the background: follows moved files, greys out missing ones, brings back returned ones.
    /// Returns at once; overlapping calls are combined. The task ends when the shelf is up to date.
    /// </summary>
    public Task RecheckAsync() => _check.Run();

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose() => _save.Dispose();

    private void Recheck()
    {
        var before = Items;
        var after = Tracking.ResolveAll(before); // the slow part, without holding the lock
        bool changed;
        lock (_gate) changed = Tracking.TakeOver(_items, before, after) | Tracking.DropDoubles(_items); // the newer like stays
        if (changed) Commit();
    }

    private int IndexOf(string path, FileFacts? facts) => Tracking.IndexOf(_items, path, facts);

    private void RemoveAt(int index)
    {
        _removed = (_items[index], index);
        _items.RemoveAt(index);
    }

    private void Commit()
    {
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private JsonObject ToJson()
    {
        var entries = new JsonArray();
        foreach (var i in Items)
        {
            var entry = Tracking.ToJson(i);
            entry["liked"] = i.LikedUtc.ToString("O");
            entries.Add(entry);
        }
        return new JsonObject { ["version"] = 1, ["liked"] = entries };
    }

    private static List<LikedVideo> Load(string path)
    {
        if (SafeFile.Read(path) is not { } file) return [];
        var items = new List<LikedVideo>();
        bool damaged = file["liked"] is not JsonArray;
        foreach (var node in file["liked"] as JsonArray ?? [])
        {
            if (Tracking.FromJson(node) is { } entry && items.All(i => i.Id != entry.Id))
                items.Add(new LikedVideo(entry) { LikedUtc = Tracking.Time((JsonObject)node!, "liked") });
            else damaged = true;
        }
        if (damaged) SafeFile.KeepAside(path); // the next save would drop what could not be read
        return items;
    }
}
