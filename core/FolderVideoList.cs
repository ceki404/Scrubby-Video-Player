namespace FramePlayer.Core;

public sealed record FolderVideo(string Path, bool IsOpen)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// The videos in the open video's folder, kept current. All disk work happens in the background; events arrive on a
/// background thread.
/// </summary>
public sealed class FolderVideoList : IDisposable
{
    private const int DebounceMs = 200, LongestWaitMs = 1000, FolderCheckMs = 2000;

    private readonly DurationQueue? _durations;
    private readonly object _gate = new();     // guards the fields below; never held during disk work
    private readonly object _scanning = new(); // one scan at a time
    private readonly Timer _scanTimer, _folderTimer;
    private string? _openPath, _folder;
    private FileSystemWatcher? _watcher;
    private DateTime? _folderStamp;            // creation time of the folder being watched; null = it is not there
    private long _firstEventAt;                // 0 = no event waiting
    private int _version;                      // goes up with every SetOpenVideo
    private bool _disposed;
    private IReadOnlyList<FolderVideo> _items = [];

    /// <param name="durations">When given, it is always told which files to read.</param>
    public FolderVideoList(DurationQueue? durations = null)
    {
        _durations = durations;
        _scanTimer = new Timer(_ => Scan());
        _folderTimer = new Timer(_ => CheckFolder());
        _folderTimer.Change(FolderCheckMs, Timeout.Infinite);
    }

    /// <summary>Raised with the new list when files appear, vanish or are renamed, or another video is open.</summary>
    public event EventHandler<IReadOnlyList<FolderVideo>>? Changed;

    public IReadOnlyList<FolderVideo> Items { get { lock (_gate) return _items; } }

    /// <summary>The folder being shown, or null.</summary>
    public string? Folder { get { lock (_gate) return _folder; } }

    /// <summary>The open video. Follows the file when it is renamed inside its folder.</summary>
    public string? OpenPath { get { lock (_gate) return _openPath; } }

    /// <summary>Tells the list which video is open (null = none). Returns at once; Changed follows.</summary>
    public void SetOpenVideo(string? path)
    {
        lock (_gate)
        {
            _openPath = path is null ? null : Path.GetFullPath(path);
            _folder = Path.GetDirectoryName(_openPath);
            _version++;
            StartScan(0);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _scanTimer.Dispose();
            _folderTimer.Dispose();
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void Scan()
    {
        lock (_scanning)
        {
            string? folder, open;
            int version;
            lock (_gate)
            {
                _firstEventAt = 0;
                (folder, open, version) = (_folder, _openPath, _version);
            }

            Watch(folder); // before listing, so nothing that happens in between is missed
            var items = List(folder, open);

            bool changed;
            lock (_gate)
            {
                if (_disposed || version != _version) return; // another scan is already on its way
                changed = !items.SequenceEqual(_items);
                if (changed) _items = items;
            }
            _durations?.SetWanted(items.Select(i => i.Path)); // also when only a file's content changed
            if (changed) Changed?.Invoke(this, items);
        }
    }

    private static List<FolderVideo> List(string? folder, string? open)
    {
        if (folder is null) return [];
        try
        {
            // Hidden and system files are left out by default, except the open one.
            var paths = Directory.EnumerateFiles(folder, "*", new EnumerationOptions()).Where(VideoFiles.IsVideo).ToList();
            if (open != null && !paths.Contains(open, StringComparer.OrdinalIgnoreCase) && File.Exists(open)) paths.Add(open);
            return paths
                .Select(p => new FolderVideo(p, string.Equals(p, open, StringComparison.OrdinalIgnoreCase)))
                .Order(Comparer<FolderVideo>.Create((a, b) => VideoFiles.CompareNames(a.Name, b.Name)))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private void Watch(string? folder)
    {
        var stamp = Stamp(folder);
        FileSystemWatcher? old;
        lock (_gate)
        {
            if (_watcher != null && stamp != null && stamp == _folderStamp && _watcher.Path == folder) return;
            old = _watcher;
            _watcher = null;
            _folderStamp = null;
        }
        old?.Dispose();
        if (folder is null || stamp is null) return;

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Changed += OnFileEvent;
            watcher.Renamed += OnRenamed;
            watcher.Error += OnWatcherError;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            watcher?.Dispose(); // the folder went away just now: CheckFolder tries again
            return;
        }
        lock (_gate)
        {
            if (!_disposed)
            {
                (_watcher, _folderStamp) = (watcher, stamp);
                return;
            }
        }
        watcher.Dispose();
    }

    /// <summary>
    /// A watcher does not report its own folder being moved, deleted or coming back, so look every 2 seconds.
    /// </summary>
    private void CheckFolder()
    {
        var folder = Folder;
        var stamp = Stamp(folder);
        lock (_gate)
        {
            if (_disposed) return;
            if (folder == _folder && stamp != _folderStamp) StartScan(0);
            _folderTimer.Change(FolderCheckMs, Timeout.Infinite);
        }
    }

    private static DateTime? Stamp(string? folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetCreationTimeUtc(folder) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (VideoFiles.IsVideo(e.FullPath) || IsOpenVideo(e.FullPath)) StartScanSoon();
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        lock (_gate)
        {
            // To a non-video name it is a program swapping files while saving: stay with the old name.
            if (IsOpenVideo(e.OldFullPath) && VideoFiles.IsVideo(e.FullPath)) _openPath = e.FullPath;
        }
        if (VideoFiles.IsVideo(e.FullPath) || VideoFiles.IsVideo(e.OldFullPath)) StartScanSoon();
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        lock (_gate)
        {
            if (_watcher != sender) return;
            _folderStamp = null; // forces a new watcher
        }
        StartScanSoon();
    }

    private bool IsOpenVideo(string path) => string.Equals(path, OpenPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Waits for a quiet moment, but not forever: a long copy keeps sending events.</summary>
    private void StartScanSoon()
    {
        lock (_gate)
        {
            long now = Environment.TickCount64;
            if (_firstEventAt == 0) _firstEventAt = now;
            StartScan((int)Math.Clamp(_firstEventAt + LongestWaitMs - now, 0, DebounceMs));
        }
    }

    private void StartScan(int ms)
    {
        if (!_disposed) _scanTimer.Change(ms, Timeout.Infinite);
    }
}
