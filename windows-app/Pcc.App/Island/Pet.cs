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
