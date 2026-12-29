namespace FramePlayer.Core;

public enum SaveFailure { FolderUnreachable, NoPermission, DiskFull, Other }

/// <summary>Why a frame could not be saved. Reason completes the notice "Couldn't save: ...".</summary>
public sealed record SaveProblem(SaveFailure Failure, string Reason)
{
    /// <summary>True when choosing another folder would help, so the notice shows its Settings button.</summary>
    public bool FolderIsTheCause => Failure is SaveFailure.FolderUnreachable or SaveFailure.NoPermission;
}

/// <summary>Either a reserved Path, or a Problem.</summary>
public sealed record SaveReservation(string? Path, SaveProblem? Problem)
{
    /// <summary>Call when writing the picture failed: removes the reserved file. Never throws.</summary>
    public void Cancel()
    {
        if (Path is null) return;
        try { File.Delete(Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Picks the file name for a saved frame.</summary>
public static class SaveTarget
{
    private const int MaxNameLength = 255;

    /// <summary>What an HDR picture has in its name just before ".png", so that the two kinds can never be mixed up.</summary>
    public const string HdrSuffix = "_hdr";

    /// <summary>
    /// Picks a name that is not in use and reserves it by creating an empty file there. Creating is atomic, so two
    /// quick saves can never get the same path. The caller then overwrites the empty file with the picture.
    /// </summary>
    /// <param name="videoFileName">File name of the video, with extension (a full path also works).</param>
    /// <param name="label">Position label, e.g. m02s14f037.</param>
    /// <param name="suffix">Comes last in the name, after the number: "" or HdrSuffix.</param>
    public static SaveReservation Reserve(string folder, string videoFileName, string label, string suffix = "") =>
        Reserve(folder, videoFileName, label, suffix, 1, out _);

    /// <summary>
    /// The standard and the HDR picture of one key press, each in its own folder (which may be the same one). Both
    /// names get the same number: the first one that is free in both places. If one of the two cannot be reserved,
    /// the other still is.
    /// </summary>
    public static (SaveReservation Standard, SaveReservation Hdr) ReservePair(string standardFolder, string hdrFolder, string videoFileName, string label)
    {
        for (int from = 1; ; )
        {
            SaveReservation standard = Reserve(standardFolder, videoFileName, label, "", from, out int first);
            SaveReservation hdr = Reserve(hdrFolder, videoFileName, label, HdrSuffix, standard.Path is null ? from : first, out int second);
            if (standard.Path is null || hdr.Path is null || first == second) return (standard, hdr);
            // That number was taken in the HDR folder: both move on to the next one that might be free in both.
            standard.Cancel();
            hdr.Cancel();
            from = second;
        }
    }

    private static SaveReservation Reserve(string folder, string videoFileName, string label, string suffix, int from, out int copy)
    {
        copy = from;
        try
        {
            if (!Path.IsPathFullyQualified(folder)) return Fail(new DirectoryNotFoundException());
            Directory.CreateDirectory(folder);
            for (; ; copy++)
            {
                string path = Path.Combine(folder, FileName(videoFileName, label, copy, suffix));
                if (Path.Exists(path)) continue;
                try
                {
                    new FileStream(path, FileMode.CreateNew, FileAccess.Write).Dispose();
                    return new SaveReservation(path, null);
                }
                catch (IOException) when (Path.Exists(path)) { } // someone else took it a moment ago: try the next number
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail(e);
        }
    }

    /// <summary>Turns a file error into a reason; also for errors met while writing the picture itself.</summary>
    public static SaveProblem Describe(Exception error) => error switch
    {
        UnauthorizedAccessException => new(SaveFailure.NoPermission, "no permission to write to the save folder"),
        DirectoryNotFoundException or DriveNotFoundException or ArgumentException or NotSupportedException => Unreachable,
        IOException io => (io.HResult & 0xFFFF) switch
        {
            39 or 112 => new(SaveFailure.DiskFull, "the disk is full"),
            19 => new(SaveFailure.NoPermission, "the save folder is write-protected"),
            // not ready, bad network path/name, device gone, name syntax, folder is really a file, bad folder name
            2 or 3 or 21 or 53 or 55 or 64 or 67 or 80 or 123 or 183 or 267 or 1167 or 1231 => Unreachable,
            _ => new(SaveFailure.Other, "the file could not be written"),
        },
        _ => new(SaveFailure.Other, "the file could not be written"),
    };

    private static SaveProblem Unreachable => new(SaveFailure.FolderUnreachable, "the save folder can't be found");

    private static SaveReservation Fail(Exception error) => new(null, Describe(error));

    internal static string FileName(string videoFileName, string label, int copy, string suffix = "")
    {
        string name = Path.IsPathFullyQualified(videoFileName) ? Path.GetFileName(videoFileName) : videoFileName;
        int dot = name.LastIndexOf('.');
        string stem = Clean(dot > 0 ? name[..dot] : name);
        if (string.IsNullOrWhiteSpace(stem)) stem = "video";

        string ending = $"_{Clean(label)}{(copy > 1 ? $"_{copy}" : "")}{suffix}.png";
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
