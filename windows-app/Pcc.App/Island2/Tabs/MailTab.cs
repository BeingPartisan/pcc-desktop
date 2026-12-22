// The Mail tab: PCC's own, drawn in the island's style. It shows what PCC's Mail page
// showed: how many important emails there are, the latest one's subject and sender as a card (a click opens PCC's
// Inbox), PCC's "nothing important" line when there are none, and the Inbox button.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class MailTab : Tab
{
    public MailTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Mail;
    public override float Height => 232;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "mail") >= 0;

    static readonly SKColor MailBlue = Kit.Blue;

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var m = Feed.MailState;
        var content = IslandUi.Content(panel);
        float fy = panel.Bottom - 26;
        if (m == null || m.Count == 0)
        {
            float y = content.MidY - 24;
            var tile = SKRect.Create(content.MidX - 14, y - 14, 28, 28);
            K.Round(c, tile, 8.5f, IslandUi.At(MailBlue, 36 * alpha));
            K.Icon(c, "Mail", tile.MidX, tile.MidY, 15, IslandUi.At(MailBlue, 176 * alpha));
            K.Text(c, K.Ellipsize(m?.Empty ?? "No important emails", K.Body, content.Width), content.MidX, y + 38, SKTextAlign.Center, K.Body, IslandUi.At(Kit.Ink, 230 * alpha));
            float w = K.Measure(K.Caption, "Inbox") + 38;
            IslandUi.Chip(K, c, content.MidX - w / 2, fy, "Inbox", "Inbox", false, Hit.MailOpen, alpha);
            return;
        }

        // Header: the count chip, like the Agents tab's summary chips.
        float headY = content.Top + 8;
        string label = K.Ellipsize(m.Label, K.Caption, content.Width - 24);
        var chip = SKRect.Create(content.Left, headY - 9, K.Measure(K.Caption, label) + 24, 18);
        K.Round(c, chip, 9, IslandUi.At(MailBlue, 36 * alpha));
        K.Circle(c, chip.Left + 9, headY, 3, IslandUi.At(MailBlue, 255 * alpha));
        K.Text(c, label, chip.Left + 16, headY + 4, SKTextAlign.Left, K.Caption, IslandUi.At(IslandUi.InkTint(MailBlue, 0.35f), 255 * alpha));

        // The latest important email, as a card.
        var r = SKRect.Create(content.Left, content.Top + 22, content.Width, 52);
        float h = K.Hover(Hit.MailItem, r), pr = K.Press(Hit.MailItem, r);
        K.AddHit(Hit.MailItem, r);
        c.Save();
        float sc = 1 - 0.03f * pr; c.Scale(sc, sc, r.MidX, r.MidY);
        K.Round(c, r, 13, IslandUi.At(Kit.White, (16 + 10 * h) * alpha));
        var av = SKRect.Create(r.Left + 10, r.MidY - 15, 30, 30);
        K.Round(c, av, 9, IslandUi.At(MailBlue, 48 * alpha));
        K.Icon(c, "Mail", av.MidX, av.MidY, 15, IslandUi.At(IslandUi.InkTint(MailBlue, 0.35f), 255 * alpha));
        float tx = av.Right + 11, right = r.Right - 30;
        string latest = m.Count > 1 ? "Latest" : "";
        if (latest.Length > 0) K.Text(c, latest, r.Right - 11, r.Top + 21, SKTextAlign.Right, K.Mono, Kit.T(128, alpha));
        float titleRight = latest.Length > 0 ? r.Right - 11 - K.Measure(K.Mono, latest) - 10 : right;
        K.Text(c, K.Ellipsize(m.Title.Length > 0 ? m.Title : "(no subject)", K.Body, titleRight - tx), tx, r.Top + 21, SKTextAlign.Left, K.Body, IslandUi.At(Kit.Ink, 242 * alpha));
        K.Icon(c, "AtSign", tx + 5, r.Top + 33, 11, Kit.T(140, alpha));
        K.Text(c, K.Ellipsize(m.From, K.Caption, right - (tx + 15)), tx + 15, r.Top + 37, SKTextAlign.Left, K.Caption, Kit.T(153, alpha));
        K.Icon(c, "ChevronRight", r.Right - 16, r.Top + 33, 12, IslandUi.At(Kit.Ink, (96 + 120 * h) * alpha));
        c.Restore();

        IslandUi.Chip(K, c, content.Left, fy, "Inbox", "Inbox", true, Hit.MailOpen, alpha);
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        if (hit is not (Hit.MailItem or Hit.MailOpen)) return false;
        if (Feed.Act is { } act) Feed.OnUi(() => act(new { type = "open", page = "inbox" }));   // opens PCC on its Inbox, like the old Mail page
        return true;
    }
}
