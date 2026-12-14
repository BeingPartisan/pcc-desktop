// The new island, drawn like NotchPixel's (spec sections 1-10): a #0B0B0C rounded shape centred at
// the top, 6 DIP down, that springs between the closed pill and the 400-wide card; hover opens it
// after 0.15 s and leaving for 0.2 s closes it; the card's content cross-fades with the open progress;
// tabs switch by fading out, swapping and resizing; a 1 DIP white hairline (alpha 20) on top.
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class IslandScene : IOverlayScene
{
    readonly Kit _k = new();
    readonly IslandFeed _feed;
    readonly IslandModel _m = new();
    readonly MediaTab _media;
    readonly Dictionary<Panel, Tab> _tabs = new();
    float _stageW = 480;
    double _now, _hoverSince = -1, _leftSince = -1;
    bool _animating = true, _pinned;
    float _wheelSum;
    Panel _drawnPanel;

    public IslandScene(IslandFeed feed, Func<Kit, IslandFeed, IEnumerable<Tab>> extraTabs)
    {
        _feed = feed;
        _media = new MediaTab(_k, feed);
        _tabs[Panel.Media] = _media;
        foreach (var t in extraTabs(_k, feed)) _tabs[t.Id] = t;
        _m.Allowed = p => _tabs.TryGetValue(p, out var t) && t.Available;
        _m.HeightOf = p => _tabs.TryGetValue(p, out var t) ? t.Height : 150;
        _m.Start(_tabs.Keys.FirstOrDefault(p => p != Panel.Media));
    }

    public IslandModel Model => _m;

    /// <summary>Opens and keeps the island open until Close (dev commands, clicks).</summary>
    public void Open(bool pin) { _pinned = pin; _m.Open(); }
    public void Close() { _pinned = false; _m.Close(); }
    public void SelectTab(Panel p) => _m.SelectTab(p);

    SKRect ShapeRect
    {
        get
        {
            float w = _m.W.Value * _m.Bump.Value, h = _m.H.Value * _m.Bump.Value;
            float left = (_stageW - w) / 2f;
            return new SKRect(left, _m.Top.Value, left + w, _m.Top.Value + h);
        }
    }

    public SKRect Bounds => ShapeRect;

    public bool Catches(float x, float y) => HoverZone().Contains(x, y) && (_m.Mode == Mode.Expanded || ShapeRect.Contains(x, y));

    SKRect HoverZone()
    {
        var r = ShapeRect;
        if (_m.Mode == Mode.Expanded) { r.Inflate(12, 12); r.Top = 0; }
        return r;
    }

    // ---------- per frame ----------
    public bool Step(double dt, OverlayPointer p)
    {
        _now += dt;
        _k.Now = _now; _k.Dt = (float)Math.Clamp(dt, 0, 0.1);
        _k.Pointer = p.Inside ? new SKPoint(p.X, p.Y) : null;
        _k.PointerDown = p.LeftDown;

        var media = _feed.Media;
        bool hadMusic = _m.HasMusic;
        _m.HasMusic = media != null;
        if (hadMusic != _m.HasMusic) _m.Refresh();
        _media.Update(media, _m.Mode == Mode.Expanded && _m.Shown == Panel.Media, _m.TrackChanged);

        // Hover: open after 0.15 s in the zone, close 0.2 s after leaving it.
        bool inZone = p.Inside && HoverZone().Contains(p.X, p.Y);
        bool timing = false;
        if (_m.Mode != Mode.Expanded)
        {
            _leftSince = -1;
            if (inZone) { if (_hoverSince < 0) _hoverSince = _now; if (_now - _hoverSince >= 0.15) { _m.Open(); _hoverSince = -1; } else timing = true; }
            else _hoverSince = -1;
        }
        else
        {
            _hoverSince = -1;
            if (inZone || _pinned || p.LeftDown) _leftSince = -1;
            else { if (_leftSince < 0) _leftSince = _now; if (_now - _leftSince >= 0.2) { _m.Close(); _leftSince = -1; } else timing = true; }
        }
        if (!_m.Allowed(_m.Panel) && _m.Mode == Mode.Expanded && _tabs.Keys.FirstOrDefault(_m.Allowed) is var first) _m.SelectTab(first);

        _m.Step((float)dt);
        if (_m.Mode == Mode.Expanded && _tabs.TryGetValue(_m.Panel, out var tab)) tab.Step(_k.Dt);
        return _m.Moving || _animating || timing || inZone;
    }

    public void Draw(SKCanvas c, float widthDip, float heightDip)
    {
        _stageW = widthDip;
        _k.Animating = false;
        _k.ClearHits();
        if (_drawnPanel != _m.Panel) { _drawnPanel = _m.Panel; _k.ClearHover(); }

        var r = ShapeRect;
        float radius = _m.Radius;
        using var path = new SKPath();
        path.AddRoundRect(new SKRoundRect(r, radius));
        _k.AddHit(Hit.Body, r);
        _k.FillP.Color = Kit.Fill;
        c.DrawPath(path, _k.FillP);

        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, true);
        float q = _m.Q, K = _m.CompactAlpha, x = _m.ContentAlpha;
        bool expanded = _m.Mode == Mode.Expanded;
        bool onMedia = _m.Panel == Panel.Media;
        var art = SKRect.Create(r.Left + _m.ArtX.Value, r.Top + _m.ArtY.Value, _m.ArtSize.Value, _m.ArtSize.Value);
        _media.ArtRect = art;
        if (_m.HasMusic)
        {
            _media.DrawBackground(c, r, onMedia, x, K, art);
            float artAlpha = onMedia || !expanded ? 1 : K;
            _media.DrawArt(c, art, _m.ArtRadius.Value, onMedia, x, artAlpha);
            _media.DrawCompact(c, r, K, _m.ShowTitle);
        }
        if ((expanded || q > 0.3f) && x > 0.001f && _tabs.TryGetValue(_m.Panel, out var tab))
        {
            int hits = _k.HitCount, save = c.Save();
            try { tab.Draw(c, r, x); }
            catch (Exception e) { _k.Text(c, "This tab hit a problem: " + e.Message, r.Left + 22, r.Top + 60, SKTextAlign.Left, _k.Caption, Kit.T(153, x)); }
            finally { c.RestoreToCount(save); }
            if (!expanded) _k.DropHitsFrom(hits);
            TabBar(c, r, x);
        }
        c.Restore();

        // The hairline border, on top.
        var b = r; b.Inflate(-0.5f, -0.5f);
        _k.StrokeP.StrokeWidth = 1; _k.StrokeP.Color = new SKColor(255, 255, 255, 20);
        c.DrawRoundRect(b, MathF.Max(0, radius - 0.5f), MathF.Max(0, radius - 0.5f), _k.StrokeP);
        _animating = _k.Animating;
    }

    static readonly Panel[] Order = { Panel.Media, Panel.Web, Panel.Notifications, Panel.Chat, Panel.Mail, Panel.Agents, Panel.Shelf, Panel.Clipboard,
        Panel.Widgets, Panel.Controls, Panel.Launcher, Panel.Deck, Panel.Tiles, Panel.Call };

    static string IconOf(Panel p) => p switch
    {
        Panel.Media => "Music", Panel.Web => "Globe", Panel.Notifications => "Bell", Panel.Chat => "MessageCircle", Panel.Mail => "Mail",
        Panel.Agents => "Terminal", Panel.Shelf => "Folder", Panel.Clipboard => "Clipboard", Panel.Widgets => "LayoutGrid",
        Panel.Controls => "SlidersHorizontal", Panel.Launcher => "GripHorizontal", Panel.Deck => "Smartphone", Panel.Tiles => "Gauge",
        Panel.Call => "Headphones", _ => "Square",
    };

    void TabBar(SKCanvas c, SKRect r, float alpha)
    {
        var tabs = Order.Where(_m.Allowed).ToArray();
        if (tabs.Length < 2) return;
        const float size = 12, pitch = 22, top = 7;
        float total = tabs.Length * pitch + 10;
        float x0 = r.MidX - total / 2f;
        float cy = r.Top + top + size / 2;
        for (int i = 0; i < tabs.Length; i++)
        {
            float cx = x0 + i * pitch;
            bool sel = tabs[i] == _m.Panel;
            _k.Icon(c, IconOf(tabs[i]), cx, cy, size * 1.25f, Kit.T(sel ? 255 : 102, alpha));
            if (sel)
            {
                float sq = MathF.Max(2, size * 0.22f);
                float scx = Kit.SnapCentre(c, cx, size * 1.25f);
                _k.PixelSquare(c, scx, cy + size * 0.5f + size * 0.32f, sq, Kit.A(Kit.Accent, 255 * alpha));
            }
            _k.AddHit(Hit.Tab, SKRect.Create(cx - pitch / 2, r.Top, pitch, top + size + 8), (int)tabs[i]);
        }
        float gx = x0 + tabs.Length * pitch + 10;
        _k.Rect(c, SKRect.Create(gx - pitch / 2 - 5 - 0.5f, cy - size * 0.45f, 1, size * 0.9f), Kit.T(46, alpha));
        _k.Icon(c, "Settings", gx, cy, size * 1.15f, Kit.T(102, alpha));
        _k.AddHit(Hit.Settings, SKRect.Create(gx - pitch / 2, r.Top, pitch, top + size + 8));
    }

    // ---------- input ----------
    public void MouseDown(float x, float y, bool right)
    {
        var h = _k.HitAt(x, y);
        _k.Pressed = h is { } hh ? (hh.Kind, hh.Index) : null;
        _k.PointerDown = true;
        if (h is { } d && _tabs.TryGetValue(_m.Panel, out var tab)) tab.Down(d.Kind, d.Index, new SKPoint(x, y));
    }

    public void MouseUp(float x, float y, bool right)
    {
        var pressed = _k.Pressed;
        _k.PointerDown = false;
        var h = _k.HitAt(x, y);
        _k.Pressed = null;
        if (h is not { } hit) return;
        // Sliders and the progress bar finish wherever the button comes up.
        if (pressed is { } pr && pr.Item1 is Hit.Progress or Hit.BrightnessSlider or Hit.VolumeSlider or Hit.MusicVolume) hit = (pr.Item1, pr.Item2, hit.Rect);
        else if (pressed != (hit.Kind, hit.Index)) return;
        var pt = new SKPoint(x, y);
        switch (hit.Kind)
        {
            case Hit.Tab: _m.SelectTab((Panel)hit.Index); return;
            case Hit.Settings: _feed.Do(_feed.OpenSettings); return;
            case Hit.Body: if (_m.Mode != Mode.Expanded) _m.Open(); return;
        }
        if (_m.Panel == Panel.Media && _media.Click(hit.Kind, hit.Index, pt, right)) return;
        if (_tabs.TryGetValue(_m.Panel, out var tab)) tab.Click(hit.Kind, hit.Index, pt, right);
    }

    public void Wheel(float x, float y, int delta, bool horizontal)
    {
        if (_m.Mode != Mode.Expanded) return;
        if (_tabs.TryGetValue(_m.Panel, out var tab) && tab.Wheel(-delta / 120f, horizontal)) { _wheelSum = 0; return; }
        if (horizontal) return;
        _wheelSum += delta;
        if (MathF.Abs(_wheelSum) < 120) return;
        int dir = _wheelSum <= 0 ? 1 : -1;
        _wheelSum = 0;
        var tabs = Order.Where(_m.Allowed).ToList();
        if (tabs.Count < 2) return;
        int i = tabs.IndexOf(_m.Shown);
        _m.SelectTab(tabs[((i < 0 ? 0 : i) + dir + tabs.Count) % tabs.Count]);
    }
}
