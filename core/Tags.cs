using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>The fixed set of tag colours. Lower-cased, each is the design system's accent of that name (accent-mint …).</summary>
public enum TagColour { Sandstone, Mint, Sky, Lavender, Rose, Terracotta, Honey, Olive }

/// <summary>One tag. Index 0 to 7 is what the marks on videos refer to; it never changes.</summary>
public sealed record TagDefinition(int Index, string Name, TagColour Colour);

/// <summary>
/// The tags of Settings → Appearance: how many there are (0 to 8), and a name and colour for each. Unchanging; every
/// change gives a new set. All eight tags always exist with eight different colours; the ones above Count are hidden
/// and keep their name, so they come back as they were when the number is raised again.
/// </summary>
public sealed class TagSet : IEquatable<TagSet>
{
    public const int MaxCount = 8;
    public const int DefaultCount = 4;
    private const int MaxNameLength = 30;

    private readonly TagDefinition[] _all;

    private TagSet(int count, TagDefinition[] all) => (Count, _all) = (count, all);

    /// <summary>Four tags, "Tag 1" to "Tag 4", in the order of the colour list.</summary>
    public static TagSet Default { get; } =
        new(DefaultCount, [.. Enumerable.Range(0, MaxCount).Select(i => new TagDefinition(i, DefaultName(i), (TagColour)i))]);

    public static string DefaultName(int index) => $"Tag {index + 1}";

    /// <summary>How many tags are in use: 0 to 8.</summary>
    public int Count { get; }

    /// <summary>The tags in use: the first Count ones.</summary>
    public IReadOnlyList<TagDefinition> Active => _all[..Count];

    /// <summary>A tag in use, or null for an index at or above Count.</summary>
    public TagDefinition? this[int index] => index >= 0 && index < Count ? _all[index] : null;

    /// <summary>Out-of-range numbers are brought into 0 to 8.</summary>
    public TagSet WithCount(int count)
    {
        count = Math.Clamp(count, 0, MaxCount);
        return count == Count ? this : new(count, _all);
    }

    /// <summary>An empty name gives the default name ("Tag 3").</summary>
    public TagSet WithName(int index, string? name)
    {
        if (this[index] is not { } tag) return this;
        string clean = Clean(name, index);
        if (clean == tag.Name) return this;
        var all = (TagDefinition[])_all.Clone();
        all[index] = tag with { Name = clean };
        return new(Count, all);
    }

    /// <summary>Changes nothing when another tag in use has this colour (see FreeColours).</summary>
    public TagSet WithColour(int index, TagColour colour)
    {
        if (this[index] is not { } tag || tag.Colour == colour || !FreeColours(index).Contains(colour)) return this;
        var all = (TagDefinition[])_all.Clone();
        Swap(all, index, colour);
        return new(Count, all);
    }

    /// <summary>The colours this tag can have: its own and those no other tag in use has, in the order of the colour list.</summary>
    public IReadOnlyList<TagColour> FreeColours(int index) =>
        [.. Enum.GetValues<TagColour>().Where(c => !Active.Any(t => t.Index != index && t.Colour == c))];

    public bool Equals(TagSet? other) => other != null && Count == other.Count && _all.SequenceEqual(other._all);
    public override bool Equals(object? obj) => Equals(obj as TagSet);
    public override int GetHashCode() => _all.Aggregate(Count, (hash, tag) => HashCode.Combine(hash, tag));

    /// <summary>Gives the tag this colour; the tag that had it gets the old one, so all eight stay different.</summary>
    private static void Swap(TagDefinition[] all, int index, TagColour colour)
    {
        int holder = Array.FindIndex(all, t => t.Colour == colour);
        all[holder] = all[holder] with { Colour = all[index].Colour };
        all[index] = all[index] with { Colour = colour };
    }

    private static string Clean(string? name, int index)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length > 0 ? clean : DefaultName(index);
    }

    internal JsonObject ToJson()
    {
        var list = new JsonArray();
        foreach (var tag in _all) list.Add(new JsonObject { ["name"] = tag.Name, ["colour"] = tag.Colour.ToString() });
        return new JsonObject { ["count"] = Count, ["list"] = list };
    }

    /// <summary>Whatever is unusable in the file becomes the default; colours stored twice are made different.</summary>
    internal static TagSet FromJson(JsonObject? file)
    {
        if (file is null) return Default;
        var stored = file["list"] as JsonArray ?? [];
        var all = (TagDefinition[])Default._all.Clone();
        var free = Enum.GetValues<TagColour>().ToList();
        var noColour = new List<int>();
        for (int i = 0; i < MaxCount; i++)
        {
            var o = i < stored.Count ? stored[i] as JsonObject : null;
            all[i] = all[i] with { Name = Clean(o is null ? null : Tracking.Value<string>(o, "name"), i) };
            if (o != null && Enum.TryParse(Tracking.Value<string>(o, "colour"), out TagColour colour) && free.Remove(colour))
                all[i] = all[i] with { Colour = colour };
            else noColour.Add(i);
        }
        foreach (int i in noColour)
        {
            all[i] = all[i] with { Colour = free[0] };
            free.RemoveAt(0);
        }
        int count = Tracking.Value<int?>(file, "count") is int n && n is >= 0 and <= MaxCount ? n : DefaultCount;
        return new(count, all);
    }
}

/// <summary>
/// Which tags each video has, kept in tags.json in the app's data folder; nothing is written into video files.
/// Methods may be called from any thread. A tagged video is followed by the same rules as a liked video (see Tracking).
/// Marks of tags at or above Count are kept but not reported.
/// </summary>
public sealed class TagStore : IDisposable
{
    private sealed record Tagged : TrackedVideo
    {
        [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
        public Tagged(TrackedVideo file, int marks) : base(file) => Marks = marks;

        /// <summary>One bit per tag index.</summary>
        public int Marks { get; init; }
    }

    private readonly object _gate = new();
    private readonly DelayedSave _save;
    private readonly BackgroundCheck _check;
    private readonly List<Tagged> _items;
    private volatile int _count = TagSet.MaxCount;

    /// <summary>Loads the marks with the states last known. Set Count, then call RecheckAsync.</summary>
    public TagStore(string dataFolder)
    {
        string path = Path.Combine(dataFolder, "tags.json");
        _items = Load(path);
        _save = new DelayedSave(path, 50, ToJson);
        _check = new BackgroundCheck(Recheck);
    }

    /// <summary>Raised after any change of marks. Comes on the calling thread, or a background one from RecheckAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>How many tags are in use (TagSet.Count from the settings). Keep it up to date; it raises no event.</summary>
    public int Count
    {
        get => _count;
        set => _count = Math.Clamp(value, 0, TagSet.MaxCount);
    }

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>The tag indexes this file has, lowest first. Looks at the file, so it also knows it under a new name.</summary>
    public IReadOnlyList<int> TagsOf(string path)
    {
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        lock (_gate) return Tracking.IndexOf(_items, path, facts) is >= 0 and int index ? Shown(_items[index].Marks) : [];
    }

    public bool Has(string path, int tag) => TagsOf(path).Contains(tag);

    /// <summary>Gives the file a tag or takes it away. False when nothing changed: it was so already, the tag is not in use, or the file cannot be opened.</summary>
    public bool Set(string path, int tag, bool on)
    {
        if (tag < 0 || tag >= Count) return false;
        path = Path.GetFullPath(path);
        var facts = FileProbe.Read(path);
        int bit = 1 << tag;
        lock (_gate)
        {
            int index = Tracking.IndexOf(_items, path, facts);
            int before = index < 0 ? 0 : _items[index].Marks, after = on ? before | bit : before & ~bit;
            if (after == before) return false;
            if (index < 0)
            {
                if (facts is null) return false;
                _items.Add(new Tagged(Tracking.New(path, facts), after));
            }
            else if (after == 0) _items.RemoveAt(index);
            else _items[index] = _items[index] with { Marks = after };
        }
        Commit();
        return true;
    }

    /// <summary>The tick box. Returns whether the file has the tag now.</summary>
    public bool Toggle(string path, int tag)
    {
        bool had = Has(path, tag);
        return Set(path, tag, !had) ? !had : had;
    }

    /// <summary>
    /// For drawing the flags in lists: the tags of every tagged video by its path (capital letters do not matter).
    /// No file is touched; the paths are as up to date as the last RecheckAsync.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> ByPath()
    {
        var byPath = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (var item in _items)
                if (item.IsAvailable && Shown(item.Marks) is { Count: > 0 } tags) byPath[item.Path] = tags;
        }
        return byPath;
    }

    /// <summary>
    /// Checks all tagged videos in the background: follows moved files and notes missing ones.
    /// Returns at once; overlapping calls are combined. The task ends when the store is up to date.
    /// </summary>
    public Task RecheckAsync() => _check.Run();

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose() => _save.Dispose();

    private IReadOnlyList<int> Shown(int marks)
    {
        int count = Count;
        return [.. Enumerable.Range(0, count).Where(tag => (marks & 1 << tag) != 0)];
    }

    private void Recheck()
    {
        List<Tagged> before;
        lock (_gate) before = [.. _items];
        var after = Tracking.ResolveAll(before); // the slow part, without holding the lock
        bool changed;
        lock (_gate)
        {
            changed = Tracking.TakeOver(_items, before, after)
                    | Tracking.DropDoubles(_items, (stays, dropped) => stays with { Marks = stays.Marks | dropped.Marks });
        }
        if (changed) Commit();
    }

    private void Commit()
    {
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private JsonObject ToJson()
    {
        var entries = new JsonArray();
        List<Tagged> items;
        lock (_gate) items = [.. _items];
        foreach (var item in items)
        {
            var entry = Tracking.ToJson(item);
            entry["tags"] = new JsonArray([.. Enumerable.Range(0, TagSet.MaxCount).Where(t => (item.Marks & 1 << t) != 0).Select(t => (JsonNode)t)]);
            entries.Add(entry);
        }
        return new JsonObject { ["version"] = 1, ["tagged"] = entries };
    }

    private static List<Tagged> Load(string path)
    {
        if (SafeFile.Read(path) is not { } file) return [];
        var items = new List<Tagged>();
        bool damaged = file["tagged"] is not JsonArray;
        foreach (var node in file["tagged"] as JsonArray ?? [])
        {
            int marks = 0;
            foreach (var tag in (node as JsonObject)?["tags"] as JsonArray ?? [])
                if (tag is JsonValue v && v.TryGetValue(out int index) && index is >= 0 and < TagSet.MaxCount) marks |= 1 << index;
            if (Tracking.FromJson(node) is { } entry && marks != 0 && items.All(i => i.Id != entry.Id)) items.Add(new Tagged(entry, marks));
            else damaged = true;
        }
        if (damaged) SafeFile.KeepAside(path); // the next save would drop what could not be read
        return items;
    }
}
