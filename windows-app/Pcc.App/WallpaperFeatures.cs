// Desktop mode and the music visualiser: PCC drawn on the wallpaper (see Wallpaper\).
// Host makes one of these and passes on what they need; nothing starts (no window, no
// listening, no timers) until Desktop mode or the visualiser is switched on.
//   window.pcc.desktopConfigure({ enabled, icons })  and  window.pcc.desktopState(snapshot)
//   ConfigureVisualizer(islandConfig): visualizer, visualizerPlace, visualizerLayer
//   SetUpdate / SetPerf / SetAccent: the update banner, Settings > Performance, the accent colour
using System;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using Pcc.App.Audio;
using Pcc.App.Island;
using Pcc.App.Platform;
using Pcc.App.Wallpaper;
using Pcc.Core;

namespace Pcc.App;

public sealed class WallpaperFeatures : IDisposable
{
    static readonly TimeSpan WakeRebuildDelay = TimeSpan.FromSeconds(3);   // once Windows has settled after waking

    readonly Log _log;
    readonly MediaWatcher _media;
    readonly Func<string, string?>? _perfProfileJson;
    readonly Feed _feed = new();
    readonly DesktopMode _desktop;
    readonly Visualizer _viz;
    bool _watching, _perfKnown, _disposed;
    System.Windows.Media.Imaging.BitmapSource? _coverArt;
    string _screenKey = "";
    System.Windows.Threading.DispatcherTimer? _wakeTimer, _screenTimer;

    /// <param name="perfProfileJson">Asked ("current") for the Performance profile as JSON, until SetPerf is called.</param>
    public WallpaperFeatures(AppPaths paths, Log log, Bridge bridge, MediaWatcher media, Func<string, string?>? perfProfileJson = null)
    {
        _log = log; _media = media; _perfProfileJson = perfProfileJson;
        AudioTap.Logger ??= msg => log.Warn("audio", msg);
        _desktop = new DesktopMode(paths, log, _feed);
        _viz = new Visualizer(paths, log, _feed);

        bridge.Handle("desktopConfigure", a =>
        {
            if (Bridge.Obj(a, 0) is JsonElement c)
            {
                bool enabled = c.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                string? icons = c.TryGetProperty("icons", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() : null;
                OnUi(() => { if (enabled) Watch(); _desktop.Configure(enabled, icons); });
            }
            return new { ok = true };
        });
        bridge.Handle("desktopState", a =>
        {
            if (a.Length > 0 && a[0].ValueKind == JsonValueKind.Object)
            {
                var s = a[0].Clone();
                OnUi(() => _desktop.SetState(s));
            }
            return (object?)null;
        });
    }

    /// <summary>Show the web pages' developer tools (test copies only).</summary>
    public bool Dev { get => _feed.Dev; set => _feed.Dev = value; }

    /// <summary>The visualiser's settings, from islandConfigure.</summary>
    public void ConfigureVisualizer(JsonElement islandConfig)
    {
        string Str(string name, string fallback) =>
            islandConfig.ValueKind == JsonValueKind.Object && islandConfig.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
        string style = Str("visualizer", "off"), place = Str("visualizerPlace", "raised"), layer = Str("visualizerLayer", "wallpaper");
        JsonElement? pauseGaming = islandConfig.ValueKind == JsonValueKind.Object && islandConfig.TryGetProperty("pauseGaming", out var pg) && pg.ValueKind is JsonValueKind.True or JsonValueKind.False ? pg : null;
        OnUi(() =>
        {
            if (pauseGaming is { } p && !_perfKnown) MergePerf("pauseGaming", p.GetBoolean());
            if (style != "off") Watch();
            _viz.Configure(style, place, layer);
        });
    }

    /// <summary>An app update to show on Desktop mode's banner ({ state, version, percent }), or null.</summary>
    public void SetUpdate(object? update) => OnUi(() => { _feed.Update = update; _desktop.UpdateChanged(); });

    /// <summary>Settings > Performance changed (or the laptop was plugged in / unplugged).</summary>
    public void SetPerf(JsonElement profile)
    {
        if (profile.ValueKind != JsonValueKind.Object) return;
        var p = profile.Clone();
        OnUi(() => { _perfKnown = true; _feed.Perf = p; _desktop.PerfChanged(); _viz.PerfChanged(); });
    }

    /// <summary>PCC's accent colour (#rrggbb), for the visualiser's shapes.</summary>
    public void SetAccent(string? accent) => OnUi(() => _viz.SetAccent(accent));

    /// <summary>For the tray menu: which visualiser is on and where it's drawn.</summary>
    public (string style, string layer) VisualizerState => _viz.State;
    public bool DesktopEnabled => _desktop.Enabled;

    // --- Watching what they need, from the first time either is switched on ---

    void Watch()
    {
        if (_watching || _disposed) return;
        _watching = true;
        if (!_perfKnown && _perfProfileJson?.Invoke("current") is { } json)
        {
            try { _feed.Perf = JsonDocument.Parse(json).RootElement.Clone(); } catch { }
        }
        Foreground.Watch();
        _feed.Front = Foreground.Current;
        Foreground.Changed += OnFront;
        _media.Changed += OnMedia;
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplay;
        SystemParameters.StaticPropertyChanged += OnSystemParameter;
        _screenKey = PrimaryScreen.Get().Key;
    }

    void OnMedia(MediaInfo? info)
    {
        OnUi(() =>
        {
            _feed.Info = info;
            // The cover, re-made only when the artwork itself changes.
            var art = info?.Art;
            if (!ReferenceEquals(art, _coverArt))
            {
                _coverArt = art;
                string cover = "";
                if (art != null) { try { cover = WallpaperPicture.Jpeg(art, 88); } catch { } }
                if (cover != _feed.Cover) { _feed.Cover = cover; _desktop.CoverChanged(); _viz.CoverChanged(); }
            }
            _desktop.MediaChanged();
            _viz.MediaChanged();
        });
    }

    void OnFront(string kind)
    {
        _feed.Front = kind;
        _desktop.FrontChanged();
        _viz.FrontChanged();
    }

    // Coming back from sleep or hibernate (or unlocking), Windows may have rebuilt the desktop
    // and the old windows no longer show: once things settle, start both again.
    void OnPower(object? s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) RebuildSoon("sleep"); }
    void OnSession(object? s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) RebuildSoon("unlock"); }

    void RebuildSoon(string why) => OnUi(() =>
    {
        _wakeTimer?.Stop();
        _wakeTimer = Feed.Later(WakeRebuildDelay, () => { _desktop.Rebuild(why); _viz.Rebuild(why); });
    });

    // A new resolution, scale or taskbar: checked once things stop changing, and only acted on if the main screen really changed.
    void OnDisplay(object? s, EventArgs e) => ScreenSoon();
    void OnSystemParameter(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is "WorkArea" or "PrimaryScreenWidth" or "PrimaryScreenHeight") ScreenSoon(); }
    void ScreenSoon() => OnUi(() =>
    {
        _screenTimer?.Stop();
        _screenTimer = Feed.Later(TimeSpan.FromMilliseconds(600), () =>
        {
            var key = PrimaryScreen.Get().Key;
            if (key == _screenKey) return;
            _screenKey = key;
            _desktop.ScreenChanged();
            _viz.ScreenChanged();
        });
    });

    static void OnUi(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) a(); else d.BeginInvoke(a);
    }

    void MergePerf(string name, bool value)
    {
        var o = System.Text.Json.Nodes.JsonNode.Parse(_feed.Perf.GetRawText()) as System.Text.Json.Nodes.JsonObject ?? new();
        o[name] = value;
        _feed.Perf = JsonDocument.Parse(o.ToJsonString()).RootElement.Clone();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wakeTimer?.Stop(); _screenTimer?.Stop();
        if (_watching)
        {
            Foreground.Changed -= OnFront;
            _media.Changed -= OnMedia;
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            SystemParameters.StaticPropertyChanged -= OnSystemParameter;
        }
        _desktop.Dispose();
        _viz.Dispose();
    }
}
