// Runs the new Skia island: makes its overlay window at the top of the main screen and keeps its
// feed up to date from PCC's watchers. The old WPF island stays until every tab is ported.
using System;
using System.Collections.Generic;
using System.Windows;
using Pcc.App.Island;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed partial class SkiaIsland : IDisposable
{
    public readonly IslandFeed Feed = new();
    readonly IslandOverlay _overlay;
    IslandScene? _scene;
    readonly MediaWatcher _media;
    readonly Host _host;
    string _artKey = "";
    SKImage? _art, _icon;

    public SkiaIsland(Host host, MediaWatcher media, Func<Kit, IslandFeed, IEnumerable<Tab>> tabs)
    {
        _host = host; _media = media;
        var src = PresentationSource.FromVisual(Application.Current.MainWindow ?? new Window());
        double dpi = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.25;
        double sw = SystemParameters.PrimaryScreenWidth * dpi;
        int w = (int)(480 * dpi), h = (int)(300 * dpi), x = (int)(sw / 2 - w / 2);
        _overlay = new IslandOverlay(() => _scene = new IslandScene(Feed, tabs), x, 0, w, h);
        Feed.Changed += _overlay.Invalidate;
        Feed.PlayPause = media.Toggle; Feed.Next = media.Next; Feed.Previous = media.Previous;
        media.Changed += OnMedia;
        OnMedia(media.Current);
        WirePccLook();
        WireNotifications(); WireControls(); WireWeb();
    }

    // Each group of tabs wires its own data in its own file (Feeds/*.cs).
    partial void WireNotifications();
    partial void WireControls();
    partial void WireWeb();

    public IslandOverlay Overlay => _overlay;

    // ---- PCC's own look: music look / bars / notch (kept as PCC has them) ----
    SKColor[] _album = { new(138, 180, 255), new(255, 143, 199), new(134, 198, 255) };
    bool _listening;

    void WirePccLook()
    {
        Feed.Bands = n => Pcc.App.Audio.AudioTap.Shared.Listening ? Pcc.App.Audio.AudioTap.Shared.Bands(n) : null;
        if (_host.IslandCtl is { } ih)
        {
            ih.StateChanged += _ => UpdateLook();
            ih.OptionsChanged += UpdateLook;
        }
        UpdateLook();
    }

    void UpdateLook()
    {
        var ih = _host.IslandCtl;
        string look = "off", colors = "album"; bool bars = false;
        if (ih?.State is { } st)
        {
            if (st.TryGetProperty("musicLook", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.String && a.GetString() is { Length: > 0 } l) look = l;
            if (st.TryGetProperty("musicColors", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.String && b.GetString() is { Length: > 0 } co) colors = co;
            bars = st.TryGetProperty("musicBars", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        Feed.Look = new PccLookSnap(look, colors, bars, ih?.Notch == true, _album, ih?.Options.Pet ?? "off");
        bool want = _media.Current?.Playing == true && (bars || look != "off");
        if (want != _listening)
        {
            _listening = want;
            if (want) Pcc.App.Audio.AudioTap.Shared.Acquire(this); else Pcc.App.Audio.AudioTap.Shared.Release(this);
        }
        Feed.Touch();
    }
    public string Adapter => _overlay.Adapter;

    /// <summary>Runs something on the island's thread with its scene (dev commands).</summary>
    public void WithScene(Action<IslandScene> a) => _overlay.Post(() => { if (_scene != null) a(_scene); });

    void OnMedia(MediaInfo? m)
    {
        if (m == null || (m.Title == "" && m.Artist == "")) { Feed.Media = null; return; }
        string key = m.Title + "|" + m.Artist + "|" + m.App + "|" + (m.Art?.GetHashCode() ?? 0);
        if (key != _artKey)
        {
            _artKey = key;
            _art = SkImages.From(m.Art, 320);
            try { _icon = SkImages.From(IslandNotifications.AppIcon(m.App), 64); } catch { _icon = null; }
            if (MusicLook.AlbumColors(m.Art) is { } cols) _album = Array.ConvertAll(cols, x => x.Sk());
        }
        Feed.Media = new MediaSnap(m.Title, m.Artist, m.App, m.Playing, m.Position, m.Duration,
            m.PositionAt == default ? DateTimeOffset.Now : m.PositionAt, _art, _icon, true, true);
        UpdateLook();
    }

    public void Dispose()
    {
        _media.Changed -= OnMedia;
        if (_listening) Pcc.App.Audio.AudioTap.Shared.Release(this);
        _overlay.Dispose();
    }
}
