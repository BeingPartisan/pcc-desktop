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

    /// <summary>The bar's height on this tab (0 when the tab has none).</summary>
    public float Height(Panel p)
    {
        var modes = Modes(p);
        if (modes.Count == 0) return 0;
        float h = 34 + 12;                                  // input row + bottom margin
        if (modes.Count > 1) h += 24 + 8;                   // mode chips
        h += Thread().Length * 26;
        if (Nudges().Length > 0) h += 24 + 6;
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
    }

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

        if (modes.Count > 1)
        {
            float x = L, cy = y + 12;
            for (int i = 0; i < modes.Count; i++)
            {
                float w = K.Measure(K.Caption, modes[i].Label) + 22;
                if (x + w > R) break;
                x = NpUi.Chip(K, c, x, cy, modes[i].Label, null, modes[i].Id == mode.Id, Hit.ComposeMode, a, i) + 6;
            }
            y += 24 + 8;
        }

        foreach (var t in Thread())
        {
            string s = (t.Mine ? "" : t.From + ": ") + t.Text;
            float maxW = (R - L) * 0.8f;
            s = K.Ellipsize(s, K.Caption, maxW - 18);
            float w = K.Measure(K.Caption, s) + 18;
            var b = t.Mine ? SKRect.Create(R - w, y, w, 22) : SKRect.Create(L, y, w, 22);
            K.Round(c, b, 11, t.Mine ? Kit.A(Kit.Ink, 255 * a) : Kit.Wh(23, a));
            K.Text(c, s, b.Left + 9, b.MidY + 4, SKTextAlign.Left, K.Caption, t.Mine ? Kit.A(Kit.Dark, 255 * a) : Kit.T(230, a));
            y += 26;
        }

        var nudges = Nudges();
        if (nudges.Length > 0)
        {
            float x = L, cy = y + 12;
            for (int i = 0; i < nudges.Length; i++)
            {
                float w = K.Measure(K.Caption, nudges[i]) + 22;
                if (x + w > R) break;
                x = NpUi.Chip(K, c, x, cy, nudges[i], null, false, Hit.ComposeNudge, a, i) + 6;
            }
            y += 24 + 6;
        }

        // The input: a soft rounded field with the send chip at its right.
        var box = new SKRect(L, y, R, y + 34);
        float hv = K.Hover(Hit.ComposeInput, box);
        K.Round(c, box, 17, Kit.Wh(Focused ? 31 : 18 + (int)(10 * hv), a));
        if (Focused) NpUi.OutlinePill(K, c, box, 17, a * 0.8f);
        string label = Button(mode);
        float bw = K.Measure(K.Caption, label) + 22;
        K.AddHit(Hit.ComposeInput, box);
        bool live = _field.Text.Trim().Length > 0;
        NpUi.Chip(K, c, box.Right - 5 - bw, box.MidY, label, null, live, Hit.ComposeSend, a * (live ? 1 : 0.6f));
        _field.Draw(K, c, new SKRect(box.Left + 14, box.Top, box.Right - bw - 14, box.Bottom), a, Hint(mode), Focused, now);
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
