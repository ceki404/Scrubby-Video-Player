using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FramePlayer.Ui;

/// One window per data folder. The first start keeps a named lock and listens on a pipe; a later start sends its
/// file there and ends.
sealed partial class OneInstance : IDisposable
{
    readonly string _name;
    readonly Mutex _lock;
    readonly CancellationTokenSource _stop = new();

    OneInstance(string name, Mutex held) => (_name, _lock) = (name, held);

    /// Null when the window already running took the file (null = only come to the front).
    public static OneInstance? Claim(string dataFolder, string? file)
    {
        string folder = Path.GetFullPath(dataFolder).TrimEnd('\\').ToUpperInvariant();
        string name = FramePlayer.Core.AppInfo.Name + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        var mutex = new Mutex(false, @"Local\" + name);
        while (true)
        {
            try { if (mutex.WaitOne(0)) return new OneInstance(name, mutex); }
            catch (AbandonedMutexException) { return new OneInstance(name, mutex); } // the last one crashed: it is ours now
            if (HandOver(name, file)) { mutex.Dispose(); return null; }
            Thread.Sleep(50); // it is just starting or just closing
        }
    }

    static bool HandOver(string name, string? file)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(500);
            // Only the program the user just started may let another one come to the front.
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out int process)) Win32.AllowSetForegroundWindow(process);
            using var writer = new BinaryWriter(pipe, Encoding.UTF8);
            writer.Write(file ?? "");
            writer.Flush();
            return pipe.ReadByte() == 1; // received; otherwise the window closed in this very moment
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    /// received is called on a background thread.
    public void Listen(Action<string?> received) => Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new BinaryReader(pipe, Encoding.UTF8);
                string file = reader.ReadString();
                pipe.WriteByte(1);
                received(file.Length > 0 ? file : null);
                pipe.WaitForPipeDrain();
            }
            catch (IOException) { } // the other side went away
            catch (OperationCanceledException) { }
        }
    });

    /// Stop taking files: the window is closing. The lock itself goes when the program ends.
    public void Dispose() => _stop.Cancel();

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetNamedPipeServerProcessId(IntPtr pipe, out int process);
}
