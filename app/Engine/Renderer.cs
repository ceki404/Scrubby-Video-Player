using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using ID3D11Device = Vortice.Direct3D11.ID3D11Device;
using ID3D11DeviceContext = Vortice.Direct3D11.ID3D11DeviceContext;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// A picture in ordinary memory: 8-bit B, G, R, unused; rows of Width * 4 bytes, top row first.
public sealed record PictureData(int Width, int Height, byte[] Bgrx);

/// A frame drawn for saving, still in GPU memory: R, G, B, unused with 8 or 16 bits each.
sealed record SavedImage(ID3D11Texture2D Texture, int Width, int Height, int Bits);

/// Draws a cached frame to the window (HDR scRGB or 8-bit SDR), into an 8-bit SDR picture, or into a
/// picture to be saved. Everything here runs on the render thread.
sealed partial class Renderer : IDisposable
{
    enum Output { SdrPassThrough, SdrToHdr, HdrToHdr, HdrToSdr, HdrToPq, HdrAsSdrOnHdr }

    [StructLayout(LayoutKind.Sequential)]
    struct Constants
    {
        public float YScale, YOffset, CScale, COffset;
        public float Kr, Kb, SdrNits, HlgGamma;
        public float ChromaX, ChromaY; public int Rotation, Mode;
        public int IsPq, Is2020; public float ContentPeak, DisplayPeak;
        public float X, Y, W, H;
        public float UsedU, UsedV, LastU, LastV;
    }

    const string Shader = """
        struct Constants
        {
            float yScale, yOffset, cScale, cOffset;
            float kr, kb, sdrNits, hlgGamma;
            float2 chromaShift; int rotation, mode;
            int isPq, is2020; float contentPeak, displayPeak;
            float2 origin, size;   // where the picture lies in the target, in pixels
            float2 used, last;     // part of the texture that holds the picture, centre of its last pixel
        };
        // Not a constant buffer: NVIDIA's driver compiles a second shader for values that stay the same for a few
        // draws, which rounds differently, and then one frame saved twice is not always the same to the last bit.
        StructuredBuffer<Constants> constants : register(t2);
        static Constants k;
        Texture2D<float> lumaTex : register(t0);
        Texture2D<float2> chromaTex : register(t1);
        SamplerState linearClamp : register(s0);

        // One triangle over the whole target; the pixel shader works out where in the picture it is.
        // (At 3200 % the picture's own corners would lie outside what the GPU accepts as a viewport.)
        float4 VS(uint id : SV_VertexID) : SV_Position
        {
            return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
        }

        static const float3 Y2020 = float3(0.2627, 0.6780, 0.0593);
        static const float3x3 To709 = float3x3(
             1.660491, -0.587641, -0.072850,
            -0.124550,  1.132900, -0.008349,
            -0.018151, -0.100579,  1.118730);

        // SMPTE ST 2084
        static const float m1 = 0.1593017578125, m2 = 78.84375, c1 = 0.8359375, c2 = 18.8515625, c3 = 18.6875;
        float3 PqToNits(float3 e)
        {
            float3 p = pow(saturate(e), 1 / m2);
            return 10000 * pow(max(p - c1, 0) / (c2 - c3 * p), 1 / m1);
        }
        float3 NitsToPq(float3 n)
        {
            float3 p = pow(max(n, 0) / 10000, m1);
            return pow((c1 + c2 * p) / (1 + c3 * p), m2);
        }

        static const float hlgTop = 1.0947489; // the highest signal limited-range video can hold: code 1023 of 10 bits

        // BT.2100 HLG: inverse OETF, then the OOTF of a display with this peak and system gamma.
        // top = highest signal let through; 1 is the display's peak.
        float3 HlgToNits(float3 e, float top)
        {
            e = clamp(e, 0, top);
            float3 scene = e <= 0.5 ? e * e / 3 : (exp((e - 0.55991073) / 0.17883277) + 0.28466892) / 12;
            return k.displayPeak * pow(max(dot(scene, Y2020), 1e-9), k.hlgGamma - 1) * scene;
        }

        // BT.2390 EETF: brightness up to 'from' is rolled off so that it ends at 'to'
        float RollOff(float nits, float from, float to)
        {
            float peak = NitsToPq(from).x;
            float e = saturate(NitsToPq(nits).x / peak), top = NitsToPq(to).x / peak;
            float knee = 1.5 * top - 0.5;
            if (e > knee)
            {
                float t = (e - knee) / (1 - knee), t2 = t * t, t3 = t2 * t;
                e = (2 * t3 - 3 * t2 + 1) * knee + (t3 - 2 * t2 + t) * (1 - knee) + (-2 * t3 + 3 * t2) * top;
            }
            return PqToNits(e * peak).x;
        }

        // Oklab: L = lightness; a, b = hue (their direction) and colourfulness (their length)
        float3 ToOklab(float3 c)
        {
            float3 lms = pow(max(mul(float3x3(0.4122214708, 0.5363325363, 0.0514459929,
                                              0.2119034982, 0.6806995451, 0.1073969566,
                                              0.0883024619, 0.2817188376, 0.6299787005), c), 0), 1 / 3.0);
            return mul(float3x3(0.2104542553,  0.7936177850, -0.0040720468,
                                1.9779984951, -2.4285922050,  0.4505937099,
                                0.0259040371,  0.7827717662, -0.8086757660), lms);
        }
        float3 FromOklab(float3 lab)
        {
            float3 lms = mul(float3x3(1,  0.3963377774,  0.2158037573,
                                      1, -0.1055613458, -0.0638541728,
                                      1, -0.0894841775, -1.2914855480), lab);
            return mul(float3x3( 4.0767416621, -3.3077115913,  0.2309699292,
                                -1.2684380046,  2.6097574011, -0.3413193965,
                                -0.0041960863, -0.7034186147,  1.7076147010), lms * lms * lms);
        }
        bool Displayable(float3 c) { return all(c >= 0) && all(c <= 1); }

        // Bring a colour that sRGB cannot show inside it: lightness and hue stay, colourfulness shrinks.
        // Colours below 80 % of the most colourful sRGB can do at that lightness and hue are not touched;
        // above that everything is squeezed into the last 20 %, so that no detail is cut off.
        float3 FitGamut(float3 c)
        {
            const float free = 0.8;
            float3 lab = ToOklab(c);
            if (dot(lab.yz, lab.yz) < 1e-8) return c; // grey
            if (Displayable(c) && Displayable(FromOklab(float3(lab.x, lab.yz / free)))) return c;
            float inside = 0, outside = 1 / free;
            for (int i = 0; i < 14; i++)
            {
                float middle = (inside + outside) / 2;
                if (Displayable(FromOklab(float3(lab.x, lab.yz * middle)))) inside = middle; else outside = middle;
            }
            float r = 1 / max(inside, 1e-4); // how colourful it is; 1 = the most sRGB can do
            float fitted = free + (1 - free) * (1 - exp((free - r) / (1 - free)));
            return FromOklab(float3(lab.x, lab.yz * fitted / r));
        }

        float3 SrgbEncode(float3 x)
        {
            x = saturate(x);
            return x <= 0.0031308 ? 12.92 * x : 1.055 * pow(x, 1 / 2.4) - 0.055;
        }

        float4 PS(float4 pos : SV_Position) : SV_Target
        {
            k = constants[0];
            float2 p = (pos.xy - k.origin) / k.size;
            if (any(p < 0) || any(p >= 1)) return float4(0, 0, 0, 1);
            float2 uv = k.rotation == 90 ? float2(p.y, 1 - p.x)
                      : k.rotation == 180 ? 1 - p
                      : k.rotation == 270 ? float2(1 - p.y, p.x) : p;
            uv = min(uv * k.used, k.last);

            float y = lumaTex.SampleLevel(linearClamp, uv, 0) * k.yScale + k.yOffset;
            float2 c = chromaTex.SampleLevel(linearClamp, uv + k.chromaShift, 0) * k.cScale + k.cOffset;
            float3 rgb;
            rgb.r = y + 2 * (1 - k.kr) * c.y;
            rgb.b = y + 2 * (1 - k.kb) * c.x;
            rgb.g = (y - k.kr * rgb.r - k.kb * rgb.b) / (1 - k.kr - k.kb);

            if (k.mode == 0) return float4(saturate(rgb), 1);
            if (k.mode == 1)
            {
                float3 lin = pow(saturate(rgb), 2.2) * k.sdrNits;
                if (k.is2020) lin = mul(To709, lin);
                return float4(lin / 80, 1);
            }

            if (k.mode == 4 && k.isPq) return float4(saturate(rgb), 1); // is PQ already

            // Video may use code values above 100 %, and iPhones do in highlights. The HDR screen cannot show them.
            float3 nits = k.isPq ? PqToNits(rgb) : HlgToNits(rgb, k.mode == 2 ? 1 : hlgTop);
            if (k.mode == 4) return float4(NitsToPq(nits), 1);
            if (k.mode == 2)
            {
                if (k.isPq && k.contentPeak > k.displayPeak)
                {
                    // On the strongest channel, so that no channel can end above the display's peak.
                    float strongest = max(max(nits.r, nits.g), max(nits.b, 1e-6));
                    nits *= RollOff(strongest, k.contentPeak, k.displayPeak) / strongest;
                }
                if (k.is2020) nits = mul(To709, nits);
                return float4(nits / 80, 1);
            }

            // To standard colours. 203 nits (BT.2408 reference white) is the scale: dark and middle tones keep
            // their brightness relative to it, highlights are rolled off so that the brightest possible content
            // ends exactly at white. All three channels shrink by the same factor, which keeps the hue. The factor
            // comes from a mix of luminance and the strongest channel (the same thing for greys): luminance alone
            // leaves bright colours far outside sRGB, the strongest channel alone makes them dark and flat.
            float strong = max(lerp(dot(nits, Y2020), max(max(nits.r, nits.g), nits.b), 0.75), 1e-6);
            nits *= RollOff(strong, k.contentPeak, 203) / strong;
            if (k.is2020) nits = mul(To709, nits);
            float3 sdr = SrgbEncode(FitGamut(nits / 203));
            // Mode 5: that same picture on an HDR screen, as bright as an SDR video is shown there (mode 1).
            return float4(k.mode == 5 ? pow(sdr, 2.2) * k.sdrNits / 80 : sdr, 1);
        }
        """;

    // Brightness of the shader's hlgTop on a 1000-nit display.
    const float HlgTopNits = 1866.4f;

    readonly Gpu _gpu;
    readonly ID3D11Device _device;
    readonly ID3D11DeviceContext _context;
    readonly ID3D11VertexShader _vs;
    readonly ID3D11PixelShader _ps;
    readonly ID3D11SamplerState _sampler;
    readonly ID3D11Buffer _constants;
    readonly ID3D11ShaderResourceView _constantsView;
    IDXGISwapChain3? _swapChain;
    ID3D11RenderTargetView? _target;
    int _width, _height;
    DisplayState _display = new("no display", false, 1000, 203);
    bool _forceSdr;
    CachedTexture? _drawn;      // the frame in the window
    readonly List<ID3D11Texture2D> _spares = []; // left over from the last saves, for the next ones

    /// The frame that was in the window before the present one.
    public CachedTexture? DrawnBefore { get; private set; }

    /// Marks the end of each draw, so that the decoder does not overwrite a picture still being read.
    public readonly GpuFence Draws;
    public volatile bool Hdr;
    /// Off: an HDR video is shown in standard colours on an HDR screen too, converted as a saved standard picture is.
    public volatile bool ViewInHdr = true;
    public string OutputInfo { get; private set; } = "none";

    public Renderer(Gpu gpu)
    {
        _gpu = gpu;
        _device = gpu.Render;
        _context = _device.ImmediateContext;
        _vs = _device.CreateVertexShader(Compiler.Compile(Shader, "VS", "video.hlsl", "vs_5_0").Span);
        _ps = _device.CreatePixelShader(Compiler.Compile(Shader, "PS", "video.hlsl", "ps_5_0").Span);
        _sampler = _device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));
        _constants = _device.CreateBuffer((uint)Marshal.SizeOf<Constants>(), BindFlags.ShaderResource,
            miscFlags: ResourceOptionFlags.BufferStructured, structureByteStride: (uint)Marshal.SizeOf<Constants>());
        _constantsView = _device.CreateShaderResourceView(_constants);
        Draws = new GpuFence(_device, gpu.Decode);
        CreateOverlay();
    }

    public void AttachWindow(IntPtr hwnd, int width, int height, DisplayState display, bool forceSdr)
    {
        _forceSdr = forceSdr;
        using var dxgi = _device.QueryInterface<IDXGIDevice1>();
        using IDXGIAdapter adapter = dxgi.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        using IDXGISwapChain1 created = factory.CreateSwapChainForHwnd(_device, hwnd, new SwapChainDescription1(
            (uint)Math.Max(1, width), (uint)Math.Max(1, height), Format.R8G8B8A8_UNorm, false, Usage.RenderTargetOutput, 3,
            Scaling.Stretch, SwapEffect.FlipDiscard, AlphaMode.Ignore));
        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll);
        _swapChain = created.QueryInterface<IDXGISwapChain3>();
        SetDisplay(display);
        Resize(width, height);
    }

    /// Adopt the state of the monitor: switches the swap chain between HDR and SDR when needed.
    public void SetDisplay(DisplayState display)
    {
        _display = display;
        Hdr = display.Hdr && !_forceSdr;
        SetBuffers();
        ColorSpaceType space = Hdr ? ColorSpaceType.RgbFullG10NoneP709 : ColorSpaceType.RgbFullG22NoneP709;
        // While Windows is switching modes the answer can lag behind; the next display change sets it again.
        if (_swapChain!.CheckColorSpaceSupport(space).HasFlag(SwapChainColorSpaceSupportFlags.Present)) _swapChain.SetColorSpace1(space);
        OutputInfo = $"{(Hdr ? "HDR" : "SDR")} swap chain {OutputFormat} / {space}; {display}";
    }

    Format OutputFormat => Hdr ? Format.R16G16B16A16_Float : Format.R8G8B8A8_UNorm;

    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0 || (width, height) == (_width, _height)) return;
        (_width, _height) = (width, height);
        SetBuffers();
    }

    void SetBuffers()
    {
        if (_swapChain == null) return;
        _target?.Dispose();
        _target = null;
        _context.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null);
        _swapChain.ResizeBuffers(0, (uint)Math.Max(1, _width), (uint)Math.Max(1, _height), OutputFormat, SwapChainFlags.None).CheckError();
        using var buffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _target = _device.CreateRenderTargetView(buffer);
    }

    /// Issue the draw for a frame (or black, if there is none) to the window's back buffer. Present is separate.
    public void Draw(FrameCache? cache, CachedTexture? frame, VideoIndex? index, Placement place)
    {
        if (frame == null || index == null) { _context.ClearRenderTargetView(_target!, new Color4(0, 0, 0, 1)); return; }
        cache!.BeforeDraw(frame);
        if (frame != _drawn) (_drawn, DrawnBefore) = (frame, _drawn);
        Output output = WindowOutput(index);
        (WindowDraws, WindowMode) = (WindowDraws + 1, (int)output);
        Draw(frame, index, _target!, _width, _height, place, output);
        frame.LastDraw = Draws.Mark();
    }

    Output WindowOutput(VideoIndex index) => index.IsHdr
        ? (!Hdr ? Output.HdrToSdr : ViewInHdr ? Output.HdrToHdr : Output.HdrAsSdrOnHdr)
        : (Hdr ? Output.SdrToHdr : Output.SdrPassThrough);

    /// Show what was drawn at the next screen refresh without waiting for it. A newer frame presented
    /// before that refresh replaces this one.
    public void Present() => _swapChain!.Present(0).CheckError();

    /// Measuring only: block until the GPU has finished everything issued so far.
    public void WaitForGpu() => Draws.Wait(Draws.Mark());

    void Draw(CachedTexture frame, VideoIndex index, ID3D11RenderTargetView target, int width, int height, Placement place, Output mode)
    {
        _context.UpdateSubresource(MakeConstants(frame, index, place, mode), _constants);
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(new Viewport(0, 0, width, height));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vs);
        _context.PSSetShader(_ps);
        _context.PSSetSampler(0, _sampler);
        _context.PSSetShaderResource(0, frame.Luma);
        _context.PSSetShaderResource(1, frame.Chroma);
        _context.PSSetShaderResource(2, _constantsView);
        _context.Draw(3, 0);
    }

    Constants MakeConstants(CachedTexture frame, VideoIndex index, Placement place, Output mode)
    {
        bool ten = frame.TenBit;
        // Texture sample (0..1) -> integer code value. P010 keeps its 10 bits at the top of 16.
        float toCode = ten ? 65535f / 64 : 255;
        float s = ten ? 4 : 1, full = ten ? 1023 : 255;
        float yRange = index.FullRange ? full : 219 * s, cRange = index.FullRange ? full : 224 * s;

        (float kr, float kb) = index.Matrix switch
        {
            AVColorSpace.AVCOL_SPC_BT2020_NCL => (0.2627f, 0.0593f),
            AVColorSpace.AVCOL_SPC_BT470BG or AVColorSpace.AVCOL_SPC_SMPTE170M => (0.299f, 0.114f),
            AVColorSpace.AVCOL_SPC_UNSPECIFIED when index.Height < 720 => (0.299f, 0.114f),
            _ => (0.2126f, 0.0722f),
        };
        // Where chroma samples sit relative to luma, as a texture-coordinate shift. Unspecified means left.
        bool center = index.ChromaLocation is AVChromaLocation.AVCHROMA_LOC_CENTER or AVChromaLocation.AVCHROMA_LOC_TOP or AVChromaLocation.AVCHROMA_LOC_BOTTOM;
        float down = index.ChromaLocation switch
        {
            AVChromaLocation.AVCHROMA_LOC_TOPLEFT or AVChromaLocation.AVCHROMA_LOC_TOP => 0.5f,
            AVChromaLocation.AVCHROMA_LOC_BOTTOMLEFT or AVChromaLocation.AVCHROMA_LOC_BOTTOM => -0.5f,
            _ => 0,
        };
        // Conversion to SDR is defined for a 1000-nit rendering, so it does not depend on the monitor.
        float peak = mode == Output.HdrToHdr ? _display.PeakNits : 1000;
        return new Constants
        {
            YScale = toCode / yRange, YOffset = index.FullRange ? 0 : -16 * s / yRange,
            CScale = toCode / cRange, COffset = -128 * s / cRange,
            Kr = kr, Kb = kb, SdrNits = _display.SdrWhiteNits, HlgGamma = HlgGamma(peak),
            ChromaX = center ? 0 : 0.5f / frame.Width, ChromaY = down / frame.Height,
            Rotation = (index.RotationCw + place.Rotation) % 360, Mode = (int)mode,
            IsPq = index.IsPq ? 1 : 0,
            Is2020 = index.Primaries == AVColorPrimaries.AVCOL_PRI_BT2020 ? 1 : 0,
            ContentPeak = index.IsPq ? index.ContentPeakNits : HlgTopNits, DisplayPeak = peak,
            X = (float)place.X, Y = (float)place.Y, W = (float)place.W, H = (float)place.H,
            UsedU = (float)index.Width / frame.Width, UsedV = (float)index.Height / frame.Height,
            LastU = (index.Width - 0.5f) / frame.Width, LastV = (index.Height - 0.5f) / frame.Height,
        };
    }

    /// BT.2100 system gamma for a display's peak brightness; the second form is its extension for
    /// displays outside 400..2000 nits.
    static float HlgGamma(float peak) => peak is >= 400 and <= 2000
        ? 1.2f + 0.42f * MathF.Log10(peak / 1000)
        : 1.2f * MathF.Pow(1.111f, MathF.Log2(peak / 1000));

    /// Render through the SDR path into ordinary memory.
    public PictureData Capture(FrameCache cache, CachedTexture frame, VideoIndex index, int width, int height, Placement place, SubtitlePicture? subtitle = null)
    {
        using ID3D11Texture2D image = _device.CreateTexture2D(new Texture2DDescription(
            Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
        using ID3D11Texture2D readable = _device.CreateTexture2D(new Texture2DDescription(
            Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        using ID3D11RenderTargetView target = _device.CreateRenderTargetView(image);
        cache.BeforeDraw(frame);
        Draw(frame, index, target, width, height, place, index.IsHdr ? Output.HdrToSdr : Output.SdrPassThrough);
        if (subtitle != null) DrawOverlay(subtitle, width, height, false);
        frame.LastDraw = Draws.Mark();
        _context.CopyResource(readable, image);

        var pixels = new byte[width * height * 4];
        MappedSubresource map = _context.Map(readable, 0, MapMode.Read);
        for (int y = 0; y < height; y++) Marshal.Copy(map.DataPointer + y * (nint)map.RowPitch, pixels, y * width * 4, width * 4);
        _context.Unmap(readable, 0);
        return new PictureData(width, height, pixels);
    }

    /// Draw the whole frame at full size for a PNG. 16 bits: rendered at that precision. hdr: PQ with absolute
    /// brightness, in the file's own primaries (HDR files only).
    public SavedImage DrawForSaving(FrameCache cache, CachedTexture frame, VideoIndex index, int rotation, int bits, bool hdr)
    {
        bool turned = (index.RotationCw + rotation) % 180 != 0;
        (int width, int height) = turned ? (index.Height, index.Width) : (index.Width, index.Height);
        var wanted = new Texture2DDescription(bits == 8 ? Format.R8G8B8A8_UNorm : Format.R16G16B16A16_UNorm,
            (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget);
        int spare = _spares.FindIndex(t => t.Description.Equals(wanted));
        ID3D11Texture2D image = spare >= 0 ? _spares[spare] : _device.CreateTexture2D(wanted);
        if (spare >= 0) _spares.RemoveAt(spare);
        using ID3D11RenderTargetView target = _device.CreateRenderTargetView(image);
        cache.BeforeDraw(frame);
        Draw(frame, index, target, width, height, new Placement(0, 0, width, height, rotation),
            !index.IsHdr ? Output.SdrPassThrough : hdr ? Output.HdrToPq : Output.HdrToSdr);
        frame.LastDraw = Draws.Mark();
        return new SavedImage(image, width, height, bits);
    }

    /// The picture has been read; its memory can serve the next save.
    public void Recycle(SavedImage image)
    {
        _spares.Add(image.Texture);
        if (_spares.Count <= 2) return; // two: a standard and an HDR picture of the same frame
        _spares[0].Dispose();
        _spares.RemoveAt(0);
    }

    /// Let go of the last drawn frame's texture, so that closing a file really frees its memory.
    public void ReleaseFrame()
    {
        (_drawn, DrawnBefore) = (null, null);
        foreach (ID3D11Texture2D spare in _spares) spare.Dispose();
        _spares.Clear();
        _context.ClearState();
        _context.Flush();
    }

    public void Dispose()
    {
        _target?.Dispose();
        _swapChain?.Dispose();
        _constantsView.Dispose();
        _constants.Dispose();
        _sampler.Dispose();
        DisposeOverlay();
        _ps.Dispose();
        _vs.Dispose();
        ReleaseFrame();
        Draws.Dispose();
    }
}
