using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>Reading and writing the app's own small JSON files without ever leaving a half-written one.</summary>
internal static class SafeFile
{
    private static readonly JsonSerializerOptions Readable =
        new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Writes a temporary file next to the target, then swaps it in as one step.</summary>
    public static void Write(string path, JsonObject content)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content.ToJsonString(Readable));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        Retry(() =>
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        });
    }

    /// <summary>The file's content, or null when it is missing or unusable. An unusable file is kept as *.bad.</summary>
    public static JsonObject? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            byte[] bytes = Retry(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buffer = new byte[stream.Length];
                stream.ReadExactly(buffer);
                return buffer;
            });
            // A UTF-8 byte order mark, as Notepad may add, is fine.
            var text = bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes;
            var options = new JsonDocumentOptions { AllowDuplicateProperties = false };
            if (JsonNode.Parse(text, documentOptions: options) is JsonObject content) return content;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        KeepAside(path);
        return null;
    }

    /// <summary>Keeps a copy as *.bad; there is only ever one, the latest.</summary>
    public static void KeepAside(string path)
    {
        try { File.Copy(path, path + ".bad", overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Deletes a file if it is there; one that stays blocked is left behind.</summary>
    public static void Delete(string path)
    {
        try { Retry(() => { File.Delete(path); return true; }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Virus scanners and backup tools hold files for a moment; wait briefly before giving up.</summary>
    private static T Retry<T>(Func<T> work)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return work(); }
            catch (Exception e) when (attempt < 6 && (e is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(20 * attempt);
            }
        }
    }
}

/// <summary>Writes one file in the background shortly after the last change, or at once on Flush.</summary>
internal sealed class DelayedSave : IDisposable
{
    private const int RetryAfterFailureMs = 5000;

    private readonly string _path;
    private readonly Func<JsonObject> _content;
    private readonly int _delayMs;
    private readonly Timer _timer;
    private readonly object _writing = new();
    private int _pending;
    private volatile bool _disposed;

    public DelayedSave(string path, int delayMs, Func<JsonObject> content)
    {
        _path = path;
        _delayMs = delayMs;
        _content = content;
        _timer = new Timer(_ => Flush());
    }

    /// <summary>The last write error, or null when everything is on disk or about to be.</summary>
    public Exception? LastError { get; private set; }

    public void Schedule()
    {
        Interlocked.Exchange(ref _pending, 1);
        StartTimer(_delayMs);
    }

    /// <summary>Writes now if anything is unsaved. False when writing failed (it is tried again later).</summary>
    public bool Flush()
    {
        lock (_writing)
        {
            if (Interlocked.Exchange(ref _pending, 0) == 0) return true;
            try
            {
                SafeFile.Write(_path, _content());
                LastError = null;
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LastError = e;
                Interlocked.Exchange(ref _pending, 1);
                StartTimer(RetryAfterFailureMs);
                return false;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        Flush();
    }

    private void StartTimer(int ms)
    {
        if (_disposed) return;
        try { _timer.Change(ms, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }
}
