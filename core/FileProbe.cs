using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FramePlayer.Core;

/// <summary>Windows' own identity of a file; it stays the same when the file is renamed or moved on its drive.</summary>
/// <param name="Is64Bit">The drive only offers the older 64-bit ID.</param>
public readonly record struct FileIdentity(ulong Volume, UInt128 Id, bool Is64Bit);

/// <param name="Identity">Null on drives without lasting IDs (FAT, exFAT).</param>
/// <param name="RealPath">The path as Windows spells it now.</param>
internal sealed record FileFacts(FileIdentity? Identity, long Size, DateTime ModifiedUtc, string RealPath);

/// <summary>Looks at files through handles that read attributes only: nothing is locked and no timestamp changes.</summary>
internal static class FileProbe
{
    private const uint ReadAttributes = 0x80, ShareAll = 7, OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000, OpenNoRecall = 0x00100000;
    private const uint DirectoryAttribute = 0x10;
    private const int FileIdInfoClass = 18;

    /// <summary>Null when there is no such file or it cannot be opened.</summary>
    public static FileFacts? Read(string path)
    {
        using var file = CreateFileW(Extended(path), ReadAttributes, ShareAll, 0, OpenExisting, OpenNoRecall, 0);
        return file.IsInvalid ? null : Read(file, path);
    }

    private static FileFacts? Read(SafeFileHandle file, string? fallbackPath)
    {
        if (!GetFileInformationByHandle(file, out var info) || (info.Attributes & DirectoryAttribute) != 0) return null;
        string? path = FinalPath(file) ?? fallbackPath;
        if (path is null) return null;
        long modified = (long)info.ModifiedHigh << 32 | info.ModifiedLow;
        return new FileFacts(HasLastingIds(file) ? Identity(file, info) : null,
            (long)info.SizeHigh << 32 | info.SizeLow, DateTime.FromFileTimeUtc(modified), path);
    }

    private static FileIdentity Identity(SafeFileHandle file, in ByHandleInfo info) =>
        GetFileInformationByHandleEx(file, FileIdInfoClass, out FileIdInfo id, Marshal.SizeOf<FileIdInfo>())
            ? new FileIdentity(id.Volume, new UInt128(id.IdHigh, id.IdLow), false)
            : new FileIdentity(info.Volume, (ulong)info.IndexHigh << 32 | info.IndexLow, true);

    private static bool HasLastingIds(SafeFileHandle file)
    {
        var name = new StringBuilder(64);
        return GetVolumeInformationByHandleW(file, null, 0, out _, out _, out _, name, name.Capacity)
            && name.ToString() is "NTFS" or "ReFS";
    }

    private static string? FinalPath(SafeFileHandle file)
    {
        var buffer = new StringBuilder(32768);
        uint length = GetFinalPathNameByHandleW(file, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) return null;
        string path = buffer.ToString();
        if (path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) return @"\\" + path[8..];
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <summary>Deleting to the Recycle Bin is only a move for Windows; for the user the file is gone.</summary>
    public static bool IsDeletedPlace(string path) =>
        path.Split('\\').Any(p => p.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
                               || p.Equals("$Extend", StringComparison.OrdinalIgnoreCase));

    /// <summary>Paths over 260 characters need this prefix.</summary>
    private static string Extended(string path) =>
        path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    /// <summary>The local drives that are connected now, found by volume serial number. Make one per check.</summary>
    public sealed class Drives
    {
        private readonly Lazy<Dictionary<(ulong Volume, bool Is64Bit), string>> _roots = new(FindRoots);

        /// <summary>The file with this ID wherever it now is, or null.</summary>
        public FileFacts? Find(FileIdentity id)
        {
            if (!_roots.Value.TryGetValue((id.Volume, id.Is64Bit), out var root)) return null;
            using var volume = OpenFolder(root);
            if (volume.IsInvalid) return null;
            var wanted = new FileIdDescriptor
            {
                Size = Marshal.SizeOf<FileIdDescriptor>(),
                Type = id.Is64Bit ? 0 : 2,
                IdLow = (ulong)id.Id,
                IdHigh = (ulong)(id.Id >> 64),
            };
            using var file = OpenFileById(volume, wanted, ReadAttributes, ShareAll, 0, OpenNoRecall);
            if (file.IsInvalid) return null;
            var facts = Read(file, null);
            return facts != null && !IsDeletedPlace(facts.RealPath) ? facts : null;
        }

        private static Dictionary<(ulong, bool), string> FindRoots()
        {
            var roots = new Dictionary<(ulong, bool), string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                using var folder = OpenFolder(drive.Name);
                if (folder.IsInvalid || !GetFileInformationByHandle(folder, out var info)) continue;
                var id = Identity(folder, info);
                roots.TryAdd((id.Volume, id.Is64Bit), drive.Name);
            }
            return roots;
        }

        private static SafeFileHandle OpenFolder(string path) =>
            CreateFileW(path, ReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics, 0);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleInfo
    {
        public uint Attributes;
        public ulong Created, Accessed;
        public uint ModifiedLow, ModifiedHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo { public ulong Volume, IdLow, IdHigh; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdDescriptor { public int Size, Type; public ulong IdLow, IdHigh; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle volume, in FileIdDescriptor id, uint access, uint share, nint security, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileIdInfo info, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool GetVolumeInformationByHandleW(SafeFileHandle file, StringBuilder? volumeName, int volumeNameLength,
        out uint serial, out uint maxNameLength, out uint flags, StringBuilder fileSystem, int fileSystemLength);
}
