using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;

namespace FramePlayer.Engine;

/// What the window was given: R, G, B per pixel, top row first. Hdr: linear scRGB (1 = 80 nits, BT.709 primaries),
/// else the 8-bit values as 0..1.
sealed record WindowPicture(int Width, int Height, bool Hdr, float SdrWhiteNits, float[] Rgb);

sealed partial class Renderer
{
    /// Tests: how often a frame has been drawn into the window, and the conversion used the last time
    /// (5 = an HDR video as standard colours on an HDR screen).
    public volatile int WindowDraws, WindowMode;

    /// Tests: read back what the last Draw put into the window's back buffer. Call between Draw and Present.
    public WindowPicture ReadWindow()
    {
        using var buffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
        Texture2DDescription d = buffer.Description;
        (d.BindFlags, d.Usage, d.CPUAccessFlags) = (BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
        using ID3D11Texture2D readable = _device.CreateTexture2D(d);
        _context.CopyResource(readable, buffer);
        int width = (int)d.Width, height = (int)d.Height;
        bool half = d.Format == Format.R16G16B16A16_Float;
        var rgb = new float[width * height * 3];
        MappedSubresource map = _context.Map(readable, 0, MapMode.Read);
        var row = new byte[width * (half ? 8 : 4)];
        for (int y = 0; y < height; y++)
        {
            Marshal.Copy(map.DataPointer + y * (nint)map.RowPitch, row, 0, row.Length);
            ReadOnlySpan<Half> halves = MemoryMarshal.Cast<byte, Half>(row);
            for (int x = 0; x < width; x++)
                for (int c = 0; c < 3; c++)
                    rgb[(y * width + x) * 3 + c] = half ? (float)halves[x * 4 + c] : row[x * 4 + c] / 255f;
        }
        _context.Unmap(readable, 0);
        return new WindowPicture(width, height, half, _display.SdrWhiteNits, rgb);
    }
}
