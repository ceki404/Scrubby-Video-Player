using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace FramePlayer.Engine;

/// A stream of stereo samples to the default output device (WASAPI shared mode). Windows maps the two
/// channels to whatever the device has. Used by the sound thread only; every call can throw when the
/// device goes away.
sealed class SoundOutput : IDisposable
{
    readonly MMDevice _device;
    readonly AudioClient _client;
    readonly AudioRenderClient _render;
    readonly AudioClockClient _clock;
    readonly double _clockFrequency;

    /// Signalled when the device has taken a piece from the buffer.
    public readonly AutoResetEvent Ready = new(false);
    public readonly int Rate, BufferFrames;
    public string Description => $"{_device.FriendlyName}, {Rate} Hz, buffer {BufferFrames * 1000.0 / Rate:F0} ms";

    /// Tests: pretend these are the output devices (null = there is none).
    internal static Func<MMDeviceEnumerator, MMDevice?> PickDevice = devices =>
        devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Console) ? devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console) : null;

    /// Null if there is no output device.
    public static SoundOutput? Open(MMDeviceEnumerator devices) => PickDevice(devices) is { } device ? new SoundOutput(device) : null;

    SoundOutput(MMDevice device)
    {
        _device = device;
        try
        {
            _client = device.AudioClient;
            Rate = _client.MixFormat.SampleRate;
            _client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                0 /* the smallest buffer: what is in it still sounds after a pause */, 0, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2), Guid.Empty);
            _client.SetEventHandle(Ready.SafeWaitHandle.DangerousGetHandle());
            BufferFrames = _client.BufferSize;
            _render = _client.AudioRenderClient;
            _clock = _client.AudioClockClient;
            _clockFrequency = _clock.Frequency;
        }
        catch { Dispose(); throw; }
    }

    /// Samples waiting in the buffer.
    public int Padding => _client.CurrentPadding;

    public void Write(float[] stereo, int frames)
    {
        Marshal.Copy(stereo, 0, _render.GetBuffer(frames), frames * 2);
        _render.ReleaseBuffer(frames, AudioClientBufferFlags.None);
    }

    public void Start() => _client.Start();

    /// Stop and forget what is in the buffer; the next Start begins at position 0.
    public void Stop() { _client.Stop(); _client.Reset(); }

    /// Seconds played since Start, and the Stopwatch time at which that was true.
    public double Played(out long when)
    {
        _clock.GetPosition(out ulong position, out ulong at);
        when = (long)(at * (System.Diagnostics.Stopwatch.Frequency / 1e7)); // both count the same clock, 'at' in units of 100 ns
        return position / _clockFrequency;
    }

    public void Dispose()
    {
        _client?.Dispose(); // also lets go of the render and clock interfaces
        _device.Dispose();
        Ready.Dispose();
    }
}

/// Tells when Windows gets another default output device (or none).
sealed class DefaultDeviceWatcher(Action changed) : IMMNotificationClient
{
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId) { if (flow == DataFlow.Render && role == Role.Console) changed(); }
    public void OnDeviceStateChanged(string deviceId, DeviceState state) { }
    public void OnDeviceAdded(string deviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }
}
