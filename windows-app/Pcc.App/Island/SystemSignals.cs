// Little things Windows does that the island pops up about: Caps Lock / Num Lock, something
// copied, the microphone muted or live, screen brightness, a Bluetooth device connecting, and
// (as a steady dot, not a pop-up) which apps are using the microphone or camera right now.
// Battery and charger come from LookFeatures' power moments; volume from VolumeWatcher.
// Nothing here reads what was copied: only that something was.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Pcc.App.Island;

/// <summary>A pop-up: an icon (Segoe Fluent Icons), a line, and optionally a bar (0..1).</summary>
public sealed record Pop(string Kind, string Glyph, string Text, double? Value = null, string Side = "");

public sealed class SystemSignals : IDisposable
{
    public event Action<Pop>? Popped;
    /// <summary>Anything new on the clipboard (including PCC's own copies).</summary>
    public event Action? ClipboardChanged;
    /// <summary>Apps using the microphone / camera now (names), whenever that changes.</summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<string>>? InUse;

    readonly Dispatcher _ui;
    readonly DispatcherTimer _keys, _privacy;
    bool _caps, _num;
    HwndSource? _clip;
    VolumeWatcher? _mic;
    bool? _micMuted;
    ManagementEventWatcher? _bright;
    DeviceWatcher? _bt;
    bool _btReady;
    readonly Pcc.Core.Log _log;
    readonly Dictionary<string, (string Name, bool On)> _btSeen = new();
    DateTime _ignoreClipUntil;
    string _inUseKey = "";

    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    const int WM_CLIPBOARDUPDATE = 0x031D;

    public SystemSignals(Dispatcher ui, Pcc.Core.Log log)
    {
        _ui = ui;
        _log = log;
        // Caps / Num Lock: checked 10 times a second (cheap), so it works however the key was pressed.
        _caps = (GetKeyState(0x14) & 1) != 0; _num = (GetKeyState(0x90) & 1) != 0;
        _keys = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _keys.Tick += (_, _) =>
        {
            bool caps = (GetKeyState(0x14) & 1) != 0, num = (GetKeyState(0x90) & 1) != 0;
            if (caps != _caps) { _caps = caps; Pop(new Pop("caps", caps ? "" : "", caps ? "Caps Lock on" : "Caps Lock off")); }
            if (num != _num) { _num = num; Pop(new Pop("num", "", num ? "Num Lock on" : "Num Lock off")); }
        };
        _keys.Start();

        // Copied: Windows tells a listening window whenever the clipboard changes.
        try
        {
            _clip = new HwndSource(new HwndSourceParameters("PCC clipboard") { ParentWindow = new IntPtr(-3) /* message-only */, Width = 0, Height = 0 });
            _clip.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == WM_CLIPBOARDUPDATE) { ClipboardChanged?.Invoke(); if (DateTime.Now > _ignoreClipUntil) Pop(new Pop("copied", "", "Copied")); }
                return IntPtr.Zero;
            });
            AddClipboardFormatListener(_clip.Handle);
            _ignoreClipUntil = DateTime.Now.AddSeconds(2);
        }
        catch (Exception ex) { log.Warn("island", "no clipboard listener: " + ex.Message); }

        // The microphone: muted or live.
        try
        {
            _mic = new VolumeWatcher(1);
            _micMuted = _mic.Muted;
            _mic.Changed += (_, muted, _) => _ui.BeginInvoke(new Action(() =>
            {
                if (muted == _micMuted) return;
                _micMuted = muted;
                Pop(new Pop("mic", muted ? "" : "", muted ? "Mic muted" : "Mic on"));
            }));
        }
        catch (Exception ex) { log.Warn("island", "no microphone: " + ex.Message); }

        // Brightness (laptop screens): WMI says when it changes.
        try
        {
            _bright = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            _bright.EventArrived += (_, e) =>
            {
                var b = Convert.ToDouble(e.NewEvent["Brightness"]) / 100.0;
                _ui.BeginInvoke(new Action(() => Pop(new Pop("brightness", "", "Brightness", b, ((int)Math.Round(b * 100)).ToString()))));
            };
            _bright.Start();
        }
        catch { _bright = null; }   // a desktop monitor: Windows can't change its brightness anyway

        // Bluetooth: a device connecting (headphones, a mouse...), with its battery if it says.
        try
        {
            // Paired Bluetooth devices (classic and Low Energy), watching each one's "connected" flag.
            const string Connected_ = "System.Devices.Aep.IsConnected";
            _bt = DeviceInformation.CreateWatcher(
                "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\") AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True",
                new[] { Connected_, "System.ItemNameDisplay" }, DeviceInformationKind.AssociationEndpoint);
            _bt.Added += (w, d) =>
            {
                bool on = d.Properties.TryGetValue(Connected_, out var c) && c is true;
                lock (_btSeen) _btSeen[d.Id] = (d.Name, on);
            };
            _bt.Updated += (w, u) =>
            {
                if (!u.Properties.TryGetValue(Connected_, out var c) || c is not bool on) return;
                (string Name, bool On) was;
                lock (_btSeen)
                {
                    if (!_btSeen.TryGetValue(u.Id, out was)) was = ("", !on);
                    _btSeen[u.Id] = (was.Name, on);
                }
                if (!_btReady || was.On == on) return;
                _log.Info("island", $"Bluetooth {(on ? "connected" : "disconnected")}: {was.Name}");
                if (on) _ = Connected(u.Id, was.Name);
                else Pop(new Pop("bluetooth", "", string.IsNullOrWhiteSpace(was.Name) ? "Bluetooth device disconnected" : was.Name + " disconnected"));
            };
            _bt.EnumerationCompleted += (_, _) => _btReady = true;
            _bt.Start();
        }
        catch (Exception ex) { log.Warn("island", "no Bluetooth watcher: " + ex.Message); }

        // Microphone / camera in use (Windows' own record of it, the same one the taskbar's mic icon uses).
        _privacy = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _privacy.Tick += (_, _) => CheckInUse();
        _privacy.Start();
    }

    void Pop(Pop p) => _ui.BeginInvoke(new Action(() => Popped?.Invoke(p)));

    /// <summary>PCC itself copied something (so it doesn't announce its own copies).</summary>
    public void IgnoreNextCopy() => _ignoreClipUntil = DateTime.Now.AddMilliseconds(500);

    async System.Threading.Tasks.Task Connected(string id, string name)
    {
        string side = "";
        try
        {
            // Battery: the device's container carries DEVPKEY_Bluetooth_Battery on Windows 11.
            var dev = await BluetoothDevice.FromIdAsync(id);
            const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
            if (dev != null)
            {
                var parts = await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{{{dev.DeviceInformation.Properties["System.Devices.ContainerId"] ?? Guid.Empty}}}\"", new[] { BatteryKey }, DeviceInformationKind.Device);
                var level = parts.Select(p => p.Properties.TryGetValue(BatteryKey, out var v) ? v : null).FirstOrDefault(v => v != null);
                if (level is byte b) side = b + "%";
            }
        }
        catch { }
        Pop(new Pop("bluetooth", "", string.IsNullOrWhiteSpace(name) ? "Bluetooth device connected" : name + " connected", null, side));
    }

    void CheckInUse()
    {
        var mic = InUseBy("microphone");
        var cam = InUseBy("webcam");
        string key = string.Join("|", mic) + "#" + string.Join("|", cam);
        if (key == _inUseKey) return;
        _inUseKey = key;
        InUse?.Invoke(mic, cam);
    }

    /// <summary>Apps Windows says are using the device right now (started and not yet stopped).</summary>
    public static List<string> InUseBy(string capability)
    {
        var list = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            if (root == null) return list;
            void Look(RegistryKey parent, bool packaged)
            {
                foreach (var name in parent.GetSubKeyNames())
                {
                    if (name == "NonPackaged") continue;
                    using var k = parent.OpenSubKey(name);
                    if (k == null) continue;
                    if (k.GetValue("LastUsedTimeStop") is long stop && stop == 0 && k.GetValue("LastUsedTimeStart") is long start && start > 0)
                        list.Add(Friendly(name, packaged));
                }
            }
            Look(root, true);
            using var np = root.OpenSubKey("NonPackaged");
            if (np != null) Look(np, false);
        }
        catch { }
        return list.Distinct().ToList();
    }

    // "C:#Program Files#Zoom#bin#Zoom.exe" → "Zoom"; "Microsoft.WindowsCamera_8wekyb3d8bbwe" → "WindowsCamera"
    static string Friendly(string name, bool packaged)
    {
        if (!packaged) return System.IO.Path.GetFileNameWithoutExtension(name.Replace('#', '\\'));
        string n = name.Split('_')[0];
        int dot = n.LastIndexOf('.');
        return dot >= 0 ? n[(dot + 1)..] : n;
    }

    public void Dispose()
    {
        _keys.Stop(); _privacy.Stop();
        try { if (_clip != null) { RemoveClipboardFormatListener(_clip.Handle); _clip.Dispose(); } } catch { }
        _mic?.Dispose();
        try { _bright?.Stop(); _bright?.Dispose(); } catch { }
        try { _bt?.Stop(); } catch { }
    }
}
