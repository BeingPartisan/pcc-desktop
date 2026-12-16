// Desktop mode: a PCC dashboard drawn on the desktop itself (renderer/desktop, unchanged).
// A see-through window the size of the main screen joins the wallpaper layer (Embed), so it
// sits above the wallpaper picture and below the desktop icons: the icons stay on top and
// clickable, and every other window covers it. It never takes clicks. Port of desktop.js.
//
// Nothing is read or sent while a maximised or full-screen window covers the desktop.
using System;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class DesktopMode : IDisposable
{
    // Joining the wallpaper can fail right after sign-in (Explorer isn't ready yet): try again a few times.
    const int EmbedRetries = 8;
    static readonly TimeSpan EmbedRetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan WallpaperEvery = TimeSpan.FromMinutes(1);

    readonly AppPaths _paths;
    readonly Log _log;
    readonly Feed _feed;
    readonly SystemStats _stats = new();
    WebLayer? _win;
    int _gen;                 // which window is the current one (a newer Create makes older ones stale)
    bool _creating, _embedded, _covered, _showing, _enabled;
    string _icons = "left";   // where the desktop icons are: left | right | both
    int _retries;
    ScreenInfo _screen;
    DispatcherTimer? _retryTimer, _statsTimer, _wallpaperTimer;
    JsonElement? _state;
    object? _wallpaper;
    string _wallpaperSource = "";

    public DesktopMode(AppPaths paths, Log log, Feed feed) { _paths = paths; _log = log; _feed = feed; }

    public bool Enabled => _enabled;

    public void Configure(bool enabled, string? icons)
    {
        if (icons is "left" or "right" or "both") _icons = icons;
        _enabled = enabled;
        if (!enabled) { Destroy(); return; }
        if (_win == null && !_creating) Create();
        else _win?.Post("desk-layout", Layout());
    }

    public void SetState(JsonElement state) { _state = state; _win?.Post("desk-state", state); }
    public void MediaChanged() { _win?.Post("desk-media", _feed.Media()); }
    public void CoverChanged() { _win?.Post("desk-cover", _feed.Cover); }
    public void UpdateChanged() { _win?.Post("desk-update", _feed.Update); }

    public void PerfChanged()
    {
        _win?.Post("desk-perf", _feed.Perf);
        if (_statsTimer != null) _statsTimer.Interval = StatsEvery;
    }

    public void FrontChanged()
    {
        _win?.Post("desk-media", _feed.Media());
        bool covered = _feed.Front is "maximized" or "fullscreen";
        if (covered != _covered) { _covered = covered; ApplyCovered(); }
    }

    /// <summary>A new screen size or scale (or the taskbar moved): start again at the new size.</summary>
    public void ScreenChanged() { if (_win != null || _creating) { Destroy(); Create(); } }

    /// <summary>After sleep or unlocking, Windows may have rebuilt the desktop: start again with a new window.</summary>
    public void Rebuild(string why)
    {
        if (!_enabled) return;
        _log.Info("desktop", $"Desktop mode: rebuilding after {why}");
        _retries = 0; Destroy(); Create();
    }

    object Layout() => new { inset = _screen.Inset, icons = _icons, width = _screen.Dip(_screen.W), height = _screen.Dip(_screen.H) };

    async void Create()
    {
        int gen = ++_gen;
        _creating = true; _embedded = false;
        _screen = PrimaryScreen.Get();
        var s = _screen;
        WebLayer layer;
        try { layer = await WebLayer.Create(_paths, _log, "desktop", "desktop/index.html", new[] { Scripts.DeskBridge }, (s.X, s.Y, s.W, s.H), overlay: false, _feed.Dev); }
        catch (Exception ex) { _log.Error("desktop", "Desktop mode: no window: " + ex.Message); if (gen == _gen) _creating = false; return; }
        if (gen != _gen || !_enabled) { layer.Dispose(); return; }
        _creating = false;
        if (!layer.Alive) return;
        _win = layer;
        layer.PageLoaded += () => Loaded(layer, gen);
    }

    void Loaded(WebLayer layer, int gen)
    {
        if (gen != _gen || _win != layer) return;
        layer.Post("desk-layout", Layout());
        if ((_liveFrame ?? _wallpaper) is { } wp) layer.Post("desk-wallpaper", wp); else CheckWallpaper();
        if (_state is { } st) layer.Post("desk-state", st);
        layer.Post("desk-media", _feed.Media());
        layer.Post("desk-cover", _feed.Cover);
        layer.Post("desk-update", _feed.Update);
        layer.Post("desk-perf", _feed.Perf);
        _covered = _feed.Front is "maximized" or "fullscreen";

        // Nothing is drawn until the first state arrives, so joining the wallpaper (which shows it) is clean.
        var r = Embed.Into(layer.Hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: true);
        layer.Moved();
        _embedded = r.Ok;
        if (r.Ok) { _retries = 0; _log.Info("desktop", $"Desktop mode: on the wallpaper ({r.Layout} desktop)"); }
        else if (_retries < EmbedRetries)
        {
            _retries++;
            _log.Info("desktop", $"Desktop mode: the desktop isn't ready, trying again ({_retries})");
            Destroy();
            _retryTimer = Feed.Later(EmbedRetryDelay, () => { if (_enabled && _win == null && !_creating) Create(); });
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

    void Destroy()
    {
        _gen++;
        _creating = false;
        _retryTimer?.Stop(); _retryTimer = null;
        StopStats();
        _win?.Dispose();
        _win = null;
        _embedded = false; _showing = false;
    }

    void ApplyCovered()
    {
        bool showing = _win is { Alive: true } && _embedded && !_covered;
        _win?.Post("desk-active", showing);
        if (showing == _showing) return;
        _showing = showing;
        _win?.SetQuiet(!showing);
        if (showing) StartStats(); else StopStats();
    }

    // --- System stats and the wallpaper, only while the dashboard can be seen ---

    TimeSpan StatsEvery => TimeSpan.FromMilliseconds(Math.Clamp(_feed.PerfNumber("statsMs", 2000), 500, 60000));

    void StartStats()
    {
        if (_statsTimer != null) return;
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
        _statsTimer?.Stop(); _statsTimer = null;
        _wallpaperTimer?.Stop(); _wallpaperTimer = null;
        _stats.Reset();
    }

    void PollStats()
    {
        try { _win?.Post("desk-stats", _stats.Read()); } catch { /* the next tick tries again */ }
    }

    async void CheckWallpaper()
    {
        var found = await Task.Run(WallpaperPicture.Find);
        string source = found?.Key ?? "";
        if (source == _wallpaperSource) return;
        _wallpaperSource = source;
        _wallpaper = found is { } f ? await Task.Run(() => WallpaperPicture.SmallCopy(f)) : null;
        if (_liveFrame == null) _win?.Post("desk-wallpaper", _wallpaper);
    }

    // The live wallpaper's latest frame, for the cards' glass (null: the wallpaper picture again).
    object? _liveFrame;
    public void SetLiveFrame(object? frame)
    {
        if (frame == null && _liveFrame == null) return;
        _liveFrame = frame;
        if (frame != null || _wallpaper != null) _win?.Post("desk-wallpaper", frame ?? _wallpaper);
    }

    public void Dispose() { _enabled = false; Destroy(); }
}
