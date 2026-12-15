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
        WireHud();
        WireNotifications(); WireControls(); WireWeb();
    }

    // Each group of tabs wires its own data in its own file (Feeds/*.cs).
    partial void WireNotifications();
    partial void WireControls();
    partial void WireWeb();

    public IslandOverlay Overlay => _overlay;
    public string Describe() => $"hidden={_hidden} mini={_mini} desktop={_desktop} " + _overlay.Describe();

    // ---- PCC's own look: music look / bars / notch (kept as PCC has them) ----
    SKColor[] _album = { new(138, 180, 255), new(255, 143, 199), new(134, 198, 255) };
    bool _listening, _desktop, _mini, _hidden;
    System.Windows.Threading.DispatcherTimer? _lineTimer;

    long _hudStamp;

    void WireHud()
    {
        var ih = _host.IslandCtl;
        if (ih == null) return;
        if (ih._volume is { } vol)
            vol.Changed += (v, muted, ours) =>
            {
                if (ours || !ih.PopupsOn) return;
                Feed.Hud = new HudSnap("volume", v, muted, null, ++_hudStamp); Feed.Touch();
            };
        ih.Popped += p =>
        {
            if (p.Kind == "brightness" && p.Value is double b) { Feed.Hud = new HudSnap("brightness", (float)b, false, null, ++_hudStamp); Feed.Touch(); }
        };
        if (ih.Notifications is { } notes)
            notes.Arrived += n =>
            {
                if (!ih.PopupsOn) return;
                SKImage? icon = null;
                try { icon = SkImages.From(IslandNotifications.AppIcon(n.AppId), 72); } catch { }
                Feed.Hud = new HudSnap("notice", 0, false, new NoticeSnap(n.Order, n.App, n.AppId, n.Title, n.Body, new DateTimeOffset(n.At), icon, n.AppId != ""), ++_hudStamp);
                Feed.Touch();
            };
    }

    void UpdateLine()
    {
        var ih = _host.IslandCtl;
        PillLine? line = null;
        if (ih?.State is { } st)
        {
            try
            {
                var v = Pcc.Core.Island.IslandModel.Build(st, Pcc.Core.Island.IslandMedia.None, ih.Update, ih.Nudge, DateTime.Now, "");
                if (!v.Idle && !v.Pill.ShowsTrack && v.Pill.Text != "") line = new PillLine(v.Pill.Text, v.Pill.Side, v.Pill.Pulse);
            }
            catch { }
        }
        if (line != Feed.Line) { Feed.Line = line; Feed.Touch(); }
    }

    /// <summary>PCC's hide rules (from IslandHost): hidden by a rule or snoozed, over PCC itself, desktop in front.</summary>
    public void SetRules(bool hidden, bool mini, bool desktop)
    {
        if (hidden != _hidden) { _hidden = hidden; if (hidden) WithScene(s => s.Close()); _overlay.SetVisible(!hidden); }
        if (mini != _mini || desktop != _desktop) { _mini = mini; _desktop = desktop; if (mini) WithScene(s => s.Close()); UpdateLook(); }
    }

    /// <summary>Puts the island at the top of a screen (null = the main one), left, centre or right.</summary>
    public void PlaceOn(Pcc.App.Platform.Monitor? screen, string position)
    {
        var m = screen ?? Pcc.App.Platform.Monitors.Primary();
        if (m == null) return;
        int w = (int)(480 * m.Scale), h = (int)(300 * m.Scale);
        int left = m.Bounds.Left, right = m.Bounds.Right, margin = (int)(24 * m.Scale);
        int x = position switch { "left" => left + margin - (int)(76 * m.Scale), "right" => right - margin - w + (int)(76 * m.Scale), _ => (left + right) / 2 - w / 2 };
        _overlay.Place(Math.Max(left, Math.Min(x, right - w)), m.Bounds.Top, w, h);
    }

    void WirePccLook()
    {
        Feed.Bands = n => Pcc.App.Audio.AudioTap.Shared.Listening ? Pcc.App.Audio.AudioTap.Shared.Bands(n) : null;
        if (_host.IslandCtl is { } ih)
        {
            ih.StateChanged += _ => UpdateLook();
            ih.OptionsChanged += UpdateLook;
            ih.StateChanged += _ => UpdateLine();
        }
        // The line counts down (focus timer) and its clock moves: refresh it each second.
        _lineTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lineTimer.Tick += (_, _) => UpdateLine();
        _lineTimer.Start();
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
        Feed.Look = new PccLookSnap(look, colors, bars, ih?.Notch == true, _album, ih?.Options.Pet ?? "off", ih?.Options.Rest ?? "strip", _desktop, _mini);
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
        _lineTimer?.Stop();
        if (_listening) Pcc.App.Audio.AudioTap.Shared.Release(this);
        _overlay.Dispose();
    }
}
