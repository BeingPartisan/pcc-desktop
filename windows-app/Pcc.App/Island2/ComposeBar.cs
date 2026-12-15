// PCC's text box on the island (kept from the old island, drawn in NotchPixel's style): at the bottom of
// Today (Note, Task, Sum, Remind and chats) and Messages (chats). Clicking it hands the island the keyboard
// until you send, press Esc or click elsewhere; replying to a chat shows its last messages and quick nudges.
using System;
using System.Collections.Generic;
using System.Linq;
using Pcc.Core.Island;
using SkiaSharp;

namespace Pcc.App.Island2;

/// <summary>The modes and the chosen chat's thread, from Pcc.Core's IslandModel (WPF thread).</summary>
sealed record ComposeSnap(ComposeMode[] Modes, (string From, string Text, bool Mine)[] Thread, string[] Nudges, string ThreadFor, bool Capture);
/// <summary>What happened to a send: a note to show, whether the box empties, whether typing stops.</summary>
sealed record ComposeResult(string Note, bool Clear, bool Stop, long Stamp);

sealed class ComposeBar
{
    static readonly ComposeMode[] Tools =
    [
        new("sum", "Sum", "18% of 2400, 100 usd to inr…", "="),
        new("remind", "Remind", "Call Andy in 20 min, gym at 7pm…", "Set"),
    ];

    readonly Kit K;
    readonly IslandFeed _feed;
    readonly TextField _field = new();
    string _mode = "";
    string _note = "";
    double _noteUntil;
    long _resultSeen;

    public bool Focused { get; private set; }
    /// <summary>Asks the window for the keyboard (true) or gives it back (false).</summary>
    public Action<bool>? WantKeyboard;

    public ComposeBar(Kit k, IslandFeed feed) { K = k; _feed = feed; }

    List<ComposeMode> Modes(Panel p)
    {
        var s = _feed.Compose;
        if (s == null) return [];
        if (p == Panel.Chat) return s.Modes.Where(m => m.Id is not ("note" or "task")).ToList();
        if (p == Panel.Widgets)
            return s.Modes.Where(m => m.Id is "note" or "task").Concat(s.Capture ? Tools : []).Concat(s.Modes.Where(m => m.Id is not ("note" or "task"))).ToList();
        return [];
    }

    public bool For(Panel p) => Modes(p).Count > 0;

    bool Channel => _mode is not ("" or "note" or "task" or "sum" or "remind");

    (string From, string Text, bool Mine)[] Thread()
    {
        var s = _feed.Compose;
        return Focused && Channel && s != null && s.ThreadFor == _mode ? s.Thread.TakeLast(3).ToArray() : [];
    }

    string[] Nudges() => Focused && Channel && _feed.Compose is { } s && s.ThreadFor == _mode ? s.Nudges : [];

    // Four looks for four different things, so they can't be confused:
    //   modes (Note, Task, Sum, Remind) = one segmented switch;  people = round initial avatars;
    //   quick replies = outlined chips with a reply arrow;        your messages = soft blue bubbles.
    const float Inner = 400 - 28;                           // the open island's width minus the side margins
    static readonly SKColor MineBlue = new(76, 132, 255);
    static readonly SKColor[] AvatarTones =
    [
        new(242, 139, 130), new(251, 188, 4), new(129, 201, 149), new(120, 217, 236),
        new(138, 180, 248), new(197, 138, 249), new(255, 139, 203), new(253, 214, 99),
    ];

    static bool IsChannel(string id) => id is not ("note" or "task" or "sum" or "remind");
    static SKColor Tone(string name) { int h = 0; foreach (char ch in name) h = h * 31 + char.ToLowerInvariant(ch); return AvatarTones[(h & 0x7fffffff) % AvatarTones.Length]; }
    static string Initial(string name) { foreach (char ch in name) if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString(); return "?"; }

    /// <summary>Quick replies laid out in up to two rows (x offsets from the left edge, row, width).</summary>
    List<(int I, float X, int Row, float W)> NudgeLayout(string[] nudges)
    {
        var o = new List<(int, float, int, float)>();
        float x = 0; int row = 0;
        for (int i = 0; i < nudges.Length; i++)
        {
            float w = K.Measure(K.Caption, nudges[i]) + 34;
            if (x > 0 && x + w > Inner) { row++; x = 0; }
            if (row > 1 || w > Inner) break;
            o.Add((i, x, row, w));
            x += w + 6;
        }
        return o;
    }

    int NudgeRows(string[] n) { var l = NudgeLayout(n); return l.Count == 0 ? 0 : l.Max(e => e.Row) + 1; }

    const float Bubble = 32;   // a chat bubble (26) and the gap under it

    /// <summary>Replying to someone on Today or Messages: the page steps aside and the island fits the chat.</summary>
    public bool ChatMode(Panel p) => Focused && Channel && p is Panel.Chat or Panel.Widgets && Modes(p).Count > 0;

    double _chatSince = -10;
    bool _wasChat;

    /// <summary>The chat opening: item k fades in and rises from a little below, one after another.</summary>
    (float A, float Dy) Rise(double now, double delay, float from = 10)
    {
        float t = (float)Math.Clamp((now - _chatSince - delay) / 0.26, 0, 1);
        float e = 1 - MathF.Pow(1 - t, 3);   // ease out
        return (e, (1 - e) * from);
    }

    /// <summary>The bar's height on this tab (0 when the tab has none).</summary>
    public float Height(Panel p)
    {
        var modes = Modes(p);
        if (modes.Count == 0) return 0;
        float h = 34 + 14;                                  // input row + bottom margin
        if (modes.Count > 1) h += 28 + 10;                  // modes and people
        if (ChatMode(p)) h += 4;                            // a little air above the chat
        h += Thread().Length * Bubble;
        int rows = NudgeRows(Nudges());
        if (rows > 0) h += rows * 30 + 6;
        return h;
    }

    /// <summary>Per frame: a send's result from the WPF thread, and picking a valid mode.</summary>
    public void Step(Panel p, double now, bool expanded)
    {
        var modes = Modes(p);
        if (modes.Count > 0 && !modes.Any(m => m.Id == _mode)) SetMode(modes[0].Id);
        if (_feed.ComposeResult is { } r && r.Stamp != _resultSeen)
        {
            _resultSeen = r.Stamp;
            if (r.Clear) _field.Clear();
            if (r.Note != "") { _note = r.Note; _noteUntil = now + 2.2; }
            if (r.Stop) Stop();
        }
        if (_note != "" && now > _noteUntil) _note = "";
        if (Focused && (!expanded || modes.Count == 0)) Stop();
        bool chat = ChatMode(p);
        if (chat && !_wasChat) _chatSince = now;
        _wasChat = chat;
    }

    /// <summary>Still animating the chat opening.</summary>
    public bool Animating(double now) => _wasChat && now - _chatSince < 0.8;

    void SetMode(string id)
    {
        if (_mode == id) return;
        _mode = id;
        _feed.ComposeMode = id;
        _feed.Do(_feed.ComposeRefresh);
    }

    public void Begin(double now)
    {
        _field.Restart(now);
        if (Focused) return;
        Focused = true;
        WantKeyboard?.Invoke(true);
        _feed.Do(_feed.ComposeRefresh);
    }

    public void Stop()
    {
        if (!Focused) return;
        Focused = false;
        WantKeyboard?.Invoke(false);
    }

    /// <summary>Reply to a chat from the Messages list: pick its mode and start typing.</summary>
    public void Reply(string channelId, double now) { SetMode(channelId); Begin(now); }

    string Hint(ComposeMode m) => _field.Text.Length > 0 ? "" : _note != "" ? _note : m.Placeholder;

    string Button(ComposeMode m)
    {
        if (m.Id != "sum") return m.Button;
        string t = _field.Text.Trim();
        return QuickMath.Eval(t) is double v ? "= " + QuickMath.Format(v) : "=";
    }

    public void Draw(SKCanvas c, SKRect area, Panel p, float a, double now)
    {
        var modes = Modes(p);
        if (modes.Count == 0) return;
        var mode = modes.FirstOrDefault(m => m.Id == _mode) ?? modes[0];
        float L = area.Left + 14, R = area.Right - 14, y = area.Top;

        bool chat = ChatMode(p);
        if (chat) y += 4;
        if (modes.Count > 1) { DrawModes(c, modes, mode, L, R, y + 14, a); y += 28 + 10; }

        // The chat: theirs on the left (grey, name dimmed), yours on the right (blue).
        int k = 0;
        foreach (var t in Thread())
        {
            var (ra, dy) = chat ? Rise(now, 0.04 + 0.045 * k++) : (1f, 0f);
            float a0 = a; a *= ra;
            c.Save(); c.Translate(0, dy);
            float maxW = (R - L) * 0.8f;
            string from = t.Mine ? "" : t.From + "  ";
            float fw = K.Measure(K.Caption, from);
            string body = K.Ellipsize(t.Text, K.Caption, maxW - 20 - fw);
            float w = fw + K.Measure(K.Caption, body) + 20;
            w += 4;
            var b = t.Mine ? SKRect.Create(R - w, y, w, 26) : SKRect.Create(L, y, w, 26);
            K.Round(c, b, 13, t.Mine ? Kit.A(MineBlue, 255 * a) : Kit.Wh(23, a));
            float tx = b.Left + 12;
            if (from != "") { K.Text(c, from, tx, b.MidY + 4, SKTextAlign.Left, K.Caption, Kit.A(Tone(t.From), 230 * a)); tx += fw; }
            K.Text(c, body, tx, b.MidY + 4, SKTextAlign.Left, K.Caption, t.Mine ? Kit.A(SKColors.White, 255 * a) : Kit.T(230, a));
            c.Restore(); a = a0;
            y += Bubble;
        }

        // Quick replies: outlined, with a reply arrow, so they never look like the people above.
        var nudges = Nudges();
        var lay = NudgeLayout(nudges);
        if (lay.Count > 0)
        {
            foreach (var (i, nx, row, w) in lay)
            {
                var r = SKRect.Create(L + nx, y + row * 30, w, 24);
                float hv = K.Hover(Hit.ComposeNudge, r, i), pr = K.Press(Hit.ComposeNudge, r, i);
                var (na, ndy) = chat ? Rise(now, 0.15 + 0.025 * i, 6) : (1f, 0f);
                float a0 = a; a *= na;
                c.Save();
                c.Translate(0, ndy);
                float sc = 1 - 0.06f * pr; c.Scale(sc, sc, r.MidX, r.MidY);
                if (hv > 0.01f) K.Round(c, r, 12, Kit.Wh((int)(26 * hv), a));
                K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = Kit.T(64 + (int)(40 * hv), a);
                var o = r; o.Inflate(-0.5f, -0.5f);
                c.DrawRoundRect(o, K.R(12), K.R(12), K.StrokeP);
                K.Icon(c, "Reply", r.Left + 14, r.MidY, 12, Kit.T(150, a));
                K.Text(c, nudges[i], r.Left + 24, r.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(215, a));
                c.Restore(); a = a0;
                K.AddHit(Hit.ComposeNudge, r, i);
            }
            y += (lay.Max(e => e.Row) + 1) * 30 + 6;
        }

        // The input: a soft rounded field with the send chip at its right.
        var box = new SKRect(L, y, R, y + 34);
        float bh = K.Hover(Hit.ComposeInput, box);
        K.Round(c, box, 17, Kit.Wh(Focused ? 31 : 18 + (int)(10 * bh), a));
        if (Focused) NpUi.OutlinePill(K, c, box, 17, a * 0.8f);
        string label = Button(mode);
        float bw = K.Measure(K.Caption, label) + 22;
        K.AddHit(Hit.ComposeInput, box);
        bool live = _field.Text.Trim().Length > 0;
        NpUi.Chip(K, c, box.Right - 5 - bw, box.MidY, label, null, live, Hit.ComposeSend, a * (live ? 1 : 0.6f));
        _field.Draw(K, c, new SKRect(box.Left + 14, box.Top, box.Right - bw - 14, box.Bottom), a, Hint(mode), Focused, now);
    }

    /// <summary>The top row: the modes as one segmented switch, then the people as avatars (names when they fit).</summary>
    void DrawModes(SKCanvas c, List<ComposeMode> modes, ComposeMode sel, float L, float R, float cy, float a)
    {
        float x = L;
        var tools = new List<int>(); var people = new List<int>();
        for (int i = 0; i < modes.Count; i++) (IsChannel(modes[i].Id) ? people : tools).Add(i);

        if (tools.Count > 0)
        {
            float tw = tools.Sum(i => K.Measure(K.Caption, modes[i].Label) + 22) + 4;
            var track = SKRect.Create(x, cy - 14, tw, 28);
            K.Round(c, track, 14, Kit.Wh(18, a));
            float sx = x + 2;
            foreach (int i in tools)
            {
                float w = K.Measure(K.Caption, modes[i].Label) + 22;
                var seg = SKRect.Create(sx, cy - 12, w, 24);
                bool on = modes[i].Id == sel.Id;
                float hv = K.Hover(Hit.ComposeMode, seg, i);
                if (on) K.Round(c, seg, 12, Kit.A(Kit.Ink, 255 * a));
                else if (hv > 0.01f) K.Round(c, seg, 12, Kit.Wh((int)(20 * hv), a));
                K.Text(c, modes[i].Label, seg.MidX, cy + 4, SKTextAlign.Center, K.Caption, on ? Kit.A(Kit.Dark, 255 * a) : Kit.T(190, a));
                K.AddHit(Hit.ComposeMode, seg, i);
                sx += w;
            }
            x = track.Right;
            if (people.Count > 0) { x += 9; K.Rect(c, SKRect.Create(x, cy - 9, 1, 18), Kit.T(46, a)); x += 9; }
        }
        if (people.Count == 0) return;

        // Names next to every avatar when they all fit; otherwise avatars, with the chosen one's name.
        const float D = 24;
        float NameW(int i) => K.Measure(K.Caption, modes[i].Label);
        float full = people.Sum(i => D + 6 + NameW(i) + 10) + (people.Count - 1) * 4;
        bool names = x + full <= R;
        float W(int i) => D + (names || modes[i].Id == sel.Id ? 6 + NameW(i) + 10 : 0);
        // Who fits: the chosen person always, then the others in order, keeping room for a "+N" avatar.
        var shown = people.ToList();
        float Need(List<int> l, bool more) => l.Sum(W) + (l.Count - 1) * 4 + (more ? 4 + D : 0);
        while (shown.Count > 1 && x + Need(shown, shown.Count < people.Count) > R)
        {
            int drop = shown.FindLastIndex(i => modes[i].Id != sel.Id);
            if (drop < 0) break;
            shown.RemoveAt(drop);
        }
        foreach (int i in shown)
        {
            var m = modes[i];
            bool on = m.Id == sel.Id;
            bool showName = names || on;
            float w = W(i);
            var hitR = SKRect.Create(x, cy - 14, w, 28);
            float hv = K.Hover(Hit.ComposeMode, hitR, i);
            if (on) K.Round(c, hitR, 14, Kit.Wh(30, a));
            else if (hv > 0.01f) K.Round(c, hitR, 14, Kit.Wh((int)(16 * hv), a));
            float ax = x + D / 2;
            K.Circle(c, ax, cy, D / 2 - 2, Kit.A(Tone(m.Label), (on ? 255 : 200) * a));
            K.Text(c, Initial(m.Label), ax, cy + 4, SKTextAlign.Center, K.Caption, Kit.A(new SKColor(20, 20, 24), 255 * a));
            if (showName) K.Text(c, m.Label, x + D + 4, cy + 4, SKTextAlign.Left, K.Caption, on ? Kit.A(Kit.Ink, 255 * a) : Kit.T(170, a));
            K.AddHit(Hit.ComposeMode, hitR, i);
            x += w + 4;
        }
        int hidden = people.Count - shown.Count;
        if (hidden > 0)
        {
            // "+N": picks the next person who isn't showing.
            int at = Math.Max(0, people.FindIndex(i => modes[i].Id == sel.Id));
            int next = Enumerable.Range(1, people.Count).Select(k => people[(at + k) % people.Count]).First(i => !shown.Contains(i));
            var r = SKRect.Create(x, cy - D / 2, D, D);
            float hv = K.Hover(Hit.ComposeMode, r, next);
            K.Circle(c, r.MidX, cy, D / 2 - 1, Kit.Wh(26 + (int)(20 * hv), a));
            K.Text(c, "+" + hidden, r.MidX, cy + 4, SKTextAlign.Center, K.Caption, Kit.T(210, a));
            K.AddHit(Hit.ComposeMode, r, next);
        }
    }

    public bool Click(Hit hit, int idx, Panel p, double now)
    {
        var modes = Modes(p);
        switch (hit)
        {
            case Hit.ComposeMode:
                if (idx < modes.Count) { SetMode(modes[idx].Id); Begin(now); }
                return true;
            case Hit.ComposeInput: Begin(now); return true;
            case Hit.ComposeSend: Send(); return true;
            case Hit.ComposeNudge:
                if (Nudges() is var n && idx < n.Length)
                {
                    string text = n[idx], ch = _mode;
                    _feed.Do(() => _feed.ComposeSend?.Invoke(ch, text, true));
                }
                return true;
        }
        return false;
    }

    void Send()
    {
        string text = _field.Text.Trim(), mode = _mode;
        if (text == "") return;
        _feed.Do(() => _feed.ComposeSend?.Invoke(mode, text, false));
    }

    public void Char(char ch, double now) { if (Focused && _field.Char(ch) == FieldKey.Changed) _field.Restart(now); }

    public void Key(int vk, bool ctrl, double now)
    {
        if (!Focused) return;
        switch (_field.Key(vk, ctrl))
        {
            case FieldKey.Enter: Send(); break;
            case FieldKey.Escape: _field.Clear(); Stop(); break;
            case FieldKey.Changed: _field.Restart(now); break;
        }
    }
}
