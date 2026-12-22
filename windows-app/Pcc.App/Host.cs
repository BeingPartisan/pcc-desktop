// The running PCC: owns the tray, the shortcut, the island and the dashboard window, and
// answers the dashboard's window.pcc calls that belong to the app itself. Feature groups
// (sync, mail, campus...) get their own files as they are built; until then Defaults.cs
// gives every call a safe answer.
using System;
using System.Collections.Generic;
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
using Pcc.Core.Data;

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
    IslandHost? _island;
    Pcc.App.Taskbar.TaskbarHost? _taskbar;
    MediaWatcher? _media;
    public MediaWatcher? Media => _media;
    VolumeWatcher? _volume;
    RelayFeatures? _relay;
    Pcc.App.Island.Deck? _deck;
    internal Pcc.App.Island.Deck? DeckCtl => _deck;
    MailCampusFeatures? _mailCampus;
    DataFeatures? _data;
    LookFeatures? _look;
    LauncherFeatures? _launcher;
    UpdateFeatures? _updates;
    WallpaperFeatures? _wall;
    public WallpaperFeatures? Wall => _wall;
    public string DataDir => _paths.Data;
    SettingsStore? _config;
    JsonElement? _islandConfig;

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
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { _log.Error("app", "crash: " + e.ExceptionObject); try { _taskbar?.Close(); } catch { } };

        ImportFromElectron();
        RegisterAppCalls();
        _relay = new RelayFeatures(_paths, _log, _bridge, testCopy: !_paths.IsDefault || _options.Dev);
        _config = new SettingsStore(_paths.File("pcc-config.json"));   // same shape as Electron's pcc-config.json
        _mailCampus = new MailCampusFeatures(_paths, _config, _log, _bridge, () => _dash);
        _data = new DataFeatures(_paths, _config, _log, _bridge, () => _settings.Get("hotkey", DefaultHotkey), RestoreHotkey, () => _dash);
        _look = new LookFeatures(_paths, _log, _bridge, () => _dash, name => { if (_tray != null) _tray.Tooltip = name; });
        _look.DarkChanged += dark => _dash?.SetDark(dark);
        _launcher = new LauncherFeatures(_paths, _config, _log, _bridge, () => _dash);
        _updates = new UpdateFeatures(_log, _bridge, _app.Dispatcher, () => _dash is not { IsVisible: true } || _dash.WindowState == WindowState.Minimized,
            (title, body, _) => _tray?.Notify(title, body, () => _dash?.ShowAndFocus()));
        bool downloading = false;
        _updates.IslandUpdate += u =>
        {
            _island?.SetUpdate(u);
            // While an update downloads, the island's Calypso fills toward a full moon; done = it settles.
            if (u?.State == "downloading") { downloading = true; _island?.SetBusy($"Downloading PCC {u.Version}", (float)Math.Clamp(u.Percent / 100, 0, 1)); }
            else if (downloading) { downloading = false; _island?.SetBusy("", null); }
        };
        _updates.Quitting += Quit;
        RegisterIslandCalls();

        _tray = new Tray(_paths.IsDefault ? "PCC" : "PCC (test copy)", TrayMenu, LookFeatures.SystemIsDark());
        _tray.Clicked += () => _dash?.Toggle();

        _hotkey = new Hotkey();
        _hotkey.Pressed += () => _dash?.Toggle();
        var key = _settings.Get("hotkey", DefaultHotkey);
        if (!_hotkey.Register(key)) _log.Warn("app", $"shortcut {key} is taken by another app");

        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PCC.exe");
        _autostart = _paths.IsDefault
            ? new Autostart("PCC", exe)
            : new Autostart("PCC test " + _paths.InstanceKey, exe, $"--data \"{_paths.Data}\"");

        // "Start with Windows" is on by default: switched on once, on the first start (later choices stick).
        if (_paths.IsDefault && !_settings.Get("autostartDefaulted", false))
        {
            _autostart.Set(true);
            _settings.Set("autostartDefaulted", true);
        }

        // Replacing Electron PCC when it asked to be (it installed this copy itself): see Platform/ElectronTakeover.cs.
        string? oldPcc = _paths.IsDefault ? AppPaths.ElectronData : _options.ImportFrom;
        if (ElectronTakeover.Asked(oldPcc))
            ElectronTakeover.Start(oldPcc!, dryRun: !_paths.IsDefault, _autostart, _log, said =>
            {
                if (said != null) _app.Dispatcher.BeginInvoke(new Action(() => _tray?.Notify("PCC 3.0", said, () => _dash?.ShowAndFocus())));
            });

        _single.Asked += msg => _app.Dispatcher.BeginInvoke(new Action(() => { if (msg == "show") _dash?.ShowAndFocus(); }));

        // The island's helpers (what's playing, the volume) start with the app.
        _media = new MediaWatcher();
        try { _volume = new VolumeWatcher(); } catch (Exception ex) { _log.Warn("island", "no volume control: " + ex.Message); }
        try { await _media.StartAsync(); } catch (Exception ex) { _log.Warn("island", "no media sessions: " + ex.Message); }
        _island = new IslandHost(_media, _volume, _settings, _log, _bridge, () => _dash is { IsActive: true }, () => _dash?.ShowAndFocus())
        {
            Shelf = new IslandShelf(_paths.File("shelf.json"), _log, _paths.File("snippets.dat"), _paths.File("clip-pins.dat")),
            Reminders = new IslandReminders(_paths.File("reminders.dat"), _log),
            Launcher = new IslandLauncher(_paths.File("launcher.json"), _log),
            Notifications = new IslandNotifications(_log),
            Call = new IslandCall(_log),
            Agents = new IslandAgents(_log, _options.Dev ? 47824 : 47823),
            Web = new IslandWeb(_paths.File("web-sites.json"), _paths.File("web-drawer"), _paths.File("web-icons"), _log),
        };
        _island.Phone = new IslandPhone(_log, _options.Dev ? 47831 : 47830, _paths.File("phone-inbox"), () => _island?.Shelf?.Files ?? []);
        if (_relay != null)
            _deck = new Pcc.App.Island.Deck(_log, _relay.Sync, _media, _options.Dev ? 47833 : 47832, () => _island?.DeckAllowed ?? false,
                SendToPhone, text => _island?.DeckNotice(text), a => _bridge.Emit("onIslandAction", a),
                () => _app.Dispatcher.Invoke(() => { var ph = _island?.Phone; if (ph == null) return null; ph.Start(); return ph.Sharing ? ph.Url : null; }));
        _island.UpdateAction += type => _updates?.FromIsland(type);
        _island.Reminders!.Due += r => _tray?.Notify("Reminder", r.Text, () => _dash?.ShowAndFocus());
        // The island's bars and music look hear the system sound only while they need it.
        if (_look != null) _look.PowerMoment += type => { _island?.Power(type); if (type.StartsWith("charger")) _wall?.SetPerf(JsonSerializer.SerializeToElement(PerfProfile())); };
        // Desktop mode and the music visualiser (nothing runs until one is switched on).
        _wall = new WallpaperFeatures(_paths, _log, _bridge, _media, _ => JsonSerializer.Serialize(PerfProfile())) { Dev = _options.Dev, Store = _settings, Owner = () => _dash };
        if (_islandConfig is JsonElement earlyViz) _wall.ConfigureVisualizer(earlyViz);
        if (_updates != null) _updates.Status += s => _wall?.SetUpdate(s);
        _taskbar = new Pcc.App.Taskbar.TaskbarHost(_log, _settings, _paths.File("taskbar.json"), () => _volume == null ? null : (_volume.Volume, _volume.Muted));
        _island.RulesChanged += (hidden, mini, desktop) => { foreach (var s in _skia.Values) s.SetRules(hidden, mini, desktop); };
        _island.TopWanted += () => { foreach (var s in _skia.Values) s.Overlay.KeepOnTop(); };
        _wall.DesktopEditing += on => { foreach (var s in _skia.Values) s.StepAside(on); };
        // A screen plugged in, removed or rescaled: put the islands back where they belong.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => _app.Dispatcher.BeginInvoke(new Action(SyncNewIsland));
        if (_islandConfig is JsonElement early) { _island.Configure(early); _taskbar.Configure(TaskbarPart(early)); SyncNewIsland(); }

        // The dashboard loads straight away (hidden when starting with Windows), like Electron PCC,
        // because it still does the thinking for the island and sync.
        _dash = new DashboardWindow(_paths, _bridge, _log, _settings, _options.Dev) { ImportFile = PendingStorageFile, Files = _look.Files };
        _dash.PageLoaded += () => _ = FinishImport();
        if (!_options.Hidden) _dash.Show();
        else { _dash.WindowState = WindowState.Minimized; _dash.ShowInTaskbar = false; _dash.Show(); _dash.Hide(); _dash.ShowInTaskbar = true; _dash.WindowState = WindowState.Normal; }
        try { await _dash.Load(); }
        catch (Exception ex)
        {
            _log.Error("dashboard", "WebView2 failed: " + ex.Message);
            MessageBox.Show("PCC needs Microsoft Edge WebView2, which comes with Windows 11. It couldn't start:\n\n" + ex.Message, "PCC", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        _updates?.Start();
        if (_options.Dev) DevCommands.Watch(_paths, this);
    }

    // --- window.pcc: the app itself ---

    void RegisterAppCalls()
    {
        _bridge.Handle("getAppVersion", _ => Version);
        _bridge.Handle("isDevDevice", _ => _paths.KeyFile("pcc-broadcast-key.pem") != null);
        // The tray menu's colours: bg, ink, muted, accent, line (#rrggbb) and "dark"/"light".
        _bridge.Handle("setTrayLook", a =>
        {
            try
            {
                System.Drawing.Color C(int i) => System.Drawing.ColorTranslator.FromHtml(Bridge.Str(a, i));
                var look = new Tray.Look(C(0), C(1), C(2), C(3), C(4), Bridge.Str(a, 5) != "light");
                _app.Dispatcher.BeginInvoke(new Action(() => _tray?.SetLook(look)));
                return new { ok = true };
            }
            catch (Exception ex) { return new { ok = false, error = ex.Message }; }
        });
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
            var profile = PerfProfile();
            _wall?.SetPerf(JsonSerializer.SerializeToElement(profile));
            return profile;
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
    // CPU is the share of the whole PC (all cores) since the last call, like Task Manager.
    readonly System.Collections.Generic.Dictionary<int, TimeSpan> _perfCpu = new();
    DateTime _perfAt = DateTime.MinValue;

    object[] PerfUsage()
    {
        var now = DateTime.UtcNow;
        double secs = _perfAt == DateTime.MinValue ? 0 : (now - _perfAt).TotalSeconds;
        _perfAt = now;
        var seen = new System.Collections.Generic.HashSet<int>();
        double Cpu(System.Diagnostics.Process p)
        {
            try
            {
                var t = p.TotalProcessorTime; seen.Add(p.Id);
                double v = 0;
                if (secs > 0.2 && _perfCpu.TryGetValue(p.Id, out var was))
                    v = Math.Max(0, (t - was).TotalSeconds / secs / Environment.ProcessorCount * 100);
                _perfCpu[p.Id] = t;
                return v;
            }
            catch { return 0; }
        }
        var me = System.Diagnostics.Process.GetCurrentProcess();
        var rows = new System.Collections.Generic.List<object> { new { name = "Island", cpu = Math.Round(Cpu(me), 1), memoryMB = (int)(me.WorkingSet64 / 1048576) } };
        try
        {
            if (_dash?.WebProcessIds() is { } ids)
            {
                long ws = 0; double cpu = 0;
                foreach (var id in ids) { try { var p = System.Diagnostics.Process.GetProcessById(id); ws += p.WorkingSet64; cpu += Cpu(p); } catch { } }
                rows.Insert(0, new { name = "PCC window", cpu = Math.Round(cpu, 1), memoryMB = (int)(ws / 1048576) });
            }
        }
        catch { }
        foreach (var k in new System.Collections.Generic.List<int>(_perfCpu.Keys)) if (!seen.Contains(k)) _perfCpu.Remove(k);
        return rows.ToArray();
    }

    object AutostartState() => new { supported = true, enabled = _autostart?.Enabled == true };

    static object LogJson(LogEntry e) => new { level = e.Level, message = e.Source == "app" ? e.Message : $"{e.Source}: {e.Message}", meta = (object?)null, timestamp = e.Time };

    // --- window.pcc: the island ---

    static JsonElement? TaskbarPart(JsonElement c) => c.TryGetProperty("taskbar", out var t) && t.ValueKind == JsonValueKind.Object ? t : null;

    void RegisterIslandCalls()
    {
        _bridge.Handle("islandConfigure", a =>
        {
            if (Bridge.Obj(a, 0) is JsonElement c)
            {
                var cfg = c.Clone();
                _islandConfig = cfg;
                _app.Dispatcher.Invoke(() => { _island?.Configure(cfg); _taskbar?.Configure(TaskbarPart(cfg)); SyncNewIsland(); });
                _wall?.ConfigureVisualizer(cfg);
            }
            return new { ok = true };
        });
        _bridge.Handle("islandState", a =>
        {
            if (a.Length > 0 && a[0].ValueKind == JsonValueKind.Object)
            {
                var s = a[0].Clone();
                _app.Dispatcher.BeginInvoke(new Action(() => _island?.SetState(s)));
                if (s.TryGetProperty("accent", out var ac) && ac.ValueKind == JsonValueKind.String) { _wall?.SetAccent(ac.GetString()); var hex = ac.GetString(); _app.Dispatcher.BeginInvoke(new Action(() => _taskbar?.SetAccent(hex))); }
            }
            return (object?)null;
        });
        // islandBusy(text, progress?): the island's busy pill with the thinking Calypso; islandBusy('') when done.
        _bridge.Handle("islandBusy", a => { _island?.SetBusy(Bridge.Str(a, 0), Bridge.Obj(a, 1) is JsonElement p && p.TryGetDouble(out var v) ? (float)Math.Clamp(v, 0, 1) : null); return true; });
        _bridge.Handle("islandSnooze", a =>
        {
            _app.Dispatcher.Invoke(() => Snooze(Bridge.Num(a, 0)));
            return new { snoozed = IsSnoozed };
        });
        _bridge.Handle("islandCelebrate", a =>
        {
            string kind = Bridge.Str(a, 0) ?? "confetti";
            _app.Dispatcher.BeginInvoke(new Action(() => _island?.Celebrate(kind)));
            return (object?)null;
        });
    }

    bool IsSnoozed => _island?.IsSnoozed == true;
    public void Snooze(double minutes) => _island?.Snooze(minutes);

    // --- Tray menu (the same choices as Electron PCC's) ---

    System.Collections.Generic.IEnumerable<Tray.Item> TrayMenu()
    {
        yield return new Tray.Action("Open PCC", () => _dash?.ShowAndFocus());
        yield return new Tray.Separator();
        if (_island?.Enabled == true)
        {
            yield return IsSnoozed ? new Tray.Action("Show the island now", () => Snooze(0)) : new Tray.Action("Hide the island for an hour", () => Snooze(60));
            yield return new Tray.Separator();
        }
        if (_taskbar?.On == true)
        {
            yield return new Tray.Action("Bring back the Windows taskbar", () => { _taskbar?.Emergency(); _bridge.Emit("onIslandAction", new { type = "taskbar-off" }); });
            yield return new Tray.Separator();
        }
        string chosen = _settings.Get("perfChosen", "");
        yield return new Tray.Action("Performance", () => { }, Enabled: false);
        foreach (var (mode, label) in new[] { ("saver", "Battery saver"), ("balanced", "Balanced"), ("best", "Best quality") })
            yield return new Tray.Action(label, () => { _settings.Set("perfChosen", mode); _bridge.Emit("onIslandAction", new { type = "perf-mode", mode }); }, Checked: chosen == mode);
        yield return new Tray.Separator();
        yield return new Tray.Action("Check for Updates", () => { _dash?.ShowAndFocus(); _updates?.Check(true); });
        yield return new Tray.Separator();
        yield return new Tray.Action("Quit", Quit);
    }

    // --- For DevCommands ---
    public DashboardWindow? Dashboard => _dash;
    public IslandHost? IslandCtl => _island;

    /// <summary>
    /// Send to phone (the Shelf): each file goes to your linked phones. Up to 2 MB through the relay,
    /// encrypted; bigger ones over your Wi-Fi from the island's phone server. Returns what to show.
    /// </summary>
    public async Task<string> SendToPhone(string[] paths)
    {
        if (_relay is not { } r) return "Sync isn't running.";
        if (r.Sync.Code == "") return "Link your phone first: Settings › Sync devices.";
        var files = paths.Where(File.Exists).ToArray();
        if (files.Length == 0) return paths.Any(Directory.Exists) ? "Folders can't go to your phone, only files." : "Nothing to send.";
        int sent = 0; string? problem = null;
        foreach (var f in files)
        {
            try
            {
                string? lan = null;
                if (new FileInfo(f).Length > Pcc.Core.Relay.SyncService.RelayFileLimit)
                {
                    lan = _island?.Phone?.Offer(f);
                    if (lan == null) { problem = "Over 2 MB needs your phone on the same Wi-Fi" + (_island?.Phone?.Problem is { Length: > 0 } why ? ": " + why : "."); continue; }
                }
                await r.Sync.SendFile(f, lan);
                sent++;
            }
            catch (Exception ex)
            {
                _log.Warn("sync", "send to phone: " + ex.Message);
                problem = ex.Message.Contains("429") ? "The relay's had enough for today. Try again later, or use the same Wi-Fi."
                    : ex is InvalidOperationException or FileNotFoundException ? ex.Message : "Couldn't reach the relay. Check your internet.";
            }
        }
        if (sent == 0) return problem ?? "Nothing was sent.";
        string done = sent == 1 ? "Sent to your phone." : $"Sent {sent} files to your phone.";
        return problem != null ? done + " " + problem : done + " Photos and PDFs work best.";
    }

    // ---- The new Skia island (Settings > Island > New island): one per screen, replacing the WPF windows ----
    readonly Dictionary<string, Pcc.App.Island2.SkiaIsland> _skia = new();
    internal IEnumerable<Pcc.App.Island2.SkiaIsland> NewIslands => _skia.Values;

    void SyncNewIsland()
    {
        if (_island == null || _media == null) return;
        var screens = Pcc.App.Platform.Monitors.All();
        var wanted = new Dictionary<string, Pcc.App.Platform.Monitor?>();
        if (_island.Enabled)
        {
            wanted[""] = null;
            if (_island.AllScreens) foreach (var m in screens.Where(m => !m.Primary)) wanted[m.Key] = m;
        }
        foreach (var key in _skia.Keys.Where(k => !wanted.ContainsKey(k)).ToList()) { _skia[key].Dispose(); _skia.Remove(key); }
        foreach (var (key, screen) in wanted)
        {
            if (!_skia.TryGetValue(key, out var isl))
            {
                try
                {
                    isl = new Pcc.App.Island2.SkiaIsland(this, _media, Pcc.App.Island2.TabSet.Make);
                    isl.Overlay.Failed += e => _log.Warn("island", "new island: " + e);
                    _skia[key] = isl;
                    _log.Info("island", "new island on " + (screen == null ? "the main screen" : key));
                }
                catch (Exception ex) { _log.Warn("island", "new island could not start: " + ex.Message); continue; }
            }
            isl.PlaceOn(screen, _island.Position, _island.Options.Edge);
        }
    }
    internal Pcc.App.Taskbar.TaskbarHost? TaskbarCtl => _taskbar;
    public Log Logger => _log;
    public Bridge BridgeApi => _bridge;
    public Application App => _app;
    public void NotifyTest(string text) => _tray?.Notify("PCC", text);
    /// <summary>Dev only: opens the tray menu, saves a picture of it, closes it.</summary>
    public async System.Threading.Tasks.Task TrayShot(string path)
    {
        if (_tray == null) return;
        var r = _tray.OpenForTest(new System.Drawing.Point(400, 300));
        await System.Threading.Tasks.Task.Delay(700);
        r = _tray.MenuBounds; r.Inflate(24, 24);
        using (var bmp = new System.Drawing.Bitmap(r.Width, r.Height))
        {
            using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        _tray.CloseMenu();
    }

    // --- Moving across from Electron PCC (once, on the first start) ---
    string PendingStorageFile => _paths.File("electron-import-dashboard.json");
    string[] _importMissed = [];

    void ImportFromElectron()
    {
        // A test copy only imports from a folder it's pointed at; the real copy from Electron PCC's own.
        string? from = _paths.IsDefault ? AppPaths.ElectronData : _options.ImportFrom;
        if (!ElectronImport.Due(_paths, from)) return;
        try
        {
            var r = ElectronImport.Run(from!, _paths, _log, b =>
            {
                try { return System.Security.Cryptography.ProtectedData.Unprotect(b, null, System.Security.Cryptography.DataProtectionScope.CurrentUser); }
                catch { return null; }
            });
            if (r.Hotkey != null && Hotkey.TryParse(r.Hotkey, out _, out _)) _settings.Set("hotkey", r.Hotkey);
            if (r.SyncCode != null)
            {
                // Straight into native PCC's own encryption; sync.json was just written by the import.
                var file = _paths.File("sync.json");
                var o = (File.Exists(file) ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) as System.Text.Json.Nodes.JsonObject : null) ?? new();
                o["codeProtected"] = Secrets.Protect(r.SyncCode, "PCC sync code");
                File.WriteAllText(file, o.ToJsonString());
            }
            if (r.MailPassword != null) new Secrets.FileSecret(_paths.File("mail-password.dpapi"), "PCC mail app password").Save(r.MailPassword);
            // The dashboard's data goes in when the page first opens (see DashboardWindow.ImportScript).
            if (r.Storage != null) File.WriteAllText(PendingStorageFile, JsonSerializer.Serialize(r.Storage));
            _importMissed = r.Missed.ToArray();
            ElectronImport.Mark(_paths, from!, r);
        }
        catch (Exception ex) { _log.Error("import", "moving across from Electron PCC failed: " + ex.Message); }
    }

    /// <summary>After the page has loaded: once it has the imported data, the waiting copy is deleted.</summary>
    async Task FinishImport()
    {
        if (_dash == null || !File.Exists(PendingStorageFile)) return;
        if (await _dash.Eval("localStorage.getItem('__importedFromElectron')") is var v && v != "null" && !v.StartsWith("ERROR"))
        {
            try { File.Delete(PendingStorageFile); } catch { }
            _log.Info("import", "dashboard data is in");
            if (_importMissed.Length > 0)
                await _dash.Eval("typeof showToast === 'function' && showToast(" + JsonSerializer.Serialize(
                    "Moved across from the old PCC. Couldn't bring: " + string.Join(", ", _importMissed) + ". Set those again in Settings.") + ")");
        }
    }

    /// <summary>A shortcut from a backup or from Electron PCC: saved, and used now if PCC is running.</summary>
    public void RestoreHotkey(string accelerator)
    {
        if (!Hotkey.TryParse(accelerator, out _, out _)) return;
        _settings.Set("hotkey", accelerator);
        _app.Dispatcher.Invoke(() => { if (_hotkey != null && !_hotkey.Register(accelerator)) _log.Warn("app", $"shortcut {accelerator} is taken by another app"); });
    }

    public void Quit()
    {
        _log.Info("app", "PCC quitting");
        _deck?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _island?.Close();
        foreach (var s in _skia.Values) s.Dispose();
        _skia.Clear();
        _taskbar?.Close();
        _dash?.Unload();
        _volume?.Dispose();
        _relay?.Dispose();
        _look?.Dispose();
        _updates?.Dispose();
        Island.NightLight.Stop();
        _wall?.Dispose();
        Pcc.App.Audio.AudioTap.Shared.Dispose();
        _app.Shutdown();
    }
}
