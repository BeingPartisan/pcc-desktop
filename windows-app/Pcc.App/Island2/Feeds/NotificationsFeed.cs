// Feeds the Notifications, Shelf and Clipboard tabs: immutable snapshots of PCC's notification list,
// Shelf files and clipboard history (built on the WPF thread), and what their buttons do (run back on
// the WPF thread). File thumbnails are decoded by Skia on a worker thread and cached here.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Pcc.App.Island;
using SkiaSharp;

namespace Pcc.App.Island2;

/// <summary>One notification (NotchPixel's notice content; PCC has no glyphs, body lines or launch args).</summary>
sealed record NoticeSnap(long Id, string AppName, string AppId, string Title, string Body, DateTimeOffset Time, SKImage? Icon, bool CanOpen)
{
    public string TitleOf => Title.Length > 0 ? Title : AppName;
    public string BodyOf { get { var b = Body.Replace('\n', ' '); return b.Length > 0 ? b : AppName; } }
    public string GroupKey => AppName.Length > 0 ? AppName : Title;
}

sealed record ShelfSnap(string Path, string Name, string Ext, bool IsFolder);

/// <summary>One clipboard card. Kind is PCC's: "text", "link" or "files".</summary>
sealed record ClipSnap(string Kind, string Text, string[] Files, DateTimeOffset Time, bool Pinned)
{
    public string Key => Kind + "\u0001" + Text;
}

sealed partial class IslandFeed
{
    volatile NoticeSnap[] _notices = [];
    public NoticeSnap[] Notices { get => _notices; set { _notices = value; Touch(); } }
    volatile ShelfSnap[] _shelf = [];
    public ShelfSnap[] Shelf { get => _shelf; set { _shelf = value; Touch(); } }
    volatile ClipSnap[] _clips = [];
    public ClipSnap[] Clips { get => _clips; set { _clips = value; Touch(); } }
    volatile string[] _snippets = [];
    public string[] Snippets { get => _snippets; set { _snippets = value; Touch(); } }

    // Notifications
    public Action<long>? NoticeOpen, NoticeRemove;
    public Action? NoticeClearAll, NoticesSeen;
    // Shelf
    public Action<string>? ShelfOpen;
    public Action<string[]>? ShelfRemove;
    public Action? ShelfClearAll;
    public Action<string[]>? ShelfToPhone;
    volatile string _shelfNote = "";
    /// <summary>Send to phone: what happened ("Sending...", "Sent to your phone."), shown in the Shelf's header.</summary>
    public string ShelfNote { get => _shelfNote; set { _shelfNote = value; Touch(); } }
    // Clipboard
    public Action<string>? ClipCopy, ClipRemove, ClipPin, ClipSnippet;   // by ClipSnap.Key
    public Action? ClipClearUnpinned;
    public Action<string>? SnippetCopy, SnippetRemove;

    /// <summary>Runs an action with an argument on PCC's WPF thread.</summary>
    public void Do<T>(Action<T>? a, T arg) { if (a != null) OnUi(() => a(arg)); }

    // ---- thumbnails (any thread; decoded off-thread, cached) ----
    readonly ConcurrentDictionary<string, SKImage?> _thumbs = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Decodable = new(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "jpe", "jfif", "gif", "bmp", "webp", "heic", "ico", "wbmp" };

    /// <summary>A small picture of an image file, or null (not an image, or still loading).</summary>
    public SKImage? Thumbnail(string path)
    {
        if (_thumbs.TryGetValue(path, out var img)) return img;
        string ext = System.IO.Path.GetExtension(path).TrimStart('.');
        if (!Decodable.Contains(ext)) { _thumbs[path] = null; return null; }
        _thumbs[path] = null;
        Task.Run(() =>
        {
            try
            {
                using var codec = SKCodec.Create(path);
                if (codec == null) return;
                var info = codec.Info;
                float k = MathF.Min(1, 256f / MathF.Max(info.Width, info.Height));
                var size = codec.GetScaledDimensions(k);
                using var bmp = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (bmp == null) return;
                SKBitmap src = bmp;
                SKBitmap? scaled = null;
                if (MathF.Max(bmp.Width, bmp.Height) > 300)
                {
                    float s = 256f / MathF.Max(bmp.Width, bmp.Height);
                    scaled = bmp.Resize(new SKImageInfo(Math.Max(1, (int)(bmp.Width * s)), Math.Max(1, (int)(bmp.Height * s))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    if (scaled != null) src = scaled;
                }
                _thumbs[path] = SKImage.FromBitmap(src);
                scaled?.Dispose();
                Touch();
            }
            catch { }
        });
        return null;
    }
}

sealed partial class SkiaIsland
{
    readonly Dictionary<string, SKImage?> _noticeIcons = new();
    System.Windows.Threading.DispatcherTimer? _attach;
    bool _notesWired, _shelfWired;

    partial void WireNotifications()
    {
        Feed.NoticeOpen = id => { if (_host.IslandCtl?.Notifications?._notes.FirstOrDefault(n => n.Order == id) is { } n) OpenApp(n.AppId); };
        Feed.NoticeRemove = id => { if (_host.IslandCtl?.Notifications is { } ns && ns._notes.RemoveAll(n => n.Order == id) > 0) ns.Bump(); };
        Feed.NoticeClearAll = () => { if (_host.IslandCtl?.Notifications is { } ns) { ns._notes.Clear(); ns.Bump(); } };
        Feed.NoticesSeen = () => _host.IslandCtl?.Notifications?.MarkSeen();

        Feed.ShelfOpen = p => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); } catch { } };
        Feed.ShelfRemove = ps =>
        {
            if (_host.IslandCtl?.Shelf is not { } s) return;
            foreach (var p in ps) s.Remove(p);
        };
        Feed.ShelfClearAll = () => _host.IslandCtl?.Shelf?.ClearShelf();
        System.Windows.Threading.DispatcherTimer? noteTimer = null;
        Feed.ShelfToPhone = async ps =>
        {
            noteTimer?.Stop();
            Feed.ShelfNote = ps.Length == 1 ? "Sending to your phone..." : $"Sending {ps.Length} files...";
            string said;
            try { said = await _host.SendToPhone(ps); } catch (Exception ex) { said = "Couldn't send: " + ex.Message; }
            Feed.ShelfNote = said;
            noteTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
            noteTimer.Tick += (_, _) => { noteTimer?.Stop(); Feed.ShelfNote = ""; };
            noteTimer.Start();
        };

        ClipItem? Find(string key) => _host.IslandCtl?.Shelf?._clips.FirstOrDefault(c => c.Key == key);
        Feed.ClipCopy = key => { if (Find(key) is { } c) _host.IslandCtl!.Shelf!.CopyBack(c); };
        Feed.ClipRemove = key => _host.IslandCtl?.Shelf?.RemoveClip(key);
        Feed.ClipPin = key => _host.IslandCtl?.Shelf?.TogglePin(key);
        Feed.ClipSnippet = key => { if (Find(key) is { } c && c.Kind != "files") _host.IslandCtl!.Shelf!.ToggleSaved(c.Text); };
        Feed.ClipClearUnpinned = () => _host.IslandCtl?.Shelf?.ClearUnpinned();
        Feed.SnippetCopy = t => _host.IslandCtl?.Shelf?.CopySnippet(t);
        Feed.SnippetRemove = t => { if (_host.IslandCtl?.Shelf is { } s && s.IsSaved(t)) s.ToggleSaved(t); };

        Attach();
        if (!_notesWired || !_shelfWired)
        {
            // PCC's island may get its Shelf / Notifications a little later; keep looking until it does.
            _attach = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _attach.Tick += (_, _) => { Attach(); if (_notesWired && _shelfWired) _attach?.Stop(); };
            _attach.Start();
        }
    }

    void Attach()
    {
        var ctl = _host.IslandCtl;
        if (ctl == null) return;
        if (!_notesWired && ctl.Notifications is { } ns)
        {
            _notesWired = true;
            ns.Changed += BuildNotices;
            BuildNotices();
        }
        if (!_shelfWired && ctl.Shelf is { } s)
        {
            _shelfWired = true;
            s.Changed += () => { BuildShelf(); BuildClips(); };
            BuildShelf(); BuildClips();
        }
    }

    void OpenApp(string appId)
    {
        if (appId == "") return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + appId) { UseShellExecute = true }); }
        catch { }
    }

    void BuildNotices()
    {
        if (_host.IslandCtl?.Notifications is not { } ns) return;
        var list = new List<NoticeSnap>(ns._notes.Count);
        foreach (var n in ns._notes)
        {
            if (!_noticeIcons.TryGetValue(n.AppId, out var icon))
            {
                try { icon = SkImages.From(IslandNotifications.AppIcon(n.AppId), 64); } catch { icon = null; }
                _noticeIcons[n.AppId] = icon;
            }
            list.Add(new NoticeSnap(n.Order, n.App, n.AppId, n.Title, n.Body, new DateTimeOffset(n.At), icon, n.AppId != ""));
        }
        Feed.Notices = list.ToArray();
    }

    void BuildShelf()
    {
        if (_host.IslandCtl?.Shelf is not { } s) return;
        var list = new List<ShelfSnap>();
        foreach (var p in s.Files)
        {
            bool dir = Directory.Exists(p);
            if (!dir && !File.Exists(p)) continue;     // moved or deleted since it was dropped
            string name = System.IO.Path.GetFileName(p.TrimEnd('\\'));
            if (name == "") name = p;
            list.Add(new ShelfSnap(p, name, dir ? "" : System.IO.Path.GetExtension(p).TrimStart('.').ToLowerInvariant(), dir));
        }
        Feed.Shelf = list.ToArray();
    }

    void BuildClips()
    {
        if (_host.IslandCtl?.Shelf is not { } s) return;
        Feed.Clips = s._clips.Select(c => new ClipSnap(c.Kind, c.Text, c.Files, new DateTimeOffset(c.At), c.Pinned)).ToArray();
        Feed.Snippets = s._snippets.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
    }
}
