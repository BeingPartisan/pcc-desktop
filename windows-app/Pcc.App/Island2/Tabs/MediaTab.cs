// The Music tab and the closed music pill, ported from NotchPixel (spec section 8): album art that
// springs between the pill and the card, flips on a track change and shrinks/dims when paused; the
// app badge; the marquee title with its swap animation; previous / morphing play-pause / next; the
// travelling sine-wave progress with its pill knob and scrub tip; times; the album "look" background
// (blurred colour streaks plus a glow behind the art) and its palette button; the pill's pixel meter.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class MediaTab : Tab
{
    public MediaTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Media;
    public override float Height => 166;
    public override bool Available => Feed.Media != null;

    MediaSnap? _m;
    string _key = "", _oldTitle = "", _oldArtist = "";
    double _changedAt = -10, _lastSkipAt = -10;
    int _flipDir = 1, _skipDir = 1;
    float _playing, _playIcon = 1, _look = 1, _marquee, _drift;
    public bool Look = true;
    SKColor _artistCol = Kit.T(153, 1), _accent = Kit.Accent;
    bool _firstColour = true;
    SKImage? _artFor, _streaks, _glow;
    (SKColor A, SKColor B)? _palette;
    public float Fraction(DateTimeOffset now) => _m?.Fraction(now) ?? 0;
    float? _drag;     // scrub fraction while dragging the progress

    /// <summary>Called each frame with the latest music; spots track changes, steps the smoothers.</summary>
    public void Update(MediaSnap? m, bool cardVisible, Action trackChanged)
    {
        string key = m == null ? "" : m.Title + "\u0001" + m.Artist + "\u0001" + m.App;
        if (key != _key)
        {
            if (cardVisible && _key != "")
            {
                _changedAt = K.Now;
                _flipDir = K.Now - _lastSkipAt < 4 ? _skipDir : 1;
                trackChanged();
            }
            _marquee = 0;
            _key = key;
        }
        if (K.Now - _changedAt >= 0.2) { _oldTitle = m?.Title ?? ""; _oldArtist = m?.Artist ?? ""; }
        _m = m;
        bool playing = m?.Playing == true;
        _playing = K.Smooth(_playing, playing ? 1 : 0, 8);
        _playIcon = K.Smooth(_playIcon, playing ? 0 : 1, 14);
        _look = K.Smooth(_look, Look ? 1 : 0, 5);
        if (playing) { _marquee += K.Dt; _drift += K.Dt; K.Animating = true; }
        if (K.Now - _changedAt < 0.6) K.Animating = true;

        if (m?.Art != _artFor) BuildLook(m?.Art);
        var artistTarget = _palette is { } p ? Kit.Lerp(p.A, Kit.Ink, Look ? 0.5f : 0) : Kit.T(153, 1);
        var accentTarget = _palette is { } q ? q.B : Kit.Accent;
        if (_firstColour) { _artistCol = artistTarget; _accent = accentTarget; _firstColour = false; }
        else
        {
            float f = 1 - MathF.Exp(-8 * K.Dt);
            _artistCol = ByteLerp(_artistCol, artistTarget, f);
            _accent = ByteLerp(_accent, accentTarget, f);
        }
        K.Music = _accent;
    }

    static SKColor ByteLerp(SKColor a, SKColor b, float f)
    {
        static byte L(byte x, byte y, float f)
        {
            if (x == y) return x;
            int n = (int)MathF.Round(x + (y - x) * f);
            if (n == x) n += Math.Sign(y - x);
            return (byte)Math.Clamp(n, 0, 255);
        }
        return new SKColor(L(a.Red, b.Red, f), L(a.Green, b.Green, f), L(a.Blue, b.Blue, f), L(a.Alpha, b.Alpha, f));
    }

    // ---------- album look (spec 8.9) ----------
    static SKColorFilter Saturate(float s, float g) => SKColorFilter.CreateColorMatrix(new float[]
    {
        (0.2126f + 0.7874f * s) * g, (0.7152f - 0.7152f * s) * g, (0.0722f - 0.0722f * s) * g, 0, 0,
        (0.2126f - 0.2126f * s) * g, (0.7152f + 0.2848f * s) * g, (0.0722f - 0.0722f * s) * g, 0, 0,
        (0.2126f - 0.2126f * s) * g, (0.7152f - 0.7152f * s) * g, (0.0722f + 0.9278f * s) * g, 0, 0,
        0, 0, 0, 1, 0,
    });

    void BuildLook(SKImage? art)
    {
        _artFor = art;
        _streaks?.Dispose(); _glow?.Dispose(); _streaks = _glow = null; _palette = null;
        if (art == null) return;
        try
        {
            var samp = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            // Streaks: the middle 75% squashed to 6x60, then stretched to 245x95 saturated and blurred.
            using var small = SKSurface.Create(new SKImageInfo(6, 60, SKColorType.Bgra8888, SKAlphaType.Premul));
            small.Canvas.DrawImage(art, SKRect.Create(art.Width * 0.125f, 0, art.Width * 0.75f, art.Height), SKRect.Create(0, 0, 6, 60), samp, null);
            using var smallImg = small.Snapshot();
            using var st = SKSurface.Create(new SKImageInfo(245, 95, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var p = new SKPaint { ColorFilter = Saturate(1.7f, 1.05f), ImageFilter = SKImageFilter.CreateBlur(1.5f, 1.5f, SKShaderTileMode.Clamp) })
                st.Canvas.DrawImage(smallImg, SKRect.Create(0, 0, 245, 95), samp, p);
            _streaks = st.Snapshot();
            // Glow: the art at 43x43 rotated 92° and scaled (1.35, 1.45), saturated, blur 11.
            using var gl = SKSurface.Create(new SKImageInfo(130, 130, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var p = new SKPaint { ColorFilter = Saturate(1.6f, 1f), ImageFilter = SKImageFilter.CreateBlur(11, 11, SKShaderTileMode.Decal) })
            {
                gl.Canvas.Translate(65, 65); gl.Canvas.RotateDegrees(92); gl.Canvas.Scale(1.35f, 1.45f);
                gl.Canvas.DrawImage(art, SKRect.Create(-21.5f, -21.5f, 43, 43), samp, p);
            }
            _glow = gl.Snapshot();
            _palette = Palette(art);
        }
        catch { }
    }

    /// <summary>Two colours from the art (core/Q/Ql.cs): saturation-weighted mean, as (artist L 0.72, accent L 0.66).</summary>
    static (SKColor, SKColor)? Palette(SKImage art)
    {
        using var bmp = new SKBitmap(24, 24, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using (var cv = new SKCanvas(bmp)) cv.DrawImage(art, SKRect.Create(0, 0, 24, 24), new SKSamplingOptions(SKFilterMode.Linear), null);
        double r = 0, g = 0, b = 0, wsum = 0;
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                var c = bmp.GetPixel(x, y);
                c.ToHsl(out _, out float s, out float l);
                s /= 100; l /= 100;
                double w = s * s * (1 - Math.Abs(l - 0.55) * 1.6);
                if (w <= 0) continue;
                r += c.Red * w; g += c.Green * w; b += c.Blue * w; wsum += w;
            }
        if (wsum <= 0) return null;
        var mean = new SKColor((byte)(r / wsum), (byte)(g / wsum), (byte)(b / wsum));
        mean.ToHsl(out float h, out float ss, out _);
        if (ss / 100 < 0.12f) return null;
        return (SKColor.FromHsl(h, MathF.Min(100, ss * 1.1f), 72), SKColor.FromHsl(h, MathF.Min(100, ss * 1.2f), 66));
    }

    readonly SKPaint _bg = new() { IsAntialias = true };

    /// <summary>The blurred album background (both open on Music and in the closed pill).</summary>
    public void DrawBackground(SKCanvas c, SKRect r, bool isMedia, float x, float compact, SKRect art)
    {
        if (_streaks == null) return;
        float a1 = isMedia ? x : 0, a2 = compact, a = MathF.Max(a1, a2);
        float bgA = a * _look, glowA = a1 * 0.55f * _playing * _look;
        var area = new SKRect(r.Left - 2, r.Top - 6, r.Right + 2, r.Bottom);
        if (bgA > 0.003f)
        {
            float drift = MathF.Sin(_drift / 2.6f) * 0.8f;
            float unit = (r.Width + 40) / 5.4f;
            float left = r.Left - 20 - (0.2f + drift * 0.3f) * unit;
            K.Image(c, _streaks, new SKRect(left, r.Top - 20, left + 6 * unit, r.Bottom + 20), bgA);
            _bg.Color = SKColors.White.WithAlpha((byte)(255 * bgA));
            _bg.Shader = SKShader.CreateLinearGradient(new SKPoint(area.Left, 0), new SKPoint(area.Right, 0),
                new[] { new SKColor(0, 0, 0, 176), new SKColor(0, 0, 0, 96), new SKColor(0, 0, 0, 133) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp);
            c.DrawRect(area, _bg);
            _bg.Shader = SKShader.CreateLinearGradient(new SKPoint(0, area.Bottom), new SKPoint(0, area.Bottom - 0.45f * r.Height),
                new[] { new SKColor(0, 0, 0, 160), new SKColor(0, 0, 0, 0) }, null, SKShaderTileMode.Clamp);
            c.DrawRect(area, _bg);
            _bg.Shader = null;
            float pill = a2 / (a1 + a2 + 0.0001f);
            if (pill > 0.003f) K.Rect(c, area, new SKColor(0, 0, 0, (byte)(80 * pill * bgA)));
        }
        if (glowA > 0.003f && _glow != null)
        {
            float s = 260 * art.Width / 74;
            K.Image(c, _glow, SKRect.Create(art.MidX - s / 2, art.MidY - s / 2, s, s), glowA);
        }
    }

    // ---------- album art (spec 8.3) ----------
    float Flip()
    {
        float u = (float)(K.Now - _changedAt);
        if (u < 0 || u >= 0.44f) return 0;
        if (u < 0.18f) { float p = u / 0.18f; return _flipDir * 90 * p * p; }
        return -_flipDir * 90 * (1 - BackOut((u - 0.18f) / 0.26f));
    }
    static float BackOut(float p) { float q = p - 1; return 1 + 2.1f * q * q * q + 1.1f * q * q; }

    public void DrawArt(SKCanvas c, SKRect art, float radius, bool onMedia, float x, float alpha)
    {
        if (_m == null || alpha <= 0.003f) return;
        c.Save();
        if (onMedia && x > 0)
        {
            float scale = 1 - 0.14f * (1 - _playing) * x;
            float ang = Flip() * x * MathF.PI / 180;
            var m = SKMatrix.CreateTranslation(art.MidX, art.MidY);
            var persp = new SKMatrix(MathF.Cos(ang), 0, 0, 0, 1, 0, -MathF.Sin(ang) / 260f, 0, 1);
            m = m.PreConcat(persp).PreConcat(SKMatrix.CreateScale(scale, scale)).PreConcat(SKMatrix.CreateTranslation(-art.MidX, -art.MidY));
            c.Concat(m);
        }
        var rr = new SKRoundRect(art, K.R(radius));
        if (_m.Art == null)
        {
            K.FillP.Color = Kit.Wh(31, alpha); c.DrawRoundRect(rr, K.FillP);
            if (_m.AppIcon != null)
            {
                float s = MathF.Round(art.Width * 0.56f);
                K.Image(c, _m.AppIcon, SKRect.Create(art.MidX - s / 2, art.MidY - s / 2, s, s), alpha);
            }
        }
        else
        {
            c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
            K.Cover(c, _m.Art, art, alpha);
            float j = onMedia ? 0.45f * (1 - _playing) * x : 0;
            if (j > 0.003f) K.Rect(c, art, new SKColor(0, 0, 0, (byte)(255 * j * alpha)));
        }
        c.Restore();
    }

    // ---------- the closed pill's right side (spec 8.11) ----------
    public void DrawCompact(SKCanvas c, SKRect r, float k, bool showTitle, PccLook? eq = null)
    {
        if (_m == null || k <= 0.003f) return;
        float right = r.Right - 10;
        if (showTitle && r.Width >= 279)
        {
            float x = r.Left + 44, maxW = right - 24 - 10 - x;
            string lyric = _m.LyricNow(DateTimeOffset.Now);
            if (lyric != "") { K.Text(c, K.Ellipsize(lyric, K.Body, maxW), x, r.MidY + 4.5f, SKTextAlign.Left, K.Body, Kit.T(240, k)); K.Animating = true; goto bars; }
            string t = K.Ellipsize(_m.Title, K.Body, maxW);
            K.Text(c, t, x, r.MidY + 4.5f, SKTextAlign.Left, K.Body, Kit.T(240, k));
            float tw = K.Measure(K.Body, t), rest = maxW - tw - 7;
            if (_m.Artist.Length > 0 && t == _m.Title && rest >= 36)
                K.Text(c, K.Ellipsize(_m.Artist, K.Body, rest), x + tw + 7, r.MidY + 4.5f, SKTextAlign.Left, K.Body, Kit.T(140, k));
        }
        bars:
        if (eq != null)
        {
            // PCC's own music bars option (kept as PCC has it) in place of NotchPixel's pixel meter.
            eq.DrawEq(c, right, r.MidY, K.Music, k);
            K.Animating = true;
            return;
        }
        float baseY = r.MidY + 8.25f;
        var col = Kit.A(K.Music, 255 * k);
        for (int i = 0; i < 4; i++)
        {
            double ph = K.Now * (1.6 + i * 0.37) + i * 1.3;
            float lvl = _m.Playing ? 0.35f + 0.65f * (float)(0.5 + 0.5 * Math.Sin(ph) * Math.Cos(ph * 0.53)) : 0;
            int rows = Math.Clamp((int)MathF.Round(lvl * 4), 1, 4);
            float cx = right - (4 - i) * 5.5f;
            for (int j = 0; j < rows; j++) K.Rect(c, SKRect.Create(cx, baseY - (j + 1) * 3 - j * 1.5f, 3, 3), col);
        }
        if (_m.Playing) K.Animating = true;
    }

    // ---------- the open card (spec 8.4-8.10) ----------
    public override void Draw(SKCanvas c, SKRect r, float x)
    {
        if (_m == null) return;
        var art = ArtRect;
        if (_m.Art != null) Badge(c, art, x);
        TitleArtist(c, r, x);
        Transport(c, r, x);
        ProgressBar(c, r, x);
        PaletteButton(c, r, x);
    }

    /// <summary>Set by the scene each frame: where the art is drawn.</summary>
    public SKRect ArtRect;

    void Badge(SKCanvas c, SKRect art, float x)
    {
        float n = (1 - 0.15f * (1 - _playing)) * (art.Width / 74f);
        float s = 24 * n;
        var r = SKRect.Create(art.Right + 7 * n - s, art.Bottom + 7 * n - s, s, s);
        var ring = r; ring.Inflate(2.5f, 2.5f);
        K.Round(c, ring, 8 * n + 2.5f, Kit.A(Kit.Fill, 255 * x));
        if (_m!.AppIcon != null)
        {
            K.Round(c, r, 8 * n, new SKColor(38, 38, 42, (byte)(255 * x)));
            var ir = r; ir.Inflate(-3 * n, -3 * n);
            K.Image(c, _m.AppIcon, ir, x);
        }
        else
        {
            K.Round(c, r, 8 * n, Kit.A(K.Music, 255 * x));
            K.Icon(c, "Music", r.MidX, r.MidY, 14 * n, Kit.A(Kit.Dark, 255 * x));
        }
    }

    readonly SKPaint _layer = new();
    void TitleArtist(SKCanvas c, SKRect r, float x)
    {
        float x0 = r.Left + 112, maxW = (r.Right - 146) - 6 - x0;
        K.AddHit(Hit.MusicSource, SKRect.Create(x0, r.Top + 42, maxW, 42));
        float u = (float)(K.Now - _changedAt), a = 1, dy = 0;
        string title = _m!.Title, artist = _m.Artist;
        if (u >= 0 && u < 0.2f) { float p = u / 0.2f; a = 1 - p; dy = -10 * p * p; title = _oldTitle; artist = _oldArtist; }
        else if (u >= 0.2f && u < 0.52f) { float p = (u - 0.2f) / 0.32f; a = p; dy = 12 * (1 - BackOut(p)); }
        if (title == "") title = "Not playing";
        float A = x * Math.Clamp(a, 0, 1);
        float baseY = r.Top + 60 + dy;
        float tw = K.Measure(K.Title, title);
        if (tw <= maxW)
            K.Text(c, title, x0, baseY, SKTextAlign.Left, K.Title, Kit.T(255, A));
        else
        {
            float cycle = 3 + (tw + 22) / 30f, phase = _marquee % cycle, off = phase < 3 ? 0 : (phase - 3) * 30;
            var box = new SKRect(x0, baseY - 20, x0 + maxW, baseY + 8);
            c.SaveLayer(box, null);
            K.Text(c, title, x0 - off, baseY, SKTextAlign.Left, K.Title, Kit.T(255, A));
            K.Text(c, title, x0 - off + tw + 22, baseY, SKTextAlign.Left, K.Title, Kit.T(255, A));
            _layer.BlendMode = SKBlendMode.DstIn;
            _layer.Shader = SKShader.CreateLinearGradient(new SKPoint(box.Left, 0), new SKPoint(box.Right, 0),
                new[] { new SKColor(0, 0, 0, (byte)(255 * (1 - Math.Clamp(off / 10, 0, 1)))), SKColors.Black, SKColors.Black, SKColors.Transparent },
                new[] { 0, 10 / maxW, 1 - 12 / maxW, 1 }, SKShaderTileMode.Clamp);
            c.DrawRect(box, _layer);
            _layer.Shader = null;
            c.Restore();
        }
        // The line being sung takes the artist's place while lyrics are on and found.
        string lyric = _m.LyricNow(DateTimeOffset.Now);
        if (lyric != "") { K.Text(c, K.Ellipsize(lyric, K.Body, maxW), x0, r.Top + 80 + dy, SKTextAlign.Left, K.Body, Kit.T(235, A)); K.Animating = true; }
        else K.Text(c, K.Ellipsize(artist, K.Body, maxW), x0, r.Top + 80 + dy, SKTextAlign.Left, K.Body, Kit.A(_artistCol, _artistCol.Alpha * A));
    }

    static readonly SKPath Prev = SKPath.ParseSvgPathData("M11 12 20 5.5v13zM2.5 12 11 5.5v13z");
    static readonly SKPath NextG = SKPath.ParseSvgPathData("M13 12 4 5.5v13zM21.5 12 13 5.5v13z");
    readonly SKPaint _glyph = new() { IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeJoin = SKStrokeJoin.Round };

    void Transport(SKCanvas c, SKRect r, float x)
    {
        float cy = r.Top + 70;
        var prev = SKRect.Create(r.Right - 146, cy - 18, 36, 36);
        var play = SKRect.Create(prev.Right + 4, cy - 24, 48, 48);
        var next = SKRect.Create(play.Right + 4, cy - 18, 36, 36);
        Side(c, prev, Hit.Previous, _m!.CanPrev, -1, x);
        Side(c, next, Hit.Next, _m.CanNext, 1, x);
        float hov = K.Hover(Hit.PlayPause, play);
        float press = K.Press(Hit.PlayPause, K.Held(Hit.PlayPause, play) || K.KickValue(Hit.PlayPause) > 0.3f);
        K.HoverBg(c, play, 16, hov, x);
        c.Save();
        float s = 1 - 0.12f * press;
        c.Scale(s, s, play.MidX, play.MidY);
        PlayGlyph(c, play.MidX, play.MidY, 30, Kit.T(255, x));
        c.Restore();
        K.AddHit(Hit.PlayPause, play);
    }

    void Side(SKCanvas c, SKRect r, Hit h, bool enabled, int dir, float x)
    {
        float hv = K.Hover(h, enabled && K.In(r));
        K.HoverBg(c, r, 12, hv, x);
        float nudge = K.KickValue(h) * 7 * dir;
        float size = 20, k = size / 24;
        _glyph.StrokeWidth = 1.2f; _glyph.Color = Kit.T(enabled ? 255 : 90, x);
        c.Save(); c.Translate(r.MidX + nudge - size / 2, r.MidY - size / 2); c.Scale(k);
        c.DrawPath(dir < 0 ? Prev : NextG, _glyph);
        c.Restore();
        K.AddHit(h, r);
    }

    static readonly SKPoint[] Bar1 = { new(6, 4.5f), new(10.5f, 4.5f), new(10.5f, 19.5f), new(6, 19.5f) };
    static readonly SKPoint[] Bar2 = { new(13.5f, 4.5f), new(18, 4.5f), new(18, 19.5f), new(13.5f, 19.5f) };
    static readonly SKPoint[] Tri1 = { new(6.5f, 3.8f), new(13, 7.9f), new(13, 16.1f), new(6.5f, 20.2f) };
    static readonly SKPoint[] Tri2 = { new(13, 7.9f), new(20, 12), new(20, 12), new(13, 16.1f) };
    readonly SKPath _pp = new();

    void PlayGlyph(SKCanvas c, float cx, float cy, float size, SKColor col)
    {
        float t = Math.Clamp(_playIcon, 0, 1), m = t * t * (3 - 2 * t);
        _pp.Reset();
        Quad(Bar1, Tri1); Quad(Bar2, Tri2);
        void Quad(SKPoint[] a, SKPoint[] b)
        {
            for (int i = 0; i < 4; i++)
            {
                float px = a[i].X + (b[i].X - a[i].X) * m, py = a[i].Y + (b[i].Y - a[i].Y) * m;
                var p = new SKPoint(cx + (px - 12) * size / 24, cy + (py - 12) * size / 24);
                if (i == 0) _pp.MoveTo(p); else _pp.LineTo(p);
            }
            _pp.Close();
        }
        _glyph.StrokeWidth = 1.2f * size / 24; _glyph.Color = col;
        c.DrawPath(_pp, _glyph);
    }

    readonly SKPath _wave = new();
    void ProgressBar(SKCanvas c, SKRect r, float x)
    {
        float x0 = r.Left + 22, w = r.Width - 44, cy = r.Top + 126;
        var hit = new SKRect(x0, cy - 8, x0 + w, cy + 7);
        K.AddHit(Hit.Progress, hit);
        bool drag = K.PointerDown && K.Pressed is (Hit.Progress, _) && K.Pointer != null;
        float hov = K.Hover(Hit.Progress, drag || K.In(hit));
        var now = DateTimeOffset.Now;
        float f = drag ? Math.Clamp((K.Pointer!.Value.X - x0) / w, 0, 1) : _m!.Fraction(now);
        _drag = drag ? f : null;
        float knob = x0 + w * f;
        var col = Kit.A(K.Music, 255 * x);
        float stroke = 2.6f + 1.4f * hov, amp = 2.8f * _playing;
        if (knob + 7 < x0 + w) K.Line(c, knob + 7, cy, x0 + w, cy, stroke, Kit.Wh(46, x));
        if (knob > x0 + 1)
        {
            _wave.Reset();
            float t = (float)K.Now;
            for (float px = x0; px <= knob; px += 0.75f)
            {
                float taper = MathF.Min(1, (knob - px) / 10f);
                float y = cy + MathF.Sin((px - x0) / 20f * 2 * MathF.PI - t * 4.4f) * amp * taper;
                if (px == x0) _wave.MoveTo(px, y); else _wave.LineTo(px, y);
            }
            _wave.LineTo(knob, cy);
            K.StrokeP.StrokeWidth = stroke; K.StrokeP.Color = col;
            c.DrawPath(_wave, K.StrokeP);
            if (amp > 0.01f) K.Animating = true;
        }
        float kh = 11 + 3 * hov, kw = 3.4f + hov;
        K.FillP.Color = Kit.T(255, x);
        c.DrawRoundRect(SKRect.Create(knob - kw / 2, cy - kh / 2, kw, kh), kw / 2, kw / 2, K.FillP);

        var el = drag && _m!.HasDuration ? _m.Duration * f : _m!.PositionNow(now);
        K.Text(c, MediaSnap.Fmt(el), x0, r.Top + 153, SKTextAlign.Left, K.Mono, Kit.T(160, x));
        if (_m.HasDuration) K.Text(c, "-" + MediaSnap.Fmt(_m.Duration - el), x0 + w, r.Top + 153, SKTextAlign.Right, K.Mono, Kit.T(160, x));
        if (_m.Playing) K.Animating = true;    // the clock ticks

        if (hov > 0.01f && K.Pointer is { } pt && (K.In(hit) || drag) && _m.HasDuration)
        {
            float hx = Math.Clamp(pt.X - x0, 0, w);
            string tip = MediaSnap.Fmt(_m.Duration * (hx / w));
            float tw = K.Measure(K.Mono, tip), tcx = x0 + hx, ty = cy - 9;
            var tr = new SKRect(tcx - (tw + 12) / 2, ty - 17, tcx + (tw + 12) / 2, ty);
            K.Round(c, tr, 6, Kit.T(255, hov * x));
            K.Text(c, tip, tcx, tr.Bottom - 5, SKTextAlign.Center, K.Mono, Kit.A(Kit.Dark, 255 * hov * x));
        }
    }

    void PaletteButton(SKCanvas c, SKRect r, float x)
    {
        var b = SKRect.Create(r.Right - 38, r.Top + 7, 24, 24);
        float hov = K.Hover(Hit.AlbumBackground, b), press = K.Press(Hit.AlbumBackground, b);
        c.Save();
        float s = 1 - 0.12f * press; c.Scale(s, s, b.MidX, b.MidY);
        if (Look) K.Round(c, b, 8, Kit.Wh((int)(31 + 25 * hov), x));
        else
        {
            if (hov > 0.003f) K.Round(c, b, 8, Kit.Wh((int)(31 * hov), x));
            var o = b; o.Inflate(-0.5f, -0.5f);
            K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = Kit.Wh(42, x);
            c.DrawRoundRect(o, K.R(7.5f), K.R(7.5f), K.StrokeP);
        }
        var ink = Kit.T(Look ? 255 : 128, x);
        K.Icon(c, "Palette", b.MidX, b.MidY, 15, ink);
        float k = 15f / 24, ox = b.MidX - 7.5f, oy = b.MidY - 7.5f;
        var dot = Look ? Kit.A(K.Music, 255 * x) : Kit.T(128, x);
        foreach (var (dx, dy) in new[] { (13.5f, 6.5f), (17.5f, 10.5f), (8.5f, 7.5f), (6.5f, 12.5f) })
            K.Circle(c, ox + dx * k, oy + dy * k, 1.7f * k, dot);
        c.Restore();
        K.AddHit(Hit.AlbumBackground, b);
    }

    // ---------- clicks ----------
    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        switch (hit)
        {
            case Hit.PlayPause: K.Kick(hit); Feed.Do(Feed.PlayPause); return true;
            case Hit.Next: if (_m?.CanNext == true) { K.Kick(hit); _skipDir = 1; _lastSkipAt = K.Now; Feed.Do(Feed.Next); } return true;
            case Hit.Previous: if (_m?.CanPrev == true) { K.Kick(hit); _skipDir = -1; _lastSkipAt = K.Now; Feed.Do(Feed.Previous); } return true;
            case Hit.AlbumBackground: Look = !Look; return true;
            case Hit.MusicSource: Feed.Do(Feed.OpenMusicApp); return true;
            case Hit.Progress:
                if (_drag is { } f && Feed.Seek is { } seek) Feed.OnUi(() => seek(f));
                return true;
        }
        return false;
    }
}
