// A spring for the island's motion, the way NotchPixel moves its island (core/Q/Qc.cs, Qs.cs in the study):
// SwiftUI-style settings (response = how long a swing takes, damping 1 = no bounce, below 1 = a little overshoot)
// solved exactly each frame, so it's steady whatever the frame time, and changing the target halfway keeps
// the current position and speed (no jumps when a tab's height changes mid-animation).
using System;

namespace Pcc.App.Island;

public sealed class Spring
{
    double _x, _v, _target;
    readonly double _w, _z;   // natural frequency (rad/s) and damping fraction

    public Spring(double response, double damping, double start = 0)
    {
        _w = 2 * Math.PI / response;
        _z = damping;
        _x = _target = start;
    }

    public double Value => _x;
    public double Target { get => _target; set => _target = value; }
    public bool Settled => Math.Abs(_x - _target) < 0.05 && Math.Abs(_v) < 1;

    /// <summary>Puts it straight at a value, still.</summary>
    public void Snap(double v) { _x = _target = v; _v = 0; }

    /// <summary>Moves on by dt seconds; returns true while still moving.</summary>
    public bool Step(double dt)
    {
        if (dt <= 0) return !Settled;
        if (dt > 0.25 || Settled) { _x = _target; _v = 0; return false; }
        double x0 = _x - _target, v0 = _v, w = _w, z = _z, x, v;
        if (z < 1)
        {
            double wd = w * Math.Sqrt(1 - z * z), e = Math.Exp(-z * w * dt);
            double c = Math.Cos(wd * dt), s = Math.Sin(wd * dt);
            double b = (v0 + z * w * x0) / wd;
            x = e * (x0 * c + b * s);
            v = -z * w * x + e * (-x0 * wd * s + b * wd * c);   // the derivative of x
        }
        else if (z == 1)
        {
            double e = Math.Exp(-w * dt), b = v0 + w * x0;
            x = (x0 + b * dt) * e;
            v = (b - w * (x0 + b * dt)) * e;
        }
        else
        {
            double r = w * Math.Sqrt(z * z - 1), r1 = -z * w + r, r2 = -z * w - r;
            double c2 = (v0 - r1 * x0) / (r2 - r1), c1 = x0 - c2;
            double e1 = Math.Exp(r1 * dt), e2 = Math.Exp(r2 * dt);
            x = c1 * e1 + c2 * e2;
            v = c1 * r1 * e1 + c2 * r2 * e2;
        }
        _x = _target + x; _v = v;
        if (Settled) { _x = _target; _v = 0; return false; }
        return true;
    }
}
