// NotchPixel's shared drawing helpers for the Web, Agents, Chat, Call and Phone tabs (docs/notchpixel-tabs-web.md
// section 1.8: chip, pill and text buttons, ghost fill, outline pill, the agent avatar and glyph), plus the closed
// island's live-activity pills (section 8) and the volume / brightness HUD (section 9) as static draw functions.
// The pills and HUD aren't wired to the island yet; whoever wires them calls these with the island rect.
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Pcc.App.Island2;

// ---------- agent data the avatar, rows and pill draw from ----------
enum AgentKind { Claude, Codex, Antigravity, Hermes, Custom }
enum AgentState { Listening, Working, Waiting, Done, Error, Unknown }

sealed record AgentInfo(string Id, AgentKind Kind, AgentState State, string Detail, DateTimeOffset Since, string Label, string Project);

static class NpUi
{
    // ---------- fixed colours (section 1.2) ----------
    public static readonly SKColor Green = new(52, 199, 89);         // done / live
    public static readonly SKColor CallGreen = new(48, 209, 88);
    public static readonly SKColor Amber = new(255, 179, 64);
    public static readonly SKColor Cyan = new(100, 210, 255);
    public static readonly SKColor Red = Kit.Red;
    public static readonly SKColor Orange = Kit.Orange;
    public static readonly SKColor WebFallback = new(142, 155, 174);
    public static readonly SKColor[] CustomPalette = { new(0x5A, 0xC8, 0xFA), new(0xFF, 0x9F, 0x0A), new(0x30, 0xD1, 0x58), new(0xFF, 0x37, 0x5F), new(0xFF, 0xD6, 0x0A), new(0x64, 0xD2, 0xFF) };

    /// <summary>c @ a: the colour with alpha a (truncated to a byte, like NotchPixel).</summary>
    public static SKColor At(SKColor c, float a) => c.WithAlpha((byte)Math.Clamp(a, 0, 255));
    /// <summary>InkTint(c, t): on the dark island, lerp toward white by t.</summary>
    public static SKColor InkTint(SKColor c, float t) => t > 0 ? Kit.Lerp(c, SKColors.White, t) : c;

    public static SKRect Content(SKRect panel) => new(panel.Left + 16, panel.Top + 28, panel.Right - 16, panel.Bottom - 12);

    static readonly SKPathEffect Dash33 = SKPathEffect.CreateDash(new float[] { 3, 3 }, 0);
    public static readonly SKPathEffect Dash44 = SKPathEffect.CreateDash(new float[] { 4, 4 }, 0);

    // ---------- buttons (section 1.8) ----------
    public static void GhostFill(Kit K, SKCanvas c, SKRect r, float radius, float hover, float alpha)
    {
        if (hover <= 0.003f) return;
        K.Round(c, r, radius, At(Kit.White, 46 * hover * alpha));
    }

    public static void OutlinePill(Kit K, SKCanvas c, SKRect r, float radius, float alpha)
    {
        K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = At(Kit.Ink, 46 * alpha);
        var o = r; o.Inflate(-0.5f, -0.5f);
        c.DrawRoundRect(o, K.R(radius), K.R(radius), K.StrokeP);
    }

    /// <summary>ChipButton: 24 tall, R(12); primary is ink (white on hover). Returns the right edge.</summary>
    public static float Chip(Kit K, SKCanvas c, float x, float cy, string label, string? icon, bool primary, Hit hit, float alpha, int idx = 0)
    {
        var r = SKRect.Create(x, cy - 12, K.Measure(K.Caption, label) + (icon == null ? 22 : 38), 24);
        float h = K.Hover(hit, r, idx), pr = K.Press(hit, r, idx);
        c.Save();
        float s = 1 - 0.07f * pr; c.Scale(s, s, r.MidX, r.MidY);
        K.Round(c, r, 12, primary ? At(h > 0.5f ? Kit.White : Kit.Ink, 255 * alpha) : At(Kit.White, (23 + 23 * h) * alpha));
        var ink = primary ? Kit.Dark : Kit.Ink;
        float tx = r.Left + 11;
        if (icon != null) { K.Icon(c, icon, r.Left + 18, cy, 13, At(ink, 255 * alpha)); tx = r.Left + 28; }
        K.Text(c, label, tx, cy + 4, SKTextAlign.Left, K.Caption, At(ink, 255 * alpha));
        c.Restore();
        K.AddHit(hit, r, idx);
        return r.Right;
    }

    /// <summary>PillButton: 28 tall, R(14), icon 14 at left + 17. fill null = soft white. Returns the right edge.</summary>
    public static float Pill(Kit K, SKCanvas c, float x, float cy, string icon, string label, SKColor? fill, Hit hit, float alpha)
    {
        var r = SKRect.Create(x, cy - 14, K.Measure(K.Caption, label) + 40, 28);
        float h = K.Hover(hit, r), pr = K.Press(hit, r);
        c.Save();
        float s = 1 - 0.07f * pr; c.Scale(s, s, r.MidX, r.MidY);
        K.Round(c, r, 14, fill is { } f ? At(f, 255 * alpha) : At(Kit.White, (23 + 23 * h) * alpha));
        var ink = fill == Kit.Ink ? Kit.Dark : Kit.Ink;
        K.Icon(c, icon, r.Left + 17, r.MidY, 14, At(ink, 255 * alpha));
        K.Text(c, label, r.Left + 30, r.MidY + 4, SKTextAlign.Left, K.Caption, At(ink, 255 * alpha));
        c.Restore();
        K.AddHit(hit, r);
        return r.Right;
    }

    /// <summary>TextButtonRight: a caption button right-aligned at `right`. Returns its left edge.</summary>
    public static float TextButtonRight(Kit K, SKCanvas c, float right, float cy, string label, Hit hit, float alpha, int idx = 0)
    {
        float w = K.Measure(K.Caption, label) + 16;
        var r = SKRect.Create(right - w, cy - 10, w, 20);
        float h = K.Hover(hit, r, idx);
        GhostFill(K, c, r, 8, h * 0.6f, alpha);
        K.Text(c, label, r.MidX, cy + 4, SKTextAlign.Center, K.Caption, At(Kit.Ink, (144 + 111 * h) * alpha));
        K.AddHit(hit, r, idx);
        return r.Left;
    }

    public static void CenteredCaption(Kit K, SKCanvas c, SKRect r, float alpha, string s) =>
        K.Text(c, K.Ellipsize(s, K.Caption, r.Width - 20), r.MidX, r.MidY + 4, SKTextAlign.Center, K.Caption, Kit.T(153, alpha));

    /// <summary>WrapA (section 1.5): greedy prefix wrap, backing up to a space past half the line; last line ellipsized.</summary>
    public static List<string> WrapA(Kit K, string s, SKFont f, float width, int maxLines)
    {
        var lines = new List<string>();
        string rest = (s ?? "").Trim();
        while (rest.Length > 0 && lines.Count < maxLines)
        {
            if (lines.Count == maxLines - 1 || K.Measure(f, rest) <= width) { lines.Add(K.Ellipsize(rest, f, width)); break; }
            int lo = 1, hi = rest.Length;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (K.Measure(f, rest[..mid]) <= width) lo = mid; else hi = mid - 1; }
            int cut = lo;
            int sp = rest.LastIndexOf(' ', Math.Max(0, cut - 1));
            if (sp > cut / 2) cut = sp;
            lines.Add(rest[..cut].TrimEnd());
            rest = rest[cut..].TrimStart();
        }
        return lines;
    }

    /// <summary>Ago (section 1.9): 42s, 7m, 1h 5m.</summary>
    public static string Ago(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalSeconds < 60) return $"{(int)t.TotalSeconds}s";
        if (t.TotalMinutes < 60) return $"{(int)t.TotalMinutes}m";
        return $"{(int)t.TotalHours}h {t.Minutes}m";
    }

    public static string Clock(TimeSpan t) => MediaSnap.Fmt(t);

    /// <summary>The device-pixel exact QR code on a white R(12) card (DrawQr, section 7).</summary>
    public static void Qr(Kit K, SKCanvas c, bool[][] m, SKRect r, float alpha)
    {
        K.Round(c, r, 12, At(SKColors.White, 255 * alpha));
        int n = m.Length;
        if (n == 0) return;
        float scale = MathF.Max(0.01f, c.TotalMatrix.ScaleX);
        float mod = MathF.Max(1, MathF.Floor((r.Width - 16) * scale / n)) / scale;
        float size = mod * n;
        float ox = MathF.Round((r.MidX - size / 2) * scale) / scale, oy = MathF.Round((r.MidY - size / 2) * scale) / scale;
        using var p = new SKPaint { IsAntialias = false, Color = At(SKColors.Black, 255 * alpha) };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < m[y].Length; x++)
                if (m[y][x]) c.DrawRect(SKRect.Create(ox + x * mod, oy + y * mod, mod, mod), p);
    }

    // ---------- agents (section 4) ----------
    public static string AgentName(AgentInfo s) => s.Label.Length > 0 ? s.Label : s.Kind switch
    {
        AgentKind.Claude => "Claude Code", AgentKind.Codex => "Codex", AgentKind.Antigravity => "Antigravity", AgentKind.Custom => "Custom agent", _ => "Hermes",
    };

    public static string StatusLine(AgentInfo s) => s.State switch
    {
        AgentState.Working => s.Detail.Length > 0 ? s.Detail : "Working",
        AgentState.Waiting => s.Detail.Length > 0 ? s.Detail : "Needs you",
        AgentState.Done => "Done",
        AgentState.Error => s.Detail.Length > 0 ? s.Detail : "Stopped with an error",
        AgentState.Unknown => "No word for a while",
        _ => "Ready",
    };

    public static SKColor KindColour(AgentKind k) => k switch
    {
        AgentKind.Claude => new SKColor(0xD9, 0x77, 0x57), AgentKind.Codex => new SKColor(0x10, 0xA3, 0x7F),
        AgentKind.Antigravity => new SKColor(0x42, 0x85, 0xF4), AgentKind.Custom => CustomPalette[0], _ => new SKColor(0xBF, 0x5A, 0xF2),
    };

    public static SKColor HashColour(string label)
    {
        int hash = 17;
        foreach (char ch in label.ToLowerInvariant()) hash = unchecked(hash * 31 + ch);
        return CustomPalette[(uint)hash % 6];
    }

    public static SKColor SessionColour(AgentInfo s) => s.Kind == AgentKind.Custom && s.Label.Length > 0 ? HashColour(s.Label) : KindColour(s.Kind);

    public static SKColor StateColour(AgentState st, float a) => st switch
    {
        AgentState.Working => At(Cyan, 255 * a), AgentState.Waiting => At(Amber, 255 * a), AgentState.Error => At(Red, 255 * a),
        AgentState.Done => At(Green, 255 * a), _ => At(Kit.Ink, 102 * a),
    };

    public enum ToolKind { Asking, Thinking, Editing, Reading, Command, Searching, Web, Subagent, Planning, Other }

    public static ToolKind ToolOf(AgentState st, string detail)
    {
        if (st == AgentState.Waiting) return ToolKind.Asking;
        if (detail.Length == 0 || detail == "Working") return ToolKind.Thinking;
        if (detail.StartsWith("Editing")) return ToolKind.Editing;
        if (detail.StartsWith("Reading")) return ToolKind.Reading;
        if (detail.StartsWith("Running")) return ToolKind.Command;
        if (detail.StartsWith("Searching")) return ToolKind.Searching;
        if (detail.StartsWith("Looking on the web")) return ToolKind.Web;
        if (detail.StartsWith("Handing work")) return ToolKind.Subagent;
        if (detail.StartsWith("Planning")) return ToolKind.Planning;
        return ToolKind.Other;
    }

    public static string ToolIcon(ToolKind k) => k switch
    {
        ToolKind.Editing => "SquarePen", ToolKind.Reading => "File", ToolKind.Command => "Terminal", ToolKind.Searching => "Search",
        ToolKind.Web => "Globe", ToolKind.Subagent => "Rocket", ToolKind.Planning => "Clipboard", ToolKind.Asking => "Bell",
        ToolKind.Thinking => "Cpu", _ => "Puzzle",
    };

    public static void AgentGlyph(Kit K, SKCanvas c, AgentKind kind, float cx, float cy, SKColor col, float alpha, float scale, string label)
    {
        var colour = At(col, col.Alpha * alpha);
        switch (kind)
        {
            case AgentKind.Claude:
                K.StrokeP.StrokeWidth = 2 * scale; K.StrokeP.Color = colour;
                for (int k = 0; k < 6; k++)
                {
                    float ang = (k * 60 + 15) * MathF.PI / 180, len = 7 * scale;
                    c.DrawLine(cx, cy, cx + MathF.Cos(ang) * len, cy + MathF.Sin(ang) * len, K.StrokeP);
                }
                break;
            case AgentKind.Codex: K.Icon(c, "Terminal", cx, cy, 15 * scale, colour); break;
            case AgentKind.Antigravity: K.Icon(c, "Rocket", cx, cy, 14 * scale, colour); break;
            case AgentKind.Custom:
                string g = label.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(label).ToUpperInvariant() : "?";
                c.Save(); c.Scale(scale, scale, cx, cy);
                K.Text(c, g, cx, cy + 5, SKTextAlign.Center, K.Body, colour);
                c.Restore();
                break;
            default: K.Icon(c, "Zap", cx, cy, 14 * scale, colour, fill: true); break;
        }
    }

    static readonly SKPath RingPath = new();
    static readonly SKPath SegPath = new();

    /// <summary>The agent avatar with its state ring (section 4, DrawAvatar).</summary>
    public static void Avatar(Kit K, SKCanvas c, SKRect r, AgentInfo s, bool finished, float alpha, bool badge, DateTimeOffset now, bool inPill = false)
    {
        var col = SessionColour(s);
        float rad = r.Width * 0.3f;
        K.Round(c, r, rad, At(col, 48 * alpha));
        AgentGlyph(K, c, s.Kind, r.MidX, r.MidY, col, alpha, r.Width / 26f, s.Label);
        var ringR = r; ringR.Inflate(2.5f, 2.5f);
        float rr = K.R(rad + 2.5f);
        var st = K.StrokeP;
        st.StrokeWidth = 1.6f;
        switch (s.State)
        {
            case AgentState.Working:
            {
                st.Color = At(col, 56 * alpha); c.DrawRoundRect(ringR, rr, rr, st);
                RingPath.Reset(); RingPath.AddRoundRect(SKRect.Create(0, 0, ringR.Width, ringR.Height), rr, rr);
                using var pm = new SKPathMeasure(RingPath, false);
                float L = pm.Length;
                float head = (inPill ? (float)(Math.Floor(K.Now) * 0.125 % 1) : (float)(K.Now * 0.6 % 1)) * L;
                c.Save(); c.Translate(ringR.Left, ringR.Top);
                Segment(c, pm, L, head - L * 0.34f, head, At(col, 112 * alpha), st);
                Segment(c, pm, L, head - L * 0.14f, head, At(Kit.Lerp(col, SKColors.White, 0.3f), 255 * alpha), st);
                c.Restore();
                if (!inPill) K.Animating = true;
                break;
            }
            case AgentState.Waiting:
            {
                bool fresh = (now - s.Since).TotalSeconds < 10;
                float k = fresh ? 0.5f + 0.5f * (0.5f + 0.5f * MathF.Sin((float)K.Now * 5)) : 1f;
                st.Color = At(Amber, 255 * k * alpha); c.DrawRoundRect(ringR, rr, rr, st);
                if (fresh) K.Animating = true;
                break;
            }
            case AgentState.Error: st.Color = At(Red, 224 * alpha); c.DrawRoundRect(ringR, rr, rr, st); break;
            case AgentState.Unknown:
                st.PathEffect = Dash33; st.Color = At(Kit.Ink, 80 * alpha); c.DrawRoundRect(ringR, rr, rr, st); st.PathEffect = null; break;
            default:
                if (finished) { st.Color = At(Green, 192 * alpha); c.DrawRoundRect(ringR, rr, rr, st); }
                break;
        }
        if (!badge) return;
        SKColor bc; char g;
        if (s.State == AgentState.Waiting) (bc, g) = (Amber, '!');
        else if (s.State == AgentState.Error) (bc, g) = (Red, '!');
        else if (finished) (bc, g) = (Green, '✓');
        else return;
        float bx = r.Right + 1, by = r.Bottom + 1;
        K.Circle(c, bx, by, 7.5f, At(Kit.Lerp(Kit.Fill, Kit.White, 0.06f), 255 * alpha));
        K.Circle(c, bx, by, 6f, At(bc, 255 * alpha));
        if (g == '✓') K.Icon(c, "Check", bx, by, 8.5f, At(Kit.Dark, 255 * alpha));
        else
        {
            st.StrokeWidth = 1.7f; st.Color = At(Kit.Dark, 255 * alpha);
            c.DrawLine(bx, by - 3, bx, by + 0.6f, st);
            c.DrawPoint(bx, by + 3, st);
        }
    }

    static void Segment(SKCanvas c, SKPathMeasure pm, float L, float start, float end, SKColor col, SKPaint st)
    {
        st.Color = col;
        if (start < 0)
        {
            SegPath.Reset(); pm.GetSegment(L + start, L, SegPath, true); c.DrawPath(SegPath, st);
            SegPath.Reset(); pm.GetSegment(0, end, SegPath, true); c.DrawPath(SegPath, st);
        }
        else { SegPath.Reset(); pm.GetSegment(start, end, SegPath, true); c.DrawPath(SegPath, st); }
    }

    // ================= Collapsed live-activity pills (section 8) =================

    /// <summary>Call pill (186 x 36): mic icon (click to mute), call clock, title, live/muted.</summary>
    public static void CallPill(Kit K, SKCanvas c, SKRect r, float a, bool muted, TimeSpan elapsed, string title)
    {
        float x0 = r.Left + 20, cy = r.MidY;
        K.Icon(c, muted ? "MicOff" : "Mic", x0, cy, 9 * 2.1f, At(muted ? Red : Green, 240 * a));
        K.AddHit(Hit.MicToggle, SKRect.Create(r.Left, r.Top, 40, r.Height));
        string dur = Clock(elapsed);
        K.Text(c, dur, x0 + 16, cy + 5, SKTextAlign.Left, K.Body, At(Kit.Ink, 255 * a));
        string st = muted ? "muted" : "live";
        K.Text(c, st, r.Right - 14, cy + 4, SKTextAlign.Right, K.Caption, At(muted ? Red : Green, 204 * a));
        if (title.Length > 0)
        {
            float from = x0 + 16 + K.Measure(K.Body, dur) + 10, to = r.Right - 14 - K.Measure(K.Caption, st) - 10;
            K.Text(c, K.Ellipsize(title, K.Caption, to - from), from, cy + 4, SKTextAlign.Left, K.Caption, Kit.T(153, a));
        }
    }

    public static string Speed(double bps) => bps >= 1 << 20 ? $"{bps / (1 << 20):0.0} MB/s" : bps >= 1024 ? $"{bps / 1024:0} KB/s" : $"{bps:0} B/s";
    public static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.0} MB" : b >= 1024 ? $"{b / 1024:0} KB" : $"{b} B";

    /// <summary>Download pill (290 x 36): first download's name (or "N files") and its speed.</summary>
    public static void DownloadPill(Kit K, SKCanvas c, SKRect r, float a, string name, double speed, int count)
    {
        float x0 = r.Left + 20, cy = r.MidY;
        K.Icon(c, "Download", x0, cy, 8 * 2.1f, At(Kit.Accent, 240 * a));
        string right = speed <= 0 ? "stalled" : Speed(speed);
        float rw = K.Measure(K.Caption, right);
        K.Text(c, right, r.Right - 14, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(153, a));
        string n = count <= 1 ? name : $"{count} files";
        float tx = x0 + 14;
        K.Text(c, K.Ellipsize(n, K.Body, r.Right - 22 - rw - tx), tx, cy + 5, SKTextAlign.Left, K.Body, At(Kit.Ink, 255 * a));
    }

    /// <summary>Export pill (290 x 36).</summary>
    public static void ExportPill(Kit K, SKCanvas c, SKRect r, float a, string name, long bytes, double speed, double seconds, int count)
    {
        float x0 = r.Left + 20, cy = r.MidY;
        K.Icon(c, "Video", x0, cy, 16.8f, At(Kit.Accent, 240 * a));
        string secs = Clock(TimeSpan.FromSeconds(Math.Max(0, seconds)));
        string right = speed > 0 ? Speed(speed) + "  " + secs : secs;
        float rw = K.Measure(K.Caption, right);
        K.Text(c, right, r.Right - 14, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(153, a));
        string n = count <= 1 ? name : $"{count} exports";
        string size = Size(bytes); float sw = K.Measure(K.Caption, size);
        float tx = x0 + 14;
        K.Text(c, K.Ellipsize(n, K.Body, r.Right - 22 - rw - sw - 8 - tx), tx, cy + 5, SKTextAlign.Left, K.Body, At(Kit.Ink, 255 * a));
        K.Text(c, size, r.Right - 22 - rw, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(153, a));
    }

    /// <summary>Recording pill (250 x 36): pulsing red dot, REC/LIVE, the clock, a label. `since` and `now` in seconds.</summary>
    public static void RecordingPill(Kit K, SKCanvas c, SKRect r, float a, bool live, double since, double now, string label)
    {
        float x0 = r.Left + 20, cy = r.MidY;
        float pulse = 0.7f + 0.3f * (float)Math.Abs(Math.Sin(now * Math.PI));
        K.Circle(c, x0, cy, 5, At(Red, 255 * a * pulse));
        string tag = live ? "LIVE" : "REC";
        K.Text(c, tag, x0 + 12, cy + 5, SKTextAlign.Left, K.Body, At(Kit.Ink, 255 * a));
        string t = Clock(TimeSpan.FromSeconds(Math.Max(0, now - since)));
        float tw = K.Measure(K.Body, tag);
        K.Text(c, t, x0 + 12 + tw + 8, cy + 5, SKTextAlign.Left, K.Body, At(Kit.Ink, 255 * a));
        if (label.Length > 0)
        {
            float from = x0 + 12 + tw + 8 + K.Measure(K.Body, t) + 10;
            K.Text(c, K.Ellipsize(label, K.Caption, r.Right - 14 - from), r.Right - 14, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(153, a));
        }
    }

    /// <summary>Agent pill (290 x 36): the session's avatar, name and status, dots for the other busy sessions, its age.</summary>
    public static void AgentPill(Kit K, SKCanvas c, SKRect r, float a, AgentInfo s, IReadOnlyList<AgentInfo> all, DateTimeOffset now)
    {
        float cy = r.MidY, x0 = r.Left + 20;
        Avatar(K, c, SKRect.Create(x0 - 8, cy - 8, 16, 16), s, false, a, false, now, inPill: true);
        float right = r.Right - 14;
        string ago = Ago(now - s.Since);
        K.Text(c, ago, right, cy + 4, SKTextAlign.Right, K.Mono, Kit.T(153, a));
        right -= K.Measure(K.Mono, ago) + 8;
        int others = 0;
        foreach (var o in all)
        {
            if (o.Id == s.Id || o.State is not (AgentState.Working or AgentState.Waiting or AgentState.Error)) continue;
            if (++others <= 4) { K.Circle(c, right - 3, cy, 3, StateColour(o.State, a)); right -= 9; }
        }
        if (others > 4)
        {
            string more = "+" + (others - 4);
            K.Text(c, more, right, cy + 4, SKTextAlign.Right, K.Mono, Kit.T(128, a));
            right -= K.Measure(K.Mono, more) + 4;
        }
        if (others > 0) right -= 4;
        float tx = x0 + 17;
        string name = s.Project.Length > 0 ? s.Project : AgentName(s);
        string n = K.Ellipsize(name, K.Caption, MathF.Min(110, right - tx));
        K.Text(c, n, tx, cy + 4, SKTextAlign.Left, K.Caption, At(Kit.Ink, 255 * a));
        tx += K.Measure(K.Caption, n) + 7;
        if (right - tx > 24)
            K.Text(c, K.Ellipsize(StatusLine(s), K.Caption, right - tx), tx, cy + 4, SKTextAlign.Left, K.Caption,
                s.State == AgentState.Waiting ? At(Amber, 255 * a) : Kit.T(166, a));
        K.AddHit(Hit.AgentPill, r);
    }

    /// <summary>Focus-timer pill (150 x 36): progress ring, mm:ss, focus / break / paused.</summary>
    public static void TimerPill(Kit K, SKCanvas c, SKRect r, float a, float progress, double remainingSecs, bool isBreak, bool paused)
    {
        float x = r.Left + 18;
        ProgressRing(K, c, x, r.MidY, 9, progress, a, isBreak);
        int s = (int)Math.Ceiling(Math.Max(0, remainingSecs));
        K.Text(c, $"{s / 60:00}:{s % 60:00}", x + 18, r.MidY + 5, SKTextAlign.Left, K.Mono, At(Kit.Ink, 255 * a));
        K.Text(c, paused ? "paused" : isBreak ? "break" : "focus", r.Right - 14, r.MidY + 4, SKTextAlign.Right, K.Caption, Kit.T(153, a));
    }

    public static void ProgressRing(Kit K, SKCanvas c, float cx, float cy, float rad, float p, float a, bool isBreak)
    {
        var st = K.StrokeP;
        st.StrokeWidth = 3; st.Color = At(Kit.White, 51 * a);
        c.DrawCircle(cx, cy, rad, st);
        if (p > 0.001f)
        {
            st.Color = At(isBreak ? CallGreen : Kit.Accent, 255 * a);
            using var path = new SKPath();
            path.AddArc(SKRect.Create(cx - rad, cy - rad, rad * 2, rad * 2), -90, 360 * Math.Clamp(p, 0, 1));
            c.DrawPath(path, st);
        }
    }

    /// <summary>Privacy dot on the idle pill: red for camera / screen capture, orange for the mic.</summary>
    public static void PrivacyDot(Kit K, SKCanvas c, SKRect r, float a, bool cameraOrScreen) =>
        K.Circle(c, r.Right - 12, r.MidY, 3.5f, At(cameraOrScreen ? Red : Orange, 240 * a));

    // ================= HUD (section 9) =================

    public static void VolumeHud(Kit K, SKCanvas c, SKRect r, float a, float level, bool muted)
    {
        float cy = r.MidY, x = r.Left + 16;
        float v = muted ? 0 : Math.Clamp(level, 0, 1);
        string icon = muted ? "VolumeX" : v > 0.66f ? "Volume2" : v > 0.01f ? "Volume1" : "VolumeX";
        K.Icon(c, icon, x + 9, cy, 22, At(Kit.Ink, 255 * a));
        HudBar(K, c, x + 34, r.Right - 16, cy, v, a);
    }

    public static void BrightnessHud(Kit K, SKCanvas c, SKRect r, float a, int percent)
    {
        K.Icon(c, "Sun", r.Left + 27, r.MidY, 22, At(Kit.Ink, 255 * a));
        HudBar(K, c, r.Left + 50, r.Right - 16, r.MidY, Math.Clamp(percent, 0, 100) / 100f, a);
    }

    /// <summary>A one-line pop-up (Caps Lock, mic, Bluetooth, Copied...): icon, text, optional right-hand side.</summary>
    public static void TextHud(Kit K, SKCanvas c, SKRect r, float a, string icon, string text, string side, SKColor tint)
    {
        float cy = r.MidY, x = r.Left + 16;
        K.Icon(c, icon, x + 9, cy, 20, At(tint, 255 * a));
        float right = r.Right - 16;
        if (side != "")
        {
            K.Text(c, side, right, cy + 4, SKTextAlign.Right, K.Caption, Kit.T(166, a));
            right -= K.Measure(K.Caption, side) + 10;
        }
        K.Text(c, K.Ellipsize(text, K.Caption, right - (x + 28)), x + 28, cy + 4, SKTextAlign.Left, K.Caption, At(Kit.Ink, 255 * a));
    }

    public static void HudBar(Kit K, SKCanvas c, float x0, float x1, float cy, float v, float a)
    {
        var track = new SKRect(x0, cy - 3, x1, cy + 3);
        K.FillP.Color = At(Kit.White, 51 * a); c.DrawRoundRect(track, 3, 3, K.FillP);
        if (v > 0)
        {
            K.FillP.Color = At(Kit.Accent, 255 * a);
            c.DrawRoundRect(new SKRect(x0, track.Top, x0 + track.Width * v, track.Bottom), 3, 3, K.FillP);
        }
    }
}
