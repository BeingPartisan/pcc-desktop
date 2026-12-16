// A video of your own, looping silently on the wallpaper: above the wallpaper picture, below the
// desktop icons (which stay clickable) and under every window, on the main screen. It plays only
// while the desktop can be seen: a maximised or full-screen window in front pauses it, and after a
// minute paused the video is let go (its memory freed; the last frame stays as a still) and picked
// up at the same spot when it's seen again. Optional: pause on battery. A dimmer for busy videos.
// The page (renderer/livewall) plays it in WebView2, which decodes on the graphics card. It's a
// WebLayer like Desktop mode's because Windows 11's desktop layer only shows windows drawn that way
// (a plain WPF window joined it but never appeared).
using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class LiveWallpaper : IDisposable
{
    const int EmbedRetries = 8;
    static readonly TimeSpan EmbedRetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan LetGoAfter = TimeSpan.FromMinutes(1);

    readonly AppPaths _paths;
    readonly Log _log;
    readonly Feed _feed;
    WebLayer? _layer;
    int _gen, _retries;
    bool _on, _batteryPause, _playing, _creating, _released;
    string _file = "", _mapped = "";
    double _brightness = 1;
    ScreenInfo _screen;
    System.Windows.Threading.DispatcherTimer? _retryTimer, _letGo;

    public LiveWallpaper(AppPaths paths, Log log, Feed feed) { _paths = paths; _log = log; _feed = feed; }

    public bool On => _on && _file != "";
    public string Status { get; private set; } = "off";

    public void Configure(bool on, string file, double brightness, bool batteryPause)
    {
        _on = on; _file = file; _brightness = Math.Clamp(brightness, 0.2, 1); _batteryPause = batteryPause;
        if (!On) { Destroy(); Status = _on ? "no video chosen" : "off"; return; }
        if (!File.Exists(_file)) { Destroy(); Status = "video file missing"; _log.Warn("wallpaper", "Live wallpaper: the video file is gone"); return; }
        if (_layer == null) { if (!_creating) Create(); return; }
        SendConfig();
        Apply();
    }

    public void FrontChanged() => Apply();

    // What covers the desktop can change without the front window changing kind (minimising one of two
    // maximised windows, say), so look again every second while there's a video.
    System.Windows.Threading.DispatcherTimer? _watch;
    void WatchCover(bool on)
    {
        if (!on) { _watch?.Stop(); return; }
        _watch ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watch.Tick -= OnWatch; _watch.Tick += OnWatch;
        _watch.Start();
    }
    void OnWatch(object? s, EventArgs e) => Apply();
    public void PowerChanged() => Apply();
    public void ScreenChanged() { if (_layer != null && PrimaryScreen.Get().Key != _screen.Key) Rebuild("a screen change"); }
    public void Rebuild(string why) { if (!On) return; _log.Info("wallpaper", $"Live wallpaper: rebuilding after {why}"); _retries = 0; Destroy(); Create(); }

    /// <summary>Another PCC window joined the wallpaper layer at the bottom: go back under it.</summary>
    public void Sink()
    {
        if (_layer is { Embedded: true } l) { Embed.Into(l.Hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: false, inPicture: true); l.Moved(); }
    }

    async void Create()
    {
        int gen = ++_gen;
        _creating = true;
        _screen = PrimaryScreen.Get();
        var s = _screen;
        Status = "starting";
        WebLayer layer;
        try { layer = await WebLayer.Create(_paths, _log, "livewall", "livewall/index.html", new[] { Scripts.LiveBridge }, (s.X, s.Y, s.W, s.H), false, _feed.Dev); }
        catch (Exception ex) { _log.Error("wallpaper", "Live wallpaper: no window: " + ex.Message); if (gen == _gen) _creating = false; Status = "no window"; return; }
        if (gen != _gen || !On) { layer.Dispose(); return; }
        _creating = false;
        if (!layer.Alive) { Status = "no window"; return; }
        _layer = layer;
        WatchCover(true);
        _mapped = "";
        layer.Message += OnPageMessage;
        layer.PageLoaded += () => Loaded(layer, gen);
    }

    void Loaded(WebLayer layer, int gen)
    {
        if (gen != _gen || _layer != layer) return;
        var r = Embed.Into(layer.Hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: false, inPicture: true);   // in the picture window: under Desktop mode and the visualiser, and seen through them
        layer.Moved();
        if (!r.Ok)
        {
            Destroy();
            if (_retries++ < EmbedRetries)
            {
                Status = "waiting for the desktop";
                _log.Info("wallpaper", $"Live wallpaper: the desktop isn't ready ({r.Reason}), trying again ({_retries})");
                _retryTimer = Feed.Later(EmbedRetryDelay, () => { if (On && _layer == null && !_creating) Create(); });
            }
            else { Status = "couldn't join the desktop"; _log.Warn("wallpaper", "Live wallpaper: couldn't join the desktop: " + r.Reason); }
            return;
        }
        _retries = 0;
        _log.Info("wallpaper", $"Live wallpaper: on the desktop ({r.Layout})");
        SendConfig();
        Apply(force: true);
    }

    // The video is handed to the page by PCC itself at https://livewall.pcc/..., with byte
    // ranges (players read the index first, which many MP4s keep at the very end).
    void SendConfig()
    {
        var l = _layer;
        if (l?.Web is not CoreWebView2 web || !l.Loaded) return;
        if (_mapped == "")
        {
            web.AddWebResourceRequestedFilter("https://livewall.pcc/*", CoreWebView2WebResourceContext.All);
            web.WebResourceRequested += (_, e) => Serve(web, e);
            _mapped = "yes";
        }
        string src = $"https://livewall.pcc/v{File.GetLastWriteTimeUtc(_file).Ticks}{Path.GetExtension(_file).ToLowerInvariant()}";
        l.Post("lw-config", new { src, brightness = _brightness, glass = _glass });
    }

    void Serve(CoreWebView2 web, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (_feed.Dev) _log.Info("wallpaper", "Live wallpaper: page asks for the video, " + (e.Request.Headers.Contains("Range") ? e.Request.Headers.GetHeader("Range") : "no range"));
            var fs = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous);
            long len = fs.Length, from = 0, to = len - 1;
            string type = Path.GetExtension(_file).ToLowerInvariant() switch { ".webm" => "video/webm", ".mkv" => "video/x-matroska", ".mov" => "video/quicktime", _ => "video/mp4" };
            string range = e.Request.Headers.Contains("Range") ? e.Request.Headers.GetHeader("Range") : "";
            var m = System.Text.RegularExpressions.Regex.Match(range, @"bytes=(\d*)-(\d*)");
            if (m.Success)
            {
                if (m.Groups[1].Value != "") from = long.Parse(m.Groups[1].Value);
                if (m.Groups[2].Value != "") to = Math.Min(len - 1, long.Parse(m.Groups[2].Value));
                if (m.Groups[1].Value == "" && m.Groups[2].Value != "") { from = Math.Max(0, len - long.Parse(m.Groups[2].Value)); to = len - 1; }
                fs.Position = from;
                e.Response = web.Environment.CreateWebResourceResponse(new Slice(fs, to - from + 1), 206, "Partial Content",
                    $"Content-Type: {type}\r\nAccept-Ranges: bytes\r\nAccess-Control-Allow-Origin: https://{Pcc.App.Dashboard.DashboardWindow.Host}\r\nContent-Range: bytes {from}-{to}/{len}\r\nContent-Length: {to - from + 1}");
            }
            else e.Response = web.Environment.CreateWebResourceResponse(fs, 200, "OK", $"Content-Type: {type}\r\nAccept-Ranges: bytes\r\nAccess-Control-Allow-Origin: https://{Pcc.App.Dashboard.DashboardWindow.Host}\r\nContent-Length: {len}");
        }
        catch (Exception ex) { _log.Warn("wallpaper", "Live wallpaper: couldn't read the video: " + ex.Message); e.Response = web.Environment.CreateWebResourceResponse(null, 404, "Not Found", ""); }
    }

    // Part of a file: from its current position, this many bytes.
    sealed class Slice(Stream inner, long count) : Stream
    {
        long _left = count;
        public override int Read(byte[] buffer, int offset, int n) { if (_left <= 0) return 0; int r = inner.Read(buffer, offset, (int)Math.Min(n, _left)); _left -= r; return r; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => count; public override long Position { get => count - _left; set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        protected override void Dispose(bool d) { if (d) inner.Dispose(); base.Dispose(d); }
    }

    // Seen: play. Covered (maximised / full screen), or on battery when asked: pause, and let go after a minute.
    void Apply(bool force = false)
    {
        var l = _layer;
        if (l == null || !l.Loaded || !l.Embedded) return;
        bool covered = _feed.Front == "fullscreen" || Pcc.App.Platform.Foreground.MainScreenCovered();
        bool battery = _batteryPause && SystemParameters.PowerLineStatus == PowerLineStatus.Offline;
        bool play = On && !covered && !battery;
        if (play == _playing && !force) return;
        _playing = play;
        l.Post("lw-play", play);
        if (play)
        {
            _letGo?.Stop();
            _released = false;
            Status = "playing";
        }
        else
        {
            Status = covered ? "paused (covered)" : battery ? "paused (on battery)" : "paused";
            _letGo?.Stop();
            _letGo = Feed.Later(LetGoAfter, () =>
            {
                if (_playing || _layer == null || _released) return;
                _layer.Post("lw-release", null);
                _released = true;
                Status += ", let go";
                _log.Info("wallpaper", "Live wallpaper: unseen for a minute, video let go");
            });
        }
    }

    // Desktop mode's frosted cards blur what's behind them. Over a video that's the video, so while Desktop
    // mode is on the page sends a small snapshot of the screen every few seconds (NotchPixel's
    // "Wallpaper glass" does the same with its live wallpaper). null = back to the picture.
    bool _glass;
    public event Action<object?>? Frame;
    public void SetGlass(bool on) { if (on == _glass) return; _glass = on; SendConfig(); if (!on) Frame?.Invoke(null); }

    void OnPageMessage(JsonElement m)
    {
        string type = m.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
        if (type == "frame")
        {
            if (_glass && m.TryGetProperty("url", out var fu) && fu.GetString() is { Length: > 0 } url)
                Frame?.Invoke(new { url, w = m.TryGetProperty("w", out var fw) ? fw.GetInt32() : 0, h = m.TryGetProperty("h", out var fh) ? fh.GetInt32() : 0, fit = "stretch" });
            return;
        }
        if (type == "error") { Status = "can't play this video"; _log.Warn("wallpaper", "Live wallpaper: the video won't play (code " + (m.TryGetProperty("code", out var c) ? c.ToString() : "?") + ")"); }
        else if (type == "playing") { Status = "playing"; _log.Info("wallpaper", $"Live wallpaper: playing ({(m.TryGetProperty("w", out var w) ? w.ToString() : "?")}x{(m.TryGetProperty("h", out var h) ? h.ToString() : "?")})"); }
    }

    void Destroy()
    {
        _gen++;
        _creating = false;
        _retryTimer?.Stop(); _letGo?.Stop();
        _layer?.Dispose();
        _layer = null; _playing = false; _released = false; _mapped = "";
        WatchCover(false);
        Frame?.Invoke(null);
    }

    public string Describe() => $"{Status}; file={(_file == "" ? "none" : Path.GetFileName(_file))} brightness={_brightness:0.00} batteryPause={_batteryPause} front={_feed.Front} embedded={_layer?.Embedded ?? false}";

    public async System.Threading.Tasks.Task<string> PageCheck() => _layer is { Loaded: true } l
        ? await l.Eval("(() => { const v = document.getElementById('v'); return `t=${v.currentTime.toFixed(1)} paused=${v.paused} size=${v.videoWidth}x${v.videoHeight} ready=${v.readyState}`; })()")
        : "no page";

    public async System.Threading.Tasks.Task<string> EvalPage(string js) => _layer is { Loaded: true } l ? await l.Eval(js) : "no page";

    public void Dispose() { _on = false; Destroy(); }
}
