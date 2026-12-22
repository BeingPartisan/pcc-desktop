// Calypso, PCC's living logo, drawn with Skia for the island (the same maths as renderer/js/calypso.js).
// Sharp at any size: it traces the shape fresh as a vector path. Use it on the island's thread only.
//
//   readonly CalypsoMark _calypso = new();
//   bool moving = _calypso.Step(dt);                       // once a frame; false = nothing left to animate
//   _calypso.Draw(canvas, SKRect.Create(x, y, 22, 22), Kit.Ink);
//   _calypso.Mood = CalypsoMood.Think;                     // Still, Rest, Think, Listen, Sleep
//   _calypso.Progress = 0.4f;                              // fills to a full moon; null goes back to the mood
//   _calypso.Level = 0.7f;                                 // how loud, 0 to 1, while listening
//   _calypso.Poke();                                       // one happy spin
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

enum CalypsoMood { Still, Rest, Think, Listen, Sleep }

sealed class CalypsoMark : IDisposable
{
    const float PoseA = 2.124f, PoseTwist = 0.427f, Turn = MathF.PI * 2;
    static readonly float[] Base = Mul(Z(2.706f), Mul(Y(-1.264f), X(-2.45f)));

    static readonly SKRoundRect Ball = new(new SKRect(-1, -1, 1, 1), 1);

    readonly SKPaint _paint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    SKPath? _path;
    float[] _v = [];
    int[] _next = [];
    SKPoint[] _at = [];
    float _a = PoseA, _twist = PoseTwist, _off, _rate, _spin, _home, _time;
    bool _poked, _dirty = true, _bold;
    int _n;
    CalypsoMood _mood;
    float? _progress;

    public CalypsoMood Mood { get => _mood; set { if (_mood != value) { _mood = value; _time = 0; } } }
    public float? Progress { get => _progress; set => _progress = value is { } v ? Math.Clamp(v, 0, 1) : null; }
    public float Level { get; set; } = 0.5f;
    public void Poke() { _home = (MathF.Round(_spin / Turn) + 1) * Turn; _poked = true; }

    /// <summary>Moves it on by dt seconds. False once it has settled and needs no more frames.</summary>
    public bool Step(float dt)
    {
        dt = Math.Clamp(dt, 0, 0.05f);
        _time += dt;
        float s = _time, a = PoseA, twist = PoseTwist, off = 0, rate = 0;
        bool on = false;
        if (_progress is { } p) off = -2.4f * p;
        else switch (_mood)
        {
            case CalypsoMood.Rest: a += 0.16f * MathF.Sin(s * 1.1f); off = 0.06f * MathF.Sin(s * 1.1f); on = true; break;
            case CalypsoMood.Think: a = 2; twist = 0.6f; rate = 2.6f; on = true; break;
            case CalypsoMood.Listen:
                float l = Math.Clamp(Level, 0, 1) * 2;
                a = 1.9f + l * (MathF.Sin(s * 7.1f) * MathF.Sin(s * 2.3f) + 0.5f * MathF.Sin(s * 11.7f));
                twist += 0.5f * l * MathF.Sin(s * 4.2f); on = true; break;
            case CalypsoMood.Sleep: off = 0.95f; break;
        }
        float k = 1 - MathF.Exp(-dt * (_mood == CalypsoMood.Listen && _progress == null ? 14 : 4.5f));
        float a0 = _a, t0 = _twist, o0 = _off, s0 = _spin;
        _a += (a - _a) * k; _twist += (twist - _twist) * k; _off += (off - _off) * k;
        if (rate > 0) { _rate += (rate - _rate) * k; _spin += _rate * dt; }
        else   // glide to the front again, like a spring
        {
            float home = _poked ? _home : MathF.Ceiling((_spin - 0.4f) / Turn) * Turn;
            _rate += (36 * (home - _spin) - 12 * _rate) * dt; _spin += _rate * dt;
            if (MathF.Abs(home - _spin) < 0.01f && MathF.Abs(_rate) < 0.1f) { _spin = _rate = 0; _poked = false; }
        }
        bool settled = !on && !_poked && _spin == 0 && _rate == 0 && MathF.Abs(a - _a) < 0.005f && MathF.Abs(off - _off) < 0.003f && MathF.Abs(twist - _twist) < 0.005f;
        if (settled) { _a = a; _twist = twist; _off = off; }
        if (_a != a0 || _twist != t0 || _off != o0 || _spin != s0) _dirty = true;
        return !settled;
    }

    public void Draw(SKCanvas c, SKRect box, SKColor color)
    {
        float size = MathF.Min(box.Width, box.Height);
        if (size <= 0 || color.Alpha == 0) return;
        float scale = MathF.Max(1, c.TotalMatrix.ScaleX);
        int n = Math.Clamp((int)MathF.Round(size * scale * 0.6f / 8) * 8, 48, 112);
        bool bold = size <= 32;   // a little heavier when small
        if (_path == null || _dirty || n != _n || bold != _bold) { _n = n; _bold = bold; Trace(); _dirty = false; }
        c.Save();
        c.Translate(box.MidX, box.MidY);
        c.Scale(size / 2);
        c.ClipRoundRect(Ball, SKClipOperation.Intersect, true);   // the crisp round edge
        _paint.Color = color;
        c.DrawPath(_path!, _paint);
        c.Restore();
    }

    // The shape: a ball split into light and dark by one wavy line, seen from the front. Works out where the
    // light part is on a grid, then walks round its edge.
    void Trace()
    {
        int n = _n, w = n + 1, cells = w * w;
        if (_v.Length != cells) { _v = new float[cells]; _next = new int[cells * 2]; _at = new SKPoint[cells * 2]; }
        Array.Fill(_next, -1);
        var r = Mul(Mul(Z(-0.5f), Mul(Y(_spin), Z(0.5f))), Base);
        float h = 2f / (n - 4), off = _off + (_bold && _off <= 0.3f ? -0.15f : 0);
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++)
            {
                float v = -1;
                if (i > 0 && j > 0 && i < n && j < n)
                {
                    float x = (i - 2) * h - 1, y = 1 - (j - 2) * h, z = 0, d = MathF.Sqrt(x * x + y * y);
                    if (d < 1) z = MathF.Sqrt(1 - d * d); else { x /= d; y /= d; }
                    float u = r[0] * x + r[3] * y + r[6] * z, q = r[1] * x + r[4] * y + r[7] * z, o = r[2] * x + r[5] * y + r[8] * z, t = 3 * _twist * o;
                    v = o - _a * ((u * u * u - 3 * u * q * q) * MathF.Cos(t) - (3 * u * u * q - q * q * q) * MathF.Sin(t)) - off;
                }
                _v[j * w + i] = v;
            }
        Span<float> f = stackalloc float[4];
        Span<int> id = stackalloc int[4];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int t = j * w + i;
                f[0] = _v[t]; f[1] = _v[t + 1]; f[2] = _v[t + w + 1]; f[3] = _v[t + w];
                int lit = (f[0] > 0 ? 1 : 0) + (f[1] > 0 ? 1 : 0) + (f[2] > 0 ? 1 : 0) + (f[3] > 0 ? 1 : 0);
                if (lit is 0 or 4) continue;
                id[0] = t; id[1] = cells + t + 1; id[2] = t + w; id[3] = cells + t;
                for (int e = 0; e < 4; e++)
                {
                    if (f[e] <= 0 || f[(e + 1) % 4] > 0) continue;   // leaving the light here...
                    int m = (e + 1) % 4;
                    while (!(f[m] <= 0 && f[(m + 1) % 4] > 0)) m = (m + 1) % 4;   // ...and coming back in there
                    _next[id[e]] = id[m];
                    _at[id[e]] = Cross(e, i, j, f[e], f[(e + 1) % 4], h);
                    _at[id[m]] = Cross(m, i, j, f[m], f[(m + 1) % 4], h);
                }
            }
        using var b = new SKPathBuilder();
        for (int s = 0; s < _next.Length; s++)
        {
            if (_next[s] < 0) continue;
            int k = s;
            b.MoveTo(_at[k]);
            while (_next[k] is >= 0 and var m) { _next[k] = -1; k = m; if (_next[k] >= 0) b.LineTo(_at[k]); }
            b.Close();
        }
        _path?.Dispose();
        _path = b.Detach();
    }

    static SKPoint Cross(int edge, int i, int j, float from, float to, float h)
    {
        float l = from / (from - to);
        var (x, y) = edge switch { 0 => (i + l, (float)j), 1 => (i + 1f, j + l), 2 => (i + 1 - l, j + 1f), _ => ((float)i, j + 1 - l) };
        return new((x - 2) * h - 1, (y - 2) * h - 1);
    }

    static float[] Mul(float[] p, float[] q)
    {
        var m = new float[9];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i * 3 + j] = p[i * 3] * q[j] + p[i * 3 + 1] * q[3 + j] + p[i * 3 + 2] * q[6 + j];
        return m;
    }
    static float[] X(float t) => [1, 0, 0, 0, MathF.Cos(t), -MathF.Sin(t), 0, MathF.Sin(t), MathF.Cos(t)];
    static float[] Y(float t) => [MathF.Cos(t), 0, MathF.Sin(t), 0, 1, 0, -MathF.Sin(t), 0, MathF.Cos(t)];
    static float[] Z(float t) => [MathF.Cos(t), -MathF.Sin(t), 0, MathF.Sin(t), MathF.Cos(t), 0, 0, 0, 1];

    public void Dispose() { _path?.Dispose(); _paint.Dispose(); }
}
