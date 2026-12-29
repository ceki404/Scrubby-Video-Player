using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>One playlist with its videos in the order they were added. An unchanging snapshot.</summary>
public sealed record Playlist(string Id, string Name, IReadOnlyList<TrackedVideo> Videos);

/// <summary>
/// The playlists, in the order they were made, kept in playlists.json in the app's data folder; nothing is written
/// into video files. Methods may be called from any thread. A video in a playlist is followed and shown as missing by
/// the same rules as a liked video (see Tracking); checking all of them runs in the background.
/// </summary>
public sealed class PlaylistStore : IDisposable
{
    private const int MaxNameLength = 80;

    private sealed class Entry(string id, string name)
    {
        public readonly string Id = id;
        public string Name = name;
        public readonly List<TrackedVideo> Videos = [];
    }

    private readonly object _gate = new();
    private readonly DelayedSave _save;
    private readonly BackgroundCheck _check;
    private readonly List<Entry> _lists;
    private (Entry List, int Index)? _deleted;

    /// <summary>Loads the playlists with the states last known. Call RecheckAsync next.</summary>
    public PlaylistStore(string dataFolder)
    {
        string path = Path.Combine(dataFolder, "playlists.json");
        _lists = Load(path);
        _save = new DelayedSave(path, 50, ToJson);
        _check = new BackgroundCheck(Recheck);
    }

    /// <summary>Raised after any change; read Items. Comes on the calling thread, or a background one from RecheckAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>Oldest playlist first.</summary>
    public IReadOnlyList<Playlist> Items { get { lock (_gate) return [.. _lists.Select(Snapshot)]; } }

    public bool CanUndoDelete { get { lock (_gate) return _deleted != null; } }

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>The playlist as it is now, or null when there is none with this ID.</summary>
    public Playlist? Find(string playlistId)
    {
        lock (_gate) return _lists.Find(l => l.Id == playlistId) is { } list ? Snapshot(list) : null;
    }

    /// <summary>A new empty playlist at the end. Null when the name is empty. Two playlists may have the same name.</summary>
    public Playlist? Create(string name) => CreateAndAdd(name, null);

    /// <summary>"New playlist…": makes the playlist and puts the video in it, as one change. Null when the name is empty.</summary>
    public Playlist? CreateAndAdd(string name, string? videoPath, TimeSpan? duration = null)
    {
        if (Clean(name) is not { } clean) return null;
        var list = new Entry(Guid.NewGuid().ToString("N"), clean);
        if (videoPath != null && FileProbe.Read(videoPath = Path.GetFullPath(videoPath)) is { } facts)
            list.Videos.Add(Tracking.New(videoPath, facts, duration));
        Playlist made;
        lock (_gate)
        {
            _lists.Add(list);
            made = Snapshot(list);
        }
        Commit();
        return made;
    }

    /// <summary>False when there is no such playlist, the name is empty or it already has this name.</summary>
    public bool Rename(string playlistId, string name)
    {
        if (Clean(name) is not { } clean) return false;
        lock (_gate)
        {
            if (_lists.Find(l => l.Id == playlistId) is not { } list || list.Name == clean) return false;
            list.Name = clean;
        }
        Commit();
        return true;
    }

    /// <summary>Takes the playlist away with everything in it; can be undone with UndoDelete.</summary>
    public bool Delete(string playlistId)
    {
        lock (_gate)
        {
            int index = _lists.FindIndex(l => l.Id == playlistId);
            if (index < 0) return false;
            _deleted = (_lists[index], index);
            _lists.RemoveAt(index);
        }
        Commit();
        return true;
    }

    /// <summary>Puts back the playlist deleted last: same ID, name, videos and place.</summary>
    public bool UndoDelete()
    {
        lock (_gate)
        {
            if (_deleted is not { } deleted) return false;
            _deleted = null;
            _lists.Insert(Math.Min(deleted.Index, _lists.Count), deleted.List);
        }
        Commit();
        return true;
    }

    /// <summary>Puts the file at the end of the playlist. False when it already is in it or cannot be opened.</summary>
    public bool Add(string playlistId, string videoPath, TimeSpan? duration = null)
    {
        videoPath = Path.GetFullPath(videoPath);
        if (FileProbe.Read(videoPath) is not { } facts) return false;
        lock (_gate)
        {
            if (_lists.Find(l => l.Id == playlistId) is not { } list || Tracking.IndexOf(list.Videos, videoPath, facts) >= 0) return false;
            list.Videos.Add(Tracking.New(videoPath, facts, duration));
        }
        Commit();
        return true;
    }

    /// <summary>The tick box switched off: takes the file out of the playlist. False when it was not in it.</summary>
    public bool Remove(string playlistId, string videoPath)
    {
        videoPath = Path.GetFullPath(videoPath);
        var facts = FileProbe.Read(videoPath);
        lock (_gate)
        {
            if (_lists.Find(l => l.Id == playlistId) is not { } list) return false;
            int index = Tracking.IndexOf(list.Videos, videoPath, facts);
            if (index < 0) return false;
            list.Videos.RemoveAt(index);
        }
        Commit();
        return true;
    }

    /// <summary>"Remove from playlist" on a row, available or missing, by the video's entry ID.</summary>
    public bool RemoveVideo(string playlistId, string videoId)
    {
        lock (_gate)
        {
            if (_lists.Find(l => l.Id == playlistId) is not { } list || list.Videos.RemoveAll(v => v.Id == videoId) == 0) return false;
        }
        Commit();
        return true;
    }

    /// <summary>For the tick list: the IDs of the playlists this file is in, also under an earlier name.</summary>
    public IReadOnlyList<string> Containing(string videoPath)
    {
        videoPath = Path.GetFullPath(videoPath);
        var facts = FileProbe.Read(videoPath);
        lock (_gate) return [.. _lists.Where(l => Tracking.IndexOf(l.Videos, videoPath, facts) >= 0).Select(l => l.Id)];
    }

    /// <summary>Remembers a duration for the rows of this path. Does not touch the video file.</summary>
    public void SetDuration(string path, TimeSpan duration)
    {
        bool changed = false;
        lock (_gate)
        {
            foreach (var list in _lists)
            {
                int index = list.Videos.FindIndex(v => v.IsAvailable && Tracking.SamePath(v.Path, path));
                if (index < 0 || list.Videos[index].Duration == duration) continue;
                list.Videos[index] = list.Videos[index] with { Duration = duration };
                changed = true;
            }
        }
        if (changed) Commit();
    }

    /// <summary>
    /// Checks all videos in the background: follows moved files, greys out missing ones, brings back returned ones.
    /// Returns at once; overlapping calls are combined. The task ends when the playlists are up to date.
    /// </summary>
    public Task RecheckAsync() => _check.Run();

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose() => _save.Dispose();

    private void Recheck()
    {
        List<TrackedVideo> before;
        lock (_gate) before = [.. _lists.SelectMany(l => l.Videos)];
        var after = Tracking.ResolveAll(before); // the slow part, without holding the lock
        bool changed = false;
        lock (_gate)
        {
            foreach (var list in _lists)
                changed |= Tracking.TakeOver(list.Videos, before, after) | Tracking.DropDoubles(list.Videos);
        }
        if (changed) Commit();
    }

    private static Playlist Snapshot(Entry list) => new(list.Id, list.Name, [.. list.Videos]);

    /// <summary>Trimmed and of a sane length; null when nothing is left.</summary>
    private static string? Clean(string? name)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length > 0 ? clean : null;
    }

    private void Commit()
    {
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private JsonObject ToJson()
    {
        var lists = new JsonArray();
        foreach (var list in Items)
        {
            var videos = new JsonArray();
            foreach (var video in list.Videos) videos.Add(Tracking.ToJson(video));
            lists.Add(new JsonObject { ["id"] = list.Id, ["name"] = list.Name, ["videos"] = videos });
        }
        return new JsonObject { ["version"] = 1, ["playlists"] = lists };
    }

    private static List<Entry> Load(string path)
    {
        if (SafeFile.Read(path) is not { } file) return [];
        var lists = new List<Entry>();
        bool damaged = file["playlists"] is not JsonArray;
        foreach (var node in file["playlists"] as JsonArray ?? [])
        {
            if (node is not JsonObject o || Tracking.Value<string>(o, "id") is not { Length: > 0 } id
                || Clean(Tracking.Value<string>(o, "name")) is not { } name || lists.Any(l => l.Id == id))
            {
                damaged = true;
                continue;
            }
            var list = new Entry(id, name);
            damaged |= o["videos"] is not JsonArray;
            foreach (var entry in o["videos"] as JsonArray ?? [])
            {
                if (Tracking.FromJson(entry) is { } video && list.Videos.All(v => v.Id != video.Id)) list.Videos.Add(video);
                else damaged = true;
            }
            lists.Add(list);
        }
        if (damaged) SafeFile.KeepAside(path); // the next save would drop what could not be read
        return lists;
    }
}
