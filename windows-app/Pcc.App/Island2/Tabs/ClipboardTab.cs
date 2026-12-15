// The Clipboard tab, ported from NotchPixel (docs/notchpixel-tabs-notifications.md section 3): filter
// chips (compact icons when they don't fit), Clear, the strip / grid layout toggle, 112 px cards with a
// tinted type band (link, colour, path, code, text, files), "Now" for what's on the clipboard, pin and
// snippet markers, hover actions (snippet, pin, remove), the "Copied" flash, snippet cards, the compact
// two-column grid with 14 px fades, the strip with 18 px fades and round arrows, and the empty states.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SkiaSharp;
using static Pcc.App.Island2.NpTabKit;

namespace Pcc.App.Island2;

sealed class ClipboardTab : Tab
{
    public ClipboardTab(Kit kit, IslandFeed feed) : base(kit, feed) { }
    public override Panel Id => Panel.Clipboard;
    public override float Height => 196;

    enum Filter { All, Text, Links, Images, Files, Pinned, Snippets }
    enum Kind { Text, Link, Colour, Path, Code }
    static readonly string[] Labels = { "All", "Text", "Links", "Images", "Files", "Pinned", "Snippets" };
    static readonly string[] FilterIcons = { "Clipboard", "Type", "Globe", "Image", "Folder", "Pin", "Bookmark" };

    sealed record Info(Kind Kind, string Detail, SKColor Rgb);

    Filter _filter = Filter.All;
    bool? _gridSaved;
    bool _grid { get => _gridSaved ??= Feed.Flag("clipboardGrid"); set { _gridSaved = value; Feed.SetFlag("clipboardGrid", value); } }   // remembered, like NotchPixel's setting
    float _scroll, _offset = float.NaN;
    int _visible = 3;
    int _count;
    string? _copied; double _copiedAt = -10;
    ClipSnap[] _all = [];
    readonly List<ClipSnap> _shown = new();
    string[] _snips = [];
    HashSet<string> _snipSet = new();
    readonly Dictionary<string, Info> _info = new();

    // ---------- classification (core/j/jh.cs) ----------
    static readonly HashSet<string> Commands = new(StringComparer.OrdinalIgnoreCase)
    { "git", "npm", "npx", "pnpm", "yarn", "dotnet", "cd", "ls", "cargo", "pip", "python", "node", "docker", "kubectl", "winget", "choco", "curl", "ssh", "claude", "codex", "sudo", "powershell", "pwsh" };
    static readonly Regex Hex = new("^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$", RegexOptions.IgnoreCase);
    static readonly Regex Rgb = new(@"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(,\s*[\d.]+\s*)?\)$", RegexOptions.IgnoreCase);

    Info Classify(string text)
    {
        if (_info.TryGetValue(text, out var hit)) return hit;
        var r = ClassifyRaw(text.Length > 4000 ? text[..4000] : text);
        if (_info.Count > 400) _info.Clear();
        return _info[text] = r;
    }

    static Info ClassifyRaw(string text)
    {
        string t = text.Trim();
        if (t.Length == 0) return new(Kind.Text, "0", default);
        bool single = t.IndexOfAny(new[] { ' ', '\n', '\r', '\t' }) < 0;
        if (single)
        {
            string u = t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + t : t;
            if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") && uri.Host.Contains('.'))
                return new(Kind.Link, uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host, default);
            if (Hex.IsMatch(t))
            {
                string h = t[1..];
                if (h.Length == 3) h = string.Concat(h.Select(ch => $"{ch}{ch}"));
                var col = new SKColor(Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16));
                return new(Kind.Colour, t.ToUpperInvariant(), col);
            }
        }
        if (Rgb.Match(t) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var rr) && int.TryParse(m.Groups[2].Value, out var gg) && int.TryParse(m.Groups[3].Value, out var bb) && rr < 256 && gg < 256 && bb < 256)
            return new(Kind.Colour, t, new SKColor((byte)rr, (byte)gg, (byte)bb));
        bool oneLine = t.IndexOf('\n') < 0;
        if (oneLine && (Regex.IsMatch(t, @"^[A-Za-z]:\\") || t.StartsWith(@"\\")))
            return new(Kind.Path, Path.GetFileName(Path.GetDirectoryName(t.TrimEnd('\\')) ?? "") is { Length: > 0 } p ? p : t[..Math.Min(3, t.Length)], default);
        string first = t.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0];
        if (Commands.Contains(first)) return new(Kind.Code, oneLine ? "command" : "code", default);
        if (!oneLine && t.Count(ch => "(){};<>=".IndexOf(ch) >= 0) is var n && n >= 4 && n * 25 >= t.Length) return new(Kind.Code, "code", default);
        return new(Kind.Text, t.Length.ToString(), default);
    }

    static string Ext(string f) => Path.GetExtension(f).TrimStart('.').ToLowerInvariant();
    static bool IsImageFile(string f) => ClipImageExt.Contains(Ext(f));
    static bool IsDir(string f) => !Path.HasExtension(f) && Directory.Exists(f);

    (SKColor Tint, string Icon, string Word) Look(ClipSnap c, Info info)
    {
        if (c.Kind == "files")
        {
            if (c.Files.Length > 1) return (new(255, 159, 10), "Copy", "Files");
            var f = c.Files[0];
            if (IsDir(f)) return (new(255, 196, 61), "Folder", "Folder");
            if (IsImageFile(f)) return (new(48, 209, 88), "Image", "Image");
            return (new(255, 159, 10), KindIcon(KindOf(Ext(f), false)), "File");
        }
        return info.Kind switch
        {
            Kind.Link => (new(90, 200, 250), "Globe", "Link"),
            Kind.Colour => (new(255, 55, 95), "Palette", "Colour"),
            Kind.Path => (new(255, 196, 61), "Folder", "Path"),
            Kind.Code => (new(218, 143, 255), "Terminal", info.Detail == "command" ? "Command" : "Code"),
            _ => (new(201, 198, 190), "Type", "Text"),
        };
    }

    bool Matches(ClipSnap c, Filter f)
    {
        bool files = c.Kind == "files";
        var info = files ? null : Classify(c.Text);
        return f switch
        {
            Filter.All => true,
            Filter.Text => !files && info!.Kind is Kind.Text or Kind.Colour or Kind.Code,
            Filter.Links => !files && info!.Kind == Kind.Link,
            Filter.Images => files && c.Files.All(IsImageFile),
            Filter.Files => files || info!.Kind == Kind.Path,
            Filter.Pinned => c.Pinned,
            _ => false,
        };
    }

    bool IsCurrent(ClipSnap c) => _all.Length > 0 && ReferenceEquals(_all[0], c);
    bool Copied(string key) => _copied == key && K.Now - _copiedAt < 1.2;

    // ---------- draw ----------
    public override void Draw(SKCanvas c, SKRect R, float a)
    {
        _all = Feed.Clips;
        if (!ReferenceEquals(_snips, Feed.Snippets)) { _snips = Feed.Snippets; _snipSet = new HashSet<string>(_snips); }
        if (_copied != null && K.Now - _copiedAt < 1.2) K.Animating = true;
        var area = new SKRect(R.Left + 16, R.Top + 26, R.Right - 16, R.Bottom - 12);
        float headY = area.Top + 11;
        var body = new SKRect(area.Left, area.Top + 30, area.Right, area.Bottom);

        bool showClear = _filter == Filter.All && _all.Length > 0;
        float clearW = showClear ? K.Measure(K.Caption, "Clear") + 24 : 0;
        float chipsRight = area.Right - 28;
        Chips(c, area.Left, chipsRight - clearW, headY, a);
        if (showClear) ClearButton(c, chipsRight, headY, a);
        LayoutToggle(c, area.Right, headY, a);

        _shown.Clear();
        if (_filter != Filter.Snippets) foreach (var x in _all) if (Matches(x, _filter)) _shown.Add(x);
        _count = _filter == Filter.Snippets ? _snips.Length : _shown.Count;
        if (_count == 0) { Empty(c, body, a); return; }

        if (_grid) Grid(c, body, a);
        else Strip(c, body, a);
    }

    void Chips(SKCanvas c, float x0, float x1, float cy, float a)
    {
        var counts = new int[7];
        foreach (var cl in _all) for (int f = 1; f <= 5; f++) if (Matches(cl, (Filter)f)) counts[f]++;
        var shown = new List<Filter>();
        for (int f = 0; f < 7; f++) if (f == 0 || f == 6 || (Filter)f == _filter || counts[f] > 0) shown.Add((Filter)f);
        float full = shown.Sum(f => K.Measure(K.Caption, Labels[(int)f]) + 18) + 4 * (shown.Count - 1);
        bool compact = full > x1 - x0;
        float x = x0;
        foreach (var f in shown)
        {
            bool sel = f == _filter;
            string label = Labels[(int)f];
            float lw = K.Measure(K.Caption, label);
            float w = compact ? (sel ? lw + 18 + 13 : 26) : lw + 18;
            var r = SKRect.Create(x, cy - 11, w, 22);
            float hv = K.Hover(Hit.ClipboardFilter, r, (int)f);
            K.Round(c, r, 11, sel ? Kit.T(238, a) : Kit.Wh((int)(14 + 20 * hv), a));
            var fg = sel ? Kit.A(Kit.Dark, 255 * a) : Kit.T((int)(168 + 80 * hv), a);
            if (compact && !sel) K.Icon(c, FilterIcons[(int)f], r.MidX, r.MidY, 12, fg);
            else if (compact) { K.Icon(c, FilterIcons[(int)f], r.Left + 14, r.MidY, 11, fg); K.Text(c, label, r.Left + 22, r.MidY + 4, SKTextAlign.Left, K.Caption, fg); }
            else K.Text(c, label, r.Left + 9, r.MidY + 4, SKTextAlign.Left, K.Caption, fg);
            K.AddHit(Hit.ClipboardFilter, r, (int)f);
            x += w + 4;
        }
    }

    void ClearButton(SKCanvas c, float right, float cy, float a)
    {
        float w = K.Measure(K.Caption, "Clear") + 16;
        var r = SKRect.Create(right - w, cy - 11, w, 22);
        float hv = K.Hover(Hit.ClipboardClear, r);
        K.HoverBg(c, r, 8, hv * 0.6f, a);
        var col = Kit.A(Mix(Kit.T(160, 1), Kit.Red, hv), (160 + 95 * hv) * a);
        K.Text(c, "Clear", r.MidX, cy + 4, SKTextAlign.Center, K.Caption, col);
        K.AddHit(Hit.ClipboardClear, r);
    }

    void LayoutToggle(SKCanvas c, float right, float cy, float a)
    {
        var r = SKRect.Create(right - 24, cy - 11, 24, 22);
        float hv = K.Hover(Hit.ClipboardLayout, r);
        K.HoverBg(c, r, 8, hv, a);
        K.Icon(c, _grid ? "GalleryHorizontal" : "LayoutGrid", r.MidX, r.MidY, 14, Kit.T((int)(168 + 80 * hv), a));
        K.AddHit(Hit.ClipboardLayout, r);
    }

    void Empty(SKCanvas c, SKRect body, float a)
    {
        var f = _all.Length == 0 && _filter != Filter.Snippets ? Filter.All : _filter;
        var (icon, title, sub) = f switch
        {
            Filter.Text => ("Type", "No text yet", "Copied words land here."),
            Filter.Links => ("Globe", "No links yet", "Copy a web address and it shows here."),
            Filter.Images => ("Image", "No images yet", "Copy a picture in File Explorer and it shows here."),
            Filter.Files => ("Folder", "No files yet", "Copy files in File Explorer to paste them again from here."),
            Filter.Pinned => ("Pin", "Nothing pinned", "Pin a card to keep it, even after PCC restarts."),
            Filter.Snippets => ("Bookmark", "No snippets yet", "Bookmark a text card and it stays here, even after PCC closes."),
            _ => ("Copy", "Copy anything", "Ctrl+C, and it lands here. Pin the ones you keep."),
        };
        float cx = body.Left + 64, cy = body.MidY;
        using (var dash = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0))
        {
            K.StrokeP.PathEffect = dash; K.StrokeP.StrokeWidth = 1.2f;
            foreach (var (rot, dx, al) in new[] { (-9f, -18f, 38), (9f, 18f, 38), (0f, 0f, 72) })
            {
                c.Save();
                c.RotateDegrees(rot, cx + dx, cy + 30);
                K.StrokeP.Color = Kit.T(al, a);
                c.DrawRoundRect(SKRect.Create(cx + dx - 26, cy - 34, 52, 64), 9, 9, K.StrokeP);
                c.Restore();
            }
            K.StrokeP.PathEffect = null;
        }
        K.Icon(c, icon, cx, cy - 2, 18, Kit.T(160, a));
        float tx = body.Left + 128;
        K.Text(c, title, tx, cy - 2, SKTextAlign.Left, K.Body, Kit.T(230, a));
        var lines = K.WrapWords(sub, K.Caption, body.Right - 4 - tx, 2);
        for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], tx, cy + 14 + k * 13, SKTextAlign.Left, K.Caption, Kit.T(128, a));
    }

    // ---------- strip ----------
    void Strip(SKCanvas c, SKRect body, float a)
    {
        const float pitch = 122;
        int n = _count;
        _visible = Math.Max(1, (int)((body.Width + 10) / pitch));
        float target = Math.Clamp(_scroll, 0, Math.Max(0, n - _visible));
        _scroll = target;
        K.Glide(ref _offset, target * pitch);
        float offset = _offset;
        bool canRight = n * pitch - 10 - offset > body.Width + 1;
        var clip = new SKRect(body.Left - 4, body.Top - 6, body.Right + 4, body.Bottom + 2);
        c.Save(); c.ClipRect(clip); c.SaveLayer(clip, null);
        for (int k = 0; k < n; k++)
        {
            float x = body.Left + k * pitch - offset;
            if (x > clip.Right || x + 112 < clip.Left) continue;
            var card = SKRect.Create(x, body.Top, 112, body.Height);
            if (_filter == Filter.Snippets) SnippetCard(c, card, k, a);
            else ClipCard(c, card, k, a);
        }
        HFade(c, clip, offset > 1, canRight);
        c.Restore(); c.Restore();
        K.StripArrows(c, body, offset > 1, canRight, a);
    }

    void CardBase(SKCanvas c, SKRect card, float hv, float pr, SKColor tint, string icon, string word, float a)
    {
        c.Save();
        c.Translate(0, -2 * hv);
        float s = 1 - 0.04f * pr; c.Scale(s, s, card.MidX, card.MidY);
        var rr = new SKRoundRect(card, K.R(14));
        if (hv > 0.01f) K.Shadow(c, card, 14, a * hv, hv);
        K.FillP.Color = Kit.A(Mix(Kit.Fill, Kit.White, 0.07f + 0.03f * hv), 255 * a); c.DrawRoundRect(rr, K.FillP);
        c.Save();
        c.ClipRoundRect(rr, SKClipOperation.Intersect, true);
        var band = new SKRect(card.Left, card.Top, card.Right, card.Top + 22);
        K.Rect(c, band, Kit.A(tint, (46 + 20 * hv) * a));
        K.Icon(c, icon, band.Left + 13, band.MidY, 11.5f, Kit.A(tint, 255 * a));
        K.Text(c, word, band.Left + 23, band.MidY + 4, SKTextAlign.Left, K.Caption, Kit.A(tint, 255 * a));
    }

    void Footer(SKCanvas c, SKRect card, string text, bool copied, float a, float fade)
    {
        float al = a * Math.Clamp(fade, 0, 1);
        if (al <= 0.01f) return;
        float y = card.Bottom - 7;
        if (copied)
        {
            K.Icon(c, "Check", card.Left + 15, y - 4, 12, Kit.A(Kit.Green, 255 * al));
            K.Text(c, "Copied", card.Left + 24, y, SKTextAlign.Left, K.Caption, Kit.A(Kit.Green, 255 * al));
        }
        else K.Text(c, K.Ellipsize(text, K.Caption, card.Width - 18), card.Left + 9, y, SKTextAlign.Left, K.Caption, Kit.T(102, al));
    }

    void ClipCard(SKCanvas c, SKRect card, int i, float a)
    {
        var clip = _shown[i];
        bool hover = K.In(card);
        float hv = K.Hover(Hit.ClipboardItem, hover, i), pr = K.Press(Hit.ClipboardItem, K.Held(Hit.ClipboardItem, card, i), i);
        K.AddHit(Hit.ClipboardItem, card, i);
        bool files = clip.Kind == "files";
        var info = files ? new Info(Kind.Text, "", default) : Classify(clip.Text);
        var (tint, icon, word) = Look(clip, info);
        bool current = IsCurrent(clip), copied = Copied(clip.Key), isSnippet = !files && _snipSet.Contains(clip.Text);
        CardBase(c, card, hv, pr, tint, icon, word, a);
        float ty = card.Top + 11;
        string ago = Ago(clip.Time);
        if (current)
        {
            K.Circle(c, card.Right - 8 - K.Measure(K.Caption, "Now") - 6, ty, 2.6f, Kit.A(Kit.Accent, 255 * a));
            K.Text(c, "Now", card.Right - 8, ty + 4, SKTextAlign.Right, K.Caption, Kit.T(240, a));
        }
        else K.Text(c, ago, card.Right - 8, ty + 4, SKTextAlign.Right, K.Mono, Kit.T(128, a));
        float f = (1 - hv) * a;
        if (f > 0.01f)
        {
            float x = card.Right - 8 - (current ? K.Measure(K.Caption, "Now") + 14 : K.Measure(K.Mono, ago)) - 9;
            if (clip.Pinned) { K.Icon(c, "Pin", x, ty, 10, Kit.A(Kit.Orange, 255 * f), fill: true); x -= 13; }
            if (isSnippet) K.Icon(c, "Bookmark", x, ty, 10, Kit.A(Mint, 255 * f), fill: true);
        }
        var inner = new SKRect(card.Left + 9, card.Top + 29, card.Right - 9, card.Bottom - 20);
        string foot;
        if (files) foot = FilesBody(c, card, inner, clip.Files, a);
        else { TextBody(c, card, inner, clip.Text, info, a); foot = info.Kind == Kind.Link ? info.Detail : $"{clip.Text.Length} chars"; }
        Footer(c, card, foot, copied, a, copied ? 1 : 1 - hv);
        c.Restore();
        if (current)
        {
            var o = card; o.Inflate(-0.75f, -0.75f);
            K.StrokeP.StrokeWidth = 1.5f; K.StrokeP.Color = Kit.A(Kit.Accent, 230 * a);
            c.DrawRoundRect(o, K.R(13.25f), K.R(13.25f), K.StrokeP);
        }
        c.Restore();
        CardActions(c, card, i, clip, hover, hv, isSnippet, !files, a);
    }

    void ImageArea(SKCanvas c, SKRect card, SKImage? img, float a)
    {
        var area = new SKRect(card.Left, card.Top + 22, card.Right, card.Bottom - 18);
        if (img == null)
        {
            K.Rect(c, area, Kit.Wh(12, a));
            K.Icon(c, "Image", area.MidX, area.MidY, 22, Kit.T(96, a));
            return;
        }
        c.Save(); c.ClipRect(area); K.Cover(c, img, area, a); c.Restore();
    }

    void TextBody(SKCanvas c, SKRect card, SKRect inner, string text, Info info, float a)
    {
        switch (info.Kind)
        {
            case Kind.Colour:
            {
                K.Rect(c, new SKRect(card.Left, card.Top + 22, card.Right, card.Bottom - 18), Kit.A(info.Rgb, 255 * a));
                float lum = 0.2126f * info.Rgb.Red + 0.7152f * info.Rgb.Green + 0.0722f * info.Rgb.Blue;
                K.Text(c, info.Detail, card.Left + 10, card.Bottom - 10, SKTextAlign.Left, K.Mono, Kit.A(lum > 150 ? Kit.Dark : Kit.White, 240 * a));
                break;
            }
            case Kind.Link:
            {
                string t = text.Trim();
                string u = t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + t : t;
                string rest = "/";
                if (Uri.TryCreate(u, UriKind.Absolute, out var uri)) { rest = (uri.AbsolutePath + uri.Query).TrimEnd('/'); if (rest.Length == 0) rest = "/"; }
                K.Text(c, K.Ellipsize(info.Detail, K.Body, inner.Width), inner.Left, inner.Top + 12, SKTextAlign.Left, K.Body, Kit.T(240, a));
                var lines = K.WrapWords(rest, K.Caption, inner.Width, 3);
                for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 28 + k * 13, SKTextAlign.Left, K.Caption, Kit.T(128, a));
                break;
            }
            case Kind.Code:
            {
                var lines = K.WrapWords(text, K.Mono, inner.Width - 2, 4);
                for (int k = 0; k < lines.Count; k++)
                {
                    float y = inner.Top + 10 + k * 14;
                    if (k == 0 && info.Detail == "command")
                    {
                        string line = lines[0].TrimStart();
                        int sp = line.IndexOf(' ');
                        string w0 = sp < 0 ? line : line[..sp];
                        K.Text(c, w0, inner.Left, y, SKTextAlign.Left, K.Mono, new SKColor(218, 143, 255, (byte)(224 * a)));
                        K.Text(c, line[w0.Length..], inner.Left + K.Measure(K.Mono, w0), y, SKTextAlign.Left, K.Mono, Kit.T(224, a));
                    }
                    else K.Text(c, lines[k], inner.Left, y, SKTextAlign.Left, K.Mono, Kit.T(224, a));
                }
                break;
            }
            case Kind.Path:
            {
                K.Icon(c, "Folder", inner.Left + 8, inner.Top + 8, 15, new SKColor(255, 196, 61, (byte)(255 * a)));
                string name = Path.GetFileName(text.Trim().TrimEnd('\\'));
                if (name.Length == 0) name = text.Trim();
                var lines = K.WrapWords(name, K.Caption, inner.Width, 2);
                for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 32 + k * 13, SKTextAlign.Left, K.Caption, Kit.T(240, a));
                K.Text(c, K.Ellipsize(info.Detail, K.Caption, inner.Width), inner.Left, inner.Top + 34 + lines.Count * 13, SKTextAlign.Left, K.Caption, Kit.T(115, a));
                break;
            }
            default:
            {
                if (text.Length <= 28 && text.IndexOf('\n') < 0)
                {
                    var lines = K.WrapWords(text, K.Body, inner.Width, 3);
                    for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 13 + k * 17, SKTextAlign.Left, K.Body, Kit.T(240, a));
                }
                else
                {
                    var lines = K.WrapWords(text, K.Caption, inner.Width, 5);
                    for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 10 + k * 13.5f, SKTextAlign.Left, K.Caption, Kit.T(230, a));
                }
                break;
            }
        }
    }

    string FilesBody(SKCanvas c, SKRect card, SKRect inner, string[] files, float a)
    {
        string foot = Path.GetFileName(Path.GetDirectoryName(files[0].TrimEnd('\\')) ?? "") ?? "";
        if (files.Length == 1)
        {
            var f = files[0];
            string name = Path.GetFileName(f.TrimEnd('\\'));
            if (IsImageFile(f)) { ImageArea(c, card, Feed.Thumbnail(f), a); return name; }
            FileTile(c, SKRect.Create(inner.Left, inner.Top, 30, 30), f, null, false, a);
            var lines = K.WrapWords(name, K.Caption, inner.Width, 2);
            for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 46 + k * 13, SKTextAlign.Left, K.Caption, Kit.T(240, a));
            return foot;
        }
        int n = Math.Min(3, files.Length);
        for (int k = n - 1; k >= 0; k--)
            FileTile(c, SKRect.Create(inner.Left + 2 + k * 18, inner.Top + 1, 28, 28), files[k], IsImageFile(files[k]) ? Feed.Thumbnail(files[k]) : null, true, a);
        K.Text(c, $"{files.Length} files", inner.Left, inner.Top + 48, SKTextAlign.Left, K.Body, Kit.T(240, a));
        K.Text(c, K.Ellipsize(string.Join(", ", files.Take(3).Select(x => Path.GetFileName(x.TrimEnd('\\')))), K.Caption, inner.Width), inner.Left, inner.Top + 62, SKTextAlign.Left, K.Caption, Kit.T(128, a));
        return foot;
    }

    void FileTile(SKCanvas c, SKRect r, string file, SKImage? picture, bool backing, float a)
    {
        if (backing) { var b = r; b.Inflate(2, 2); K.Round(c, b, 9, Kit.A(Mix(Kit.Fill, Kit.White, 0.08f), 255 * a)); }
        if (picture != null)
        {
            c.Save(); c.ClipRoundRect(new SKRoundRect(r, K.R(7)), SKClipOperation.Intersect, true); K.Cover(c, picture, r, a); c.Restore();
            return;
        }
        bool dir = IsDir(file);
        var (from, to) = ExtColor(Ext(file), dir);
        K.FillP.Shader = SKShader.CreateLinearGradient(new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom),
            new[] { Kit.A(from, 255 * a), Kit.A(to, 255 * a) }, null, SKShaderTileMode.Clamp);
        K.FillP.Color = SKColors.White;
        c.DrawRoundRect(r, K.R(7), K.R(7), K.FillP);
        K.FillP.Shader = null;
        K.Icon(c, KindIcon(KindOf(Ext(file), dir)), r.MidX, r.MidY, r.Width * 0.5f, Kit.Wh(240, a));
    }

    void CardActions(SKCanvas c, SKRect card, int i, ClipSnap clip, bool hover, float hv, bool isSnippet, bool textClip, float a)
    {
        var snip = SKRect.Create(card.Right - 68, card.Bottom - 22, 20, 20);
        var pin = SKRect.Create(card.Right - 46, card.Bottom - 22, 20, 20);
        var del = SKRect.Create(card.Right - 24, card.Bottom - 22, 20, 20);
        Actions(c, i, clip, hover, hv, hv, isSnippet, textClip, snip, pin, del, a);
    }

    void Actions(SKCanvas c, int i, ClipSnap clip, bool hover, float hv, float pinHv, bool isSnippet, bool textClip, SKRect snip, SKRect pin, SKRect del, float a)
    {
        bool show = hover || hv > 0.02f;
        float m = MathF.Max(hv, 0.4f);
        if (show)
        {
            K.HoverBg(c, pin, 7, K.Hover(Hit.ClipboardPin, pin, i), a);
            K.HoverBg(c, del, 7, K.Hover(Hit.ClipboardRemove, del, i), a);
            K.XGlyph(c, del.MidX, del.MidY, 2.5f, Kit.T((int)(192 * m), a));
            if (textClip) K.HoverBg(c, snip, 7, K.Hover(Hit.ClipboardSnippet, snip, i), a);
            K.Icon(c, "Pin", pin.MidX, pin.MidY, 12, clip.Pinned ? Kit.A(Kit.Orange, 255 * pinHv * a) : Kit.T((int)(192 * m), a), fill: clip.Pinned);
            if (textClip) K.Icon(c, "Bookmark", snip.MidX, snip.MidY, 12, isSnippet ? Kit.A(Mint, 255 * hv * a) : Kit.T((int)(192 * m), a), fill: isSnippet);
        }
        if (hover)
        {
            var p = pin; p.Inflate(1, 1); K.AddHit(Hit.ClipboardPin, p, i);
            var d = del; d.Inflate(1, 1); K.AddHit(Hit.ClipboardRemove, d, i);
            if (textClip) { var s = snip; s.Inflate(1, 1); K.AddHit(Hit.ClipboardSnippet, s, i); }
        }
    }

    static string FirstLine(string t)
    {
        foreach (var l in t.Split('\n'))
        {
            var s = Regex.Replace(l.Trim(), @"\s+", " ");
            if (s.Length == 0) continue;
            return s.Length > 24 ? s[..23] + "…" : s;
        }
        return "";
    }

    void SnippetCard(SKCanvas c, SKRect card, int i, float a)
    {
        string text = _snips[i];
        bool hover = K.In(card);
        float hv = K.Hover(Hit.SnippetItem, hover, i), pr = K.Press(Hit.SnippetItem, K.Held(Hit.SnippetItem, card, i), i);
        K.AddHit(Hit.SnippetItem, card, i);
        CardBase(c, card, hv, pr, Mint, "Bookmark", K.Ellipsize(FirstLine(text), K.Caption, card.Width - 32), a);
        var inner = new SKRect(card.Left + 9, card.Top + 29, card.Right - 9, card.Bottom - 20);
        var lines = K.WrapWords(text.Trim(), K.Caption, inner.Width, 5);
        for (int k = 0; k < lines.Count; k++) K.Text(c, lines[k], inner.Left, inner.Top + 10 + k * 13.5f, SKTextAlign.Left, K.Caption, Kit.T(230, a));
        bool copied = Copied("snip\u0001" + text);
        Footer(c, card, $"{text.Length} chars", copied, a, copied ? 1 : 1 - hv);
        c.Restore(); c.Restore();
        SnippetRemove(c, SKRect.Create(card.Right - 24, card.Bottom - 22, 20, 20), i, hover, hv, a);
    }

    void SnippetRemove(SKCanvas c, SKRect del, int i, bool hover, float hv, float a)
    {
        if (!(hover || hv > 0.02f)) return;
        K.HoverBg(c, del, 7, K.Hover(Hit.SnippetRemove, del, i), a);
        K.XGlyph(c, del.MidX, del.MidY, 2.5f, Kit.T((int)(192 * MathF.Max(hv, 0.4f)), a));
        if (hover) { var d = del; d.Inflate(1, 1); K.AddHit(Hit.SnippetRemove, d, i); }
    }

    // ---------- grid (compact two-column list) ----------
    void Grid(SKCanvas c, SKRect body, float a)
    {
        int n = _count;
        int rows = (n + 1) / 2;
        const float pitch = 42, rowH = 36;
        float colW = (body.Width - 8) / 2;
        _visible = Math.Max(1, (int)((body.Height + 6) / pitch));
        float target = Math.Clamp(_scroll, 0, Math.Max(0, rows - _visible));
        _scroll = target;
        K.Glide(ref _offset, target * pitch);
        float offset = _offset;
        bool canDown = rows * pitch - 6 - offset > body.Height + 1;
        var clip = new SKRect(body.Left - 4, body.Top - 4, body.Right + 4, body.Bottom + 2);
        c.Save(); c.ClipRect(clip); c.SaveLayer(clip, null);
        for (int k = 0; k < n; k++)
        {
            float top = body.Top + (k / 2) * pitch - offset;
            if (top > body.Bottom || top + rowH < body.Top) continue;
            var r = SKRect.Create(body.Left + (k % 2) * (colW + 8), top, colW, rowH);
            if (_filter == Filter.Snippets) SnippetRow(c, r, k, a); else ClipRow(c, r, k, a);
        }
        VFade(c, clip, offset > 1, canDown);
        c.Restore(); c.Restore();
    }

    void RowBase(SKCanvas c, SKRect r, float hv, float pr, float a)
    {
        c.Save();
        float s = 1 - 0.03f * pr; c.Scale(s, s, r.MidX, r.MidY);
        K.Round(c, r, 10, Kit.A(Mix(Kit.Fill, Kit.White, 0.07f + 0.04f * hv), 255 * a));
    }

    void RowTile(SKCanvas c, SKRect tile, SKColor tint, string icon, SKImage? picture, SKColor? swatch, float a)
    {
        if (picture != null) { c.Save(); c.ClipRoundRect(new SKRoundRect(tile, K.R(7)), SKClipOperation.Intersect, true); K.Cover(c, picture, tile, a); c.Restore(); }
        else if (swatch is { } sw) K.Round(c, tile, 7, Kit.A(sw, 255 * a));
        else { K.Round(c, tile, 7, Kit.A(tint, 46 * a)); K.Icon(c, icon, tile.MidX, tile.MidY, 13, Kit.A(tint, 255 * a)); }
    }

    void ClipRow(SKCanvas c, SKRect r, int i, float a)
    {
        var clip = _shown[i];
        bool hover = K.In(r);
        float hv = K.Hover(Hit.ClipboardItem, hover, i), pr = K.Press(Hit.ClipboardItem, K.Held(Hit.ClipboardItem, r, i), i);
        K.AddHit(Hit.ClipboardItem, r, i);
        bool files = clip.Kind == "files";
        var info = files ? new Info(Kind.Text, "", default) : Classify(clip.Text);
        var (tint, icon, word) = Look(clip, info);
        bool current = IsCurrent(clip), copied = Copied(clip.Key), isSnippet = !files && _snipSet.Contains(clip.Text);
        RowBase(c, r, hv, pr, a);
        var tile = SKRect.Create(r.Left + 6, r.MidY - 12, 24, 24);
        SKImage? pic = files && clip.Files.Length == 1 && IsImageFile(clip.Files[0]) ? Feed.Thumbnail(clip.Files[0]) : null;
        RowTile(c, tile, tint, icon, pic, !files && info.Kind == Kind.Colour ? info.Rgb : null, a);
        bool showAct = hover || hv > 0.02f, textClip = !files;
        float tx = tile.Right + 8;
        float tr = r.Right - 8 - (showAct ? (textClip ? 66 : 44) + 4 : (clip.Pinned ? 16 : 0));
        string title;
        if (files) title = clip.Files.Length > 1 ? $"{clip.Files.Length} files" : Path.GetFileName(clip.Files[0].TrimEnd('\\'));
        else if (info.Kind is Kind.Link or Kind.Colour) title = info.Detail;
        else if (info.Kind == Kind.Path) title = Path.GetFileName(clip.Text.Trim().TrimEnd('\\'));
        else title = clip.Text.Trim().Split('\n')[0].Trim();
        K.Text(c, K.Ellipsize(title, K.Caption, MathF.Max(10, tr - tx)), tx, r.Top + 15, SKTextAlign.Left, K.Caption, Kit.T(240, a));
        if (copied) K.Text(c, "Copied", tx, r.Top + 29, SKTextAlign.Left, K.Caption, Kit.A(Kit.Green, 255 * a));
        else K.Text(c, K.Ellipsize(word + " · " + (current ? "Now" : Ago(clip.Time)), K.Caption, MathF.Max(10, tr - tx)), tx, r.Top + 29, SKTextAlign.Left, K.Caption,
            current ? Kit.A(Kit.Accent, 255 * a) : Kit.T(128, a));
        if (clip.Pinned && !showAct) K.Icon(c, "Pin", r.Right - 13, r.MidY, 10, Kit.A(Kit.Orange, 255 * a), fill: true);
        c.Restore();
        if (current)
        {
            var o = r; o.Inflate(-0.75f, -0.75f);
            K.StrokeP.StrokeWidth = 1.5f; K.StrokeP.Color = Kit.A(Kit.Accent, 230 * a);
            c.DrawRoundRect(o, K.R(9.25f), K.R(9.25f), K.StrokeP);
        }
        if (showAct)
        {
            var del = SKRect.Create(r.Right - 26, r.MidY - 10, 20, 20);
            var pin = SKRect.Create(del.Left - 22, del.Top, 20, 20);
            var snip = SKRect.Create(pin.Left - 22, del.Top, 20, 20);
            // In rows a pinned pin shows at full strength.
            Actions(c, i, clip, hover, hv, clip.Pinned ? 1 : hv, isSnippet, textClip, snip, pin, del, a);
        }
    }

    void SnippetRow(SKCanvas c, SKRect r, int i, float a)
    {
        string text = _snips[i];
        bool hover = K.In(r);
        float hv = K.Hover(Hit.SnippetItem, hover, i), pr = K.Press(Hit.SnippetItem, K.Held(Hit.SnippetItem, r, i), i);
        K.AddHit(Hit.SnippetItem, r, i);
        RowBase(c, r, hv, pr, a);
        var tile = SKRect.Create(r.Left + 6, r.MidY - 12, 24, 24);
        RowTile(c, tile, Mint, "Bookmark", null, null, a);
        float tx = tile.Right + 8, tr = r.Right - 8 - ((hover || hv > 0.02f) ? 26 : 0);
        K.Text(c, K.Ellipsize(FirstLine(text), K.Caption, MathF.Max(10, tr - tx)), tx, r.Top + 15, SKTextAlign.Left, K.Caption, Kit.T(240, a));
        if (Copied("snip\u0001" + text)) K.Text(c, "Copied", tx, r.Top + 29, SKTextAlign.Left, K.Caption, Kit.A(Kit.Green, 255 * a));
        else K.Text(c, K.Ellipsize(text.Trim().Split('\n')[0].Trim(), K.Caption, MathF.Max(10, tr - tx)), tx, r.Top + 29, SKTextAlign.Left, K.Caption, Kit.T(128, a));
        c.Restore();
        SnippetRemove(c, SKRect.Create(r.Right - 26, r.MidY - 10, 20, 20), i, hover, hv, a);
    }

    // ---------- input ----------
    public override bool Wheel(float notches, bool horizontal)
    {
        int units = _grid ? (_count + 1) / 2 : _count;
        if (units <= _visible) return false;
        _scroll = Math.Clamp(_scroll + (horizontal ? -notches : notches), 0, units - _visible);
        K.Animating = true;
        return true;
    }

    public override bool Click(Hit hit, int i, SKPoint p, bool right)
    {
        ClipSnap? clip = i >= 0 && i < _shown.Count ? _shown[i] : null;
        string? snip = i >= 0 && i < _snips.Length ? _snips[i] : null;
        switch (hit)
        {
            case Hit.ClipboardFilter:
                _filter = (Filter)Math.Clamp(i, 0, 6); _scroll = 0; _offset = float.NaN; return true;
            case Hit.ClipboardLayout:
                _grid = !_grid; _scroll = 0; _offset = float.NaN; return true;
            case Hit.ClipboardClear:
                Feed.Do(Feed.ClipClearUnpinned); return true;
            case Hit.ClipboardItem:
                if (clip != null) { _copied = clip.Key; _copiedAt = K.Now; Feed.Do(Feed.ClipCopy, clip.Key); }
                return true;
            case Hit.ClipboardRemove:
                if (clip != null) Feed.Do(Feed.ClipRemove, clip.Key); return true;
            case Hit.ClipboardPin:
                if (clip != null) Feed.Do(Feed.ClipPin, clip.Key); return true;
            case Hit.ClipboardSnippet:
                if (clip != null) Feed.Do(Feed.ClipSnippet, clip.Key); return true;
            case Hit.SnippetItem:
                if (snip != null) { _copied = "snip\u0001" + snip; _copiedAt = K.Now; Feed.Do(Feed.SnippetCopy, snip); }
                return true;
            case Hit.SnippetRemove:
                if (snip != null) Feed.Do(Feed.SnippetRemove, snip); return true;
            case Hit.StripPrevious:
                _scroll = Math.Clamp(_scroll - 2, 0, Math.Max(0, _count - _visible)); return true;
            case Hit.StripNext:
                _scroll = Math.Clamp(_scroll + 2, 0, Math.Max(0, _count - _visible)); return true;
        }
        return false;
    }
}
