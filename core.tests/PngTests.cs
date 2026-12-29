using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>Writes pictures with PngWriter and lets FFmpeg read them back. "--png-levels FILE..." measures levels.</summary>
internal static class PngTests
{
    public static void Run()
    {
        string folder = NewFolder("png");
        foreach (int bits in new[] { 8, 16 })
            foreach (var (w, h) in new[] { (1, 1), (1, 7), (7, 1), (3, 5), (641, 479), (1917, 1081), (3840, 2160), (2160, 3840) })
                foreach (bool noise in new[] { false, true })
                    Test($"png: {w}x{h} {bits}-bit {(noise ? "noise" : "picture-like")} comes back bit for bit", () =>
                    {
                        byte[] pixels = Make(w, h, bits, noise);
                        string path = Path.Combine(folder, "a.png");
                        Save(path, pixels, w, h, bits, PngWriter.Srgb);
                        True(pixels.AsSpan().SequenceEqual(Decode(path, bits)), "same bytes");
                    });
        Test("png: every compression level gives the same picture", () =>
        {
            byte[] pixels = Make(1001, 900, 16, false);
            for (int level = 0; level <= 9; level++)
            {
                string path = Path.Combine(folder, "level.png");
                Save(path, pixels, 1001, 900, 16, PngWriter.Srgb, level);
                True(pixels.AsSpan().SequenceEqual(Decode(path, 16)), $"level {level}");
            }
        });
        Test("png: chunks have the right order, contents and checksums", () =>
        {
            string path = Path.Combine(folder, "chunks.png");
            Save(path, Make(1920, 1080, 16, false), 1920, 1080, 16, PngWriter.Pq(9, 1000, 203.5));
            var chunks = Chunks(File.ReadAllBytes(path));
            Same(["IHDR", "cICP", "cLLI", "IDAT", "IEND"], chunks.Select(c => c.Type).Distinct());
            Same(new byte[] { 9, 16, 0, 1 }, chunks[1].Data);
            Same(new byte[] { 0, 0x98, 0x96, 0x80, 0, 0x1F, 0x0D, 0x38 }, chunks[2].Data);
            Save(path, Make(5, 5, 8, false), 5, 5, 8, PngWriter.Srgb);
            Same(["IHDR", "gAMA", "cHRM", "sRGB", "IDAT", "IEND"], Chunks(File.ReadAllBytes(path)).Select(c => c.Type).Distinct());
        });
        Test("png: ffprobe sees BT.2020 / PQ, and sRGB", () =>
        {
            string path = Path.Combine(folder, "tags.png");
            Save(path, Make(64, 64, 16, false), 64, 64, 16, PngWriter.Pq(9, 1000, 100));
            Equal("rgb48be,pc,gbr,smpte2084,bt2020", Probe(path));
            Save(path, Make(64, 64, 8, false), 64, 64, 8, PngWriter.Srgb);
            Equal("rgb24,pc,gbr,iec61966-2-1,bt709", Probe(path));
        });
        Test("png: wrong sizes are refused", () =>
        {
            foreach (Action bad in new Action[]
            {
                () => PngWriter.Write(Stream.Null, new byte[11], 2, 2, 8, []),
                () => PngWriter.Write(Stream.Null, new byte[0], 0, 2, 8, []),
                () => PngWriter.Write(Stream.Null, new byte[12], 2, 2, 10, []),
            })
            {
                try { bad(); }
                catch (ArgumentException) { continue; }
                throw new Exception("accepted");
            }
        });
    }

    /// <summary>Time and size per level for the given PNG files.</summary>
    public static void Levels(IEnumerable<string> files)
    {
        foreach (string file in files)
        {
            byte[] head = File.ReadAllBytes(file);
            int w = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16)), h = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(20)), bits = head[24];
            byte[] pixels = Decode(file, bits);
            Console.WriteLine($"{Path.GetFileName(file)}: {w}x{h} {bits}-bit, {pixels.Length / 1e6:F1} MB of pixels");
            foreach (int level in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
            {
                var times = new List<double>();
                long size = 0;
                for (int i = 0; i < 4; i++) // the first run warms up
                {
                    var to = new MemoryStream(pixels.Length + 100000);
                    var clock = Stopwatch.StartNew();
                    PngWriter.Write(to, pixels, w, h, bits, PngWriter.Srgb, level);
                    if (i > 0) times.Add(clock.Elapsed.TotalMilliseconds);
                    size = to.Length;
                }
                Console.WriteLine($"  level {level}: {times.Min(),6:F0} ms  {size / 1e6,6:F1} MB");
            }
        }
    }

    private static void Save(string path, byte[] pixels, int w, int h, int bits, IReadOnlyList<PngChunk> chunks, int level = PngWriter.DefaultLevel)
    {
        using var file = File.Create(path);
        PngWriter.Write(file, pixels, w, h, bits, chunks, level);
    }

    /// <summary>Smooth ramps with a little noise and some flat areas, or pure noise.</summary>
    private static byte[] Make(int w, int h, int bits, bool noise)
    {
        var random = new Random(w * 31 + h);
        var pixels = new byte[w * h * 3 * bits / 8];
        if (noise) { random.NextBytes(pixels); return pixels; }
        for (int i = 0; i < w * h * 3; i++)
        {
            int x = i / 3 % w, y = i / 3 / w, c = i % 3;
            int value = y % 200 < 40 ? c * 32000 : (x * (13 + c * 5) + y * 29 + random.Next(300)) & 0xFFFF;
            if (bits == 8) pixels[i] = (byte)(value >> 8);
            else BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan(i * 2), (ushort)value);
        }
        return pixels;
    }

    private static List<(string Type, byte[] Data)> Chunks(byte[] file)
    {
        var chunks = new List<(string, byte[])>();
        for (int at = 8; at < file.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            // checked with a second, slow and simple CRC-32
            uint crc = uint.MaxValue;
            foreach (byte b in file.AsSpan(at + 4, length + 4))
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (0u - (crc & 1)));
            }
            Equal(~crc, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8 + length)), "checksum");
            chunks.Add((Encoding.ASCII.GetString(file, at + 4, 4), file[(at + 8)..(at + 8 + length)]));
            at += length + 12;
        }
        return chunks;
    }

    private static byte[] Decode(string path, int bits) =>
        Tool("ffmpeg", $"-v error -xerror -err_detect crccheck+explode -i \"{path}\" -f rawvideo -pix_fmt {(bits == 8 ? "rgb24" : "rgb48le")} -");

    private static string Probe(string path) =>
        Encoding.ASCII.GetString(Tool("ffprobe", $"-v error -show_entries stream=pix_fmt,color_range,color_space,color_transfer,color_primaries -of csv=p=0 \"{path}\"")).Trim();

    private static byte[] Tool(string name, string arguments)
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "tools", "ffmpeg"))) root = Path.GetDirectoryName(root.TrimEnd('\\'))!;
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(root, "tools", "ffmpeg", "bin", name + ".exe"), arguments)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        process.WaitForExit();
        True(process.ExitCode == 0 && errors.Result.Length == 0, $"{name}: {errors.Result}");
        return output.ToArray();
    }
}
