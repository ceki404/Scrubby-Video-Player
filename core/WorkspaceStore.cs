using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>The icons a workspace can have. Names only; the drawings are the interface's.</summary>
public enum WorkspaceIcon { Home, Work, Pc, Camera, Eye, Film, Music, Game, Star, Heart, Folder, Travel }

/// <summary>One workspace. An unchanging snapshot; change it through WorkspaceStore.Update.</summary>
public sealed record Workspace(string Id, string Name)
{
    /// <summary>The ID of the workspace that is always there and cannot be deleted.</summary>
    public const string DefaultId = "default";

    public bool IsDefault => Id == DefaultId;
    public WorkspaceIcon? Icon { get; init; }
    /// <summary>Null = the normal look.</summary>
    public Accent? Colour { get; init; }

    // Null = the default workspace's folder. Always null in the default workspace: its folders are the three of AppSettings.
    public string? PicturesFolder { get; init; }
    public string? HdrFolder { get; init; }
    public string? ClipsFolder { get; init; }
}

/// <summary>Where a workspace saves: standard pictures, HDR pictures, clips.</summary>
public sealed record SaveFolders(string Pictures, string Hdr, string Clips);

/// <summary>
/// The workspaces, kept in workspaces.json in the app's data folder. Each has its own liked shelf, playlists and notes:
/// open those stores on ListsFolder(id). Whether workspaces are on and which one was used last are in the settings.
/// Methods may be called from any thread.
/// </summary>
public sealed class WorkspaceStore : IDisposable
{
    public const int MaxNameLength = 30;

    private static readonly string[] ListFiles = ["liked.json", "playlists.json", "notes.json"];

    private readonly object _gate = new();
    private readonly string _dataFolder;
    private readonly SettingsStore _settings;
    private readonly DelayedSave _save;
    private readonly List<Workspace> _items; // the default workspace first
    private string _activeId;

    public WorkspaceStore(string dataFolder, SettingsStore settings)
    {
        _dataFolder = dataFolder;
        _settings = settings;
        string path = Path.Combine(dataFolder, "workspaces.json");
        _items = Load(path);
        _save = new DelayedSave(path, 50, ToJson);
        _activeId = Active.Id;
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>Raised on the calling thread after a workspace was added, changed or deleted; read Items.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised on the calling thread when another workspace became the active one: by Choose, by deleting it, or by
    /// switching workspaces on or off. Close the old liked shelf, playlists and notes in the handler and open the new
    /// ones; Delete removes the old files right after it.
    /// </summary>
    public event EventHandler? ActiveChanged;

    /// <summary>The default workspace first, then the others in the order they were made.</summary>
    public IReadOnlyList<Workspace> Items { get { lock (_gate) return [.. _items]; } }

    /// <summary>The workspace in use: the one used last, or the default one while workspaces are off.</summary>
    public Workspace Active
    {
        get
        {
            var s = _settings.Current;
            return s.WorkspacesOn ? Get(s.LastWorkspace) : Get(Workspace.DefaultId);
        }
    }

    /// <summary>Where the active workspace saves.</summary>
    public SaveFolders ActiveFolders => FoldersOf(Active.Id);

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>The workspace as it is now, or null when there is none with this ID.</summary>
    public Workspace? Find(string id) { lock (_gate) return _items.Find(w => w.Id == id); }

    /// <summary>Where this workspace saves: its own folders, and the default workspace's for those it has not set.</summary>
    public SaveFolders FoldersOf(string id)
    {
        var (w, s) = (Get(id), _settings.Current);
        return new(w.PicturesFolder ?? s.PicturesFolder, w.HdrFolder ?? s.HdrFolder, w.ClipsFolder ?? s.ClipsFolder);
    }

    /// <summary>The folder to open this workspace's LikedShelf, PlaylistStore and NoteStore on. The default workspace's is the data folder itself, as in 1.0.0.</summary>
    public string ListsFolder(string id) => Get(id) is { IsDefault: false } w ? Path.Combine(_dataFolder, "workspaces", w.Id) : _dataFolder;

    /// <summary>A new workspace at the end; it does not become the active one. Null when the name is empty. Two may have the same name.</summary>
    public Workspace? Create(string name)
    {
        if (Clean(name) is not { } clean) return null;
        var made = new Workspace(Guid.NewGuid().ToString("N"), clean);
        lock (_gate) _items.Add(made);
        Commit();
        return made;
    }

    /// <summary>
    /// Example: store.Update(id, w => w with { Icon = WorkspaceIcon.Home }). False when nothing changed. An empty name
    /// keeps the old one. The default workspace's folders are changed in the settings, not here.
    /// </summary>
    public bool Update(string id, Func<Workspace, Workspace> change)
    {
        lock (_gate)
        {
            int index = _items.FindIndex(w => w.Id == id);
            if (index < 0) return false;
            var old = _items[index];
            var next = InRange(change(old) with { Id = id }, old.Name);
            if (next == old) return false;
            _items[index] = next;
        }
        Commit();
        return true;
    }

    /// <summary>Makes this workspace the active one; it is remembered. False when there is none with this ID.</summary>
    public bool Choose(string id)
    {
        if (Find(id) is null) return false;
        _settings.Update(s => s with { LastWorkspace = id });
        return true;
    }

    /// <summary>
    /// Deletes a workspace with its liked shelf, playlists and notes; cannot be undone. No video, picture or clip is
    /// touched. If it is the active one, the default workspace takes over first. False for the default workspace.
    /// </summary>
    public bool Delete(string id)
    {
        if (id == Workspace.DefaultId || Find(id) is null) return false;
        string folder = ListsFolder(id);
        lock (_gate) _items.RemoveAll(w => w.Id == id);
        if (_settings.Current.LastWorkspace == id) Choose(Workspace.DefaultId); // raises ActiveChanged: the lists get closed
        Commit();
        RemoveLists(folder);
        return true;
    }

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _save.Dispose();
    }

    private Workspace Get(string id) { lock (_gate) return _items.Find(w => w.Id == id) ?? _items[0]; }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        string now = Active.Id;
        lock (_gate)
        {
            if (now == _activeId) return;
            _activeId = now;
        }
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Commit()
    {
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Only the files the app itself made there; the folder goes when nothing else is in it.</summary>
    private static void RemoveLists(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string name in ListFiles)
            foreach (string end in new[] { "", ".bad", ".tmp" }) SafeFile.Delete(Path.Combine(folder, name + end));
        try { Directory.Delete(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static Workspace InRange(Workspace w, string oldName) => w with
    {
        Name = Clean(w.Name) ?? oldName,
        Icon = w.Icon is { } icon && Enum.IsDefined(icon) ? icon : null,
        Colour = w.Colour is { } colour && Enum.IsDefined(colour) ? colour : null,
        PicturesFolder = Folder(w, w.PicturesFolder),
        HdrFolder = Folder(w, w.HdrFolder),
        ClipsFolder = Folder(w, w.ClipsFolder),
    };

    private static string? Folder(Workspace w, string? folder) => !w.IsDefault && folder is { Length: > 0 } ? folder : null;

    /// <summary>Trimmed and of a sane length; null when nothing is left.</summary>
    private static string? Clean(string? name)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length > 0 ? clean : null;
    }

    private JsonObject ToJson()
    {
        var list = new JsonArray();
        foreach (var w in Items)
            list.Add(new JsonObject
            {
                ["id"] = w.Id, ["name"] = w.Name, ["icon"] = w.Icon?.ToString(), ["colour"] = w.Colour?.ToString(),
                ["picturesFolder"] = w.PicturesFolder, ["hdrFolder"] = w.HdrFolder, ["clipsFolder"] = w.ClipsFolder,
            });
        return new JsonObject { ["version"] = 1, ["workspaces"] = list };
    }

    private static List<Workspace> Load(string path)
    {
        var items = new List<Workspace> { new(Workspace.DefaultId, "Default") };
        if (SafeFile.Read(path) is not { } file) return items;
        bool damaged = file["workspaces"] is not JsonArray;
        foreach (var node in file["workspaces"] as JsonArray ?? [])
        {
            // The ID is also a folder name: nothing but the app's own IDs may get through.
            if (node is not JsonObject o || Tracking.Value<string>(o, "id") is not { } id || Clean(Tracking.Value<string>(o, "name")) is not { } name
                || id != Workspace.DefaultId && (!Guid.TryParseExact(id, "N", out _) || items.Any(w => w.Id == id)))
            {
                damaged = true;
                continue;
            }
            var workspace = InRange(new Workspace(id, name)
            {
                Icon = Named<WorkspaceIcon>(o, "icon"),
                Colour = Named<Accent>(o, "colour"),
                PicturesFolder = Tracking.Value<string>(o, "picturesFolder"),
                HdrFolder = Tracking.Value<string>(o, "hdrFolder"),
                ClipsFolder = Tracking.Value<string>(o, "clipsFolder"),
            }, name);
            if (workspace.IsDefault) items[0] = workspace; else items.Add(workspace);
        }
        if (damaged) SafeFile.KeepAside(path); // the next save would drop what could not be read
        return items;
    }

    private static T? Named<T>(JsonObject from, string name) where T : struct, Enum =>
        Enum.TryParse(Tracking.Value<string>(from, name), out T value) ? value : null;
}
