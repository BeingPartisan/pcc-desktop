using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Pcc.App.Island2;

/// <summary>PCC's celebrations on the island: confetti bursting out of it, a party glow cycling colours, and a little dance.</summary>
sealed class Celebration
{
    static readonly SKColor[] Party = { new(255, 143, 199), new(134, 198, 255), new(201, 242, 108), new(244, 184, 96), new(190, 150, 255) };

    struct Bit { public float X, Y, Vx, Vy, Rot, Vr, Life, W, H; public SKColor C; }
    readonly List<Bit> _bits = new();
    readonly Random _rnd = new();
    readonly SKPaint _p = new() { IsAntialias = true };
    double _now, _glowFrom, _glowUntil = -1, _danceUntil = -1;

    public bool Active => _bits.Count > 0 || _now < _glowUntil || _now < _danceUntil;

    /// <summary>confetti, party (plus a glow) or dance (more confetti, a longer glow, and a wiggle).</summary>
    public void Start(string kind, SKPoint from)
    {
        int count = kind == "dance" ? 180 : 120;
        for (int i = 0; i < count; i++)
        {
            double a = -Math.PI / 2 + (_rnd.NextDouble() - 0.5) * Math.PI * 1.7;
            double v = 140 + _rnd.NextDouble() * 320;
            _bits.Add(new Bit
            {
                X = from.X, Y = from.Y,
                Vx = (float)(Math.Cos(a) * v), Vy = (float)(Math.Sin(a) * v * 0.6 - 60),
                Rot = (float)(_rnd.NextDouble() * 360), Vr = (float)((_rnd.NextDouble() - 0.5) * 720),
                Life = (float)(1.6 + _rnd.NextDouble() * 1.2),
                W = (float)(4 + _rnd.NextDouble() * 5), H = (float)(3 + _rnd.NextDouble() * 4),
                C = Party[_rnd.Next(Party.Length)],
            });
        }
        if (kind is "party" or "dance") { _glowFrom = _now; _glowUntil = _now + (kind == "dance" ? 6 : 2.4); }
        if (kind == "dance") _danceUntil = _now + 6;
    }

    public void Step(double dt, float floor)
    {
        _now += dt;
        float d = (float)dt;
        for (int i = _bits.Count - 1; i >= 0; i--)
        {
            var b = _bits[i];
            b.Life -= d;
            b.Vy += 520 * d;          // gravity
            b.Vx *= 1 - 0.9f * d;     // air
            b.X += b.Vx * d; b.Y += b.Vy * d; b.Rot += b.Vr * d;
            if (b.Life <= 0 || b.Y > floor + 10) { _bits.RemoveAt(i); continue; }
            _bits[i] = b;
        }
    }

    /// <summary>The dance: a gentle rock, in degrees.</summary>
    public float Wiggle => _now < _danceUntil ? 4 * MathF.Sin((float)(_now * Math.PI * 4)) : 0;

    /// <summary>The party glow around the island, drawn behind it.</summary>
    public void DrawGlow(SKCanvas c, SKPath shape)
    {
        if (_now >= _glowUntil) return;
        double len = _glowUntil - _glowFrom, t = (_now - _glowFrom) / len;
        float a = (float)(t < 0.1 ? t / 0.1 : t > 0.85 ? (1 - t) / 0.15 : 1);
        double cyc = (_now - _glowFrom) / 2.4 * Party.Length;
        int i = (int)cyc % Party.Length;
        var col = Mix(Party[i], Party[(i + 1) % Party.Length], (float)(cyc - Math.Floor(cyc)));
        _p.Style = SKPaintStyle.Fill;
        _p.Color = col.WithAlpha((byte)(200 * a));
        _p.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Outer, 9);
        c.DrawPath(shape, _p);
        _p.MaskFilter = null;
    }

    public void DrawBits(SKCanvas c)
    {
        _p.Style = SKPaintStyle.Fill;
        foreach (var b in _bits)
        {
            _p.Color = b.C.WithAlpha((byte)(255 * Math.Clamp(b.Life / 0.5f, 0, 1)));
            c.Save();
            c.Translate(b.X, b.Y); c.RotateDegrees(b.Rot);
            c.DrawRect(-b.W / 2, -b.H / 2, b.W, b.H, _p);
            c.Restore();
        }
    }

    static SKColor Mix(SKColor x, SKColor y, float t) => new(
        (byte)(x.Red + (y.Red - x.Red) * t), (byte)(x.Green + (y.Green - x.Green) * t), (byte)(x.Blue + (y.Blue - x.Blue) * t));
}
