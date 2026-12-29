using System.Runtime.InteropServices;

namespace FramePlayer.Engine;

/// Windows calls the engine needs.
static partial class Native
{
    [LibraryImport("kernel32.dll")] public static partial int CloseHandle(IntPtr handle);
    [LibraryImport("user32.dll")] public static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [LibraryImport("winmm.dll")] private static partial uint timeBeginPeriod(uint ms);
    [LibraryImport("kernel32.dll")] private static partial IntPtr GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static unsafe partial int SetProcessInformation(IntPtr process, int kind, void* data, int size);

    [LibraryImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr AvSetMmThreadCharacteristics(string task, out uint index);

    /// Let the calling thread run ahead of everything ordinary, as Windows offers for sound.
    public static void UseAudioPriority() => AvSetMmThreadCharacteristics("Pro Audio", out _);

    /// 1 ms sleeps, also while the window is covered (Windows 11 otherwise coarsens them then).
    public static unsafe void UsePreciseTimers()
    {
        timeBeginPeriod(1);
        const int processPowerThrottling = 4;
        uint* state = stackalloc uint[3] { 1 /* version */, 4 /* control: ignore timer resolution */, 0 /* off */ };
        SetProcessInformation(GetCurrentProcess(), processPowerThrottling, state, 12);
    }

    // ---- the "SDR content brightness" setting ----

    [StructLayout(LayoutKind.Sequential)] public struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public int Type, Size; public Luid Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] unsafe struct SourceName { public Header Header; public fixed char Name[32]; }
    [StructLayout(LayoutKind.Sequential)] struct WhiteLevel { public Header Header; public uint Level; }
    // DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO. Flags: bit 0 = the monitor can do HDR, bit 1 = it is switched on.
    [StructLayout(LayoutKind.Sequential)] struct ColourInfo { public Header Header; public uint Flags, Encoding, Bits; }
    // DISPLAYCONFIG_PATH_INFO: only the fields used here are named, the rest is padding (72 bytes in all).
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    struct PathInfo
    {
        [FieldOffset(0)] public Luid SourceAdapter;
        [FieldOffset(8)] public uint SourceId;
        [FieldOffset(20)] public Luid TargetAdapter;
        [FieldOffset(28)] public uint TargetId;
    }

    [LibraryImport("user32.dll")] private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [LibraryImport("user32.dll")] private static unsafe partial int QueryDisplayConfig(uint flags, ref uint paths, PathInfo* path, ref uint modes, byte* mode, IntPtr topology);
    [LibraryImport("user32.dll")] private static unsafe partial int DisplayConfigGetDeviceInfo(Header* request);

    /// Brightness in nits Windows gives SDR white on an HDR display (name like \\.\DISPLAY1), or null if unknown.
    public static unsafe float? SdrWhiteNits(string display)
    {
        if (PathOf(display) is not { } path) return null;
        var white = new WhiteLevel { Header = new Header { Type = 11, Size = sizeof(WhiteLevel), Adapter = path.TargetAdapter, Id = path.TargetId } };
        return DisplayConfigGetDeviceInfo(&white.Header) == 0 && white.Level > 0 ? white.Level * 80f / 1000 : null;
    }

    /// Whether the monitor could show HDR, switched on in Windows or not. False if Windows does not say.
    public static unsafe bool CanHdr(string display)
    {
        if (PathOf(display) is not { } path) return false;
        var colour = new ColourInfo { Header = new Header { Type = 9, Size = sizeof(ColourInfo), Adapter = path.TargetAdapter, Id = path.TargetId } };
        return DisplayConfigGetDeviceInfo(&colour.Header) == 0 && (colour.Flags & 1) != 0;
    }

    /// The connection between graphics card and monitor that Windows calls by this name.
    static unsafe PathInfo? PathOf(string display)
    {
        const uint activePaths = 2;
        const int modeInfoSize = 64;
        if (GetDisplayConfigBufferSizes(activePaths, out uint pathCount, out uint modeCount) != 0) return null;
        var paths = new PathInfo[pathCount];
        var modes = new byte[modeCount * modeInfoSize];
        fixed (PathInfo* p = paths)
        fixed (byte* m = modes)
            if (QueryDisplayConfig(activePaths, ref pathCount, p, ref modeCount, m, 0) != 0) return null;

        foreach (PathInfo path in paths.AsSpan(0, (int)pathCount))
        {
            var name = new SourceName { Header = new Header { Type = 1, Size = sizeof(SourceName), Adapter = path.SourceAdapter, Id = path.SourceId } };
            if (DisplayConfigGetDeviceInfo(&name.Header) == 0 && new string(name.Name) == display) return path;
        }
        return null;
    }
}
