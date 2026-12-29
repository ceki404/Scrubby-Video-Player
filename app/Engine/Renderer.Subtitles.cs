using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// Subtitles: one blended rectangle drawn over the finished video picture. They belong to the video area,
/// not to the picture in it: zoom, pan and rotation do not move them.
sealed partial class Renderer
{
    [StructLayout(LayoutKind.Sequential)]
    struct OverlayConstants
    {
        public float X, Y, W, H;         // where the rectangle lies in the target, in pixels
        public float TargetW, TargetH;
        public float White;              // HDR output: brightness of white, in units of 80 nits; 0 = standard output
        public float Unused;
    }

    const string OverlayShader = """
        cbuffer constants : register(b0)
        {
            float4 rect;
            float2 target;
            float white, unused;
        };
        Texture2D<float4> text : register(t0);
        SamplerState linearClamp : register(s0);

        struct Corner { float4 pos : SV_Position; float2 uv : TEXCOORD; };

        Corner VS(uint id : SV_VertexID)
        {
            Corner c;
            c.uv = float2(id & 1, id >> 1);
            float2 p = (rect.xy + c.uv * rect.zw) / target;
            c.pos = float4(p.x * 2 - 1, 1 - p.y * 2, 0, 1);
            return c;
        }

        // The text is premultiplied and in standard colours. On an HDR target it gets the brightness
        // standard-colours video gets there (white = the Windows "SDR content brightness"), never more.
        float4 PS(Corner c) : SV_Target
        {
            float4 t = text.SampleLevel(linearClamp, c.uv, 0);
            if (white > 0) t.rgb = pow(saturate(t.rgb / max(t.a, 1e-4)), 2.2) * t.a * white;
            return t;
        }
        """;

    ID3D11VertexShader _overlayVs = null!;
    ID3D11PixelShader _overlayPs = null!;
    ID3D11BlendState _overlayBlend = null!;
    ID3D11Buffer _overlayConstants = null!;

    void CreateOverlay()
    {
        _overlayVs = _device.CreateVertexShader(Compiler.Compile(OverlayShader, "VS", "subtitles.hlsl", "vs_5_0").Span);
        _overlayPs = _device.CreatePixelShader(Compiler.Compile(OverlayShader, "PS", "subtitles.hlsl", "ps_5_0").Span);
        _overlayBlend = _device.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha));
        _overlayConstants = _device.CreateBuffer((uint)Marshal.SizeOf<OverlayConstants>(), BindFlags.ConstantBuffer);
    }

    void DisposeOverlay()
    {
        _overlayConstants.Dispose();
        _overlayBlend.Dispose();
        _overlayPs.Dispose();
        _overlayVs.Dispose();
    }

    /// Draw subtitles over the frame just drawn to the window's back buffer.
    public void DrawSubtitle(SubtitlePicture? picture)
    {
        if (picture != null && _target != null) DrawOverlay(picture, _width, _height, Hdr);
    }

    /// Where a subtitle picture goes in a video area: centred, the text's lower edge 5 % above the bottom.
    /// A picture laid out for another area size (the window is being resized) is scaled to suit.
    public static (double X, double Y, double W, double H) PlaceSubtitle(SubtitlePicture picture, int width, int height)
    {
        double scale = (picture.AreaW, picture.AreaH) == (width, height) ? 1
            : Math.Min(SubtitleRaster.LineHeight(height) / SubtitleRaster.LineHeight(picture.AreaH), (double)width / picture.Width);
        double w = picture.Width * scale, h = picture.Height * scale;
        double y = height - Math.Round(height * SubtitleRaster.BottomShare) - h + picture.Pad * scale;
        return (Math.Round((width - w) / 2), Math.Round(Math.Max(0, Math.Min(y, height - h))), w, h);
    }

    /// Onto the target and viewport the video was just drawn with.
    void DrawOverlay(SubtitlePicture picture, int width, int height, bool hdr)
    {
        var (x, y, w, h) = PlaceSubtitle(picture, width, height);
        _context.UpdateSubresource(new OverlayConstants
        {
            X = (float)x, Y = (float)y, W = (float)w, H = (float)h, TargetW = width, TargetH = height,
            White = hdr ? _display.SdrWhiteNits / 80 : 0,
        }, _overlayConstants);
        _context.OMSetBlendState(_overlayBlend);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        _context.VSSetShader(_overlayVs);
        _context.VSSetConstantBuffer(0, _overlayConstants);
        _context.PSSetShader(_overlayPs);
        _context.PSSetConstantBuffer(0, _overlayConstants);
        _context.PSSetSampler(0, _sampler);
        _context.PSSetShaderResource(0, picture.View);
        _context.Draw(4, 0);
        _context.OMSetBlendState(null);
    }

    /// Testing: what has been drawn into the window's back buffer and not yet presented, as R, G, B, A numbers
    /// the way the screen gets them (HDR: 1 = 80 nits, linear; standard: 0 to 1).
    public (int Width, int Height, float[] Rgba, float SdrWhite) ReadWindowRgba()
    {
        using ID3D11Texture2D buffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
        Texture2DDescription d = buffer.Description;
        using ID3D11Texture2D readable = _device.CreateTexture2D(new Texture2DDescription(
            d.Format, d.Width, d.Height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        _context.CopyResource(readable, buffer);
        int width = (int)d.Width, height = (int)d.Height;
        var values = new float[width * height * 4];
        MappedSubresource map = _context.Map(readable, 0, MapMode.Read);
        unsafe
        {
            for (int y = 0; y < height; y++)
            {
                byte* row = (byte*)map.DataPointer + y * (nint)map.RowPitch;
                for (int i = 0; i < width * 4; i++)
                    values[y * width * 4 + i] = d.Format == Format.R16G16B16A16_Float ? (float)((Half*)row)[i] : row[i] / 255f;
            }
        }
        _context.Unmap(readable, 0);
        return (width, height, values, _display.SdrWhiteNits / 80);
    }
}
