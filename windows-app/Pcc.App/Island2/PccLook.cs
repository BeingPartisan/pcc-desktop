// PCC's own music visualizer on the closed island, kept exactly as PCC has it (Island/MusicLook.cs,
// ported to Skia): wave, bars or glow over the pill in the album's colours, the accent or a rainbow,
// following the system sound (Audio.AudioTap) or a gentle made-up beat; plus PCC's 4-bar meter.
using System;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

/// <summary>PCC's closed-pill line (timer, next class, messages, updates...), from Pcc.Core's IslandModel.</summary>
/// <summary>A short moment on the closed island: "volume", "brightness" or "notice".</summary>
sealed record HudSnap(string Kind, float Level, bool Muted, NoticeSnap? Notice, long Stamp, string Icon = "", string Text = "", string Side = "");

sealed record PillLine(string Text, string Side, bool Pulse);

/// <param name="Shy">Hidden until pointed at.</param>
/// <param name="Blur">Frosted glass behind the shape (the body goes partly see-through).</param>
/// <param name="Themed">Island colours = My theme (a little more see-through with the blur, as the old island had it).</param>
sealed record PccLookSnap(string Look, string Colors, bool Bars, bool Notch, SKColor[] Album, string Pet = "off", string Rest = "strip", bool Desktop = false, bool Mini = false, bool Slim = false, bool StayBusy = false,
    bool Shy = false, bool Blur = false, bool Themed = false);

sealed class PccLook
{
    const int N = 16;
    readonly float[] _level = new float[N], _peak = new float[N], _eq = new float[4];
    double _fade, _drop, _loud;
    readonly SKPaint _p = new() { IsAntialias = true };

    public bool Visible => _fade > 0;

    public void Step(float[]? bands, bool active, double dt)
    {
        _fade = Math.Clamp(_fade + (active ? dt / 0.4 : -dt / 0.4), 0, 1);
        double t = Environment.TickCount64 / 1000.0, sum = 0;
        for (int i = 0; i < N; i++)
        {
            float v = bands != null && bands.Length == N ? bands[i]
                : (float)(0.35 + 0.25 * Math.Sin(t * (2.2 + i * 0.37) + i) * (0.6 + 0.4 * Math.Sin(t * 1.7)));
            _level[i] = v > _level[i] ? _level[i] + (v - _level[i]) * 0.6f : _level[i] * 0.86f + v * 0.14f;
            _peak[i] = Math.Max(_level[i], _peak[i] - (float)dt * 0.5f);
            sum += _level[i];
        }
        double loud = sum / N;
        if (loud > _loud * 1.35 && loud > 0.3) _drop = 1;
        _drop = Math.Max(0, _drop - dt * 2.2);
        _loud = _loud * 0.92 + loud * 0.08;
    }

    public void StepEq(float[]? b)
    {
        double t = Environment.TickCount64 / 1000.0;
        for (int i = 0; i < 4; i++)
        {
            double v = b != null && b.Length == 4 ? Math.Min(1, Math.Pow(b[i], 1.4) * (i > 0 ? 1.15 : 1)) : 0.35 + 0.3 * Math.Sin(t * (3 + i) + i);
            _eq[i] = (float)(v > _eq[i] ? _eq[i] + (v - _eq[i]) * 0.55 : _eq[i] * 0.85 + v * 0.15);
        }
    }

    /// <summary>PCC's 4 equaliser bars (the "music bars" option), right-aligned ending at right.</summary>
    public void DrawEq(SKCanvas c, float right, float midY, SKColor col, float alpha)
    {
        _p.Color = col.WithAlpha((byte)(255 * alpha));
        for (int i = 0; i < 4; i++)
        {
            float h = 14 * (0.15f + _eq[i] * 0.85f), x = right - (4 - i) * 5;
            c.DrawRoundRect(SKRect.Create(x, midY - h / 2, 3, h), 1.5f, 1.5f, _p);
        }
    }

    static SKColor At(SKColor[] c, double f)
    {
        if (c.Length == 0) return new SKColor(138, 180, 255);
        double x = Math.Clamp(f, 0, 0.9999) * (c.Length - 1);
        int i = (int)x;
        if (i >= c.Length - 1) return c[^1];
        double k = x - i;
        return new SKColor((byte)(c[i].Red + (c[i + 1].Red - c[i].Red) * k), (byte)(c[i].Green + (c[i + 1].Green - c[i].Green) * k), (byte)(c[i].Blue + (c[i + 1].Blue - c[i].Blue) * k));
    }
    static SKColor A(SKColor c, double a) => c.WithAlpha((byte)Math.Clamp(a * 255, 0, 255));

    public void Draw(SKCanvas c, SKRect r, string look, SKColor[] colors, float alpha)
    {
        float w = r.Width, h = r.Height;
        double fade = _fade * alpha;
        if (w < 2 || h < 2 || fade <= 0) return;
        double boost = 1 + _drop * 0.35;
        c.Save(); c.Translate(r.Left, r.Top);
        switch (look)
        {
            case "bars":
            {
                double slot = w / (N * 2), bw = Math.Max(1.5, slot * 0.55);
                for (int i = 0; i < N; i++)
                {
                    double lv = Math.Min(1, _level[i] * boost), bh = Math.Max(2, lv * h * 0.9);
                    foreach (int side in new[] { -1, 1 })
                    {
                        double cx = w / 2 + side * (i + 0.5) * slot;
                        _p.Color = A(At(colors, i / (double)N), 0.55 * fade);
                        c.DrawRoundRect(new SKRect((float)(cx - bw / 2), (float)((h - bh) / 2), (float)(cx + bw / 2), (float)((h + bh) / 2)), (float)bw / 2, (float)bw / 2, _p);
                        double py = (h - Math.Max(2, _peak[i] * h * 0.9)) / 2 - 2;
                        _p.Color = A(At(colors, i / (double)N), 0.5 * fade);
                        c.DrawRect(SKRect.Create((float)(cx - bw / 2), (float)Math.Max(0, py), (float)bw, 1.2f), _p);
                    }
                }
                break;
            }
            case "wave":
            {
                double t = Environment.TickCount64 / 1000.0;
                _p.Style = SKPaintStyle.Stroke; _p.StrokeWidth = 1.6f;
                using var path = new SKPath();
                for (int k = 0; k < 3; k++)
                {
                    double amp = Math.Min(1, _level.Skip(k * 5).Take(5).Average() * boost) * h * 0.42;
                    path.Reset();
                    for (int x = 0; x <= (int)w; x += 3)
                    {
                        double env = Math.Sin(Math.PI * x / w);
                        float y = (float)(h / 2 + Math.Sin(x / w * Math.PI * (2 + k) + t * (1.6 + k * 0.7)) * amp * env);
                        if (x == 0) path.MoveTo(x, y); else path.LineTo(x, y);
                    }
                    _p.Color = A(colors.Length == 0 ? new SKColor(138, 180, 255) : colors[Math.Min(k, colors.Length - 1)], 0.6 * fade);
                    c.DrawPath(path, _p);
                }
                _p.Style = SKPaintStyle.Fill;
                break;
            }
            case "glow":
            {
                double lv = Math.Min(1, _loud * 1.6 * boost);
                float rx = (float)(0.6 + lv * 0.25) * w, ry = (float)(0.9 + lv * 0.3) * h;
                c.Save(); c.Scale(1, ry / rx, w / 2, h / 2);
                _p.Shader = SKShader.CreateRadialGradient(new SKPoint(w / 2, h / 2), rx,
                    new[] { A(At(colors, 0.1), (0.35 + lv * 0.45) * fade), A(At(colors, 0.6), (0.15 + lv * 0.25) * fade), A(At(colors, 0.9), 0) },
                    new[] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
                c.DrawRect(new SKRect(0, h / 2 - h / 2 * rx / ry, w, h / 2 + h / 2 * rx / ry), _p);
                _p.Shader = null;
                c.Restore();
                break;
            }
        }
        c.Restore();
    }
}
