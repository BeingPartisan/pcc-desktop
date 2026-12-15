// The Launcher tab, ported from NotchPixel (docs/notchpixel-tabs-controls.md section 2): three capture
// buttons (Screenshot opens the capture view, Snip, Record with its pulsing ring) over a row of app
// slots that lift, grow and glow in their icon's colour on hover. PCC's pins stay PCC's: more than six
// scroll sideways with the wheel, hovering one shows × to unpin, and an empty slot pins an app.
// The capture view (height 268) is NotchPixel's cover flow / grid of PCC's screenshots and recordings.
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class LauncherTab : Tab
{
    public LauncherTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Launcher;
    public override float Height => _kind != null ? 268 : 160;

    int? _kind;                 // null = launcher; 0 = screenshots, 1 = recordings
    bool? _gridSaved;
    bool _grid { get => _gridSaved ??= Feed.Flag("launcherGrid"); set { _gridSaved = value; Feed.SetFlag("launcherGrid", value); } }
    int _overlay = -1;
    readonly NpSpring _pos = new(SpringSpec.Of(0.42f, 0.86f), 0), _gridScroll = new(SpringSpec.Of(0.38f, 1f), 0);
    float _maxScroll;
    float _first, _firstTarget;    // first pin shown (sideways scroll)
    readonly Dictionary<SKImage, SKColor> _tints = new();
    readonly SKPaint _glow = new() { IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8) };
    readonly SKPaint _dash = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0) };
    readonly SKPaint _img = new() { IsAntialias = true };
    static readonly string[] KindNames = { "Screenshots", "Recordings" };

    static SKColor Fg(float a) => Kit.T(255, a);

    IReadOnlyList<CaptureItem> Caps => (_kind == 1 ? Feed.Launcher?.Recordings : Feed.Launcher?.Shots) ?? [];
    int Selected => Math.Clamp((int)MathF.Round(_pos.Target), 0, Math.Max(0, Caps.Count - 1));

    public override void Step(float dt) { _pos.Step(dt); _gridScroll.Step(dt); }

    /// <summary>The file behind a screenshot / recording card (for dragging it out).</summary>
    public string? CapturePath(int i) { var caps = Caps; return i >= 0 && i < caps.Count ? caps[i].Path : null; }

    public override void Draw(SKCanvas c, SKRect r, float a)
    {
        Feed.Seen(ref Feed.LauncherSeen);
        if (!_pos.Settled || !_gridScroll.Settled) K.Animating = true;
        if (_kind != null && r.Height > 200) { Feed.Seen(ref Feed.CapturesSeen); Capture(c, r, a); return; }
        var inner = new SKRect(r.Left + 16, r.Top + 28, r.Right - 16, r.Bottom - 12);
        var lo = Feed.Launcher;
        float bw = (inner.Width - 16) / 3;
        CaptureButton(c, SKRect.Create(inner.Left, inner.Top, bw, 36), "Camera", "Screenshot", Hit.Screenshot, a);
        CaptureButton(c, SKRect.Create(inner.Left + bw + 8, inner.Top, bw, 36), "Scissors", "Snip", Hit.Snip, a);
        CaptureButton(c, SKRect.Create(inner.Left + (bw + 8) * 2, inner.Top, bw, 36), null, "Record", Hit.ScreenRecord, a);

        float y0 = inner.Top + 48, sw = (inner.Width - 30) / 6;
        var pins = lo?.Pins ?? [];
        int slots = Math.Max(6, pins.Count);
        _firstTarget = Math.Clamp(_firstTarget, 0, Math.Max(0, pins.Count - 6));
        _first = K.Smooth(_first, _firstTarget, 14);
        c.Save();
        c.ClipRect(new SKRect(r.Left + 6, y0 - 6, r.Right - 6, inner.Bottom + 2), SKClipOperation.Intersect, true);
        for (int i = 0; i < slots; i++)
        {
            float x = inner.Left + (i - _first) * (sw + 6);
            if (x + sw < r.Left || x > r.Right) continue;
            Slot(c, SKRect.Create(x, y0, sw, inner.Bottom - y0), i < pins.Count ? pins[i] : null, i, a, x >= inner.Left - 2 && x + sw <= inner.Right + 2);
        }
        c.Restore();
    }

    void CaptureButton(SKCanvas c, SKRect R, string? icon, string label, Hit hit, float a)
    {
        float hover = K.Hover(hit, R), press = K.Press(hit, R);
        c.Save(); float s = 1 - 0.05f * press; c.Scale(s, s, R.MidX, R.MidY);
        // PCC hands recording to Windows' Snipping Tool, so the island never shows it as recording.
        K.Round(c, R, 13, Kit.Wh((int)(18 + 12 * hover), a));
        float tw = K.Measure(K.Caption, label), ix = R.MidX - tw / 2 - 9;
        if (icon != null) K.Icon(c, icon, ix, R.MidY, 15, Kit.T(230, a));
        else K.Circle(c, ix, R.MidY, 5, Kit.A(Kit.Red, 255 * a));
        K.Text(c, label, ix + 11, R.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(240, a));
        c.Restore();
        K.AddHit(hit, R);
    }

    void Slot(SKCanvas c, SKRect R, LaunchPin? pin, int i, float a, bool whole)
    {
        float hover = K.Hover(Hit.LaunchSlot, R, i), press = K.Press(Hit.LaunchSlot, R, i);
        var tile = SKRect.Create(R.MidX - 21, R.Top + 4 - 3 * hover, 42, 42);
        c.Save();
        float s = 1 + 0.06f * hover - 0.1f * press; c.Scale(s, s, tile.MidX, tile.MidY);
        if (pin == null)
        {
            _dash.Color = Kit.T((int)(64 + 48 * hover), a);
            c.DrawRoundRect(tile, K.R(12), K.R(12), _dash);
            K.Icon(c, "Plus", tile.MidX, tile.MidY, 16, Kit.T((int)(112 + 80 * hover), a));
        }
        else
        {
            var tint = pin.Image != null ? Tint(pin.Image) : Kit.Accent;
            if (hover > 0.01f)
            {
                _glow.Color = Kit.A(tint, 128 * hover * a);
                c.DrawRoundRect(SKRect.Create(tile.Left + 4, tile.Top + 10, tile.Width - 8, tile.Height - 6), K.R(12), K.R(12), _glow);
            }
            K.Round(c, tile, 12, Kit.A(Kit.Fill, 255 * a));
            K.Round(c, tile, 12, Kit.A(tint, (42 + 26 * hover) * a));
            var dest = tile; dest.Inflate(-8, -8);
            if (pin.Image != null) K.Image(c, pin.Image, dest, a);
            else K.Icon(c, pin.Icon ?? "AppWindow", tile.MidX, tile.MidY, 20, Kit.T(224, a));
        }
        c.Restore();
        string label = pin == null ? "Add" : pin.Name;
        float maxW = R.Width - 4;
        if (pin != null || K.Measure(K.Caption, label) <= maxW)
            K.Text(c, K.Ellipsize(label, K.Caption, maxW), R.MidX, R.Top + 62, SKTextAlign.Center, K.Caption, pin == null ? Kit.T(128, a) : Kit.T((int)(176 + 79 * hover), a));
        if (!whole) return;
        K.AddHit(Hit.LaunchSlot, R, i);
        // PCC: hover a pin and press × to unpin it.
        if (pin != null && hover > 0.01f)
        {
            var x = SKRect.Create(tile.Right - 10, tile.Top - 6, 16, 16);
            float xh = K.Hover(Hit.LaunchUnpin, x, i);
            K.Circle(c, x.MidX, x.MidY, 8, Kit.A(Kit.Lerp(new SKColor(0x2C, 0x2C, 0x2E), new SKColor(0x48, 0x48, 0x4A), xh), 255 * a * hover));
            K.Icon(c, "X", x.MidX, x.MidY, 10, Kit.T(255, a * hover));
            K.AddHit(Hit.LaunchUnpin, x, i);
        }
    }

    /// <summary>The icon's own colour (NotchPixel's IconTint: saturation-weighted mean, "Strong" swatch), cached per image.</summary>
    SKColor Tint(SKImage img)
    {
        if (_tints.TryGetValue(img, out var t)) return t;
        t = Kit.Accent;
        try
        {
            using var bmp = new SKBitmap(12, 12, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using (var cv = new SKCanvas(bmp)) { cv.Clear(SKColors.Transparent); cv.DrawImage(img, SKRect.Create(0, 0, 12, 12), new SKSamplingOptions(SKFilterMode.Linear), null); }
            double rr = 0, gg = 0, bb = 0, ws = 0;
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 12; x++)
                {
                    var p = bmp.GetPixel(x, y);
                    if (p.Alpha <= 160) continue;
                    p.ToHsl(out _, out float s, out float l); s /= 100; l /= 100;
                    double w = s * s * (1 - Math.Abs(l - 0.55) * 1.6);
                    if (w <= 0) continue;
                    rr += p.Red * w; gg += p.Green * w; bb += p.Blue * w; ws += w;
                }
            if (ws > 0)
            {
                var m = new SKColor((byte)(rr / ws), (byte)(gg / ws), (byte)(bb / ws));
                m.ToHsl(out float h, out float ss, out _);
                if (ss / 100 >= 0.12f) t = SKColor.FromHsl(h, MathF.Min(100, ss * 1.2f), 66);
            }
        }
        catch { }
        if (_tints.Count > 64) _tints.Clear();
        return _tints[img] = t;
    }

    // ---------- capture view ----------
    void Capture(SKCanvas c, SKRect r, float a)
    {
        var inner = new SKRect(r.Left + 16, r.Top + 28, r.Right - 16, r.Bottom - 12);
        var caps = Caps;
        Header(c, inner, a);
        var body = new SKRect(inner.Left, inner.Top + 30, inner.Right, inner.Bottom - 38);
        if (caps.Count == 0)
        {
            K.Icon(c, _kind == 1 ? "Video" : "Camera", body.MidX, body.MidY - 22, 24, Kit.T(128, a));
            K.Text(c, _kind == 1 ? "No recordings yet" : "No screenshots yet", body.MidX, body.MidY + 10, SKTextAlign.Center, K.Title, Kit.T(204, a));
            K.Text(c, "Make one below and it shows up here.", body.MidX, body.MidY + 28, SKTextAlign.Center, K.Body, Kit.T(153, a));
        }
        else if (_grid) Grid(c, r, body, caps, a);
        else CoverFlow(c, r, body, caps, a);
        Footer(c, inner, caps.Count, a);
    }

    void Header(SKCanvas c, SKRect inner, float a)
    {
        float y = inner.Top + 12;
        K.Icon(c, "ChevronLeft", inner.Left + 7, y, 16, Kit.T(204, a));
        K.AddHit(Hit.CaptureBack, SKRect.Create(inner.Left - 6, inner.Top - 2, 30, 28));
        K.Icon(c, _grid ? "GalleryHorizontal" : "LayoutGrid", inner.Right - 9, y, 15, Kit.T(204, a));
        K.AddHit(Hit.CaptureGridToggle, SKRect.Create(inner.Right - 24, inner.Top - 2, 30, 28));
        float total = KindNames.Sum(n => K.Measure(K.Caption, n) + 20) + 4 * (KindNames.Length - 1);
        float x = inner.MidX - total / 2;
        for (int k = 0; k < KindNames.Length; k++)
        {
            float wk = K.Measure(K.Caption, KindNames[k]) + 20;
            var seg = SKRect.Create(x, y - 11, wk, 22);
            if (k == _kind) K.Round(c, seg, 11, Kit.T(31, a));
            K.Text(c, KindNames[k], seg.MidX, y + 4, SKTextAlign.Center, K.Caption, k == _kind ? Kit.T(242, a) : Kit.T(140, a));
            K.AddHit(Hit.CaptureTab, seg, k);
            x += wk + 4;
        }
    }

    static (float X, float Scale, float Turn, float Alpha) Place(float d)
    {
        float ad = MathF.Abs(d), n = MathF.Min(ad, 1), f = MathF.Max(ad - 1, 0);
        return (MathF.Sign(d) * (0.72f * n + 0.24f * f), 1 - 0.22f * n - 0.04f * f, Math.Clamp(d, -1, 1),
            Math.Clamp(1 - 0.22f * f - (ad > 2.2f ? ad - 2.2f : 0), 0, 1));
    }

    void CoverFlow(SKCanvas c, SKRect r, SKRect body, IReadOnlyList<CaptureItem> caps, float a)
    {
        float pos = _pos.Value;
        float cw = MathF.Min(212, body.Width * 0.58f), ch = MathF.Min(cw * 9 / 16, body.Height - 6);
        if (ch < 12) return;
        cw = ch * 16 / 9;
        float persp = cw * 1.7f;
        int sel = Selected;
        c.Save();
        c.ClipRect(new SKRect(r.Left + 6, body.Top - 4, r.Right - 6, body.Bottom + 4));
        var order = Enumerable.Range(0, caps.Count).Where(i => MathF.Abs(i - pos) < 3.2f).OrderByDescending(i => MathF.Abs(i - pos)).ToList();
        foreach (int i in order)
        {
            var p = Place(i - pos);
            if (p.Alpha <= 0.01f) continue;
            float cx = body.MidX + p.X * cw, cy = body.MidY, ang = p.Turn * 50 * MathF.PI / 180;
            bool ov = i == sel && _overlay == i;
            c.Save();
            c.Translate(cx, cy);
            c.Concat(new SKMatrix(MathF.Cos(ang), 0, 0, 0, 1, 0, MathF.Sin(ang) / persp, 0, 1));
            c.Scale(p.Scale);
            Card(c, SKRect.Create(-cw / 2, -ch / 2, cw, ch), caps[i], a * p.Alpha, ov, true);
            c.Restore();
            float hw = cw * p.Scale * MathF.Max(MathF.Cos(ang), 0.45f) / 2;
            K.AddHit(Hit.CaptureCard, new SKRect(cx - hw, cy - ch * p.Scale / 2, cx + hw, cy + ch * p.Scale / 2), i);
            if (ov) ActionHits(new SKRect(cx - cw / 2, cy - ch / 2, cx + cw / 2, cy + ch / 2), true, i);
        }
        c.Restore();
        if (sel > 0) RoundNav(c, body.Left + 14, body.MidY, "ChevronLeft", Hit.CapturePrevious, a);
        if (sel < caps.Count - 1) RoundNav(c, body.Right - 14, body.MidY, "ChevronRight", Hit.CaptureNext, a);
    }

    void Grid(SKCanvas c, SKRect r, SKRect body, IReadOnlyList<CaptureItem> caps, float a)
    {
        float cw = (body.Width - 18) / 4, ch = cw * 9 / 16;
        int rows = (caps.Count + 3) / 4;
        float pitch = ch + 6;
        _maxScroll = MathF.Max(0, rows * pitch - 6 - body.Height);
        float sc = _gridScroll.Value;
        c.Save(); c.ClipRect(body);
        for (int i = 0; i < caps.Count; i++)
        {
            float y = body.Top + (i / 4) * pitch - sc;
            if (y > body.Bottom || y + ch < body.Top) continue;
            var cell = SKRect.Create(body.Left + (i % 4) * (cw + 6), y, cw, ch);
            bool ov = _overlay == i;
            Card(c, cell, caps[i], a, ov, false);
            var vis = SKRect.Intersect(cell, body);
            if (!vis.IsEmpty) K.AddHit(Hit.CaptureCard, vis, i);
            if (ov && cell.Top >= body.Top - 1 && cell.Bottom <= body.Bottom + 1) ActionHits(cell, false, i);
        }
        c.Restore();
        if (_maxScroll > 0)
        {
            float th = MathF.Max(18, body.Height * body.Height / (body.Height + _maxScroll));
            float ty = body.Top + (body.Height - th) * (Math.Clamp(sc, 0, _maxScroll) / _maxScroll);
            K.FillP.Color = Kit.T(64, a); c.DrawRoundRect(SKRect.Create(r.Right - 7, ty, 2, th), 1, 1, K.FillP);
            if (_gridScroll.Target > 0.5f) RoundNav(c, body.MidX, body.Top + 15, "ChevronUp", Hit.CapturePrevious, a);
            if (_gridScroll.Target < _maxScroll - 0.5f) RoundNav(c, body.MidX, body.Bottom - 15, "ChevronDown", Hit.CaptureNext, a);
        }
    }

    void Card(SKCanvas c, SKRect R, CaptureItem cap, float a, bool overlay, bool big)
    {
        var rr = new SKRoundRect(R, K.R(big ? 12 : 7));
        c.Save(); c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
        if (cap.Thumb != null) K.Cover(c, cap.Thumb, R, a);
        else { K.Rect(c, R, Kit.T(20, a)); K.Icon(c, cap.Video ? "Video" : "Image", R.MidX, R.MidY, big ? 22 : 14, Kit.T(96, a)); }
        if (cap.Video && !overlay)
        {
            float pr = big ? 15 : 9;
            K.Circle(c, R.MidX, R.MidY, pr, new SKColor(0, 0, 0, (byte)(140 * a)));
            K.Icon(c, "Play", R.MidX + pr * 0.08f, R.MidY, pr * 0.95f, Kit.T(242, a));
        }
        if (overlay) { K.Rect(c, R, new SKColor(0, 0, 0, (byte)(158 * a))); ActionButtons(c, R, big, a); }
        c.Restore();
        K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = Kit.T(overlay ? 153 : 38, a);
        c.DrawRoundRect(rr, K.StrokeP);
    }

    static readonly (string Icon, string Label, Hit Hit)[] Actions = { ("Copy", "Copy", Hit.CaptureCopy), ("Folder", "Folder", Hit.CaptureFolder), ("ExternalLink", "Open", Hit.CaptureOpen) };

    static SKRect[] ButtonRects(SKRect R, bool big)
    {
        float bw = big ? 58 : MathF.Min(24, (R.Width - 8) / 3), bh = big ? 44 : MathF.Min(24, R.Height - 6), gap = big ? 6 : 3;
        float total = bw * 3 + gap * 2, x = R.MidX - total / 2, y = R.MidY - bh / 2;
        return Enumerable.Range(0, 3).Select(k => SKRect.Create(x + k * (bw + gap), y, bw, bh)).ToArray();
    }

    void ActionButtons(SKCanvas c, SKRect R, bool big, float a)
    {
        var rects = ButtonRects(R, big);
        for (int k = 0; k < 3; k++)
        {
            var b = rects[k];
            K.Round(c, b, big ? 10 : b.Height / 2, Kit.T(36, a));
            var col = Kit.T(242, a);
            if (big) { K.Icon(c, Actions[k].Icon, b.MidX, b.Top + 16, 15, col); K.Text(c, Actions[k].Label, b.MidX, b.Bottom - 8, SKTextAlign.Center, K.Caption, col); }
            else K.Icon(c, Actions[k].Icon, b.MidX, b.MidY, 12, col);
        }
    }

    void ActionHits(SKRect R, bool big, int index)
    {
        var rects = ButtonRects(R, big);
        for (int k = 0; k < 3; k++) K.AddHit(Actions[k].Hit, rects[k], index);
    }

    void RoundNav(SKCanvas c, float x, float y, string icon, Hit hit, float a)
    {
        K.Circle(c, x, y, 14, new SKColor(0, 0, 0, (byte)(166 * a)));
        K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = Kit.T(51, a);
        c.DrawCircle(x, y, 14, K.StrokeP);
        K.Icon(c, icon, x, y, 16, Kit.T(242, a));
        K.AddHit(hit, SKRect.Create(x - 18, y - 18, 36, 36));
    }

    void Footer(SKCanvas c, SKRect inner, int count, float a)
    {
        float y = inner.Bottom - 13;
        if (count > 0) K.Text(c, _grid ? $"{count}" : $"{Selected + 1} / {count}", inner.Left, y + 4, SKTextAlign.Left, K.Mono, Kit.T(128, a));
        K.Icon(c, "Folder", inner.Right - 9, y, 15, Kit.T(179, a));
        K.AddHit(Hit.CaptureFolder, SKRect.Create(inner.Right - 24, y - 13, 30, 26), -1);
        bool rec = _kind == 1;
        string label = rec ? "Record screen" : "Take screenshot";
        float bw = 35 + K.Measure(K.Caption, label) + 16;
        var b = SKRect.Create(inner.MidX - bw / 2, y - 14, bw, 28);
        float hover = K.Hover(Hit.CaptureTake, b), press = K.Press(Hit.CaptureTake, b);
        c.Save(); float s = 1 - 0.05f * press; c.Scale(s, s, b.MidX, b.MidY);
        K.Round(c, b, 14, Kit.A(Kit.Lerp(Kit.Ink, Kit.White, hover), 255 * a));
        var tc = Kit.A(Kit.Dark, 255 * a);
        float ix = b.Left + 21;
        if (rec) K.Circle(c, ix, y, 5, Kit.A(Kit.Red, 255 * a));
        else K.Icon(c, "Camera", ix, y, 14, tc);
        K.Text(c, label, ix + 14, y + 4, SKTextAlign.Left, K.Caption, tc);
        c.Restore();
        K.AddHit(Hit.CaptureTake, b);
    }

    void Open(int? kind)
    {
        if (kind != _kind) { _pos.Snap(0); _gridScroll.Snap(0); _overlay = -1; }
        _kind = kind;
        Feed.Resize?.Invoke();
    }

    // ---------- input ----------
    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        var caps = Caps;
        string Path(int i) => i >= 0 && i < caps.Count ? caps[i].Path : "";
        switch (hit)
        {
            case Hit.Screenshot: Open(0); return true;
            case Hit.Snip: Feed.Run("snip"); return true;
            case Hit.ScreenRecord: Feed.Run("record"); return true;
            case Hit.LaunchSlot:
                var pins = Feed.Launcher?.Pins ?? [];
                Feed.Run(index < pins.Count ? "launch" : "pin-pick", index);
                return true;
            case Hit.LaunchUnpin: Feed.Run("unpin", index); return true;
            case Hit.CaptureBack: Open(null); return true;
            case Hit.CaptureTab: Open(index); return true;
            case Hit.CaptureGridToggle: _grid = !_grid; _overlay = -1; return true;
            case Hit.CaptureCard:
                if (_grid || index == Selected) _overlay = _overlay == index ? -1 : index;
                else { _pos.SetTarget(index); _overlay = -1; }
                return true;
            case Hit.CapturePrevious:
                if (_grid) _gridScroll.SetTarget(MathF.Max(0, _gridScroll.Target - 60));
                else { _pos.SetTarget(Math.Max(0, Selected - 1)); _overlay = -1; }
                return true;
            case Hit.CaptureNext:
                if (_grid) _gridScroll.SetTarget(MathF.Min(_maxScroll, _gridScroll.Target + 60));
                else { _pos.SetTarget(Math.Min(caps.Count - 1, Selected + 1)); _overlay = -1; }
                return true;
            case Hit.CaptureCopy: Feed.Run("cap-copy|" + Path(index)); _overlay = -1; return true;
            case Hit.CaptureOpen: Feed.Run("cap-open|" + Path(index)); _overlay = -1; return true;
            case Hit.CaptureFolder:
                if (index < 0) Feed.Run("captures-folder", _kind ?? 0);
                else { Feed.Run("cap-folder|" + Path(index)); _overlay = -1; }
                return true;
            case Hit.CaptureTake: Feed.Run(_kind == 1 ? "record" : "screenshot"); return true;
        }
        return false;
    }

    public override bool Wheel(float notches, bool horizontal)
    {
        if (notches == 0) return false;
        if (_kind != null)
        {
            var caps = Caps;
            if (caps.Count == 0) return false;
            if (_grid)
            {
                if (horizontal || _maxScroll <= 0) return false;
                _gridScroll.SetTarget(Math.Clamp(_gridScroll.Target + notches * 40, 0, _maxScroll));
                return true;
            }
            int next = Math.Clamp(Selected + (notches > 0 ? 1 : -1), 0, caps.Count - 1);
            if (next == Selected) return false;
            _pos.SetTarget(next); _overlay = -1;
            return true;
        }
        int n = Feed.Launcher?.Pins.Count ?? 0;
        if (n <= 6) return false;
        float t = Math.Clamp(_firstTarget + (notches > 0 ? 1 : -1), 0, n - 6);
        if (t == _firstTarget) return false;
        _firstTarget = t;
        return true;
    }
}
