// Runs PCC's taskbar (opt-in, off by default): keeps its apps current, answers clicks, steps aside
// for maximised and full-screen windows, and puts Windows' own taskbar away while it's on.
// Windows' taskbar always comes back: when the taskbar is switched off, when PCC quits, when PCC
// crashes, from the tray menu, and at the next start if PCC was killed before it could tidy up.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core;

namespace Pcc.App.Taskbar;

internal sealed class TaskbarHost
{
    readonly Log _log;
    readonly SettingsStore _settings;
    readonly string _pinsFile;
    readonly Func<(float volume, bool muted)?> _volume;
    TaskbarWindow? _win;                       // the main screen's bar
    readonly List<TaskbarWindow> _extra = [];  // one more on each other screen
    TaskbarWindow? _hoverBar;
    bool _everyScreen = true, _ownScreen;
    IEnumerable<TaskbarWindow> Bars => _win == null ? [] : _extra.Prepend(_win);
    PreviewWindow? _preview;
    TrayIcons? _tray;
    TrayPanel? _trayPanel;
    DateTime _trayAway;
    NumberKeys? _keys;
    StartMenu? _start;
    AltTab? _altTab;
    bool _startOn = true;
    volatile List<AppSlot> _slots = [];
    AppSlot? _hoverApp;
    double _hoverX, _hoverTop;
    DateTime _hoverSince, _hoverGone;
    DispatcherTimer? _timer;
    HwndSource? _hook;
    uint _shellMsg;

    bool _on, _autoHide = true, _hideWindows = true;
    string _style = "notch";
    bool _dock = true;
    List<Pin> _pins = [];
    readonly HashSet<IntPtr> _flashing = [];
    DateTime _peekUntil;
    bool _hovering;
    DateTime _leftAt;
    double _tuck, _tuckTarget;
    readonly Dictionary<TaskbarWindow, DateTime> _edgeSince = [], _edgeLast = [];

    sealed record Pin(string Path, string AppId, string Target);

    public TaskbarHost(Log log, SettingsStore settings, string pinsFile, Func<(float, bool)?> volume)
    {
        _log = log; _settings = settings; _pinsFile = pinsFile; _volume = volume;
        // PCC was closed without tidying up last time: bring Windows' taskbar back first.
        if (_settings.Get("taskbarHidWindows", false)) RestoreWindowsBar();
    }

    public bool On => _on;

    /// <summary>From Settings (islandConfigure's "taskbar" part).</summary>
    public void Configure(JsonElement? c)
    {
        bool B(string k, bool d) => c is JsonElement e && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : d;
        string S(string k, string d) => c is JsonElement e && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? d : d;
        bool on = B("on", false);
        _style = S("style", "notch") == "island" ? "island" : "notch";
        _dock = B("dock", true);
        _autoHide = B("autoHide", true);
        _hideWindows = B("hideWindows", true);
        _everyScreen = B("everyScreen", true);
        _ownScreen = B("ownScreen", false);
        _startOn = B("start", true);
        // Alt+Tab is its own thing: it works with or without PCC's taskbar.
        bool alt = B("altTab", false);
        if (alt && _altTab == null) _altTab = new AltTab(_log);
        else if (!alt && _altTab != null) { _altTab.Dispose(); _altTab = null; }
        if (_altTab != null) _altTab.Style = S("altTabStyle", "ring");
        if (!_startOn) _start?.HideNow();
        if (on && !_on) Start();
        else if (!on && _on) Stop();
        foreach (var b in Bars) { b.Style = _style; b.Dock = _dock; }
        if (_on) { if (_hideWindows) HideWindowsBar(); else RestoreWindowsBar(); SyncScreens(); }
    }

    public void SetAccent(string? hex)
    {
        try { if (!string.IsNullOrEmpty(hex)) { var c = (Color)ColorConverter.ConvertFromString(hex); foreach (var b in Bars) b.Accent = c; _start?.SetAccent(c); PccMenu.Accent = c; } } catch { }
    }

    // ===== On and off =====

    void Start()
    {
        _on = true;
        // Remember Windows' own bar setting before PCC's tray starts (after that, the question would reach PCC's tray, not Windows).
        if (_hideWindows && !_settings.Get("taskbarHidWindows", false)) _settings.Set("taskbarWindowsState", ShellWindows.WindowsBarState());
        _pins = LoadPins();
        _win = new TaskbarWindow { Style = _style, Dock = _dock };
        _preview = new PreviewWindow();
        _preview.Chosen += h => { ShellWindows.Activate(h); SetPreviewFor(null); Refresh(); };
        _preview.CloseWanted += h => { ShellWindows.Close(h); Application.Current?.Dispatcher.BeginInvoke(() => Refresh(), DispatcherPriority.Background); };
        Wire(_win);
        _win.SourceInitialized += (_, _) =>
        {
            // Windows tells "shell hook" windows when windows open, close, come forward or flash.
            _hook = HwndSource.FromHwnd(_win.Handle);
            _shellMsg = RegisterWindowMessage("SHELLHOOK");
            RegisterShellHookWindow(_win.Handle);
            _hook?.AddHook(WndProc);
        };
        _win.TrayClicked += (t, b, at) => { _trayPanel?.HideNow(); _tray?.Click(t.Key, b, at); };
        _win.Show();
        // PCC's own tray: apps' icons come to PCC's bar instead of Windows' (hidden) one.
        _tray = new TrayIcons(_log);
        _tray.Start();
        _trayPanel = new TrayPanel();
        _trayPanel.Clicked += (t, b, at) => _tray?.Click(t.Key, b, at);
        _trayPanel.Shown += m => _log.Info("taskbar", "tray " + m);
        _tray.Changed += ShowTray;
        ShowTray();
        SyncScreens();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };   // the bottom edge answers within a frame or three
        int ticks = 0;
        _timer.Tick += (_, _) =>
        {
            ticks++;
            StepTuck();
            StepPreview();
            StepQuick();
            if (ticks % 20 == 0) { Refresh(); _tray?.ReadPromoted(); TellTrayWhereBarIs(); }
            StepTrayPanel();
            if (ticks % 20 == 10) { KeepOnTop(); if (_hideWindows && DateTime.Now > _peekUntil && !Peeking() && ShellWindows.WindowsBarVisible) ShellWindows.HideWindowsBar(); }
        };
        _timer.Start();
        // Win+1..9 / Win+0 open the Nth app (Win+Shift+number: a new one), like Windows' own taskbar.
        _start = new StartMenu(_settings, _log, () => _pins.Select(p => p.Path).ToList());
        _start.OnTaskbar = path => _pins.Any(p => Same(p.Path, path) || (p.Target != "" && Same(p.Target, path)));
        _start.PinToTaskbar += a => { PinPath(a.Path); Refresh(); };
        if (_win.Accent is Color ac) _start.SetAccent(ac);
        _keys = new NumberKeys(i => i < _slots.Count, (i, fresh) => Application.Current?.Dispatcher.BeginInvoke(() => OpenNth(i, fresh)),
            () => _startOn, () => Application.Current?.Dispatcher.BeginInvoke(() => ToggleStart(null)));
        Foreground.Changed += OnFront;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplays;
        _log.Info("taskbar", "on");
    }

    void Stop()
    {
        _on = false;
        _timer?.Stop(); _timer = null;
        _trayPanel?.HideNow(); _trayPanel?.Close(); _trayPanel = null;
        if (_tray != null) { _tray.Changed -= ShowTray; _tray.Dispose(); _tray = null; }
        _keys?.Dispose(); _keys = null;
        _start?.HideNow(); _start?.Close(); _start = null;
        Foreground.Changed -= OnFront;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplays;
        if (_win != null)
        {
            if (_win.Handle != IntPtr.Zero) DeregisterShellHookWindow(_win.Handle);
            _hook?.RemoveHook(WndProc);
            _win.Close();
        }
        _preview?.HideNow(); _preview?.Close(); _preview = null;
        foreach (var b in _extra) b.Close();
        _extra.Clear();
        _win = null;
        RestoreWindowsBar();
        _log.Info("taskbar", "off");
    }

    /// <summary>PCC is quitting (or crashing): Windows' taskbar comes back.</summary>
    public void Close() { if (_on) Stop(); else RestoreWindowsBar(); }

    void OnDisplays(object? s, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() => { if (_on && _hideWindows) ShellWindows.HideWindowsBar(); SyncScreens(); });

    // ===== Every screen =====

    // The same clicks, hovers and drags for each bar.
    void Wire(TaskbarWindow bar)
    {
        bar.AppClicked += OnAppClick;
        bar.AppMenu += OnAppMenu;
        bar.AppsReordered += apps => OnReorder(apps, bar.Main || !_ownScreen);
        bar.ButtonClicked += OnButton;
        bar.HoverChanged += h => { if (bar.Main) { _hovering = h; if (!h) _leftAt = DateTime.Now; } };
        bar.AppHover += (app, x, top) =>
        {
            if (app == null && _hoverBar != bar) return;   // another bar's pointer left; this one's still in charge
            if (app?.Key != _hoverApp?.Key || bar != _hoverBar) _hoverSince = DateTime.Now;
            if (app == null && _hoverApp != null) _hoverGone = DateTime.Now;
            _hoverBar = bar; _hoverApp = app; _hoverX = x; _hoverTop = top;
            // Already open: follow the pointer from app to app straight away.
            if (app != null && _preview != null && _preview.Open && app.Windows.Count > 0) { _preview.ShowFor(app, x, top); SetPreviewFor(app.Key); }
        };
    }

    void SetPreviewFor(string? key) { foreach (var b in Bars) b.PreviewFor = b == _hoverBar ? key : null; }

    // A bar on each other screen (when "on every screen" is on); bars for screens that went away close.
    void SyncScreens()
    {
        if (_win == null) return;
        var others = _everyScreen ? Monitors.ForTaskbar().Skip(1).ToList() : [];
        foreach (var b in _extra.Where(b => !others.Any(m => m.Key == b.ScreenKey)).ToList()) { b.Close(); _extra.Remove(b); }
        foreach (var m in others.Where(m => !_extra.Any(b => b.ScreenKey == m.Key)))
        {
            var b = new TaskbarWindow { Style = _style, Dock = _dock, ScreenKey = m.Key, Accent = _win.Accent };
            Wire(b);
            b.Show();
            _extra.Add(b);
            _log.Info("taskbar", "a bar on another screen too (" + m.Key + ")");
        }
        foreach (var b in Bars) b.Place();
        Refresh();
    }

    // With "each screen shows its own windows": pins stay on every bar, open windows only on their own screen's bar.
    static List<AppSlot> ForScreen(List<AppSlot> all, Monitor screen, List<Monitor> screens)
    {
        var list = new List<AppSlot>();
        foreach (var a in all)
        {
            var mine = a.Windows.Where(w => Monitors.ScreenOf(w.Handle, screens).Key == screen.Key).ToList();
            if (mine.Count == 0 && !a.Pinned) continue;
            list.Add(new AppSlot { Key = a.Key, Name = a.Name, Launch = a.Launch, Pinned = a.Pinned, Icon = a.Icon, Windows = mine });
        }
        return list;
    }

    // ===== Windows' own taskbar =====

    string GuardFlag => Path.Combine(Path.GetDirectoryName(_pinsFile)!, "taskbar-windows-hidden.flag");
    bool _guarded;

    void HideWindowsBar()
    {
        if (!_settings.Get("taskbarHidWindows", false))
        {
            _settings.Set("taskbarWindowsState", ShellWindows.WindowsBarState());
            _settings.Set("taskbarHidWindows", true);
        }
        // A watcher brings Windows' bar back if PCC ends without doing it.
        if (!_guarded)
        {
            try { File.WriteAllText(GuardFlag, Environment.ProcessId.ToString()); } catch { }
            _guarded = TaskbarGuard.Start(_settings.Get("taskbarWindowsState", 2), GuardFlag);
            _log.Info("taskbar", _guarded ? "watcher on: Windows' taskbar comes back even if PCC is ended" : "the watcher could not start");
        }
        ShellWindows.HideWindowsBar();
    }

    void RestoreWindowsBar()
    {
        try { File.Delete(GuardFlag); } catch { }
        _guarded = false;
        if (!_settings.Get("taskbarHidWindows", false)) return;
        ShellWindows.ShowWindowsBar(_settings.Get("taskbarWindowsState", 2));
        _settings.Set("taskbarHidWindows", false);
        _log.Info("taskbar", "Windows' taskbar is back");
    }

    /// <summary>The tray menu's way out: Windows' taskbar back, and PCC's off.</summary>
    public void Emergency()
    {
        _settings.Set("taskbarHidWindows", true);
        Stop();
    }

    bool Peeking()
    {
        var cls = Foreground.FrontClass();
        return cls is "Shell_TrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" or "Xaml_WindowedPopupClass";
    }

    // ===== Apps =====

    List<Pin> LoadPins()
    {
        try
        {
            // Version 2 also picks up Store-app pins and Windows' order: earlier lists are made again once.
            if (File.Exists(_pinsFile) && _settings.Get("taskbarPinsSeed", 1) >= 2)
                return JsonSerializer.Deserialize<List<Pin>>(File.ReadAllText(_pinsFile)) ?? [];
        }
        catch (Exception ex) { _log.Warn("taskbar", "pins unreadable: " + ex.Message); }
        // First time: the same apps that are pinned to Windows' taskbar.
        var list = new List<Pin>();
        try
        {
            foreach (var what in ShellWindows.WindowsPinsInOrder())
            {
                if (!File.Exists(what)) { if (!list.Any(p => Same(p.AppId, what))) list.Add(new Pin(what, what, "")); continue; }
                var (id, target) = ShellWindows.ShortcutInfo(what);
                list.RemoveAll(p => p.Path == p.AppId && Same(p.AppId, id));   // a Store id that is really this shortcut's
                if (!list.Any(p => Same(p.AppId, id) && id != "")) list.Add(new Pin(what, id, target));
            }
            _settings.Set("taskbarPinsSeed", 2);
        }
        catch { }
        SavePins(list);
        return list;
    }

    void SavePins(List<Pin> pins)
    {
        try { File.WriteAllText(_pinsFile, JsonSerializer.Serialize(pins, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { _log.Warn("taskbar", "couldn't save pins: " + ex.Message); }
    }

    static bool Same(string a, string b) => a != "" && b != "" && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static bool Matches(Pin p, OpenWindow w) => Same(p.AppId, w.AppId) || (p.AppId == "" && (Same(p.Target, w.ExePath) || Same(p.Target, w.AppId)));

    readonly List<string> _order = [];   // running apps that aren't pinned, in the order they opened

    void Refresh()
    {
        if (_win == null) return;
        var open = ShellWindows.List();
        var slots = new List<AppSlot>();
        var used = new HashSet<IntPtr>();
        foreach (var p in _pins)
        {
            var mine = open.Where(w => !used.Contains(w.Handle) && Matches(p, w)).ToList();
            foreach (var w in mine) used.Add(w.Handle);
            slots.Add(new AppSlot
            {
                Key = p.AppId != "" ? p.AppId : p.Target != "" ? p.Target : p.Path,
                Name = File.Exists(p.Path) ? Path.GetFileNameWithoutExtension(p.Path) : ShellWindows.DisplayName(p.Path),
                Launch = p.Path, Pinned = true, Windows = mine,
                Icon = ShellWindows.Icon(p.Path),
            });
        }
        var rest = open.Where(w => !used.Contains(w.Handle)).GroupBy(w => w.AppId, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var g in rest) if (!_order.Contains(g.Key, StringComparer.OrdinalIgnoreCase)) _order.Add(g.Key);
        _order.RemoveAll(k => !rest.Any(g => Same(g.Key, k)));
        foreach (var key in _order)
        {
            var g = rest.First(x => Same(x.Key, key));
            var first = g.First();
            bool isPath = File.Exists(key);
            slots.Add(new AppSlot
            {
                Key = key,
                Name = AppName(first),
                Launch = isPath ? key : first.ExePath != "" && !key.Contains('!') ? first.ExePath : key,
                Windows = g.ToList(),
                Icon = (isPath ? null : ShellWindows.Icon(key)) ?? ShellWindows.Icon(first.ExePath),
            });
        }
        _slots = slots;   // Win+number counts along the main bar's full list
        var screens = Monitors.ForTaskbar();
        var shownOn = slots;
        foreach (var b in Bars)
        {
            var mon = b.Screen();
            var list = _ownScreen && mon != null && (_extra.Count > 0 || !b.Main) ? ForScreen(slots, mon, screens) : slots;
            b.SetApps(list);
            if (b == _hoverBar) shownOn = list;
        }
        if (_preview?.Open == true && _preview.ShowingFor is AppSlot shown)
        {
            var now = shownOn.FirstOrDefault(x => Same(x.Key, shown.Key));
            if (now == null || now.Windows.Count == 0) { _preview.HideSoon(); SetPreviewFor(null); }
            else _preview.ShowFor(now, _hoverX, _hoverTop);
        }
        var front = ShellWindows.GetForegroundWindow();
        string wifi = WifiIcon(), vol = VolumeIcon(), bat = BatteryIcon();
        var (pct, batTip) = BatteryInfo();
        string tip = string.Join("  ·  ", new[] { WifiTip(), VolumeTip(), batTip }.Where(x => x != ""));
        foreach (var b in Bars) { b.SetActive(front, _flashing); b.SetStatus(wifi, vol, bat, bat == "" ? -1 : pct, tip); }
    }

    static string AppName(OpenWindow w)
    {
        try
        {
            if (w.ExePath != "")
            {
                var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(w.ExePath).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d!;
                return Path.GetFileNameWithoutExtension(w.ExePath);
            }
        }
        catch { }
        return w.Title;
    }

    static string WifiIcon()
    {
        try { return NetworkInterface.GetIsNetworkAvailable() ? "Wifi" : "WifiOff"; } catch { return "Wifi"; }
    }

    string VolumeIcon()
    {
        var v = _volume();
        if (v is not (float level, bool muted)) return "Volume2";
        return muted || level < 0.01 ? "VolumeX" : level < 0.5 ? "Volume1" : "Volume2";
    }

    // What the hover over Wi-Fi, sound and battery says.
    static string _wifiName = "";
    static DateTime _wifiAt;
    static string WifiTip()
    {
        try
        {
            if (!NetworkInterface.GetIsNetworkAvailable()) return "Not connected";
            if (DateTime.UtcNow - _wifiAt > TimeSpan.FromSeconds(10))
            {
                _wifiAt = DateTime.UtcNow;
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                _wifiName = p == null ? "" : p.IsWlanConnectionProfile ? "Wi-Fi: " + (p.WlanConnectionProfileDetails.GetConnectedSsid() is { Length: > 0 } ssid ? ssid : p.ProfileName)
                    : p.IsWwanConnectionProfile ? "Mobile data" : "Ethernet";
            }
            return _wifiName == "" ? "Connected" : _wifiName;
        }
        catch { return ""; }
    }

    string VolumeTip()
    {
        var v = _volume();
        if (v is not (float level, bool muted)) return "";
        return muted ? "Sound muted" : $"Volume {Math.Round(level * 100)}%";
    }

    static (int pct, string tip) BatteryInfo()
    {
        var s = System.Windows.Forms.SystemInformation.PowerStatus;
        if (s.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) || s.BatteryLifePercent > 1.0f) return (-1, "");
        int pct = (int)Math.Round(s.BatteryLifePercent * 100);
        bool plugged = s.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        string tip = $"Battery {pct}%";
        if (plugged) tip += pct >= 100 ? ", fully charged" : ", charging";
        else if (s.BatteryLifeRemaining > 0) { var t = TimeSpan.FromSeconds(s.BatteryLifeRemaining); tip += t.TotalHours >= 1 ? $", {(int)t.TotalHours} h {t.Minutes} min left" : $", {t.Minutes} min left"; }
        return (pct, tip);
    }

    static string BatteryIcon()
    {
        var s = System.Windows.Forms.SystemInformation.PowerStatus;
        if (s.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)) return "";
        return s.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "BatteryCharging" : "Battery";
    }

    // ===== Clicks =====

    void OpenNth(int i, bool fresh)
    {
        var list = _slots;
        if (i >= list.Count) return;
        OnAppClick(list[i], fresh ? MouseButton.Middle : MouseButton.Left);
    }

    void OnAppClick(AppSlot a, MouseButton b)
    {
        _preview?.HideNow(); SetPreviewFor(null);
        if (b == MouseButton.Middle || a.Windows.Count == 0) { ShellWindows.Launch(a.Launch); return; }
        var fg = ShellWindows.GetForegroundWindow();
        if (ShellWindows.IsPccChrome(fg)) fg = _realFront;   // the click made PCC's own bar the front window
        int at = a.Windows.FindIndex(w => w.Handle == fg);
        if (a.Windows.Count == 1)
        {
            if (at == 0 && !ShellWindows.IsIconic(fg)) ShellWindows.Minimise(fg);
            else ShellWindows.Activate(a.Windows[0].Handle);
        }
        else ShellWindows.Activate(a.Windows[at < 0 ? 0 : (at + 1) % a.Windows.Count].Handle);   // the next one along
        _flashing.RemoveWhere(h => a.Windows.Any(w => w.Handle == h));
        Refresh();
    }

    void OnAppMenu(AppSlot a)
    {
        var m = new PccMenu().Header(a.Name, a.Icon);
        void Add(string text, string glyph, Action run, bool bold = false, bool danger = false) => m.Add(text, glyph, () => { run(); Refresh(); }, danger, bold);
        if (a.Windows.Count > 1)
        {
            foreach (var w in a.Windows) { var h = w.Handle; Add(w.Title.Length > 48 ? w.Title[..48] + "…" : w.Title, "\uE737", () => ShellWindows.Activate(h)); }
            m.Line();
        }
        Add(a.Windows.Count > 0 ? "Open another" : "Open", "\uE8A7", () => ShellWindows.Launch(a.Launch), bold: a.Windows.Count == 0);
        if (a.Pinned) Add("Unpin from the taskbar", "\uE77A", () => Unpin(a));
        else Add("Pin to the taskbar", "\uE718", () => PinApp(a));
        if (a.Windows.Count > 0) m.Line();
        if (a.Windows.Count == 1) Add("Close window", "\uE8BB", () => ShellWindows.Close(a.Windows[0].Handle), danger: true);
        else if (a.Windows.Count > 1) Add("Close all windows", "\uE8BB", () => { foreach (var w in a.Windows) ShellWindows.Close(w.Handle); }, danger: true);
        _preview?.HideNow(); SetPreviewFor(null);
        m.Show();
    }

    // PCC's Start opens above the bar the pointer is on (the Windows key: the main screen's).
    void ToggleStart(TaskbarWindow? bar)
    {
        if (_start == null || _win == null) return;
        _trayPanel?.HideNow(); _preview?.HideNow(); SetPreviewFor(null);
        bar ??= _win;
        if (!bar.Main && !bar.Hovered) bar = _win;
        _start.Toggle(bar.BarOnScreen());
    }

    // "Pin to the taskbar" from Start: a shortcut, a program or an app id.
    void PinPath(string path)
    {
        if (_pins.Any(p => Same(p.Path, path))) return;
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path)) { var (id, target) = ShellWindows.ShortcutInfo(path); _pins.Add(new Pin(path, id, target)); }
        else if (File.Exists(path)) _pins.Add(new Pin(path, "", path));
        else _pins.Add(new Pin(path, path, ""));
        SavePins(_pins);
        _log.Info("taskbar", "pinned from Start: " + path);
    }

    void PinApp(AppSlot a)
    {
        var w = a.Windows.FirstOrDefault();
        bool appId = !File.Exists(a.Key);
        _pins.Add(new Pin(a.Launch, appId ? a.Key : "", w?.ExePath ?? a.Launch));
        _order.RemoveAll(k => Same(k, a.Key));
        SavePins(_pins);
    }

    void Unpin(AppSlot a)
    {
        _pins.RemoveAll(p => Same(p.Path, a.Launch));
        SavePins(_pins);
    }

    void OnButton(string id)
    {
        switch (id)
        {
            case "start": if (_startOn && _start != null) ToggleStart(_hoverBar ?? _win); else ShellWindows.WinKey(); break;
            case "quick": _quickAt = DateTime.Now; _quickMoves = 0; _quickSlot = _win?.SlotOnScreen("quick"); ShellWindows.WinKey('A'); break;
            case "clock": case "bell": ShellWindows.WinKey('N'); break;
            case "desktop": ShellWindows.ToggleDesktop(); break;
            case "tray":
                if (_tray?.Running == true && _trayPanel != null && _win != null)
                {
                    if (_trayPanel.Open) { _trayPanel.HideNow(); break; }
                    var hidden = _tray.Items().Where(t => !t.OnBar).ToList();
                    var at = _win.SlotOnScreen("tray");
                    _log.Info("taskbar", $"tray arrow: {hidden.Count} hidden, arrow at {at}");
                    if (hidden.Count > 0 && at is Rect r) { _trayAway = DateTime.Now; _trayPanel.ShowAt(hidden, r.X + r.Width / 2, r.Y); }
                }
                else { _peekUntil = DateTime.Now.AddSeconds(6); ShellWindows.PeekWindowsBar(); }   // no PCC tray: Windows' own
                break;
        }
    }

    // ===== Dragged into a new order =====

    void OnReorder(List<AppSlot> apps, bool whole)
    {
        _preview?.HideNow(); SetPreviewFor(null);
        string PinKey(Pin p) => p.AppId != "" ? p.AppId : p.Target != "" ? p.Target : p.Path;
        var pinned = apps.Where(a => a.Pinned).Select(a => a.Key).ToList();
        _pins = _pins.OrderBy(p => { int i = pinned.FindIndex(k => Same(k, PinKey(p))); return i < 0 ? int.MaxValue : i; }).ToList();
        SavePins(_pins);
        var rest = apps.Where(a => !a.Pinned).Select(a => a.Key).ToList();
        if (whole) _order.Sort((a, b) => rest.FindIndex(k => Same(k, a)).CompareTo(rest.FindIndex(k => Same(k, b))));
        _log.Info("taskbar", "apps moved: " + string.Join(", ", apps.Select(a => a.Name)));
        Refresh();
    }

    // ===== Tray icons =====

    void ShowTray()
    {
        if (_win == null || _tray == null) return;
        if (!_tray.Running) { _win.SetTray(null); return; }
        var items = _tray.Items();
        _win.SetTray(items);
        _trayPanel?.Update(items.Where(t => !t.OnBar).ToList());
    }

    void TellTrayWhereBarIs() { if (_win != null && _tray != null) _tray.SetBar(_win.BarOnScreen()); }

    // The arrow's panel closes once the pointer has been away from it and the bar for a moment, or another window comes forward.
    void StepTrayPanel()
    {
        if (_trayPanel?.Open != true) return;
        if (_trayPanel.PointerInside || _hovering) _trayAway = DateTime.Now;
        else if ((DateTime.Now - _trayAway).TotalMilliseconds > 900) _trayPanel.HideNow();
    }

    // ===== Quick settings over PCC's bar =====
    // Windows opens its quick settings panel at the far corner, where its own (hidden) taskbar keeps the icons.
    // Like NotchPixel: for 3 s after a click, once the panel is in front, slide it sideways so it sits centred
    // over the bar's Wi-Fi/sound/battery button, kept inside the screen; at most 4 times (Windows may move it back once).
    DateTime _quickAt;
    int _quickMoves;
    Rect? _quickSlot;

    void StepQuick()
    {
        if (_quickSlot is not Rect slot || _quickMoves >= 4 || (DateTime.Now - _quickAt).TotalSeconds > 3) return;
        var h = ShellWindows.GetForegroundWindow();
        if (Foreground.FrontClass() != "ControlCenterWindow" || !Native.GetWindowRect(h, out var r)) return;
        var m = Monitors.Primary();
        if (m == null) return;
        int w = r.Right - r.Left;
        int x = (int)Math.Clamp(slot.X + slot.Width / 2 - w / 2.0, m.Bounds.Left + 8, m.Bounds.Right - 8 - w);
        if (Math.Abs(x - r.Left) <= 2) return;
        _quickMoves++;
        Monitors.SetWindowPos(h, IntPtr.Zero, x, r.Top, 0, 0, 0x1 | 0x4 | 0x10 /* no size, no z-order, no activate */);
        _log.Info("taskbar", $"quick settings moved over the bar's button: {r.Left} -> {x}");
    }

    // ===== Previews =====

    // Open after the pointer rests on an app for a moment; close once it has left both the bar and the panel.
    void StepPreview()
    {
        if (_preview == null || _win == null) return;
        if (_hoverApp is AppSlot app && app.Windows.Count > 0)
        {
            if (!_preview.Open && (DateTime.Now - _hoverSince).TotalMilliseconds >= 350) { _preview.ShowFor(app, _hoverX, _hoverTop); SetPreviewFor(app.Key); }
        }
        else if (_preview.Open && !_preview.PointerInside && (DateTime.Now - _hoverGone).TotalMilliseconds >= 300)
        {
            _preview.HideSoon();
            SetPreviewFor(null);
        }
    }

    // ===== Stepping aside =====

    void OnFront(string kind)
    {
        if (_win == null) return;
        _trayPanel?.HideNow();
        Refresh();
    }

    // Tucks away while a maximised or full-screen window is in front on the main screen; the pointer
    // at the bottom edge brings it back.
    IntPtr _realFront;   // the last front window that wasn't one of PCC's bars or menus

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);

    void StepTuck()
    {
        if (_win == null) return;
        string front = Foreground.Current;
        var fg = ShellWindows.GetForegroundWindow();
        if (!ShellWindows.IsPccChrome(fg)) _realFront = fg;
        else fg = _realFront;
        // PCC's own window, maximised, gets the same treatment as any other maximised window.
        if (front == "self" && fg != IntPtr.Zero && IsZoomed(fg)) front = "maximized";
        var screens = Monitors.ForTaskbar();
        if (screens.Count == 0) return;
        var frontOn = Monitors.ScreenOf(fg, screens).Key;
        Native.GetCursorPos(out var p);
        foreach (var b in Bars)
        {
            var m = b.Screen();
            if (m == null) continue;
            bool mine = frontOn == m.Key;
            bool covered = _autoHide && (front is "maximized" or "fullscreen") && mine;
            if (front == "fullscreen" && !_autoHide) covered = mine;   // games and videos get the whole screen
            bool atEdge = p.Y >= m.Bounds.Bottom - 2 && p.Y <= m.Bounds.Bottom && p.X >= m.Bounds.Left && p.X < m.Bounds.Right;
            // While it's away, only resting on the very bottom edge brings it back: the space above the hidden bar
            // is the window's (Claude's model picker, a chat box...), not the bar's.
            bool away = b.Tuck > 0.5;
            if (!atEdge) _edgeSince.Remove(b);
            else if (!_edgeSince.ContainsKey(b)) _edgeSince[b] = DateTime.Now;
            bool edgeHeld = atEdge && (!away || (DateTime.Now - _edgeSince[b]).TotalMilliseconds >= 200);
            bool onBar = !away && (b.BarOnScreen().Contains(new Point(p.X, p.Y)) || b.Hovered);
            double target = b.TuckTarget;
            if (edgeHeld) _edgeLast[b] = DateTime.Now;
            if (!covered || edgeHeld || onBar) target = 0;
            else if ((DateTime.Now - b.LeftAt).TotalMilliseconds > 600 && (DateTime.Now - _edgeLast.GetValueOrDefault(b)).TotalMilliseconds > 600) target = 1;
            b.TuckTarget = target;   // each bar slides there smoothly, every frame
        }
        _tuckTarget = _win.TuckTarget;
        _tuck = _win.Tuck;
    }

    static bool OnMainScreen(IntPtr h)
    {
        var m = Monitors.Primary();
        return m != null && Native.MonitorFromWindow(h, 2) == m.Handle;
    }

    // Windows sometimes slips other windows above ours; put it back on top.
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    void KeepOnTop()
    {
        foreach (var b in Bars)
        {
            if (b.Handle == IntPtr.Zero) continue;
            for (IntPtr h = GetWindow(b.Handle, 3); h != IntPtr.Zero; h = GetWindow(h, 3))
                if (IsWindowVisible(h) && (Native.GetWindowLong(h, Native.GWL_EXSTYLE) & 0x8) == 0)
                {
                    Monitors.SetWindowPos(b.Handle, new IntPtr(-1), 0, 0, 0, 0, Monitors.SWP_NOMOVE | Monitors.SWP_NOSIZE | Monitors.SWP_NOACTIVATE);
                    break;
                }
        }
    }

    // ===== Shell hook =====

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (_shellMsg != 0 && msg == _shellMsg)
        {
            int code = w.ToInt32();
            if (code == 0x8006) _flashing.Add(l);                                     // HSHELL_FLASH
            else if (code is 4 or 0x8004) _flashing.Remove(l);                        // activated
            if (code is 1 or 2 or 4 or 0x8004 or 0x8006 or 6)                         // created, destroyed, activated, flash, redraw
                Application.Current?.Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }

    // ===== Test commands =====

    public void FakeHover(int? app) => _win?.FakeHover(app);
    public void FakeScreen(bool on)
    {
        var m = Monitors.Primary();
        Monitors.FakeScreen = on && m != null ? new Native.RECT { Left = m.Bounds.Left, Top = m.Bounds.Top, Right = m.Bounds.Right, Bottom = m.Bounds.Top + (m.Bounds.Bottom - m.Bounds.Top) / 2 } : null;
        SyncScreens();
    }
    public void FakeHoverExtra(int? app) { if (_extra.Count > 0) _extra[0].FakeHover(app); }
    public void FakeClick(string button) => OnButton(button);
    public string FakeAltTab(string what, string arg)
    {
        if (_altTab == null) return "off";
        if (what == "style") _altTab.Style = arg;
        else if (what == "open" || what == "next") _altTab.FakeOpen(1);
        else if (what == "prev") _altTab.FakeOpen(-1);
        else if (what == "cancel") _altTab.FakeCancel();
        return _altTab.Describe();
    }
    public string FakeStart(string what, string arg)
    {
        if (_start == null) return "off";
        if (what == "key") ToggleStart(null);
        else if (what == "search") _start.FakeSearch(arg);
        else if (what == "view") _start.FakeView(arg);
        else if (what == "close") _start.HideNow();
        else if (what == "menu") return _start.FakeMenu(arg);
        else if (what == "appmenu" && int.TryParse(arg, out var n) && n < _slots.Count) { OnAppMenu(_slots[n]); return PccMenu.Last?.Describe() ?? ""; }
        else if (what == "menuclose") PccMenu.Last?.Close();
        return _start.Describe();
    }
    public void FakeDrag(int from, int to, bool drop) => _log.Info("taskbar", "drag: " + (_win?.FakeDrag(from, to, drop) ?? "off"));
    public void FakeTrayClick(string name, bool right)
    {
        var t = _tray?.Items().FirstOrDefault(i => i.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
        var at = _win?.SlotOnScreen("tray");
        if (t != null && at is Rect r) _tray!.Click(t.Key, right ? MouseButton.Right : MouseButton.Left, r);
        _log.Info("taskbar", t == null ? "no tray icon like " + name : "clicked tray icon " + t.Title);
    }

    public string DebugState() => _win == null ? "off" :
        $"on style={_style} dock={_dock} autoHide={_autoHide} hideWindows={_hideWindows} tuck={_tuck:0.00} pins={_pins.Count} windowsBarVisible={ShellWindows.WindowsBarVisible} bar={_win.BarOnScreen()} screens={_extra.Count + 1} own={_ownScreen} extra=[{string.Join("; ", _extra.Select(b => b.ScreenKey + " apps=" + b.AppCount + " tuck=" + b.Tuck.ToString("0.00")))}] mainApps={_win.AppCount} tray={_tray?.Describe() ?? "none"}";
}
