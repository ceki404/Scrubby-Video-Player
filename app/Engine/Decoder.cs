using FFmpeg.AutoGen;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using static FFmpeg.AutoGen.ffmpeg;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using ID3D11DeviceContext = Vortice.Direct3D11.ID3D11DeviceContext;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// Decodes one file: on the GPU (D3D11VA) if it is given a device, else on the CPU. Either way
/// CopyTo delivers the current picture as an NV12 or P010 texture. Used by one thread at a time.
sealed unsafe class Decoder : IDisposable
{
    const int MaxSeekTries = 6;
    const int HwDeviceContextMethod = 1; // AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX, missing from the bindings

    readonly VideoIndex _index;
    readonly AVCodecContext_get_format _getFormat = PickD3D11; // field keeps the callback alive for native code
    readonly int _stream;
    AVFormatContext* _format;
    AVCodecContext* _codec;
    AVPacket* _packet;
    AVFrame* _frame;
    AVFrame* _converted; // software: the picture as NV12/P010
    SwsContext* _scaler;
    int _ordinal;        // ordinal of the next packet that will be read
    bool _draining;
    ID3D11Texture2D? _scratch;

    public readonly bool Hardware;

    /// Lowest frame number the decoder can still deliver by carrying on, or -1 if it must seek.
    public int Next { get; private set; } = -1;
    public bool Damaged => (_frame->flags & AV_FRAME_FLAG_CORRUPT) != 0 || _frame->decode_error_flags != 0;
    /// The current picture as the decoder made it: for reading what the file says about it (clip saving).
    internal AVFrame* Picture => _frame;

    /// Open for playing: hardware if the GPU can really decode this file (proved by decoding the first
    /// picture), else software. Also settles which frame is number 0.
    public static Decoder Open(VideoIndex index, ID3D11Device device, bool forceSoftware)
    {
        if (!forceSoftware && HardwareCodec(index) != null)
        {
            Decoder? hardware = null;
            try
            {
                hardware = new Decoder(index, device);
                if (hardware.Start()) return hardware;
            }
            catch (PlayerException) { } // whatever went wrong, software is the answer
            hardware?.Dispose();
        }
        var software = new Decoder(index, null);
        try
        {
            if (software.Start()) return software;
            throw new PlayerException($"No picture could be decoded from {index.Path} ({index.CodecName})");
        }
        catch { software.Dispose(); throw; }
    }

    bool Start()
    {
        Seek(0);
        int first = Read();
        if (first < 0) return false;
        _index.TrimStart(first);
        Next = -1; // the first picture has been used up
        ReleaseFrame();
        return true;
    }

    public Decoder(VideoIndex index, ID3D11Device? device)
    {
        _index = index;
        Hardware = device != null;
        try
        {
            _format = VideoIndex.OpenInput(index.Path, out _stream);
            AVCodecParameters* par = _format->streams[_stream]->codecpar;
            AVCodec* codec = Hardware ? HardwareCodec(index) : avcodec_find_decoder(par->codec_id);
            if (codec == null) throw new PlayerException($"No decoder for {index.CodecName}: {index.Path}");

            _codec = avcodec_alloc_context3(codec);
            PlayerException.Check(avcodec_parameters_to_context(_codec, par), "codec parameters");
            _codec->pkt_timebase = _format->streams[_stream]->time_base;
            _codec->flags |= AV_CODEC_FLAG_COPY_OPAQUE; // each picture carries the ordinal of its packet
            if (Hardware)
            {
                _codec->thread_count = 1; // the GPU does the work; frame threads would only add delay
                _codec->hw_device_ctx = WrapDevice(device!); // ownership moves to the codec context
                _codec->get_format = _getFormat;
            }
            else _codec->thread_count = 0; // one per CPU core
            PlayerException.Check(avcodec_open2(_codec, codec, null), "opening the decoder");
            _packet = av_packet_alloc();
            _frame = av_frame_alloc();
        }
        catch { Dispose(); throw; }
    }

    internal static AVBufferRef* WrapDevice(ID3D11Device device)
    {
        AVBufferRef* hw = av_hwdevice_ctx_alloc(AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA);
        var d3d = (AVD3D11VADeviceContext*)((AVHWDeviceContext*)hw->data)->hwctx;
        device.AddRef(); // FFmpeg releases this reference when the hw context is freed
        d3d->device = (FFmpeg.AutoGen.ID3D11Device*)device.NativePointer;
        int r = av_hwdevice_ctx_init(hw);
        if (r < 0) av_buffer_unref(&hw);
        PlayerException.Check(r, "D3D11VA device setup");
        return hw;
    }

    /// A decoder for this codec that can use D3D11VA. Not always the default one (AV1 defaults to a software library).
    static AVCodec* HardwareCodec(VideoIndex index)
    {
        void* position = null;
        AVCodec* codec;
        while ((codec = av_codec_iterate(&position)) != null)
        {
            if (av_codec_is_decoder(codec) == 0 || avcodec_get_name(codec->id) != index.CodecName) continue;
            AVCodecHWConfig* config;
            for (int i = 0; (config = avcodec_get_hw_config(codec, i)) != null; i++)
                if (config->pix_fmt == AVPixelFormat.AV_PIX_FMT_D3D11
                    && (config->methods & HwDeviceContextMethod) != 0) return codec;
        }
        return null;
    }

    static AVPixelFormat PickD3D11(AVCodecContext* _, AVPixelFormat* offered)
    {
        for (; *offered != AVPixelFormat.AV_PIX_FMT_NONE; offered++)
            if (*offered == AVPixelFormat.AV_PIX_FMT_D3D11) return *offered;
        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    /// Position on a keyframe: the next packet sent to the decoder is exactly that keyframe.
    public void Seek(int keyIndex)
    {
        VideoIndex.Key key = _index.Keys[keyIndex];
        ReleaseFrame();
        avcodec_flush_buffers(_codec);
        _draining = false;
        // Some containers land after the wanted keyframe; then ask for ever earlier ones.
        for (int attempt = 0; ; attempt++)
        {
            int from = attempt == 0 ? keyIndex : Math.Max(0, keyIndex - (1 << attempt));
            long target = attempt < MaxSeekTries - 1 ? _index.Keys[from].Dts : long.MinValue;
            int r = target == long.MinValue
                ? avformat_seek_file(_format, _stream, long.MinValue, _format->streams[_stream]->start_time, long.MaxValue, 0)
                : av_seek_frame(_format, _stream, target, AVSEEK_FLAG_BACKWARD);
            if (r >= 0 && ReadUpTo(key)) break;
            if (attempt == MaxSeekTries - 1) throw new PlayerException($"Cannot seek to the keyframe at frame {key.Frame} in {_index.Path}");
        }
        Send();
        Next = key.Frame;
    }

    /// Read packets until the given keyframe is the current packet. False if it is not coming any more.
    bool ReadUpTo(VideoIndex.Key key)
    {
        while (true)
        {
            av_packet_unref(_packet);
            if (av_read_frame(_format, _packet) < 0) return false;
            if (!VideoIndex.IsVideo(_packet, _stream) || (_packet->flags & AV_PKT_FLAG_KEY) == 0) continue;
            long time = _packet->pts != AV_NOPTS_VALUE ? _packet->pts : _packet->dts;
            if (time == key.Time) { _ordinal = key.Ordinal; return true; }
            if (time > key.Time) return false;
        }
    }

    /// Send the current packet to the decoder, labelled with its ordinal.
    void Send()
    {
        if (!_index.Matches(_ordinal, _packet->pts))
            throw new PlayerException($"This file does not read back the same way after seeking (packet {_ordinal}), so its frames cannot be numbered exactly: {_index.Path}");
        _packet->opaque = (void*)(nint)(++_ordinal); // ordinal + 1, so that 0 means "no label"
        int r = avcodec_send_packet(_codec, _packet);
        av_packet_unref(_packet);
        CheckDecode(r);
    }

    /// Decode the next frame in display order. Returns its number, or -1 at the end of the file.
    public int Read()
    {
        while (true)
        {
            int ordinal = ReadOrdinal();
            if (ordinal < 0) { Next = -1; return -1; }
            int n = _index.NumberOf(ordinal, _frame->pts);
            if (n < 0) continue; // decoded, but trimmed off the start by the index
            Next = Math.Max(Next, n + 1);
            return n;
        }
    }

    /// Decode the next picture. Returns the ordinal of the packet that holds its data, or -1 at the end of
    /// the file. (AV1 and VP9 can show a picture again in a later packet; that keeps the first ordinal but
    /// has the right pts, which is why numbers come from the pts whenever possible.)
    public int ReadOrdinal()
    {
        while (true)
        {
            av_frame_unref(_frame);
            int r = avcodec_receive_frame(_codec, _frame);
            if (r == 0)
            {
                if (Hardware && _frame->format != (int)AVPixelFormat.AV_PIX_FMT_D3D11) throw NoHardware();
                int ordinal = (int)(nint)_frame->opaque - 1;
                if (ordinal < 0) throw new PlayerException($"The {_index.CodecName} decoder does not say which packet a picture came from, so frames cannot be numbered exactly.");
                return ordinal;
            }
            if (r == AVERROR_EOF) return -1;
            if (r != AVERROR(EAGAIN)) { CheckDecode(r); continue; }
            if (_draining) throw new PlayerException("The decoder stalled at the end of the file.");

            do av_packet_unref(_packet);
            while ((r = av_read_frame(_format, _packet)) >= 0 && !VideoIndex.IsVideo(_packet, _stream));
            if (r >= 0) { Send(); continue; }
            if (r != AVERROR_EOF) PlayerException.Check(r, "reading the file");
            _draining = true;
            CheckDecode(avcodec_send_packet(_codec, null));
        }
    }

    void CheckDecode(int r)
    {
        if (r >= 0) return;
        if (Hardware && _codec->pix_fmt != AVPixelFormat.AV_PIX_FMT_D3D11) throw NoHardware();
        if (r == AVERROR_INVALIDDATA) return; // a damaged packet: its picture will be missing, which the cache notices
        PlayerException.Check(r, "decoding");
    }

    PlayerException NoHardware() => new($"The GPU cannot decode this file ({_index.CodecName}, {_index.PixelFormat}, {_index.Width}x{_index.Height}).");

    // ---- delivering the current picture ----

    // Borrowed pointer: FFmpeg owns the texture, so this wrapper is never disposed.
    ID3D11Texture2D Surface => new((IntPtr)_frame->data[0]);

    public Format TextureFormat => Hardware ? Surface.Description.Format : _index.TenBit ? Format.P010 : Format.NV12;

    /// Copy the current picture into a texture of TextureFormat and hand its surface back to the decoder.
    public void CopyTo(ID3D11DeviceContext context, ID3D11Texture2D target)
    {
        if (Hardware)
        {
            int x = (int)_frame->crop_left, y = (int)_frame->crop_top;
            Texture2DDescription d = target.Description;
            context.CopySubresourceRegion(target, 0, 0, 0, 0, Surface, (uint)_frame->data[1],
                new Box(x, y, 0, x + (int)d.Width, y + (int)d.Height, 1));
        }
        else
        {
            AVFrame* picture = Convert(target.Description);
            context.UpdateSubresource(target, 0, null, (IntPtr)picture->data[0], (uint)picture->linesize[0], 0);
        }
        ReleaseFrame(); // safe: the GPU runs the copy before any later decode into that surface
    }

    /// Skip the current picture. On the GPU a tiny copy ties it into the queue, so that the cache's
    /// throttle also counts skipped pictures.
    public void Discard(ID3D11Device device)
    {
        if (Hardware)
        {
            ID3D11Texture2D source = Surface;
            _scratch ??= device.CreateTexture2D(new Texture2DDescription(source.Description.Format, 16, 16, 1, 1, BindFlags.ShaderResource));
            device.ImmediateContext.CopySubresourceRegion(_scratch, 0, 0, 0, 0, source, (uint)_frame->data[1], new Box(0, 0, 0, 16, 16, 1));
        }
        ReleaseFrame();
    }

    public void ReleaseFrame() => av_frame_unref(_frame);

    /// Software picture -> NV12 or P010, both planes in one block of memory as UpdateSubresource wants it.
    AVFrame* Convert(Texture2DDescription target)
    {
        if (_converted == null)
        {
            _converted = av_frame_alloc();
            _converted->format = (int)(_index.TenBit ? AVPixelFormat.AV_PIX_FMT_P010LE : AVPixelFormat.AV_PIX_FMT_NV12);
            _converted->width = _index.Width;
            _converted->height = _index.Height;
            int pitch = (int)target.Width * (_index.TenBit ? 2 : 1), rows = (int)target.Height;
            _converted->buf[0] = av_buffer_allocz((ulong)(pitch * rows * 3 / 2 + 64));
            _converted->data[0] = _converted->buf[0]->data;
            _converted->data[1] = _converted->data[0] + pitch * rows;
            _converted->linesize[0] = _converted->linesize[1] = pitch;
            _scaler = sws_alloc_context();
            _scaler->flags = (uint)(SwsFlags.SWS_BICUBIC | SwsFlags.SWS_ACCURATE_RND | SwsFlags.SWS_BITEXACT);
            _scaler->threads = 0;
        }
        // Only the sample layout changes: same matrix and range in and out (except from RGB).
        _frame->colorspace = _index.Matrix == AVColorSpace.AVCOL_SPC_UNSPECIFIED || IsRgb(_frame->format) ? _frame->colorspace : _index.Matrix;
        if (!IsRgb(_frame->format)) _frame->color_range = _index.FullRange ? AVColorRange.AVCOL_RANGE_JPEG : AVColorRange.AVCOL_RANGE_MPEG;
        _converted->colorspace = IsRgb(_frame->format) ? _index.Matrix : _frame->colorspace;
        _converted->color_range = _index.FullRange ? AVColorRange.AVCOL_RANGE_JPEG : AVColorRange.AVCOL_RANGE_MPEG;
        _converted->color_primaries = _frame->color_primaries;
        _converted->color_trc = _frame->color_trc;
        _converted->chroma_location = _frame->chroma_location;
        PlayerException.Check(sws_scale_frame(_scaler, _converted, _frame), "converting a picture");
        return _converted;
    }

    static bool IsRgb(int format) =>
        (av_pix_fmt_desc_get((AVPixelFormat)format)->flags & (ulong)(AV_PIX_FMT_FLAG_RGB | AV_PIX_FMT_FLAG_PAL)) != 0;

    public void Dispose()
    {
        _scratch?.Dispose();
        fixed (SwsContext** s = &_scaler) sws_free_context(s);
        fixed (AVFrame** f = &_converted) av_frame_free(f);
        fixed (AVFrame** f = &_frame) av_frame_free(f);
        fixed (AVPacket** p = &_packet) av_packet_free(p);
        fixed (AVCodecContext** c = &_codec) avcodec_free_context(c);
        fixed (AVFormatContext** f = &_format) avformat_close_input(f);
    }
}
