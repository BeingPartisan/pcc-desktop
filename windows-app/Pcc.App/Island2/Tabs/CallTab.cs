// The Call tab: the big round mic button on the
// left (red when muted, "Click to talk" / "Click to mute"), and on the right the call clock in big mono with its
// Live / Muted chip, a Camera on chip and where the call is.
// From PCC's Call tab: "in a call" means an app is using the mic (Windows' record), the apps holding the mic and
// the camera, Mute mutes the mic for every app, the class you're in and how long it has left, and your last
// call's length. PCC has no device names or levels, test sound, camera preview or calendar links, so the device
// rows, meters, Check camera, the device picker and Join aren't drawn.
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class CallTab : Tab
{
    public CallTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Call;
    public override float Height => 176;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "call") >= 0;

    bool? _mutedNow;     // the click's result until PCC's snapshot catches up (at most 2 s)
    double _mutedAt;

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var call = Feed.CallState;
        var content = IslandUi.Content(panel);
        bool muted = call?.Muted ?? false;
        if (_mutedNow is { } mn) { if (mn == muted || K.Now - _mutedAt > 2) _mutedNow = null; else muted = mn; }
        var leftCol = new SKRect(content.Left, content.Top, content.Left + 128, content.Bottom);
        MicButton(c, leftCol, muted, alpha);
        float x = leftCol.Right + 14;
        var rightCol = new SKRect(x, content.Top, content.Right, content.Bottom);
        if (call?.InCall == true && call.Since is { } since)
        {
            InCallInfo(c, rightCol, call, DateTime.Now - since, muted, alpha);
            K.Animating = true;     // the clock and the live dot
        }
        else
        {
            K.Text(c, "No call right now", x, content.Top + 14, SKTextAlign.Left, K.Body, IslandUi.At(Kit.Ink, 240 * alpha));
            string sub = call != null && call.LastLength > TimeSpan.FromSeconds(5)
                ? $"Your last call ran {IslandUi.Clock(call.LastLength)}."
                : "When an app uses your mic, the call timer and Mute show up here.";
            float y = content.Top + 31;
            foreach (var l in IslandUi.WrapA(K, sub, K.Caption, rightCol.Width, 2)) { K.Text(c, l, x, y, SKTextAlign.Left, K.Caption, Kit.T(153, alpha)); y += 15; }
        }
    }

    void MicButton(SKCanvas c, SKRect col, bool muted, float alpha)
    {
        var ctr = new SKPoint(col.MidX, col.Top + 50);
        var hitR = SKRect.Create(ctr.X - 38, ctr.Y - 38, 76, 76);
        float h = K.Hover(Hit.MicToggle, hitR), pr = K.Press(Hit.MicToggle, hitR);
        float rad = 32 * (1 + 0.04f * h - 0.06f * pr);
        K.Circle(c, ctr.X, ctr.Y, rad, muted ? IslandUi.At(IslandUi.Red, 255 * alpha) : IslandUi.At(Kit.White, (24 + 16 * h) * alpha));
        K.Icon(c, muted ? "MicOff" : "Mic", ctr.X, ctr.Y, 26, IslandUi.At(Kit.Ink, 255 * alpha));
        K.AddHit(Hit.MicToggle, hitR);
        var (label, lc) = muted ? ("Muted", IslandUi.Red) : ("Mic on", IslandUi.At(Kit.Ink, 192));
        K.Text(c, label, ctr.X, col.Top + 102, SKTextAlign.Center, K.Caption, IslandUi.At(lc, lc.Alpha * alpha));
        var hint = IslandUi.WrapA(K, muted ? "Click to talk" : "Click to mute", K.Caption, col.Width - 6, 2);
        for (int i = 0; i < hint.Count; i++) K.Text(c, hint[i], ctr.X, col.Top + 116 + i * 13, SKTextAlign.Center, K.Caption, Kit.T(115, alpha));
    }

    void InCallInfo(SKCanvas c, SKRect r, CallSnap call, TimeSpan elapsed, bool muted, float alpha)
    {
        string dur = IslandUi.Clock(elapsed);
        K.Text(c, dur, r.Left, r.Top + 20, SKTextAlign.Left, K.BigMono, IslandUi.At(Kit.Ink, 255 * alpha));
        string st = muted ? "Muted" : "Live";
        var chip = SKRect.Create(r.Left + K.Measure(K.BigMono, dur) + 10, r.Top + 6, K.Measure(K.Caption, st) + 22, 18);
        var col = muted ? IslandUi.Red : IslandUi.CallGreen;
        K.Round(c, chip, 9, IslandUi.At(col, 46 * alpha));
        float k = muted ? 1 : 0.55f + 0.45f * MathF.Sin((float)K.Now * 4);
        K.Circle(c, chip.Left + 9, chip.MidY, 3, IslandUi.At(col, 255 * k * alpha));
        K.Text(c, st, chip.Left + 16, chip.MidY + 4, SKTextAlign.Left, K.Caption, IslandUi.At(col, 255 * alpha));
        float x = r.Left;
        if (call.Cameras.Count > 0)
        {
            const string label = "Camera on";
            var b = SKRect.Create(x, r.Top + 25, K.Measure(K.Caption, label) + 26, 15);
            K.Round(c, b, 7.5f, IslandUi.At(IslandUi.Amber, 38 * alpha));
            K.Icon(c, "Camera", b.Left + 9, b.MidY, 9, IslandUi.At(IslandUi.Amber, 255 * alpha));
            K.Text(c, label, b.Left + 17, b.MidY + 3.5f, SKTextAlign.Left, K.Caption, IslandUi.At(IslandUi.Amber, 255 * alpha));
            x = b.Right + 5;
        }
        string where = call.Apps.Count > 0 ? "In " + string.Join(", ", call.Apps) : "";
        if (where.Length > 0 && r.Right - x > 30)
            K.Text(c, K.Ellipsize(where, K.Caption, r.Right - x), x, r.Top + 36, SKTextAlign.Left, K.Caption, Kit.T(160, alpha));

        // PCC: the class you're in and when it ends, and which apps have the camera.
        float y = r.Top + 58;
        if (call.Meeting is { Length: > 0 } meeting) Line(c, r, ref y, "Calendar", meeting, alpha);
        if (call.Cameras.Count > 0) Line(c, r, ref y, "Camera", "Camera · " + string.Join(", ", call.Cameras), alpha);
    }

    void Line(SKCanvas c, SKRect r, ref float y, string icon, string text, float alpha)
    {
        var row = SKRect.Create(r.Left, y, r.Width, 27);
        K.Round(c, row, 9, IslandUi.At(Kit.White, 16 * alpha));
        K.Icon(c, icon, row.Left + 14, row.MidY, 13, IslandUi.At(Kit.Ink, 200 * alpha));
        K.Text(c, K.Ellipsize(text, K.Caption, row.Right - 10 - (row.Left + 27)), row.Left + 27, row.MidY + 4, SKTextAlign.Left, K.Caption, IslandUi.At(Kit.Ink, 236 * alpha));
        y = row.Bottom + 6;
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        if (hit != Hit.MicToggle) return false;
        K.Kick(hit);
        bool muted = _mutedNow ?? Feed.CallState?.Muted ?? false;
        _mutedNow = !muted; _mutedAt = K.Now;
        Feed.WebDo(h =>
        {
            if (h.Call is not { } call) return;
            try { call.Mic?.SetMuted(!muted); } catch { }
            call.Bump();
        });
        return true;
    }
}
