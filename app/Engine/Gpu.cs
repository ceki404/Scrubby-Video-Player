using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FramePlayer.Engine;

/// The D3D11 devices. Drawing and decoding use separate devices, so a draw never queues behind
/// decodes. Each device's immediate context belongs to one thread: Render's to the render thread,
/// Decode's to the decoder thread (and, while a new file is being opened next to the old one, briefly to
/// the opening thread too, which the devices' multithread protection covers). With oneDevice (kept for comparison measurements) both are the same.
sealed partial class Gpu : IDisposable
{
    public readonly ID3D11Device Render, Decode;
    public readonly string AdapterName;
    public readonly string PriorityInfo;
    readonly IDXGIAdapter3 _adapter;

    public bool TwoDevices => Decode != Render;

    public Gpu(bool oneDevice)
    {
        Render = CreateDevice();
        Decode = oneDevice ? Render : CreateDevice();
        using var dxgi = Render.QueryInterface<IDXGIDevice1>();
        // One for each buffer of the window. With fewer, Present waits for the screen to take the frame before, up to 10 ms
        // when the card runs slowly to save power, and playback then leaves frames out. A newer frame still replaces one
        // that is waiting (Renderer.Present): measured from Present to the screen, steps take as long as with 1.
        dxgi.MaximumFrameLatency = 3;
        PriorityInfo = !TwoDevices ? "one device"
            : dxgi.SetGPUThreadPriority(7).Success ? "two devices, render priority +7" : "two devices, render priority refused by Windows";
        using IDXGIAdapter adapter = dxgi.GetAdapter();
        AdapterName = adapter.Description.Description;
        _adapter = adapter.QueryInterface<IDXGIAdapter3>();
    }

    static ID3D11Device CreateDevice()
    {
        D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware,
            DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out ID3D11Device? device).CheckError();
        // Needed by FFmpeg, and in one-device mode by the two threads sharing the context.
        using var threads = device!.QueryInterface<ID3D11Multithread>();
        threads.SetMultithreadProtected(true);
        return device;
    }

    /// Graphics memory this process is using, in bytes.
    public ulong MemoryUsed => _adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).CurrentUsage;

    public void Dispose()
    {
        _adapter.Dispose();
        if (TwoDevices) Decode.Dispose();
        Render.Dispose();
    }
}

/// A point-in-the-queue marker owned by one device, which the CPU or the other device can wait for.
/// CPU waiting is on an OS event and does not touch a context: polling a D3D11 query instead holds the
/// context lock for milliseconds at a time and was measured to stall drawing.
/// Mark and Wait are called by the owner's thread only, GpuWait by the other device's thread only.
sealed class GpuFence : IDisposable
{
    readonly ID3D11DeviceContext4 _context;
    readonly ID3D11Fence _fence;
    readonly ID3D11DeviceContext4? _otherContext;
    readonly ID3D11Fence? _otherFence;
    readonly AutoResetEvent _event = new(false);
    ulong _last;

    public GpuFence(ID3D11Device owner, ID3D11Device other)
    {
        using var device = owner.QueryInterface<ID3D11Device5>();
        _context = owner.ImmediateContext.QueryInterface<ID3D11DeviceContext4>();
        if (owner == other) { _fence = device.CreateFence<ID3D11Fence>(0, FenceFlags.None); return; } // one queue is always in order

        _fence = device.CreateFence<ID3D11Fence>(0, FenceFlags.Shared);
        IntPtr handle = _fence.CreateSharedHandle(null, null!);
        using var otherDevice = other.QueryInterface<ID3D11Device5>();
        _otherFence = otherDevice.OpenSharedFence<ID3D11Fence>(handle);
        _otherContext = other.ImmediateContext.QueryInterface<ID3D11DeviceContext4>();
        Native.CloseHandle(handle);
    }

    /// Mark the current end of the owner's GPU queue.
    public ulong Mark()
    {
        _context.Signal(_fence, ++_last);
        _context.Flush();
        return _last;
    }

    /// Block the calling thread until the GPU has passed the mark.
    public void Wait(ulong mark)
    {
        if (_fence.CompletedValue >= mark) return;
        _fence.SetEventOnCompletion(mark, _event.SafeWaitHandle.DangerousGetHandle());
        _event.WaitOne();
    }

    /// Make the other device's GPU queue (not the CPU) wait until the owner has passed the mark.
    public void GpuWait(ulong mark)
    {
        if (_otherFence != null && _otherFence.CompletedValue < mark) _otherContext!.Wait(_otherFence, mark);
    }

    public void Dispose()
    {
        _otherFence?.Dispose();
        _otherContext?.Dispose();
        _fence.Dispose();
        _context.Dispose();
        _event.Dispose();
    }
}
