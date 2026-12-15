// PCC's Today tab, drawn as NotchPixel's Widgets tab (docs/notchpixel-tabs-controls.md sections 4-5):
// a 2x2 grid of cards with the round Reminders bubble punched into the middle. The cards are the old
// Today page's, each in NotchPixel's matching design: Date (week strip), Focus timer, Weather (the
// colourful style; NotchPixel's time Progress card when no city is set) and Stats (sparklines + network).
// Below the grid, PCC's own rows stay (update, break nudge, class, who's focusing, countdowns,
// workspaces, quote) in the same card language, scrolling with the wheel.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class TodayTab : Tab
{
    public TodayTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Widgets;
    const float ExtrasH = 88;
    public override float Height => HasExtras(Feed.Today) ? 192 + ExtrasH : 192;

    static bool HasExtras(TodaySnap? t) => t != null && (t.Sections.Count > 0 || t.Quote != "");

    double _lastDraw = -10, _shownAt;
    bool _remOpen, _hadExtras;
    float _scroll, _scrollTarget, _contentH, _viewH = 80;
    readonly List<object> _acts = new();
    readonly float[][] _hist = { new float[40], new float[40], new float[40] };
    int _histCount;
    double _lastSample = -10;
    readonly SKPaint _glow = new() { IsAntialias = true }, _shade = new() { IsAntialias = true };

    static SKColor Fg(float a) => Kit.T(255, a);

    public override void Draw(SKCanvas c, SKRect r, float a)
    {
        Feed.Seen(ref Feed.TodaySeen);
        if (K.Now - _lastDraw > 0.5) _shownAt = K.Now;
        _lastDraw = K.Now;
        var t = Feed.Today;
        bool extras = HasExtras(t);
        if (extras != _hadExtras) { _hadExtras = extras; Feed.Resize?.Invoke(); }
        _acts.Clear();
        var inner = new SKRect(r.Left + 16, r.Top + 28, r.Right - 16, r.Bottom - 12);
        if (_remOpen) { Reminders(c, r, inner, a, t); return; }

        float x = r.Left + 16, y = r.Top + 28, w = r.Width - 32, cw = (w - 8) / 2;
        var cards = new[] { SKRect.Create(x, y, cw, 72), SKRect.Create(x + cw + 8, y, cw, 72), SKRect.Create(x, y + 80, cw, 72), SKRect.Create(x + cw + 8, y + 80, cw, 72) };
        var now = DateTimeOffset.Now;
        for (int i = 0; i < 4; i++)
        {
            var card = cards[i];
            bool clickable = i != 1 && !(i == 2 && t?.Weather == null);
            float hover = clickable ? K.Hover(Hit.WidgetSettings, card, i) : 0;
            K.Round(c, card, 16, Kit.Wh((int)(20 + 10 * hover), a));
            if (clickable) K.AddHit(Hit.WidgetSettings, card, i);
            switch (i)
            {
                case 0: DateCard(c, card, a, now); break;
                case 1: TimerCard(c, card, a, t); break;
                case 2: if (t?.Weather is { } wx) WeatherCard(c, card, a, wx); else ProgressCard(c, card, a, now); break;
                case 3: StatsCard(c, card, a); break;
            }
        }
        Bubble(c, x + w / 2, y + 72 + 4, a, t);
        if (HasExtras(t) && r.Height > 200) Extras(c, r, a, t!);
    }

    // ---------- Date (NotchPixel's Date card, no events: the week strip) ----------
    void DateCard(SKCanvas c, SKRect r, float a, DateTimeOffset now)
    {
        float x0 = r.Left + 12, x1 = r.Right - 12;
        string day = now.Day.ToString();
        K.Text(c, day, x0, r.Top + 31, SKTextAlign.Left, K.Big, Fg(a));
        float x2 = x0 + K.Measure(K.Big, day) + 6;
        K.Text(c, now.ToString("ddd").ToUpperInvariant(), x2, r.Top + 19, SKTextAlign.Left, K.Caption, Kit.A(Kit.Accent, 255 * a));
        K.Text(c, now.ToString("MMM").ToUpperInvariant(), x2, r.Top + 31, SKTextAlign.Left, K.Caption, Kit.T(153, a));
        K.Text(c, $"Week {ISOWeek.GetWeekOfYear(now.DateTime)}", x1, r.Top + 19, SKTextAlign.Right, K.Caption, Kit.T(115, a));
        var fdw = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var start = now.Date.AddDays(-(((int)now.DayOfWeek - (int)fdw + 7) % 7));
        float colW = (x1 - x0) / 7;
        for (int i = 0; i < 7; i++)
        {
            var d = start.AddDays(i);
            float cx = x0 + colW * (i + 0.5f);
            bool today = d == now.Date, weekend = d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            if (today)
            {
                var cell = SKRect.Create(cx - 10.5f, r.Top + 37, 21, 29);
                var rr = new SKRoundRect(cell, K.R(9));
                K.FillP.Color = Kit.A(Kit.Accent, 46 * a); c.DrawRoundRect(rr, K.FillP);
                float f = (float)Math.Clamp(now.TimeOfDay.TotalHours / 24, 0, 1);
                c.Save(); c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
                K.Rect(c, new SKRect(cell.Left, cell.Bottom - cell.Height * f, cell.Right, cell.Bottom), Kit.A(Kit.Accent, 76 * a));
                c.Restore();
            }
            string name = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(d.DayOfWeek);
            if (name.Length > 2) name = name[..2];
            K.Text(c, name, cx, r.Top + 48, SKTextAlign.Center, K.Caption, today ? Kit.A(Kit.Accent, 255 * a) : Kit.T(weekend ? 89 : 128, a));
            K.Text(c, d.Day.ToString(), cx, r.Top + 62, SKTextAlign.Center, today ? K.Body : K.Caption, today ? Fg(a) : Kit.T(weekend ? 112 : 176, a));
        }
    }

    // ---------- Focus timer (NotchPixel's Timer card; PCC's timer: start / pause and reset) ----------
    void TimerCard(SKCanvas c, SKRect r, float a, TodaySnap? t)
    {
        var tk = t?.Timer ?? new TimerSnap(false, false, 1500, 0, 1500, "Focus timer");
        long nowMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        double rem = tk.RemainingAt(nowMs);
        float cx = r.Left + 36, cy = r.MidY;
        var ringCol = tk.Break ? Kit.Green : Kit.Accent;
        K.StrokeP.StrokeWidth = 4; K.StrokeP.Color = Kit.Wh(26, a);
        c.DrawCircle(cx, cy, 24, K.StrokeP);
        float prog = tk.Active && tk.Total > 0 ? (float)Math.Clamp(1 - rem / tk.Total, 0, 1) : 0;
        var oval = SKRect.Create(cx - 24, cy - 24, 48, 48);
        if (prog > 0.001f)
        {
            if (tk.Running)
            {
                using var gp = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5, StrokeCap = SKStrokeCap.Round,
                    Color = Kit.A(ringCol, 153 * a), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 3.5f) };
                c.DrawArc(oval, -90, 360 * prog, false, gp);
            }
            K.StrokeP.Color = Kit.A(ringCol, 255 * a);
            c.DrawArc(oval, -90, 360 * prog, false, K.StrokeP);
        }
        if (tk.Running) K.Animating = true;
        int s = (int)Math.Ceiling(Math.Max(0, rem));
        K.Text(c, $"{s / 60:00}:{s % 60:00}", cx, cy + 4, SKTextAlign.Center, K.Mono, Fg(a));
        float tx = cx + 24 + 12;
        K.Text(c, K.Ellipsize(tk.Label != "" ? tk.Label : "Focus timer", K.Body, r.Right - 8 - tx), tx, r.Top + 21, SKTextAlign.Left, K.Body, Kit.T(230, a));
        string sub = tk.Running ? (tk.Break ? "Break" : "Running") : tk.Paused ? "Paused" : "Ready when you are";
        K.Text(c, K.Ellipsize(sub, K.Caption, r.Right - 8 - tx), tx, r.Top + 35, SKTextAlign.Left, K.Caption, Kit.T(153, a));

        float by = r.Bottom - 18;
        var play = SKRect.Create(tx, by - 11, 22, 22);
        var hitR = play; hitR.Inflate(4, 4);
        float hov = K.Hover(Hit.TimerToggle, hitR), prs = K.Press(Hit.TimerToggle, hitR);
        c.Save();
        float sc = 1 - 0.12f * prs; c.Scale(sc, sc, play.MidX, play.MidY);
        K.FillP.Color = hov > 0.5f ? Kit.Wh(255, a) : Fg(a); c.DrawOval(play, K.FillP);
        K.Icon(c, tk.Running ? "Pause" : "Play", play.MidX + (tk.Running ? 0 : 0.8f), play.MidY, 11, Kit.A(Kit.Dark, 255 * a), fill: true);
        c.Restore();
        K.AddHit(Hit.TimerToggle, hitR);
        SmallButton(c, SKRect.Create(play.Right + 6, by - 11, 22, 22), "RotateCcw", Hit.TimerReset, a);
    }

    void SmallButton(SKCanvas c, SKRect b, string icon, Hit hit, float a)
    {
        var hitR = b; hitR.Inflate(2, 4);
        float hov = K.Hover(hit, hitR), prs = K.Press(hit, hitR);
        K.HoverBg(c, b, 8, MathF.Max(0.35f, hov), a);
        c.Save(); float s = 1 - 0.15f * prs; c.Scale(s, s, b.MidX, b.MidY);
        K.Icon(c, icon, b.MidX, b.MidY, 13, Kit.T((int)(176 + 79 * hov), a));
        c.Restore();
        K.AddHit(hit, hitR);
    }

    // ---------- Weather (NotchPixel's colourful style) ----------
    enum Wx { Sun, Moon, PartlyCloudy, PartlyCloudyNight, Cloud, Fog, Rain, Snow, Storm }

    static Wx FromWmo(int code, bool day) => code switch
    {
        0 => day ? Wx.Sun : Wx.Moon,
        1 or 2 => day ? Wx.PartlyCloudy : Wx.PartlyCloudyNight,
        3 => Wx.Cloud,
        45 or 48 => Wx.Fog,
        >= 51 and <= 67 => Wx.Rain,
        >= 71 and <= 77 => Wx.Snow,
        >= 80 and <= 82 => Wx.Rain,
        85 or 86 => Wx.Snow,
        >= 95 => Wx.Storm,
        _ => Wx.Cloud,
    };
    static SKColor Tint(Wx i) => i switch
    {
        Wx.Sun => new(255, 159, 10), Wx.Moon or Wx.PartlyCloudyNight => new(94, 92, 230), Wx.PartlyCloudy => new(255, 179, 64),
        Wx.Rain => new(10, 132, 255), Wx.Snow => new(159, 231, 255), Wx.Storm => new(191, 90, 242), _ => new(142, 155, 174),
    };
    static string WxName(Wx i) => i switch
    {
        Wx.Sun => "Sunny", Wx.Moon => "Clear", Wx.PartlyCloudy or Wx.PartlyCloudyNight => "Partly cloudy", Wx.Fog => "Fog",
        Wx.Rain => "Rain", Wx.Snow => "Snow", Wx.Storm => "Storm", _ => "Cloudy",
    };

    void WeatherCard(SKCanvas c, SKRect r, float a, WeatherSnap w)
    {
        var icon = FromWmo(w.Code, w.Day);
        var tint = Tint(icon);
        c.Save();
        c.ClipRoundRect(new SKRoundRect(r, K.R(16)), SKClipOperation.Intersect, true);
        _shade.Color = SKColors.White;
        _shade.Shader = SKShader.CreateRadialGradient(new SKPoint(r.Left + 18, r.Top + 14), r.Width * 0.85f,
            new[] { Kit.A(tint, 140 * a), Kit.A(tint, 38 * a), Kit.A(tint, 0) }, new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp);
        c.DrawRect(r, _shade);
        _shade.Shader = SKShader.CreateRadialGradient(new SKPoint(r.Right, r.Bottom), r.Width * 0.7f,
            new[] { Kit.A(Kit.Blue, 30 * a), Kit.A(Kit.Blue, 0) }, null, SKShaderTileMode.Clamp);
        c.DrawRect(r, _shade);
        _shade.Shader = null;
        c.Restore();
        bool animate = K.Now - _shownAt < 12.0;
        Glyph(c, icon, r.Left + 26, r.Top + 24, a, !animate);
        if (animate) K.Animating = true;
        K.Text(c, $"{Math.Round(w.Temp)}°", r.Left + 50, r.Top + 32, SKTextAlign.Left, K.Big, Fg(a));
        string what = w.Text != "" ? char.ToUpper(w.Text[0]) + w.Text[1..] : WxName(icon);
        string cond = w.City != "" ? what + " · " + w.City : what;
        K.Text(c, K.Ellipsize(cond, K.Caption, r.Width - 24), r.Left + 12, r.Bottom - 10, SKTextAlign.Left, K.Caption, Kit.T(208, a));
    }

    void Glyph(SKCanvas c, Wx icon, float cx, float cy, float a, bool still)
    {
        float t = still ? 0 : (float)K.Now;
        bool sunny = icon is Wx.Sun or Wx.PartlyCloudy;
        bool withSun = sunny || icon == Wx.PartlyCloudyNight;
        if (icon == Wx.PartlyCloudyNight) K.Icon(c, "Moon", cx + 5, cy - 5, 14, Kit.T(240, a), fill: true);
        if (sunny)
        {
            var (sx, sy, sr) = icon == Wx.Sun ? (cx, cy, 7f) : (cx + 5, cy - 5, 5f);
            var disc = new SKColor(255, 204, 77);
            _glow.Color = Kit.A(new SKColor(255, 159, 10), 160 * a);
            _glow.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4);
            c.DrawCircle(sx, sy, sr + 1, _glow);
            _glow.MaskFilter = null;
            K.Circle(c, sx, sy, sr, Kit.A(disc, 255 * a));
            K.StrokeP.StrokeWidth = 2; K.StrokeP.Color = Kit.A(disc, 255 * a);
            for (int k = 0; k < 8; k++)
            {
                float ang = k * MathF.PI / 4 + t * 0.35f;
                c.DrawLine(sx + MathF.Cos(ang) * (sr + 3), sy + MathF.Sin(ang) * (sr + 3), sx + MathF.Cos(ang) * (sr + 6.5f), sy + MathF.Sin(ang) * (sr + 6.5f), K.StrokeP);
            }
            if (icon == Wx.Sun) return;
        }
        if (icon == Wx.Moon)
        {
            K.Icon(c, "Moon", cx, cy, 22, Kit.T(240, a), fill: true);
            for (int k = 0; k < 3; k++)
            {
                float tw = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Sin(t * 1.7f + k * 2.1f));
                K.Circle(c, cx + 12 - k * 6, cy - 11 + k * 4, 1.1f, Kit.T((int)(255 * tw), a));
            }
            return;
        }
        float bob = MathF.Sin(t * 0.6f) * 1.5f;
        bool wet = icon is Wx.Rain or Wx.Storm;
        byte g = (byte)(wet ? 200 : 238);
        K.Icon(c, icon == Wx.Fog ? "CloudFog" : "Cloud", cx + bob, cy + (withSun ? 2 : 0), 24, Kit.A(new SKColor(g, g, (byte)Math.Min(255, g + 8)), 255 * a), fill: icon != Wx.Fog);
        switch (icon)
        {
            case Wx.Rain:
                K.StrokeP.StrokeWidth = 1.6f; K.StrokeP.Color = Kit.A(new SKColor(108, 196, 255), 255 * a);
                for (int k = 0; k < 3; k++)
                {
                    float ph = (t * 22 + k * 5) % 10, xx = cx - 5 + k * 5 + bob;
                    c.DrawLine(xx, cy + 8 + ph, xx - 1, cy + 11 + ph, K.StrokeP);
                }
                break;
            case Wx.Snow:
                for (int k = 0; k < 4; k++)
                {
                    float ph = (t * 7 + k * 3) % 10;
                    K.Circle(c, cx - 6 + k * 4 + MathF.Sin(t * 2 + k) * 1.2f, cy + 9 + ph, 1.2f, Fg(a));
                }
                break;
            case Wx.Storm:
                bool flash = t % 3.2f < 0.18f;
                K.Icon(c, "Zap", cx + 1, cy + 12, 11, Kit.A(new SKColor(255, 204, 77), (flash ? 255 : 144) * a), fill: true);
                break;
        }
    }

    // ---------- Progress (NotchPixel's; stands in for PCC's "how much of the day is left" card) ----------
    void ProgressCard(SKCanvas c, SKRect r, float a, DateTimeOffset now)
    {
        float x0 = r.Left + 12, x1 = r.Right - 12;
        var dt = now.DateTime;
        double day = dt.TimeOfDay.TotalDays;
        var first = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        double week = ((((int)dt.DayOfWeek - (int)first + 7) % 7) + day) / 7;
        double month = (dt.Day - 1 + day) / DateTime.DaysInMonth(dt.Year, dt.Month);
        double year = (dt.DayOfYear - 1 + day) / (DateTime.IsLeapYear(dt.Year) ? 366 : 365);
        var rows = new (string L, double V)[] { ("Day", day), ("Week", week), ("Month", month), (dt.Year.ToString(), year) };
        float labelW = rows.Max(l => K.Measure(K.Caption, l.L)) + 8, pctW = K.Measure(K.Caption, "100%") + 6;
        float rowH = (r.Height - 16) / 4;
        for (int i = 0; i < 4; i++)
        {
            float cy = r.Top + 8 + rowH * (i + 0.5f);
            K.Text(c, rows[i].L, x0, cy + 4, SKTextAlign.Left, K.Caption, Kit.T(176, a));
            K.Text(c, $"{rows[i].V * 100:0}%", x1, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(230, a));
            var track = new SKRect(x0 + labelW, cy - 2, x1 - pctW, cy + 2);
            K.FillP.Color = Kit.Wh(31, a); c.DrawRoundRect(track, 2, 2, K.FillP);
            K.FillP.Color = Kit.T(208, a);
            c.DrawRoundRect(new SKRect(track.Left, track.Top, track.Left + track.Width * (float)Math.Clamp(rows[i].V, 0, 1), track.Bottom), 2, 2, K.FillP);
        }
    }

    // ---------- Stats (NotchPixel's; PCC's CPU, RAM and battery) ----------
    void StatsCard(SKCanvas c, SKRect r, float a)
    {
        var st = Feed.Stats ?? new StatsSnap(0, 0, null, false, 0, 0);
        float?[] vals = { st.Cpu, st.Memory, st.Battery };
        Push(vals);
        var cols = new[] { Kit.Accent, Kit.Orange, Kit.Green };
        var names = new[] { "CPU", "RAM", "BAT" };
        float x0 = r.Left + 12, sL = x0 + 30, sR = r.Right - 46;
        float rowH = MathF.Min(15, (r.Height - 12) / 4);
        float y0 = r.Top + (r.Height - rowH * 4) / 2 + rowH * 0.6f;
        int row = 0;
        for (int i = 0; i < 3; i++)
        {
            if (i == 2 && st.Battery == null) continue;
            float y = y0 + row++ * rowH;
            K.Text(c, names[i], x0, y + 3.5f, SKTextAlign.Left, K.Caption, Kit.T(153, a));
            float v = vals[i] ?? 0;
            // battery: low is the worry; CPU / RAM: high is
            bool hot = i == 2 ? v <= 20 && !st.Charging : v > 90;
            var col = hot ? Kit.Red : cols[i];
            Sparkline(c, _hist[i], new SKRect(sL, y - 6, sR, y + 5), col, a);
            K.Text(c, $"{v:0}%", r.Right - 12, y + 3.5f, SKTextAlign.Right, K.Mono, Kit.A(hot ? Kit.Red : Kit.Ink, 230 * a));
        }
        NetLine(c, st, x0, r.Right - 12, y0 + 3 * rowH + 4, Kit.T(153, a));
    }

    void Push(float?[] v)
    {
        if (K.Now - _lastSample < 1.0) return;
        _lastSample = K.Now;
        if (_histCount == 0) { for (int i = 0; i < 3; i++) Array.Fill(_hist[i], v[i] ?? 0); _histCount = 40; return; }
        for (int i = 0; i < 3; i++) { Array.Copy(_hist[i], 1, _hist[i], 0, 39); _hist[i][39] = v[i] ?? 0; }
    }

    void Sparkline(SKCanvas c, float[] h, SKRect b, SKColor col, float a)
    {
        int n = Math.Max(2, _histCount), first = 40 - n;
        float dx = b.Width / 39;
        using var line = new SKPath();
        for (int k = first; k < 40; k++)
        {
            var p = new SKPoint(b.Left + k * dx, b.Bottom - Math.Clamp(h[k], 0, 100) / 100 * b.Height);
            if (k == first) line.MoveTo(p); else line.LineTo(p);
        }
        using var area = new SKPath(line);
        area.LineTo(b.Right, b.Bottom); area.LineTo(b.Left + first * dx, b.Bottom); area.Close();
        _shade.Color = SKColors.White;
        _shade.Shader = SKShader.CreateLinearGradient(new SKPoint(0, b.Top), new SKPoint(0, b.Bottom), new[] { Kit.A(col, 96 * a), Kit.A(col, 0) }, null, SKShaderTileMode.Clamp);
        c.DrawPath(area, _shade);
        _shade.Shader = null;
        K.StrokeP.StrokeWidth = 1.4f; K.StrokeP.Color = Kit.A(col, 255 * a);
        c.DrawPath(line, K.StrokeP);
        K.Circle(c, b.Right, b.Bottom - Math.Clamp(h[39], 0, 100) / 100 * b.Height, 1.8f, Kit.A(col, 255 * a));
    }

    static string Rate(double v) => v >= 1048576 ? $"{v / 1048576:0.0} MB/s" : v >= 1024 ? $"{v / 1024:0} KB/s" : $"{v:0} B/s";

    void NetLine(SKCanvas c, StatsSnap st, float left, float right, float y, SKColor col)
    {
        string d = "↓ " + Rate(st.Down), u = "↑ " + Rate(st.Up);
        float avail = right - left, need = K.Measure(K.Mono, d) + 10 + K.Measure(K.Mono, u);
        float k = need > avail && need > 0 ? avail / need : 1;
        c.Save(); c.Translate(left, y); c.Scale(k);
        K.Text(c, d, 0, 0, SKTextAlign.Left, K.Mono, col);
        K.Text(c, u, avail / k, 0, SKTextAlign.Right, K.Mono, col);
        c.Restore();
    }

    // ---------- Reminders bubble and list (PCC's reminders) ----------
    static string Countdown(TimeSpan ts) => ts.TotalSeconds < 60 ? "now" : ts.TotalSeconds <= 3600 ? $"{Math.Ceiling(ts.TotalMinutes)}m"
        : ts.TotalSeconds <= 86400 ? $"{Math.Ceiling(ts.TotalHours)}h" : $"{Math.Ceiling(ts.TotalDays)}d";

    void Bubble(SKCanvas c, float cx, float cy, float a, TodaySnap? t)
    {
        var items = t?.Reminders ?? [];
        K.Circle(c, cx, cy, 21, Kit.A(Kit.Fill, 255 * a));
        K.Circle(c, cx, cy, 19.5f, Kit.Wh(31, a));
        K.StrokeP.StrokeWidth = 1.2f; K.StrokeP.Color = items.Count > 0 ? Kit.A(Kit.Accent, 204 * a) : Kit.T(51, a);
        c.DrawCircle(cx, cy, 19.5f, K.StrokeP);
        if (items.Count == 0) K.Icon(c, "Bell", cx, cy, 15, Kit.T(204, a));
        else
        {
            K.Text(c, Countdown(items[0].At - DateTime.Now), cx, cy + 4, SKTextAlign.Center, K.Caption, Fg(a));
            if (items.Count > 1) K.Text(c, $"+{items.Count - 1}", cx, cy + 15, SKTextAlign.Center, K.Body, Kit.T(204, a));
        }
        K.AddHit(Hit.RemindersOpen, SKRect.Create(cx - 21, cy - 21, 42, 42));
    }

    void Reminders(SKCanvas c, SKRect r, SKRect inner, float a, TodaySnap? t)
    {
        var items = t?.Reminders ?? [];
        K.Text(c, items.Count == 1 ? "Reminder" : "Reminders", inner.Left, inner.Top + 12, SKTextAlign.Left, K.Title, Fg(a));
        float cw = K.Measure(K.Caption, "Close");
        K.Text(c, "Close", inner.Right, inner.Top + 12, SKTextAlign.Right, K.Caption, Kit.T(153, a));
        K.AddHit(Hit.RemindersClose, SKRect.Create(inner.Right - cw - 10, inner.Top, cw + 20, 20));
        float y0 = inner.Top + 22;
        int maxRows = (int)((r.Bottom - 12 - y0) / 24);
        if (items.Count == 0)
        {
            K.Text(c, "Nothing to remember yet.", inner.MidX, y0 + 22, SKTextAlign.Center, K.Body, Kit.T(153, a));
            K.Text(c, "Set one from the Remind box in PCC's island.", inner.MidX, y0 + 40, SKTextAlign.Center, K.Body, Kit.T(153, a));
            return;
        }
        for (int i = 0; i < items.Count && i < maxRows; i++)
        {
            var it = items[i];
            var row = SKRect.Create(inner.Left, y0 + i * 24, inner.Width, 21);
            K.Round(c, row, 8, Kit.Wh(20, a));
            var left = it.At - DateTime.Now;
            string when = left < TimeSpan.FromHours(1) ? Countdown(left) : it.When;
            float ww = K.Measure(K.Caption, when);
            K.Text(c, when, row.Left + 10, row.MidY + 4, SKTextAlign.Left, K.Caption, left < TimeSpan.FromMinutes(15) ? Kit.A(Kit.Accent, 255 * a) : Fg(a));
            float tx = row.Left + ww + 18;
            K.Text(c, K.Ellipsize(it.Text, K.Caption, row.Right - 34 - tx), tx, row.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(230, a));
            // PCC: cancel the reminder (the old island's Cancel button)
            var xr = SKRect.Create(row.Right - 30, row.Top, 30, row.Height);
            float hov = K.Hover(Hit.ReminderDismiss, xr, i);
            K.Icon(c, "X", row.Right - 15, row.MidY, 12, Kit.T((int)(150 + 90 * hov), a));
            K.AddHit(Hit.ReminderDismiss, xr, i);
        }
    }

    // ---------- PCC's own rows under the grid ----------
    void Extras(SKCanvas c, SKRect r, float a, TodaySnap t)
    {
        var view = new SKRect(r.Left + 16, r.Top + 188, r.Right - 16, r.Bottom - 12);
        _viewH = view.Height;
        _scrollTarget = Math.Clamp(_scrollTarget, 0, MathF.Max(0, _contentH - view.Height));
        _scroll = K.Smooth(_scroll, _scrollTarget, 18);
        c.Save();
        c.ClipRect(new SKRect(r.Left, view.Top - 2, r.Right, view.Bottom + 2), SKClipOperation.Intersect, true);
        float y = view.Top - _scroll;
        foreach (var sec in t.Sections)
        {
            if (sec.Label != "")
            {
                K.Text(c, K.Ellipsize(sec.Label, K.Caption, view.Width - 8), view.Left + 4, y + 11, SKTextAlign.Left, K.Caption, Kit.T(128, a));
                y += 17;
            }
            if (sec.Chips)
            {
                float x = view.Left;
                foreach (var row in sec.Rows)
                {
                    float w = MathF.Min(view.Width, K.Measure(K.Caption, row.Title) + 24);
                    if (x + w > view.Right && x > view.Left) { x = view.Left; y += 30; }
                    var chip = SKRect.Create(x, y, w, 24);
                    int idx = Add(row.Click);
                    var vis = Visible(chip, view);
                    float hov = vis ? K.Hover(Hit.TodayItem, chip, idx) : 0;
                    K.Round(c, chip, 12, Kit.Wh((int)(31 + 20 * hov), a));
                    K.Text(c, K.Ellipsize(row.Title, K.Caption, w - 16), chip.MidX, chip.MidY + 4, SKTextAlign.Center, K.Caption, Kit.T(240, a));
                    if (vis) K.AddHit(Hit.TodayItem, Clip(chip, view), idx);
                    x += w + 6;
                }
                y += 30;
                continue;
            }
            foreach (var row in sec.Rows)
            {
                var rr = SKRect.Create(view.Left, y, view.Width, 36);
                bool vis = Visible(rr, view);
                int idx = row.Click != null ? Add(row.Click) : -1;
                float hov = idx >= 0 && vis ? K.Hover(Hit.TodayItem, rr, idx) : 0;
                K.Round(c, rr, 14, Kit.Wh((int)(20 + 10 * hov), a));
                if (row.Accent)
                {
                    var b = rr; b.Inflate(-0.5f, -0.5f);
                    K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = Kit.A(Kit.Accent, 102 * a);
                    c.DrawRoundRect(b, K.R(14), K.R(14), K.StrokeP);
                }
                if (idx >= 0 && vis) K.AddHit(Hit.TodayItem, Clip(rr, view), idx);
                float right = rr.Right - 12;
                if (row.Button != null)
                {
                    float bw = K.Measure(K.Caption, row.Button) + 24;
                    var btn = SKRect.Create(rr.Right - 7 - bw, rr.MidY - 11, bw, 22);
                    int bi = Add(row.ButtonAct);
                    float bh = vis ? K.Hover(Hit.TodayItem, btn, bi) : 0, bp = vis ? K.Press(Hit.TodayItem, btn, bi) : 0;
                    c.Save(); float s = 1 - 0.05f * bp; c.Scale(s, s, btn.MidX, btn.MidY);
                    K.Round(c, btn, 11, Kit.A(Kit.Lerp(Kit.Ink, Kit.White, bh), 255 * a));
                    K.Text(c, row.Button, btn.MidX, btn.MidY + 4, SKTextAlign.Center, K.Caption, Kit.A(Kit.Dark, 255 * a));
                    c.Restore();
                    if (vis) K.AddHit(Hit.TodayItem, Clip(btn, view), bi);
                    right = btn.Left - 8;
                }
                float tx = rr.Left + 12;
                if (row.Sub == "")
                    K.Text(c, K.Ellipsize(row.Title, K.Caption, right - tx), tx, rr.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(240, a));
                else
                {
                    K.Text(c, K.Ellipsize(row.Title, K.Caption, right - tx), tx, rr.Top + 15, SKTextAlign.Left, K.Caption, Kit.T(240, a));
                    K.Text(c, K.Ellipsize(row.Sub, K.Caption, right - tx), tx, rr.Top + 29, SKTextAlign.Left, K.Caption, Kit.T(128, a));
                }
                y += 42;
            }
        }
        if (t.Quote != "")
        {
            y += 4;
            foreach (var line in K.Wrap("“" + t.Quote + "”", K.Body, view.Width - 8, 3))
            {
                K.Text(c, line, view.Left + 4, y + 13, SKTextAlign.Left, K.Body, Kit.T(220, a));
                y += 18;
            }
            if (t.QuoteAuthor != "") { K.Text(c, K.Ellipsize("— " + t.QuoteAuthor, K.Caption, view.Width - 8), view.Left + 4, y + 12, SKTextAlign.Left, K.Caption, Kit.T(128, a)); y += 18; }
        }
        _contentH = y + _scroll - view.Top;
        c.Restore();
        // NotchPixel's 2 px scrollbar, 7 px from the island's edge
        float max = _contentH - view.Height;
        if (max > 0.5f)
        {
            float th = MathF.Max(18, view.Height * view.Height / (view.Height + max));
            float ty = view.Top + (view.Height - th) * Math.Clamp(_scroll / max, 0, 1);
            K.Round(c, SKRect.Create(r.Right - 7, ty, 2, th), 1, Kit.T(64, a));
        }
    }

    int Add(object? act) { _acts.Add(act!); return _acts.Count - 1; }
    static bool Visible(SKRect r, SKRect view) => r.Bottom > view.Top && r.Top < view.Bottom;
    static SKRect Clip(SKRect r, SKRect view) => new(r.Left, MathF.Max(r.Top, view.Top), r.Right, MathF.Min(r.Bottom, view.Bottom));

    // ---------- input ----------
    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        switch (hit)
        {
            case Hit.WidgetSettings:
                // PCC's cards open their page in PCC, as on the old Today page.
                object? act = index switch
                {
                    0 => new { type = "open", page = "timetable" },
                    2 => new { type = "open", page = "life" },
                    3 => new { type = "open", page = "launch" },
                    _ => null,
                };
                if (act != null) Feed.Send(act);
                return true;
            case Hit.TimerToggle: Feed.Send(new { type = "pomo-toggle" }); return true;
            case Hit.TimerReset: Feed.Send(new { type = "pomo-reset" }); return true;
            case Hit.RemindersOpen: _remOpen = true; return true;
            case Hit.RemindersClose: _remOpen = false; return true;
            case Hit.ReminderDismiss: Feed.Run("reminder-cancel", index); return true;
            case Hit.TodayItem:
                if (index >= 0 && index < _acts.Count && _acts[index] is { } o) Feed.Send(o);
                return true;
        }
        return false;
    }

    public override bool Wheel(float notches, bool horizontal)
    {
        if (horizontal || _remOpen || !HasExtras(Feed.Today)) return false;
        float max = MathF.Max(0, _contentH - _viewH);
        if (max <= 0.5f) return false;
        if ((notches < 0 && _scrollTarget <= 0) || (notches > 0 && _scrollTarget >= max - 0.5f)) return false;
        _scrollTarget = Math.Clamp(_scrollTarget + notches * 36, 0, max);
        return true;
    }
}
