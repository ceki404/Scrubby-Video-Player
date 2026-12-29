using Vortice.DXGI;

namespace FramePlayer.Engine;

/// What the monitor under the window can do right now. Hdr: Windows has HDR switched on there. CanHdr: the monitor
/// could show HDR, on or off.
sealed record DisplayState(string Name, bool Hdr, float PeakNits, float SdrWhiteNits, bool CanHdr = false)
{
    public override string ToString() =>
        $"{Name}, HDR {(Hdr ? "on" : "off")}, peak {PeakNits:F0} nits, SDR white {SdrWhiteNits:F0} nits";
}

/// Looks at the monitor under the window twice a second on its own thread and reports changes: HDR
/// switched on or off, the window moved to another monitor, the SDR brightness slider moved.
sealed class DisplayWatcher : IDisposable
{
    readonly IntPtr _hwnd;
    readonly Action<DisplayState> _changed;
    readonly Timer _timer;
    IDXGIFactory1 _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
    DisplayState _last;

    public DisplayState Initial { get; }

    public DisplayWatcher(IntPtr hwnd, Action<DisplayState> changed)
    {
        _hwnd = hwnd;
        _changed = changed;
        Initial = _last = Query();
        _timer = new Timer(_ => Poll(), null, 500, Timeout.Infinite);
    }

    void Poll()
    {
        DisplayState now = Query();
        if (now != _last) { _last = now; _changed(now); }
        try { _timer.Change(500, Timeout.Infinite); } // re-armed by hand so polls never overlap
        catch (ObjectDisposedException) { }
    }

    DisplayState Query()
    {
        if (!_factory.IsCurrent) // display settings changed since this factory was made
        {
            _factory.Dispose();
            _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        }
        IntPtr monitor = Native.MonitorFromWindow(_hwnd, 2 /* nearest */);
        for (uint a = 0; _factory.EnumAdapters1(a, out IDXGIAdapter1? adapter).Success; a++)
            using (adapter)
                for (uint i = 0; adapter!.EnumOutputs(i, out IDXGIOutput? output).Success; i++)
                    using (output)
                    using (var output6 = output!.QueryInterfaceOrNull<IDXGIOutput6>())
                    {
                        if (output6 == null || output6.Description1 is var d && d.Monitor != monitor) continue;
                        bool hdr = d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020;
                        float peak = d.MaxLuminance is >= 100 and <= 10000 ? d.MaxLuminance : 1000; // some monitors report nonsense
                        return new DisplayState(d.DeviceName, hdr, peak, Native.SdrWhiteNits(d.DeviceName) ?? 203, hdr || Native.CanHdr(d.DeviceName));
                    }
        return new DisplayState("unknown display", false, 1000, 203);
    }

    public void Dispose()
    {
        using var done = new ManualResetEvent(false);
        if (_timer.Dispose(done)) done.WaitOne(); // let a running poll finish
        _factory.Dispose();
    }
}
