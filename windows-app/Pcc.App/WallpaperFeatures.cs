// Desktop mode and the music visualiser: PCC drawn on the wallpaper (see Wallpaper\).
// Host makes one of these and passes on what they need; nothing starts (no window, no
// listening, no timers) until Desktop mode or the visualiser is switched on.
//   window.pcc.desktopConfigure({ enabled, icons })  and  window.pcc.desktopState(snapshot)
//   ConfigureVisualizer(islandConfig): visualizer, visualizerPlace, visualizerLayer
//   SetUpdate / SetPerf / SetAccent: the update banner, Settings > Performance, the accent colour
using System;
using System.IO;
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
    readonly LiveWallpaper _live;
    SettingsStore? _store;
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
        _usage = new AppUsage(paths.File("usage.json"));
        _usage.Changed += () => { if ((DateTime.Now - _usageSent).TotalSeconds >= 55) PushUsage(); };
        _desktop.EditingChanged += on => DesktopEditing?.Invoke(on);
        _viz = new Visualizer(paths, log, _feed);
        _live = new LiveWallpaper(paths, log, _feed);
        _viz.Joined += () => _live.Sink();   // the visualiser joined at the bottom: the video goes back under it
        _live.Frame += f => OnUi(() => _desktop.SetLiveFrame(f));

        bridge.Handle("desktopConfigure", a =>
        {
            if (Bridge.Obj(a, 0) is JsonElement c)
            {
                bool enabled = c.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                string? icons = c.TryGetProperty("icons", out var ic) && ic.ValueKind == JsonValueKind.String ? ic.GetString() : null;
                OnUi(() =>
                {
                    if (enabled) Watch();
                    _desktop.Configure(enabled, icons);
                    _live.SetGlass(enabled);
                    if (enabled && !_usage.Running) { _usage.Start(); PushUsage(); } else if (!enabled && _usage.Running) _usage.Stop();
                });
            }
            return new { ok = true };
        });
        // The live wallpaper's video: the file stays where it is (videos are big); its path is kept in settings.
        bridge.Handle("pickLiveWallpaper", _ =>
        {
            var dlg = new OpenFileDialog { Title = "Choose a video for your wallpaper", Filter = "Videos|*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.wmv;*.avi" };
            if (dlg.ShowDialog(Owner?.Invoke()) != true) return new { ok = false, canceled = true };
            _store?.Set("liveWallpaperFile", dlg.FileName);
            log.Info("wallpaper", "Live wallpaper: video chosen");
            OnUi(() => { _liveFile = dlg.FileName; ApplyLive(); });
            return (object)new { ok = true, name = Path.GetFileName(dlg.FileName) };
        });
        bridge.Handle("getLiveWallpaper", _ => { var f = _store?.Get("liveWallpaperFile", "") ?? ""; return new { name = f == "" ? "" : Path.GetFileName(f), missing = f != "" && !File.Exists(f) }; });
        bridge.Handle("removeLiveWallpaper", _ =>
        {
            _store?.Remove("liveWallpaperFile");
            OnUi(() => { _liveFile = ""; ApplyLive(); });
            return new { ok = true };
        });
        // Settings > Desktop mode > Edit layout (and the island's right-click menu, through EditDesktop).
        bridge.Handle("desktopEdit", _ => { OnUi(() => _desktop.StartEditing()); return new { ok = _desktop.Enabled }; });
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

    /// <summary>Where the live wallpaper's chosen video (and Desktop mode's layouts) are remembered.</summary>
    public SettingsStore? Store { get => _store; set { _store = value; _desktop.Store = value; _liveFile = value?.Get("liveWallpaperFile", "") ?? ""; } }

    // --- Desktop mode's layout editor and screen time ---
    readonly AppUsage _usage;
    DateTime _usageSent;
    void PushUsage() { _usageSent = DateTime.Now; _desktop.SetUsage(_usage.Snapshot()); }
    public bool DesktopOn => _desktop.Enabled;
    /// <summary>Editing started (true) or finished (false).</summary>
    public event Action<bool>? DesktopEditing;
    public void EditDesktop() => OnUi(() => _desktop.StartEditing());
    public void DoneEditingDesktop() => OnUi(() => _desktop.StopEditing());
    public string DesktopDescribe() => _desktop.Describe();
    public System.Threading.Tasks.Task<string> DesktopEval(string js) => _desktop.Eval(js);
    /// <summary>The window file pickers belong to.</summary>
    public Func<Window?>? Owner { get; set; }

    bool _liveOn, _liveBattery;
    double _liveBright = 1;
    string _liveFile = "";
    void ApplyLive() { if (_liveOn) Watch(); _live.Configure(_liveOn, _liveFile, _liveBright, _liveBattery); }
    public string LiveState => _live.Describe();
    public System.Threading.Tasks.Task<string> LivePage() => _live.PageCheck();
    public System.Threading.Tasks.Task<string> LiveEval(string js) => _live.EvalPage(js);
    /// <summary>Test copies: a 6-second moving test clip made with Windows' own encoder (no download needed).</summary>
    public static async System.Threading.Tasks.Task<string> MakeTestVideo(string folder)
    {
        Directory.CreateDirectory(folder);
        var comp = new Windows.Media.Editing.MediaComposition();
        const int frames = 72;
        for (int i = 0; i < frames; i++)
        {
            string png = Path.Combine(folder, $"f{i:000}.png");
            Application.Current.Dispatcher.Invoke(() =>
            {
                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    double t = i / (double)frames * Math.PI * 2;
                    dc.DrawRectangle(new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x10, 0x18, 0x40), System.Windows.Media.Color.FromRgb(0x40, 0x10, 0x30), 30 + i * 2), null, new Rect(0, 0, 1280, 720));
                    dc.DrawEllipse(new System.Windows.Media.RadialGradientBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x8A, 0x3D), System.Windows.Media.Color.FromArgb(0, 0xFF, 0x8A, 0x3D)), null, new Point(640 + Math.Cos(t) * 380, 360 + Math.Sin(t * 2) * 180), 220, 220);
                    dc.DrawText(new System.Windows.Media.FormattedText("Champ's test wallpaper", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), 54, System.Windows.Media.Brushes.White, 1), new Point(360, 600));
                }
                var rt = new System.Windows.Media.Imaging.RenderTargetBitmap(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rt.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rt));
                using var f = File.Create(png);
                enc.Save(f);
            });
            var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(png);
            comp.Clips.Add(await Windows.Media.Editing.MediaClip.CreateFromImageFileAsync(sf, TimeSpan.FromSeconds(6.0 / frames)));
        }
        string outPath = Path.Combine(folder, "test-wallpaper.mp4");
        if (File.Exists(outPath)) File.Delete(outPath);
        File.WriteAllBytes(outPath, []);
        var outFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(outPath);
        var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.HD720p);
        await comp.RenderToFileAsync(outFile, Windows.Media.Editing.MediaTrimmingPreference.Fast, profile);
        foreach (var png in Directory.GetFiles(folder, "f*.png")) File.Delete(png);
        return outPath;
    }

    public void SetLiveFileForTest(string f) => OnUi(() => { if (f == "") _store?.Remove("liveWallpaperFile"); else _store?.Set("liveWallpaperFile", f); _liveFile = f; ApplyLive(); });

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
            if (islandConfig.ValueKind == JsonValueKind.Object && islandConfig.TryGetProperty("liveWall", out var lw) && lw.ValueKind == JsonValueKind.Object)
            {
                _liveOn = lw.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.True;
                _liveBattery = lw.TryGetProperty("battery", out var b) && b.ValueKind == JsonValueKind.True;
                _liveBright = lw.TryGetProperty("brightness", out var br) && br.ValueKind == JsonValueKind.Number ? br.GetDouble() : 1;
                ApplyLive();
            }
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
        _live.FrontChanged();
    }

    // Coming back from sleep or hibernate (or unlocking), Windows may have rebuilt the desktop
    // and the old windows no longer show: once things settle, start both again.
    void OnPower(object? s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) RebuildSoon("sleep"); else if (e.Mode == PowerModes.StatusChange) OnUi(_live.PowerChanged); }
    void OnSession(object? s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) RebuildSoon("unlock"); }

    void RebuildSoon(string why) => OnUi(() =>
    {
        _wakeTimer?.Stop();
        _wakeTimer = Feed.Later(WakeRebuildDelay, () => { _desktop.Rebuild(why); _viz.Rebuild(why); _live.Rebuild(why); });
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
            _live.ScreenChanged();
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
        _usage.Dispose();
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
        _live.Dispose();
        _viz.Dispose();
    }
}
