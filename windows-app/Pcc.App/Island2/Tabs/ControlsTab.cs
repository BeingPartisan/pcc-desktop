// The Controls tab, ported from NotchPixel (docs/notchpixel-tabs-controls.md section 1): brightness and
// volume as tall sliders whose label flips colour where the fill cuts through it, a 3x2 grid of toggle
// tiles, and the power-mode track with its sliding pill (14/s). PCC's own second page of tiles (music
// look, hide 30 min / 2 hours, island shape, lock, open PCC) stays: the wheel over the grid flips pages,
// shown by two dots in the grid's spare 8 px, like the old island's.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class ControlsTab : Tab
{
    public ControlsTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Controls;
    public override float Height => 204;

    float _chipPos = -1, _page, _pageTarget;
    float? _dragB, _dragV;
    double _heldB = -10, _heldV = -10;
    SKRect _bRect, _vRect, _grid;
    static readonly (string Name, string Label)[] Modes = { ("battery", "Battery"), ("balanced", "Balanced"), ("performance", "Performance") };

    static SKColor Fg(float a) => Kit.T(255, a);

    public override void Draw(SKCanvas c, SKRect r, float a)
    {
        Feed.Seen(ref Feed.ControlsSeen);
        var s = Feed.Controls ?? new ControlsSnap(null, 0, false, null, null, null, null, false, 100, true, false, "", "", false, "", "", false);
        var inner = new SKRect(r.Left + 16, r.Top + 28, r.Right - 16, r.Bottom - 12);

        // ---- sliders ----
        _bRect = SKRect.Create(inner.Left, inner.Top, 56, 120);
        bool bOn = s.Brightness != null;
        float bVal = Live(Hit.BrightnessSlider, _bRect, ref _dragB, _heldB, bOn ? s.Brightness!.Value : 0, Feed.WantBrightness);
        int bPct = (int)MathF.Round(bVal * 100);
        Slider(c, _bRect, Hit.BrightnessSlider, bOn ? bVal : 0, bOn, false, "Sun", bOn ? $"{bPct}%" : "n/a", a);

        _vRect = SKRect.Create(_bRect.Right + 8, inner.Top, 56, 120);
        float v = Math.Clamp(Live(Hit.VolumeSlider, _vRect, ref _dragV, _heldV, s.Volume, Feed.WantVolume), 0, 1);
        bool muted = s.Muted && _dragV == null;
        string vIcon = muted || v <= 0.01f ? "VolumeX" : v > 0.5f ? "Volume2" : "Volume1";
        Slider(c, _vRect, Hit.VolumeSlider, v, true, muted, vIcon, muted ? "Muted" : $"{(int)MathF.Round(v * 100)}%", a);

        // ---- tile grid (two pages) ----
        float x0 = _vRect.Right + 8;
        float tileW = (inner.Right - x0 - 16) / 3f;
        _grid = new SKRect(x0, inner.Top, x0 + 3 * tileW + 16, inner.Top + 120);
        _page = K.Smooth(_page, _pageTarget, 14);
        c.Save();
        var clip = _grid; clip.Inflate(3, 3);
        c.ClipRect(clip, SKClipOperation.Intersect, true);
        for (int page = 0; page < 2; page++)
        {
            float dy = (page - _page) * 128;
            if (MathF.Abs(dy) >= 127.5f) continue;
            bool live = MathF.Abs(page - _pageTarget) < 0.01f;
            for (int i = 0; i < 6; i++)
            {
                var t = SKRect.Create(x0 + (i % 3) * (tileW + 8), inner.Top + (i / 3) * 64 + dy, tileW, 56);
                float pa = a * (1 - MathF.Min(1, MathF.Abs(dy) / 128f) * 0.6f);
                if (page == 0) SystemTile(c, t, i, s, pa, live);
                else PccTile(c, t, i, s, pa, live);
            }
        }
        c.Restore();
        // page dots in the 8 px the grid leaves free at the right
        for (int p = 0; p < 2; p++)
        {
            float dx = inner.Right - 4, dy = inner.Top + 60 + (p == 0 ? -5 : 5);
            float sel = 1 - Math.Clamp(MathF.Abs(_page - p), 0, 1);
            K.Circle(c, dx, dy, 2, Kit.T((int)(89 + 166 * sel), a));
            K.AddHit(Hit.PccTile, SKRect.Create(dx - 5, dy - 5, 10, 10), 100 + p);
        }

        PowerRow(c, new SKRect(inner.Left, inner.Top + 128, inner.Right, inner.Top + 160), s, a);
    }

    /// <summary>The slider's shown value: the drag while held (applied as it moves), then the snapshot once it catches up.</summary>
    float Live(Hit hit, SKRect rect, ref float? drag, double heldAt, float snap, Action<float> apply)
    {
        if (K.PointerDown && K.Pressed is { } pr && pr.Item1 == hit && K.Pointer is { } p)
        {
            float val = Math.Clamp(1 - (p.Y - rect.Top) / rect.Height, 0, 1);
            if (drag != val) { drag = val; apply(val); }
            return val;
        }
        if (drag is { } d)
        {
            if (K.Now - heldAt < 1.2 && MathF.Abs(d - snap) > 0.011f) { K.Animating = true; return d; }
            drag = null;
        }
        return snap;
    }

    void Slider(SKCanvas c, SKRect R, Hit hit, float value, bool enabled, bool muted, string icon, string text, float a)
    {
        float hover = enabled ? K.Hover(hit, (K.PointerDown && K.Pressed is { } pr && pr.Item1 == hit) || K.In(R)) : 0;
        float dim = enabled ? 1 : 0.35f;
        var rr = new SKRoundRect(R, K.R(18));
        K.FillP.Color = Kit.Wh((int)(20 + 8 * hover), a * dim);
        c.DrawRoundRect(rr, K.FillP);
        float fillTop = R.Bottom - R.Height * Math.Clamp(value, 0, 1);
        if (value > 0.001f)
        {
            c.Save(); c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
            K.Rect(c, new SKRect(R.Left, fillTop, R.Right, R.Bottom), muted ? Kit.Wh(85, a * dim) : Kit.T(255, a * dim));
            c.Restore();
        }
        bool mono = text.EndsWith("%");
        bool split = value > 0.001f && !muted;
        void Label(SKColor col)
        {
            K.Icon(c, icon, R.MidX, R.Bottom - 17, 18, Kit.A(col, 255 * a * dim));
            K.Text(c, text, R.MidX, R.Top + 19, SKTextAlign.Center, mono ? K.Mono : K.Caption, Kit.A(col, 240 * a * dim));
        }
        c.Save(); if (split) c.ClipRect(new SKRect(R.Left, R.Top - 4, R.Right, fillTop));
        Label(Kit.Ink); c.Restore();
        if (split) { c.Save(); c.ClipRect(new SKRect(R.Left, fillTop, R.Right, R.Bottom + 4)); Label(Kit.Dark); c.Restore(); }
        if (enabled) K.AddHit(hit, R);
    }

    static string OnOff(bool? on, string missing = "Not here") => on == null ? missing : on.Value ? "On" : "Off";

    void SystemTile(SKCanvas c, SKRect t, int i, ControlsSnap s, float a, bool live)
    {
        // PCC's tiles open Windows' Settings when Windows won't say, so they stay clickable (dimmed).
        switch (i)
        {
            case 0: Toggle(c, t, "Wi-Fi", OnOff(s.Wifi), s.Wifi == false ? "WifiOff" : "Wifi", Kit.Blue, s.Wifi == true, s.Wifi != null, Hit.WiFiToggle, 0, a, live); break;
            case 1: Toggle(c, t, "Bluetooth", OnOff(s.Bluetooth), "Bluetooth", Kit.Blue, s.Bluetooth == true, s.Bluetooth != null, Hit.BluetoothToggle, 0, a, live); break;
            case 2: Toggle(c, t, "Night light", OnOff(s.Night, "Settings"), "Moon", Kit.Orange, s.Night == true, s.Night != null, Hit.NightLightToggle, 0, a, live); break;
            // PCC's Focus is its focus timer (start / pause), as on the old island.
            case 3: Toggle(c, t, s.TimerLabel != "" && s.TimerRunning ? s.TimerLabel : "Focus", s.TimerRunning ? s.TimerTime : "Off", "Timer", Kit.Purple, s.TimerRunning, true, Hit.FocusToggle, 0, a, live); break;
            case 4: Toggle(c, t, "Mute", s.Muted ? "Muted" : "Sound on", s.Muted ? "VolumeX" : "Volume2", Kit.Red, s.Muted, true, Hit.MuteToggle, 0, a, live); break;
            case 5: Battery(c, t, s, a, live); break;
        }
    }

    void PccTile(SKCanvas c, SKRect t, int i, ControlsSnap s, float a, bool live)
    {
        switch (i)
        {
            case 0: Toggle(c, t, "Music look", s.MusicLook ? "On" : "Off", "Sparkles", Kit.Purple, s.MusicLook, true, Hit.PccTile, 0, a, live); break;
            case 1: Toggle(c, t, "Hide", s.Hide30 != "" ? s.Hide30 : "30 min", "EyeOff", Kit.Blue, false, true, Hit.PccTile, 1, a, live); break;
            case 2: Toggle(c, t, "Hide", s.Hide120 != "" ? s.Hide120 : "2 hours", "EyeOff", Kit.Blue, false, true, Hit.PccTile, 2, a, live); break;
            case 3: Toggle(c, t, "Shape", s.Notch ? "Notch" : "Pill", s.Notch ? "PanelTop" : "Minus", Kit.Blue, false, true, Hit.PccTile, 3, a, live); break;
            case 4: Toggle(c, t, "Lock", "This PC", "Lock", Kit.Blue, false, true, Hit.PccTile, 4, a, live); break;
            case 5: Toggle(c, t, "PCC", "Open it", "LayoutDashboard", Kit.Blue, false, true, Hit.PccTile, 5, a, live); break;
        }
    }

    void Toggle(SKCanvas c, SKRect R, string label, string sub, string icon, SKColor tint, bool on, bool enabled, Hit hit, int idx, float a, bool live)
    {
        float hover = live ? K.Hover(hit, R, idx) : 0;
        float press = live ? K.Press(hit, R, idx) : 0;
        float dim = enabled ? 1 : 0.35f;
        c.Save();
        float sc = 1 - 0.05f * press;
        c.Scale(sc, sc, R.MidX, R.MidY);
        var rr = new SKRoundRect(R, K.R(16));
        K.FillP.Color = Kit.Wh((int)(18 + 10 * hover), a * dim); c.DrawRoundRect(rr, K.FillP);
        if (on) { K.FillP.Color = Kit.A(tint, 48 * a * dim); c.DrawRoundRect(rr, K.FillP); }
        var p = new SKPoint(R.Left + 19, R.Top + 18);
        K.Circle(c, p.X, p.Y, 11.5f, on ? Kit.A(tint, 255 * a * dim) : Kit.Wh(26, a * dim));
        K.Icon(c, icon, p.X, p.Y, 13, Kit.A(on ? SKColors.White : Kit.Ink, 255 * a * dim));
        K.Text(c, K.Ellipsize(label, K.Caption, R.Width - 16), R.Left + 9, R.Bottom - 17, SKTextAlign.Left, K.Caption, Kit.T(240, a * dim));
        K.Text(c, K.Ellipsize(sub, K.Caption, R.Width - 16), R.Left + 9, R.Bottom - 6, SKTextAlign.Left, K.Caption, Kit.T(128, a * dim));
        c.Restore();
        if (live) K.AddHit(hit, R, idx);
    }

    void Battery(SKCanvas c, SKRect R, ControlsSnap s, float a, bool live)
    {
        K.Round(c, R, 16, Kit.Wh(18, a));
        var p = new SKPoint(R.Left + 19, R.Top + 18);
        if (!s.HasBattery)
        {
            K.Circle(c, p.X, p.Y, 11.5f, Kit.Wh(26, a));
            K.Icon(c, "Zap", p.X, p.Y, 13, Kit.T(224, a));
            K.Text(c, "Power", R.Left + 9, R.Bottom - 17, SKTextAlign.Left, K.Caption, Kit.T(240, a));
            K.Text(c, "Mains", R.Left + 9, R.Bottom - 6, SKTextAlign.Left, K.Caption, Kit.T(128, a));
        }
        else
        {
            bool chg = s.OnAc;
            var col = chg || s.Battery > 50 ? Kit.Green : s.Battery <= 20 ? Kit.Red : Kit.Yellow;
            K.Circle(c, p.X, p.Y, 11.5f, Kit.A(col, 51 * a));
            K.Icon(c, chg ? "BatteryCharging" : "Battery", p.X, p.Y, 14, Kit.A(col, 255 * a));
            K.Text(c, $"{s.Battery}%", R.Left + 9, R.Bottom - 17, SKTextAlign.Left, K.Mono, Kit.T(240, a));
            string sub = s.OnAc ? (s.Battery < 100 ? "Charging" : "Plugged in") : "On battery";
            K.Text(c, K.Ellipsize(sub, K.Caption, R.Width - 16), R.Left + 9, R.Bottom - 6, SKTextAlign.Left, K.Caption, Kit.T(128, a));
        }
        // PCC: the battery tile opens Windows' battery settings.
        if (live) K.AddHit(Hit.PccTile, R, 50);
    }

    void PowerRow(SKCanvas c, SKRect R, ControlsSnap s, float a)
    {
        if (string.IsNullOrEmpty(s.Power)) return;
        int sel = 1;
        for (int i = 0; i < 3; i++) if (Modes[i].Name == s.Power) sel = i;
        if (_chipPos < 0) _chipPos = sel;
        _chipPos = K.Smooth(_chipPos, sel, 14);
        K.Round(c, R, 13, Kit.Wh(16, a));
        float cw = R.Width / 3;
        K.Round(c, SKRect.Create(R.Left + _chipPos * cw + 3, R.Top + 3, cw - 6, R.Height - 6), 10, Kit.T(255, a));
        for (int i = 0; i < 3; i++)
        {
            var cell = SKRect.Create(R.Left + i * cw, R.Top, cw, R.Height);
            bool selected = MathF.Abs(i - _chipPos) < 0.5f;
            if (!selected) { var hb = cell; hb.Inflate(-3, -3); K.HoverBg(c, hb, 10, K.Hover(Hit.PowerModeChip, cell, i) * 0.6f, a); }
            K.Text(c, Modes[i].Label, cell.MidX, cell.MidY + 4, SKTextAlign.Center, K.Caption, selected ? Kit.A(Kit.Dark, 255 * a) : Kit.T(176, a));
            K.AddHit(Hit.PowerModeChip, cell, i);
        }
    }

    public override void Down(Hit hit, int index, SKPoint p)
    {
        if (hit == Hit.BrightnessSlider) { _dragB = Math.Clamp(1 - (p.Y - _bRect.Top) / _bRect.Height, 0, 1); Feed.WantBrightness(_dragB.Value); }
        if (hit == Hit.VolumeSlider) { _dragV = Math.Clamp(1 - (p.Y - _vRect.Top) / _vRect.Height, 0, 1); Feed.WantVolume(_dragV.Value); }
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        switch (hit)
        {
            case Hit.BrightnessSlider:
                _dragB = Math.Clamp(1 - (p.Y - _bRect.Top) / _bRect.Height, 0, 1); _heldB = K.Now; Feed.WantBrightness(_dragB.Value); return true;
            case Hit.VolumeSlider:
                _dragV = Math.Clamp(1 - (p.Y - _vRect.Top) / _vRect.Height, 0, 1); _heldV = K.Now; Feed.WantVolume(_dragV.Value); return true;
            case Hit.WiFiToggle: Feed.Run("wifi"); return true;
            case Hit.BluetoothToggle: Feed.Run("bluetooth"); return true;
            case Hit.NightLightToggle: Feed.Run("night"); return true;
            case Hit.FocusToggle: Feed.Run("focus"); return true;
            case Hit.MuteToggle: Feed.Run("mute"); return true;
            case Hit.PowerModeChip: Feed.Run("power", index); return true;
            case Hit.PccTile:
                switch (index)
                {
                    case 0: Feed.Run("look"); break;
                    case 1: Feed.Run("hide30"); break;
                    case 2: Feed.Run("hide120"); break;
                    case 3: Feed.Run("shape"); break;
                    case 4: Feed.Run("lock"); break;
                    case 5: Feed.Run("pcc"); break;
                    case 50: Feed.Run("battery"); break;
                    case 100: _pageTarget = 0; break;
                    case 101: _pageTarget = 1; break;
                }
                return true;
        }
        return false;
    }

    public override bool Wheel(float notches, bool horizontal)
    {
        if (K.Pointer is not { } p || !_grid.Contains(p) || notches == 0) return false;
        _pageTarget = notches > 0 ? 1 : 0;
        return true;
    }
}
