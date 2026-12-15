// Runs the island: makes and closes its window(s) as Settings say (one per screen if chosen),
// hides them by the chosen rule (full-screen apps, maximised windows), shrinks them to a handle
// or a slim strip, hides them on request (snooze), counts time at the keyboard for the break
// nudge, shows pop-ups (volume, Caps Lock, Copied, mic, brightness, battery, Bluetooth), and
// passes the island's buttons on: music is handled here, the rest goes to the dashboard as
// onIslandAction (the same action objects as Electron PCC's island sends).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core;
using Pcc.Core.Island;

namespace Pcc.App.Island;

public sealed class IslandHost
{
    const int IdleResetSeconds = 5 * 60;     // this long away counts as a break taken
    static readonly TimeSpan NudgeShown = TimeSpan.FromMinutes(3);

    readonly MediaWatcher _media;
    internal readonly VolumeWatcher? _volume;
    readonly SettingsStore _settings;
    readonly Log _log;
    readonly Bridge _bridge;
    readonly Func<bool> _dashActive;
    readonly Action _showDash;
    readonly DispatcherTimer _activity;
    readonly List<IslandWindow> _wins = new();     // the main screen's first
    readonly HashSet<IslandWindow> _listening = new();
    SystemSignals? _signals;
    internal JsonElement _state;
    internal bool _hasState;
    internal IslandUpdate? _update;
    internal IslandNudge? _nudge;
    DateTime _nudgeUntil, _snoozedUntil;
    DispatcherTimer? _snoozeTimer;
    int _activeMinutes;
    IReadOnlyList<string> _micUse = [], _camUse = [];

    // Settings from the dashboard (islandConfigure)
    public bool Enabled { get; private set; }
    /// <summary>The new Skia island draws instead of the WPF windows (Host makes it).</summary>
    public bool NewEngine { get; private set; }
    public bool AllScreens => _allScreens;
    public string Position => _position;
    /// <summary>The hide rules for the new island: (hidden by a rule or snoozed, over PCC itself, desktop in front).</summary>
    public event Action<bool, bool, bool>? RulesChanged;
    /// <summary>The new island's mini rest is the slim 220 x 4 bar (a maximised window with the "slim" rule).</summary>
    public bool MiniSlim { get; private set; }
    bool _showMedia = true, _breaks = true, _allScreens;
    string _position = "center", _hide = "fullscreen";
    int _breakMinutes = 90;
    internal IslandOptions _opt = new();

    public Func<int, float[]?>? Bands { get; set; }
    public event Action<bool>? ListenWanted;
    /// <summary>The island's Download / Restart buttons for an update.</summary>
    public event Action<string>? UpdateAction;

    public IslandHost(MediaWatcher media, VolumeWatcher? volume, SettingsStore settings, Log log, Bridge bridge, Func<bool> dashActive, Action showDash)
    {
        _media = media; _volume = volume; _settings = settings; _log = log; _bridge = bridge; _dashActive = dashActive; _showDash = showDash;
        Foreground.Watch();
        Foreground.Changed += _ => { ApplyVisibility(); KeepOnTop(); };
        // Safety net: if an island window ever ends up hidden when nothing asked for it, bring it back.
        var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        guard.Tick += (_, _) =>
        {
            if (IsSnoozed) return;
            foreach (var w in _wins)
                if (!w.IsVisible) { _log.Warn("island", "the island was hidden without a reason; showing it again"); try { w.Show(); } catch { } }
            KeepOnTop();
        };
        guard.Start();
        _activity = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _activity.Tick += (_, _) => TrackActivity();
        _activity.Start();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(SyncScreens));
    }

    public IslandWindow? Window => _wins.FirstOrDefault();
    public bool IsSnoozed => _snoozedUntil > DateTime.Now;

    static string S(JsonElement c, string name, string fallback) => c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;
    static bool B(JsonElement c, string name, bool fallback) => c.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && fallback) : fallback;

    public void Configure(JsonElement c)
    {
        Enabled = B(c, "enabled", false);
        NewEngine = S(c, "engine", "classic") == "new";
        _showMedia = B(c, "media", true);
        _position = S(c, "position", "center") is "left" or "right" ? S(c, "position", "center") : "center";
        _hide = S(c, "hide", "fullscreen");
        _breaks = B(c, "breaks", true);
        _breakMinutes = c.TryGetProperty("breakMinutes", out var bm) && bm.ValueKind == JsonValueKind.Number ? Math.Clamp(bm.GetInt32(), 15, 600) : 90;
        _allScreens = B(c, "allScreens", false);
        string[] ignore = c.TryGetProperty("ignoreApps", out var ia) && ia.ValueKind == JsonValueKind.Array
            ? ia.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x != "").ToArray()
            : S(c, "ignoreApps", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _opt = new IslandOptions
        {
            Edge = S(c, "edge", "top") is "left" or "right" ? S(c, "edge", "top") : "top",
            HoverOnly = B(c, "hoverOnly", false),
            Blur = B(c, "blur", false),
            Lyrics = B(c, "lyrics", false),
            Progress = S(c, "progress", "line") is "wave" or "dots" or "glow" ? S(c, "progress", "line") : "line",
            IgnoreApps = ignore,
            Popups = B(c, "popups", true),
            Rest = S(c, "rest", "strip") == "line" ? "line" : "strip",
            Shots = B(c, "shots", true),
            Tabs = c.TryGetProperty("tabs", out var tb) && tb.ValueKind == JsonValueKind.Array
                ? tb.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
                : IslandOptions.DefaultTabs,
            Pet = S(c, "pet", "off") is "cat" or "dog" or "bunny" ? S(c, "pet", "off") : "off",
        };
        if (!_breaks) { _activeMinutes = 0; SetNudge(null); }
        if (_phone != null) _phone.RemoteAllowed = B(c, "phoneRemote", false);

        if (!Enabled)
        {
            foreach (var w in _wins.ToList()) w.Close();
            _wins.Clear();
            _signals?.Dispose(); _signals = null;
            return;
        }
        if (_signals == null)
        {
            try
            {
                _signals = new SystemSignals(System.Windows.Application.Current.Dispatcher, _log);
                _signals.Popped += p =>
                {
                    if (p.Kind == "brightness" && p.Value is double bv) foreach (var w in _wins) w.OnBrightness(bv);
                    if (_opt.Popups && !IsSnoozed) { foreach (var w in _wins) w.ShowPop(p); Popped?.Invoke(p); }
                };
                _signals.ClipboardChanged += () => Shelf?.OnClipboard();
                _signals.InUse += (mic, cam) => { _micUse = mic; _camUse = cam; foreach (var w in _wins) w.SetInUse(mic, cam); Call?.SetUse(mic, cam); };
            }
            catch (Exception ex) { _log.Warn("island", "pop-ups unavailable: " + ex.Message); }
        }
        Shelf?.WatchScreenshots(_opt.Shots && _opt.Tabs.Contains("shelf"));
        if (Shelf != null) Shelf.ClipboardOn = _opt.Tabs.Contains("clipboard");
        Notifications?.SetOn(_opt.Tabs.Contains("notifications"));
        Agents?.SetOn(_opt.Tabs.Contains("agents"));
        if (!_opt.Tabs.Contains("phone")) Phone?.Stop();   // no clipboard tab, no history kept
        SyncScreens();
        foreach (var w in _wins) { w.SetPosition(_position); w.SetOptions(_opt); w.ApplyTabs(); if (_hasState) w.SetState(Merge(_state)); }
        ApplyVisibility();
        OptionsChanged?.Invoke();
    }

    /// <summary>One window on the main screen, plus one on each other screen if chosen.</summary>
    IslandShelf? _shelf;
    /// <summary>The Shelf and Clipboard history, shared by every island.</summary>
    public IslandShelf? Shelf
    {
        get => _shelf;
        set
        {
            _shelf = value;
            if (value == null) return;
            AddTab(value);
            value.ScreenshotAdded += _ => { if (_opt.Popups && !IsSnoozed) ShowPopEverywhere(new Pop("shot", "", "Screenshot on the Shelf")); };
        }
    }

    // ===== Tabs drawn by feature modules =====

    readonly List<IIslandTab> _tabMods = new();

    /// <summary>Adds a feature's tab(s); the island shows them when they're switched on.</summary>
    public void AddTab(IIslandTab t)
    {
        _tabMods.Add(t);
        t.Changed += () => { foreach (var w in _wins) w.RefreshPage(); };
        foreach (var w in _wins) w.ApplyTabs();
    }

    IIslandTab? TabFor(string tab) => _tabMods.FirstOrDefault(m => m.Tabs.Contains(tab));

    internal bool TabShown(string tab) => tab switch
    {
        "music" or "messages" or "mail" or "today" or "controls" => true,   // these follow the dashboard's own settings
        _ => _opt.Tabs.Contains(tab) && TabFor(tab) != null,
    };

    IslandNotifications? _notes;
    public IslandNotifications? Notifications
    {
        get => _notes;
        set
        {
            _notes = value;
            if (value == null) return;
            AddTab(value);
            value.Changed += () => { foreach (var w in _wins) w.SetNoteBadge(value.Unseen > 0); };
            value.Arrived += n => { if (_opt.Popups && !IsSnoozed) foreach (var w in _wins) w.ShowPop(new Pop("notification", "", n.App + ": " + (n.Title != "" ? n.Title : n.Body))); };
        }
    }

    IslandPhone? _phone;
    public IslandPhone? Phone
    {
        get => _phone;
        set
        {
            _phone = value;
            if (value == null) return;
            AddTab(value);
            value.FilesReceived += files =>
            {
                Shelf?.Add(files);
                ShowPopEverywhere(new Pop("phone", "", "From your phone: " + System.IO.Path.GetFileName(files[0])));
            };
            value.RemoteChanged += on => { ShowPopEverywhere(new Pop("phone", "", on ? "Your phone is now a remote" : "Phone remote disconnected")); };
            value.TextReceived += text =>
            {
                try { System.Windows.Clipboard.SetText(text); } catch { }
                ShowPopEverywhere(new Pop("phone", "", "Text from your phone copied"));
            };
        }
    }

    IslandAgents? _agents;
    public IslandAgents? Agents
    {
        get => _agents;
        set
        {
            _agents = value;
            if (value == null) return;
            AddTab(value);
            value.Alert += (project, what) => { if (_opt.Popups && !IsSnoozed) ShowPopEverywhere(new Pop("agent", "", project + ": " + what)); };
        }
    }

    IslandCall? _call;
    public IslandCall? Call
    {
        get => _call;
        set
        {
            _call = value;
            if (value == null) return;
            AddTab(value);
            value.SetUse(_micUse, _camUse);
            value.Meeting = CurrentClass;
            value.CallChanged += app => { if (app != null && _opt.Popups && _opt.Tabs.Contains("call") && !IsSnoozed) ShowPopEverywhere(new Pop("mic", "", "Call started · " + app)); };
        }
    }

    /// <summary>The class going on right now (from the timetable the dashboard sends), for the Call tab's meeting clock.</summary>
    (string, DateTime)? CurrentClass()
    {
        if (!_hasState || !_state.TryGetProperty("classes", out var cl) || cl.ValueKind != JsonValueKind.Array) return null;
        long now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        foreach (var c in cl.EnumerateArray())
        {
            if (!c.TryGetProperty("start", out var st) || !c.TryGetProperty("end", out var en) || !st.TryGetInt64(out var s0) || !en.TryGetInt64(out var e0)) continue;
            if (s0 <= now && now < e0)
                return (c.TryGetProperty("subject", out var sj) ? sj.GetString() ?? "Class" : "Class", DateTimeOffset.FromUnixTimeMilliseconds(e0).LocalDateTime);
        }
        return null;
    }

    IslandWeb? _web;
    public IslandWeb? Web { get => _web; set { _web = value; if (value != null) AddTab(value); } }

    IslandLauncher? _launcher;
    public IslandLauncher? Launcher { get => _launcher; set { _launcher = value; if (value != null) AddTab(value); } }

    IslandReminders? _reminders;
    /// <summary>Reminders from the Remind box, shared by every island.</summary>
    public IslandReminders? Reminders
    {
        get => _reminders;
        set
        {
            _reminders = value;
            if (value == null) return;
            value.Changed += () => { foreach (var w in _wins) w.RefreshPage(); };
            value.Due += r => { ShowPopEverywhere(new Pop("reminder", "", r.Text)); };
        }
    }

    void SyncScreens()
    {
        if (!Enabled) return;
        if (NewEngine) { foreach (var w in _wins.ToList()) { SetListening(w, false); w.Close(); } _wins.Clear(); return; }
        var screens = Monitors.All();
        var wanted = new List<string?> { null };
        if (_allScreens) wanted.AddRange(screens.Where(m => !m.Primary).Select(m => (string?)m.Key));
        foreach (var w in _wins.Where(w => !wanted.Contains(w.ScreenKey)).ToList()) { _wins.Remove(w); w.Close(); }
        foreach (var key in wanted.Where(k => _wins.All(w => w.ScreenKey != k)))
        {
            var w = new IslandWindow(_media, _volume, _settings.Get("islandNotch", false), _position, _settings.Get("islandTab", ""), key);
            w.OpenPccRequested += _showDash;
            w.ShapeChanged += notch => { _settings.Set("islandNotch", notch); foreach (var o in _wins) if (o != w) o.SetNotch(notch); };
            w.TabChanged += tab => _settings.Set("islandTab", tab);
            w.ActionRequested += OnAction;
            w.Reminders = Reminders;
            w.ExtraKey = tab => TabFor(tab)?.Key(tab) ?? "";
            w.ExtraBuild = (tab, body) => TabFor(tab)?.Build(tab, w, body);
            w.TabShown = TabShown;
            w.FilesDropped += files => { if (w.CurrentTab == "launcher" && Launcher != null) Launcher.PinPaths(files); else Shelf?.Add(files); };
            w.Bands = n => Bands?.Invoke(n);
            w.ListenWanted += on => SetListening(w, on);
            w.Closed += (_, _) => SetListening(w, false);
            w.SetOptions(_opt);
            if (_hasState) w.SetState(Merge(_state));
            w.SetUpdate(_update);
            w.SetNudge(_nudge);
            w.SetInUse(_micUse, _camUse);
            if (key == null) _wins.Insert(0, w); else _wins.Add(w);
            if (!IsSnoozed) w.Show();
        }
    }

    void SetListening(IslandWindow w, bool on)
    {
        bool before = _listening.Count > 0;
        if (on) _listening.Add(w); else _listening.Remove(w);
        bool after = _listening.Count > 0;
        if (before != after) ListenWanted?.Invoke(after);
    }

    // The "media" switch rides along with the snapshot, so the island knows whether to show music.
    JsonElement Merge(JsonElement state)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(state.GetRawText())!.AsObject();
        node["media"] = _showMedia;
        return JsonDocument.Parse(node.ToJsonString()).RootElement;
    }

    public void SetState(JsonElement state)
    {
        _state = state.Clone(); _hasState = true;
        var merged = Merge(_state);
        foreach (var w in _wins) w.SetState(merged);
        StateChanged?.Invoke(merged);
    }

    /// <summary>The dashboard's island state, merged (for the new Skia island).</summary>
    public event Action<JsonElement>? StateChanged;
    public event Action? OptionsChanged;
    /// <summary>A system pop-up (brightness, caps lock...) while pop-ups are on and not snoozed (for the new island).</summary>
    public event Action<Pop>? Popped;
    /// <summary>A pop-up on the old island windows and the new island alike.</summary>
    void ShowPopEverywhere(Pop p) { foreach (var w in _wins) w.ShowPop(p); Popped?.Invoke(p); }
    public bool PopupsOn => _opt.Popups && !IsSnoozed;
    public IslandOptions Options => _opt;
    public JsonElement? State => _hasState ? Merge(_state) : null;
    public bool Notch => _settings.Get("islandNotch", false);

    public void SetUpdate(IslandUpdate? update) { _update = update; foreach (var w in _wins) w.SetUpdate(update); StateChanged?.Invoke(Merge(_state)); }
    public IslandUpdate? Update => _update;
    public IslandNudge? Nudge => _nudge;

    public void Celebrate(string kind)
    {
        if (IsSnoozed) return;
        foreach (var w in _wins) w.Celebrate(kind is "party" or "dance" ? kind : "confetti");
    }

    /// <summary>Charger and battery moments, as pop-ups.</summary>
    public void Power(string type)
    {
        if (!_opt.Popups || IsSnoozed) return;
        var (_, pct, _) = LookFeatures.Battery();
        var pop = type switch
        {
            "charger-in" => new Pop("battery", "", "Charging", pct / 100.0, pct + "%"),
            "charger-out" => new Pop("battery", "", "On battery", pct / 100.0, pct + "%"),
            "battery-low" => new Pop("battery", "", "Battery low", null, pct + "%"),
            "battery-full" => new Pop("battery", "", "Battery full", null, "100%"),
            _ => null,
        };
        if (pop != null) foreach (var w in _wins) w.ShowPop(pop);
    }

    // --- hiding ---

    bool _lastHide;
    DateTime _lastBuriedLog;

    /// <summary>Asked about once a second and when the front window changes: put the new island back on top.</summary>
    public event Action? TopWanted;

    void KeepOnTop()
    {
        TopWanted?.Invoke();
        foreach (var w in _wins)
            if (w.KeepOnTop() && DateTime.Now - _lastBuriedLog > TimeSpan.FromMinutes(1))
            {
                _lastBuriedLog = DateTime.Now;
                _log.Info("island", $"was pushed under other windows ({Pcc.App.Platform.Foreground.FrontClass()} in front); put back on top");
            }
    }

    void ApplyVisibility()
    {
        string front = Foreground.Current;
        bool hide = (_hide is "fullscreen" or "shrink" or "slim" && front == "fullscreen") || (_hide == "maximized" && front is "fullscreen" or "maximized");
        if (NewEngine && !(front == "self" && !_dashActive()))
        {
            bool shrink = _hide is "shrink" or "slim" && front == "maximized";
            MiniSlim = _hide == "slim" && shrink;
            RulesChanged?.Invoke(hide || IsSnoozed, front == "self" || shrink, front == "desktop");
        }
        if (_wins.Count == 0) return;
        if (hide != _lastHide) { _lastHide = hide; _log.Info("island", hide ? $"hiding: {front} window in front ({Pcc.App.Platform.Foreground.FrontClass()})" : "showing again"); }
        // Over PCC itself it's just a handle: everything it shows is in the app anyway,
        // and a full island would sit on PCC's own buttons. (The island itself in front doesn't count.)
        bool overSelf = front == "self" && _dashActive();
        bool islandFront = front == "self" && !overSelf;
        foreach (var w in _wins)
        {
            if (!islandFront)
            {
                bool shrinkHere = _hide is "shrink" or "slim" && front == "maximized";
                w.SetMini(overSelf || shrinkHere, _hide == "slim" && shrinkHere && !overSelf ? "slim" : "handle");
            }
            w.SetHiddenByRule(hide);
            if (!islandFront) w.SetDesktop(front == "desktop");
        }
    }

    public void Snooze(double minutes)
    {
        _snoozeTimer?.Stop();
        _snoozedUntil = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : DateTime.MinValue;
        if (minutes > 0)
        {
            foreach (var w in _wins) { w.CloseIsland(); w.Hide(); }
            _log.Info("island", $"Island hidden for {minutes} minutes");
            _snoozeTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
            _snoozeTimer.Tick += (_, _) => Snooze(0);
            _snoozeTimer.Start();
        }
        else if (Enabled) foreach (var w in _wins) w.Show();
        ApplyVisibility();
    }

    // --- the break nudge: once a minute, count it as "in use" if the keyboard or mouse moved within the last minute ---

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);

    public static double IdleSeconds()
    {
        var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0 : 0;
    }

    void TrackActivity()
    {
        if (!Enabled || !_breaks) { _activeMinutes = 0; return; }
        double idle = IdleSeconds();
        if (idle >= IdleResetSeconds) _activeMinutes = 0;
        else if (idle < 60) _activeMinutes++;
        if (_nudge != null && DateTime.Now > _nudgeUntil) SetNudge(null);
        if (_activeMinutes >= _breakMinutes)
        {
            _activeMinutes = 0;
            _nudgeUntil = DateTime.Now + NudgeShown;
            SetNudge(new IslandNudge(_breakMinutes));
        }
    }

    /// <summary>Shows (or clears) the break nudge. Also used by DevCommands to test it.</summary>
    public void SetNudge(IslandNudge? n) { _nudge = n; foreach (var w in _wins) w.SetNudge(n); if (_hasState) StateChanged?.Invoke(Merge(_state)); }

    // --- buttons ---

    internal void OnAction(object action)
    {
        var a = JsonSerializer.SerializeToElement(action);
        string type = S(a, "type", "");
        switch (type)
        {
            case "media":
                switch (S(a, "command", "")) { case "prev": _media.Previous(); break; case "next": _media.Next(); break; default: _media.Toggle(); break; }
                return;
            case "update-download": case "update-install": UpdateAction?.Invoke(type); return;
            case "dismiss-nudge": SetNudge(null); return;
            case "snooze": Snooze(double.TryParse(S(a, "minutes", "60"), out var m) ? m : 60); return;
            case "open": _showDash(); break;
        }
        // Everything else (timer, quick notes, messages, workspaces, eggs) is the dashboard's to carry out.
        _bridge.Emit("onIslandAction", action);
    }

    public void Close()
    {
        _activity.Stop();
        foreach (var w in _wins) w.Close();
        _wins.Clear();
        _signals?.Dispose();
    }
}
