// The Notifications tab, ported from NotchPixel (docs/notchpixel-tabs-notifications.md section 1):
// cards grouped into stacks per app (ghost cards peeking below, previous / next on hover, the 0.22 s
// swap slide, fan out with "Show less"), the "new" dot, the open overlay on the icon, the remove X,
// click-to-expand detail cards with an Open pill, the glide scroll with 14 px edge fades and the
// hover-widening scrollbar (drag, page clicks), the footer count with "Clear all", and the empty state.
// Also the collapsed banner (section 4) as DrawBanner, for the shell to use later.
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class NotificationsTab : Tab
{
    public NotificationsTab(Kit kit, IslandFeed feed) : base(kit, feed) { _lastDrawWall = DateTimeOffset.Now; }
    public override Panel Id => Panel.Notifications;
    public override float Height => 232;

    static readonly SKColor[] Palette =
    {
        new(10, 132, 255), new(48, 209, 88), new(255, 159, 10), new(191, 90, 242),
        new(255, 55, 95), new(100, 210, 255), new(255, 214, 10), new(94, 92, 230),
    };

    record struct Row(int Index, int Extra, int Front, string Key, bool IsHeader);
    sealed record Detail(List<string> Title, List<string> Body, float Height);

    // state
    float _scroll, _offset = float.NaN, _hWheel;
    long? _open, _reveal;
    readonly Dictionary<string, int> _fronts = new();
    readonly HashSet<string> _expanded = new();
    readonly Dictionary<long, float> _heights = new();
    readonly Dictionary<string, (long Id, int Front, double Start, int Dir)> _swaps = new();
    DateTimeOffset _seenBefore = DateTimeOffset.Now, _lastDrawWall;
    double _lastDraw = -10;

    // this frame (for clicks)
    NoticeSnap[] _n = [];
    readonly List<Row> _rows = new();
    readonly HashSet<int> _truncated = new(), _stacked = new();
    readonly List<(SKRect Rect, string Key, int Count)> _stackRects = new();
    float _maxScroll, _viewport;
    SKRect _track;
    float _thumbY, _thumbH;
    float _pressY, _startScroll;
    bool _sbMoved;

    static float Clamp(float v, float max) => float.IsNaN(v) ? 0 : Math.Clamp(v, 0, MathF.Max(0, max));

    // ---------- grouping (core/O/Ot.cs) ----------
    void Group()
    {
        _rows.Clear();
        var order = new List<string>();
        var members = new Dictionary<string, List<int>>();
        for (int i = 0; i < _n.Length; i++)
        {
            string key = _n[i].GroupKey;
            if (!members.TryGetValue(key, out var l)) { members[key] = l = new List<int>(); order.Add(key); }
            l.Add(i);
        }
        foreach (var key in order)
        {
            var m = members[key];
            int n = m.Count;
            if (n == 1) { _rows.Add(new Row(m[0], 0, 0, key, false)); continue; }
            if (_expanded.Contains(key))
            {
                _rows.Add(new Row(m[0], n, 0, key, true));
                foreach (var i in m) _rows.Add(new Row(i, 0, 0, key, false));
                continue;
            }
            _fronts.TryGetValue(key, out var f);
            int front = ((f % n) + n) % n;
            _rows.Add(new Row(m[front], n - 1, front, key, false));
        }
    }

    static List<string> BodyLines(NoticeSnap c)
    {
        var list = new List<string>();
        foreach (var p in c.Body.Split(new[] { '\r', '\n', (char)0x2028, (char)0x2029 }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = p.Trim();
            if (t.Length == 0) continue;
            if (t.Length > 1000) t = t[..1000] + "…";
            list.Add(t);
            if (list.Count == 24) break;
        }
        return list;
    }

    Detail Measure(NoticeSnap c, float W, float VH)
    {
        string time = NpTabKit.Ago(c.Time);
        float titleW = (W - 56) - K.Measure(K.Mono, time) - 10, bodyW = (W - 56) - 26;
        var title = K.WrapGreedy(c.TitleOf, K.Body, titleW, 2);
        int tl = Math.Max(1, title.Count);
        int maxBody = Math.Clamp((int)((VH - (18 + 16 * (tl - 1)) - 6 - 20 - 8) / 15), 1, 6);
        var body = new List<string>();
        bool overflow = false;
        foreach (var para in BodyLines(c))
        {
            if (body.Count == maxBody) { overflow = true; break; }
            body.AddRange(K.WrapGreedy(para, K.Caption, bodyW, maxBody - body.Count));
        }
        if (overflow && body.Count > 0 && !body[^1].EndsWith('…')) body[^1] = K.Ellipsize(body[^1] + "…", K.Caption, bodyW);
        float h = MathF.Max(44, 18 + 16 * (tl - 1) + 15 * body.Count + 6 + 20 + 8);
        return new Detail(title, body, h);
    }

    // ---------- draw ----------
    public override void Draw(SKCanvas c, SKRect R, float a)
    {
        if (K.Now - _lastDraw > 0.5)
        {
            _seenBefore = _lastDrawWall;
            _heights.Clear(); _swaps.Clear();
            Feed.Do(Feed.NoticesSeen);
        }
        _lastDraw = K.Now; _lastDrawWall = DateTimeOffset.Now;

        _n = Feed.Notices;
        _truncated.Clear(); _stacked.Clear(); _stackRects.Clear(); _rows.Clear();
        _maxScroll = 0;
        var content = new SKRect(R.Left + 16, R.Top + 28, R.Right - 16, R.Bottom - 12);
        var list = new SKRect(content.Left, content.Top, content.Right, content.Bottom - 22);
        var clip = new SKRect(list.Left - 4, list.Top - 2, list.Right + 4, list.Bottom + 3);
        _viewport = list.Height;

        if (_n.Length == 0)
        {
            _open = null;
            K.Icon(c, "Bell", content.MidX, content.MidY - 26, 22, Kit.T(128, a));
            K.Text(c, "Nothing yet", content.MidX, content.MidY + 4, SKTextAlign.Center, K.Body, Kit.T(216, a));
            K.Text(c, "What the island says lands here. Click one to open it.", content.MidX, content.MidY + 20, SKTextAlign.Center, K.Caption, Kit.T(128, a));
            return;
        }
        if (_open is { } oid && Array.FindIndex(_n, x => x.Id == oid) < 0) _open = null;

        Group();
        int count = _rows.Count;
        var h = new float[count]; var target = new float[count]; var y = new float[count];
        Detail? detail = null;
        float sum = 0, raw = 0;
        for (int i = 0; i < count; i++)
        {
            var row = _rows[i];
            float t;
            if (row.IsHeader) t = 22;
            else
            {
                var e = _n[row.Index];
                if (_open == e.Id) { detail = Measure(e, list.Width, list.Height); t = detail.Height; }
                else t = 44;
            }
            target[i] = t;
            float hh = t;
            if (!row.IsHeader)
            {
                long id = _n[row.Index].Id;
                if (_heights.TryGetValue(id, out var prev))
                {
                    hh = prev + (t - prev) * (1 - MathF.Exp(-16 * K.Dt));
                    if (MathF.Abs(hh - t) <= 0.25f) hh = t; else K.Animating = true;
                }
                _heights[id] = hh;
            }
            h[i] = hh;
            float peek = row.IsHeader ? 0 : row.Extra <= 0 ? 0 : row.Extra == 1 ? 4 : 7;
            float adv = row.IsHeader ? 29 : hh + peek + 7;
            float advRaw = row.IsHeader ? 29 : t + peek + 7;
            y[i] = sum;
            sum += adv; raw += advRaw;
        }
        float contentH = sum - 7, contentRaw = raw - 7;
        _maxScroll = MathF.Max(0, contentRaw - _viewport);
        bool scrollable = _maxScroll > 0.5f;

        // Reveal a card that was just expanded.
        if (_reveal is { } rid)
        {
            for (int i = 0; i < count; i++)
            {
                if (_rows[i].IsHeader || _n[_rows[i].Index].Id != rid) continue;
                float top = 0;
                for (int j = 0; j < i; j++) top += _rows[j].IsHeader ? 29 : target[j] + (_rows[j].Extra <= 0 ? 0 : _rows[j].Extra == 1 ? 4 : 7) + 7;
                float cur = Clamp(_scroll, _maxScroll);
                if (target[i] > _viewport || top < cur) _scroll = top;
                else if (top + target[i] > cur + _viewport) _scroll = top + target[i] - _viewport;
                _scroll = Clamp(_scroll, _maxScroll);
                break;
            }
            _reveal = null;
        }

        bool dragging = K.PointerDown && K.Pressed is (Hit.NoticeScrollbar, _);
        var trk = new SKRect(list.Right + 5, list.Top + 4, list.Right + 8, list.Bottom - 4);
        float thumbH = Math.Clamp(trk.Height * _viewport / MathF.Max(1, contentRaw), MathF.Min(18, trk.Height), trk.Height);
        if (dragging && scrollable && K.Pointer is { } pp)
        {
            float dy = pp.Y - _pressY;
            if (MathF.Abs(dy) > 2) _sbMoved = true;
            if (_sbMoved) _scroll = Clamp(_startScroll + dy * _maxScroll / MathF.Max(1, trk.Height - thumbH), _maxScroll);
        }
        float tgt = Clamp(_scroll, _maxScroll);
        _scroll = tgt;
        if (dragging) _offset = tgt; else K.Glide(ref _offset, tgt);
        float offset = _offset;

        c.Save();
        c.ClipRect(clip);
        if (scrollable) c.SaveLayer(clip, null);
        for (int i = 0; i < count; i++)
        {
            float top = list.Top + y[i] - offset;
            if (top > clip.Bottom || top + h[i] + 8 < clip.Top) continue;
            var r = SKRect.Create(list.Left, top, list.Width, h[i]);
            var row = _rows[i];
            var e = _n[row.Index];
            if (row.IsHeader) { GroupHeader(c, r, list, e, row.Index, row.Extra, a); continue; }
            float slide = 0, fade = 1;
            if (row.Extra > 0) (slide, fade) = StackSwap(row.Key, e, row.Front, row.Extra + 1);
            if (slide != 0) { c.Save(); c.Translate(slide, 0); }
            Card(c, r, list, e, row.Index, row.Extra, a * fade, _open == e.Id ? detail : null, row.Front, row.Key);
            if (slide != 0) c.Restore();
        }
        if (scrollable) { NpTabKit.VFade(c, clip, offset > 1, offset < _maxScroll - 1); c.Restore(); }
        c.Restore();

        if (scrollable) Scrollbar(c, list, trk, thumbH, offset, contentRaw, dragging, a);
        Footer(c, R, content, y, h, offset, scrollable, a);
    }

    (float, float) StackSwap(string key, NoticeSnap e, int front, int n)
    {
        if (!_swaps.TryGetValue(key, out var s)) { _swaps[key] = (e.Id, front, -10, 1); return (0, 1); }
        if (s.Id != e.Id)
        {
            int dir = front == (s.Front + 1) % n ? 1 : front == (s.Front - 1 + n) % n ? -1 : 1;
            s = (e.Id, front, K.Now, dir);
            _swaps[key] = s;
        }
        float p = Math.Clamp((float)((K.Now - s.Start) / 0.22), 0, 1);
        if (p >= 1) return (0, 1);
        K.Animating = true;
        float q = 1 - p, ease = 1 - q * q * q;
        return (s.Dir * 18 * (1 - ease), 0.35f + 0.65f * ease);
    }

    void Card(SKCanvas c, SKRect r, SKRect list, NoticeSnap e, int idx, int extra, float a, Detail? detail, int front, string key)
    {
        if (extra > 0) _stacked.Add(idx);
        var vis = SKRect.Intersect(r, list);
        bool hover = !vis.IsEmpty && K.In(vis);
        float hv = K.Hover(Hit.NoticeItem, hover, idx);

        if (extra > 0)
        {
            K.Round(c, new SKRect(r.Left + 8, r.Bottom - 8, r.Right - 8, r.Bottom + 4), 10, Kit.Wh(10, a));
            if (extra > 1) K.Round(c, new SKRect(r.Left + 16, r.Bottom - 6, r.Right - 16, r.Bottom + 7), 9, Kit.Wh(10, a));
            if (!vis.IsEmpty) _stackRects.Add((new SKRect(r.Left, r.Top, r.Right, r.Bottom + 7), key, extra + 1));
        }

        var card = new SKRoundRect(r, K.R(14));
        K.FillP.Color = Kit.A(Kit.Fill, 255 * a); c.DrawRoundRect(card, K.FillP);
        K.FillP.Color = Kit.Wh((int)(20 + 10 * hv), a); c.DrawRoundRect(card, K.FillP);
        if (!vis.IsEmpty) K.AddHit(Hit.NoticeItem, vis, idx);
        c.Save();
        c.ClipRoundRect(card, SKClipOperation.Intersect, true);

        var icon = SKRect.Create(r.Left + 8, r.Top + 8, 28, 28);
        AppIcon(c, icon, e, a);
        if (e.CanOpen && !vis.IsEmpty) IconOpenOverlay(c, icon, list, idx, a);
        if (e.Time > _seenBefore)
        {
            K.Circle(c, icon.Right - 1, icon.Top + 1, 5.5f, Kit.A(Kit.Fill, 255 * a));
            K.Circle(c, icon.Right - 1, icon.Top + 1, 3.8f, Kit.A(Kit.Accent, 255 * a));
        }

        float timeX = r.Right - 10;
        string time = NpTabKit.Ago(e.Time);
        K.Text(c, time, timeX, r.Top + 17, SKTextAlign.Right, K.Mono, Kit.T(115, a));
        float textX = r.Left + 46, avail = r.Width - 46 - 10;
        float titleW = avail - K.Measure(K.Mono, time) - 10;
        float bodyW = avail - ((extra > 0 && detail == null) ? 62 : 26);

        if (detail != null) DrawDetail(c, r, textX, detail, e, idx, a, list);
        else
        {
            string title = e.TitleOf, body = e.BodyOf;
            bool trunc = K.Ellipsize(title, K.Body, titleW) != title || K.Ellipsize(body, K.Caption, bodyW) != body;
            if (trunc) { _truncated.Add(idx); bodyW -= 14; }
            K.Text(c, K.Ellipsize(title, K.Body, titleW), textX, r.Top + 18, SKTextAlign.Left, K.Body, Kit.T(240, a));
            K.Text(c, K.Ellipsize(body, K.Caption, bodyW), textX, r.Top + 33, SKTextAlign.Left, K.Caption, Kit.T(153, a));
            if (trunc && hv > 0.02f) K.Icon(c, "ChevronDown", textX + bodyW + 8, r.Top + 29, 12, Kit.T((int)(160 * hv), a));
        }
        c.Restore();

        if (extra > 0 && detail == null)
        {
            if (hv < 0.98f) K.Text(c, "+" + extra, timeX, r.Top + 32, SKTextAlign.Right, K.Mono, Kit.A(Kit.Accent, 230 * (1 - hv) * a));
            if (hover || hv > 0.02f) StackNav(c, r, list, idx, front, extra + 1, hv, a);
        }
        else if (hover || hv > 0.02f)
        {
            var b = SKRect.Create(timeX - 18, r.Top + 21, 18, 18);
            K.XGlyph(c, b.MidX, b.MidY, 2.6f, Kit.T((int)(176 * MathF.Max(hv, 0.4f)), a));
            var hb = b; hb.Inflate(3, 3); hb = SKRect.Intersect(hb, list);
            if (hover && !hb.IsEmpty) K.AddHit(Hit.NoticeRemove, hb, idx);
        }
    }

    static int Hash(string s) { int h = 17; unchecked { foreach (char ch in s) h = h * 31 + ch; } return h; }

    void AppIcon(SKCanvas c, SKRect rect, NoticeSnap e, float a)
    {
        if (e.Icon != null)
        {
            K.Round(c, rect, 8, Kit.Wh(20, a));
            var inset = rect; inset.Inflate(-3, -3);
            c.Save();
            c.ClipRoundRect(new SKRoundRect(inset, K.R(6)), SKClipOperation.Intersect, true);
            K.Cover(c, e.Icon, inset, a);
            c.Restore();
            return;
        }
        var col = Palette[(uint)Hash(e.AppName) % 8];
        K.FillP.Shader = SKShader.CreateLinearGradient(new SKPoint(rect.Left, rect.Top), new SKPoint(rect.Right, rect.Bottom),
            new[] { Kit.A(col, 255 * a), Kit.A(NpTabKit.Mix(col, SKColors.Black, 0.35f), 255 * a) }, null, SKShaderTileMode.Clamp);
        K.FillP.Color = SKColors.White;
        c.DrawRoundRect(rect, K.R(8), K.R(8), K.FillP);
        K.FillP.Shader = null;
        string ch = e.AppName.Length > 0 ? char.ToUpperInvariant(e.AppName[0]).ToString() : "•";
        K.Text(c, ch, rect.MidX, rect.MidY + 5, SKTextAlign.Center, K.Body, Kit.Wh(255, a));
    }

    void IconOpenOverlay(SKCanvas c, SKRect icon, SKRect list, int idx, float a)
    {
        var z = icon; z.Inflate(3, 3); z = SKRect.Intersect(z, list);
        float hv = K.Hover(Hit.NoticeIcon, !z.IsEmpty && K.In(z), idx);
        if (hv > 0.02f)
        {
            float pr = K.Press(Hit.NoticeIcon, K.Held(Hit.NoticeIcon, z, idx), idx);
            K.Round(c, icon, 8, new SKColor(0, 0, 0, (byte)Math.Clamp((128 + 32 * pr) * hv * a, 0, 255)));
            K.Icon(c, "ExternalLink", icon.MidX, icon.MidY, 14 - pr, Kit.T((int)(240 * hv), a));
        }
        if (!z.IsEmpty) K.AddHit(Hit.NoticeIcon, z, idx);
    }

    void DrawDetail(SKCanvas c, SKRect r, float textX, Detail d, NoticeSnap e, int idx, float a, SKRect list)
    {
        float y = r.Top + 18;
        foreach (var t in d.Title) { K.Text(c, t, textX, y, SKTextAlign.Left, K.Body, Kit.T(240, a)); y += 16; }
        y -= 1;
        foreach (var b in d.Body) { K.Text(c, b, textX, y, SKTextAlign.Left, K.Caption, Kit.T(184, a)); y += 15; }
        var bar = SKRect.Create(textX, r.Top + d.Height - 8 - 20, r.Right - 10 - textX, 20);
        float pillW = 0;
        if (e.CanOpen)
        {
            pillW = K.Measure(K.Caption, "Open") + 20;
            var p = new SKRect(bar.Right - pillW, bar.Top, bar.Right, bar.Bottom);
            var pv = SKRect.Intersect(p, list);
            float hv = K.Hover(Hit.NoticeOpen, !pv.IsEmpty && K.In(pv), idx);
            float pr = K.Press(Hit.NoticeOpen, K.Held(Hit.NoticeOpen, p, idx), idx);
            c.Save();
            float s = 1 - 0.04f * pr; c.Scale(s, s, p.MidX, p.MidY);
            K.Round(c, p, p.Height / 2, Kit.A(NpTabKit.Mix(Kit.Fill, Kit.White, 0.16f + 0.08f * hv), 255 * a));
            K.Text(c, "Open", p.MidX, p.MidY + 4, SKTextAlign.Center, K.Caption, Kit.T(255, a));
            c.Restore();
            if (!pv.IsEmpty) K.AddHit(Hit.NoticeOpen, pv, idx);
        }
        K.Icon(c, "ChevronUp", bar.Right - pillW - (e.CanOpen ? 14 : 6), bar.MidY, 12, Kit.T(128, a));
        K.Text(c, K.Ellipsize(e.AppName, K.Caption, bar.Width - pillW - 30), textX, bar.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(128, a));
    }

    void StackNav(SKCanvas c, SKRect r, SKRect list, int idx, int front, int count, float hvCard, float a)
    {
        float right = r.Right - 10, cy = r.Top + 29;
        string label = (front + 1) + "/" + count;
        var next = SKRect.Create(right - 16, cy - 9, 18, 18);
        var prev = SKRect.Create(next.Left - K.Measure(K.Mono, label) - 6 - 18, cy - 9, 18, 18);
        K.Text(c, label, next.Left - 3, cy + 4, SKTextAlign.Right, K.Mono, Kit.T(184, a * hvCard));
        foreach (var (rect, kind, icon) in new[] { (prev, Hit.NoticeStackPrevious, "ChevronLeft"), (next, Hit.NoticeStackNext, "ChevronRight") })
        {
            var z = rect; z.Inflate(2, 3); z = SKRect.Intersect(z, list);
            float hv = K.Hover(kind, !z.IsEmpty && K.In(z), idx);
            float pr = K.Press(kind, K.Held(kind, z, idx), idx);
            if (hv > 0.02f)
            {
                var o = rect; o.Inflate(-1 + pr, -1 + pr);
                K.FillP.Color = Kit.Wh((int)(26 * hv), hvCard); c.DrawOval(o, K.FillP);
            }
            K.Icon(c, icon, rect.MidX, rect.MidY, 13 - pr, Kit.T((int)(144 + 96 * hv), a * hvCard));
            if (!z.IsEmpty) K.AddHit(kind, z, idx);
        }
    }

    void GroupHeader(SKCanvas c, SKRect r, SKRect list, NoticeSnap e, int idx, int count, float a)
    {
        const string pillText = "Show less";
        var pill = new SKRect(r.Right - 10 - K.Measure(K.Caption, pillText) - 26, r.Top, r.Right - 2, r.Bottom);
        var pv = SKRect.Intersect(pill, list);
        float hv = K.Hover(Hit.NoticeStackCollapse, !pv.IsEmpty && K.In(pv), idx);
        float pr = K.Press(Hit.NoticeStackCollapse, K.Held(Hit.NoticeStackCollapse, pill, idx), idx);
        string label = (e.AppName.Length > 0 ? e.AppName : e.TitleOf) + " · " + count;
        K.Text(c, K.Ellipsize(label, K.Caption, pill.Left - r.Left - 12), r.Left + 6, r.MidY + 4, SKTextAlign.Left, K.Caption, Kit.T(160, a));
        c.Save();
        float s = 1 - 0.04f * pr; c.Scale(s, s, pill.MidX, pill.MidY);
        if (hv > 0.02f) { var o = pill; o.Inflate(-1, -1); K.Round(c, o, pill.Height / 2, Kit.Wh((int)(20 * hv), a)); }
        K.Text(c, pillText, pill.Right - 10 - 14, r.MidY + 4, SKTextAlign.Right, K.Caption, Kit.T((int)(176 + 64 * hv), a));
        K.Icon(c, "ChevronUp", pill.Right - 14, r.MidY, 12, Kit.T((int)(144 + 80 * hv), a));
        c.Restore();
        if (!pv.IsEmpty) K.AddHit(Hit.NoticeStackCollapse, pv, idx);
    }

    void Scrollbar(SKCanvas c, SKRect list, SKRect track, float thumbH, float offset, float content, bool dragging, float a)
    {
        var zone = new SKRect(list.Right + 1, list.Top, list.Right + 13, list.Bottom);
        float hv = K.Hover(Hit.NoticeScrollbar, dragging || K.In(zone));
        float thumbY = _maxScroll > 0 ? (track.Height - thumbH) * offset / _maxScroll : 0;
        float w = 3 + 2 * hv, x = track.MidX - w / 2;
        if (hv > 0.01f) K.FillP.Color = Kit.Wh((int)(18 * hv), a);
        if (hv > 0.01f) c.DrawRoundRect(SKRect.Create(x, track.Top, w, track.Height), w / 2, w / 2, K.FillP);
        K.FillP.Color = Kit.T((int)(69 + 85 * hv), a);
        c.DrawRoundRect(SKRect.Create(x, track.Top + thumbY, w, thumbH), w / 2, w / 2, K.FillP);
        K.AddHit(Hit.NoticeScrollbar, zone);
        _track = track; _thumbY = thumbY; _thumbH = thumbH;
    }

    void Footer(SKCanvas c, SKRect R, SKRect content, float[] y, float[] h, float offset, bool scrollable, float a)
    {
        string label;
        int total = _n.Length;
        if (scrollable)
        {
            var num = new int[_rows.Count];
            int k = 0;
            for (int i = 0; i < _rows.Count; i++) num[i] = _rows[i].IsHeader ? 0 : ++k;
            int fi = -1, li = -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                float top = y[i], bot = y[i] + h[i];
                float ov = MathF.Min(bot, offset + _viewport) - MathF.Max(top, offset);
                if (ov >= h[i] / 2) { if (fi < 0) fi = i; li = i; }
            }
            if (fi < 0) for (int i = 0; i < _rows.Count; i++) if (y[i] + h[i] > offset) { fi = li = i; break; }
            if (fi < 0) fi = li = 0;
            int first = num[fi];
            if (_rows[fi].IsHeader && fi + 1 < _rows.Count) first = num[fi + 1];
            int last = Math.Max(first, num[li]);
            label = $"{first}-{last} of {total}, scroll for more";
        }
        else
        {
            int fresh = 0;
            foreach (var e in _n) if (e.Time > _seenBefore) fresh++;
            label = total == 1 ? (fresh > 0 ? "1 notice · 1 new" : "1 notice") : fresh > 0 ? $"{total} notices · {fresh} new" : $"{total} notices";
        }
        float lw = label.Length > 0 ? K.Measure(K.Caption, label) : 0;
        float cw = K.Measure(K.Caption, "Clear all");
        float tot = lw + (lw > 0 ? 14 : 0) + cw;
        float x = content.MidX - tot / 2, by = R.Bottom - 8;
        if (lw > 0) { K.Text(c, label, x, by, SKTextAlign.Left, K.Caption, Kit.T(128, a)); x += lw + 14; }
        K.Text(c, "Clear all", x, by, SKTextAlign.Left, K.Caption, Kit.T(153, a));
        K.AddHit(Hit.NoticeClear, SKRect.Create(x - 8, R.Bottom - 20, cw + 16, 18));
    }

    // ---------- input ----------
    public override void Down(Hit hit, int index, SKPoint p)
    {
        if (hit != Hit.NoticeScrollbar) return;
        _pressY = p.Y; _startScroll = Clamp(_scroll, _maxScroll); _sbMoved = false;
    }

    public override bool Wheel(float notches, bool horizontal)
    {
        if (horizontal)
        {
            if (K.Pointer is not { } pt) return false;
            foreach (var (rect, key, n) in _stackRects)
            {
                if (!rect.Contains(pt)) continue;
                _hWheel += -notches;
                int steps = (int)_hWheel;
                if (steps != 0)
                {
                    _hWheel -= steps;
                    _fronts.TryGetValue(key, out var f);
                    _fronts[key] = ((f + steps) % n + n) % n;
                    _open = null;
                }
                return true;
            }
            return false;
        }
        if (_maxScroll <= 0.5f) return false;
        _scroll = Clamp(Clamp(_scroll, _maxScroll) + notches * 52, _maxScroll);
        K.Animating = true;
        return true;
    }

    public override bool Click(Hit hit, int idx, SKPoint p, bool right)
    {
        NoticeSnap? e = idx >= 0 && idx < _n.Length ? _n[idx] : null;
        switch (hit)
        {
            case Hit.NoticeItem:
                if (e == null) return true;
                if (_stacked.Contains(idx)) { _expanded.Add(e.GroupKey); _open = null; }
                else if (_open == e.Id) _open = null;
                else if (!_truncated.Contains(idx)) { if (e.CanOpen) Feed.Do(Feed.NoticeOpen, e.Id); }
                else { _open = e.Id; _reveal = e.Id; }
                return true;
            case Hit.NoticeOpen:
            case Hit.NoticeIcon:
                if (e != null) Feed.Do(Feed.NoticeOpen, e.Id);
                return true;
            case Hit.NoticeRemove:
                if (e != null) { if (_open == e.Id) _open = null; Feed.Do(Feed.NoticeRemove, e.Id); }
                return true;
            case Hit.NoticeClear:
                _open = null; Feed.Do(Feed.NoticeClearAll);
                return true;
            case Hit.NoticeStackPrevious:
            case Hit.NoticeStackNext:
                if (e == null) return true;
                {
                    int n = 0;
                    foreach (var x in _n) if (x.GroupKey == e.GroupKey) n++;
                    if (n < 2) return true;
                    _fronts.TryGetValue(e.GroupKey, out var f);
                    f += hit == Hit.NoticeStackNext ? 1 : -1;
                    _fronts[e.GroupKey] = (f % n + n) % n;
                    _open = null;
                }
                return true;
            case Hit.NoticeStackCollapse:
                if (e != null) _expanded.Remove(e.GroupKey);
                return true;
            case Hit.NoticeScrollbar:
                if (!_sbMoved && _maxScroll > 0.5f)
                {
                    float thumbTop = _track.Top + _thumbY;
                    if (p.Y < thumbTop) _scroll = Clamp(_scroll - 0.85f * _viewport, _maxScroll);
                    else if (p.Y > thumbTop + _thumbH) _scroll = Clamp(_scroll + 0.85f * _viewport, _maxScroll);
                }
                _sbMoved = false;
                return true;
        }
        return false;
    }

    // ---------- the collapsed banner (spec 4; not wired yet) ----------
    /// <summary>The closed island's notification banner body (380 x 72): icon tile, title and body.</summary>
    public static void DrawBanner(Kit k, SKCanvas c, SKRect r, NoticeSnap n, float alpha)
    {
        k.AddHit(Hit.Notification, r);
        var icon = SKRect.Create(r.Left + 18, r.MidY - 18, 36, 36);
        var rr = new SKRoundRect(icon, k.R(9));
        if (n.Icon != null)
        {
            c.Save(); c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
            k.Cover(c, n.Icon, icon, alpha);
            c.Restore();
        }
        else
        {
            k.FillP.Color = Kit.Wh(31, alpha); c.DrawRoundRect(rr, k.FillP);
            string ch = n.AppName.Length > 0 ? char.ToUpperInvariant(n.AppName[0]).ToString() : "•";
            k.Text(c, ch, icon.MidX, icon.MidY + 6, SKTextAlign.Center, k.Title, Kit.T(204, alpha));
        }
        float tx = icon.Right + 14, w = r.Right - 18 - tx;
        k.Text(c, k.Ellipsize(n.Title, k.Title, w), tx, r.MidY - 4, SKTextAlign.Left, k.Title, Kit.T(255, alpha));
        k.Text(c, k.Ellipsize(n.Body.Length > 0 ? n.Body : n.AppName, k.Body, w), tx, r.MidY + 16, SKTextAlign.Left, k.Body, Kit.T(153, alpha));
    }
}

// Drawing helpers shared by the Notifications, Shelf and Clipboard tabs, ported from NotchPixel
// (docs/notchpixel-tabs-notifications.md section 0): edge fades, soft shadows, hairlines, the X glyph,
// NotchPixel's two text wrappers, file-name ellipsizing, "ago" times, the scroll glide, icon / pill
// buttons, the round strip arrows and the file kind colours.

static class NpTabKit
{
    static readonly SKPaint Mask = new() { BlendMode = SKBlendMode.DstIn };
    static readonly SKPaint Blur = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    static readonly Dictionary<float, SKMaskFilter> Blurs = new();

    /// <summary>VFade: DstIn vertical fade, 14 px, inside a SaveLayer.</summary>
    public static void VFade(SKCanvas c, SKRect r, bool top, bool bottom)
    {
        if (r.Height <= 0) return;
        float f = Math.Clamp(14 / r.Height, 0, 0.5f);
        Mask.Shader = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
            new[] { top ? SKColors.Transparent : SKColors.Black, SKColors.Black, SKColors.Black, bottom ? SKColors.Transparent : SKColors.Black },
            new[] { 0, f, 1 - f, 1 }, SKShaderTileMode.Clamp);
        c.DrawRect(r, Mask);
        Mask.Shader = null;
    }

    /// <summary>HFade: DstIn horizontal fade, 18 px, inside a SaveLayer.</summary>
    public static void HFade(SKCanvas c, SKRect r, bool left, bool right)
    {
        if (r.Width <= 0) return;
        float f = Math.Clamp(18 / r.Width, 0, 0.5f);
        Mask.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, 0), new SKPoint(r.Right, 0),
            new[] { left ? SKColors.Transparent : SKColors.Black, SKColors.Black, SKColors.Black, right ? SKColors.Transparent : SKColors.Black },
            new[] { 0, f, 1 - f, 1 }, SKShaderTileMode.Clamp);
        c.DrawRect(r, Mask);
        Mask.Shader = null;
    }

    /// <summary>Fill paint with a normal blur of sigma rounded to quarters.</summary>
    public static SKPaint BlurPaint(float sigma, SKColor col)
    {
        Blur.Color = col;
        float q = MathF.Round(sigma * 4) / 4;
        if (!Blurs.TryGetValue(q, out var mf)) Blurs[q] = mf = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, q);
        Blur.MaskFilter = mf;
        return Blur;
    }

    public static void Shadow(this Kit k, SKCanvas c, SKRect r, float radius, float a, float hover)
    {
        var p = BlurPaint(3 + 3 * hover, new SKColor(0, 0, 0, (byte)Math.Clamp((112 + 48 * hover) * a, 0, 255)));
        var s = SKRect.Create(r.Left + 2, r.Top + 3 + 2 * hover, r.Width - 4, r.Height);
        c.DrawRoundRect(s, k.R(radius), k.R(radius), p);
        p.MaskFilter = null;
    }

    public static void Hairline(this Kit k, SKCanvas c, SKRect r, float radius, float a)
    {
        var o = r; o.Inflate(-0.5f, -0.5f);
        k.StrokeP.StrokeWidth = 1; k.StrokeP.Color = Kit.T(46, a);
        c.DrawRoundRect(o, k.R(radius), k.R(radius), k.StrokeP);
    }

    public static void XGlyph(this Kit k, SKCanvas c, float cx, float cy, float r, SKColor col) => k.Icon(c, "X", cx, cy, r * 3.6f, col);

    /// <summary>Mix: RGB lerp keeping a's alpha.</summary>
    public static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)Math.Clamp(a.Red + (b.Red - a.Red) * t, 0, 255), (byte)Math.Clamp(a.Green + (b.Green - a.Green) * t, 0, 255),
        (byte)Math.Clamp(a.Blue + (b.Blue - a.Blue) * t, 0, 255), a.Alpha);

    public static SKColor Al(SKColor c, float alpha) => Kit.A(c, alpha);

    /// <summary>Glide: the scroll offset follows its target at 14/s (NaN snaps).</summary>
    public static void Glide(this Kit k, ref float v, float target)
    {
        if (float.IsNaN(v)) { v = target; return; }
        v = k.Smooth(v, target, 14);
    }

    public static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.Now - t;
        if (d.TotalMinutes < 1) return "now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours}h";
        return $"{(int)d.TotalDays}d";
    }

    /// <summary>EllipsizeKeepExt: file names keep their extension when it's 1..6 long.</summary>
    public static string EllipsizeKeepExt(this Kit k, string name, SKFont f, float maxW)
    {
        int dot = name.LastIndexOf('.');
        if (dot > 0)
        {
            string ext = name[dot..];
            int len = ext.Length - 1;
            if (len >= 1 && len <= 6)
            {
                if (k.Measure(f, name) <= maxW) return name;
                return k.Ellipsize(name[..dot], f, maxW - k.Measure(f, ext)) + ext;
            }
        }
        return k.Ellipsize(name, f, maxW);
    }

    /// <summary>WrapGreedy: fills lines by binary search, backing up to a space past the middle.</summary>
    public static List<string> WrapGreedy(this Kit k, string s, SKFont f, float w, int maxLines)
    {
        var lines = new List<string>();
        string rest = s.Trim();
        while (rest.Length > 0 && lines.Count < maxLines)
        {
            if (lines.Count == maxLines - 1 || k.Measure(f, rest) <= w) { lines.Add(k.Ellipsize(rest, f, w)); break; }
            int lo = 1, hi = rest.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (k.Measure(f, rest[..mid]) <= w) lo = mid; else hi = mid - 1;
            }
            int n = lo;
            if (n < rest.Length && char.IsHighSurrogate(rest[n - 1]) && n > 1) n--;
            int sp = rest.LastIndexOf(' ', Math.Min(n, rest.Length - 1));
            if (sp > n / 2) n = sp;
            lines.Add(rest[..n].TrimEnd());
            rest = rest[n..].TrimStart();
        }
        return lines;
    }

    /// <summary>WrapWords: hard breaks kept, word wrap, over-long words broken (preferring / \ - _ .).</summary>
    public static List<string> WrapWords(this Kit k, string s, SKFont f, float w, int maxLines)
    {
        var lines = new List<string>();
        if (s.Length > 4000) s = s[..4000];
        foreach (var para in s.Replace("\r", "").Replace('\t', ' ').Split('\n'))
        {
            string cur = "";
            foreach (var word0 in para.Split(' '))
            {
                string word = word0;
                string t = cur.Length == 0 ? word : cur + " " + word;
                if (k.Measure(f, t) <= w) { cur = t; continue; }
                if (cur.Length > 0) { lines.Add(cur); cur = ""; }
                while (word.Length > 0 && k.Measure(f, word) > w)
                {
                    int lo = 1, hi = word.Length;
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (k.Measure(f, word[..mid]) <= w) lo = mid; else hi = mid - 1;
                    }
                    int n = lo;
                    int br = word.LastIndexOfAny(new[] { '/', '\\', '-', '_', '.' }, Math.Max(0, n - 1));
                    if (br >= 0 && br + 1 >= n / 2 && br + 1 < n) n = br + 1;
                    if (n > 1 && char.IsHighSurrogate(word[n - 1])) n--;
                    lines.Add(word[..n]);
                    word = word[n..];
                }
                cur = word;
            }
            lines.Add(cur);
            if (lines.Count > maxLines + 1) break;
        }
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count > maxLines)
        {
            string last = lines[maxLines - 1];
            lines.RemoveRange(maxLines - 1, lines.Count - maxLines + 1);
            lines.Add(k.Ellipsize(last + " …", f, w));
        }
        return lines;
    }

    // ---- buttons (dE.cs 15471, 15446) ----
    /// <summary>IconButton: 24x24, returns its left edge.</summary>
    public static float IconButton(this Kit k, SKCanvas c, float x, float cy, string icon, Hit hit, float a, bool active = false)
    {
        var b = SKRect.Create(x, cy - 12, 24, 24);
        float hv = k.Hover(hit, b), pr = k.Press(hit, b);
        if (active) k.Round(c, b, 8, Kit.T(255, a)); else k.HoverBg(c, b, 8, hv, a);
        c.Save();
        float s = 1 - 0.15f * pr; c.Scale(s, s, b.MidX, b.MidY);
        k.Icon(c, icon, b.MidX, b.MidY, 14, active ? Kit.A(Kit.Dark, 255 * a) : Kit.T((int)(176 + 79 * hv), a));
        c.Restore();
        k.AddHit(hit, b);
        return b.Left;
    }

    /// <summary>PillButton: 24 tall, returns its right edge.</summary>
    public static float PillButton(this Kit k, SKCanvas c, float x, float cy, string text, string? icon, bool primary, Hit hit, float a)
    {
        float w = k.Measure(k.Caption, text) + (icon == null ? 22 : 38);
        var b = SKRect.Create(x, cy - 12, w, 24);
        float hv = k.Hover(hit, b), pr = k.Press(hit, b);
        c.Save();
        float s = 1 - 0.07f * pr; c.Scale(s, s, b.MidX, b.MidY);
        k.Round(c, b, 12, primary ? (hv > 0.5f ? Kit.Wh(255, a) : Kit.T(255, a)) : Kit.Wh((int)(23 + 23 * hv), a));
        var fg = primary ? Kit.A(Kit.Dark, 255 * a) : Kit.T(255, a);
        float tx = b.Left + 11;
        if (icon != null) { k.Icon(c, icon, b.Left + 18, cy, 13, fg); tx = b.Left + 28; }
        k.Text(c, text, tx, cy + 4, SKTextAlign.Left, k.Caption, fg);
        c.Restore();
        k.AddHit(hit, b);
        return b.Right;
    }

    /// <summary>StripArrows: the round previous / next buttons at the ends of a strip.</summary>
    public static void StripArrows(this Kit k, SKCanvas c, SKRect row, bool prev, bool next, float a)
    {
        if (prev) Arrow(k, c, new SKPoint(row.Left + 12, row.MidY), "ChevronLeft", Hit.StripPrevious, a);
        if (next) Arrow(k, c, new SKPoint(row.Right - 12, row.MidY), "ChevronRight", Hit.StripNext, a);
    }

    static void Arrow(Kit k, SKCanvas c, SKPoint p, string icon, Hit kind, float a)
    {
        var zone = SKRect.Create(p.X - 17, p.Y - 17, 34, 34);
        float hv = k.Hover(kind, zone), pr = k.Press(kind, zone);
        float rad = 13 * (1 + 0.12f * hv - 0.1f * pr);
        k.Shadow(c, SKRect.Create(p.X - rad, p.Y - rad, 2 * rad, 2 * rad), rad, a, 0);
        k.Circle(c, p.X, p.Y, rad, Kit.A(Mix(Kit.Fill, Kit.White, 0.1f + 0.08f * hv), 242 * a));
        k.StrokeP.StrokeWidth = 1; k.StrokeP.Color = Kit.Wh((int)(48 + 48 * hv), a);
        c.DrawCircle(p, rad - 0.5f, k.StrokeP);
        k.Icon(c, icon, p.X, p.Y, 15, Kit.T(255, a));
        k.AddHit(kind, zone);
    }

    // ---- file kinds (dE.cs 14924, 15081) ----
    static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase) { "jpg", "jpeg", "jpe", "jfif", "png", "gif", "tif", "tiff", "bmp", "webp", "heic", "psd", "svg" };
    static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase) { "mp4", "mov", "mkv", "m4v", "avi", "webm" };
    static readonly HashSet<string> AudioExt = new(StringComparer.OrdinalIgnoreCase) { "mp3", "wav", "ogg", "m4a", "aac", "flac" };
    /// <summary>The clipboard's (wider) image extension list (jT.uw).</summary>
    public static readonly HashSet<string> ClipImageExt = new(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "jfif", "jpe", "pjpeg", "pjp", "gif", "webp", "heic", "heif", "bmp", "dib", "tif", "tiff", "svg", "ico", "avif", "jxl" };

    public enum FileKind { Folder, Image, Video, Music, File }

    public static FileKind KindOf(string ext, bool folder) =>
        folder ? FileKind.Folder : ImageExt.Contains(ext) ? FileKind.Image : VideoExt.Contains(ext) ? FileKind.Video : AudioExt.Contains(ext) ? FileKind.Music : FileKind.File;

    public static string KindIcon(FileKind k) => k switch
    {
        FileKind.Folder => "Folder", FileKind.Image => "Image", FileKind.Video => "Video", FileKind.Music => "Music", _ => "File",
    };

    public static (SKColor From, SKColor To) ExtColor(string ext, bool folder)
    {
        if (folder) return (new(255, 196, 61), new(255, 138, 0));
        switch (ext.ToLowerInvariant())
        {
            case "jpg" or "png" or "svg" or "jpeg" or "jpe" or "gif" or "tif" or "tiff" or "bmp" or "webp" or "jfif" or "heic" or "psd": return (new(255, 159, 10), new(255, 45, 85));
            case "mp4" or "mov" or "mkv" or "m4v" or "avi" or "webm": return (new(94, 92, 230), new(10, 132, 255));
            case "mp3" or "wav" or "ogg" or "m4a" or "aac" or "flac": return (new(255, 55, 95), new(191, 90, 242));
            case "pdf": return (new(229, 57, 53), new(194, 24, 91));
            case "doc" or "docx" or "rtf" or "txt" or "md": return (new(43, 124, 233), new(26, 79, 160));
            case "xls" or "xlsx" or "csv": return (new(33, 163, 102), new(16, 107, 65));
            case "ppt" or "pptx" or "key": return (new(240, 106, 42), new(194, 59, 22));
            case "zip" or "rar" or "tar" or "7z" or "gz": return (new(201, 139, 46), new(141, 90, 30));
            case "cs" or "js" or "ts" or "py" or "json" or "html" or "css" or "xml" or "ps1": return (new(48, 176, 106), new(29, 122, 72));
            default: return (new(122, 130, 146), new(74, 80, 92));
        }
    }

    public static readonly SKColor Mint = new(99, 230, 190);
}
