// The Files (Shelf) tab, ported from NotchPixel (docs/notchpixel-tabs-notifications.md section 2):
// the "Shelf · N files" header with clear / select buttons and selection mode, the dashed empty state
// with its three doodles and bobbing arrow, and the strip of 64 px tiles (image thumbnails, video,
// vinyl, folder and document renderers) that lift on hover, with remove badges, checkboxes, the 18 px
// edge fades, round arrows and a 14/s glide. Click opens a file; Ctrl+click (or select mode) selects.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SkiaSharp;
using static Pcc.App.Island2.NpTabKit;

namespace Pcc.App.Island2;

sealed class ShelfTab : Tab
{
    public ShelfTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Shelf;
    public override float Height => 156;

    const float Pitch = 76;
    float _scroll, _offset = float.NaN;
    bool _selecting, _forPhone;   // _forPhone: picking files to send to your phone
    readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    ShelfSnap[] _items = [];
    int _visible = 4;
    readonly List<(SKRect, int)> _badges = new();

    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    static bool CtrlDown => (GetKeyState(0x11) & 0x8000) != 0;

    public override void Draw(SKCanvas c, SKRect R, float a)
    {
        _items = Feed.Shelf;
        _selected.RemoveWhere(p => Array.FindIndex(_items, i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase)) < 0);
        if (_items.Length < 1) _selecting = false;
        var area = new SKRect(R.Left + 16, R.Top + 26, R.Right - 16, R.Bottom - 12);
        float headY = area.Top + 11;
        var strip = new SKRect(area.Left, area.Top + 30, area.Right, area.Bottom);
        int count = _items.Length;

        if (_selecting) SelectHeader(c, area, headY, count, a);
        else
        {
            float x = area.Right;
            if (count > 0) x = K.IconButton(c, x - 24, headY, "Trash", Hit.ShelfClear, a) - 2;
            if (count > 1) x = K.IconButton(c, x - 24, headY, "ListChecks", Hit.ShelfSelect, a) - 2;
            if (count > 0) { x -= K.Measure(K.Caption, "To phone") + 38 + 4; K.PillButton(c, x, headY, "To phone", "Smartphone", false, Hit.ShelfToPhone, a); x -= 2; }
            string note = Feed.ShelfNote;
            float subX = area.Left + 2 + K.Measure(K.Body, "Shelf") + 6 + K.Measure(K.Caption, "· ");
            string sub = note.Length > 0 ? note : count == 0 ? "" : count == 1 ? "1 file" : $"{count} files";
            TitleAndSub(c, "Shelf", K.Ellipsize(sub, K.Caption, MathF.Max(0, x - 8 - subX)), area.Left + 2, headY + 5, a);
        }

        if (count == 0) { Empty(c, strip, a); return; }

        _visible = Math.Max(1, (int)((strip.Width + 12) / Pitch));
        float target = Math.Clamp(float.IsNaN(_scroll) ? 0 : _scroll, 0, Math.Max(0, count - _visible));
        _scroll = target;
        K.Glide(ref _offset, target * Pitch);
        float offset = _offset;
        bool canRight = count * Pitch - offset > strip.Width + 1;
        var clip = new SKRect(strip.Left - 4, strip.Top - 8, strip.Right + 4, strip.Bottom + 2);
        c.Save();
        c.ClipRect(clip);
        c.SaveLayer(clip, null);
        _badges.Clear();
        for (int i = 0; i < count; i++)
        {
            float x = strip.Left + 4 + i * Pitch - offset;
            if (x > strip.Right || x + 64 < strip.Left) continue;
            bool? sel = _selecting ? _selected.Contains(_items[i].Path) : null;
            Item(c, SKRect.Create(x, strip.Top + 2, 64, strip.Height - 2), clip, _items[i], i, sel, a);
        }
        foreach (var (r, i) in _badges) K.AddHit(Hit.ShelfRemove, r, i);
        HFade(c, clip, offset > 1, canRight);
        c.Restore();
        c.Restore();
        K.StripArrows(c, new SKRect(strip.Left, strip.Top, strip.Right, strip.Top + 64), offset > 1, canRight, a);
    }

    void TitleAndSub(SKCanvas c, string title, string sub, float x, float y, float a)
    {
        K.Text(c, title, x, y, SKTextAlign.Left, K.Body, Kit.T(240, a));
        if (sub.Length > 0) K.Text(c, "· " + sub, x + K.Measure(K.Body, title) + 6, y, SKTextAlign.Left, K.Caption, Kit.T(115, a));
    }

    void SelectHeader(SKCanvas c, SKRect area, float headY, int count, float a)
    {
        int n = _selected.Count;
        float x;
        if (_forPhone)
        {
            // Picking files for your phone: Send (primary) and Cancel.
            string send = n == 0 ? "Send" : $"Send {n}";
            x = area.Right - (K.Measure(K.Caption, send) + 38);
            K.PillButton(c, x, headY, send, "Smartphone", n > 0, Hit.ShelfToPhone, a);
            x -= K.Measure(K.Caption, "Cancel") + 22 + 6;
            K.PillButton(c, x, headY, "Cancel", null, false, Hit.ShelfSelect, a);
            float sx = area.Left + 2 + K.Measure(K.Body, "Shelf") + 6 + K.Measure(K.Caption, "· ");
            string hint = Feed.ShelfNote is { Length: > 0 } nt ? nt : n == 0 ? "Pick what goes to your phone" : $"{n} picked";
            TitleAndSub(c, "Shelf", K.Ellipsize(hint, K.Caption, MathF.Max(0, x - 8 - sx)), area.Left + 2, headY + 5, a);
            return;
        }
        x = area.Right - (K.Measure(K.Caption, "Done") + 22);
        K.PillButton(c, x, headY, "Done", null, true, Hit.ShelfSelect, a);
        string t = n == count ? "None" : "All";
        x -= K.Measure(K.Caption, t) + 22 + 6;
        K.PillButton(c, x, headY, t, null, false, Hit.ShelfSelectAll, a);
        x -= 4;
        if (n > 0) x = K.IconButton(c, x - 24, headY, "Trash", Hit.ShelfClear, a) - 2;
        if (n > 0) x = K.IconButton(c, x - 24, headY, "Smartphone", Hit.ShelfToPhone, a) - 2;
        float subX = area.Left + 2 + K.Measure(K.Body, "Shelf") + 6 + K.Measure(K.Caption, "· ");
        string sub = Feed.ShelfNote is { Length: > 0 } note ? note : n == 0 ? (_forPhone ? "Pick what goes to your phone" : "Click files to select") : $"{n} selected";
        TitleAndSub(c, "Shelf", K.Ellipsize(sub, K.Caption, MathF.Max(0, x - 8 - subX)), area.Left + 2, headY + 5, a);
    }

    void Empty(SKCanvas c, SKRect strip, float a)
    {
        var r = strip; r.Inflate(-2, -2);
        var col = Kit.Ink;
        using (var dash = SKPathEffect.CreateDash(new[] { 6f, 5f }, 0))
        {
            K.StrokeP.PathEffect = dash; K.StrokeP.StrokeWidth = 1.4f; K.StrokeP.Color = Kit.A(col, 64 * a);
            c.DrawRoundRect(r, K.R(16), K.R(16), K.StrokeP);
            K.StrokeP.PathEffect = null;
        }
        float cx = r.Left + 70, cy = r.MidY + 2;
        Doodle(c, cx - 26, cy, -12, 0, a);
        Doodle(c, cx, cy - 2, 0, 1, a);
        Doodle(c, cx + 26, cy, 12, 2, a);
        float bob = 3 * MathF.Sin((float)K.Now * 3);
        K.Animating = true;
        float tx = r.Left + 128;
        K.Icon(c, "Download", tx + 10, r.MidY - 16 + bob, 18, Kit.A(col, 160 * a));
        K.Text(c, "Drop files here", tx, r.MidY + 8, SKTextAlign.Left, K.Body, Kit.T(230, a));
        K.Text(c, K.Ellipsize("They wait here until you need them", K.Caption, r.Right - 10 - tx), tx, r.MidY + 23, SKTextAlign.Left, K.Caption, Kit.T(128, a));
    }

    readonly SKPath _p = new();
    void Doodle(SKCanvas c, float x, float y, float rot, int kind, float a)
    {
        c.Save();
        c.RotateDegrees(rot, x, y);
        K.StrokeP.StrokeWidth = 1.2f; K.StrokeP.Color = Kit.T(42, a);
        switch (kind)
        {
            case 0:
                c.DrawRoundRect(SKRect.Create(x - 16, y - 20, 32, 38), 3, 3, K.StrokeP);
                c.DrawRect(SKRect.Create(x - 12, y - 16, 24, 24), K.StrokeP);
                break;
            case 1:
                _p.Reset();
                _p.MoveTo(x - 14, y - 20); _p.LineTo(x + 6, y - 20); _p.LineTo(x + 14, y - 12); _p.LineTo(x + 14, y + 18); _p.LineTo(x - 14, y + 18); _p.Close();
                c.DrawPath(_p, K.StrokeP);
                break;
            default:
                _p.Reset();
                _p.MoveTo(x - 17, y - 12); _p.LineTo(x - 5, y - 12); _p.LineTo(x - 1, y - 8); _p.LineTo(x + 17, y - 8); _p.LineTo(x + 17, y + 14); _p.LineTo(x - 17, y + 14); _p.Close();
                c.DrawPath(_p, K.StrokeP);
                break;
        }
        c.Restore();
    }

    void Item(SKCanvas c, SKRect r, SKRect clip, ShelfSnap item, int i, bool? selected, float a)
    {
        var tile = SKRect.Create(r.Left, r.Top, 64, 64);
        var badgeZone = SKRect.Intersect(new SKRect(tile.Right - 12 - 4.5f, tile.Top - 7 - 3 - 4.5f, tile.Right - 12 + 19 + 4.5f, tile.Top - 7 + 19 + 4.5f), clip);
        bool overBadge = selected == null && K.In(badgeZone);
        bool hover = overBadge || K.In(r);
        float hv = K.Hover(Hit.ShelfItem, hover, i), pr = K.Press(Hit.ShelfItem, K.Held(Hit.ShelfItem, r, i), i);
        K.AddHit(Hit.ShelfItem, r, i);
        float s = 1 + 0.05f * hv - 0.05f * pr;
        if (selected == true)
        {
            var o = tile; o.Inflate(3, 3);
            K.Round(c, o, 12, Kit.A(Kit.Accent, 46 * a));
            var o2 = o; o2.Inflate(-0.75f, -0.75f);
            K.StrokeP.StrokeWidth = 1.5f; K.StrokeP.Color = Kit.A(Kit.Accent, 208 * a);
            c.DrawRoundRect(o2, K.R(11.25f), K.R(11.25f), K.StrokeP);
        }
        c.Save();
        c.Translate(0, -3 * hv);
        c.Scale(s, s, tile.MidX, tile.MidY);
        var kind = KindOf(item.Ext, item.IsFolder);
        var thumb = item.IsFolder ? null : Feed.Thumbnail(item.Path);
        if (item.IsFolder) Folder(c, tile, a, hv);
        else if (kind == FileKind.Image && thumb != null) ImageTile(c, tile, thumb, a, hv);
        else if (kind == FileKind.Video) VideoTile(c, tile, thumb, a, hv);
        else if (kind == FileKind.Music) Vinyl(c, tile, item, a, hv);
        else Document(c, tile, item, thumb, a, hv);
        c.Restore();
        K.Text(c, K.EllipsizeKeepExt(item.Name, K.Caption, r.Width + 6), r.MidX, tile.Bottom + 15, SKTextAlign.Center, K.Caption, Kit.T((int)(200 + 55 * hv), a));
        if (selected != null) Checkbox(c, new SKPoint(tile.Left + 5, tile.Top + 5), selected.Value, hv, a);
        else if (hover || hv > 0.02f)
        {
            var b = SKRect.Create(tile.Right - 12, tile.Top - 7 - 3 * hv, 19, 19);
            float bh = K.Hover(Hit.ShelfRemove, overBadge, i), bp = K.Press(Hit.ShelfRemove, K.Held(Hit.ShelfRemove, badgeZone, i), i);
            c.Save();
            float bs = 1 - 0.12f * bp; c.Scale(bs, bs, b.MidX, b.MidY);
            var ob = b; ob.Inflate(1.5f, 1.5f);
            K.FillP.Color = Kit.A(Kit.Fill, 255 * a); c.DrawOval(ob, K.FillP);
            K.FillP.Color = Kit.Wh((int)(51 + 45 * bh), a); c.DrawOval(b, K.FillP);
            K.XGlyph(c, b.MidX, b.MidY, 2.5f, Kit.T((int)(240 * MathF.Max(hv, 0.5f)), a));
            c.Restore();
            if (!badgeZone.IsEmpty) _badges.Add((badgeZone, i));
        }
    }

    void Checkbox(SKCanvas c, SKPoint p, bool on, float hv, float a)
    {
        K.Circle(c, p.X, p.Y, 10, Kit.A(Kit.Fill, 255 * a));
        if (on)
        {
            K.Circle(c, p.X, p.Y, 8.5f, Kit.A(Kit.Accent, 255 * a));
            K.Icon(c, "Check", p.X, p.Y, 11, Kit.A(Kit.Dark, 255 * a));
        }
        else
        {
            K.Circle(c, p.X, p.Y, 8.5f, Kit.Wh((int)(20 + 28 * hv), a));
            K.StrokeP.StrokeWidth = 1.4f; K.StrokeP.Color = Kit.T((int)(160 + 80 * hv), a);
            c.DrawCircle(p, 7.8f, K.StrokeP);
        }
    }

    // ---------- tile renderers ----------
    readonly SKPaint _img = new() { IsAntialias = true };

    void ImageTile(SKCanvas c, SKRect tile, SKImage img, float a, float hv)
    {
        var t = tile; t.Inflate(-1, -1);
        K.Shadow(c, t, 9, a, hv);
        c.Save();
        c.ClipRoundRect(new SKRoundRect(t, K.R(9)), SKClipOperation.Intersect, true);
        K.Cover(c, img, t, a);
        c.Restore();
        K.Hairline(c, t, 9, a);
    }

    void VideoTile(SKCanvas c, SKRect tile, SKImage? img, float a, float hv)
    {
        var t = tile; t.Inflate(-1, -1);
        K.Shadow(c, t, 9, a, hv);
        if (img != null)
        {
            c.Save(); c.ClipRoundRect(new SKRoundRect(t, K.R(9)), SKClipOperation.Intersect, true); K.Cover(c, img, t, a); c.Restore();
        }
        else
        {
            K.FillP.Shader = SKShader.CreateLinearGradient(new SKPoint(t.Left, t.Top), new SKPoint(t.Right, t.Bottom),
                new[] { new SKColor(94, 92, 230, (byte)(255 * a)), new SKColor(10, 132, 255, (byte)(255 * a)) }, null, SKShaderTileMode.Clamp);
            K.FillP.Color = SKColors.White;
            c.DrawRoundRect(t, K.R(9), K.R(9), K.FillP);
            K.FillP.Shader = null;
        }
        K.Hairline(c, t, 9, a);
        float x = t.Left + 11, y = t.Bottom - 11;
        K.Circle(c, x, y, 8, new SKColor(0, 0, 0, (byte)(153 * a)));
        K.Icon(c, "Play", x + 0.8f, y, 8, Kit.Wh(255, a), fill: true);
    }

    void Vinyl(SKCanvas c, SKRect tile, ShelfSnap item, float a, float hv)
    {
        float rad = tile.Width / 2 - 4, cx = tile.MidX, cy = tile.MidY;
        K.Shadow(c, SKRect.Create(cx - rad, cy - rad, 2 * rad, 2 * rad), rad, a, hv);
        K.Circle(c, cx, cy, rad, new SKColor(16, 16, 18, (byte)(255 * a)));
        K.StrokeP.StrokeWidth = 0.8f; K.StrokeP.Color = Kit.Wh(28, a);
        for (int k = 1; k <= 4; k++) c.DrawCircle(cx, cy, rad - 3 - k * 3.2f, K.StrokeP);
        K.FillP.Shader = SKShader.CreateSweepGradient(new SKPoint(cx, cy),
            new[] { SKColors.Transparent, Kit.Wh(48, a), SKColors.Transparent, Kit.Wh(32, a), SKColors.Transparent }, new[] { 0, 0.15f, 0.3f, 0.65f, 0.8f });
        K.FillP.Color = SKColors.White;
        c.DrawCircle(cx, cy, rad - 2, K.FillP);
        K.FillP.Shader = null;
        K.Circle(c, cx, cy, rad * 0.36f, Kit.A(ExtColor(item.Ext, false).From, 255 * a));
        K.Circle(c, cx, cy, 1.8f, new SKColor(0, 0, 0, (byte)(255 * a)));
    }

    void Folder(SKCanvas c, SKRect tile, float a, float hv)
    {
        var b = new SKRect(tile.Left + 2, tile.Top + 12, tile.Right - 2, tile.Bottom - 6);
        K.Shadow(c, b, 7, a, hv);
        K.FillP.Color = new SKColor(232, 152, 26, (byte)(255 * a));
        c.DrawRoundRect(new SKRect(b.Left, b.Top - 6, b.Left + 26, b.Top + 10), 4, 4, K.FillP);
        c.DrawRoundRect(new SKRect(b.Left, b.Top - 1, b.Right, b.Bottom), 7, 7, K.FillP);
        var front = new SKRect(b.Left, b.Top + 7, b.Right, b.Bottom);
        K.FillP.Shader = SKShader.CreateLinearGradient(new SKPoint(0, front.Top), new SKPoint(0, front.Bottom),
            new[] { new SKColor(255, 208, 92, (byte)(255 * a)), new SKColor(255, 176, 46, (byte)(255 * a)) }, null, SKShaderTileMode.Clamp);
        K.FillP.Color = SKColors.White;
        c.DrawRoundRect(front, 7, 7, K.FillP);
        K.FillP.Shader = null;
    }

    readonly SKPath _page = new();
    void Document(SKCanvas c, SKRect tile, ShelfSnap item, SKImage? thumb, float a, float hv)
    {
        var d = new SKRect(tile.Left + 7, tile.Top, tile.Right - 7, tile.Bottom);
        var (from, _) = ExtColor(item.Ext, false);
        _page.Reset();
        _page.MoveTo(d.Left + 4, d.Top); _page.LineTo(d.Right - 12, d.Top); _page.LineTo(d.Right, d.Top + 12);
        _page.LineTo(d.Right, d.Bottom - 4); _page.QuadTo(d.Right, d.Bottom, d.Right - 4, d.Bottom);
        _page.LineTo(d.Left + 4, d.Bottom); _page.QuadTo(d.Left, d.Bottom, d.Left, d.Bottom - 4);
        _page.LineTo(d.Left, d.Top + 4); _page.QuadTo(d.Left, d.Top, d.Left + 4, d.Top); _page.Close();
        K.Shadow(c, d, 4, a, hv);
        if (thumb == null)
        {
            K.FillP.Color = new SKColor(242, 240, 234, (byte)(255 * a)); c.DrawPath(_page, K.FillP);
            K.FillP.Color = Kit.A(from, 56 * a); c.DrawPath(_page, K.FillP);
            for (int k = 0; k < 3; k++)
                K.Round(c, SKRect.Create(d.Left + 6, d.Top + 9 + k * 6, (k == 2 ? 0.55f : 0.8f) * (d.Width - 12), 2.5f), 1.2f, new SKColor(0, 0, 0, (byte)(34 * a)));
        }
        else
        {
            c.Save(); c.ClipPath(_page, SKClipOperation.Intersect, true); K.Cover(c, thumb, d, a); c.Restore();
        }
        _page.Reset();
        _page.MoveTo(d.Right - 12, d.Top); _page.LineTo(d.Right, d.Top + 12); _page.LineTo(d.Right - 12, d.Top + 12); _page.Close();
        K.FillP.Color = Kit.A(Mix(from, SKColors.White, 0.35f), 255 * a); c.DrawPath(_page, K.FillP);
        string ext = item.Ext.ToUpperInvariant();
        if (ext.Length > 4) ext = ext[..4];
        if (ext.Length > 0)
        {
            var br = SKRect.Create(d.Left + 4, d.Bottom - 20, d.Width - 8, 14);
            K.Round(c, br, 4, Kit.A(from, 255 * a));
            K.Text(c, ext, br.MidX, br.Bottom - 3.5f, SKTextAlign.Center, K.Mono, Kit.Wh(255, a));
        }
    }

    // ---------- input ----------
    public override bool Wheel(float notches, bool horizontal)
    {
        int count = _items.Length;
        if (count <= _visible) return false;
        _scroll = Math.Clamp(_scroll + (horizontal ? -notches : notches), 0, count - _visible);
        K.Animating = true;
        return true;
    }

    public override bool Click(Hit hit, int i, SKPoint p, bool right)
    {
        var item = i >= 0 && i < _items.Length ? _items[i] : null;
        switch (hit)
        {
            case Hit.ShelfItem:
                if (item == null) return true;
                if (_selecting || CtrlDown)
                {
                    if (!_selected.Remove(item.Path)) _selected.Add(item.Path);
                    if (!_selecting && _selected.Count > 0) _selecting = true;
                }
                else Feed.Do(Feed.ShelfOpen, item.Path);
                return true;
            case Hit.ShelfRemove:
                if (item != null) Feed.Do(Feed.ShelfRemove, new[] { item.Path });
                return true;
            case Hit.ShelfClear:
                if (_selecting) { if (_selected.Count > 0) Feed.Do(Feed.ShelfRemove, new List<string>(_selected).ToArray()); _selected.Clear(); }
                else Feed.Do(Feed.ShelfClearAll);
                return true;
            case Hit.ShelfSelect:
                _selecting = !_selecting; _selected.Clear(); _forPhone = false;
                return true;
            case Hit.ShelfToPhone:
                // One file: send it. Several: pick them first (the phone button shows once some are picked).
                if (_selecting) { if (_selected.Count == 0) return true; Feed.Do(Feed.ShelfToPhone, new List<string>(_selected).ToArray()); _selected.Clear(); _selecting = false; _forPhone = false; }
                else if (_items.Length == 1) Feed.Do(Feed.ShelfToPhone, new[] { _items[0].Path });
                else if (_items.Length > 1) { _selecting = true; _forPhone = true; _selected.Clear(); }
                return true;
            case Hit.ShelfSelectAll:
                if (_selected.Count == _items.Length) _selected.Clear();
                else foreach (var it in _items) _selected.Add(it.Path);
                return true;
            case Hit.StripPrevious:
                _scroll = Math.Clamp(_scroll - 2, 0, Math.Max(0, _items.Length - _visible)); return true;
            case Hit.StripNext:
                _scroll = Math.Clamp(_scroll + 2, 0, Math.Max(0, _items.Length - _visible)); return true;
        }
        return false;
    }
}
