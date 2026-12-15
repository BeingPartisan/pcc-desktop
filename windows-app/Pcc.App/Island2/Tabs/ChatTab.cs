// The Messages tab (the island's "Chat" slot). NotchPixel's Chat tab is a stream-chat overlay, which PCC doesn't
// have; PCC's is its Messages page, so this keeps PCC's content and clicks and draws them in NotchPixel's language
// (its agent-row cards, avatar tiles, caption buttons and the Agents empty state): the unread messages (sender,
// channel and time, the text), × marks one read, a row opens it on PCC's Messages page, "and N more" stays.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class ChatTab : Tab
{
    public ChatTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Chat;
    public override float Height => 232;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "messages") >= 0;

    int _scroll, _fit = 3, _count;
    float _wheel;
    MessagesSnap? _m;

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var m = _m = Feed.MessagesState;
        var content = NpUi.Content(panel);
        if (m == null || m.Items.Count == 0) { Empty(c, panel, content, m, alpha); return; }
        _count = m.Items.Count;

        float headY = content.Top + 8;
        float right = NpUi.TextButtonRight(K, c, content.Right, headY, "Open", Hit.MessagesOpen, alpha);
        string label = K.Ellipsize(m.Label, K.Caption, right - 8 - (content.Left + 2));
        K.Text(c, label, content.Left + 2, headY + 4, SKTextAlign.Left, K.Caption, Kit.T(153, alpha));
        float labelRight = content.Left + 2 + K.Measure(K.Caption, label);

        float rowsTop = content.Top + 22;
        int fit = _fit = Math.Max(1, (int)((content.Bottom - rowsTop + 5) / 47));
        int first = _scroll = Math.Clamp(_scroll, 0, Math.Max(0, m.Items.Count - fit));
        int shown = Math.Min(fit, m.Items.Count - first);
        string range = $"{first + 1}–{first + shown} of {m.Items.Count}";
        if (m.Items.Count > fit && labelRight + 8 + K.Measure(K.Caption, range) < right - 6)
            K.Text(c, range, labelRight + 8, headY + 4, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
        for (int i = 0; i < shown; i++)
            Row(c, SKRect.Create(content.Left, rowsTop + i * 47, content.Width, 42), m.Items[first + i], first + i, alpha);
        // "and N more on the Messages page", under the last row when there's room.
        float below = rowsTop + shown * 47 + 8;
        if (m.More.Length > 0 && below <= panel.Bottom - 6)
            K.Text(c, K.Ellipsize(m.More, K.Caption, content.Width), content.Left + 2, below, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
    }

    void Empty(SKCanvas c, SKRect panel, SKRect content, MessagesSnap? m, float alpha)
    {
        float y = content.MidY - 18;
        var tile = SKRect.Create(content.MidX - 14, y - 14, 28, 28);
        K.Round(c, tile, 8.5f, NpUi.At(Kit.White, 24 * alpha));
        K.Icon(c, "MessageCircle", tile.MidX, tile.MidY, 15, NpUi.At(Kit.Ink, 176 * alpha));
        K.Text(c, "Nothing yet", content.MidX, y + 36, SKTextAlign.Center, K.Body, NpUi.At(Kit.Ink, 230 * alpha));
        K.Text(c, K.Ellipsize(m?.Empty ?? "No new messages", K.Caption, content.Width), content.MidX, y + 53, SKTextAlign.Center, K.Caption, Kit.T(153, alpha));
    }

    static readonly SKColor[] Palette = NpUi.CustomPalette;

    void Row(SKCanvas c, SKRect r, MessageItem msg, int idx, float alpha)
    {
        var x = SKRect.Create(r.Right - 26, r.Top + 4, 22, 22);
        bool overX = K.In(x);
        float h = K.Hover(Hit.MessageItem, K.In(r) && !overX, idx), pr = K.Press(Hit.MessageItem, r, idx);
        K.AddHit(Hit.MessageItem, r, idx);
        c.Save();
        float sc = 1 - 0.03f * pr; c.Scale(sc, sc, r.MidX, r.MidY);
        K.Round(c, r, 13, NpUi.At(Kit.White, (16 + 10 * h) * alpha));

        // Avatar: the sender's first letter on a colour from their name (like NotchPixel's custom agents).
        var col = NpUi.HashColour(msg.From.Length > 0 ? msg.From : "?");
        var av = SKRect.Create(r.Left + 8, r.MidY - 14, 28, 28);
        K.Round(c, av, av.Width * 0.3f, NpUi.At(col, 48 * alpha));
        string g = msg.From.Length > 0 ? System.Globalization.StringInfo.GetNextTextElement(msg.From).ToUpperInvariant() : "?";
        K.Text(c, g, av.MidX, av.MidY + 5, SKTextAlign.Center, K.Body, NpUi.At(NpUi.InkTint(col, 0.35f), 255 * alpha));

        float tx = av.Right + 11, right = r.Right - 30;
        string from = K.Ellipsize(msg.From, K.Body, (right - tx) * 0.6f);
        K.Text(c, from, tx, r.Top + 17, SKTextAlign.Left, K.Body, NpUi.At(Kit.Ink, 242 * alpha));
        float hx = tx + K.Measure(K.Body, from);
        if (right - hx > 20) K.Text(c, K.Ellipsize(msg.Head, K.Caption, right - hx), hx, r.Top + 17, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
        string text = msg.Text.Replace('\n', ' ');
        K.Text(c, K.Ellipsize(text, K.Caption, r.Right - 11 - tx), tx, r.Top + 32, SKTextAlign.Left, K.Caption, Kit.T(200, alpha));

        // × : mark as read.
        float xh = K.Hover(Hit.MessageRead, x, idx);
        NpUi.GhostFill(K, c, x, 8, xh * 0.6f, alpha);
        K.Icon(c, "X", x.MidX, x.MidY, 10, NpUi.At(Kit.Ink, (128 + 112 * xh) * alpha));
        K.AddHit(Hit.MessageRead, x, idx);
        c.Restore();
    }

    public override bool Wheel(float notches, bool horizontal)
    {
        if (horizontal || _count <= _fit) return false;
        _wheel += notches;
        if (MathF.Abs(_wheel) >= 1)
        {
            _scroll = Math.Clamp(_scroll + (_wheel > 0 ? 1 : -1), 0, _count - _fit);
            _wheel = 0;
        }
        return true;
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        var m = _m;
        switch (hit)
        {
            case Hit.MessageRead:
                if (m != null && index < m.Items.Count) { string id = m.Items[index].Id; Act(new { type = "message-read", id }); }
                return true;
            case Hit.MessageItem:
                // Reply in the island's text box, as PCC's island did.
                if (m != null && index < m.Items.Count && m.Items[index].ChannelId is { Length: > 0 } ch && Feed.StartReply != null) { Feed.StartReply(ch); return true; }
                Act(new { type = "open", page = "messages" });
                return true;
            case Hit.MessagesOpen:
                Act(new { type = "open", page = "messages" });
                return true;
        }
        return false;
    }

    void Act(object a) { if (Feed.Act is { } act) Feed.OnUi(() => act(a)); }
}
