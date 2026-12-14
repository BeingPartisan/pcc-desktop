// A video of your own, looping silently on the wallpaper: above the wallpaper picture, below the
// desktop icons (which stay clickable) and under every window, on the main screen. It plays only
// while the desktop can be seen: a maximised or full-screen window in front pauses it, and after a
// minute paused the video is let go (its memory freed) and picked up at the same spot when it's
// seen again. Optional: pause on battery. A dimmer for busy videos so the icons stay readable.
// Windows' own media player (Media Foundation) decodes it on the graphics card.
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class LiveWallpaper : IDisposable
{
    const int EmbedRetries = 8;
    static readonly TimeSpan EmbedRetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan LetGoAfter = TimeSpan.FromMinutes(1);

    readonly Log _log;
    readonly Feed _feed;
    Window? _win;
    MediaElement? _video;
    Border? _dim;
    bool _on, _batteryPause, _playing, _loaded;
    string _file = "";
    double _brightness = 1;
    int _retries;
    TimeSpan _spot;   // where it was when it was let go
    ScreenInfo _screen;
    System.Windows.Threading.DispatcherTimer? _retryTimer, _letGo;

    public LiveWallpaper(Log log, Feed feed) { _log = log; _feed = feed; }

    public bool On => _on && _file != "";
    public string File => _file;
    public string Status { get; private set; } = "off";

    public void Configure(bool on, string file, double brightness, bool batteryPause)
    {
        bool fileChanged = file != _file;
        _on = on; _file = file; _brightness = Math.Clamp(brightness, 0.2, 1); _batteryPause = batteryPause;
        if (!On) { Destroy(); Status = _on ? "no video chosen" : "off"; return; }
        if (!System.IO.File.Exists(_file)) { Destroy(); Status = "video file missing"; _log.Warn("wallpaper", "Live wallpaper: the video file is gone"); return; }
        if (_win == null) Create();
        else if (fileChanged) { _spot = TimeSpan.Zero; Load(); }
        if (_dim != null) _dim.Opacity = 1 - _brightness;
        Apply();
    }

    public void FrontChanged() => Apply();
    public void PowerChanged() => Apply();
    public void ScreenChanged() { if (_win != null) { var now = PrimaryScreen.Get(); if (now.Key != _screen.Key) Rebuild("a screen change"); } }
    public void Rebuild(string why) { if (!On) return; _log.Info("wallpaper", $"Live wallpaper: rebuilding after {why}"); _retries = 0; Destroy(); Create(); }

    void Create()
    {
        _screen = PrimaryScreen.Get();
        _video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill, ScrubbingEnabled = false };
        _video.MediaEnded += (_, _) => { if (_video != null) { _video.Position = TimeSpan.Zero; if (_playing) _video.Play(); } };   // loop
        _video.MediaFailed += (_, e) => { Status = "can't play this video"; _log.Warn("wallpaper", "Live wallpaper: Windows couldn't play the video: " + e.ErrorException?.Message); };
        _video.MediaOpened += (_, _) => { Status = _playing ? "playing" : "paused"; _log.Info("wallpaper", $"Live wallpaper: video opened ({_video.NaturalVideoWidth}x{_video.NaturalVideoHeight})"); };
        _dim = new Border { Background = Brushes.Black, Opacity = 1 - _brightness, IsHitTestVisible = false };
        _win = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Background = Brushes.Black, Title = "PCC live wallpaper", Left = -32000, Top = -32000, Width = 10, Height = 10,
            Content = new Grid { Children = { _video, _dim } },
        };
        var hwnd = new WindowInteropHelper(_win).EnsureHandle();
        var r = Embed.Into(hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: false);   // lowest: under Desktop mode and the visualiser
        if (!r.Ok)
        {
            _win.Close(); _win = null; _video = null; _dim = null;
            if (_retries++ < EmbedRetries)
            {
                Status = "waiting for the desktop";
                _log.Info("wallpaper", $"Live wallpaper: the desktop isn't ready ({r.Reason}), trying again ({_retries})");
                _retryTimer?.Stop();
                _retryTimer = Feed.Later(EmbedRetryDelay, () => { if (On && _win == null) Create(); });
            }
            else { Status = "couldn't join the desktop"; _log.Warn("wallpaper", "Live wallpaper: couldn't join the desktop: " + r.Reason); }
            return;
        }
        _retries = 0;
        _win.Show();
        // Showing a WPF window re-applies its own position: put it back on the screen inside the layer.
        Embed.Into(hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: false);
        _log.Info("wallpaper", $"Live wallpaper: on the desktop ({r.Layout})");
        Load();
        Apply();
    }

    void Load()
    {
        if (_video == null) return;
        _video.Source = new Uri(_file);
        _loaded = true;
        _video.Position = _spot;
        if (_playing) _video.Play(); else _video.Pause();
    }

    // Seen: play. Covered (maximised / full screen), or on battery when asked: pause, and let go after a minute.
    void Apply()
    {
        if (_video == null) return;
        bool covered = _feed.Front is "maximized" or "fullscreen";
        bool battery = _batteryPause && SystemParameters.PowerLineStatus == PowerLineStatus.Offline;
        bool play = On && !covered && !battery;
        if (play == _playing && (_loaded || !play)) return;
        _playing = play;
        if (play)
        {
            _letGo?.Stop();
            if (!_loaded) Load(); else _video.Play();
            Status = "playing";
        }
        else
        {
            _video.Pause();
            Status = covered ? "paused (covered)" : battery ? "paused (on battery)" : "paused";
            _letGo?.Stop();
            _letGo = Feed.Later(LetGoAfter, () =>
            {
                if (_playing || _video == null || !_loaded) return;
                _spot = _video.Position;
                _video.Close();   // frees the decoder and its frames; the last frame stays painted until the next one comes
                _loaded = false;
                Status += ", let go";
                _log.Info("wallpaper", "Live wallpaper: unseen for a minute, video let go");
            });
        }
    }

    void Destroy()
    {
        _retryTimer?.Stop(); _letGo?.Stop();
        if (_video != null) { _video.Stop(); _video.Close(); _video.Source = null; }
        _win?.Close();
        _win = null; _video = null; _dim = null; _playing = false; _loaded = false;
    }

    public string Describe() => $"{Status}; file={(_file == "" ? "none" : Path.GetFileName(_file))} brightness={_brightness:0.00} batteryPause={_batteryPause} front={_feed.Front}"
        + (_video != null && _loaded ? $" at {_video.Position:mm\\:ss}" : "");

    public void Dispose() { _on = false; Destroy(); }
}
