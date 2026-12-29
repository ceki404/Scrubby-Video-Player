using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using FramePlayer.Core;
using Vortice.Direct3D11;
using Vortice.Mathematics;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using ID3D11DeviceContext = Vortice.Direct3D11.ID3D11DeviceContext;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// One picture of a save, drawn and still in GPU memory. Hdr: PQ values in the video's own primaries; the name ends in _hdr.
sealed record PictureToSave(SavedImage Image, bool Hdr, string Folder);

/// Turns drawn pictures into PNG files, one after the other in the order of the key presses, on a thread of
/// its own. The picture is fetched from the graphics card in small strips, each a job of its own for the
/// render thread, so that a step never has to wait for more than one strip.
/// onRenderThread: runs something on the render thread and waits until it is done.
sealed class FrameSaver(ID3D11Device device, Renderer renderer, Action<Action> onRenderThread)
{
    const int StripBytes = 2 << 20; // about 0.2 ms on the bus

    readonly BlockingCollection<Action> _work = new();
    Thread? _thread;

    /// Render thread: hand over the pictures of one key press: one, or the standard and the HDR one in that order,
    /// which then get the same number in their names. done is called on the saver thread and gets, for each
    /// picture, the path or the problem.
    public void Add(PictureToSave[] pictures, byte primaries, string video, string label, Action<(string? Path, SaveProblem? Problem)[]> done)
    {
        if (_thread == null)
        {
            _thread = new Thread(() => { foreach (Action job in _work.GetConsumingEnumerable()) job(); }) { IsBackground = true, Name = "saver" };
            _thread.Start();
        }
        _work.Add(() =>
        {
            var results = new (string?, SaveProblem?)[pictures.Length];
            SaveReservation[] reserved;
            try
            {
                if (pictures.Length == 1) reserved = [SaveTarget.Reserve(pictures[0].Folder, video, label, pictures[0].Hdr ? SaveTarget.HdrSuffix : "")];
                else { var (standard, hdr) = SaveTarget.ReservePair(pictures[0].Folder, pictures[1].Folder, video, label); reserved = [standard, hdr]; }
            }
            catch (Exception e) { reserved = [.. pictures.Select(_ => new SaveReservation(null, SaveTarget.Describe(e)))]; }
            for (int i = 0; i < pictures.Length; i++)
            {
                SaveProblem? problem;
                try { problem = Save(pictures[i], primaries, reserved[i]); }
                catch (Exception e) { problem = SaveTarget.Describe(e); }
                results[i] = (problem == null ? reserved[i].Path : null, problem);
            }
            done(results);
        });
    }

    SaveProblem? Save(PictureToSave picture, byte primaries, SaveReservation reserved)
    {
        SavedImage image = picture.Image;
        if (reserved.Path == null) { onRenderThread(() => renderer.Recycle(image)); return reserved.Problem; }
        int size = image.Width * image.Height * 3 * image.Bits / 8;
        byte[] pixels = ArrayPool<byte>.Shared.Rent(size); // reused, so that saving does not stir up the garbage collector
        try
        {
            try { Read(image, pixels); }
            catch { reserved.Cancel(); throw; }
            IReadOnlyList<PngChunk> chunks = picture.Hdr ? Brightness(primaries, pixels.AsSpan(0, size)) : PngWriter.Srgb;
            // Compressing is hard work for many threads: anything else in the app goes first. (Not while reading:
            // a waiting low-priority thread could then hold a lock the render thread needs.)
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            Fill(reserved, file => PngWriter.Write(file, pixels.AsMemory(0, size), image.Width, image.Height, image.Bits, chunks));
            return null;
        }
        finally
        {
            Thread.CurrentThread.Priority = ThreadPriority.Normal;
            ArrayPool<byte>.Shared.Return(pixels);
        }
    }

    internal static SaveProblem? WriteFile(string folder, string video, string label, out string? path, Action<Stream> write)
    {
        SaveReservation reserved = SaveTarget.Reserve(folder, video, label);
        path = reserved.Path;
        if (path != null) Fill(reserved, write);
        return reserved.Problem;
    }

    /// The picture is written under a temporary name first, so that under its own name it is never incomplete.
    static void Fill(SaveReservation reserved, Action<Stream> write)
    {
        string path = reserved.Path!, temporary = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) write(file);
            for (int attempt = 1; ; attempt++)
            {
                try { File.Move(temporary, path, overwrite: true); return; } // takes the place of the empty reserved file in one go
                // A virus scanner or indexer may be looking at one of the two new files: seen once in some thousand saves.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 40) { Thread.Sleep(50); }
            }
        }
        catch
        {
            new SaveReservation(temporary, null).Cancel();
            reserved.Cancel();
            throw;
        }
    }

    // ---- from the graphics card to memory ----

    void Read(SavedImage image, byte[] pixels)
    {
        ID3D11DeviceContext context = device.ImmediateContext; // used on the render thread only
        int pixelBytes = image.Bits / 2, rowBytes = image.Width * 3 * image.Bits / 8;
        int stripRows = Math.Clamp(StripBytes / (image.Width * pixelBytes), 1, image.Height);
        try
        {
            using var fence = new GpuFence(device, device);
            Texture2DDescription strip = image.Texture.Description;
            (strip.Height, strip.BindFlags, strip.Usage, strip.CPUAccessFlags) = ((uint)stripRows, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
            using ID3D11Texture2D staging = device.CreateTexture2D(strip);
            for (int y = 0; y < image.Height; y += stripRows)
            {
                int top = y, rows = Math.Min(stripRows, image.Height - y);
                ulong copied = 0;
                MappedSubresource map = default;
                onRenderThread(() =>
                {
                    context.CopySubresourceRegion(staging, 0, 0, 0, 0, image.Texture, 0, new Box(0, top, 0, image.Width, top + rows, 1));
                    copied = fence.Mark();
                });
                fence.Wait(copied);
                onRenderThread(() => map = context.Map(staging, 0, MapMode.Read));
                for (int row = 0; row < rows; row++)
                    DropFourth(map.DataPointer + row * (nint)map.RowPitch, pixels.AsSpan((y + row) * rowBytes, rowBytes), image.Bits);
                onRenderThread(() => context.Unmap(staging, 0));
            }
        }
        finally { onRenderThread(() => renderer.Recycle(image)); }
    }

    static unsafe void DropFourth(nint source, Span<byte> rgb, int bits)
    {
        if (bits == 8) Copy((byte*)source, rgb);
        else Copy((ushort*)source, MemoryMarshal.Cast<byte, ushort>(rgb));

        static void Copy<T>(T* from, Span<T> to) where T : unmanaged
        {
            for (int i = 0; i + 2 < to.Length; i += 3, from += 4)
            {
                to[i] = from[0];
                to[i + 1] = from[1];
                to[i + 2] = from[2];
            }
        }
    }

    // ---- brightness figures for the HDR PNG ----

    readonly int[] _count = new int[65536]; // pixels by the PQ value of their strongest channel

    IReadOnlyList<PngChunk> Brightness(byte primaries, ReadOnlySpan<byte> pixels)
    {
        ReadOnlySpan<ushort> rgb = MemoryMarshal.Cast<byte, ushort>(pixels);
        int[] count = _count;
        Array.Clear(count);
        for (int i = 0; i + 2 < rgb.Length; i += 3) count[Math.Max(rgb[i], Math.Max(rgb[i + 1], rgb[i + 2]))]++;
        double sum = 0, brightest = 0;
        for (int v = 0; v < count.Length; v++)
            if (count[v] > 0) sum += count[v] * (brightest = PqToNits(v / 65535.0));
        return PngWriter.Pq(primaries, brightest, sum / (rgb.Length / 3));
    }

    /// SMPTE ST 2084
    static double PqToNits(double e)
    {
        double p = Math.Pow(e, 32 / 2523.0);
        return 10000 * Math.Pow(Math.Max(p - 3424 / 4096.0, 0) / (2413 / 128.0 - 2392 / 128.0 * p), 16384 / 2610.0);
    }
}
