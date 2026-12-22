// Hears what the speakers are playing (Windows' "loopback" capture, through NAudio), for the
// music visualiser and the island's bars. One capture for the whole app: whoever wants sound
// calls Acquire(this) and Release(this) when done; it listens while anyone still wants it.
// Nothing is recorded or kept: the newest 2048 samples sit in a small ring for the bars,
// and blocks go out through Samples to whoever listens (the visualiser's page).
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Pcc.Core.Audio;

namespace Pcc.App.Audio;

public sealed class AudioTap : IDisposable
{
    public static AudioTap Shared { get; } = new();

    /// <summary>Where problems are written (set by whoever has a log). Called from any thread.</summary>
    public static Action<string>? Logger { get; set; }

    const int RingSize = 2048;
    const int FrameMs = 15;          // the spectrum is worked out at most this often, however often it's asked for
    const int QuietAfterMs = 200;    // no sound arriving for this long counts as silence (Windows sends nothing then)

    readonly object _lock = new();
    readonly HashSet<object> _owners = new(ReferenceEqualityComparer.Instance);
    readonly float[] _ring = new float[RingSize];
    readonly float[] _ordered = new float[RingSize];
    readonly Spectrum _spectrum = new();
    int _ringPos;
    long _lastSoundAt, _spectrumAt;
    bool _quiet = true;
    WasapiLoopbackCapture? _capture;
    MMDeviceEnumerator? _devices;
    DeviceWatcher? _watcher;
    bool _disposed;
    int _restartPending;

    /// <summary>Raw mono blocks, -1..1, at SampleRate. Raised on the capture thread: be quick.</summary>
    public event Action<float[]>? Samples;

    public int SampleRate { get; private set; } = 48000;
    public bool Listening { get { lock (_lock) return _capture != null; } }

    public void Acquire(object owner)
    {
        lock (_lock)
        {
            if (_disposed || !_owners.Add(owner) || _owners.Count > 1) return;
            Start();
        }
    }

    public void Release(object owner)
    {
        lock (_lock)
        {
            if (!_owners.Remove(owner) || _owners.Count > 0) return;
            Stop();
        }
    }

    /// <summary>n levels 0..1, low pitches first, lightly smoothed (like PCCAudio.bands).</summary>
    public float[] Bands(int n)
    {
        lock (_lock) { Refresh(); return _spectrum.Bands(n, SampleRate); }
    }

    /// <summary>Overall loudness 0..1 (like PCCAudio.level).</summary>
    public float Level()
    {
        lock (_lock) { Refresh(); return _spectrum.Level(SampleRate); }
    }

    // Works the spectrum out again if the last one is older than a frame. Called under the lock.
    void Refresh()
    {
        long now = Environment.TickCount64;
        if (_capture == null) { if (!_quiet) { _spectrum.Reset(); _quiet = true; } return; }
        if (now - _spectrumAt < FrameMs) return;
        _spectrumAt = now;
        if (now - _lastSoundAt > QuietAfterMs && !_quiet)
        {
            // Nothing playing: Windows stops sending, so the ring would hold the last moment forever.
            Array.Clear(_ring);
            _quiet = true;
        }
        int tail = RingSize - _ringPos;
        Array.Copy(_ring, _ringPos, _ordered, 0, tail);
        Array.Copy(_ring, 0, _ordered, tail, _ringPos);
        _spectrum.Update(_ordered);
    }

    // --- The capture itself ---

    void Start()
    {
        try
        {
            if (_devices == null)
            {
                _devices = new MMDeviceEnumerator();
                _watcher = new DeviceWatcher(this);
                _devices.RegisterEndpointNotificationCallback(_watcher);
            }
            var cap = new WasapiLoopbackCapture();
            SampleRate = cap.WaveFormat.SampleRate;
            cap.DataAvailable += OnData;
            cap.RecordingStopped += OnStopped;
            _capture = cap;
            _lastSoundAt = 0; _quiet = false;
            cap.StartRecording();
        }
        catch (Exception ex)
        {
            Logger?.Invoke("can't hear the speakers: " + ex.Message);
            DisposeCapture();
        }
    }

    void Stop()
    {
        DisposeCapture();
        Array.Clear(_ring);
        _spectrum.Reset();
        _quiet = true;
    }

    void DisposeCapture()
    {
        var cap = _capture;
        _capture = null;
        if (cap == null) return;
        cap.DataAvailable -= OnData;
        cap.RecordingStopped -= OnStopped;
        // Stopping waits for the capture thread; do it away from the caller (often the UI thread).
        Task.Run(() => { try { cap.StopRecording(); } catch { } try { cap.Dispose(); } catch { } });
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender != _capture || e.BytesRecorded <= 0) return;
        var mono = ToMono(((WasapiLoopbackCapture)sender).WaveFormat, e.Buffer, e.BytesRecorded);
        if (mono.Length == 0) return;
        lock (_lock)
        {
            if (sender != _capture) return;
            foreach (var s in mono) { _ring[_ringPos] = s; _ringPos = (_ringPos + 1) % RingSize; }
            _lastSoundAt = Environment.TickCount64;
            _quiet = false;
        }
        try { Samples?.Invoke(mono); } catch (Exception ex) { Logger?.Invoke("a listener failed: " + ex.Message); }
    }

    // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT: 32-bit float samples inside a WAVEFORMATEXTENSIBLE.
    static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    // The speakers' own format (usually 32-bit float stereo), averaged down to one channel.
    static float[] ToMono(WaveFormat f, byte[] buf, int bytes)
    {
        int ch = Math.Max(1, f.Channels), bits = f.BitsPerSample, frameBytes = f.BlockAlign;
        if (frameBytes <= 0) return Array.Empty<float>();
        bool isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat
            || (f is WaveFormatExtensible x && x.SubFormat == FloatSubFormat);
        int frames = bytes / frameBytes, step = bits / 8;
        var o = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            double sum = 0;
            int at = i * frameBytes;
            for (int c = 0; c < ch; c++, at += step)
            {
                sum += (isFloat, bits) switch
                {
                    (true, 32) => BitConverter.ToSingle(buf, at),
                    (false, 16) => BitConverter.ToInt16(buf, at) / 32768.0,
                    (false, 24) => ((buf[at] | (buf[at + 1] << 8) | ((sbyte)buf[at + 2] << 16))) / 8388608.0,
                    (false, 32) => BitConverter.ToInt32(buf, at) / 2147483648.0,
                    _ => 0,
                };
            }
            o[i] = (float)(sum / ch);
        }
        return o;
    }

    // The device went away or Windows stopped the capture: start again if someone still wants sound.
    void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (sender != _capture) return;
        if (e.Exception != null) Logger?.Invoke("the capture stopped: " + e.Exception.Message);
        Restart(1000);
    }

    void Restart(int delayMs)
    {
        if (Interlocked.Exchange(ref _restartPending, 1) == 1) return;
        Task.Delay(delayMs).ContinueWith(_ =>
        {
            Interlocked.Exchange(ref _restartPending, 0);
            lock (_lock)
            {
                if (_disposed || _owners.Count == 0) return;
                DisposeCapture();
                Start();
            }
        });
    }

    // New speakers or headphones became the default: follow them.
    sealed class DeviceWatcher(AudioTap tap) : IMMNotificationClient
    {
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) tap.Restart(500);
        }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _owners.Clear();
            Stop();
            try { if (_devices != null && _watcher != null) _devices.UnregisterEndpointNotificationCallback(_watcher); } catch { }
            try { _devices?.Dispose(); } catch { }
            _devices = null; _watcher = null;
        }
    }
}
