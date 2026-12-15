// The Web tab, ported from NotchPixel (docs/notchpixel-tabs-web.md section 3): your sites as 3-column tiles with a
// favicon tint glow, the open site outlined, bouncing bars on one that's playing sound, × to unpin on hover, a
// dashed "Add a site" tile, and Show/Hide + Stop chips with a hint at the bottom.
// PCC's own behaviour stays: Add pins the web address you copied, a site opens in PCC's web drawer under the
// island (several can stay open), and up to 16 sites are kept, so the grid scrolls a row per wheel notch past 9.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class WebTab : Tab
{
    public WebTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Web;
    public override float Height => 232;
    public override bool Available => Array.IndexOf(Feed.WebTabsOn, "web") >= 0;

    const string AddId = "\u0001add";
    int _scroll;
    float _wheel;
    WebSnap? _w;
    int _tileCount;

    public override void Draw(SKCanvas c, SKRect panel, float alpha)
    {
        var w = _w = Feed.WebState;
        var content = NpUi.Content(panel);
        float tileW = (content.Width - 12) / 3;
        int rows = Math.Max(1, (int)((content.Height - 28 + 6) / 52));
        int total = (w?.Sites.Count ?? 0) + (w?.CanAdd != false ? 1 : 0);
        _tileCount = total;
        int maxScroll = Math.Max(0, (total + 2) / 3 - rows);
        _scroll = Math.Clamp(_scroll, 0, maxScroll);
        int first = _scroll * 3, n = Math.Min(total - first, rows * 3);
        for (int k = 0; k < n; k++)
        {
            int i = first + k;
            var r = SKRect.Create(content.Left + (k % 3) * (tileW + 6), content.Top + (k / 3) * 52, tileW, 46);
            if (w == null || i >= w.Sites.Count) { AddTile(c, r, i, alpha); continue; }
            var site = w.Sites[i];
            Tile(c, r, site, i, site.Open, site.Audio, alpha);
        }

        bool playing = w != null && w.Current != null;
        string hint = w?.DrawerShown == true ? "Copy a page's address, then Add a site pins it here."
                    : playing ? "Open in the background."
                    : "Add a site: copy its address, then one click away.";
        float cy = panel.Bottom - 20, x = content.Left;
        if (playing)
        {
            x = NpUi.Chip(K, c, x, cy, w!.DrawerShown ? "Hide" : "Show", null, false, Hit.WebHide, alpha) + 6;
            x = NpUi.Chip(K, c, x, cy, "Stop", null, false, Hit.WebStop, alpha) + 10;
        }
        if (maxScroll > 0)
        {
            string pos = $"{_scroll + 1}/{maxScroll + 1}";
            K.Text(c, pos, content.Right, cy + 4, SKTextAlign.Right, K.Mono, Kit.T(110, alpha));
            K.Text(c, K.Ellipsize(hint, K.Caption, content.Right - K.Measure(K.Mono, pos) - 10 - x), x, cy + 4, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
        }
        else K.Text(c, K.Ellipsize(hint, K.Caption, content.Right - x), x, cy + 4, SKTextAlign.Left, K.Caption, Kit.T(128, alpha));
    }

    readonly SKPaint _glow = new() { IsAntialias = true };

    void AddTile(SKCanvas c, SKRect r, int idx, float alpha)
    {
        float h = K.Hover(Hit.WebTile, r, idx);
        var st = K.StrokeP;
        st.StrokeWidth = 1.2f; st.PathEffect = NpUi.Dash44; st.Color = NpUi.At(Kit.Ink, (51 + 48 * h) * alpha);
        c.DrawRoundRect(r, K.R(14), K.R(14), st);
        st.PathEffect = null;
        float w = K.Measure(K.Caption, "Add a site") + 20;
        K.Icon(c, "Plus", r.MidX - w / 2 + 6, r.MidY, 14, NpUi.At(Kit.Ink, (144 + 80 * h) * alpha));
        K.Text(c, "Add a site", r.MidX - w / 2 + 20, r.MidY + 4, SKTextAlign.Left, K.Caption, NpUi.At(Kit.Ink, (176 + 64 * h) * alpha));
        K.AddHit(Hit.WebTile, r, idx);
    }

    void Tile(SKCanvas c, SKRect r, WebSite site, int idx, bool active, bool playing, float alpha)
    {
        float h = K.Hover(Hit.WebTile, r, idx);
        var tint = Tint(site);
        float rad = K.R(14);
        K.Round(c, r, 14, NpUi.At(Kit.White, 16 * alpha));
        c.Save();
        c.ClipRoundRect(new SKRoundRect(r, rad), SKClipOperation.Intersect, true);
        _glow.Shader = SKShader.CreateRadialGradient(new SKPoint(r.Left + 20, r.MidY), r.Width * 0.8f,
            new[] { NpUi.At(tint, (64 + 48 * h) * alpha), NpUi.At(tint, 0) }, null, SKShaderTileMode.Clamp);
        c.DrawRect(r, _glow);
        _glow.Shader = null;
        c.Restore();
        if (active)
        {
            var o = r; o.Inflate(-0.75f, -0.75f);
            K.StrokeP.StrokeWidth = 1.5f; K.StrokeP.Color = NpUi.At(tint, 224 * alpha);
            c.DrawRoundRect(o, K.R(13.25f), K.R(13.25f), K.StrokeP);
        }
        K.AddHit(Hit.WebTile, r, idx);

        var ico = SKRect.Create(r.Left + 10, r.MidY - 15, 30, 30);
        var fav = site.Favicon;
        if (fav != null && Math.Min(fav.Width, fav.Height) >= 48)
        {
            c.Save();
            c.ClipRoundRect(new SKRoundRect(ico, K.R(9)), SKClipOperation.Intersect, true);
            K.Rect(c, ico, NpUi.At(Kit.White, 255 * alpha));
            K.Cover(c, fav, ico, alpha);
            c.Restore();
            var o = ico; o.Inflate(-0.5f, -0.5f);
            K.StrokeP.StrokeWidth = 1; K.StrokeP.Color = NpUi.At(Kit.White, 34 * alpha);
            c.DrawRoundRect(o, K.R(8.5f), K.R(8.5f), K.StrokeP);
        }
        else
        {
            K.Round(c, ico, 9, NpUi.At(Kit.Fill, 176 * alpha));
            var inner = ico; inner.Inflate(-5, -5);
            if (fav != null)
            {
                c.Save();
                c.ClipRoundRect(new SKRoundRect(inner, 5), SKClipOperation.Intersect, true);
                K.Cover(c, fav, inner, alpha);
                c.Restore();
            }
            else K.Icon(c, "Globe", inner.MidX, inner.MidY, 18, NpUi.At(Kit.Ink, 192 * alpha));
        }

        float tx = ico.Right + 8;
        bool hovered = K.In(r);
        bool showUnpin = hovered || h > 0.02f;     // every site you added can be unpinned in PCC
        float right = r.Right - (showUnpin ? 22 : 8);
        K.Text(c, K.Ellipsize(site.Name, K.Caption, right - tx), tx, r.MidY - 1, SKTextAlign.Left, K.Caption, NpUi.At(Kit.Ink, 240 * alpha));
        string sub = playing ? "Playing" : HostOf(site.Url);
        float sx = tx;
        if (playing)
        {
            for (int b = 0; b < 3; b++)
            {
                float bh = 2.5f + 5.5f * (0.5f + 0.5f * MathF.Sin((float)K.Now * 7 + b * 1.9f));
                K.Rect(c, SKRect.Create(sx + b * 3.2f, r.MidY + 11 - bh, 2, bh), NpUi.At(tint, 255 * alpha));
            }
            sx += 13; K.Animating = true;
        }
        K.Text(c, K.Ellipsize(sub, K.Caption, right - sx), sx, r.MidY + 12, SKTextAlign.Left, K.Caption,
            NpUi.At(playing ? tint : Kit.Ink, (playing ? 255 : 115) * alpha));
        if (showUnpin)
        {
            var x = SKRect.Create(r.Right - 22, r.Top + 4, 18, 18);
            K.Icon(c, "X", x.MidX, x.MidY, 2.6f * 3.6f, NpUi.At(Kit.Ink, 176 * MathF.Max(h, 0.4f) * alpha));
            if (hovered) { var hx = x; hx.Inflate(2, 2); K.AddHit(Hit.WebUnpin, hx, idx); }
        }
    }

    static string HostOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        return u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
    }

    // ---------- tile tint: brand colours, else the favicon's colour (section 3) ----------
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKImage, object> Tints = new();

    static SKColor Tint(WebSite s)
    {
        string host = HostOf(s.Url);
        if (host.EndsWith("youtube.com") || host == "youtu.be") return new SKColor(0xFF, 0x00, 0x33);
        if (host.EndsWith("spotify.com")) return new SKColor(0x1E, 0xD7, 0x60);
        if (s.Favicon == null) return NpUi.WebFallback;
        if (Tints.TryGetValue(s.Favicon, out var t)) return (SKColor)t;
        var col = FaviconColour(s.Favicon) ?? NpUi.WebFallback;
        Tints.AddOrUpdate(s.Favicon, col);
        return col;
    }

    static SKColor? FaviconColour(SKImage img)
    {
        try
        {
            using var bmp = new SKBitmap(12, 12, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using (var cv = new SKCanvas(bmp)) { cv.Clear(SKColors.Transparent); cv.DrawImage(img, SKRect.Create(0, 0, 12, 12), new SKSamplingOptions(SKFilterMode.Linear), null); }
            double r = 0, g = 0, b = 0, ws = 0;
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 12; x++)
                {
                    var p = bmp.GetPixel(x, y);
                    if (p.Alpha <= 160) continue;
                    p.ToHsl(out _, out float sat, out float lum);
                    sat /= 100; lum /= 100;
                    double w = sat * sat * (1 - Math.Abs(lum - 0.55) * 1.6);
                    if (w <= 0) continue;
                    r += p.Red * w; g += p.Green * w; b += p.Blue * w; ws += w;
                }
            if (ws <= 0) return null;
            var mean = new SKColor((byte)(r / ws), (byte)(g / ws), (byte)(b / ws));
            mean.ToHsl(out float hh, out float ss, out _);
            if (ss / 100 < 0.12f) return null;
            return SKColor.FromHsl(hh, MathF.Min(100, ss * 1.2f), 66);
        }
        catch { return null; }
    }

    // ---------- input ----------
    public override bool Wheel(float notches, bool horizontal)
    {
        if (horizontal) return false;
        int rows = 3, maxScroll = Math.Max(0, (_tileCount + 2) / 3 - rows);
        if (maxScroll == 0) return false;
        _wheel += notches;
        if (MathF.Abs(_wheel) < 1) return true;
        _scroll = Math.Clamp(_scroll + (_wheel > 0 ? 1 : -1), 0, maxScroll);
        _wheel = 0;
        return true;
    }

    public override bool Click(Hit hit, int index, SKPoint p, bool right)
    {
        var w = _w;
        switch (hit)
        {
            case Hit.WebTile:
                if (w == null || index >= w.Sites.Count) { Feed.WebDo(h => h.Web?.AddFromClipboard()); return true; }
                string url = w.Sites[index].Url;
                Feed.WebDo(h =>
                {
                    if (h.Web is not { } web || h.Window is not { } win) return;
                    var s = web._sites.Find(x => x.Url == url);
                    if (s != null) _ = web.Show(win, s);
                });
                return true;
            case Hit.WebUnpin:
                if (w == null || index >= w.Sites.Count) return true;
                string u2 = w.Sites[index].Url;
                Feed.WebDo(h =>
                {
                    if (h.Web is not { } web) return;
                    web.Close(u2);
                    web._sites.RemoveAll(x => x.Url == u2);
                    web.Save();
                });
                return true;
            case Hit.WebHide:
                Feed.WebDo(h =>
                {
                    if (h.Web is not { } web || web._drawer is not { } d) return;
                    if (d.IsVisible && d.WindowState != System.Windows.WindowState.Minimized) d.Hide();
                    else if (h.Window is { } win && d.Current is string cur && web._sites.Find(x => x.Url == cur) is { } s) _ = web.Show(win, s);
                    else if (h.Window is { } win2) d.ShowUnder(win2);
                });
                return true;
            case Hit.WebStop:
                if (w?.Current is string cu) Feed.WebDo(h => h.Web?.Close(cu));
                return true;
        }
        return false;
    }
}
