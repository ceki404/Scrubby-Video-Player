using FFmpeg.AutoGen;

namespace FramePlayer.Engine;

/// A problem worth telling the user about in one line.
public sealed class PlayerException(string message) : Exception(message)
{
    /// FFmpeg's error code, 0 if the problem is not one of its own.
    internal int Code { get; init; }

    /// Throw if an FFmpeg call returned an error code.
    internal static unsafe void Check(int result, string what)
    {
        if (result >= 0) return;
        byte* text = stackalloc byte[256];
        ffmpeg.av_strerror(result, text, 256);
        throw new PlayerException($"FFmpeg error while {what}: {new string((sbyte*)text)}") { Code = result };
    }
}
