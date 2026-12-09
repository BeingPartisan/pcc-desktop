// A little pixel pet that lives on the resting island (Settings → Island → Pet).
// Behaviour follows NotchPixel's: it sits, walks to a random spot along the pill, looks around,
// blinks now and then, and naps (with floating z's); after 2 minutes out of sight it's found asleep.
// The drawings are PCC's own: 14 x 10 pixel sprites facing right, drawn in the island's text colour.
using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pcc.App.Island;

enum PetAction { Sit, Walk, Look, Sleep }

/// <summary>Where the pet is and what it's doing: X from 0 (left) to 1 (right), and which frame to draw.</summary>
readonly record struct PetPose(double X, bool FacingRight, PetAction Action, int Frame);

/// <summary>NotchPixel's pet brain: a small random state machine over time (seconds).</summary>
sealed class PetBrain
{
    const double Step = 0.016;          // how far one walking frame moves (of the whole width)
    const double Fps = 8;               // walking frames per second
    readonly Random _rng = new();
    PetAction _action;
    double _since, _until;
    double _x = 0.5, _target;
    bool _right = true;
    double _last = double.NaN;

    public PetPose At(double t)
    {
        if (double.IsNaN(_last)) Start(PetAction.Sit, t, 2, 4);
        else if (t - _last > 120) Start(PetAction.Sleep, t, 20, 50);   // been away a while: found napping
        _last = t;
        for (int i = 0; i < 16 && t >= _until; i++) Next(_until);
        double age = t - _since;
        int f = (int)(age * Fps);
        return _action switch
        {
            PetAction.Walk => new PetPose(WalkX(f), _right, PetAction.Walk, f % 4),
            PetAction.Sleep => new PetPose(_x, _right, PetAction.Sleep, (int)(age / 0.8) % 3),
            _ => new PetPose(_x, _right, _action, f % 23 == 11 ? 1 : 0),   // 1 = blink
        };
    }

    double WalkX(int f)
    {
        double d = Math.Min(f * Step, Math.Abs(_target - _x));
        return _right ? _x + d : _x - d;
    }

    void Next(double t)
    {
        if (_action == PetAction.Walk) _x = _target;
        double r = _rng.NextDouble();
        switch (_action)
        {
            case PetAction.Sleep: Start(PetAction.Sit, t, 2, 4); return;
            case PetAction.Walk: Start(r < 0.5 ? PetAction.Look : PetAction.Sit, t, 2, 5); return;
        }
        if (r < 0.55) Walk(t);
        else if (r < 0.70) Start(PetAction.Look, t, 2, 4);
        else if (r < 0.86) Start(PetAction.Sit, t, 3, 6);
        else Start(PetAction.Sleep, t, 20, 50);
    }

    void Start(PetAction a, double t, double min, double max)
    {
        _action = a;
        _since = t;
        _until = t + min + _rng.NextDouble() * (max - min);
        if (a == PetAction.Look && _rng.NextDouble() < 0.5) _right = !_right;
    }

    void Walk(double t)
    {
        double to;
        do to = _rng.NextDouble(); while (Math.Abs(to - _x) < 0.25);
        _target = to;
        _right = to > _x;
        _action = PetAction.Walk;
        _since = t;
        _until = t + Math.Ceiling(Math.Abs(to - _x) / Step) / Fps;
    }
}

/// <summary>PCC's pet drawings. Each frame is 10 rows of 14 pixels, facing right ('#' = a pixel).</summary>
static class PetSprites
{
    public sealed record Set(string[] Sit, string[] Blink, string[] Walk1, string[] Walk2, string[] Sleep, int[]? Hop = null);

    public static readonly Set Cat = new(
        Sit: [
            "..........#..#",
            "..........####",
            "..........####",
            "..#.......#.##",
            ".#........####",
            ".#....######..",
            ".#..########..",
            "..#.########..",
            "...#########..",
            "....#.#..#.#..",
        ],
        Blink: [
            "..........#..#",
            "..........####",
            "..........####",
            "..#.......####",
            ".#........####",
            ".#....######..",
            ".#..########..",
            "..#.########..",
            "...#########..",
            "....#.#..#.#..",
        ],
        Walk1: [
            "..........#..#",
            "..........####",
            "..........####",
            "..........#.##",
            ".##.......####",
            "...#..######..",
            "....########..",
            "....########..",
            "....########..",
            "....#...#..#..",
        ],
        Walk2: [
            "..........#..#",
            "..........####",
            "..........####",
            "..........#.##",
            "##........####",
            "..##..######..",
            "....########..",
            "....########..",
            "....########..",
            ".....#.#..#...",
        ],
        Sleep: [
            "..............",
            "..............",
            "..............",
            "..............",
            "..........#..#",
            ".....#########",
            "...##########.",
            ".#############",
            ".############.",
            "..##########..",
        ]);

    public static readonly Set Dog = new(
        Sit: [
            "..............",
            ".........###..",
            "........#####.",
            "........##.###",
            ".#......######",
            "..#....##.....",
            "..#########...",
            "...########...",
            "...########...",
            "...#.#..#.#...",
        ],
        Blink: [
            "..............",
            ".........###..",
            "........#####.",
            "........######",
            ".#......######",
            "..#....##.....",
            "..#########...",
            "...########...",
            "...########...",
            "...#.#..#.#...",
        ],
        Walk1: [
            "..............",
            ".........###..",
            "........#####.",
            "........##.###",
            "##......######",
            "..#....##.....",
            "..#########...",
            "...########...",
            "...########...",
            "...#...#...#..",
        ],
        Walk2: [
            "..............",
            ".........###..",
            "........#####.",
            "........##.###",
            ".##.....######",
            "...#...##.....",
            "...########...",
            "...########...",
            "...########...",
            "....#.#...#.#.",
        ],
        Sleep: [
            "..............",
            "..............",
            "..............",
            "..............",
            "..............",
            ".........###..",
            "........######",
            "..############",
            ".#############",
            "..###########.",
        ]);

    public static readonly Set Bunny = new(
        Sit: [
            "..........#.#.",
            "..........#.#.",
            "..........#.#.",
            ".........#####",
            ".........##.##",
            "......#######.",
            "....#########.",
            "..##########..",
            "...#########..",
            "....##...##...",
        ],
        Blink: [
            "..........#.#.",
            "..........#.#.",
            "..........#.#.",
            ".........#####",
            ".........#####",
            "......#######.",
            "....#########.",
            "..##########..",
            "...#########..",
            "....##...##...",
        ],
        Walk1: [
            "..........#.#.",
            "..........#.#.",
            "..........#.#.",
            ".........#####",
            ".........##.##",
            "......#######.",
            "....#########.",
            "..##########..",
            "...#########..",
            "....##...##...",
        ],
        Walk2: [
            "...........#.#",
            "..........#.#.",
            "..........#.#.",
            ".........#####",
            ".........##.##",
            ".....########.",
            "..###########.",
            "...#########..",
            "..##......##..",
            ".##........#..",
        ],
        Sleep: [
            "..............",
            "..............",
            "..............",
            "..............",
            "..............",
            "........####..",
            "......#######.",
            "..###########.",
            ".############.",
            "..##########..",
        ],
        Hop: [0, 1, 2, 1]);   // the bunny hops instead of walking: lift in pixels per frame

    public static Set For(string kind) => kind switch { "dog" => Dog, "bunny" => Bunny, _ => Cat };
}

/// <summary>Draws the pet inside the resting pill; it checks every tick whether it should be showing.</summary>
sealed class PetView : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(PetView), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    readonly PetBrain _brain = new();
    readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    PetPose _pose;
    bool _on;

    /// <summary>Which pet ("cat", "dog", "bunny"), or "off".</summary>
    public string Kind { get; set; } = "off";
    /// <summary>Asked every tick: is the island resting with nothing up?</summary>
    public Func<bool>? Wanted { get; set; }

    public PetView()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);   // crisp pixels, no seams between them
        _timer.Interval = TimeSpan.FromMilliseconds(125);
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    void Tick()
    {
        bool want = Kind != "off" && Wanted?.Invoke() == true;
        if (want != _on)
        {
            _on = want;
            BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(want ? 1 : 0, TimeSpan.FromMilliseconds(want ? 260 : 120)) { BeginTime = TimeSpan.FromMilliseconds(want ? 120 : 0) });
        }
        if (Kind == "off") return;
        // Keep its life going even while hidden, so it's somewhere else when it comes back.
        var p = _brain.At(Environment.TickCount64 / 1000.0);
        if (_on && p != _pose) { _pose = p; InvalidateVisual(); }
        else _pose = p;
        _timer.Interval = TimeSpan.FromMilliseconds(!_on ? 500 : p.Action == PetAction.Walk ? 125 : 250);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Kind == "off" || ActualWidth < 40) return;
        var set = PetSprites.For(Kind);
        var p = _pose;
        int lift = 0;
        string[] rows = p.Action switch
        {
            PetAction.Walk when set.Hop != null => (lift = set.Hop[p.Frame % set.Hop.Length]) > 0 ? set.Walk2 : set.Walk1,
            PetAction.Walk => p.Frame % 2 == 0 ? set.Walk1 : set.Walk2,
            PetAction.Sleep => set.Sleep,
            _ => p.Frame == 1 ? set.Blink : set.Sit,
        };
        // Whole device pixels so it stays crisp: about 2 screen pixels per pet pixel.
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double px = Math.Max(1, Math.Round(2 * scale)) / scale;
        double h = ActualHeight, w = ActualWidth;
        double r = h / 2;
        double spriteW = 14 * px;
        double room = Math.Max(0, w - r * 2 - spriteW);
        double x0 = Snap(r + room * Math.Clamp(p.X, 0, 1), scale);
        double y0 = Snap(h - 5 - (10 + lift) * px, scale);
        var brush = Foreground;
        for (int row = 0; row < 10; row++)
            for (int col = 0; col < 14; col++)
                if (rows[row][p.FacingRight ? col : 13 - col] == '#')
                    dc.DrawRectangle(brush, null, new Rect(x0 + col * px, y0 + row * px, px, px));
        if (p.Action == PetAction.Sleep) DrawZs(dc, x0, y0, px, p);
    }

    /// <summary>Two little z's drifting up from its head while it sleeps.</summary>
    void DrawZs(DrawingContext dc, double x0, double y0, double px, PetPose p)
    {
        double s = px * 0.5;
        double hx = x0 + (p.FacingRight ? 12 : 1) * px;
        for (int i = 0; i < 2; i++)
        {
            int step = (p.Frame + i * 2) % 3;
            var c = Foreground is SolidColorBrush b ? b.Color : Colors.White;
            var brush = new SolidColorBrush(Color.FromArgb((byte)(208 - step * 64), c.R, c.G, c.B));
            double x = hx + (p.FacingRight ? 1 : -1) * (i * 3 + step) * s;
            double y = y0 + 2 * px - step * px - i * 3 * s;
            dc.DrawRectangle(brush, null, new Rect(x, y, s * 3, s));
            dc.DrawRectangle(brush, null, new Rect(x + s, y + s, s, s));
            dc.DrawRectangle(brush, null, new Rect(x, y + s * 2, s * 3, s));
        }
    }

    static double Snap(double v, double scale) => Math.Round(v * scale) / scale;
}
