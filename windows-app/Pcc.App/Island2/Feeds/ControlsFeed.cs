// Data for the Today, Controls and Launcher tabs, read on PCC's WPF thread from the same places the
// old island reads it (IslandHost's dashboard snapshot, VolumeWatcher, SystemToggles, NightLight,
// Brightness, SystemStats, IslandLauncher, IslandReminders) and handed to the island as snapshots.
// The tabs' clicks come back here (on the WPF thread) and do what the old island's buttons did.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pcc.App.Island;
using Pcc.Core.Island;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed record ControlsSnap(float? Brightness, float Volume, bool Muted, bool? Wifi, bool? Bluetooth, bool? Night, string? Power,
    bool HasBattery, int Battery, bool OnAc, bool TimerRunning, string TimerLabel, string TimerTime, bool MusicLook,
    string Hide30, string Hide120, bool Notch);

sealed record TimerSnap(bool Running, bool Break, double Remaining, long EndsAtMs, double Total, string Label)
{
    public double RemainingAt(long nowMs) => Running ? Math.Max(0, Math.Ceiling((EndsAtMs - nowMs) / 1000.0)) : Remaining;
    public bool Paused => !Running && Total > 0 && Remaining > 0 && Remaining < Total;
    public bool Active => Running || Paused;
}
sealed record WeatherSnap(double Temp, int Code, bool Day, string Text, string City);
sealed record StatsSnap(int Cpu, int Memory, int? Battery, bool Charging, double Down, double Up);
/// <summary>One row of PCC's own Today list (update, break nudge, class, who's focusing, countdowns, workspaces).</summary>
sealed record TodayRow(string Title, string Sub, object? Click, string? Button = null, object? ButtonAct = null, bool Accent = false);
sealed record TodaySection(string Label, IReadOnlyList<TodayRow> Rows, bool Chips = false);
sealed record ReminderItem(string Text, DateTime At, string When);
sealed record TodaySnap(TimerSnap Timer, WeatherSnap? Weather, bool Clock24, IReadOnlyList<ReminderItem> Reminders,
    IReadOnlyList<TodaySection> Sections, string Quote, string QuoteAuthor);

sealed record LaunchPin(string Name, string Target, string? Icon, SKImage? Image);
sealed record CaptureItem(string Path, bool Video, DateTime When, SKImage? Thumb);
sealed record LauncherSnap(IReadOnlyList<LaunchPin> Pins, IReadOnlyList<CaptureItem> Shots, IReadOnlyList<CaptureItem> Recordings);

sealed partial class IslandFeed
{
    volatile ControlsSnap? _controls;
    volatile TodaySnap? _today;
    volatile StatsSnap? _stats;
    volatile LauncherSnap? _launcher;
    public ControlsSnap? Controls { get => _controls; set { _controls = value; Touch(); } }
    public TodaySnap? Today { get => _today; set { _today = value; Touch(); } }
    public StatsSnap? Stats { get => _stats; set { _stats = value; Touch(); } }
    public LauncherSnap? Launcher { get => _launcher; set { _launcher = value; Touch(); } }

    /// <summary>When each tab was last drawn (Environment.TickCount64), so PCC only polls what's on screen.</summary>
    public long ControlsSeen, TodaySeen, LauncherSeen, CapturesSeen;
    public static bool Recent(long seen, int ms = 1500) => Environment.TickCount64 - Interlocked.Read(ref seen) < ms;
    public void Seen(ref long field) => Interlocked.Exchange(ref field, Environment.TickCount64);

    /// <summary>A Controls / Today / Launcher command, run on the WPF thread.</summary>
    public Action<string, int>? Command;
    /// <summary>Asks the island to re-read the open tab's height (Launcher's capture view, Today's rows).</summary>
    public Action? Resize;
    public void Run(string cmd, int arg = 0) => Do(() => Command?.Invoke(cmd, arg));
    /// <summary>Sends a dashboard island action (same objects as the old island).</summary>
    public void Send(object action) => Do(() => Act?.Invoke(action));

    // Slider values, coalesced: at most one apply waiting on the WPF thread at a time.
    public Action<float>? ApplyVolume, ApplyBrightness;
    float _volWant, _brightWant;
    int _volPosted, _brightPosted;
    public void WantVolume(float v)
    {
        Volatile.Write(ref _volWant, v);
        if (Interlocked.Exchange(ref _volPosted, 1) == 0)
            OnUi(() => { Interlocked.Exchange(ref _volPosted, 0); ApplyVolume?.Invoke(Volatile.Read(ref _volWant)); });
    }
    public void WantBrightness(float v)
    {
        Volatile.Write(ref _brightWant, v);
        if (Interlocked.Exchange(ref _brightPosted, 1) == 0)
            OnUi(() => { Interlocked.Exchange(ref _brightPosted, 0); ApplyBrightness?.Invoke(Volatile.Read(ref _brightWant)); });
    }
}

sealed partial class SkiaIsland
{
    DispatcherTimer? _ctlTimer;
    bool? _wifi, _bt, _night;
    string? _power;
    float? _bright;
    DateTime _brightSetAt = DateTime.MinValue, _sysAt = DateTime.MinValue;
    bool _sysBusy, _brightBusy;
    int _brightWorking;
    float _brightNext = -1;
    long _netDown, _netUp;
    DateTime _netAt;
    double _down, _up;
    readonly Dictionary<string, SKImage?> _pinIcons = new(), _thumbs = new();
    string _capKey = "";
    List<Reminder> _reminders = new();

    [DllImport("user32.dll")] static extern bool LockWorkStation();

    partial void WireControls()
    {
        var ih = _host.IslandCtl;
        Feed.Act ??= a => _host.IslandCtl?.OnAction(a);
        Feed.OpenPcc ??= () => Feed.Act?.Invoke(new { type = "open" });
        Feed.OpenSettings ??= () => { Feed.Act?.Invoke(new { type = "open-settings", tab = "island" }); Feed.Act?.Invoke(new { type = "open" }); };
        Feed.Menu ??= () =>
        {
            var m = new Pcc.App.Taskbar.PccMenu().Header("PCC");
            if (_host.Wall?.DesktopOn == true) m.Add("Edit desktop layout", "\uE70F", () => _host.Wall?.EditDesktop()).Line();
            m.Add("Open PCC", "\uE8A7", () => Feed.OpenPcc?.Invoke(), bold: true);
            m.Add("Settings", "\uE713", () => Feed.OpenSettings?.Invoke());
            m.Show();
        };
        Feed.Command = OnCommand;
        Feed.Resize ??= () => WithScene(sc => sc.Model.Refresh());

        var vol = ih?._volume;
        if (vol != null) vol.Changed += (_, _, _) => Feed.OnUi(PushControls);
        Feed.ApplyVolume = v =>
        {
            if (vol == null) return;
            vol.SetVolume(v);
            if (vol.Muted) vol.SetMuted(false);
            PushControls();
        };
        Feed.ApplyBrightness = v =>
        {
            _brightSetAt = DateTime.Now; _bright = v; _brightNext = v;
            if (Interlocked.Exchange(ref _brightWorking, 1) == 1) return;
            Task.Run(() =>
            {
                // WMI is slow: keep applying the newest value until it stops changing.
                float done = -1;
                while (true)
                {
                    float want = Volatile.Read(ref _brightNext);
                    if (want == done) break;
                    Brightness.Set(want); done = want;
                }
                Interlocked.Exchange(ref _brightWorking, 0);
            });
            PushControls();
        };
        if (ih?.Launcher is { } l) l.Changed += () => Feed.OnUi(() => PushLauncher(true));
        if (ih?.Reminders is { } rem) rem.Changed += () => Feed.OnUi(PushToday);

        _ctlTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ctlTimer.Tick += (_, _) => Poll();
        _ctlTimer.Start();
        PushStats(); PushToday(); PushControls(); PushLauncher(true);
    }

    void Poll()
    {
        PushStats();
        PushToday();
        if (IslandFeed.Recent(Feed.ControlsSeen))
        {
            if (DateTime.Now - _sysAt > TimeSpan.FromSeconds(3)) RefreshSystem();
            PushControls();
        }
        else _sysAt = DateTime.MinValue;     // read fresh the next time the tab shows
        if (IslandFeed.Recent(Feed.LauncherSeen, 5000)) PushLauncher(false);
    }

    // ---------- Controls ----------

    async void RefreshSystem()
    {
        if (_sysBusy) return;
        _sysBusy = true; _sysAt = DateTime.Now;
        try
        {
            _wifi = await SystemToggles.RadioOn(Windows.Devices.Radios.RadioKind.WiFi);
            _bt = await SystemToggles.RadioOn(Windows.Devices.Radios.RadioKind.Bluetooth);
            _night = await NightLight.GetAsync();
            _power = SystemToggles.PowerMode();
            if (!_brightBusy)
            {
                _brightBusy = true;
                var b = await Task.Run(Brightness.Get);
                _brightBusy = false;
                if ((DateTime.Now - _brightSetAt).TotalSeconds > 2) _bright = b is double v ? (float)v : null;
            }
        }
        catch { }
        finally { _sysBusy = false; }
        PushControls();
    }

    void PushControls()
    {
        var ih = _host.IslandCtl;
        var vol = ih?._volume;
        var v = View();
        var (has, pct, charging) = LookFeatures.Battery();
        bool notch = false;
        notch = ih?.Notch ?? false;
        Feed.Controls = new ControlsSnap(_bright, vol?.Volume ?? 0, vol?.Muted ?? false, _wifi, _bt, _night, _power,
            has, pct, charging, v.TimerRunning, v.TimerLabel, v.TimerTime, v.MusicLook != "off", v.Hide30, v.Hide120, notch);
    }

    IslandView? _view;
    DateTime _viewAt;

    /// <summary>The old island's view of the dashboard snapshot (PCC's voice, timer, rows), rebuilt at most twice a second.</summary>
    IslandView View()
    {
        if (_view != null && (DateTime.Now - _viewAt).TotalMilliseconds < 500) return _view;
        _viewAt = DateTime.Now;
        return _view = BuildView();
    }

    IslandView BuildView()
    {
        var ih = _host.IslandCtl;
        try
        {
            if (ih is { _hasState: true })
                return Pcc.Core.Island.IslandModel.Build(ih._state, IslandMedia.None, ih._update, ih._nudge, DateTime.Now, "note");
        }
        catch { }
        try { return Pcc.Core.Island.IslandModel.Build(default, IslandMedia.None, ih?._update, ih?._nudge, DateTime.Now, "note"); }
        catch { return new IslandView(); }
    }

    void OnCommand(string cmd, int arg)
    {
        var ih = _host.IslandCtl;
        string path = "";
        int bar = cmd.IndexOf('|');
        if (bar >= 0) { path = cmd[(bar + 1)..]; cmd = cmd[..bar]; }
        var vol = ih?._volume;
        switch (cmd)
        {
            case "wifi": FlipRadio(Windows.Devices.Radios.RadioKind.WiFi, _wifi, "network-wifi"); break;
            case "bluetooth": FlipRadio(Windows.Devices.Radios.RadioKind.Bluetooth, _bt, "bluetooth"); break;
            case "night": FlipNight(); break;
            case "focus": Feed.Act?.Invoke(new { type = "pomo-toggle" }); break;
            case "mute": if (vol != null) { vol.SetMuted(!vol.Muted); PushControls(); } break;
            case "battery": SystemToggles.OpenSettings("batterysaver"); break;
            case "power":
                string mode = arg switch { 0 => "battery", 2 => "performance", _ => "balanced" };
                _power = mode; PushControls();
                if (!SystemToggles.SetPowerMode(mode)) SystemToggles.OpenSettings("powersleep");
                _power = SystemToggles.PowerMode(); PushControls();
                break;
            case "look": Feed.Act?.Invoke(new { type = "music-look" }); break;
            case "hide30": Feed.Act?.Invoke(new { type = "snooze", minutes = "30" }); break;
            case "hide120": Feed.Act?.Invoke(new { type = "snooze", minutes = "120" }); break;
            case "shape": if (_host.IslandCtl is { } isl) isl.SetNotch(!isl.Notch); PushControls(); break;
            case "lock": LockWorkStation(); break;
            case "pcc": Feed.Act?.Invoke(new { type = "open" }); break;
            // Today
            case "reminder-cancel": if (arg >= 0 && arg < _reminders.Count) ih?.Reminders?.Cancel(_reminders[arg]); break;
            // Launcher
            case "launch": if (ih?.Launcher is { } l1 && arg >= 0 && arg < l1._pins.Count) l1.Open(l1._pins[arg]); break;
            case "unpin": if (ih?.Launcher is { } l2 && arg >= 0 && arg < l2._pins.Count) l2.Unpin(l2._pins[arg]); break;
            case "snip": Start("ms-screenclip:"); break;
            case "record": if (ih?.Launcher is { } l3) l3.Record(); break;
            case "screenshot": TakeScreenshot(); break;
            case "pin-pick":
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pin to the island", Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.appref-ms|Anything|*.*" };
                if (dlg.ShowDialog() == true && ih?.Launcher is { } l4) l4.PinPaths(dlg.FileNames);
                break;
            case "cap-open": if (File.Exists(path)) Start(path); break;
            case "cap-folder": if (File.Exists(path)) try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } break;
            case "cap-copy":
                if (File.Exists(path))
                    try { System.Windows.Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path }); } catch { }
                break;
            case "captures-folder":
                Start(arg == 1 && Directory.Exists(IslandLauncher.RecordingsFolder) ? IslandLauncher.RecordingsFolder : IslandShelf.ScreenshotsFolder() ?? "explorer.exe");
                break;
        }
    }

    async void FlipRadio(Windows.Devices.Radios.RadioKind kind, bool? now, string settings)
    {
        if (now == null || !await SystemToggles.SetRadio(kind, !now.Value)) { SystemToggles.OpenSettings(settings); return; }
        if (kind == Windows.Devices.Radios.RadioKind.WiFi) _wifi = !now; else _bt = !now;
        PushControls();
        await Task.Delay(400);
        _sysAt = DateTime.MinValue;
        RefreshSystem();
    }

    async void FlipNight()
    {
        if (_night is not bool n) { SystemToggles.OpenSettings("nightlight"); return; }
        _night = !n; PushControls();                 // show it straight away
        var now = await NightLight.SetAsync(!n);
        if (now == null) { _night = n; SystemToggles.OpenSettings("nightlight"); }
        else _night = now;
        PushControls();
    }

    static void Start(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    // Win + Print Screen: Windows saves the whole screen into Pictures\Screenshots, where the capture view reads from.
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    static void TakeScreenshot()
    {
        const byte Win = 0x5B, Prt = 0x2C; const uint Up = 2;
        keybd_event(Win, 0, 0, UIntPtr.Zero); keybd_event(Prt, 0, 0, UIntPtr.Zero);
        keybd_event(Prt, 0, Up, UIntPtr.Zero); keybd_event(Win, 0, Up, UIntPtr.Zero);
    }

    // ---------- Stats (Today's stats card) ----------

    void PushStats()
    {
        var st = SystemStats.Now();
        try
        {
            long down = 0, up = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPStatistics();
                down += s.BytesReceived; up += s.BytesSent;
            }
            var now = DateTime.Now;
            double secs = (now - _netAt).TotalSeconds;
            if (_netAt != default && secs > 0.2) { _down = Math.Max(0, (down - _netDown) / secs); _up = Math.Max(0, (up - _netUp) / secs); }
            _netDown = down; _netUp = up; _netAt = now;
        }
        catch { }
        Feed.Stats = new StatsSnap(st.Cpu, st.Memory, st.Battery, st.Charging, _down, _up);
    }

    // ---------- Today ----------

    string _todayKey = "";
    long _timerWoken;

    void PushToday()
    {
        var ih = _host.IslandCtl;
        var v = View();
        JsonElement state = ih is { _hasState: true } ? ih._state : default;
        var timer = P(state, "timer");
        bool running = timer.ValueKind == JsonValueKind.Object && timer.TryGetProperty("running", out var r) && r.ValueKind == JsonValueKind.True;
        var ts = new TimerSnap(running, S(timer, "mode") == "break", N(timer, "remaining"), (long)N(timer, "endsAt"), N(timer, "total"), v.TimerLabel);
        // The focus timer lives in the dashboard's page, which the browser only wakes about once a minute
        // while PCC sits in the tray: the island sat on 00:00 until then. Wake it the moment its time is up.
        if (running && ts.EndsAtMs > 0 && ts.EndsAtMs != _timerWoken && DateTimeOffset.Now.ToUnixTimeMilliseconds() >= ts.EndsAtMs && _host.Dashboard is { } dash)
        {
            _timerWoken = ts.EndsAtMs;
            _ = dash.Eval("(function(){ if(typeof pomo !== 'undefined' && pomo.running && Date.now() >= pomo.endsAt){ pomoTick(); if(typeof pushIsland === 'function') pushIsland(); } return 1; })()")
                .ContinueWith(t => { if (t.IsFaulted) _host.Logger.Warn("island", "couldn't wake the timer: " + t.Exception?.GetBaseException().Message); });
        }
        WeatherSnap? weather = null;
        var w = P(state, "weather");
        if (w.ValueKind == JsonValueKind.Object && w.TryGetProperty("temp", out var t) && t.TryGetDouble(out var temp))
            weather = new WeatherSnap(temp, (int)N(w, "code"), !(w.TryGetProperty("day", out var d) && d.ValueKind == JsonValueKind.False), S(w, "text"), S(w, "city"));
        bool h24 = state.ValueKind == JsonValueKind.Object && state.TryGetProperty("clock24", out var c24) && c24.ValueKind == JsonValueKind.True;

        _reminders = ih?.Reminders?.Upcoming.ToList() ?? new();
        var rems = _reminders.Select(x => new ReminderItem(x.Text, x.At, PlainReminder.When(x.At, DateTime.Now))).ToList();

        // PCC's own Today rows, in the old page's order (reminders live in the Reminders bubble).
        var sections = new List<TodaySection>();
        if (v.Update is { } up) sections.Add(new("", [new TodayRow(up.Title, up.Label, null, up.Button, up.Action != null ? new { type = up.Action } : null, true)]));
        if (v.Nudge is { } nd) sections.Add(new("", [new TodayRow(nd.Title, nd.Label, null, "Got it", new { type = "dismiss-nudge" }, true)]));
        if (v.Class is { } cl) sections.Add(new(cl.Label, [new TodayRow(cl.Title, cl.Sub, new { type = "open", page = "timetable" })]));
        if (v.Presence.Count > 0) sections.Add(new(v.PresenceLabel, v.Presence.Select(p => new TodayRow(p.Left, p.Right, null)).ToList()));
        if (v.Countdowns.Count > 0)
            sections.Add(new(v.CountdownsLabel, v.Countdowns.Select(cd => new TodayRow(cd.Left + (cd.Shared ? "  ♥" : ""), cd.Right, new { type = "open", page = "countdowns" })).ToList()));
        if (v.Workspaces.Count > 0)
            sections.Add(new(v.WorkspacesLabel, v.Workspaces.Select(ws => new TodayRow(ws.Name, "", new { type = "open-workspace", id = ws.Id })).ToList(), Chips: true));

        var snap = new TodaySnap(ts, weather, h24, rems, sections, v.Quote, v.QuoteAuthor);
        string key = JsonSerializer.Serialize(new
        {
            ts.Running, ts.Break, ts.Remaining, ts.EndsAtMs, ts.Total, ts.Label, weather, h24,
            r = rems.Select(x => x.Text + x.When), s = sections.Select(x => x.Label + string.Join("|", x.Rows.Select(y => y.Title + y.Sub + y.Button))), v.Quote, v.QuoteAuthor,
        });
        if (key == _todayKey) return;
        _todayKey = key;
        Feed.Today = snap;
    }

    static JsonElement P(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
    static string S(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static double N(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.TryGetDouble(out var d) ? d : 0;

    // ---------- Launcher ----------

    string _pinKey = "";

    void PushLauncher(bool force)
    {
        var l = _host.IslandCtl?.Launcher;
        var pins = new List<LaunchPin>();
        if (l != null)
            foreach (var p in l._pins)
            {
                SKImage? img = null;
                if (p.Icon == null)
                {
                    if (!_pinIcons.TryGetValue(p.Target, out img))
                    {
                        try { img = SkImages.From(IslandShelf.ShellIcon(p.Target), 64); } catch { img = null; }
                        _pinIcons[p.Target] = img;
                    }
                }
                pins.Add(new LaunchPin(p.Name, p.Target, p.Icon, img));
            }
        string pinKey = string.Join("|", pins.Select(p => p.Target));

        // Captures (with thumbnails) only while the capture view is open.
        var shots = Feed.Launcher?.Shots ?? [];
        var recs = Feed.Launcher?.Recordings ?? [];
        string capKey = _capKey;
        if (IslandFeed.Recent(Feed.CapturesSeen, 3000) || force)
        {
            List<FileInfo> files;
            try { files = IslandLauncher.Captures(); } catch { files = new(); }
            capKey = string.Join("|", files.Select(f => f.FullName + f.LastWriteTimeUtc.Ticks));
            if (capKey != _capKey || force)
            {
                bool thumbs = IslandFeed.Recent(Feed.CapturesSeen, 3000);
                CaptureItem Item(FileInfo f)
                {
                    bool video = f.Extension.ToLowerInvariant() is ".mp4" or ".mkv";
                    if (!_thumbs.TryGetValue(f.FullName, out var th) && thumbs)
                    {
                        try { th = SkImages.From(ShellThumb.Get(f.FullName, 320), 320); } catch { th = null; }
                        _thumbs[f.FullName] = th;
                    }
                    return new CaptureItem(f.FullName, video, f.LastWriteTime, th);
                }
                var items = files.Select(Item).ToList();
                shots = items.Where(i => !i.Video && !i.Path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)).ToList();
                recs = items.Where(i => i.Video || i.Path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)).ToList();
                if (!thumbs) capKey = "";      // fetch the thumbnails once the view opens
                if (_thumbs.Count > 80) foreach (var k in _thumbs.Keys.Where(k => files.All(f => f.FullName != k)).ToList()) _thumbs.Remove(k);
            }
        }
        if (!force && pinKey == _pinKey && capKey == _capKey) return;
        _pinKey = pinKey; _capKey = capKey;
        Feed.Launcher = new LauncherSnap(pins, shots, recs);
    }
}
