using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;

namespace FramePlayer.Core;

/// <summary>A chunk that goes in front of the picture data.</summary>
public sealed record PngChunk(string Type, byte[] Data);

/// <summary>
/// Writes RGB pictures (no alpha) with 8 or 16 bits per channel. The picture is cut into bands of rows that are
/// filtered and compressed side by side, on threads that take over the caller's priority; together the bands form
/// one ordinary PNG stream.
/// </summary>
public static class PngWriter
{
    /// <summary>zlib level, 0 (none) to 9. Changes only size and time, never the picture.</summary>
    public const int DefaultLevel = 4;

    private const int BandBytes = 1 << 20;
    private const uint AdlerModulus = 65521;
    private static readonly uint[] CrcTable = MakeCrcTable();

    // The buffers are kept for the next picture. Fresh ones each time (over 100 MB per 4K picture) set off the garbage
    // collector, which stops every thread of the program for some milliseconds, also the one that draws.
    private static readonly ConcurrentStack<Scratch> Scratches = new(); // one per thread at work
    private static readonly ConcurrentStack<MemoryStream> Parts = new(); // one per band

    /// <summary>What filtering one band needs.</summary>
    private sealed record Scratch(int Stride, int Bpp, int Rows)
    {
        // One pixel of zeros in front, so that every sample has a left neighbour.
        public readonly byte[] Above = new byte[Bpp + Stride], Row = new byte[Bpp + Stride];
        public readonly byte[][] Tries = [.. Enumerable.Range(0, 5).Select(_ => new byte[Stride])];
        public readonly byte[] Result = new byte[(Stride + 1) * Rows];
    }

    /// <summary>The chunks that say "sRGB": the sRGB chunk itself, and gamma and primaries for older programs.</summary>
    public static IReadOnlyList<PngChunk> Srgb { get; } =
    [
        new("gAMA", BigEndian(45455)),
        new("cHRM", BigEndian(31270, 32900, 64000, 33000, 30000, 60000, 15000, 6000)),
        new("sRGB", [0]),
    ];

    /// <summary>
    /// The chunks that say "HDR, PQ" (SMPTE ST 2084): cICP, and cLLI with the brightness of this picture.
    /// </summary>
    /// <param name="primaries">Number of the primaries in ITU-T H.273; 9 = BT.2020.</param>
    /// <param name="brightest">Brightest colour channel of any pixel, in nits.</param>
    /// <param name="average">Average over all pixels of their brightest channel, in nits.</param>
    public static IReadOnlyList<PngChunk> Pq(byte primaries, double brightest, double average) =>
    [
        new("cICP", [primaries, 16, 0, 1]), // 16 = PQ, 0 = RGB, 1 = full range
        new("cLLI", BigEndian((uint)Math.Round(brightest * 10000), (uint)Math.Round(average * 10000))),
    ];

    /// <param name="pixels">R, G, B per pixel, rows from top to bottom without gaps. 16-bit samples as they lie in
    /// this PC's memory (low byte first).</param>
    /// <param name="bits">8 or 16 per channel.</param>
    public static void Write(Stream to, ReadOnlyMemory<byte> pixels, int width, int height, int bits,
        IReadOnlyList<PngChunk> chunks, int level = DefaultLevel)
    {
        if (width < 1 || height < 1) throw new ArgumentException("A picture needs at least one pixel.");
        if (bits is not (8 or 16)) throw new ArgumentException("Only 8 and 16 bits per channel are supported.");
        int stride = checked(width * 3 * bits / 8);
        if (pixels.Length != (long)stride * height) throw new ArgumentException("The pixels do not fit the size.");

        int bandRows = Math.Max(1, BandBytes / stride), bands = (height + bandRows - 1) / bandRows;
        var parts = new MemoryStream[bands];
        var sums = new uint[bands];
        InParallel(bands, band =>
        {
            int first = band * bandRows, rows = Math.Min(bandRows, height - first);
            int bpp = 3 * bits / 8;
            if (!Scratches.TryPop(out Scratch? scratch) || (scratch.Stride, scratch.Bpp, scratch.Rows) != (stride, bpp, bandRows))
                scratch = new Scratch(stride, bpp, bandRows);
            ReadOnlySpan<byte> filtered = Filter(pixels.Span, scratch, bits, first, rows);
            sums[band] = Adler32(filtered);
            parts[band] = Compress(filtered, level, first: band == 0, last: band == bands - 1);
            Scratches.Push(scratch);
        });
        uint sum = 1;
        for (int band = 0; band < bands; band++)
            sum = CombineAdler32(sum, sums[band], (long)(stride + 1) * Math.Min(bandRows, height - band * bandRows));

        to.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(to, "IHDR", [.. BigEndian((uint)width, (uint)height), (byte)bits, 2, 0, 0, 0]); // 2 = RGB
        foreach (PngChunk chunk in chunks) WriteChunk(to, chunk.Type, chunk.Data);
        foreach (MemoryStream part in parts) to.Write(part.GetBuffer(), 0, (int)part.Length);
        Parts.PushRange(parts);
        WriteChunk(to, "IDAT", BigEndian(sum)); // the end of the zlib stream may have a chunk of its own
        WriteChunk(to, "IEND", []);
    }

    // ---- filtering: each row is stored as differences to its neighbours, which compress far better ----

    /// <summary>Per row the filter byte and the filtered samples, using the filter with the smallest differences.</summary>
    private static ReadOnlySpan<byte> Filter(ReadOnlySpan<byte> pixels, Scratch scratch, int bits, int first, int rows)
    {
        int stride = scratch.Stride, bpp = scratch.Bpp;
        byte[] above = scratch.Above, row = scratch.Row, result = scratch.Result;
        byte[][] tries = scratch.Tries;
        if (first > 0) ReadRow(pixels, stride, bits, first - 1, above.AsSpan(bpp));
        else Array.Clear(above);
        for (int y = 0; y < rows; y++)
        {
            ReadRow(pixels, stride, bits, first + y, row.AsSpan(bpp));
            int best = 0;
            long least = long.MaxValue;
            for (int filter = 0; filter < 5; filter++)
            {
                long size = Apply(filter, row, above, bpp, tries[filter]);
                if (size < least) (best, least) = (filter, size);
            }
            result[y * (stride + 1)] = (byte)best;
            tries[best].CopyTo(result, y * (stride + 1) + 1);
            (above, row) = (row, above);
        }
        return result.AsSpan(0, (stride + 1) * rows);
    }

    private static void ReadRow(ReadOnlySpan<byte> pixels, int stride, int bits, int y, Span<byte> row)
    {
        ReadOnlySpan<byte> source = pixels.Slice(y * stride, stride);
        if (bits == 8) source.CopyTo(row);
        else BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<byte, ushort>(source), MemoryMarshal.Cast<byte, ushort>(row)); // PNG: high byte first
    }

    /// <summary>Filters one row and returns the sum of the differences' sizes. Many samples at a time, then the rest.</summary>
    private static long Apply(int filter, byte[] rowArray, byte[] aboveArray, int bpp, byte[] result)
    {
        int n = result.Length, i = 0;
        long size = 0;
        ReadOnlySpan<byte> x = rowArray.AsSpan(bpp, n), left = rowArray.AsSpan(0, n);
        ReadOnlySpan<byte> up = aboveArray.AsSpan(bpp, n), upLeft = aboveArray.AsSpan(0, n);
        for (; i <= n - Vector<byte>.Count; i += Vector<byte>.Count)
        {
            Vector<byte> a = new(left[i..]), b = new(up[i..]);
            Vector<byte> guess = filter switch
            {
                0 => Vector<byte>.Zero,
                1 => a,
                2 => b,
                3 => (a & b) + ((a ^ b) >>> 1), // average, rounded down, without a ninth bit
                _ => Paeth(a, b, new(upLeft[i..])),
            };
            Vector<byte> difference = new Vector<byte>(x[i..]) - guess;
            difference.CopyTo(result, i);
            Vector.Widen(Vector.Min(difference, Vector<byte>.Zero - difference), out Vector<ushort> low, out Vector<ushort> high);
            size += Vector.Sum(low + high);
        }
        for (; i < n; i++)
        {
            int guess = filter switch { 0 => 0, 1 => left[i], 2 => up[i], 3 => (left[i] + up[i]) / 2, _ => Paeth(left[i], up[i], upLeft[i]) };
            byte difference = result[i] = (byte)(x[i] - guess);
            size += difference < 128 ? difference : 256 - difference;
        }
        return size;
    }

    /// <summary>The neighbour closest to a + b - c (left, above, above left); a before b before c when equally close.</summary>
    private static int Paeth(int a, int b, int c)
    {
        int toA = Math.Abs(b - c), toB = Math.Abs(a - c), toC = Math.Abs(a + b - 2 * c);
        return toA <= toB && toA <= toC ? a : toB <= toC ? b : c;
    }

    private static Vector<byte> Paeth(Vector<byte> a, Vector<byte> b, Vector<byte> c)
    {
        Vector.Widen(a, out Vector<ushort> aLow, out Vector<ushort> aHigh);
        Vector.Widen(b, out Vector<ushort> bLow, out Vector<ushort> bHigh);
        Vector.Widen(c, out Vector<ushort> cLow, out Vector<ushort> cHigh);
        return Vector.Narrow(Half(aLow, bLow, cLow), Half(aHigh, bHigh, cHigh));

        static Vector<ushort> Half(Vector<ushort> ua, Vector<ushort> ub, Vector<ushort> uc)
        {
            Vector<short> a = Vector.AsVectorInt16(ua), b = Vector.AsVectorInt16(ub), c = Vector.AsVectorInt16(uc);
            Vector<short> toA = Vector.Abs(b - c), toB = Vector.Abs(a - c), toC = Vector.Abs(a + b - c - c);
            Vector<short> useA = Vector.LessThanOrEqual(toA, toB) & Vector.LessThanOrEqual(toA, toC);
            return Vector.AsVectorUInt16(Vector.ConditionalSelect(useA, a, Vector.ConditionalSelect(Vector.LessThanOrEqual(toB, toC), b, c)));
        }
    }

    // ---- compression and chunks ----

    /// <summary>One band as a complete IDAT chunk. All but the last end on a byte boundary, open for the next.</summary>
    private static MemoryStream Compress(ReadOnlySpan<byte> filtered, int level, bool first, bool last)
    {
        if (!Parts.TryPop(out MemoryStream? part)) part = new MemoryStream(filtered.Length + 1024);
        part.SetLength(0);
        long length;
        part.Write([0, 0, 0, 0, (byte)'I', (byte)'D', (byte)'A', (byte)'T']);
        if (first) part.Write([0x78, 0x9C]); // zlib header
        using (var deflate = new DeflateStream(part, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true))
        {
            deflate.Write(filtered);
            deflate.Flush();
            length = part.Length;
        }
        if (last) length = part.Length;
        part.SetLength(length); // what Dispose has added would end the whole stream: only for the last band
        byte[] buffer = part.GetBuffer();
        BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)(length - 8));
        part.Write(BigEndian(Crc32(buffer.AsSpan(4, (int)length - 4))));
        return part;
    }

    private static void WriteChunk(Stream to, string type, byte[] data)
    {
        byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
        to.Write(BigEndian((uint)data.Length));
        to.Write(typed);
        to.Write(BigEndian(Crc32(typed)));
    }

    private static byte[] BigEndian(params uint[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = uint.MaxValue;
        foreach (byte b in data) c = CrcTable[(c ^ b) & 255] ^ (c >> 8);
        return ~c;
    }

    private static uint Adler32(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            int n = Math.Min(5552, data.Length); // the most that cannot overflow
            foreach (byte x in data[..n]) { a += x; b += a; }
            a %= AdlerModulus;
            b %= AdlerModulus;
            data = data[n..];
        }
        return b << 16 | a;
    }

    /// <summary>The checksum of two pieces in a row, from the checksums of each. length = bytes in the second.</summary>
    private static uint CombineAdler32(uint one, uint two, long length)
    {
        ulong a1 = one & 0xFFFF, b1 = one >> 16, a2 = two & 0xFFFF, b2 = two >> 16;
        ulong less = AdlerModulus - 1; // a starts at 1 in both pieces: count it once
        ulong a = (a1 + a2 + less) % AdlerModulus;
        ulong b = (b1 + b2 + (ulong)(length % AdlerModulus) * ((a1 + less) % AdlerModulus)) % AdlerModulus;
        return (uint)(b << 16 | a);
    }

    private static void InParallel(int count, Action<int> work)
    {
        int next = -1;
        Exception? error = null;
        void Run()
        {
            try { for (int i; (i = Interlocked.Increment(ref next)) < count;) work(i); }
            catch (Exception e) { error = e; Volatile.Write(ref next, count); }
        }
        var helpers = new Thread[Math.Min(count, Math.Max(1, Environment.ProcessorCount / 2)) - 1];
        for (int i = 0; i < helpers.Length; i++)
        {
            helpers[i] = new Thread(Run) { IsBackground = true, Name = "png", Priority = Thread.CurrentThread.Priority };
            helpers[i].Start();
        }
        Run();
        foreach (Thread helper in helpers) helper.Join();
        if (error != null) ExceptionDispatchInfo.Throw(error);
    }
}
