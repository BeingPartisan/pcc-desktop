// The Phone tab (NotchPixel's "Deck" slot), laid out like NotchPixel's Deck tab (docs/notchpixel-tabs-web.md
// section 7: the text block, the device-pixel exact QR card on the right, the chip footer) but doing what PCC's
// Phone tab does: pass files between the PC and your phone over your own Wi-Fi, and (if Settings > Island > Phone
// as remote is on) use the phone as a trackpad and keyboard. Start sharing, scan the code, Stop sharing.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class PhoneTab : Tab
{
    public PhoneTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Deck;
    public override float Height => 216;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "phone") >= 0;

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var d = Feed.PhoneState;
        var r = NpUi.Content(panel);
        if (d?.Sharing == true && d.Qr is { Length: > 0 }) Sharing(c, r, d, alpha);
        else Off(c, r, d, alpha);
    }

    /// <summary>TextBlock: title Body Ink@240 at baseline y, each extra line +17 Caption(153), all ellipsized to w.</summary>
    float TextBlock(SKCanvas c, float x, float y, float w, float alpha, string title, params string[] lines)
    {
        K.Text(c, K.Ellipsize(title, K.Body, w), x, y, SKTextAlign.Left, K.Body, NpUi.At(Kit.Ink, 240 * alpha));
        foreach (var l in lines) { y += 17; K.Text(c, K.Ellipsize(l, K.Caption, w), x, y, SKTextAlign.Left, K.Caption, Kit.T(153, alpha)); }
        return y;
    }

    void Off(SKCanvas c, SKRect r, PhoneSnap? d, float alpha)
    {
        float fy = r.Bottom - 14;
        string problem = d?.Problem ?? "";
        if (problem.Length > 0)
        {
            K.Text(c, "Pass files to your phone", r.Left, r.Top + 26, SKTextAlign.Left, K.Body, NpUi.At(Kit.Ink, 240 * alpha));
            float y = r.Top + 26;
            foreach (var l in NpUi.WrapA(K, problem, K.Caption, r.Width, 3)) { y += 17; K.Text(c, l, r.Left, y, SKTextAlign.Left, K.Caption, NpUi.At(Kit.Ink, 224 * alpha)); }
        }
        else
        {
            var lines = d?.RemoteAllowed == true
                ? new[] { "Same Wi-Fi, a quick scan. No cables, no app.", "Send files both ways, and use it as a remote.", "Stops by itself after 30 minutes of quiet." }
                : new[] { "Same Wi-Fi, a quick scan. No cables, no app.", "Send files both ways: they land on your Shelf.", "Stops by itself after 30 minutes of quiet." };
            TextBlock(c, r.Left, r.Top + 26, r.Width, alpha, "Pass files to your phone", lines);
        }
        NpUi.Chip(K, c, r.Left, fy, problem.Length > 0 ? "Try again" : "Start sharing", problem.Length > 0 ? "RotateCcw" : "Power", true, Hit.DeckToggle, alpha);
    }

    void Sharing(SKCanvas c, SKRect r, PhoneSnap d, float alpha)
    {
        var qr = SKRect.Create(r.Right - 164, r.Top + (r.Height - 164) / 2, 164, 164);
        NpUi.Qr(K, c, d.Qr!, qr, alpha);
        float w = qr.Left - r.Left - 12;
        float y = r.Top + 18;
        K.Text(c, K.Ellipsize(d.Connected ? "Your phone is connected" : "Scan with your phone", K.Body, w), r.Left, y, SKTextAlign.Left, K.Body,
            d.Connected ? NpUi.At(NpUi.CallGreen, 240 * alpha) : NpUi.At(Kit.Ink, 240 * alpha));
        foreach (var l in NpUi.WrapA(K, d.Connected ? "Grab Shelf files on your phone, or send some back. Another phone can scan too." : "Same Wi-Fi only. Stops by itself after 30 minutes of quiet.", K.Caption, w, 3))
        { y += 17; K.Text(c, l, r.Left, y, SKTextAlign.Left, K.Caption, Kit.T(153, alpha)); }

        // What's going on: Shelf files ready, files received, the remote.
        y = r.Top + 104;
        string files = d.FilesReady == 1 ? "1 Shelf file ready" : $"{d.FilesReady} Shelf files ready";
        Status(c, r.Left, ref y, w, "Folder", files, Kit.T(224, alpha), alpha);
        if (d.Received > 0) Status(c, r.Left, ref y, w, "Download", $"{d.Received} received", Kit.T(224, alpha), alpha);
        if (d.RemoteAllowed) Status(c, r.Left, ref y, w, "Smartphone", d.Remotes > 0 ? "Remote in use" : "Remote ready",
            d.Remotes > 0 ? NpUi.At(NpUi.CallGreen, 240 * alpha) : Kit.T(224, alpha), alpha);

        NpUi.Chip(K, c, r.Left, r.Bottom - 14, "Stop sharing", "Power", false, Hit.DeckToggle, alpha);
    }

    void Status(SKCanvas c, float x, ref float y, float w, string icon, string text, SKColor col, float alpha)
    {
        K.Icon(c, icon, x + 5, y - 4, 11, col);
        K.Text(c, K.Ellipsize(text, K.Caption, w - 15), x + 15, y, SKTextAlign.Left, K.Caption, col);
        y += 17;
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        if (hit != Hit.DeckToggle) return false;
        bool sharing = Feed.PhoneState?.Sharing == true;
        Feed.WebDo(h => { if (h.Phone is not { } ph) return; if (sharing) ph.Stop(); else ph.Start(); });
        return true;
    }
}
