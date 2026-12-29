using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using FFmpeg.AutoGen;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// One subtitle source of a video: a track inside the file (FilePath null, Stream = its stream number)
/// or a subtitle file (FilePath). Supported is false for picture-type tracks (Blu-ray, DVD), which are
/// listed so that the interface can grey them, and never read.
public sealed record SubtitleTrack(string Name, string? Language, string? Title, string Codec, bool Supported, string? FilePath, int Stream)
{
    public bool External => FilePath != null;
}

public enum SubtitleLoadState { None, Loading, Ready, Failed }

/// One subtitle: shown from Start up to (not including) End, in microseconds. Text is plain, lines separated by '\n'.
public readonly record struct SubtitleCue(long Start, long End, string Text)
{
    public string[] Lines => Text.Split('\n');
}

/// Finds the subtitles of a video and reads them, with FFmpeg's own demuxers and decoders. Nothing here
/// touches the player: every call opens its own file handle and can run on any thread.
static unsafe partial class SubtitleReader
{
    static readonly string[] Extensions = [".srt", ".ass", ".ssa", ".vtt"];

    // ---- what is there ----

    /// Text and picture tracks inside the video, then the subtitle files next to it that carry its name
    /// (name.srt, name.en.srt, name.anything.ass ...).
    public static List<SubtitleTrack> List(string video, CancellationToken cancel)
    {
        var tracks = new List<SubtitleTrack>();
        AVIOInterruptCB_callback cancelled = _ => cancel.IsCancellationRequested ? 1 : 0;
        AVFormatContext* format = avformat_alloc_context();
        format->interrupt_callback.callback = cancelled;
        if (avformat_open_input(&format, video, null, null) >= 0)
        {
            // Transport streams and the like only show their tracks once some of the file has been read.
            if ((format->ctx_flags & AVFMTCTX_NOHEADER) != 0) avformat_find_stream_info(format, null);
            for (int i = 0, number = 0; i < format->nb_streams; i++)
            {
                AVStream* st = format->streams[i];
                if (st->codecpar->codec_type != AVMediaType.AVMEDIA_TYPE_SUBTITLE) continue;
                number++;
                string? language = Tag(st, "language"), title = Tag(st, "title");
                if (language == "und") language = null;
                string name = LanguageName(language) ?? $"Track {number}";
                tracks.Add(new SubtitleTrack(title == null || title.Equals(name, StringComparison.OrdinalIgnoreCase) ? name : $"{name} - {title}", language, title,
                    avcodec_get_name(st->codecpar->codec_id), IsText(st->codecpar->codec_id), null, i));
            }
            avformat_close_input(&format);
        }
        GC.KeepAlive(cancelled);

        try
        {
            string stem = Path.GetFileNameWithoutExtension(video) + ".";
            var files = Directory.EnumerateFiles(Path.GetDirectoryName(video)!, stem + "*")
                .Where(f => Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                    && Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f).Count(c => c == '.')).ThenBy(f => f, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files) tracks.Add(External(file, video));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a folder that cannot be listed has no subtitle files
        return tracks;
    }

    /// A subtitle file as a track of this video. "name.en.srt" next to "name.mp4" has the language "en".
    public static SubtitleTrack External(string file, string video)
    {
        string name = Path.GetFileName(file), stem = Path.GetFileNameWithoutExtension(video) + ".";
        string middle = name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(name[stem.Length..]) : "";
        string? language = middle.Length > 0 && LanguageName(middle) != null ? middle : null;
        return new SubtitleTrack(name, language, null, Path.GetExtension(name).TrimStart('.').ToLowerInvariant(), true, Path.GetFullPath(file), -1);
    }

    static bool IsText(AVCodecID codec)
    {
        AVCodecDescriptor* about = avcodec_descriptor_get(codec);
        return about != null && (about->props & AV_CODEC_PROP_TEXT_SUB) != 0 && avcodec_find_decoder(codec) != null;
    }

    static string? Tag(AVStream* st, string key)
    {
        AVDictionaryEntry* entry = av_dict_get(st->metadata, key, null, 0);
        string? value = entry == null ? null : Marshal.PtrToStringUTF8((IntPtr)entry->value);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    // Video files name languages with three letters, and a few of those differ from the ones Windows knows.
    const string OtherCodes = "ger deu fre fra dut nld cze ces gre ell chi zho rum ron slo slk alb sqi arm hye baq eus bur mya geo kat ice isl mac mkd may msa per fas tib bod wel cym scr hrv scc srp";
    static readonly Lazy<Dictionary<string, string>> Languages = new(() =>
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (culture.Name.Length == 0 || culture.Name.Contains('-')) continue;
            names.TryAdd(culture.TwoLetterISOLanguageName, culture.EnglishName);
            names.TryAdd(culture.ThreeLetterISOLanguageName, culture.EnglishName);
        }
        string[] other = OtherCodes.Split(' ');
        for (int i = 0; i < other.Length; i += 2)
            if (names.TryGetValue(other[i + 1], out string? name)) names.TryAdd(other[i], name);
        return names;
    });

    /// "en", "eng", "slv" -> English, English, Slovenian. Null if it is not a language code.
    public static string? LanguageName(string? code) =>
        code != null && code.Length is 2 or 3 && Languages.Value.TryGetValue(code, out string? name) ? name : null;

    // ---- reading ----

    /// Read every cue of a track and hand each one to 'add' as soon as it is read. file = the video (with
    /// the track's stream number) or a subtitle file (stream -1). nearUs: where the viewer is now; a long
    /// video is read from there to the end first and the part before it afterwards, so that the subtitles
    /// being looked at do not wait for the whole file.
    public static void Read(string file, int stream, string? language, long nearUs, Action<SubtitleCue> add, CancellationToken cancel)
    {
        string? charset = stream < 0 ? LegacyCharset(file, language) : null;
        AVIOInterruptCB_callback cancelled = _ => cancel.IsCancellationRequested ? 1 : 0;
        AVFormatContext* format = avformat_alloc_context();
        AVCodecContext* codec = null;
        AVPacket* packet = null;
        format->interrupt_callback.callback = cancelled;
        if (avformat_open_input(&format, file, null, null) < 0) throw new PlayerException("Cannot read subtitles from " + file);
        try
        {
            if (stream < 0)
            {
                if (format->nb_streams == 0) avformat_find_stream_info(format, null);
                stream = av_find_best_stream(format, AVMediaType.AVMEDIA_TYPE_SUBTITLE, -1, -1, null, 0);
            }
            if (stream < 0 || stream >= format->nb_streams) throw new PlayerException("No subtitles in " + file);
            for (int i = 0; i < format->nb_streams; i++)
                if (i != stream) format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
            AVStream* st = format->streams[stream];
            AVCodec* decoder = IsText(st->codecpar->codec_id) ? avcodec_find_decoder(st->codecpar->codec_id) : null;
            if (decoder == null) throw new PlayerException($"Subtitles of the kind {avcodec_get_name(st->codecpar->codec_id)} cannot be shown");
            codec = avcodec_alloc_context3(decoder);
            PlayerException.Check(avcodec_parameters_to_context(codec, st->codecpar), "subtitle parameters");
            codec->pkt_timebase = st->time_base;
            AVDictionary* options = null;
            if (charset != null) av_dict_set(&options, "sub_charenc", charset, 0);
            int opened = avcodec_open2(codec, decoder, &options);
            av_dict_free(&options);
            PlayerException.Check(opened, "opening the subtitle decoder");
            packet = av_packet_alloc();

            // From where the viewer is to the end, then from the beginning up to the first packet already read.
            (long Pts, long Pos)? first = null;
            bool fromMiddle = nearUs > 10_000_000 && av_seek_frame(format, -1, nearUs - 5_000_000, AVSEEK_FLAG_BACKWARD) >= 0;
            for (int pass = fromMiddle ? 0 : 1; pass < 2; pass++)
            {
                if (pass == 1 && fromMiddle)
                {
                    if (avformat_seek_file(format, -1, long.MinValue, StartTime(format), long.MaxValue, 0) < 0) break;
                    avcodec_flush_buffers(codec);
                }
                while (!cancel.IsCancellationRequested && av_read_frame(format, packet) >= 0)
                {
                    if (packet->stream_index == stream)
                    {
                        if (pass == 1 && first == (packet->pts, packet->pos)) break; // the rest is known
                        first ??= (packet->pts, packet->pos);
                        if (Decode(codec, st, packet) is { } cue) add(cue);
                    }
                    av_packet_unref(packet);
                }
                av_packet_unref(packet);
            }
        }
        finally
        {
            av_packet_free(&packet);
            avcodec_free_context(&codec);
            avformat_close_input(&format);
            GC.KeepAlive(cancelled);
        }
    }

    static long StartTime(AVFormatContext* format) => format->start_time != AV_NOPTS_VALUE ? format->start_time : 0;

    static SubtitleCue? Decode(AVCodecContext* codec, AVStream* st, AVPacket* packet)
    {
        long pts = packet->pts != AV_NOPTS_VALUE ? packet->pts : packet->dts;
        AVSubtitle sub = default;
        int got = 0;
        if (pts == AV_NOPTS_VALUE || avcodec_decode_subtitle2(codec, &sub, &got, packet) < 0 || got == 0) return null;
        try
        {
            var microseconds = new AVRational { num = 1, den = 1_000_000 };
            long start = av_rescale_q(pts, st->time_base, microseconds) + sub.start_display_time * 1000L;
            long length = sub.end_display_time is not (0 or uint.MaxValue) ? (sub.end_display_time - sub.start_display_time) * 1000L
                : packet->duration > 0 ? av_rescale_q(packet->duration, st->time_base, microseconds)
                : 4_000_000; // it does not say: long enough to read
            var text = new StringBuilder();
            for (int i = 0; i < sub.num_rects; i++)
            {
                AVSubtitleRect* rect = sub.rects[i];
                string? part = rect->ass != null ? Clean(Marshal.PtrToStringUTF8((IntPtr)rect->ass)!, 8)
                    : rect->text != null ? Clean(Marshal.PtrToStringUTF8((IntPtr)rect->text)!, 0) : null;
                if (string.IsNullOrEmpty(part)) continue;
                if (text.Length > 0) text.Append('\n');
                text.Append(part);
            }
            return text.Length > 0 && length > 0 ? new SubtitleCue(start, start + length, text.ToString()) : null;
        }
        finally { avsubtitle_free(&sub); }
    }

    [GeneratedRegex(@"</?(?:i|b|u|s|font|c|v|ruby|rt|lang|span)(?:[\s.][^<>]*)?>", RegexOptions.IgnoreCase)]
    private static partial Regex Markup();

    [GeneratedRegex(@"\\p\d+")]
    private static partial Regex DrawingTag();

    /// The words of a decoded subtitle. Every FFmpeg text decoder delivers a line of the ASS format: a number
    /// of comma-separated fields, then the text with {\override} blocks, \N for a new line and \h for a
    /// space that does not break. Styling, positions and drawings are dropped.
    internal static string Clean(string line, int fields)
    {
        int at = 0;
        for (int i = 0; i < fields; i++)
        {
            at = line.IndexOf(',', at) + 1;
            if (at == 0) return "";
        }
        var text = new StringBuilder(line.Length - at);
        bool drawing = false;
        for (int i = at; i < line.Length; i++)
        {
            char c = line[i], next = i + 1 < line.Length ? line[i + 1] : '\0';
            if (c == '{' && line.IndexOf('}', i) is > 0 and var close)
            {
                // {\p1} starts a vector drawing (its "text" is coordinates), {\p0} ends it.
                foreach (Match scale in DrawingTag().Matches(line[i..close])) drawing = scale.Value.Any(d => d is >= '1' and <= '9');
                i = close;
            }
            else if (drawing) continue;
            else if (c == '\\' && next == 'N') { text.Append('\n'); i++; }
            else if (c == '\\' && next is 'n' or 'h') { text.Append(' '); i++; }
            else if (c == '\\' && next is '{' or '}') { text.Append(next); i++; }
            else if (c != '\r') text.Append(c);
        }
        var lines = Markup().Replace(text.ToString(), "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
        return string.Join('\n', lines);
    }

    // ---- old encodings ----

    [LibraryImport("kernel32.dll")] private static partial int GetACP();

    // Language codes (as in name.sl.srt) whose subtitle files were written in these Windows code pages.
    const string CodePages = "1250 sl slv hr hrv bs bos cs cze ces sk slo slk pl pol hu hun ro rum ron sq 1251 ru rus uk ukr bg bul be bel mk mac mkd sr srp " +
        "1253 el gre ell 1254 tr tur 1255 he heb 1256 ar ara fa per fas 1257 lt lit lv lav et est";

    /// Null if the file is UTF-8 or carries a byte-order mark (FFmpeg reads those itself); otherwise the
    /// name of the Windows code page it was most likely written in, for FFmpeg to convert from.
    internal static string? LegacyCharset(string file, string? language)
    {
        byte[] bytes;
        try
        {
            if (new FileInfo(file).Length > 64 << 20) return null; // not a subtitle file anyone wrote
            bytes = File.ReadAllBytes(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (bytes.Length >= 2 && (bytes[0], bytes[1]) is (0xFF, 0xFE) or (0xFE, 0xFF) or (0xEF, 0xBB)) return null;
        try { new UTF8Encoding(false, true).GetCharCount(bytes); return null; }
        catch (DecoderFallbackException) { }

        int page = 0;
        foreach (string word in CodePages.Split(' '))
            if (char.IsAsciiDigit(word[0])) page = int.Parse(word);
            else if (word.Equals(language, StringComparison.OrdinalIgnoreCase)) return "CP" + page;

        // No language in the name: go by the bytes. Text where most letters are above 127 is not in the
        // Latin alphabet. Latin text with the bytes of š, ž, ť, ź, ł or ą is Central European (in the
        // Western code page those bytes are rare signs). Anything else: as this PC is set up, or Western.
        int system = GetACP(), high = bytes.Count(b => b >= 0x80), letters = bytes.Count(b => b >= 0x80 || char.IsAsciiLetter((char)b));
        if (high * 2 > letters) return "CP" + (system is 1251 or 1253 or 1255 or 1256 ? system : 1251);
        if (bytes.Any(b => b is 0x8A or 0x8E or 0x9A or 0x9E or 0x8D or 0x9D or 0x8F or 0x9F or 0xB3 or 0xB9)) return "CP1250";
        return "CP" + (system is 1250 or 1252 or 1254 or 1257 or 1258 ? system : 1252);
    }
}
