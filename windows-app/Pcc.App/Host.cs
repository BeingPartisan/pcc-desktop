// The running PCC: owns the tray, the shortcut, the island and the dashboard window, and
// answers the dashboard's window.pcc calls that belong to the app itself. Feature groups
// (sync, mail, campus...) get their own files as they are built; until then Defaults.cs
// gives every call a safe answer.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Pcc.App.Dashboard;
using Pcc.App.Island;
using Pcc.App.Platform;
using Pcc.Core;

namespace Pcc.App;

public sealed class Host
{
    public const string DefaultHotkey = "CommandOrControl+Alt+Space";

    readonly Application _app;
    readonly AppPaths _paths;
    readonly Options _options;
    readonly SingleInstance _single;
    readonly Log _log;
    readonly SettingsStore _settings;
    readonly Bridge _bridge;
    Tray? _tray;
    Hotkey? _hotkey;
    Autostart? _autostart;
    DashboardWindow? _dash;
    IslandWindow? _island;
    MediaWatcher? _media;
    VolumeWatcher? _volume;
    DispatcherTimer? _snoozeTimer;
    DateTime _snoozedUntil = DateTime.MinValue;
    JsonElement _islandConfig;
    bool _islandEnabled;

    public Host(Application app, AppPaths paths, Options options, SingleInstance single)
    {
        _app = app; _paths = paths; _options = options; _single = single;
        _log = new Log(paths);
        _settings = new SettingsStore(paths.Settings);
        _bridge = new Bridge(_log);
        Defaults.Register(_bridge);
        _log.Added += e => _bridge.Emit("onLogEntry", LogJson(e));
    }

    public static string Version => typeof(Host).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "3.0.0";

    public async void Start()
    {
        _log.Info("app", $"PCC {Version} starting (native){(_paths.IsDefault ? "" : ", data in " + _paths.Data)}");
        _app.DispatcherUnhandledException += (_, e) => { _log.Error("app", "unexpected: " + e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => _log.Error("app", "crash: " + e.ExceptionObject);

        RegisterAppCalls();
        RegisterIslandCalls();

        _tray = new Tray(_paths.IsDefault ? "PCC" : "PCC (test copy)", TrayMenu);
        _tray.Clicked += () => _dash?.Toggle();

        _hotkey = new Hotkey();
        _hotkey.Pressed += () => _dash?.Toggle();
        var key = _settings.Get("hotkey", DefaultHotkey);
        if (!_hotkey.Register(key)) _log.Warn("app", $"shortcut {key} is taken by another app");

        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PCC.exe");
        _autostart = _paths.IsDefault
            ? new Autostart("PCC", exe)
            : new Autostart("PCC test " + _paths.InstanceKey, exe, $"--data \"{_paths.Data}\"");

        _single.Asked += msg => _app.Dispatcher.BeginInvoke(new Action(() => { if (msg == "show") _dash?.ShowAndFocus(); }));

        // The island's helpers (what's playing, the volume) start with the app.
        _media = new MediaWatcher();
        try { _volume = new VolumeWatcher(); } catch (Exception ex) { _log.Warn("island", "no volume control: " + ex.Message); }
        try { await _media.StartAsync(); } catch (Exception ex) { _log.Warn("island", "no media sessions: " + ex.Message); }

        // The dashboard loads straight away (hidden when starting with Windows), like Electron PCC,
        // because it still does the thinking for the island and sync.
        _dash = new DashboardWindow(_paths, _bridge, _log, _settings, _options.Dev);
        if (!_options.Hidden) _dash.Show();
        else { _dash.WindowState = WindowState.Minimized; _dash.ShowInTaskbar = false; _dash.Show(); _dash.Hide(); _dash.ShowInTaskbar = true; _dash.WindowState = WindowState.Normal; }
        try { await _dash.Load(); }
        catch (Exception ex)
        {
            _log.Error("dashboard", "WebView2 failed: " + ex.Message);
            MessageBox.Show("PCC needs Microsoft Edge WebView2, which comes with Windows 11. It couldn't start:\n\n" + ex.Message, "PCC", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (_options.Dev) DevCommands.Watch(_paths, this);
    }

    // --- window.pcc: the app itself ---

    void RegisterAppCalls()
    {
        _bridge.Handle("getAppVersion", _ => Version);
        _bridge.Handle("isDevDevice", _ => File.Exists(_paths.File("pcc-broadcast-key.pem")) || (AppPaths.ElectronData is { } e && File.Exists(Path.Combine(e, "pcc-broadcast-key.pem"))));
        _bridge.Handle("showNotification", a =>
        {
            string title = Bridge.Str(a, 0), body = Bridge.Str(a, 1);
            if (a.Length > 0 && a[0].ValueKind == JsonValueKind.Object) { title = a[0].TryGetProperty("title", out var t) ? t.GetString() ?? "" : ""; body = a[0].TryGetProperty("body", out var b) ? b.GetString() ?? "" : ""; }
            _log.Info("app", $"Notification sent: \"{title}\"");
            _app.Dispatcher.BeginInvoke(new Action(() => _tray?.Notify(title, body, () => _dash?.ShowAndFocus())));
            return new { ok = true };
        });
        _bridge.Handle("getAutostartStatus", _ => AutostartState());
        _bridge.Handle("setAutostart", a =>
        {
            _autostart?.Set(Bridge.Bool(a, 0));
            _log.Info("app", Bridge.Bool(a, 0) ? "Autostart enabled" : "Autostart disabled");
            return AutostartState();
        });
        _bridge.Handle("getHotkey", _ => _settings.Get("hotkey", DefaultHotkey));
        _bridge.Handle("setHotkey", a =>
        {
            string acc = Bridge.Str(a, 0);
            if (acc == "") return new { ok = false, error = "Invalid accelerator" };
            if (!Hotkey.TryParse(acc, out var mods, out _) )
                return new { ok = false, error = "Use Ctrl, Alt or the Windows key with another key (or a function key)." };
            bool ok = false;
            _app.Dispatcher.Invoke(() => ok = _hotkey?.Register(acc) == true);
            if (!ok) return new { ok = false, error = "Could not register that shortcut — it may already be in use." };
            _settings.Set("hotkey", acc);
            return new { ok = true };
        });
        _bridge.Handle("getLogHistory", _ => _log.History().Select(LogJson).ToArray());

        // Performance modes: the same three profiles as Electron PCC (performance.js).
        _bridge.Handle("perfConfigure", a =>
        {
            if (Bridge.Obj(a, 0) is JsonElement c)
            {
                if (c.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String) _settings.Set("perfChosen", m.GetString());
                if (c.TryGetProperty("batterySaver", out var bs) && bs.ValueKind is JsonValueKind.True or JsonValueKind.False) _settings.Set("perfBatterySaver", bs.GetBoolean());
                if (c.TryGetProperty("pauseGaming", out var pg) && pg.ValueKind is JsonValueKind.True or JsonValueKind.False) _settings.Set("perfPauseGaming", pg.GetBoolean());
            }
            return PerfProfile();
        });
        _bridge.Handle("perfUsage", _ => PerfUsage());
    }

    object PerfProfile()
    {
        string chosen = _settings.Get("perfChosen", "balanced");
        if (chosen is not ("saver" or "balanced" or "best")) chosen = "balanced";
        bool batterySaver = _settings.Get("perfBatterySaver", true);
        bool onBattery = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;
        bool saving = batterySaver && onBattery && chosen != "saver";
        string mode = saving ? "saver" : chosen;
        var (bars, scene, particles, stats, glass, idle) = mode switch
        {
            "saver" => (30, 24, 0.4, 4000, "plain", false),
            "best" => (0, 60, 1.4, 1000, "rich", true),
            _ => (60, 40, 1.0, 2000, "blur", true),
        };
        return new { barsFps = bars, sceneFps = scene, particles, statsMs = stats, glass, idleAnims = idle, mode, chosen, onBattery, savingForBattery = saving, pauseGaming = _settings.Get("perfPauseGaming", true) };
    }

    // What PCC itself is using, in the same rows as Electron PCC's Settings > Performance.
    object[] PerfUsage()
    {
        var me = System.Diagnostics.Process.GetCurrentProcess();
        var rows = new System.Collections.Generic.List<object> { new { name = "Island", cpu = 0.0, memoryMB = (int)(me.WorkingSet64 / 1048576) } };
        try
        {
            if (_dash?.WebProcessIds() is { } ids)
            {
                long ws = 0;
                foreach (var id in ids) { try { ws += System.Diagnostics.Process.GetProcessById(id).WorkingSet64; } catch { } }
                rows.Insert(0, new { name = "PCC window", cpu = 0.0, memoryMB = (int)(ws / 1048576) });
            }
        }
        catch { }
        return rows.ToArray();
    }

    object AutostartState() => new { supported = true, enabled = _autostart?.Enabled == true };

    static object LogJson(LogEntry e) => new { level = e.Level, message = e.Source == "app" ? e.Message : $"{e.Source}: {e.Message}", meta = (object?)null, timestamp = e.Time };

    // --- window.pcc: the island (Phase 1: today's trial island; full parity comes in Phase 2) ---

    void RegisterIslandCalls()
    {
        _bridge.Handle("islandConfigure", a =>
        {
            if (Bridge.Obj(a, 0) is JsonElement c)
            {
                _islandConfig = c.Clone();
                bool enabled = c.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                string pos = c.TryGetProperty("position", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "center";
                _app.Dispatcher.Invoke(() => ApplyIsland(enabled, pos));
            }
            return new { ok = true };
        });
        _bridge.Handle("islandState", a =>
        {
            if (a.Length > 0 && a[0].ValueKind == JsonValueKind.Object)
            {
                var s = a[0].Clone();
                _app.Dispatcher.BeginInvoke(new Action(() => _island?.SetToday(s)));
            }
            return (object?)null;
        });
        _bridge.Handle("islandSnooze", a =>
        {
            _app.Dispatcher.Invoke(() => Snooze(Bridge.Num(a, 0)));
            return new { snoozed = IsSnoozed };
        });
        _bridge.Handle("islandCelebrate", a => { _log.Info("island", "celebration (not drawn yet): " + Bridge.Str(a, 0)); return (object?)null; });
    }

    bool IsSnoozed => _snoozedUntil > DateTime.Now;

    void ApplyIsland(bool enabled, string position)
    {
        _islandEnabled = enabled;
        if (!enabled) { _island?.Close(); _island = null; return; }
        if (_island == null && _media != null)
        {
            _island = new IslandWindow(_media, _volume, _settings.Get("islandNotch", false), position);
            _island.OpenPccRequested += () => _dash?.ShowAndFocus();
            _island.ShapeChanged += notch => _settings.Set("islandNotch", notch);
            if (!IsSnoozed) _island.Show();
        }
        else _island?.SetPosition(position);
    }

    public void Snooze(double minutes)
    {
        _snoozeTimer?.Stop();
        _snoozedUntil = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : DateTime.MinValue;
        if (minutes > 0)
        {
            _island?.Hide();
            _log.Info("island", $"Island hidden for {minutes} minutes");
            _snoozeTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
            _snoozeTimer.Tick += (_, _) => Snooze(0);
            _snoozeTimer.Start();
        }
        else if (_islandEnabled) _island?.Show();
    }

    // --- Tray menu (the same choices as Electron PCC's) ---

    System.Collections.Generic.IEnumerable<Tray.Item> TrayMenu()
    {
        yield return new Tray.Action("Open PCC", () => _dash?.ShowAndFocus());
        yield return new Tray.Separator();
        if (_islandEnabled)
        {
            yield return IsSnoozed ? new Tray.Action("Show the island now", () => Snooze(0)) : new Tray.Action("Hide the island for an hour", () => Snooze(60));
            yield return new Tray.Separator();
        }
        string chosen = _settings.Get("perfChosen", "");
        yield return new Tray.Action("Performance", () => { }, Enabled: false);
        foreach (var (mode, label) in new[] { ("saver", "Battery saver"), ("balanced", "Balanced"), ("best", "Best quality") })
            yield return new Tray.Action(label, () => { _settings.Set("perfChosen", mode); _bridge.Emit("onIslandAction", new { type = "perf-mode", mode }); }, Checked: chosen == mode);
        yield return new Tray.Separator();
        yield return new Tray.Action("Check for Updates", () => { _dash?.ShowAndFocus(); _log.Info("app", "updates arrive in Phase 2"); });
        yield return new Tray.Separator();
        yield return new Tray.Action("Quit", Quit);
    }

    // --- For DevCommands ---
    public DashboardWindow? Dashboard => _dash;
    public IslandWindow? IslandWin => _island;
    public Log Logger => _log;
    public Bridge BridgeApi => _bridge;
    public Application App => _app;
    public void NotifyTest(string text) => _tray?.Notify("PCC", text);

    public void Quit()
    {
        _log.Info("app", "PCC quitting");
        _hotkey?.Dispose();
        _tray?.Dispose();
        _island?.Close();
        _dash?.Unload();
        _volume?.Dispose();
        _app.Shutdown();
    }
}
