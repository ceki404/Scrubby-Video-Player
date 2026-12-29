namespace FramePlayer.Core;

/// <summary>Duration is null when the file could not be read.</summary>
public sealed record DurationResult(string Path, TimeSpan? Duration);

/// <summary>
/// Reads durations one file at a time on a lowest-priority thread. Results are remembered by path + size + modified
/// time for as long as the app runs.
/// </summary>
public sealed class DurationQueue : IDisposable
{
    // Files that OneDrive and the like keep online only: reading one would download it.
    private const FileAttributes OnlineOnly = (FileAttributes)0x00400000 | (FileAttributes)0x00040000 | FileAttributes.Offline;

    private sealed record Known(long Size, DateTime ModifiedUtc, TimeSpan? Duration);

    private readonly Func<string, CancellationToken, TimeSpan?> _read;
    private readonly object _gate = new();
    private readonly LinkedList<string> _waiting = new();
    private readonly Dictionary<string, Known> _known = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _reading;
    private bool _paused, _disposed;

    /// <param name="read">
    /// Returns a file's duration, or null if unreadable. The token is cancelled by Pause and Dispose: stop soon and
    /// throw OperationCanceledException or return null; the file is then read again later.
    /// </param>
    public DurationQueue(Func<string, CancellationToken, TimeSpan?> read)
    {
        _read = read;
        new Thread(Work) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Durations" }.Start();
    }

    /// <summary>One result per file read, raised on the background thread. Unchanged files are not reported again.</summary>
    public event EventHandler<DurationResult>? DurationRead;

    /// <summary>The duration as last read; null when not known (yet). Does not touch the disk.</summary>
    public TimeSpan? Get(string path)
    {
        lock (_gate) return _known.GetValueOrDefault(path)?.Duration;
    }

    /// <summary>Replaces the waiting list. Files whose duration is already known and still valid cost almost nothing.</summary>
    public void SetWanted(IEnumerable<string> paths)
    {
        var wanted = paths.ToList();
        lock (_gate)
        {
            _waiting.Clear();
            foreach (string path in wanted) _waiting.AddLast(path);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Returns at once; no new file is started and the current one is asked to stop.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            _paused = true;
            _reading?.Cancel();
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            _paused = false;
            Monitor.PulseAll(_gate);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _reading?.Cancel();
            Monitor.PulseAll(_gate);
        }
    }

    private void Work()
    {
        while (true)
        {
            string path;
            CancellationTokenSource reading;
            lock (_gate)
            {
                while (!_disposed && (_paused || _waiting.Count == 0)) Monitor.Wait(_gate);
                if (_disposed) return;
                path = _waiting.First!.Value;
                _waiting.RemoveFirst();
                _reading = reading = new CancellationTokenSource();
            }

            DurationResult? result = ReadIfChanged(path, reading.Token, out bool interrupted);

            lock (_gate)
            {
                _reading = null;
                reading.Dispose();
                if (_disposed) return;
                if (interrupted && !_waiting.Contains(path)) _waiting.AddFirst(path);
            }
            if (result != null) DurationRead?.Invoke(this, result);
        }
    }

    private DurationResult? ReadIfChanged(string path, CancellationToken cancel, out bool interrupted)
    {
        interrupted = false;
        long size;
        DateTime modified;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || (info.Attributes & OnlineOnly) != 0) return null;
            (size, modified) = (info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }

        lock (_gate)
            if (_known.TryGetValue(path, out var known) && known.Size == size && known.ModifiedUtc == modified) return null;

        TimeSpan? duration = null;
        try { duration = _read(path, cancel); }
        catch (Exception) { } // whatever the reader met, the file simply has no duration to show
        if (duration is null && cancel.IsCancellationRequested)
        {
            interrupted = true;
            return null;
        }
        lock (_gate) _known[path] = new Known(size, modified, duration);
        return new DurationResult(path, duration);
    }
}
