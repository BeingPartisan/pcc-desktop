// The Agents tab: summary chips, Clear, rows with
// the session's avatar and its animated state ring, age, project and status, a shimmer under working rows, one row
// per wheel notch, the empty state with the four agent glyphs, and the detail view a row opens.
// From PCC's Agents page: Claude Code and Codex sessions from PCC's hooks, and the Connect / Disconnect buttons
// for Claude Code and Codex (PCC adds its hooks only when you press them). PCC doesn't keep transcripts, a
// summary, todo steps or a way to reply to or stop a session, so the detail view shows what it knows and no actions.
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class AgentsTab : Tab
{
    public AgentsTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Agents;
    public override float Height => 220;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "agents") >= 0;

    int _scroll, _fit = 3;
    float _wheel;
    string? _open;                       // the session shown in the detail view
    IReadOnlyList<AgentInfo> _list = [];
    readonly SKPaint _shine = new() { IsAntialias = true };

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var A = Feed.AgentsState;
        var content = IslandUi.Content(panel);
        var now = DateTimeOffset.Now;
        var list = _list = A?.Sessions ?? [];
        if (_open != null)
        {
            var s = list.FirstOrDefault(x => x.Id == _open);
            if (s != null) { Detail(c, panel, content, s, now, alpha); return; }
            _open = null;
        }
        if (list.Count == 0) { Empty(c, panel, content, A, alpha); return; }

        float headY = content.Top + 8;
        float chipsRight = SummaryChips(c, content.Left, headY, list, alpha);
        float right = content.Right;
        if (list.Any(s => s.State is AgentState.Listening or AgentState.Done or AgentState.Error))
            right = IslandUi.TextButtonRight(K, c, content.Right, headY, "Clear", Hit.AgentsClear, alpha);
        // PCC: a quick way to connect a tool that isn't hooked up yet (disconnecting is on the empty page).
        if (A != null && !A.ClaudeOn) right = IslandUi.TextButtonRight(K, c, right - 4, headY, "Connect Claude Code", Hit.AgentConnect, alpha, 0);
        else if (A != null && A.CodexInstalled && !A.CodexOn) right = IslandUi.TextButtonRight(K, c, right - 4, headY, "Connect Codex", Hit.AgentConnect, alpha, 1);

        float rowsTop = content.Top + 22;
        int fit = _fit = Math.Max(1, (int)((content.Bottom - rowsTop + 5) / 47));
        int first = _scroll = Math.Clamp(_scroll, 0, Math.Max(0, list.Count - fit));
        int shown = Math.Min(fit, list.Count - first);
        string range = $"{first + 1}–{first + shown} of {list.Count}";
        if (list.Count > fit && chipsRight + 8 + K.Measure(K.Caption, range) < right - 6)
            K.Text(c, range, chipsRight + 8, headY + 4, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
        for (int i = 0; i < shown; i++)
        {
            var s = list[first + i];
            bool finished = s.State == AgentState.Done;
            Row(c, SKRect.Create(content.Left, rowsTop + i * 47, content.Width, 42), s, finished, first + i, alpha, now);
        }
    }

    float SummaryChips(SKCanvas c, float x, float cy, IReadOnlyList<AgentInfo> list, float alpha)
    {
        int working = list.Count(s => s.State == AgentState.Working), waiting = list.Count(s => s.State == AgentState.Waiting);
        int done = list.Count(s => s.State == AgentState.Done), errors = list.Count(s => s.State == AgentState.Error);
        var chips = new List<(string, SKColor)>();
        if (waiting > 0) chips.Add(($"{waiting} needs you", IslandUi.Amber));
        if (errors > 0) chips.Add((errors == 1 ? "1 error" : $"{errors} errors", IslandUi.Red));
        if (working > 0) chips.Add(($"{working} working", IslandUi.Cyan));
        if (done > 0) chips.Add(($"{done} done", IslandUi.Green));
        if (chips.Count == 0)
        {
            string t = list.Count == 1 ? "1 session, all quiet" : $"{list.Count} sessions, all quiet";
            K.Text(c, t, x + 2, cy + 4, SKTextAlign.Left, K.Caption, Kit.T(153, alpha));
            return x + 2 + K.Measure(K.Caption, t);
        }
        float cx = x;
        foreach (var (label, col) in chips)
        {
            var r = SKRect.Create(cx, cy - 9, K.Measure(K.Caption, label) + 24, 18);
            K.Round(c, r, 9, IslandUi.At(col, 36 * alpha));
            K.Circle(c, r.Left + 9, cy, 3, IslandUi.At(col, 255 * alpha));
            K.Text(c, label, r.Left + 16, cy + 4, SKTextAlign.Left, K.Caption, IslandUi.At(IslandUi.InkTint(col, 0.35f), 255 * alpha));
            cx = r.Right + 5;
        }
        return cx - 5;
    }

    void Empty(SKCanvas c, SKRect panel, SKRect content, AgentsSnap? A, float alpha)
    {
        float y = content.MidY - 30;
        AgentKind[] kinds = { AgentKind.Claude, AgentKind.Codex, AgentKind.Antigravity, AgentKind.Hermes };
        for (int i = 0; i < 4; i++)
        {
            var r = SKRect.Create(content.MidX - 14 - 3 * 18 + i * 36, y - 14, 28, 28);
            var col = IslandUi.KindColour(kinds[i]);
            K.Round(c, r, 8.5f, IslandUi.At(col, 36 * alpha));
            IslandUi.AgentGlyph(K, c, kinds[i], r.MidX, r.MidY, IslandUi.At(col, 176), alpha, 1f, "");
        }
        K.Text(c, "No agents running", content.MidX, y + 36, SKTextAlign.Center, K.Body, IslandUi.At(Kit.Ink, 230 * alpha));
        bool claude = A?.ClaudeOn == true, codex = A?.CodexOn == true;
        string sub = claude || codex
            ? "Start " + (claude && codex ? "Claude Code or Codex" : claude ? "Claude Code" : "Codex") + " and its sessions show up here."
            : "Connect Claude Code or Codex to see their sessions here and get a heads-up when one finishes.";
        K.Text(c, K.Ellipsize(sub, K.Caption, content.Width), content.MidX, y + 53, SKTextAlign.Center, K.Caption, Kit.T(153, alpha));

        // PCC's Connect / Disconnect buttons, centred along the bottom.
        string l1 = claude ? "Disconnect Claude Code" : "Connect Claude Code";
        string? l2 = A?.CodexInstalled == true || codex ? (codex ? "Disconnect Codex" : "Connect Codex") : null;
        float w1 = K.Measure(K.Caption, l1) + 22, w2 = l2 == null ? 0 : K.Measure(K.Caption, l2) + 22 + 6;
        float x = content.MidX - (w1 + w2) / 2, cy = panel.Bottom - 26;
        x = IslandUi.Chip(K, c, x, cy, l1, null, !claude, Hit.AgentConnect, alpha, 0) + 6;
        if (l2 != null) IslandUi.Chip(K, c, x, cy, l2, null, !codex && claude, Hit.AgentConnect, alpha, 1);
    }

    void Row(SKCanvas c, SKRect r, AgentInfo s, bool finished, int idx, float alpha, DateTimeOffset now)
    {
        float h = K.Hover(Hit.AgentRow, r, idx), pr = K.Press(Hit.AgentRow, r, idx);
        K.AddHit(Hit.AgentRow, r, idx);
        var col = IslandUi.SessionColour(s);
        bool waiting = s.State == AgentState.Waiting;
        c.Save();
        float sc = 1 - 0.03f * pr; c.Scale(sc, sc, r.MidX, r.MidY);
        var bg = waiting ? IslandUi.At(IslandUi.Amber, (28 + 10 * h) * alpha)
               : s.State == AgentState.Error ? IslandUi.At(IslandUi.Red, (22 + 10 * h) * alpha)
               : IslandUi.At(Kit.White, (16 + 10 * h) * alpha);
        K.Round(c, r, 13, bg);
        if (waiting)
        {
            var o = r; o.Inflate(-0.5f, -0.5f);
            K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = IslandUi.At(IslandUi.Amber, 140 * alpha);
            c.DrawRoundRect(o, K.R(12.5f), K.R(12.5f), K.StrokeP);
        }
        if (s.State == AgentState.Working) WorkingFoot(c, r, col, alpha);
        var av = SKRect.Create(r.Left + 8, r.MidY - 14, 28, 28);
        IslandUi.Avatar(K, c, av, s, finished, alpha, true, now);
        float right = r.Right - 11;
        string ago = IslandUi.Ago(now - s.Since);
        K.Text(c, ago, right, r.Top + 17, SKTextAlign.Right, K.Mono, Kit.T(140, alpha));
        float projW = 0;
        if (s.Project.Length > 0)
        {
            string pj = K.Ellipsize(s.Project, K.Caption, 92);
            projW = K.Measure(K.Caption, pj) + 14;
            K.Text(c, pj, right, r.Top + 32, SKTextAlign.Right, K.Caption, Kit.T(115, alpha));
            K.Icon(c, "Folder", right - projW + 5, r.Top + 28, 10, IslandUi.At(Kit.Ink, 96 * alpha));
        }
        float tx = av.Right + 11;
        string name = s.Project.Length > 0 ? s.Project : IslandUi.AgentName(s);
        K.Text(c, K.Ellipsize(name, K.Body, right - K.Measure(K.Mono, ago) - 10 - tx), tx, r.Top + 17, SKTextAlign.Left, K.Body, IslandUi.At(Kit.Ink, 242 * alpha));
        var (icon, line, ink) = RowStatus(s, finished, col, alpha);
        K.Icon(c, icon, tx + 5, r.Top + 28, 11, ink);
        K.Text(c, K.Ellipsize(line, K.Caption, right - projW - 8 - (tx + 15)), tx + 15, r.Top + 32, SKTextAlign.Left, K.Caption, ink);
        c.Restore();
        K.Animating |= (now - s.Since).TotalSeconds < 60;     // the age ticks in seconds
    }

    (string, string, SKColor) RowStatus(AgentInfo s, bool finished, SKColor col, float alpha) =>
        finished ? ("Check", s.State == AgentState.Done ? "Finished just now" : "Finished, click to read", IslandUi.At(IslandUi.Green, 240 * alpha))
        : s.State switch
        {
            AgentState.Working => (IslandUi.ToolIcon(IslandUi.ToolOf(s.State, s.Detail)), IslandUi.StatusLine(s), IslandUi.At(IslandUi.InkTint(col, 0.45f), 240 * alpha)),
            AgentState.Waiting => ("Bell", IslandUi.StatusLine(s), IslandUi.At(IslandUi.Amber, 240 * alpha)),
            AgentState.Error => ("AlertTriangle", IslandUi.StatusLine(s), IslandUi.At(IslandUi.Red, 240 * alpha)),
            AgentState.Unknown => ("Clock", IslandUi.StatusLine(s), Kit.T(153, alpha)),
            _ => ("MessageSquare", "Ready for you", Kit.T(140, alpha)),
        };

    void WorkingFoot(SKCanvas c, SKRect r, SKColor col, float alpha)
    {
        c.Save();
        c.ClipRoundRect(new SKRoundRect(r, K.R(13)), SKClipOperation.Intersect, true);
        var bar = new SKRect(r.Left, r.Bottom - 2, r.Right, r.Bottom);
        K.Rect(c, bar, IslandUi.At(col, 48 * alpha));
        float t = (float)(K.Now * 0.45 % 1);
        float x = r.Left - 90 + (r.Width + 180) * t;
        _shine.Shader = SKShader.CreateLinearGradient(new SKPoint(x - 90, 0), new SKPoint(x + 90, 0),
            new[] { IslandUi.At(col, 0), IslandUi.At(col, 255 * alpha), IslandUi.At(col, 0) }, null, SKShaderTileMode.Clamp);
        _shine.Color = SKColors.White;
        c.DrawRect(bar, _shine);
        _shine.Shader = null;
        c.Restore();
        K.Animating = true;
    }

    void Detail(SKCanvas c, SKRect panel, SKRect content, AgentInfo s, DateTimeOffset now, float alpha)
    {
        float top = content.Top;
        var col = IslandUi.SessionColour(s);
        K.Icon(c, "ChevronLeft", content.Left + 6, top + 13, 16, IslandUi.At(Kit.Ink, 204 * alpha));
        K.AddHit(Hit.AgentBack, SKRect.Create(content.Left - 6, top - 2, 26, 30));
        var av = SKRect.Create(content.Left + 22, top + 1, 24, 24);
        IslandUi.Avatar(K, c, av, s, false, alpha, false, now);
        float right = content.Right;
        string ago = IslandUi.Ago(now - s.Since);
        K.Text(c, ago, right, top + 10, SKTextAlign.Right, K.Mono, Kit.T(140, alpha));
        float rightW = K.Measure(K.Mono, ago);
        float tx = av.Right + 10;
        string title = s.Project.Length > 0 ? s.Project : IslandUi.AgentName(s);
        K.Text(c, K.Ellipsize(title, K.Body, right - rightW - 12 - tx), tx, top + 11, SKTextAlign.Left, K.Body, IslandUi.At(Kit.Ink, 242 * alpha));
        var (icon, line, ink) = RowStatus(s, false, col, alpha);
        string proj = "  ·  " + IslandUi.AgentName(s);
        K.Icon(c, icon, tx + 5, top + 21.5f, 10.5f, ink);
        float lineW = right - rightW - 12 - (tx + 15);
        string l = K.Ellipsize(line, K.Caption, lineW);
        K.Text(c, l, tx + 15, top + 25.5f, SKTextAlign.Left, K.Caption, ink);
        float left = lineW - K.Measure(K.Caption, l);
        if (left > 30) K.Text(c, K.Ellipsize(proj, K.Caption, left), tx + 15 + K.Measure(K.Caption, l), top + 25.5f, SKTextAlign.Left, K.Caption, Kit.T(115, alpha));

        float bodyTop = top + 38, bodyBottom = panel.Bottom - 46;
        float y = bodyTop;
        // PCC hears only the hook calls, so the body is the agent's last word (if it sent one) or its status.
        string reply = s.Detail.Length > 0 ? s.Detail
                     : s.State is AgentState.Working or AgentState.Waiting ? IslandUi.StatusLine(s)
                     : "Its messages are not saved, so there is nothing to show.";
        var lines = IslandUi.WrapA(K, reply, K.Caption, content.Width - 2, Math.Max(1, (int)((bodyBottom - y) / 15)));
        var col2 = s.Detail.Length > 0 ? IslandUi.At(Kit.Ink, 230 * alpha) : Kit.T(153, alpha);
        foreach (var ln in lines) { y += 12; K.Text(c, ln, content.Left + 1, y, SKTextAlign.Left, K.Caption, col2); y += 3; }
    }

    // ---------- input ----------
    public override bool Wheel(float notches, bool horizontal)
    {
        if (horizontal || _open != null || _list.Count <= _fit) return false;
        _wheel += notches;
        if (MathF.Abs(_wheel) >= 1)
        {
            _scroll = Math.Clamp(_scroll + (_wheel > 0 ? 1 : -1), 0, _list.Count - _fit);
            _wheel = 0;
        }
        return true;
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        switch (hit)
        {
            case Hit.AgentRow:
                if (index >= 0 && index < _list.Count) _open = _list[index].Id;
                return true;
            case Hit.AgentBack: _open = null; return true;
            case Hit.AgentsClear:
                Feed.WebDo(h =>
                {
                    if (h.Agents is not { } ag) return;
                    foreach (var id in ag._agents.Where(kv => kv.Value.State == Pcc.App.Island.IslandAgents.State.Done).Select(kv => kv.Key).ToList()) ag._agents.Remove(id);
                    ag.Bump();
                });
                return true;
            case Hit.AgentConnect:
                var A = Feed.AgentsState;
                if (index == 0) { bool on = A?.ClaudeOn == true; Feed.WebDo(h => h.Agents?.Connect(!on)); }
                else { bool on = A?.CodexOn == true; Feed.WebDo(h => h.Agents?.ConnectCodex(!on)); }
                return true;
        }
        return false;
    }
}
