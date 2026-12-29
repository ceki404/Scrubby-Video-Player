using FFmpeg.AutoGen;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static FFmpeg.AutoGen.ffmpeg;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using ID3D11DeviceContext = Vortice.Direct3D11.ID3D11DeviceContext;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// The pictures of one file by frame number, in memory as NV12 or P010. Opens the file itself, with the
/// same index and the same decoder the player uses, so frame N here is the picture the player shows as
/// frame N. Has a graphics device of its own: nothing here waits for the player or makes it wait.
/// Used by one thread at a time.
sealed unsafe class ClipFrames : IDisposable
{
    const int MaxRetries = 3; // keyframes to go back when a frame does not decode cleanly, as in FrameCache

    static readonly AVFrameSideDataType[] HdrData =
    [
        AVFrameSideDataType.AV_FRAME_DATA_MASTERING_DISPLAY_METADATA,
        AVFrameSideDataType.AV_FRAME_DATA_CONTENT_LIGHT_LEVEL,
        AVFrameSideDataType.AV_FRAME_DATA_AMBIENT_VIEWING_ENVIRONMENT,
    ];

    public readonly VideoIndex Index;
    readonly ID3D11Device _device;
    Decoder _decoder;
    ID3D11Texture2D? _staging, _upload;
    int _retry, _damaged = -1, _reopened;
    bool _hopeless;

    public bool Hardware => _decoder.Hardware;
    public AVPixelFormat PixelFormat => Index.TenBit ? AVPixelFormat.AV_PIX_FMT_P010LE : AVPixelFormat.AV_PIX_FMT_NV12;
    /// Size of the pictures Read gives. HEVC with colour at half resolution cannot hold an odd width or height,
    /// so for such files (rare: screen recordings, some Motion JPEG) the last column or row is there twice.
    public int Width => (Index.Width + 1) & ~1;
    public int Height => (Index.Height + 1) & ~1;

    public ClipFrames(string path, bool forceSoftware = false)
    {
        Index = new VideoIndex(path);
        D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware, DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out ID3D11Device? device).CheckError();
        _device = device!;
        try
        {
            using (var threads = _device.QueryInterface<ID3D11Multithread>()) threads.SetMultithreadProtected(true); // FFmpeg needs it
            using (var dxgi = _device.QueryInterface<IDXGIDevice>()) dxgi.SetGPUThreadPriority(-7); // the player's drawing and decoding go first
            _decoder = Decoder.Open(Index, _device, forceSoftware); // also settles which frame is number 0, as in the player
        }
        catch { _device.Dispose(); throw; }
    }

    /// A picture Read can fill.
    public AVFrame* NewPicture()
    {
        AVFrame* picture = av_frame_alloc();
        picture->format = (int)PixelFormat;
        picture->width = Width;
        picture->height = Height;
        PlayerException.Check(av_frame_get_buffer(picture, 0), "making room for a picture");
        return picture;
    }

    /// Decode this frame into the picture, with the brightness figures (HDR) the file gives for it. Reading
    /// frames in rising order carries on without seeking.
    public void Read(int frame, AVFrame* picture)
    {
        while (true)
        {
            try { Decode(frame); break; }
            // The graphics card can refuse a picture for a moment (seen while several programs fought over its
            // memory). Start the decoder afresh once; if it happens again, decode this file without the card.
            catch (PlayerException) when (!_hopeless && _reopened < 2)
            {
                _reopened++;
                _decoder.Dispose();
                _staging?.Dispose();
                _upload?.Dispose();
                (_staging, _upload, _retry) = (null, null, 0);
                _decoder = Decoder.Open(Index, _device, forceSoftware: _reopened == 2);
            }
        }

        PlayerException.Check(av_frame_make_writable(picture), "making room for a picture"); // an encoder may still hold the last one
        foreach (AVFrameSideDataType kind in HdrData)
        {
            av_frame_remove_side_data(picture, kind);
            AVFrameSideData* data = av_frame_get_side_data(_decoder.Picture, kind);
            if (data != null) av_frame_new_side_data_from_buf(picture, kind, av_buffer_ref(data->buf));
        }
        CopyOut(picture);
    }

    /// Make the decoder's current picture this frame.
    void Decode(int frame)
    {
        // The same rules as FrameCache: carry on if the decoder is already inside this frame's keyframe group.
        bool carryOn = _decoder.Next >= 0 && _decoder.Next <= frame
            && (_retry > 0 || Index.Keys[Index.KeyIndexFor(frame)].Frame <= _decoder.Next);
        if (!carryOn) { _retry = 0; _decoder.Seek(Index.KeyIndexFor(frame)); }
        while (true)
        {
            int n = _decoder.Read();
            if (n >= 0 && n < frame) { _decoder.ReleaseFrame(); continue; }
            if (Usable(n, frame)) break;
            _decoder.ReleaseFrame();
            int key = Index.KeyIndexFor(frame) - ++_retry;
            if (key < 0 || _retry > MaxRetries)
            {
                _hopeless = true;
                throw new PlayerException($"Frame {frame} ({Index.Label(frame)}) cannot be decoded; the file is damaged there.");
            }
            _decoder.Seek(key);
        }
        _retry = 0;
    }

    /// As FrameCache.Usable: a picture flagged as damaged is taken only if starting earlier does not cure it.
    bool Usable(int frame, int want)
    {
        if (frame != want) return false;
        if (!_decoder.Damaged) return true;
        bool accept = _retry >= MaxRetries || Index.KeyIndexFor(want) <= _retry || _damaged == want - 1;
        if (accept) _damaged = want;
        return accept;
    }

    /// Decoder -> a texture the CPU can read -> the picture's own memory.
    void CopyOut(AVFrame* picture)
    {
        ID3D11DeviceContext context = _device.ImmediateContext;
        if (_staging == null)
        {
            Format format = _decoder.TextureFormat;
            if (format == Format.NV12 == Index.TenBit)
                throw new PlayerException($"The decoder gives {format} pictures for a {(Index.TenBit ? "10" : "8")}-bit file; this file cannot be saved as a clip.");
            _staging = _device.CreateTexture2D(new Texture2DDescription(format, (uint)Width, (uint)Height, 1, 1,
                BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            // The software decoder writes its picture the way the player's cache takes it, which a staging texture does not accept.
            if (!_decoder.Hardware) _upload = _device.CreateTexture2D(new Texture2DDescription(format, _staging.Description.Width, _staging.Description.Height, 1, 1, BindFlags.ShaderResource));
        }
        _decoder.CopyTo(context, _upload ?? _staging);
        if (_upload != null) context.CopyResource(_staging, _upload);
        MappedSubresource map = context.Map(_staging, 0, MapMode.Read); // waits until the graphics card has done the copy
        try
        {
            int sample = Index.TenBit ? 2 : 1, lumaBytes = Index.Width * sample, chromaBytes = Width * sample;
            byte* luma = (byte*)map.DataPointer, chroma = luma + (long)map.RowPitch * Height;
            for (int y = 0; y < Height; y++)
            {
                byte* to = picture->data[0] + (long)y * picture->linesize[0];
                Buffer.MemoryCopy(luma + (long)Math.Min(y, Index.Height - 1) * map.RowPitch, to, lumaBytes, lumaBytes);
                if (Width > Index.Width) Buffer.MemoryCopy(to + lumaBytes - sample, to + lumaBytes, sample, sample);
            }
            for (int y = 0; y < Height / 2; y++)
                Buffer.MemoryCopy(chroma + (long)y * map.RowPitch, picture->data[1] + (long)y * picture->linesize[1], chromaBytes, chromaBytes);
        }
        finally { context.Unmap(_staging, 0); }
    }

    public void Dispose()
    {
        _upload?.Dispose();
        _staging?.Dispose();
        _decoder.Dispose();
        _device.ImmediateContext.Flush();
        _device.Dispose();
    }
}
