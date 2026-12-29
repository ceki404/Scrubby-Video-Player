using System.Runtime.InteropServices;

namespace FramePlayer.Core;

/// <summary>Which files count as videos, how they are ordered, and how durations are written.</summary>
public static class VideoFiles
{
    /// <summary>With the dot, lower case. Also for the file dialog's filter.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
    [
        ".mov", ".mp4", ".m4v", ".qt", ".3gp", ".3g2",
        ".mkv", ".webm", ".avi", ".divx", ".wmv", ".asf", ".flv", ".f4v",
        ".mpg", ".mpeg", ".mpe", ".m1v", ".m2v", ".mp2v", ".vob",
        ".ts", ".m2ts", ".mts", ".m2t", ".mxf", ".dv", ".ogv", ".ogm", ".rm", ".rmvb",
        ".hevc", ".h265", ".265", ".h264", ".264", ".ivf", ".y4m", ".nut", ".wtv",
    ];

    private static readonly HashSet<string> Known = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsVideo(string path) => Known.Contains(Path.GetExtension(path));

    /// <summary>File Explorer's order: IMG_9 before IMG_10.</summary>
    public static int CompareNames(string a, string b)
    {
        int order = StrCmpLogicalW(a, b);
        return order != 0 ? order : string.CompareOrdinal(a, b);
    }

    /// <summary>0:42, 12:05, 1:02:14; whole seconds, rounded down. Empty when unknown.</summary>
    public static string FormatDuration(TimeSpan? duration)
    {
        if (duration is not { } d || d < TimeSpan.Zero) return "";
        int hours = (int)d.TotalHours;
        return hours > 0 ? $"{hours}:{d.Minutes:00}:{d.Seconds:00}" : $"{d.Minutes}:{d.Seconds:00}";
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string a, string b);
}
