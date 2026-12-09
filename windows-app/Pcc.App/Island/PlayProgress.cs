// The song's progress on the island's Music tab, in PCC's own playful styles:
//   line  - a clean bar with a round head
//   wave  - the played part wiggles like a string while the music plays, the rest lies flat
//   dots  - a row of beads that fill up, the current one bobbing
//   glow  - a bar in the album's colours with a soft glowing head
using System;
using System.Windows;
using System.Windows.Media;

namespace Pcc.App.Island;

public sealed class PlayProgress : FrameworkElement
{
    public double Value { get; set; }          // 0..1
    public bool Playing { get; set; }
    public string Look { get; set; } = "line";
    public Color[] Colors { get; set; } = { Colors_.White };

    static class Colors_ { public static readonly Color White = Color.FromRgb(255, 255, 255); }

    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
    static readonly Brush White = Brushes.White;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, mid = h / 2, v = Math.Clamp(Value, 0, 1), x = w * v;
        if (w < 4) return;
        double t = Environment.TickCount64 / 1000.0;
        switch (Look)
        {
            case "wave":
            {
                dc.DrawLine(new Pen(Track, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(x, mid), new Point(w, mid));
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(0, mid), false, false);
                    double amp = Playing ? 3 : 0.6;
                    for (double px = 2; px <= x; px += 2)
                        c.LineTo(new Point(px, mid + Math.Sin(px / 7 - t * 6) * amp * Math.Min(1, (x - px) / 14 + 0.15)), true, true);
                }
                g.Freeze();
                dc.DrawGeometry(null, new Pen(White, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
                dc.DrawEllipse(White, null, new Point(x, mid), 4, 4);
                break;
            }
            case "dots":
            {
                int n = Math.Max(8, (int)(w / 11));
                double step = w / n;
                int cur = (int)Math.Min(n - 1, Math.Floor(v * n));
                for (int i = 0; i < n; i++)
                {
                    double cx = step * (i + 0.5), cy = mid;
                    bool done = i < cur;
                    double r = 2.6;
                    if (i == cur) { r = 3.6; if (Playing) cy -= Math.Abs(Math.Sin(t * 5)) * 2.5; }
                    dc.DrawEllipse(done || i == cur ? White : Track, null, new Point(cx, cy), r, r);
                }
                break;
            }
            case "glow":
            {
                dc.DrawRoundedRectangle(Track, null, new Rect(0, mid - 2, w, 4), 2, 2);
                if (x > 1)
                {
                    var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                    for (int i = 0; i < Colors.Length; i++) grad.GradientStops.Add(new GradientStop(Colors[i], Colors.Length == 1 ? 0 : i / (double)(Colors.Length - 1)));
                    dc.DrawRoundedRectangle(grad, null, new Rect(0, mid - 2, x, 4), 2, 2);
                }
                var head = Colors[^1];
                double pulse = Playing ? 0.5 + 0.5 * Math.Sin(t * 4) : 0.4;
                var halo = new RadialGradientBrush(Color.FromArgb((byte)(120 * pulse + 60), head.R, head.G, head.B), Color.FromArgb(0, head.R, head.G, head.B));
                dc.DrawEllipse(halo, null, new Point(x, mid), 9, 9);
                dc.DrawEllipse(White, null, new Point(x, mid), 3.5, 3.5);
                break;
            }
            default:
            {
                dc.DrawRoundedRectangle(Track, null, new Rect(0, mid - 2, w, 4), 2, 2);
                if (x > 1) dc.DrawRoundedRectangle(White, null, new Rect(0, mid - 2, x, 4), 2, 2);
                dc.DrawEllipse(White, null, new Point(x, mid), 5, 5);
                break;
            }
        }
    }
}
