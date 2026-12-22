// The speakers' volume and mute, straight from Windows (Core Audio), with a callback
// whenever they change from anywhere: keyboard keys, the Windows flyout, an app.
// Follows the default output when it changes (headphones plugged in, Bluetooth).
using System;
using System.Runtime.InteropServices;

namespace Pcc.App.Island;

public sealed class VolumeWatcher : IDisposable
{
    public event Action<float, bool, bool>? Changed;   // volume 0..1, muted, changed by us

    static readonly Guid Ours = Guid.NewGuid();
    readonly IMMDeviceEnumerator _enumerator;
    readonly Callback _callback;
    readonly DeviceCallback _deviceCallback;
    IAudioEndpointVolume? _endpoint;

    readonly int _flow;   // 0 = speakers (render), 1 = microphone (capture)

    public VolumeWatcher(int flow = 0)
    {
        _flow = flow;
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
        _callback = new Callback(this);
        _deviceCallback = new DeviceCallback(this);
        _enumerator.RegisterEndpointNotificationCallback(_deviceCallback);
        Attach();
    }

    void Attach()
    {
        try
        {
            if (_endpoint != null) { try { _endpoint.UnregisterControlChangeNotify(_callback); } catch { } Marshal.ReleaseComObject(_endpoint); _endpoint = null; }
            _enumerator.GetDefaultAudioEndpoint(_flow, _flow == 0 ? 1 /* multimedia */ : 0 /* console */, out var device);
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var o);
            _endpoint = (IAudioEndpointVolume)o;
            _endpoint.RegisterControlChangeNotify(_callback);
        }
        catch { _endpoint = null; }   // no speakers at all
    }

    public float Volume { get { if (_endpoint == null) return 0; _endpoint.GetMasterVolumeLevelScalar(out var v); return v; } }
    public bool Muted { get { if (_endpoint == null) return false; _endpoint.GetMute(out var m); return m; } }
    public void SetVolume(float v) { var g = Ours; _endpoint?.SetMasterVolumeLevelScalar(Math.Clamp(v, 0, 1), ref g); }
    public void SetMuted(bool m) { var g = Ours; _endpoint?.SetMute(m, ref g); }

    public void Dispose()
    {
        try { _enumerator.UnregisterEndpointNotificationCallback(_deviceCallback); } catch { }
        try { _endpoint?.UnregisterControlChangeNotify(_callback); } catch { }
    }

    [ComVisible(true)]
    sealed class Callback : IAudioEndpointVolumeCallback
    {
        readonly VolumeWatcher _w;
        public Callback(VolumeWatcher w) { _w = w; }
        public int OnNotify(IntPtr p)
        {
            // AUDIO_VOLUME_NOTIFICATION_DATA: GUID context (16 bytes), BOOL muted, float master volume
            var ctx = Marshal.PtrToStructure<Guid>(p);
            bool muted = Marshal.ReadInt32(p, 16) != 0;
            float vol = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 20));
            _w.Changed?.Invoke(vol, muted, ctx == Ours);
            return 0;
        }
    }

    [ComVisible(true)]
    sealed class DeviceCallback : IMMNotificationClient
    {
        readonly VolumeWatcher _w;
        public DeviceCallback(VolumeWatcher w) { _w = w; }
        public int OnDeviceStateChanged(string id, uint state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == _w._flow && role == (_w._flow == 0 ? 1 : 0)) System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(_w.Attach));
            return 0;
        }
        public int OnPropertyValueChanged(string id, PROPERTYKEY key) => 0;
    }

    [StructLayout(LayoutKind.Sequential)] public struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        void RegisterEndpointNotificationCallback(IMMNotificationClient client);
        void UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notifyData);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IAudioEndpointVolumeCallback cb);
        void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback cb);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float db, ref Guid ctx);
        void SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        void SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        void GetChannelVolumeLevel(uint ch, out float db);
        void GetChannelVolumeLevelScalar(uint ch, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
