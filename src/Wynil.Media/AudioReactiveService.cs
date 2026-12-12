using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Wynil.Core.Logging;
using Wynil.Core.Rendering;

namespace Wynil.Media;

public sealed class AudioReactiveService : IDisposable
{
    private const int PublishIntervalMilliseconds = 33;
    private readonly object _gate = new();
    private readonly DeviceNotifications _notifications;
    private MMDeviceEnumerator? _devices;
    private WasapiLoopbackCapture? _capture;
    private SpectrumAnalyzer? _analyzer;
    private long _lastPublishedAt;
    private bool _wanted;
    private bool _disposed;

    public AudioReactiveService() => _notifications = new DeviceNotifications(OnDefaultDeviceChanged);

    public event EventHandler<AudioFrame>? FrameAvailable;
    public bool IsRunning { get { lock (_gate) return _capture is not null; } }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _wanted = true;
            if (_devices is null)
            {
                _devices = new MMDeviceEnumerator();
                _ = _devices.RegisterEndpointNotificationCallback(_notifications);
            }
            if (_capture is null) StartCapture();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _wanted = false;
            StopCapture();
        }
    }

    private void StartCapture()
    {
        var capture = new WasapiLoopbackCapture();
        try
        {
            if (capture.WaveFormat is not { Encoding: WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible, BitsPerSample: 32 })
                throw new NotSupportedException($"Unsupported output format: {capture.WaveFormat}");
            _analyzer = new SpectrumAnalyzer(capture.WaveFormat.SampleRate, capture.WaveFormat.Channels);
            capture.DataAvailable += OnDataAvailable;
            capture.StartRecording();
            _capture = capture;
        }
        catch
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.Dispose();
            throw;
        }
    }

    private void StopCapture()
    {
        var capture = _capture;
        _capture = null;
        if (capture is null) return;
        capture.DataAvailable -= OnDataAvailable;
        // Dispose joins the capture thread, which may be raising an event that waits on our gate.
        _ = Task.Run(() =>
        {
            try { capture.StopRecording(); capture.Dispose(); }
            catch (Exception exception) { AppLog.Error("audio_reactive.stop_failed", exception); }
        });
    }

    /// <summary>Loopback capture is bound to one output; follow the user when headphones are plugged in.</summary>
    private void OnDefaultDeviceChanged() => _ = Task.Run(async () =>
    {
        await Task.Delay(400).ConfigureAwait(false);
        lock (_gate)
        {
            if (!_wanted || _disposed) return;
            StopCapture();
            try { StartCapture(); }
            catch (Exception exception) { AppLog.Error("audio_reactive.restart_failed", exception); }
        }
    });

    private void OnDataAvailable(object? sender, WaveInEventArgs args)
    {
        if (!ReferenceEquals(sender, _capture) || _analyzer is not { } analyzer || args.BytesRecorded < sizeof(float)) return;
        analyzer.Add(MemoryMarshal.Cast<byte, float>(args.Buffer.AsSpan(0, args.BytesRecorded)));
        var now = Environment.TickCount64;
        if (now - _lastPublishedAt < PublishIntervalMilliseconds) return;
        _lastPublishedAt = now;
        FrameAvailable?.Invoke(this, analyzer.Analyze());
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _wanted = false;
            StopCapture();
            if (_devices is not null)
            {
                _ = _devices.UnregisterEndpointNotificationCallback(_notifications);
                _devices.Dispose();
            }
        }
        GC.SuppressFinalize(this);
    }

    private sealed class DeviceNotifications(Action defaultChanged) : IMMNotificationClient
    {
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) defaultChanged();
        }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
