namespace FramePlayer.Core;

/// <summary>Picks the file name for a saved clip: IMG_4821_m00s10f100-m00s12f030.mp4, then _2, _3.</summary>
public static class ClipName
{
    private const int MaxNameLength = 255;

    /// <summary>Reserve with the position labels of the range's first and last frame.</summary>
    public static SaveReservation Reserve(string folder, string videoFileName, IFrameTimeline timeline, int startFrame, int endFrame) =>
        Reserve(folder, videoFileName, PositionLabel.Format(timeline, startFrame), PositionLabel.Format(timeline, endFrame));

    /// <summary>
    /// Picks a name that is not in use and reserves it by creating an empty file there, the same way SaveTarget does
    /// for pictures: two clips can never get the same path, and an existing file is never overwritten. The caller
    /// writes the clip over the empty file, or calls Cancel on the reservation when the clip fails or is cancelled.
    /// </summary>
    /// <param name="videoFileName">File name of the video, with extension (a full path also works).</param>
    public static SaveReservation Reserve(string folder, string videoFileName, string startLabel, string endLabel)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return new(null, SaveTarget.Describe(new DirectoryNotFoundException()));
            Directory.CreateDirectory(folder);
            for (int copy = 1; ; copy++)
            {
                string path = Path.Combine(folder, FileName(videoFileName, startLabel, endLabel, copy));
                if (Path.Exists(path)) continue;
                try
                {
                    new FileStream(path, FileMode.CreateNew, FileAccess.Write).Dispose();
                    return new(path, null);
                }
                catch (IOException) when (Path.Exists(path)) { } // someone else took it a moment ago: try the next number
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(null, SaveTarget.Describe(e));
        }
    }

    internal static string FileName(string videoFileName, string startLabel, string endLabel, int copy)
    {
        string name = Path.IsPathFullyQualified(videoFileName) ? Path.GetFileName(videoFileName) : videoFileName;
        int dot = name.LastIndexOf('.');
        string stem = Clean(dot > 0 ? name[..dot] : name);
        if (string.IsNullOrWhiteSpace(stem)) stem = "video";

        string ending = $"_{Clean(startLabel)}-{Clean(endLabel)}{(copy > 1 ? $"_{copy}" : "")}.mp4";
        int room = MaxNameLength - ending.Length;
        if (stem.Length > room)
            stem = stem[..(char.IsHighSurrogate(stem[room - 1]) ? room - 1 : room)];
        return stem + ending;
    }

    private static string Clean(string text)
    {
        var illegal = Path.GetInvalidFileNameChars();
        return string.Concat(text.Select(c => illegal.Contains(c) ? '_' : c));
    }
}
