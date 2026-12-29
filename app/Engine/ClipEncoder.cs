using FFmpeg.AutoGen;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static FFmpeg.AutoGen.ffmpeg;

namespace FramePlayer.Engine;

/// What an encoder has to know about the pictures it will get.
readonly record struct ClipPicture(int Width, int Height, bool TenBit, AVRational TimeBase, double Fps,
    AVColorPrimaries Primaries, AVColorTransferCharacteristic Transfer, AVColorSpace Matrix, bool FullRange,
    AVChromaLocation ChromaLocation, AVRational Shape)
{
    public AVPixelFormat Format => TenBit ? AVPixelFormat.AV_PIX_FMT_P010LE : AVPixelFormat.AV_PIX_FMT_NV12;

    /// An everyday picture, for asking whether this PC can encode at all.
    public static readonly ClipPicture Ordinary = new(1280, 720, false, new AVRational { num = 1, den = 30 }, 30,
        AVColorPrimaries.AVCOL_PRI_BT709, AVColorTransferCharacteristic.AVCOL_TRC_BT709, AVColorSpace.AVCOL_SPC_BT709, false,
        AVChromaLocation.AVCHROMA_LOC_LEFT, new AVRational { num = 1, den = 1 });
}

/// One way of making HEVC video with the graphics card: FFmpeg's name for it, a name for people, whether it
/// can keep 10 bits, and its settings (FFmpeg options, name=value separated by colons).
///
/// The settings ask for the best picture the encoder can make, not for speed or a small file: its slowest,
/// most careful preset, and one fixed, low quantiser for every frame instead of a bit rate (so no frame is
/// ever starved, however busy the picture). Quantiser 18 on HEVC's scale of 0 to 51, measured with NVIDIA's
/// encoder on the owner's 4K 120 fps HDR iPhone clip: every frame within 48 dB (luma PSNR) of the original,
/// which no eye can tell apart, at 1.8 times the original's size. 15 gives 50 dB at 2.6 times, 21 gives
/// 47 dB at 1.3 times, 24 gives 45 dB at 0.95 times the size.
/// No B-frames: every encoder then gives frames back in the order they went in, and files start at time 0.
sealed unsafe class ClipEncoder(string codec, string name, bool tenBit, string options)
{
    const int Quantiser = 18;

    /// Tried from the top; the first that really encodes a picture is used. To support another, add a line.
    public static readonly ClipEncoder[] All =
    [
        // NVIDIA's encoder reached through Direct3D, like everything else the app does with the card. Left to
        // itself FFmpeg reaches it through NVIDIA's CUDA driver, and that driver was seen to crash the whole
        // program once when the card's memory was full. That route stays as the second try, for PCs where
        // Windows' first graphics card is not the NVIDIA one.
        new("hevc_nvenc", "NVIDIA", true, $"preset=p7:tune=hq:rc=constqp:qp={Quantiser}") { Direct3D = true },
        new("hevc_nvenc", "NVIDIA", true, $"preset=p7:tune=hq:rc=constqp:qp={Quantiser}"),
        new("hevc_amf", "AMD", true, $"usage=transcoding:quality=quality:rc=cqp:qp_i={Quantiser}:qp_p={Quantiser}"),
        new("hevc_qsv", "Intel", true, $"preset=veryslow:flags=+qscale:global_quality={Quantiser * FF_QP2LAMBDA}"),
        // Windows' own route to whatever encoder the graphics driver registers. 8-bit only in FFmpeg. Its quality
        // scale ends at 100, which with NVIDIA's driver came out like quantiser 17.
        new("hevc_mf", "Windows (graphics card)", false, "hw_encoding=1:rate_control=quality:quality=100"),
        new("hevc_mf", "Windows", false, "rate_control=quality:quality=100"),
    ];

    /// Tests: other settings for one encoder, "codec=options".
    internal static string? OptionsOverride;

    public readonly string Codec = codec, Name = name;
    public readonly bool TenBit = tenBit;
    /// Give the encoder a Direct3D device of its own to work on (low priority: the player's work goes first).
    public bool Direct3D { get; init; }

    public override string ToString() => $"{Name} ({Codec}{(Direct3D ? " through Direct3D" : "")})";

    /// The first encoder that works for these pictures, or null and why not. only: tests, limits the choice
    /// to one FFmpeg name ("none": to none at all, "!name": to all but that one, "name@own": not through Direct3D).
    public static ClipEncoder? Pick(in ClipPicture picture, string? only, out string problem)
    {
        problem = "";
        ClipEncoder[] choice = [.. All.Where(e => only == null || (only.StartsWith('!') ? e.Codec != only[1..] : e.Codec == only || e.Codec + (e.Direct3D ? "" : "@own") == only))];
        foreach (ClipEncoder encoder in choice)
            if ((encoder.TenBit || !picture.TenBit) && encoder.Works(picture)) return encoder;

        ClipPicture eightBit = picture with { TenBit = false };
        problem = picture.TenBit && choice.Any(e => e.Works(eightBit))
            ? "This PC's video encoder cannot make 10-bit (HDR) video, so this clip cannot be saved."
            : "No video encoder could be started on this PC's graphics card (tried NVIDIA, AMD, Intel and Windows' own), so clips cannot be saved. Updating the graphics driver may help.";
        return null;
    }

    /// Null if the encoder is not there or refuses these pictures.
    public AVCodecContext* Open(in ClipPicture picture)
    {
        AVCodec* found = avcodec_find_encoder_by_name(Codec);
        if (found == null) return null;
        AVCodecContext* c = avcodec_alloc_context3(found);
        c->width = picture.Width;
        c->height = picture.Height;
        c->pix_fmt = picture.Format;
        c->time_base = picture.TimeBase; // the file's own, so every frame keeps its exact time
        c->framerate = av_d2q(picture.Fps, 1_000_000);
        c->gop_size = Math.Max(1, (int)Math.Round(picture.Fps)); // a keyframe a second: stepping backward stays quick
        c->max_b_frames = 0;
        c->color_primaries = picture.Primaries;
        c->color_trc = picture.Transfer;
        c->colorspace = picture.Matrix;
        c->color_range = picture.FullRange ? AVColorRange.AVCOL_RANGE_JPEG : AVColorRange.AVCOL_RANGE_MPEG;
        c->chroma_sample_location = picture.ChromaLocation;
        c->sample_aspect_ratio = picture.Shape;
        c->flags |= AV_CODEC_FLAG_GLOBAL_HEADER; // mp4 keeps the stream's headers in the file header

        if (Direct3D)
        {
            try
            {
                D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware, DeviceCreationFlags.None,
                    [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out Vortice.Direct3D11.ID3D11Device? device).CheckError();
                using (device)
                {
                    using (var threads = device!.QueryInterface<ID3D11Multithread>()) threads.SetMultithreadProtected(true);
                    using (var dxgi = device.QueryInterface<IDXGIDevice>()) dxgi.SetGPUThreadPriority(-7);
                    c->hw_device_ctx = Decoder.WrapDevice(device); // keeps the device alive; freed with the encoder
                }
            }
            catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or PlayerException) { avcodec_free_context(&c); return null; }
        }

        string settings = OptionsOverride is { } other && other.StartsWith(Codec + "=") ? other[(Codec.Length + 1)..] : options;
        AVDictionary* dictionary = null;
        av_dict_parse_string(&dictionary, settings, "=", ":", 0);
        int r = avcodec_open2(c, found, &dictionary);
        av_dict_free(&dictionary);
        if (r < 0) avcodec_free_context(&c);
        return c;
    }

    /// Opening is not proof: some encoders open and then refuse the first picture. So encode one.
    public bool Works(in ClipPicture picture)
    {
        AVCodecContext* c = Open(picture);
        if (c == null) return false;
        AVFrame* frame = av_frame_alloc();
        AVPacket* packet = av_packet_alloc();
        try
        {
            frame->format = (int)picture.Format;
            frame->width = picture.Width;
            frame->height = picture.Height;
            if (av_frame_get_buffer(frame, 0) < 0) return false;
            for (int plane = 0; plane < 2; plane++)
                new Span<byte>(frame->data[(uint)plane], frame->linesize[(uint)plane] * (plane == 0 ? picture.Height : (picture.Height + 1) / 2)).Fill(0x80);
            if (avcodec_send_frame(c, frame) < 0 || avcodec_send_frame(c, null) < 0) return false;
            int packets = 0, r;
            while ((r = avcodec_receive_packet(c, packet)) >= 0) { packets++; av_packet_unref(packet); }
            return r == AVERROR_EOF && packets > 0;
        }
        finally
        {
            av_packet_free(&packet);
            av_frame_free(&frame);
            avcodec_free_context(&c);
        }
    }
}
