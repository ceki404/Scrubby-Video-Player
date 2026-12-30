using System.Globalization;
using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>A video file the app remembers (liked, in a playlist, tagged) and follows when it moves. An unchanging snapshot.</summary>
public record TrackedVideo
{
    /// <summary>Names the entry in calls to its store; stays the same when the file moves.</summary>
    public required string Id { get; init; }
    /// <summary>Where the file is, or was last seen.</summary>
    public required string Path { get; init; }
    public FileIdentity? Identity { get; init; }
    public long Size { get; init; }
    public DateTime ModifiedUtc { get; init; }
    public TimeSpan? Duration { get; init; }
    /// <summary>False = show greyed out as "Not found".</summary>
    public bool IsAvailable { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);
    public string FolderName => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) is { Length: > 0 } name
        ? name : System.IO.Path.GetDirectoryName(Path) ?? "";
    /// <summary>The location line in Liked and Playlists: the full path of the folder the file is in.</summary>
    public string FolderPath => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>
/// How remembered videos are matched to files; shared by the liked shelf, the playlists and the tags.
///
/// Which file an entry means:
/// 1. The file at the remembered path, if it has the remembered ID.
/// 2. Otherwise the file with that ID anywhere on the same volume (not in the Recycle Bin): the entry follows it.
/// 3. Otherwise a file at the remembered path with a different ID counts as the same video, restored from a copy, only
///    if both its size and its modified time are the remembered ones. Any other file there is a different video:
///    the entry is missing.
/// Without IDs (FAT, exFAT) the path alone decides.
/// </summary>
internal static class Tracking
{
    public static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A new entry for a file that was just looked at.</summary>
    public static TrackedVideo New(string path, FileFacts facts, TimeSpan? duration = null) =>
        PointTo(new TrackedVideo { Id = Guid.NewGuid().ToString("N"), Path = path, Duration = duration }, path, facts);

    /// <summary>The entry updated with what the file looks like now.</summary>
    public static T PointTo<T>(T item, string path, FileFacts facts) where T : TrackedVideo => (T)((TrackedVideo)item with
    {
        // Windows' own spelling picks up a changed capital letter; for links and mapped drives keep the path as opened.
        Path = SamePath(path, facts.RealPath) ? facts.RealPath : path,
        Identity = facts.Identity,
        Size = facts.Size,
        ModifiedUtc = facts.ModifiedUtc,
        IsAvailable = true,
    });

    /// <summary>The entry as its file is now: followed, missing or back. Slow (may search a drive): call without a lock.</summary>
    public static T Resolve<T>(T item, FileProbe.Drives drives) where T : TrackedVideo
    {
        var atPath = FileProbe.Read(item.Path);
        if (atPath != null && (item.Identity is null || atPath.Identity == item.Identity)) return PointTo(item, item.Path, atPath);
        if (item.Identity is { } id && drives.Find(id) is { } moved) return PointTo(item, moved.RealPath, moved);
        if (atPath != null && LooksRestored(item, atPath)) return PointTo(item, item.Path, atPath);

        // A file that is there but may not be looked at gets the benefit of the doubt.
        bool unreadable = atPath is null && File.Exists(item.Path);
        return (T)((TrackedVideo)item with { IsAvailable = unreadable });
    }

    public static List<T> ResolveAll<T>(IReadOnlyList<T> items) where T : TrackedVideo
    {
        var drives = new FileProbe.Drives();
        return items.Select(i => Resolve(i, drives)).ToList();
    }

    /// <summary>Puts resolved entries in place of the ones they were made from, unless those changed meanwhile. True when anything changed.</summary>
    public static bool TakeOver<T>(List<T> items, IReadOnlyList<T> before, IReadOnlyList<T> after) where T : TrackedVideo
    {
        bool changed = false;
        for (int i = 0; i < before.Count; i++)
        {
            if (after[i] == before[i]) continue;
            int index = items.FindIndex(x => ReferenceEquals(x, before[i]));
            if (index < 0) continue;
            items[index] = after[i];
            changed = true;
        }
        return changed;
    }

    /// <summary>Two entries can end up at the same file, e.g. a restored one; the earlier one in the list stays. True when anything changed.</summary>
    /// <param name="merge">What the staying entry (first) takes over from the dropped one (second).</param>
    public static bool DropDoubles<T>(List<T> items, Func<T, T, T>? merge = null) where T : TrackedVideo
    {
        bool changed = false;
        for (int i = items.Count - 1; i > 0; i--)
        {
            int stays = items.FindIndex(0, i, earlier => IsSameVideo(earlier, items[i]));
            if (stays < 0) continue;
            if (merge != null) items[stays] = merge(items[stays], items[i]);
            items.RemoveAt(i);
            changed = true;
        }
        return changed;
    }

    /// <summary>Same size and modified time (FAT stores times in steps of 2 seconds).</summary>
    public static bool LooksRestored(TrackedVideo item, FileFacts facts) =>
        item.Size == facts.Size && (item.ModifiedUtc - facts.ModifiedUtc).Duration() <= TimeSpan.FromSeconds(2);

    /// <summary>The entry for a file, by the rules above but without searching the drive; -1 when there is none.</summary>
    public static int IndexOf<T>(List<T> items, string path, FileFacts? facts) where T : TrackedVideo
    {
        if (facts is null) return items.FindIndex(i => SamePath(i.Path, path));
        int index = facts.Identity is null ? -1 : items.FindIndex(i => i.Identity == facts.Identity);
        return index >= 0 ? index
            : items.FindIndex(i => SamePath(i.Path, path) && (i.Identity is null || LooksRestored(i, facts)));
    }

    public static bool IsSameVideo(TrackedVideo a, TrackedVideo b) =>
        a.Identity != null && a.Identity == b.Identity || a.IsAvailable && b.IsAvailable && SamePath(a.Path, b.Path);

    public static JsonObject ToJson(TrackedVideo v) => new()
    {
        ["id"] = v.Id,
        ["path"] = v.Path,
        ["volume"] = v.Identity?.Volume.ToString("x16"),
        ["fileId"] = v.Identity?.Id.ToString("x32"),
        ["fileIdIs64Bit"] = v.Identity?.Is64Bit,
        ["size"] = v.Size,
        ["modified"] = v.ModifiedUtc.ToString("O"),
        ["durationSeconds"] = v.Duration?.TotalSeconds,
        ["available"] = v.IsAvailable,
    };

    /// <summary>Null when the stored entry is unusable.</summary>
    public static TrackedVideo? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o || Value<string>(o, "id") is not { Length: > 0 } id || Value<string>(o, "path") is not { } path
            || !Path.IsPathFullyQualified(path)) return null;

        FileIdentity? identity = null;
        if (ulong.TryParse(Value<string>(o, "volume"), NumberStyles.HexNumber, null, out ulong volume)
            && UInt128.TryParse(Value<string>(o, "fileId"), NumberStyles.HexNumber, null, out var fileId))
            identity = new FileIdentity(volume, fileId, Value<bool>(o, "fileIdIs64Bit"));

        double seconds = Value<double?>(o, "durationSeconds") ?? -1;
        return new TrackedVideo
        {
            Id = id,
            Path = path,
            Identity = identity,
            Size = Value<long>(o, "size"),
            ModifiedUtc = Time(o, "modified"),
            Duration = seconds is >= 0 and < 1e9 ? TimeSpan.FromSeconds(seconds) : null,
            IsAvailable = Value<bool>(o, "available"),
        };
    }

    public static T? Value<T>(JsonObject from, string name) => from[name] is JsonValue v && v.TryGetValue(out T? value) ? value : default;

    public static DateTime Time(JsonObject from, string name) =>
        DateTime.TryParse(Value<string>(from, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
            ? t.ToUniversalTime() : default;
}

/// <summary>Runs one check at a time in the background; calls that come while it runs are combined into one more run.</summary>
internal sealed class BackgroundCheck(Action check)
{
    private readonly object _gate = new();
    private Task _task = Task.CompletedTask;
    private bool _running, _again;

    /// <summary>Returns at once. The task ends when everything asked for so far has been checked.</summary>
    public Task Run()
    {
        lock (_gate)
        {
            if (_running)
            {
                _again = true;
                return _task;
            }
            _running = true;
            return _task = Task.Run(Loop);
        }
    }

    private void Loop()
    {
        while (true)
        {
            try { check(); }
            catch
            {
                lock (_gate) _running = _again = false;
                throw;
            }
            lock (_gate)
            {
                if (!_again)
                {
                    _running = false;
                    return;
                }
                _again = false;
            }
        }
    }
}
