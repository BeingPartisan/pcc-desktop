// The desktop music visualiser (renderer/visualizer, unchanged): shapes that move to the music.
// A see-through, screen-sized window that never takes clicks. Port of the visualiser part of
// Electron's island.js.
//   layer "wallpaper": joins the wallpaper layer under Desktop mode's dashboard, so the icons stay
//     on top and other windows cover it. If Windows won't let it in, it floats over the desktop
//     only while the desktop itself is in front.
//   layer "top": floats over every window (click-through, a little see-through), under the island,
//     hiding only for full-screen apps.
// Listening: from when music starts until 8 s after it stops, so pausing between songs or
// switching windows doesn't restart it. With "pause for full-screen apps" a game stops it.
// Drawing: only while music plays and the shapes can be seen.
using System;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Web.WebView2.Core;
using Pcc.App.Audio;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class Visualizer : IDisposable
{
    const int EmbedRetries = 8;   // right after sign-in Explorer may not be ready for it yet
    static readonly TimeSpan EmbedRetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan ListenTail = TimeSpan.FromSeconds(8);
    const int RingSamples = 32768;   // about 0.7 s of sound at 48 kHz, plenty for a page that reads it every 10 ms

    readonly AppPaths _paths;
    readonly Log _log;
    readonly Feed _feed;
    WebLayer? _viz;
    int _gen;
    bool _creating, _embedded, _overlay, _listening, _shown;
    int _retries;
    System.Windows.Threading.DispatcherTimer? _retryTimer, _stopTimer;
    ScreenInfo _screen;

    string _style = "off", _place = "raised", _layer = "wallpaper";
    string? _accent;

    // The sound for the page: a shared memory ring (see Scripts.AudioShim).
    readonly object _ringLock = new();
    CoreWebView2SharedBuffer? _ring;
    IntPtr _ringPtr;
    int _written;
    int _audioUsers;

    /// <summary>It joined the wallpaper layer (at the bottom).</summary>
    public event Action? Joined;

    public Visualizer(AppPaths paths, Log log, Feed feed) { _paths = paths; _log = log; _feed = feed; }

    public bool On => _style != "off";
    public (string style, string layer) State => (_style, _layer);

    public void Configure(string style, string place, string layer)
    {
        _style = style; _place = place; _layer = layer == "top" ? "top" : "wallpaper";
        if (!On) { Destroy(); return; }
        // Between the wallpaper and over everything is a different kind of window: start again.
        if (_viz != null && _overlay != (_layer == "top")) Destroy();
        if (_viz == null && !_creating) Create();
        else { SendConfig(); Apply(); }
    }

    public void SetAccent(string? accent)
    {
        if (accent == _accent) return;
        _accent = accent;
        SendConfig();
    }

    public void MediaChanged() => Apply();
    public void CoverChanged() => _viz?.Post("viz-cover", _feed.Cover);
    public void FrontChanged() => Apply();
    public void PerfChanged() { _viz?.Post("viz-perf", _feed.Perf); Apply(); }

    /// <summary>A new screen size, scale or taskbar.</summary>
    public void ScreenChanged()
    {
        if (_viz == null) return;
        var now = PrimaryScreen.Get();
        // The window itself is the wrong size: start again. Only the taskbar moved: just say so.
        if (now.Bounds.Left != _screen.Bounds.Left || now.Bounds.Top != _screen.Bounds.Top || now.W != _screen.W || now.H != _screen.H || now.Scale != _screen.Scale) { Destroy(); Create(); }
        else { _screen = now; SendConfig(); }
    }

    public void Rebuild(string why)
    {
        if (!On) return;
        _log.Info("visualizer", $"Visualiser: rebuilding after {why}");
        _retries = 0; Destroy(); Create();
    }

    async void Create()
    {
        int gen = ++_gen;
        _creating = true;
        _embedded = false; _listening = false; _shown = false;
        _overlay = _layer == "top";
        _screen = PrimaryScreen.Get();
        var s = _screen;
        WebLayer layer;
        try { layer = await WebLayer.Create(_paths, _log, "visualizer", "visualizer/index.html", new[] { Scripts.VizBridge, Scripts.AudioShim }, (s.X, s.Y, s.W, s.H), _overlay, _feed.Dev); }
        catch (Exception ex) { _log.Error("visualizer", "Visualiser: no window: " + ex.Message); if (gen == _gen) _creating = false; return; }
        if (gen != _gen || !On) { layer.Dispose(); return; }
        _creating = false;
        if (!layer.Alive) return;
        _viz = layer;
        layer.Message += m => OnPageMessage(layer, m);
        layer.PageLoaded += () => Loaded(layer, gen);
    }

    void Loaded(WebLayer layer, int gen)
    {
        if (gen != _gen || _viz != layer) return;
        SendConfig();
        layer.Post("viz-perf", _feed.Perf);
        layer.Post("viz-media", _feed.Media());
        layer.Post("viz-cover", _feed.Cover);
        if (_overlay) { _log.Info("visualizer", "Visualiser: over all windows"); Apply(); return; }

        // Under Desktop mode's dashboard, so the music plays behind its panels.
        var r = Embed.Into(layer.Hwnd, _screen.X, _screen.Y, _screen.W, _screen.H, onTop: false);
        layer.Moved();
        _embedded = r.Ok;
        if (r.Ok) _retries = 0;
        else if (_retries < EmbedRetries)
        {
            _retries++;
            _log.Info("visualizer", $"Visualiser: the desktop isn't ready, trying again ({_retries})");
            Destroy();
            _retryTimer = Feed.Later(EmbedRetryDelay, () => { if (On && _viz == null && !_creating) Create(); });
            return;
        }
        if (r.Ok) { _log.Info("visualizer", $"Visualiser: on the wallpaper ({r.Layout} desktop)"); Joined?.Invoke(); }
        else
        {
            _log.Warn("visualizer", $"Visualiser: couldn't join the wallpaper, floating instead ({r.Reason})");
            layer.Hide();
            layer.SetClickThrough(true);
        }
        Apply();
    }

    void SendConfig()
    {
        if (_viz == null) return;
        // How far the taskbar reaches into the screen, so the shapes sit above it.
        _viz.Post("viz-config", new
        {
            style = _style,
            accent = _accent,
            bottomInset = _screen.BottomInset,
            place = _place,
            layer = _overlay ? "top" : "wallpaper",
        });
    }

    void Apply()
    {
        var viz = _viz;
        if (viz == null || !viz.Loaded) return;
        viz.Post("viz-media", _feed.Media());
        bool playing = On && _feed.Playing;
        string front = _feed.Front;
        bool seen = _overlay ? front != "fullscreen"
            : _embedded ? front is not ("maximized" or "fullscreen")
            : front == "desktop";

        // Listening: start with the music, stop a little after it ends. With "pause for full-screen apps",
        // a game or video in front stops it too (and it starts again when that's gone).
        bool gaming = _feed.PerfFlag("pauseGaming", true) && front == "fullscreen";
        if (playing && !gaming)
        {
            _stopTimer?.Stop(); _stopTimer = null;
            if (!_listening) { _listening = true; viz.Post("viz-listen", true); }
        }
        else if (gaming && _listening)
        {
            _stopTimer?.Stop(); _stopTimer = null;
            _listening = false; viz.Post("viz-listen", false);
        }
        else if (_listening && _stopTimer == null)
            _stopTimer = Feed.Later(ListenTail, () => { _stopTimer = null; _listening = false; _viz?.Post("viz-listen", false); });

        // Floating (over everything, or the fallback): shown and hidden here.
        bool show = playing && seen;
        if (!_embedded && show != _shown)
        {
            if (show)
            {
                var s = PrimaryScreen.Get();
                viz.SetBounds(s.X, s.Y, s.W, s.H);
                viz.Show();
                if (_overlay) viz.BringToTop();   // over every window, but the island stays above it
            }
            else viz.Hide();
        }
        if (show != _shown) { _shown = show; viz.Post("viz-active", show); viz.SetQuiet(!show && !_listening); }
    }

    // --- Sound for the page ---

    void OnPageMessage(WebLayer layer, JsonElement m)
    {
        if (layer != _viz || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("audio", out var a)) return;
        if (a.GetString() == "start") AudioStart(layer);
        else if (a.GetString() == "stop") AudioStop();
    }

    void AudioStart(WebLayer layer)
    {
        if (++_audioUsers > 1) return;
        try
        {
            if (_ring == null && layer.Web != null)
            {
                var ring = layer.Web.Environment.CreateSharedBuffer((ulong)(16 + RingSamples * 4));
                lock (_ringLock) { _ring = ring; _ringPtr = ring.Buffer; _written = 0; }
                Marshal.WriteInt32(_ringPtr, 4, AudioTap.Shared.SampleRate);
                Marshal.WriteInt32(_ringPtr, 8, RingSamples);
                layer.Web.PostSharedBufferToScript(ring, CoreWebView2SharedBufferAccess.ReadOnly, "{\"pcm\":true}");
            }
        }
        catch (Exception ex) { _log.Warn("visualizer", "Visualiser: can't pass the sound to the page: " + ex.Message); }
        AudioTap.Shared.Samples += OnSamples;
        AudioTap.Shared.Acquire(this);
        if (!AudioTap.Shared.Listening) _log.Warn("visualizer", "Visualiser: can't hear the speakers, the shapes will move gently instead");
    }

    void AudioStop()
    {
        if (_audioUsers == 0 || --_audioUsers > 0) return;
        AudioTap.Shared.Samples -= OnSamples;
        AudioTap.Shared.Release(this);
    }

    // On the capture thread: straight into the ring, then the new total (which the page watches).
    void OnSamples(float[] block)
    {
        lock (_ringLock)
        {
            if (_ringPtr == IntPtr.Zero) return;
            int n = Math.Min(block.Length, RingSamples), from = block.Length - n;
            int at = (int)((uint)_written % RingSamples);
            int first = Math.Min(n, RingSamples - at);
            Marshal.Copy(block, from, _ringPtr + 16 + at * 4, first);
            if (n > first) Marshal.Copy(block, from + first, _ringPtr + 16, n - first);
            Marshal.WriteInt32(_ringPtr, 4, AudioTap.Shared.SampleRate);
            _written = unchecked(_written + n);
            Thread.MemoryBarrier();
            Marshal.WriteInt32(_ringPtr, 0, _written);
        }
    }

    void Destroy()
    {
        _gen++;
        _creating = false;
        _retryTimer?.Stop(); _retryTimer = null;
        _stopTimer?.Stop(); _stopTimer = null;
        if (_audioUsers > 0) { _audioUsers = 1; AudioStop(); }
        lock (_ringLock) { _ringPtr = IntPtr.Zero; }
        try { _ring?.Dispose(); } catch { }
        _ring = null;
        _viz?.Dispose();
        _viz = null;
        _shown = false; _embedded = false; _listening = false;
    }

    public void Dispose() { _style = "off"; Destroy(); }
}
