// Desktop mode: PCC's cards drawn on the desktop itself (renderer/desktop), one board per screen.
// Each board is a see-through window the size of its screen that joins the wallpaper layer (Embed),
// so it sits above the wallpaper picture and below the desktop icons: the icons stay on top and
// clickable, and every other window covers it. It never takes clicks.
//
// Editing the layout (right-click the island, or Settings): every board comes out of the wallpaper,
// floats over everything and takes clicks and keys, so its cards can be dragged, resized, added and
// removed. Done puts them back. Each screen keeps its own cards, saved in this PC's settings
// ("desktopBoards": screen key -> cards, positions in the page's 24 x 16 grid).
//
// Nothing is read or sent while a maximised or full-screen window covers the desktop.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class DesktopMode : IDisposable
{
    // Joining the wallpaper can fail right after sign-in (Explorer isn't ready yet): try again a few times.
    const int EmbedRetries = 8;
    static readonly TimeSpan EmbedRetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan WallpaperEvery = TimeSpan.FromMinutes(1);
    const string BoardsKey = "desktopBoards";
    const string PhotoHost = "desk-photos.pcc";
    static readonly string[] PhotoTypes = { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp" };
    const int MaxPhotos = 60, MaxCards = 120;

    sealed class Board
    {
        public string Key = "", Name = "";
        public bool Primary;
        public ScreenInfo Screen;
        public WebLayer? Win;
        public int Gen, Retries;
        public bool Creating, Embedded, Showing;
        public DispatcherTimer? RetryTimer;
    }

    readonly AppPaths _paths;
    readonly Log _log;
    readonly Feed _feed;
    readonly SystemStats _stats = new();
    readonly Dictionary<string, Board> _boards = new();
    readonly List<string> _photoFolders = new();
    bool _covered, _enabled, _editing, _editAnswered, _statsOn;
    DispatcherTimer? _editCheck;
    static readonly TimeSpan EditAnswerWithin = TimeSpan.FromSeconds(4);
    string _icons = "left";   // where the desktop icons are: left | right | both
    DispatcherTimer? _statsTimer, _wallpaperTimer;
    JsonElement? _state;
    object? _wallpaper, _usage;
    string _wallpaperSource = "";

    public DesktopMode(AppPaths paths, Log log, Feed feed) { _paths = paths; _log = log; _feed = feed; }

    /// <summary>Where each screen's cards are saved (this PC's settings).</summary>
    public SettingsStore? Store { get; set; }
    public bool Enabled => _enabled;
    public bool Editing => _editing;
    /// <summary>Editing started or stopped (the island steps aside meanwhile).</summary>
    public event Action<bool>? EditingChanged;

    public void Configure(bool enabled, string? icons)
    {
        if (icons is "left" or "right" or "both") _icons = icons;
        _enabled = enabled;
        if (!enabled) { StopEditing(); DestroyAll(); return; }
        SyncBoards();
        foreach (var b in _boards.Values) b.Win?.Post("desk-layout", Layout(b));
    }

    public void SetState(JsonElement state) { _state = state; PostAll("desk-state", state); }
    public void MediaChanged() => PostAll("desk-media", _feed.Media());
    public void CoverChanged() => PostAll("desk-cover", _feed.Cover);
    public void UpdateChanged() => PostAll("desk-update", _feed.Update);
    public void SetUsage(object usage) { _usage = usage; PostAll("desk-usage", usage); }

    public void PerfChanged()
    {
        PostAll("desk-perf", _feed.Perf);
        if (_statsTimer != null) _statsTimer.Interval = StatsEvery;
    }

    public void FrontChanged()
    {
        PostAll("desk-media", _feed.Media());
        bool covered = _feed.Front is "maximized" or "fullscreen";
        if (covered != _covered) { _covered = covered; ApplyCovered(); }
    }

    /// <summary>A screen came or went, or changed size or scale (or the taskbar moved): start again.</summary>
    public void ScreenChanged() { if (_enabled) { DestroyAll(); SyncBoards(); } }

    /// <summary>After sleep or unlocking, Windows may have rebuilt the desktop: start again with new windows.</summary>
    public void Rebuild(string why)
    {
        if (!_enabled) return;
        _log.Info("desktop", $"Desktop mode: rebuilding after {why}");
        DestroyAll(); SyncBoards();
    }

    void PostAll(string ch, object? data) { foreach (var b in _boards.Values) b.Win?.Post(ch, data); }

    // --- The screens ---

    // The main screen is "main" (so its cards survive screens being renumbered); the others are known by size and place.
    static List<(string Key, string Name, bool Primary, ScreenInfo Screen)> Screens()
    {
        var all = Monitors.All();
        if (all.Count == 0)
        {
            var p = PrimaryScreen.Get();
            return new() { ("main", "Main screen", true, p) };
        }
        string[] order = { "Second screen", "Third screen", "Fourth screen", "Fifth screen" };
        var others = all.Where(m => !m.Primary).OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
        var list = new List<(string, string, bool, ScreenInfo)>();
        foreach (var m in all.Where(m => m.Primary)) list.Add(("main", "Main screen", true, new ScreenInfo(m.Bounds, m.Work, m.Scale)));
        for (int i = 0; i < others.Count; i++)
        {
            var m = others[i];
            string key = $"{m.Bounds.Right - m.Bounds.Left}x{m.Bounds.Bottom - m.Bounds.Top}@{m.Bounds.Left},{m.Bounds.Top}";
            list.Add((key, i < order.Length ? order[i] : $"Screen {i + 2}", false, new ScreenInfo(m.Bounds, m.Work, m.Scale)));
        }
        return list;
    }

    void SyncBoards()
    {
        var screens = Screens();
        foreach (var key in _boards.Keys.Where(k => screens.All(s => s.Key != k)).ToList()) { Destroy(_boards[key]); _boards.Remove(key); }
        foreach (var (key, name, primary, screen) in screens)
        {
            if (_boards.TryGetValue(key, out var b) && b.Screen.Key != screen.Key) { Destroy(b); _boards.Remove(key); b = null; }
            if (b == null) _boards[key] = b = new Board { Key = key };
            b.Name = name; b.Primary = primary; b.Screen = screen;
            if (b.Win == null && !b.Creating) Create(b);
        }
    }

    object Layout(Board b) => new { inset = b.Screen.Inset, icons = b.Primary ? _icons : "none", width = b.Screen.Dip(b.Screen.W), height = b.Screen.Dip(b.Screen.H) };

    // The size people know their screen by (its resolution), for the screen list.
    object Info(Board b) => new { key = b.Key, name = b.Name, w = b.Screen.W, h = b.Screen.H, primary = b.Primary };

    JsonNode? CardsFor(string key) => (Store?.GetNode(BoardsKey) as JsonObject)?[key]?.DeepClone();

    object BoardMessage(Board b) => new
    {
        screen = Info(b),
        screens = _boards.Values.OrderByDescending(x => x.Primary).Select(Info).ToArray(),
        cards = CardsFor(b.Key),
        editing = _editing,
    };

    void PostBoards() { foreach (var b in _boards.Values) b.Win?.Post("desk-board", BoardMessage(b)); }

    // --- One board's window ---

    async void Create(Board b)
    {
        int gen = ++b.Gen;
        b.Creating = true; b.Embedded = false;
        var s = b.Screen;
        WebLayer layer;
        try { layer = await WebLayer.Create(_paths, _log, "desktop", "desktop/index.html", new[] { Scripts.DeskBridge }, (s.X, s.Y, s.W, s.H), overlay: false, _feed.Dev); }
        catch (Exception ex) { _log.Error("desktop", "Desktop mode: no window: " + ex.Message); if (gen == b.Gen) b.Creating = false; return; }
        if (gen != b.Gen || !_enabled || !_boards.ContainsValue(b)) { layer.Dispose(); return; }
        b.Creating = false;
        if (!layer.Alive) return;
        b.Win = layer;
        layer.ServeFiles(PhotoHost, PhotoFile);
        layer.Message += m => OnPage(b, layer, m);
        layer.PageLoaded += () => Loaded(b, layer, gen);
        layer.PageReloaded += () =>
        {
            if (gen != b.Gen || b.Win != layer) return;
            _log.Info("desktop", $"Desktop mode: the {b.Name.ToLowerInvariant()} page reloaded, filling it in again");
            Fill(b, layer);
            if (_editing) WatchEditor();
        };
    }

    /// <summary>Everything a fresh page needs to draw.</summary>
    void Fill(Board b, WebLayer layer)
    {
        layer.Post("desk-layout", Layout(b));
        if ((_liveFrame ?? _wallpaper) is { } wp) layer.Post("desk-wallpaper", wp); else CheckWallpaper();
        if (_state is { } st) layer.Post("desk-state", st);
        layer.Post("desk-media", _feed.Media());
        layer.Post("desk-cover", _feed.Cover);
        layer.Post("desk-update", _feed.Update);
        layer.Post("desk-perf", _feed.Perf);
        if (_usage != null) layer.Post("desk-usage", _usage);
        layer.Post("desk-board", BoardMessage(b));
    }

    void Loaded(Board b, WebLayer layer, int gen)
    {
        if (gen != b.Gen || b.Win != layer) return;
        Fill(b, layer);
        _covered = _feed.Front is "maximized" or "fullscreen";

        if (_editing) { Lift(b); ApplyCovered(); return; }
        // Nothing is drawn until the first state arrives, so joining the wallpaper (which shows it) is clean.
        var r = Embed.Into(layer.Hwnd, b.Screen.X, b.Screen.Y, b.Screen.W, b.Screen.H, onTop: true);
        layer.Moved();
        b.Embedded = r.Ok;
        if (r.Ok) { b.Retries = 0; _log.Info("desktop", $"Desktop mode: on the wallpaper ({r.Layout} desktop, {b.Name.ToLowerInvariant()})"); }
        else if (b.Retries < EmbedRetries)
        {
            b.Retries++;
            _log.Info("desktop", $"Desktop mode: the desktop isn't ready, trying again ({b.Retries})");
            Destroy(b);
            b.RetryTimer = Feed.Later(EmbedRetryDelay, () => { if (_enabled && b.Win == null && !b.Creating && _boards.ContainsValue(b)) Create(b); });
            return;
        }
        else
        {
            // A dashboard floating over every window would be in the way, so it stays off.
            _log.Warn("desktop", $"Desktop mode: couldn't join the wallpaper ({r.Reason})");
            layer.Hide();
        }
        ApplyCovered();
    }

    void Destroy(Board b)
    {
        b.Gen++;
        b.Creating = false;
        b.RetryTimer?.Stop(); b.RetryTimer = null;
        b.Win?.Dispose();
        b.Win = null;
        b.Embedded = false; b.Showing = false;
    }

    void DestroyAll()
    {
        foreach (var b in _boards.Values) Destroy(b);
        _boards.Clear();
        StopStats();
    }

    void ApplyCovered()
    {
        foreach (var b in _boards.Values)
        {
            bool showing = b.Win is { Alive: true } && (_editing || (b.Embedded && !_covered));
            b.Win?.Post("desk-active", showing);
            if (showing == b.Showing) continue;
            b.Showing = showing;
            b.Win?.SetQuiet(!showing);
        }
        if (_boards.Values.Any(b => b.Showing)) StartStats(); else StopStats();
    }

    // --- Editing the layout ---

    /// <summary>Every board floats over everything and takes clicks, so its cards can be moved. False: Desktop mode is off.</summary>
    public bool StartEditing()
    {
        if (!_enabled) return false;
        if (_editing) { FocusBoard(); return true; }
        _editing = true;
        foreach (var b in _boards.Values) if (b.Win is { Loaded: true }) Lift(b);
        PostBoards();
        WatchEditor();
        ApplyCovered();
        FocusBoard();
        EditingChanged?.Invoke(true);
        _log.Info("desktop", "Desktop mode: editing the layout");
        return true;
    }

    /// <summary>Back into the wallpaper, under the icons.</summary>
    /// <summary>Safety: a see-through window over everything would eat every click if its page isn't drawing the
    /// editor (still loading, reloaded, or broken). The page says "board-editing" once it is; no word, no editing.</summary>
    void WatchEditor()
    {
        _editAnswered = false;
        _editCheck?.Stop();
        _editCheck = Feed.Later(EditAnswerWithin, () =>
        {
            if (!_editing || _editAnswered) return;
            _log.Warn("desktop", "Desktop mode: the layout editor didn't show up, so editing stopped");
            StopEditing();
        });
    }

    public void StopEditing()
    {
        if (!_editing) return;
        _editing = false;
        _editCheck?.Stop(); _editCheck = null;
        foreach (var b in _boards.Values)
        {
            if (b.Win is not { Alive: true } w) continue;
            w.SetEditable(false);
            var r = Embed.Into(w.Hwnd, b.Screen.X, b.Screen.Y, b.Screen.W, b.Screen.H, onTop: true);
            w.Moved();
            b.Embedded = r.Ok;
            if (!r.Ok) { _log.Warn("desktop", $"Desktop mode: couldn't join the wallpaper again ({r.Reason})"); w.Hide(); }
        }
        PostBoards();
        ApplyCovered();
        EditingChanged?.Invoke(false);
        _log.Info("desktop", "Desktop mode: layout saved, back on the wallpaper");
    }

    void Lift(Board b)
    {
        if (b.Win is not { Alive: true } w) return;
        Embed.Out(w.Hwnd, b.Screen.X, b.Screen.Y, b.Screen.W, b.Screen.H);
        w.Show();
        w.Moved();
        w.SetEditable(true);
        b.Embedded = false;
    }

    // The screen the pointer is on gets the keyboard (Escape, Delete).
    void FocusBoard()
    {
        var pt = System.Windows.Forms.Cursor.Position;
        var b = _boards.Values.FirstOrDefault(x => pt.X >= x.Screen.X && pt.X < x.Screen.X + x.Screen.W && pt.Y >= x.Screen.Y && pt.Y < x.Screen.Y + x.Screen.H)
                ?? _boards.Values.FirstOrDefault(x => x.Primary);
        b?.Win?.SetEditable(true);
    }

    void OnPage(Board b, WebLayer layer, JsonElement m)
    {
        if (b.Win != layer || m.ValueKind != JsonValueKind.Object) return;
        string ch = m.TryGetProperty("ch", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
        var data = m.TryGetProperty("data", out var d) ? d : default;
        switch (ch)
        {
            case "board-save": SaveCards(b, data); break;
            case "board-done": StopEditing(); break;
            case "board-editing": _editAnswered = true; break;
            case "board-photos": _ = Photos(b, data); break;
        }
    }

    void SaveCards(Board b, JsonElement data)
    {
        if (Store == null || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("cards", out var cards) || cards.ValueKind != JsonValueKind.Array) return;
        if (cards.GetArrayLength() > MaxCards) { _log.Warn("desktop", "Desktop mode: too many cards to save"); return; }
        var all = Store.GetNode(BoardsKey) as JsonObject ?? new JsonObject();
        all[b.Key] = JsonNode.Parse(cards.GetRawText());
        Store.Set(BoardsKey, all);
    }

    /// <summary>Dev: what each screen's board holds.</summary>
    public string Describe()
    {
        if (!_enabled) return "Desktop mode is off";
        return string.Join("; ", _boards.Values.Select(b =>
        {
            var cards = CardsFor(b.Key) as JsonArray;
            return $"{b.Name} [{b.Key}] {b.Screen.W}x{b.Screen.H} {(b.Win?.Loaded == true ? "loaded" : "loading")}, {(b.Embedded ? "on the wallpaper" : _editing ? "editing" : "not joined")}, "
                 + (cards == null ? "default layout" : $"{cards.Count} cards");
        })) + (_editing ? " (editing)" : "");
    }

    /// <summary>Dev/tests: runs a script in the main screen's board.</summary>
    public Task<string> Eval(string js) => _boards.Values.FirstOrDefault(b => b.Primary)?.Win?.Eval(js) ?? Task.FromResult("no board");

    // --- Photos: a folder you pick, shown on a card ---

    async Task Photos(Board b, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        string id = data.TryGetProperty("id", out var i) ? i.ToString() : "";
        string? folder = data.TryGetProperty("folder", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        if (string.IsNullOrWhiteSpace(folder))
        {
            // The boards float over everything while editing: let the dialog show above them.
            foreach (var x in _boards.Values) x.Win?.SetTopMost(false);
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Pick a folder of photos for your desktop" };
            bool ok = dlg.ShowDialog() == true;
            foreach (var x in _boards.Values) if (_editing) x.Win?.SetTopMost(true);
            if (_editing) FocusBoard();
            folder = ok ? dlg.FolderName : null;
            if (folder != null) _log.Info("desktop", "Desktop mode: photo folder chosen");
        }
        var files = folder != null && Directory.Exists(folder) ? await Task.Run(() => ListPhotos(folder)) : Array.Empty<string>();
        b.Win?.Post("desk-photos", new { id, folder = folder ?? "", files });
    }

    string[] ListPhotos(string folder)
    {
        int n;
        lock (_photoFolders)
        {
            n = _photoFolders.FindIndex(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase));
            if (n < 0) { _photoFolders.Add(folder); n = _photoFolders.Count - 1; }
        }
        try
        {
            return Directory.EnumerateFiles(folder)
                .Where(p => PhotoTypes.Contains(Path.GetExtension(p).ToLowerInvariant()))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Take(MaxPhotos)
                .Select(p => $"https://{PhotoHost}/{n}/{Uri.EscapeDataString(Path.GetFileName(p))}")
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    // https://desk-photos.pcc/<folder number>/<file name>: only pictures, only straight inside a folder you picked.
    string? PhotoFile(string path)
    {
        var parts = path.Split('/', 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var n)) return null;
        string name = parts[1];
        if (name.Length == 0 || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains("..")) return null;
        if (!PhotoTypes.Contains(Path.GetExtension(name).ToLowerInvariant())) return null;
        string folder;
        lock (_photoFolders) { if (n < 0 || n >= _photoFolders.Count) return null; folder = _photoFolders[n]; }
        return Path.Combine(folder, name);
    }

    // --- System stats and the wallpaper, only while a board can be seen ---

    TimeSpan StatsEvery => TimeSpan.FromMilliseconds(Math.Clamp(_feed.PerfNumber("statsMs", 2000), 500, 60000));

    void StartStats()
    {
        if (_statsOn) return;
        _statsOn = true;
        PollStats();
        _statsTimer = new DispatcherTimer { Interval = StatsEvery };
        _statsTimer.Tick += (_, _) => PollStats();
        _statsTimer.Start();
        CheckWallpaper();
        _wallpaperTimer = new DispatcherTimer { Interval = WallpaperEvery };
        _wallpaperTimer.Tick += (_, _) => CheckWallpaper();
        _wallpaperTimer.Start();
    }

    void StopStats()
    {
        _statsOn = false;
        _statsTimer?.Stop(); _statsTimer = null;
        _wallpaperTimer?.Stop(); _wallpaperTimer = null;
        _stats.Reset();
    }

    void PollStats()
    {
        try { PostAll("desk-stats", _stats.Read()); } catch { /* the next tick tries again */ }
    }

    async void CheckWallpaper()
    {
        var found = await Task.Run(WallpaperPicture.Find);
        string source = found?.Key ?? "";
        if (source == _wallpaperSource) return;
        _wallpaperSource = source;
        _wallpaper = found is { } f ? await Task.Run(() => WallpaperPicture.SmallCopy(f)) : null;
        if (_liveFrame == null) PostAll("desk-wallpaper", _wallpaper);
    }

    // The live wallpaper's latest frame, for the cards' glass (null: the wallpaper picture again).
    object? _liveFrame;
    public void SetLiveFrame(object? frame)
    {
        if (frame == null && _liveFrame == null) return;
        _liveFrame = frame;
        if (frame != null || _wallpaper != null) PostAll("desk-wallpaper", frame ?? _wallpaper);
    }

    public void Dispose() { _enabled = false; StopEditing(); DestroyAll(); }
}
