// The island's music look (Electron PCC's renderer/island/look.js): while music plays, the pill
// moves with it, as a wave, bars or a glow, in the album's colours, the accent or a rainbow.
// Levels come from the system sound (Audio.AudioTap); with none to hear, a gentle made-up beat.
// When the island has shrunk to its handle, the handle itself becomes the look.
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pcc.App.Island;

public sealed class MusicLook : FrameworkElement
{
    const int N = 16;
    readonly float[] _level = new float[N], _peak = new float[N];
    double _fade, _drop, _loud;
    public string Look { get; set; } = "off";      // wave | bars | glow
    public Color[] Colors { get; set; } = { Color.FromRgb(138, 180, 255), Color.FromRgb(255, 143, 199), Color.FromRgb(134, 198, 255) };
    public bool Handle { get; set; }

    /// <summary>One frame: new levels (or null for the made-up beat), and whether it should show.</summary>
    public void Step(float[]? bands, bool active, double dt)
    {
        _fade = Math.Clamp(_fade + (active ? dt / 0.4 : -dt / 0.4), 0, 1);
        double t = Environment.TickCount64 / 1000.0;
        double sum = 0;
        for (int i = 0; i < N; i++)
        {
            float v = bands != null && bands.Length == N ? bands[i]
                : (float)(0.35 + 0.25 * Math.Sin(t * (2.2 + i * 0.37) + i) * (0.6 + 0.4 * Math.Sin(t * 1.7)));
            _level[i] = v > _level[i] ? _level[i] + (v - _level[i]) * 0.6f : _level[i] * 0.86f + v * 0.14f;
            _peak[i] = Math.Max(_level[i], _peak[i] - (float)dt * 0.5f);
            sum += _level[i];
        }
        double loud = sum / N;
        // A "drop": the sound suddenly gets much louder; the look jumps with it for a moment.
        if (loud > _loud * 1.35 && loud > 0.3) _drop = 1;
        _drop = Math.Max(0, _drop - dt * 2.2);
        _loud = _loud * 0.92 + loud * 0.08;
        Opacity = _fade;
        if (_fade > 0) InvalidateVisual();
    }

    Color At(double f)
    {
        var c = Colors;
        if (c.Length == 0) return Color.FromRgb(138, 180, 255);
        double x = Math.Clamp(f, 0, 0.9999) * (c.Length - 1);
        int i = (int)x;
        if (i >= c.Length - 1) return c[^1];
        double k = x - i;
        return Color.FromRgb((byte)(c[i].R + (c[i + 1].R - c[i].R) * k), (byte)(c[i].G + (c[i + 1].G - c[i].G) * k), (byte)(c[i].B + (c[i + 1].B - c[i].B) * k));
    }

    static Color A(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 2 || h < 2 || _fade <= 0) return;
        double boost = 1 + _drop * 0.35;
        switch (Look)
        {
            case "bars":
            {
                // Mirrored from the middle, low pitches in the centre, with little peaks.
                double slot = w / (N * 2), bw = Math.Max(1.5, slot * 0.55);
                for (int i = 0; i < N; i++)
                {
                    double lv = Math.Min(1, _level[i] * boost), bh = Math.Max(2, lv * h * 0.9);
                    var brush = new SolidColorBrush(A(At(i / (double)N), Handle ? 0.95 : 0.55));
                    foreach (int side in new[] { -1, 1 })
                    {
                        double cx = w / 2 + side * (i + 0.5) * slot;
                        dc.DrawRoundedRectangle(brush, null, new Rect(cx - bw / 2, (h - bh) / 2, bw, bh), bw / 2, bw / 2);
                        double py = (h - Math.Max(2, _peak[i] * h * 0.9)) / 2 - 2;
                        dc.DrawRectangle(new SolidColorBrush(A(At(i / (double)N), 0.5)), null, new Rect(cx - bw / 2, Math.Max(0, py), bw, 1.2));
                    }
                }
                break;
            }
            case "wave":
            {
                // Three soft sine strokes whose height follows the bass, middle and treble.
                double t = Environment.TickCount64 / 1000.0;
                for (int k = 0; k < 3; k++)
                {
                    double amp = Math.Min(1, (_level.Skip(k * 5).Take(5).Average()) * boost) * h * 0.42;
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        for (int x = 0; x <= (int)w; x += 3)
                        {
                            double env = Math.Sin(Math.PI * x / w);
                            double y = h / 2 + Math.Sin(x / w * Math.PI * (2 + k) + t * (1.6 + k * 0.7)) * amp * env;
                            if (x == 0) c.BeginFigure(new Point(x, y), false, false); else c.LineTo(new Point(x, y), true, true);
                        }
                    }
                    g.Freeze();
                    dc.DrawGeometry(null, new Pen(new SolidColorBrush(A(Colors[Math.Min(k, Colors.Length - 1)], Handle ? 0.95 : 0.6)), Handle ? 2 : 1.6), g);
                }
                break;
            }
            case "glow":
            {
                // A wash of colour that breathes with the music.
                double lv = Math.Min(1, _loud * 1.6 * boost);
                var b = new RadialGradientBrush { RadiusX = 0.6 + lv * 0.25, RadiusY = 0.9 + lv * 0.3 };
                b.GradientStops.Add(new GradientStop(A(At(0.1), 0.35 + lv * 0.45), 0));
                b.GradientStops.Add(new GradientStop(A(At(0.6), 0.15 + lv * 0.25), 0.55));
                b.GradientStops.Add(new GradientStop(A(At(0.9), 0), 1));
                dc.DrawRectangle(b, null, new Rect(0, 0, w, h));
                break;
            }
        }
    }

    // --- colours ---

    /// <summary>The cover's three main hues, at least 50° apart (like look.js), or null.</summary>
    public static Color[]? AlbumColors(BitmapSource? art)
    {
        if (art == null) return null;
        try
        {
            var small = new TransformedBitmap(art, new ScaleTransform(32.0 / art.PixelWidth, 32.0 / art.PixelHeight));
            var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int pw = conv.PixelWidth, ph = conv.PixelHeight;
            var px = new byte[pw * ph * 4];
            conv.CopyPixels(px, pw * 4, 0);
            var buckets = new double[36];
            var sums = new (double r, double g, double b, double n)[36];
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
                if (d < 0.12 || max < 0.18) continue;   // skip greys, black and white
                double hue = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
                if (hue < 0) hue += 360;
                int k = (int)(hue / 10) % 36;
                double weight = d * max;
                buckets[k] += weight;
                sums[k] = (sums[k].r + r * weight, sums[k].g + g * weight, sums[k].b + b * weight, sums[k].n + weight);
            }
            var picked = new System.Collections.Generic.List<int>();
            foreach (int k in Enumerable.Range(0, 36).OrderByDescending(k => buckets[k]))
            {
                if (buckets[k] <= 0 || picked.Count == 3) break;
                if (picked.All(p => Math.Min(Math.Abs(p - k), 36 - Math.Abs(p - k)) * 10 >= 50)) picked.Add(k);
            }
            if (picked.Count == 0) return null;
            var colors = picked.Select(k =>
            {
                var s = sums[k];
                // brighten so it reads on the dark island
                double r = s.r / s.n, g = s.g / s.n, b = s.b / s.n, m = Math.Max(r, Math.Max(g, b));
                double f = m < 0.75 ? 0.75 / m : 1;
                return Color.FromRgb((byte)Math.Min(255, r * f * 255), (byte)Math.Min(255, g * f * 255), (byte)Math.Min(255, b * f * 255));
            }).ToList();
            while (colors.Count < 3) colors.Add(colors[^1]);
            return colors.ToArray();
        }
        catch { return null; }
    }

    /// <summary>A rainbow that slowly turns.</summary>
    public static Color[] Rainbow(double t) => Enumerable.Range(0, 3).Select(i => FromHue((t * 40 + i * 120) % 360)).ToArray();

    public static Color FromHue(double h)
    {
        double c = 0.85, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = 0.15;
        var (r, g, b) = h < 60 ? (c, x, 0.0) : h < 120 ? (x, c, 0.0) : h < 180 ? (0.0, c, x) : h < 240 ? (0.0, x, c) : h < 300 ? (x, 0.0, c) : (c, 0.0, x);
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
