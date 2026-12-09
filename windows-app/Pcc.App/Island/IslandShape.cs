// The island's outline, drawn natively: a floating pill, or a notch that hangs from the
// top edge with curved "shoulders" joining the screen edge. Width, height and corner
// radius are animated; the content area follows through SizeChanged.
using System;
using System.Windows;
using System.Windows.Media;

namespace Pcc.App.Island;

public sealed class IslandShape : FrameworkElement
{
    public static readonly DependencyProperty ShapeWidthProperty = Reg(nameof(ShapeWidth), 200);
    public static readonly DependencyProperty ShapeHeightProperty = Reg(nameof(ShapeHeight), 34);
    public static readonly DependencyProperty RadiusProperty = Reg(nameof(Radius), 17);

    static DependencyProperty Reg(string name, double def) =>
        DependencyProperty.Register(name, typeof(double), typeof(IslandShape),
            new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((IslandShape)d).Moved()));

    public double ShapeWidth { get => (double)GetValue(ShapeWidthProperty); set => SetValue(ShapeWidthProperty, value); }
    public double ShapeHeight { get => (double)GetValue(ShapeHeightProperty); set => SetValue(ShapeHeightProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public bool Notch { get; set; }
    /// <summary>left, center or right inside the window (the window itself sits at that side of the screen).</summary>
    public string Align { get; set; } = "center";
    public double SideGap { get; set; } = 18;   // room left/right for the glow when not centred
    /// <summary>On a side edge of the screen: centred top to bottom.</summary>
    public bool Side { get; set; }
    public double TopGap { get; set; } = 6;      // pill only: space above it
    public double Ear { get; set; } = 10;        // notch only: the curve joining the top edge
    public Brush Fill { get; set; } = new SolidColorBrush(Color.FromRgb(12, 12, 16));
    public Pen Edge { get; set; } = new Pen(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)), 1);   // NotchPixel's faint 8% edge

    public event Action? ShapeMoved;
    void Moved() => ShapeMoved?.Invoke();

    // Where the island body is, in this element's coordinates (without the notch's shoulders).
    public Rect Body
    {
        get
        {
            double x = Align == "left" ? SideGap : Align == "right" ? ActualWidth - ShapeWidth - SideGap : (ActualWidth - ShapeWidth) / 2;
            return new Rect(x, Side ? Math.Round((ActualHeight - ShapeHeight) / 2) : Notch ? 0 : TopGap, ShapeWidth, ShapeHeight);
        }
    }

    public Geometry BodyGeometry()
    {
        var b = Body;
        double r = Math.Min(Radius, Math.Min(b.Width, b.Height) / 2);
        if (!Notch) return new RectangleGeometry(b, r, r);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            // The ears can't reach below where the bottom corners start, or they poke out under a thin bar.
            double x = b.X, w = b.Width, h = b.Height, e = Math.Max(0, Math.Min(Ear, h - r));
            c.BeginFigure(new Point(x - e, 0), true, true);
            c.QuadraticBezierTo(new Point(x, 0), new Point(x, e), true, true);
            c.LineTo(new Point(x, h - r), true, true);
            c.ArcTo(new Point(x + r, h), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
            c.LineTo(new Point(x + w - r, h), true, true);
            c.ArcTo(new Point(x + w, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
            c.LineTo(new Point(x + w, e), true, true);
            c.QuadraticBezierTo(new Point(x + w, 0), new Point(x + w + e, 0), true, true);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ShapeWidth < 1) return;
        var geo = BodyGeometry();
        // a soft shadow under the pill so it reads on white pages
        if (!Notch)
        {
            var b = Body; b.Offset(0, 2); b.Inflate(2, 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), null, b, Radius + 2, Radius + 2);
        }
        dc.DrawGeometry(Fill, Notch ? null : Edge, geo);
    }
}
