// The island's drawing kit: NotchPixel's default theme, fonts, text, icons, hover/press smoothing,
// click "kicks" and the per-frame hit list, ported from docs/notchpixel-island-spec.md (sections 3-7).
// One per island; used only on the island's thread. Every tab draws through it, so they all match.
using System;
using System.Collections.Generic;
using System.IO;
using System.Resources;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class Kit
{
    // ---- theme (spec 3; default "black" theme, "white" accent) ----
    // Fill, Ink and Accent change with Settings > Island colours (My theme); Classic puts these back.
    public static readonly SKColor ClassicFill = new(0x0B, 0x0B, 0x0C), ClassicInk = new(0xEF, 0xED, 0xE8), ClassicAccent = SKColors.White;
    public static SKColor Fill = ClassicFill;
    public static SKColor Ink = ClassicInk;                             // k(): text
    public static readonly SKColor Dark = new(0x0C, 0x0C, 0x0E);       // d(): dark ink on light chips
    public static readonly SKColor White = SKColors.White;              // W()
    public static SKColor Accent = ClassicAccent;                       // w()
    public static readonly SKColor Red = new(255, 69, 58);
    public static readonly SKColor Orange = new(255, 159, 10);
    public static readonly SKColor Blue = new(0x0A, 0x84, 0xFF);
    public static readonly SKColor Green = new(0x30, 0xD1, 0x58);
    public static readonly SKColor Yellow = new(0xFF, 0xD6, 0x0A);
    public static readonly SKColor Purple = new(0xBF, 0x5A, 0xF2);
    public float Roundness = 1f;
    /// <summary>tm(): the music accent (album palette colour, else the accent).</summary>
    public SKColor Music = Accent;

    public static SKColor A(SKColor c, float a) => c.WithAlpha((byte)Math.Clamp(a, 0, 255));
    /// <summary>i(a, t): text colour with alpha a × t.</summary>
    public static SKColor T(int a, float t) => A(Ink, a * t);
    /// <summary>White with alpha a × t.</summary>
    public static SKColor Wh(int a, float t) => A(White, a * t);
    public static SKColor Lerp(SKColor a, SKColor b, float f) => new(
        (byte)(a.Red + (b.Red - a.Red) * f), (byte)(a.Green + (b.Green - a.Green) * f), (byte)(a.Blue + (b.Blue - a.Blue) * f), a.Alpha);
    public float R(float r) => r * Math.Clamp(Roundness, 0, 1);   // m(r)

    // ---- fonts (spec 4) ----
    public readonly SKFont Title, Body, Caption, Big, Mono, Mono13, BigMono;
    static readonly Dictionary<string, SKTypeface> Faces = new();

    public Kit()
    {
        Title = Font("geist-semibold", 16); Body = Font("geist-regular", 13); Caption = Font("geist-medium", 11);
        Big = Font("geist-semibold", 26); Mono = Font("geistmono-medium", 11); Mono13 = Font("geistmono-medium", 13);
        BigMono = Font("geistmono-medium", 26);
    }

    static SKFont Font(string face, float size) => new(Face(face), size)
    {
        Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.None,
    };

    static SKTypeface Face(string name)
    {
        lock (Faces)
        {
            if (Faces.TryGetValue(name, out var f)) return f;
            f = SKTypeface.Default;
            try
            {
                // The Geist files are WPF resources in PCC.exe (Fonts\*.ttf); read them straight from there.
                var asm = typeof(Kit).Assembly;
                using var s = asm.GetManifestResourceStream(asm.GetName().Name + ".g.resources");
                if (s != null)
                {
                    using var rr = new ResourceReader(s);
                    rr.GetResourceData("fonts/" + name + ".ttf", out _, out var data);
                    // Stream resources are stored with a 4-byte length in front.
                    var bytes = new byte[data.Length - 4];
                    Array.Copy(data, 4, bytes, 0, bytes.Length);
                    f = SKTypeface.FromData(SKData.CreateCopy(bytes)) ?? SKTypeface.Default;
                }
            }
            catch { }
            return Faces[name] = f;
        }
    }

    // ---- paints ----
    public readonly SKPaint FillP = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    public readonly SKPaint StrokeP = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    readonly SKPaint _text = new() { IsAntialias = true };
    readonly SKPaint _icon = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };

    public void Rect(SKCanvas c, SKRect r, SKColor col) { FillP.Color = col; c.DrawRect(r, FillP); }
    public void Round(SKCanvas c, SKRect r, float radius, SKColor col) { FillP.Color = col; c.DrawRoundRect(r, R(radius), R(radius), FillP); }
    public void Circle(SKCanvas c, float x, float y, float rad, SKColor col) { FillP.Color = col; c.DrawCircle(x, y, rad, FillP); }
    public void Line(SKCanvas c, float x1, float y1, float x2, float y2, float w, SKColor col)
    { StrokeP.StrokeWidth = w; StrokeP.Color = col; c.DrawLine(x1, y1, x2, y2, StrokeP); }
    /// <summary>NotchPixel's hover background: W() alpha 46 × hover × alpha.</summary>
    public void HoverBg(SKCanvas c, SKRect r, float radius, float hover, float alpha)
    { if (hover > 0.003f) Round(c, r, radius, Wh((int)(46 * hover), alpha)); }

    // ---- text (spec 4: y is the baseline) ----
    public float Measure(SKFont f, string s) => s.Length == 0 ? 0 : f.MeasureText(s);

    public void Text(SKCanvas c, string s, float x, float baseline, SKTextAlign align, SKFont f, SKColor col)
    {
        if (s.Length == 0 || col.Alpha == 0) return;
        float w = align == SKTextAlign.Left ? 0 : Measure(f, s);
        float x0 = align switch { SKTextAlign.Center => x - w / 2, SKTextAlign.Right => x - w, _ => x };
        _text.Color = col;
        c.DrawText(s, x0, baseline, f, _text);
    }

    readonly Dictionary<(string, SKFont, int), string> _ell = new();
    public string Ellipsize(string s, SKFont f, float maxW)
    {
        if (s.Length > 240) s = s[..240];
        if (Measure(f, s) <= maxW) return s;
        var key = (s, f, (int)MathF.Round(maxW * 4));
        if (_ell.TryGetValue(key, out var hit)) return hit;
        float dots = Measure(f, "…");
        int lo = 0, hi = s.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (Measure(f, s[..mid]) + dots <= maxW) lo = mid; else hi = mid - 1;
        }
        if (lo > 0 && char.IsHighSurrogate(s[lo - 1])) lo--;
        string r = lo == 0 ? "…" : s[..lo].TrimEnd() + "…";
        if (_ell.Count > 600) _ell.Clear();
        return _ell[key] = r;
    }

    /// <summary>Word-wraps into at most maxLines lines; the last one is ellipsized.</summary>
    public string[] Wrap(string s, SKFont f, float width, int maxLines)
    {
        var lines = new List<string>();
        var words = s.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string cur = "";
        int i = 0;
        for (; i < words.Length; i++)
        {
            string t = cur.Length == 0 ? words[i] : cur + " " + words[i];
            if (Measure(f, t) <= width || cur.Length == 0) { cur = t; continue; }
            lines.Add(cur); cur = words[i];
            if (lines.Count == maxLines - 1) { cur = string.Join(' ', words, i, words.Length - i); i = words.Length; break; }
        }
        if (cur.Length > 0) lines.Add(Ellipsize(cur, f, width));
        if (lines.Count > maxLines) lines.RemoveRange(maxLines, lines.Count - maxLines);
        for (int k = 0; k < lines.Count; k++) if (Measure(f, lines[k]) > width) lines[k] = Ellipsize(lines[k], f, width);
        return lines.ToArray();
    }

    // ---- pixel snapping and icons (spec 5, 6) ----
    public static float Snap(float v) => MathF.Floor(v + 0.5f + 1f / 32f);

    /// <summary>The centre x after snapping the left edge x − size/2 to the screen pixel grid (Wt.i(canvas, x, size)).</summary>
    public static float SnapCentre(SKCanvas c, float x, float size)
    {
        var m = c.TotalMatrix;
        if (m.SkewX != 0 || m.SkewY != 0 || m.ScaleX <= 0) return x;
        float dev = m.MapPoint(x - size / 2, 0).X;
        return x + (Snap(dev) - dev) / m.ScaleX;
    }

    public void Icon(SKCanvas c, string name, float cx, float cy, float size, SKColor col, bool fill = false, float stroke = 1.75f)
    {
        if (col.Alpha == 0 || NpIcons.Path(name) is not { } path) return;
        float s = size / 24f;
        var o = new SKPoint(cx - size / 2, cy - size / 2);
        var m = c.TotalMatrix;
        if (m.SkewX == 0 && m.SkewY == 0 && m.ScaleX > 0 && m.ScaleY > 0)
        {
            var d = m.MapPoint(o);
            o.X += (Snap(d.X) - d.X) / m.ScaleX;
            o.Y += (Snap(d.Y) - d.Y) / m.ScaleY;
            stroke = MathF.Max(stroke, 1.5f / (s * m.ScaleX));
        }
        _icon.Style = fill ? SKPaintStyle.StrokeAndFill : SKPaintStyle.Stroke;
        _icon.StrokeWidth = stroke; _icon.Color = col;
        c.Save(); c.Translate(o.X, o.Y); c.Scale(s); c.DrawPath(path, _icon); c.Restore();
    }

    /// <summary>A small square snapped to whole screen pixels with matching parity (the tab indicator).</summary>
    public void PixelSquare(SKCanvas c, float cx, float top, float s, SKColor col)
    {
        FillP.Color = col;
        var m = c.TotalMatrix;
        if (m.SkewX != 0 || m.SkewY != 0 || m.ScaleX <= 0 || m.ScaleY <= 0) { c.DrawRect(SKRect.Create(cx - s / 2, top, s, s), FillP); return; }
        var p = m.MapPoint(cx, top);
        float dev = s * m.ScaleX;
        float n = MathF.Max(2f, MathF.Round(dev));
        bool mid = MathF.Abs(p.X - MathF.Floor(p.X) - 0.5f) <= 0.25f;
        if (mid != ((int)n % 2 == 1)) n = (n - 1 >= 2 && dev - (n - 1) < n + 1 - dev) ? n - 1 : n + 1;
        float left = Snap(p.X - n / 2), y = Snap(p.Y);
        c.DrawRect(SKRect.Create((left - m.TransX) / m.ScaleX, (y - m.TransY) / m.ScaleY, n / m.ScaleX, n / m.ScaleY), FillP);
    }

    // ---- time, pointer, smoothing (spec 7) ----
    public double Now;
    public float Dt;
    public SKPoint? Pointer;          // dip, null when the pointer is off the island
    public bool PointerDown;
    public (Hit, int)? Pressed;       // the hit the button went down on
    /// <summary>Set by anything still moving this frame; the scene keeps drawing while true.</summary>
    public bool Animating;

    public float Smooth(float v, float target, float rate)
    {
        float n = v + (target - v) * (1 - MathF.Exp(-rate * Dt));
        if (MathF.Abs(n - target) <= 0.004f) n = target;
        if (n != target) Animating = true;
        return n;
    }

    readonly Dictionary<(Hit, int), float> _hover = new(), _press = new();
    readonly Dictionary<(Hit, int), double> _kick = new();

    public bool In(SKRect r) => Pointer is { } p && r.Contains(p);

    /// <summary>Hover amount 0..1 for a control (12/s).</summary>
    public float Hover(Hit h, bool on, int idx = 0)
    {
        _hover.TryGetValue((h, idx), out var v);
        return _hover[(h, idx)] = Smooth(v, on ? 1 : 0, 12);
    }
    public float Hover(Hit h, SKRect r, int idx = 0) => Hover(h, In(r), idx);

    /// <summary>Press amount 0..1 (22/s).</summary>
    public float Press(Hit h, bool on, int idx = 0)
    {
        _press.TryGetValue((h, idx), out var v);
        return _press[(h, idx)] = Smooth(v, on ? 1 : 0, 22);
    }
    /// <summary>Pressed: the button went down on this hit and is still held inside rect r.</summary>
    public bool Held(Hit h, SKRect r, int idx = 0) => PointerDown && Pressed == (h, idx) && In(r);
    public float Press(Hit h, SKRect r, int idx = 0) => Press(h, Held(h, r, idx), idx);

    public void Kick(Hit h, int idx = 0) => _kick[(h, idx)] = Now;
    /// <summary>The springy nudge after a click (spec 7).</summary>
    public float KickValue(Hit h, int idx = 0)
    {
        if (!_kick.TryGetValue((h, idx), out var at)) return 0;
        float t = (float)(Now - at);
        if (t < 0 || t > 0.45f) return 0;
        Animating = true;
        return t < 0.06f ? t / 0.06f : MathF.Exp(-(t - 0.06f) / 0.09f) * MathF.Cos((t - 0.06f) * 18);
    }

    public void ClearHover() { _hover.Clear(); _press.Clear(); }

    // ---- hits (spec 9) ----
    readonly List<(Hit Kind, int Index, SKRect Rect)> _hits = new();
    public void AddHit(Hit h, SKRect r, int idx = 0) => _hits.Add((h, idx, r));
    public void ClearHits() => _hits.Clear();
    public int HitCount => _hits.Count;
    public void DropHitsFrom(int count) { if (_hits.Count > count) _hits.RemoveRange(count, _hits.Count - count); }

    /// <summary>The control under a point: last drawn wins; Body only if nothing else matches.</summary>
    public (Hit Kind, int Index, SKRect Rect)? HitAt(float x, float y)
    {
        (Hit, int, SKRect)? body = null;
        for (int i = _hits.Count - 1; i >= 0; i--)
        {
            var h = _hits[i];
            if (!h.Rect.Contains(x, y)) continue;
            if (h.Kind != Hit.Body) return h;
            body ??= h;
        }
        return body;
    }

    // ---- images ----
    readonly SKPaint _img = new() { IsAntialias = true };
    public static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>Draws an image cover-fitted into r (centred, cropped).</summary>
    public void Cover(SKCanvas c, SKImage img, SKRect r, float alpha = 1)
    {
        float k = MathF.Max(r.Width / img.Width, r.Height / img.Height);
        float w = img.Width * k, h = img.Height * k;
        _img.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1)));
        c.DrawImage(img, SKRect.Create(r.MidX - w / 2, r.MidY - h / 2, w, h), Sampling, _img);
    }

    public void Image(SKCanvas c, SKImage img, SKRect r, float alpha = 1)
    {
        _img.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1)));
        c.DrawImage(img, r, Sampling, _img);
    }
}
