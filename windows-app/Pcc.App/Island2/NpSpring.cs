// NotchPixel's spring, ported 1:1 (docs/notchpixel-island-spec.md 1.8): SwiftUI-style response and
// damping, closed-form steps, velocity kept across target changes, and its absolute settle test
// (|offset| < 0.05 and |speed| < 1), which is part of how its motion feels.
using System;

namespace Pcc.App.Island2;

readonly record struct SpringSpec(float Stiffness, float Damping, float Mass)
{
    public static SpringSpec Of(float response, float damping, float mass = 1f)
    {
        float w = 2f * MathF.PI / response;
        return new SpringSpec(mass * w * w, 2f * mass * w * damping, mass);
    }
    public static readonly SpringSpec Open = Of(0.42f, 0.8f);      // hz: size and art while expanded
    public static readonly SpringSpec Calm = Of(0.45f, 1.0f);      // hv: everything else
    public static readonly SpringSpec Progress = Of(0.3f, 1.0f);   // hR: expand, slim, HUD progress
    public static readonly SpringSpec Fade = Of(0.22f, 1.0f);      // tab fade
    public static readonly SpringSpec Bump = Of(0.25f, 0.5f);
}

sealed class NpSpring
{
    public SpringSpec Spec;
    public float Value, Velocity, Target;
    public bool Settled = true;

    public NpSpring(SpringSpec spec, float start) { Spec = spec; Value = Target = start; }

    public void SetTarget(float t) { if (Target != t) { Target = t; Settled = false; } }
    public void Snap(float v) { Value = Target = v; Velocity = 0; Settled = true; }

    public float Step(float dt)
    {
        if (dt <= 0 || Settled) return Value;
        if (dt > 0.25f) { Snap(Target); return Value; }
        float w = MathF.Sqrt(Spec.Stiffness / Spec.Mass);
        float z = Spec.Damping / (2f * MathF.Sqrt(Spec.Stiffness * Spec.Mass));
        float x0 = Value - Target, v0 = Velocity, x, v;
        if (z < 0.999f)
        {
            float wd = w * MathF.Sqrt(1 - z * z), e = MathF.Exp(-z * w * dt), c = MathF.Cos(wd * dt), s = MathF.Sin(wd * dt);
            float a = x0, b = (v0 + z * w * x0) / wd;
            x = e * (a * c + b * s);
            v = e * ((-z * w * a + wd * b) * c + (-z * w * b - wd * a) * s);
        }
        else if (z <= 1.001f)
        {
            float e = MathF.Exp(-w * dt), a = x0, b = v0 + w * x0;
            x = e * (a + b * dt);
            v = e * (b - w * (a + b * dt));
        }
        else
        {
            float r = w * MathF.Sqrt(z * z - 1), r1 = -z * w + r, r2 = -z * w - r;
            float c2 = (v0 - r2 * x0) / (r1 - r2), c1 = x0 - c2;
            float e1 = MathF.Exp(r1 * dt), e2 = MathF.Exp(r2 * dt);
            x = c2 * e1 + c1 * e2; v = c2 * r1 * e1 + c1 * r2 * e2;
        }
        Value = Target + x; Velocity = v;
        if (MathF.Abs(x) < 0.05f && MathF.Abs(v) < 1f) { Value = Target; Velocity = 0; Settled = true; }
        return Value;
    }
}
