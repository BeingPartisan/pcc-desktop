// PCC's own pixel pet (cat, dog, bunny) on the resting island, kept exactly as PCC has it:
// same brain (Island/PetBrain) and same sprites (Island/PetSprites), drawn with Skia.
using System;
using SkiaSharp;
using Pcc.App.Island;

namespace Pcc.App.Island2;

sealed class PetPainter
{
    readonly PetBrain _brain = new();
    readonly SKPaint _p = new() { IsAntialias = false };
    float _fade;
    PetPose _pose;

    /// <summary>Keeps its life going even while hidden; fades in after 120 ms, like the old island.</summary>
    public bool Step(string kind, bool want, double dt)
    {
        if (kind == "off") { _fade = 0; return false; }
        _pose = _brain.At(Environment.TickCount64 / 1000.0);
        float target = want ? 1 : 0;
        _fade = want ? MathF.Min(1, _fade + (float)dt / 0.26f) : MathF.Max(0, _fade - (float)dt / 0.12f);
        return _fade > 0 || target > 0;
    }

    public void Draw(SKCanvas c, SKRect pill, string kind, SKColor ink, float alpha)
    {
        float a = _fade * alpha;
        if (kind == "off" || a <= 0.001f || pill.Width < 40) return;
        var set = PetSprites.For(kind);
        var p = _pose;
        int lift = 0;
        string[] rows = p.Action switch
        {
            PetAction.Walk when set.Hop != null => (lift = set.Hop[p.Frame % set.Hop.Length]) > 0 ? set.Walk2 : set.Walk1,
            PetAction.Walk => p.Frame % 2 == 0 ? set.Walk1 : set.Walk2,
            PetAction.Sleep => set.Sleep,
            _ => p.Frame == 1 ? set.Blink : set.Sit,
        };
        float scale = c.TotalMatrix.ScaleX <= 0 ? 1 : c.TotalMatrix.ScaleX;
        float px = MathF.Max(1, MathF.Round(2 * scale)) / scale;
        float h = pill.Height, w = pill.Width, r = h / 2, spriteW = 14 * px;
        float room = MathF.Max(0, w - r * 2 - spriteW);
        float x0 = Snap(pill.Left + r + room * (float)Math.Clamp(p.X, 0, 1), scale);
        float y0 = Snap(pill.Top + h - 5 - (10 + lift) * px, scale);
        _p.Color = ink.WithAlpha((byte)(ink.Alpha * a));
        for (int row = 0; row < 10; row++)
            for (int col = 0; col < 14; col++)
                if (rows[row][p.FacingRight ? col : 13 - col] == '#')
                    c.DrawRect(SKRect.Create(x0 + col * px, y0 + row * px, px, px), _p);
        if (p.Action == PetAction.Sleep)
        {
            float s = px * 0.5f, hx = x0 + (p.FacingRight ? 12 : 1) * px;
            for (int i = 0; i < 2; i++)
            {
                int step = (p.Frame + i * 2) % 3;
                _p.Color = ink.WithAlpha((byte)((208 - step * 64) * a));
                float x = hx + (p.FacingRight ? 1 : -1) * (i * 3 + step) * s;
                float y = y0 + 2 * px - step * px - i * 3 * s;
                c.DrawRect(SKRect.Create(x, y, s * 3, s), _p);
                c.DrawRect(SKRect.Create(x + s, y + s, s, s), _p);
                c.DrawRect(SKRect.Create(x, y + s * 2, s * 3, s), _p);
            }
        }
    }

    static float Snap(float v, float scale) => MathF.Round(v * scale) / scale;
}
