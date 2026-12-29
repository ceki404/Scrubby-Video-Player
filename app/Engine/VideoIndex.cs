using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using FramePlayer.Core;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// Exact frame table of one file. Every video packet is read (not decoded) and numbered by its place in
/// display order. A decoded picture is matched to its number by its display time (pts), which is exact:
/// the decoder hands back the very value stored in the file. Files without a distinct pts on every frame
/// are matched by ordinal instead: the packet's position in the file's own packet order.
public sealed unsafe class VideoIndex
{
    /// A place decoding can start. Frame = first frame number shown at or after this keyframe.
    /// Time = the packet's pts, or its dts if it has no pts.
    public readonly record struct Key(int Frame, int Ordinal, long Time, long Dts);

    public readonly string Path;
    public readonly int Width, Height, RotationCw;
    /// Size the picture should have on screen before any rotation (differs from Width x Height only for non-square pixels).
    public readonly int DisplayWidth, DisplayHeight;
    /// Average over the whole file; frames need not be evenly spaced (see TimeOf).
    public readonly double Fps;
    public readonly string CodecName, PixelFormat;
    public readonly bool TenBit;
    public readonly AVColorPrimaries Primaries;
    public readonly AVColorTransferCharacteristic Transfer;
    public readonly AVColorSpace Matrix;
    public readonly bool FullRange;
    public readonly AVChromaLocation ChromaLocation;
    /// Brightest content in a PQ file according to its metadata; 1000 if it does not say.
    public readonly float ContentPeakNits = 1000;
    /// How the frame numbers were found, for reports.
    public readonly string Numbering = "by timestamp";

    /// The frames in seconds, for position labels and the jump box.
    public IFrameTimeline Timeline { get; private set; } = null!;
    public double BuildMs { get; private set; }
    public Key[] Keys { get; private set; } = [];
    public int Count => _pts.Length;
    public bool IsHlg => Transfer == AVColorTransferCharacteristic.AVCOL_TRC_ARIB_STD_B67;
    public bool IsPq => Transfer == AVColorTransferCharacteristic.AVCOL_TRC_SMPTE2084;
    public bool IsHdr => IsHlg || IsPq;

    readonly record struct Packet(long Pts, long Dts, bool IsKey, bool Shown)
    {
        public long Time => Pts != AV_NOPTS_VALUE ? Pts : Dts;
    }

    readonly AVRational _timeBase;
    readonly Packet[] _packets;   // by ordinal
    long[] _pts = [];             // by frame number, in _timeBase units
    int[] _ordinals = [];         // by frame number
    int[] _numbers = [];          // by ordinal; -1 = never shown
    Dictionary<long, int>? _numberByPts; // null if the file has to be matched by ordinal

    public VideoIndex(string path)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Path = path;
        AVFormatContext* format = OpenInput(path, out int stream);
        try
        {
            AVStream* st = format->streams[stream];
            AVCodecParameters* par = st->codecpar;
            var pixelFormat = (AVPixelFormat)par->format;
            AVPixFmtDescriptor* desc = av_pix_fmt_desc_get(pixelFormat);
            if (desc == null || par->width <= 0 || par->height <= 0)
                throw new PlayerException($"FFmpeg cannot read the picture format of this file ({avcodec_get_name(par->codec_id)}): {path}");

            Width = par->width;
            Height = par->height;
            AVRational shape = av_guess_sample_aspect_ratio(format, st, null);
            double aspect = shape.num > 0 && shape.den > 0 ? av_q2d(shape) : 1;
            DisplayWidth = Math.Max(1, (int)Math.Round(Width * aspect));
            DisplayHeight = Height;
            CodecName = avcodec_get_name(par->codec_id);
            PixelFormat = av_get_pix_fmt_name(pixelFormat);
            TenBit = desc->comp[0].depth > 8;
            // RGB sources are converted to limited-range BT.709 YUV by the software decoder.
            bool rgb = (desc->flags & (ulong)(AV_PIX_FMT_FLAG_RGB | AV_PIX_FMT_FLAG_PAL)) != 0;
            Primaries = par->color_primaries;
            Transfer = par->color_trc;
            Matrix = rgb ? AVColorSpace.AVCOL_SPC_BT709 : par->color_space;
            FullRange = !rgb && (par->color_range == AVColorRange.AVCOL_RANGE_JPEG || PixelFormat.StartsWith("yuvj"));
            ChromaLocation = par->chroma_location;
            _timeBase = st->time_base;

            AVPacketSideData* side = Side(par, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
            if (side != null)
            {
                // FFmpeg reports the angle counter-clockwise; we keep it clockwise.
                double ccw = av_display_rotation_get(*(int_array9*)side->data);
                if (double.IsFinite(ccw)) RotationCw = (((int)Math.Round(-ccw / 90) * 90) % 360 + 360) % 360;
            }
            ContentPeakNits = ReadContentPeak(par) ?? ContentPeakNits;

            _packets = ReadPackets(format, stream, par->codec_id);
            int[] shown = [.. Enumerable.Range(0, _packets.Length).Where(i => _packets[i].Shown)];
            if (shown.Length == 0 || !_packets.Any(p => p.IsKey)) throw new PlayerException("No video frames found in " + path);
            if (shown.Any(i => _packets[i].Time == AV_NOPTS_VALUE))
                throw new PlayerException($"This file has frames without any timestamp, so its frames cannot be numbered exactly: {path}");

            long[] pts = [.. shown.Select(i => _packets[i].Time)];
            if (st->codecpar->video_delay > 0 && shown.Any(i => _packets[i].Pts == AV_NOPTS_VALUE))
            {
                // Decoding times only, and the frames are stored in another order than they are shown
                // (B-frames in AVI). Only the decoder knows the display order, so ask it once.
                Numbering = "by decoding once (the file has no display times)";
                shown = DecodedOrder();
                pts = [.. shown.Select(i => _packets[i].Dts)];
                Array.Sort(pts);
            }
            else
            {
                Array.Sort(pts, shown);
                if (shown.All(i => _packets[i].Pts != AV_NOPTS_VALUE) && pts.Distinct().Count() == pts.Length) _numberByPts = [];
                else Numbering = "by packet order (not every frame has its own display time)";
            }
            for (int i = 1; i < pts.Length; i++)
                if (pts[i] == pts[i - 1] && shown[i] < shown[i - 1])
                    throw new PlayerException($"Frames {i - 1} and {i} have the same timestamp, so they cannot be numbered exactly: {path}");
            SetFrames(pts, shown);

            // The file's own figure is the more precise one, but it can be plain wrong: check it against the frames.
            double claimed = av_q2d(st->avg_frame_rate), counted = Count > 1 ? (Count - 1) / (TimeOf(Count - 1) - TimeOf(0)) : claimed;
            Fps = Math.Abs(claimed / counted - 1) < 0.01 ? claimed : counted;
        }
        finally { avformat_close_input(&format); }
        BuildMs = clock.Elapsed.TotalMilliseconds;
    }

    static Packet[] ReadPackets(AVFormatContext* format, int stream, AVCodecID codec)
    {
        var packets = new List<Packet>();
        AVPacket* packet = av_packet_alloc();
        int r;
        while ((r = av_read_frame(format, packet)) >= 0)
        {
            if (IsVideo(packet, stream))
            {
                // Packets an edit list trims away are never output by the decoder, so they get no number,
                // but a trimmed keyframe is still a valid place to start decoding. VP8 stores helper
                // pictures that are never shown as packets of their own; bit 4 of the first byte tells.
                bool shown = (packet->flags & AV_PKT_FLAG_DISCARD) == 0
                    && !(codec == AVCodecID.AV_CODEC_ID_VP8 && (packet->data[0] & 0x10) == 0);
                packets.Add(new Packet(packet->pts, packet->dts, (packet->flags & AV_PKT_FLAG_KEY) != 0, shown));
            }
            av_packet_unref(packet);
        }
        av_packet_free(&packet);
        return [.. packets];
    }

    /// The packets that count: both the index and the decoder skip the same ones, so ordinals agree.
    internal static bool IsVideo(AVPacket* packet, int stream) => packet->stream_index == stream && packet->size > 0;

    void SetFrames(long[] pts, int[] ordinals)
    {
        _pts = pts;
        _ordinals = ordinals;
        _numbers = new int[_packets.Length];
        Array.Fill(_numbers, -1);
        _numberByPts?.Clear();
        Timeline = new FrameTimeline(pts, _timeBase.num, _timeBase.den);
        for (int i = 0; i < Count; i++)
        {
            _numbers[ordinals[i]] = i;
            _numberByPts?.Add(pts[i], i);
        }

        var keys = new List<Key>();
        for (int o = 0; o < _packets.Length; o++)
        {
            Packet p = _packets[o];
            if (!p.IsKey || p.Time == AV_NOPTS_VALUE) continue;
            int frame = _numbers[o];
            if (frame < 0) { frame = Array.BinarySearch(pts, p.Time); if (frame < 0) frame = ~frame; }
            if (frame < Count) keys.Add(new Key(frame, o, p.Time, p.Dts != AV_NOPTS_VALUE ? p.Dts : p.Time));
        }
        Keys = [.. keys.OrderBy(k => k.Frame).ThenBy(k => k.Ordinal)];
    }

    /// The decoder's first picture turned out to be this frame: whatever is numbered before it (pictures
    /// that depend on data from before the start of the file) can never be shown, so it gets no number.
    internal void TrimStart(int first)
    {
        if (first > 0) SetFrames(_pts[first..], _ordinals[first..]);
    }

    /// Decode the whole file once in software and list the ordinals in the order they come out.
    int[] DecodedOrder()
    {
        var order = new List<int>();
        using var decoder = new Decoder(this, null);
        while (decoder.ReadOrdinal() is >= 0 and var ordinal) order.Add(ordinal);
        return [.. order];
    }

    static float? ReadContentPeak(AVCodecParameters* par)
    {
        AVPacketSideData* side = Side(par, AVPacketSideDataType.AV_PKT_DATA_CONTENT_LIGHT_LEVEL);
        if (side != null && ((AVContentLightMetadata*)side->data)->MaxCLL > 0) return ((AVContentLightMetadata*)side->data)->MaxCLL;
        side = Side(par, AVPacketSideDataType.AV_PKT_DATA_MASTERING_DISPLAY_METADATA);
        if (side == null) return null;
        var mastering = (AVMasteringDisplayMetadata*)side->data;
        return mastering->has_luminance != 0 && av_q2d(mastering->max_luminance) is > 0 and var peak ? (float)peak : null;
    }

    static AVPacketSideData* Side(AVCodecParameters* par, AVPacketSideDataType type) =>
        av_packet_side_data_get(par->coded_side_data, par->nb_coded_side_data, type);

    internal static AVFormatContext* OpenInput(string path, out int stream)
    {
        AVFormatContext* format = null;
        if (avformat_open_input(&format, path, null, null) < 0) throw new PlayerException("Cannot open " + path);
        if (!IsVideoFormat(format)) { avformat_close_input(&format); throw new PlayerException("Cannot open " + path); }
        avformat_find_stream_info(format, null);
        stream = av_find_best_stream(format, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
        if (stream < 0) { avformat_close_input(&format); throw new PlayerException("No video in " + path); }
        for (int i = 0; i < format->nb_streams; i++)
            if (i != stream) format->streams[i]->discard = AVDiscard.AVDISCARD_ALL;
        return format;
    }

    /// FFmpeg also "plays" plain text and still pictures.
    static bool IsVideoFormat(AVFormatContext* format)
    {
        string kind = Marshal.PtrToStringUTF8((IntPtr)format->iformat->name) ?? "";
        return kind is not ("tty" or "image2") && !kind.EndsWith("_pipe");
    }

    /// Frame number of a decoded picture, or -1 if it is one that is never shown.
    internal int NumberOf(int ordinal, long pts) =>
        _numberByPts != null ? _numberByPts.GetValueOrDefault(pts, -1)
        : ordinal >= 0 && ordinal < _numbers.Length ? _numbers[ordinal] : -1;

    /// Does this packet carry the time the index saw at that ordinal? (Checks that seeking landed where we think.)
    internal bool Matches(int ordinal, long pts) =>
        ordinal < _packets.Length && (pts == _packets[ordinal].Pts || pts == AV_NOPTS_VALUE || _packets[ordinal].Pts == AV_NOPTS_VALUE);

    /// Index into Keys of the last keyframe at or before this frame (the first one if there is none).
    public int KeyIndexFor(int frame)
    {
        int lo = 0, hi = Keys.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Keys[mid].Frame <= frame) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    /// When a frame is shown, exactly: in units of TimeBase (clip saving keeps these to the tick).
    internal long PtsOf(int frame) => _pts[frame];
    internal AVRational TimeBase => _timeBase;

    /// When a frame is shown, in seconds on the file's own clock (the one the sound track uses too).
    public double TimeOf(int frame) => _pts[frame] * av_q2d(_timeBase);

    /// The last frame whose time has come; the first frame if none has.
    public int FrameAt(double time)
    {
        int lo = 0, hi = Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (TimeOf(mid) <= time) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    public string Label(int frame) => PositionLabel.Format(Timeline, frame);

    /// How long the video in a file is, without reading its frames; null if it is not a video or does not say.
    /// Safe to call on any thread, also while files are playing.
    public static TimeSpan? ReadDuration(string path, CancellationToken cancel)
    {
        AVIOInterruptCB_callback cancelled = _ => cancel.IsCancellationRequested ? 1 : 0;
        AVFormatContext* format = avformat_alloc_context();
        format->interrupt_callback.callback = cancelled;
        if (avformat_open_input(&format, path, null, null) < 0) return null;
        try
        {
            if (!IsVideoFormat(format)) return null;
            // Most files say it in their header. Only for the others (transport streams, for example) FFmpeg looks further.
            TimeSpan? duration = Duration(format);
            if (duration == null && !cancel.IsCancellationRequested && avformat_find_stream_info(format, null) >= 0) duration = Duration(format);
            return cancel.IsCancellationRequested ? null : duration;
        }
        finally
        {
            avformat_close_input(&format);
            GC.KeepAlive(cancelled);
        }

        static TimeSpan? Duration(AVFormatContext* format)
        {
            for (int i = 0; i < format->nb_streams; i++)
            {
                AVStream* st = format->streams[i];
                if (st->codecpar->codec_type != AVMediaType.AVMEDIA_TYPE_VIDEO || (st->disposition & AV_DISPOSITION_ATTACHED_PIC) != 0) continue;
                if (st->duration > 0) return TimeSpan.FromSeconds(st->duration * av_q2d(st->time_base));
                if (format->duration > 0) return TimeSpan.FromSeconds(format->duration / (double)AV_TIME_BASE);
            }
            return null;
        }
    }
}
