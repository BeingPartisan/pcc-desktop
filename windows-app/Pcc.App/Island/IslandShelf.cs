// The island's Shelf (files dropped on it wait there until dragged out) and Clipboard history
// (what you copied lately, click to copy it again). Shared by every island window.
// The shelf keeps only the files' paths (in shelf.json); the clipboard history lives in memory only
// and skips anything a password manager marks as private.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed record ClipItem(string Kind, string Text, string[] Files, DateTime At);

public sealed class IslandShelf : IIslandTab
{
    public string[] Tabs => ["shelf", "clipboard"];
    const int MaxClips = 40, MaxShelf = 30, MaxSnippets = 40;
    readonly string _file;
    // Saved snippets: text you bookmark from the clipboard; kept across restarts, encrypted for this Windows user.
    readonly Pcc.App.Platform.Secrets.FileSecret? _snipFile;
    internal readonly List<string> _snippets = new();
    readonly Log _log;
    readonly List<string> _shelf = new();
    internal readonly List<ClipItem> _clips = new();
    string _filter = "all";
    int _version;
    DateTime _ignoreClipUntil = DateTime.MinValue;

    public event Action? Changed;
    public bool ClipboardOn { get; set; } = true;

    public IslandShelf(string file, Log log, string? snippetsFile = null)
    {
        _file = file; _log = log;
        if (snippetsFile != null)
        {
            _snipFile = new Pcc.App.Platform.Secrets.FileSecret(snippetsFile, "pcc-island-snippets");
            try { if (_snipFile.Load() is string j) _snippets.AddRange(JsonSerializer.Deserialize<string[]>(j) ?? []); }
            catch (Exception ex) { _log.Warn("shelf", "couldn't read saved snippets: " + ex.Message); }
        }
        try
        {
            if (File.Exists(file))
                _shelf.AddRange((JsonSerializer.Deserialize<string[]>(File.ReadAllText(file)) ?? []).Where(p => File.Exists(p) || Directory.Exists(p)));
        }
        catch (Exception ex) { _log.Warn("shelf", "couldn't read the shelf: " + ex.Message); }
    }

    void Save()
    {
        TidyShots();
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_shelf)); } catch (Exception ex) { _log.Warn("shelf", "couldn't save the shelf: " + ex.Message); }
        Bump();
    }

    internal void Bump() { _version++; Changed?.Invoke(); }

    // ===== Shelf =====

    public void Add(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            _shelf.Remove(p);
            _shelf.Insert(0, p);
        }
        while (_shelf.Count > MaxShelf) _shelf.RemoveAt(_shelf.Count - 1);
        Save();
    }

    /// <summary>The files on the Shelf, newest first.</summary>
    public IReadOnlyList<string> Files => _shelf;
    public void Remove(string path) { _shelf.Remove(path); Save(); }
    public void ClearShelf() { _shelf.Clear(); Save(); }

    // ===== Screenshots =====

    FileSystemWatcher? _shots;
    /// <summary>A new screenshot was put on the Shelf.</summary>
    public event Action<string>? ScreenshotAdded;

    /// <summary>Screenshots Windows saves (Win+PrtScn, Snipping Tool) land on the Shelf while this is on.</summary>
    public void WatchScreenshots(bool on)
    {
        _shotsOn = on;
        if (!on) { _shots?.Dispose(); _shots = null; return; }
        if (_shots != null) return;
        var folder = ScreenshotsFolder();
        if (folder == null || !Directory.Exists(folder)) { _log.Info("shelf", "no Screenshots folder to watch"); return; }
        try
        {
            var ui = Application.Current.Dispatcher;
            _shots = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false };
            _shots.Created += (_, e) =>
            {
                if (System.IO.Path.GetExtension(e.FullPath).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) return;
                ui.BeginInvoke(new Action(() => { _lastShotFile = DateTime.Now; Add([e.FullPath]); ScreenshotAdded?.Invoke(e.FullPath); }));
            };
            _shots.EnableRaisingEvents = true;
        }
        catch (Exception ex) { _log.Warn("shelf", "can't watch screenshots: " + ex.Message); }
    }

    bool _shotsOn;
    DateTime _lastShotFile = DateTime.MinValue;
    string ShotsDir => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_file) ?? ".", "shelf-screenshots");

    /// <summary>
    /// A screenshot copied without saving (Win+Shift+S, PrtScn, Snipping Tool's Copy): PCC keeps a copy
    /// in its own folder and puts it on the Shelf. Only images from Windows' screenshot tools, never
    /// pictures copied from other apps. If Snipping Tool also saved it to Screenshots, that copy is used.
    /// </summary>
    void MaybeClipboardShot(IDataObject data)
    {
        if (!_shotsOn || !data.GetDataPresent(DataFormats.Bitmap)) return;
        if (!FromScreenshotTool()) return;
        BitmapSource? img = null;
        try { img = Clipboard.GetImage(); } catch { }
        if (img == null) return;
        img.Freeze();
        var copiedAt = DateTime.Now;
        // Give Snipping Tool a moment to save its own file; use that one if it does.
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_lastShotFile >= copiedAt.AddSeconds(-3)) return;
            try
            {
                Directory.CreateDirectory(ShotsDir);
                var path = System.IO.Path.Combine(ShotsDir, $"Screenshot {copiedAt:yyyy-MM-dd HHmmss}.png");
                using (var fs = File.Create(path)) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img)); enc.Save(fs); }
                Add([path]);
                ScreenshotAdded?.Invoke(path);
            }
            catch (Exception ex) { _log.Warn("shelf", "couldn't keep the copied screenshot: " + ex.Message); }
        };
        t.Start();
    }

    static bool FromScreenshotTool()
    {
        try
        {
            var owner = GetClipboardOwner();
            if (owner == IntPtr.Zero) return false;
            GetWindowThreadProcessId(owner, out uint pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName.ToLowerInvariant() is "snippingtool" or "screenclippinghost" or "screensketch";
        }
        catch { return false; }
    }

    /// <summary>Deletes PCC's own kept screenshots that are no longer on the Shelf.</summary>
    void TidyShots()
    {
        try
        {
            if (!Directory.Exists(ShotsDir)) return;
            foreach (var f in Directory.GetFiles(ShotsDir, "*.png"))
                if (!_shelf.Contains(f, StringComparer.OrdinalIgnoreCase)) File.Delete(f);
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    internal static string? ScreenshotsFolder()
    {
        // Windows' own Screenshots folder (it can be moved), else Pictures\Screenshots.
        try
        {
            var id = new Guid("b7bede81-df94-4682-a7d8-57a52620b86f");
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0) { var s = System.Runtime.InteropServices.Marshal.PtrToStringUni(p); System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p); return s; }
        }
        catch { }
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    // ===== Clipboard =====

    /// <summary>The clipboard changed: remember what's on it (text or files).</summary>
    public void OnClipboard()
    {
        if (DateTime.Now < _ignoreClipUntil) return;
        try
        {
            var data = Clipboard.GetDataObject();
            if (data == null) return;
            MaybeClipboardShot(data);
            if (!ClipboardOn) return;
            // Password managers ask clipboard watchers to look away.
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") && data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;
            ClipItem? item = null;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                item = new ClipItem("files", string.Join("\n", files.Select(System.IO.Path.GetFileName)), files, DateTime.Now);
            else if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string t && t.Trim() != "")
                item = new ClipItem(LooksLikeLink(t) ? "link" : "text", t.Length > 20000 ? t[..20000] : t, [], DateTime.Now);
            if (item == null) return;
            _clips.RemoveAll(c => c.Kind == item.Kind && c.Text == item.Text);
            _clips.Insert(0, item);
            while (_clips.Count > MaxClips) _clips.RemoveAt(_clips.Count - 1);
            Bump();
        }
        catch { /* the clipboard is busy; next time */ }
    }

    static bool LooksLikeLink(string t) => !t.Contains('\n') && (t.Trim().StartsWith("http://") || t.Trim().StartsWith("https://") || t.Trim().StartsWith("www."));

    internal void CopyBack(ClipItem c)
    {
        try
        {
            _ignoreClipUntil = DateTime.Now.AddMilliseconds(600);
            if (c.Kind == "files") { var sc = new StringCollection(); sc.AddRange(c.Files); Clipboard.SetFileDropList(sc); }
            else Clipboard.SetText(c.Text);
            // It's the newest again.
            _clips.Remove(c); _clips.Insert(0, c with { At = DateTime.Now }); Bump();
        }
        catch (Exception ex) { _log.Warn("clipboard", "couldn't copy: " + ex.Message); }
    }

    public void ClearClips() { _clips.Clear(); Bump(); }

    // ===== Saved snippets =====

    public bool IsSaved(string text) => _snippets.Contains(text);

    /// <summary>Which clipboard cards show: all, text, link, files or saved.</summary>
    public void SetFilter(string f) { _filter = f; Bump(); }

    public void ToggleSaved(string text)
    {
        if (!_snippets.Remove(text))
        {
            _snippets.Insert(0, text);
            while (_snippets.Count > MaxSnippets) _snippets.RemoveAt(_snippets.Count - 1);
        }
        SaveSnippets();
    }

    void SaveSnippets()
    {
        try { _snipFile?.Save(_snippets.Count == 0 ? null : JsonSerializer.Serialize(_snippets)); }
        catch (Exception ex) { _log.Warn("shelf", "couldn't save snippets: " + ex.Message); }
        Bump();
    }

    internal void CopySnippet(string text)
    {
        try { _ignoreClipUntil = DateTime.Now.AddMilliseconds(600); Clipboard.SetText(text); }
        catch (Exception ex) { _log.Warn("clipboard", "couldn't copy: " + ex.Message); }
    }

    // ===== Drawing the pages =====

    public string Key(string tab) => tab is "shelf" or "clipboard" ? $"{tab}{_version}|{_filter}|{DateTime.Now:HHmm}" : "";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        if (tab == "shelf") BuildShelf(w, body);
        else if (tab == "clipboard") BuildClipboard(w, body);
    }

    static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x99, 0xEF, 0xED, 0xE8));
    static readonly Brush TileBg = new SolidColorBrush(Tones.Tile);

    static Grid Header(string title, params UIElement[] right)
    {
        var g = new Grid { Margin = new Thickness(4, 0, 0, 8) };
        g.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var e in right) r.Children.Add(e);
        g.Children.Add(r);
        return g;
    }

    static Button Pill(IslandWindow w, string text, Action click, bool on = false)
    {
        var b = new Button { Content = text, Style = (Style)w.FindResource("Chip"), Tag = on ? "on" : null, Margin = new Thickness(6, 0, 0, 0) };
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    void BuildShelf(IslandWindow w, UIElementCollection body)
    {
        // Files moved or deleted since they were dropped leave the shelf.
        if (_shelf.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p)) > 0)
            try { File.WriteAllText(_file, JsonSerializer.Serialize(_shelf)); } catch { }
        body.Add(Header("Shelf", _shelf.Count > 0 ? Pill(w, "Clear", ClearShelf) : new FrameworkElement()));
        if (_shelf.Count == 0)
        {
            // The dashed drop zone.
            var zone = new Grid { Height = 84 };
            zone.Children.Add(new Rectangle { RadiusX = 18, RadiusY = 18, Stroke = new SolidColorBrush(Color.FromArgb(0x66, 0xEF, 0xED, 0xE8)), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 } });
            var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(new Icon { Kind = "Download", Size = 18, HorizontalAlignment = HorizontalAlignment.Center });
            s.Children.Add(new TextBlock { Text = "Drop files here", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) });
            s.Children.Add(new TextBlock { Text = "They’ll chill here till you need them", FontSize = 11.5, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center });
            zone.Children.Add(s);
            body.Add(zone);
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var p in _shelf) row.Children.Add(FileTile(p));
        body.Add(Sideways(row));
    }

    /// <summary>A horizontal strip: the wheel scrolls it sideways (instead of switching tabs).</summary>
    internal static ScrollViewer Sideways(UIElement content)
    {
        var sv = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content, Focusable = false };
        sv.PreviewMouseWheel += (_, e) =>
        {
            // Glides like the island's pages (every bit of a touchpad's scroll counts).
            if (Window.GetWindow(sv) is IslandWindow iw) iw.SmoothStrip(sv, e.Delta);
            else sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.6);
            e.Handled = true;
        };
        // Cards cut off at either side fade out instead of ending in a hard line.
        sv.ScrollChanged += (_, _) => EdgeFade(sv);
        sv.SizeChanged += (_, _) => EdgeFade(sv);
        return sv;
    }

    static void EdgeFade(ScrollViewer sv)
    {
        double w = sv.ActualWidth;
        if (w <= 0) return;
        bool left = sv.HorizontalOffset > 0.5, right = sv.HorizontalOffset < sv.ScrollableWidth - 0.5;
        if (!left && !right) { sv.OpacityMask = null; return; }
        double f = Math.Min(0.25, 28 / w);
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        g.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        g.GradientStops.Add(new GradientStop(Colors.Black, f));
        g.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
        g.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        sv.OpacityMask = g;
    }

    UIElement FileTile(string path)
    {
        var tile = new Border { Width = 80, Height = 84, CornerRadius = new CornerRadius(14), Background = TileBg, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = path };
        var g = new Grid();
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        s.Children.Add(new Image { Source = ShellIcon(path), Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Center });
        s.Children.Add(new TextBlock { Text = System.IO.Path.GetFileName(path.TrimEnd('\\')), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        g.Children.Add(s);
        var x = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Tones.Chip), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0),
            Child = new Icon { Kind = "X", Size = 10 }, Visibility = Visibility.Hidden, ToolTip = "Take it off the shelf" };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; Remove(path); };
        g.Children.Add(x);
        tile.Child = g;
        tile.MouseEnter += (_, _) => { tile.Background = new SolidColorBrush(Tones.TileHover); x.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { tile.Background = TileBg; x.Visibility = Visibility.Hidden; };
        // Drag it out to wherever it's going; a double click opens it.
        Point? down = null;
        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; Open(path); return; }
            down = e.GetPosition(tile);
        };
        tile.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point d || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(tile);
            if (Math.Abs(p.X - d.X) < 4 && Math.Abs(p.Y - d.Y) < 4) return;
            down = null;
            // Always a copy: the file stays where it is (and on the shelf).
            try { DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy); } catch { }
            if (!File.Exists(path) && !Directory.Exists(path)) Remove(path);
        };
        tile.PreviewMouseLeftButtonUp += (_, _) => down = null;
        return tile;
    }

    static void Open(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    static readonly Dictionary<string, ImageSource?> Icons = new();
    internal static ImageSource? ShellIcon(string path)
    {
        string key = Directory.Exists(path) ? "<dir>" : System.IO.Path.GetExtension(path).ToLowerInvariant() is var ext && ext is ".exe" or ".lnk" or ".ico" ? path : System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (Icons.TryGetValue(key, out var img)) return img;
        try
        {
            var info = new SHFILEINFO();
            if (SHGetFileInfo(path, 0, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf(info), 0x100 /* SHGFI_ICON */) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            {
                img = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                img.Freeze();
                DestroyIcon(info.hIcon);
            }
        }
        catch { img = null; }
        Icons[key] = img;
        return img;
    }

    void BuildClipboard(IslandWindow w, UIElementCollection body)
    {
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in new[] { ("all", "All"), ("text", "Text"), ("link", "Links"), ("files", "Files"), ("saved", "Saved") })
        {
            var b = Pill(w, label, () => { _filter = id; Bump(); }, on: _filter == id);
            b.Margin = new Thickness(0, 0, 6, 0);
            chips.Children.Add(b);
        }
        var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(chips);
        if (_clips.Count > 0 && _filter != "saved")
        {
            var clear = Pill(w, "Clear", ClearClips);
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(clear);
        }
        body.Add(head);
        if (_filter == "saved")
        {
            if (_snippets.Count == 0) { w.Empty("Bookmark", "No snippets yet", "Bookmark a text card and it stays here, even after PCC closes."); return; }
            var srow = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var t in _snippets) srow.Children.Add(SnippetCard(t));
            body.Add(Sideways(srow));
            return;
        }
        var shown = _clips.Where(c => _filter == "all" || c.Kind == _filter).ToList();
        if (shown.Count == 0)
        {
            w.Empty("Clipboard", _clips.Count == 0 ? "Nothing copied yet" : "Nothing like that", "Copy something and it shows up here. Only kept until PCC closes.");
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        bool first = true;
        foreach (var c in shown) { row.Children.Add(ClipCard(c, first)); first = false; }
        body.Add(Sideways(row));
    }

    UIElement ClipCard(ClipItem c, bool newest)
    {
        var card = new Border { Width = 116, Height = 108, CornerRadius = new CornerRadius(14), Background = TileBg, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
            BorderThickness = new Thickness(newest ? 1.5 : 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0xEF, 0xED, 0xE8)), ToolTip = "Click to copy it again" };
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        g.RowDefinitions.Add(new RowDefinition());
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = new Border { Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2D)), CornerRadius = new CornerRadius(12.5, 12.5, 0, 0) };
        var tg = new Grid { Margin = new Thickness(9, 0, 9, 0) };
        var kind = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        kind.Children.Add(new Icon { Kind = c.Kind switch { "link" => "Link", "files" => "File", _ => "Type" }, Size = 11, Foreground = Dim });
        kind.Children.Add(new TextBlock { Text = c.Kind switch { "link" => "Link", "files" => "Files", _ => "Text" }, FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Dim, Margin = new Thickness(4, 0, 0, 0) });
        tg.Children.Add(kind);
        var when = new TextBlock { Text = (newest ? "● " : "") + Ago(c.At), FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        tg.Children.Add(when);
        if (c.Kind != "files")
        {
            // Bookmark: shows on hover (or always once saved); keeps the text in Saved.
            bool saved = IsSaved(c.Text);
            var mark = new Border { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(3, 2, 0, 2),
                ToolTip = saved ? "Saved. Click to forget it" : "Save it as a snippet", Visibility = saved ? Visibility.Visible : Visibility.Collapsed,
                Child = new Icon { Kind = saved ? "BookmarkCheck" : "Bookmark", Size = 12, Foreground = saved ? Brushes.White : Dim } };
            mark.MouseLeftButtonUp += (_, e) => { e.Handled = true; ToggleSaved(c.Text); };
            tg.Children.Add(mark);
            card.MouseEnter += (_, _) => { mark.Visibility = Visibility.Visible; when.Visibility = Visibility.Hidden; };
            card.MouseLeave += (_, _) => { if (!saved) mark.Visibility = Visibility.Collapsed; when.Visibility = saved ? Visibility.Hidden : Visibility.Visible; };
            if (saved) when.Visibility = Visibility.Hidden;
        }
        top.Child = tg;
        g.Children.Add(top);
        var text = new TextBlock { Text = c.Text.Length > 300 ? c.Text[..300] : c.Text, FontSize = 12, FontWeight = newest ? FontWeights.Normal : FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(9, 7, 9, 0) };
        Grid.SetRow(text, 1);
        g.Children.Add(text);
        var foot = new TextBlock { Text = c.Kind == "files" ? $"{c.Files.Length} file{(c.Files.Length == 1 ? "" : "s")}" : $"{c.Text.Length} chars", FontSize = 11, Foreground = Dim, Margin = new Thickness(9, 2, 9, 7) };
        Grid.SetRow(foot, 2);
        g.Children.Add(foot);
        card.Child = g;
        card.MouseEnter += (_, _) => card.Background = new SolidColorBrush(Tones.TileHover);
        card.MouseLeave += (_, _) => card.Background = TileBg;
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; CopyBack(c); };
        return card;
    }

    UIElement SnippetCard(string t)
    {
        var card = new Border { Width = 116, Height = 108, CornerRadius = new CornerRadius(14), Background = TileBg, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = "Click to copy" };
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        g.RowDefinitions.Add(new RowDefinition());
        var top = new Border { Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2D)), CornerRadius = new CornerRadius(14, 14, 0, 0) };
        var tg = new Grid { Margin = new Thickness(9, 0, 7, 0) };
        var kind = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        kind.Children.Add(new Icon { Kind = "Bookmark", Size = 11, Foreground = Dim });
        kind.Children.Add(new TextBlock { Text = LooksLikeLink(t) ? "Link" : "Snippet", FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Dim, Margin = new Thickness(4, 0, 0, 0) });
        tg.Children.Add(kind);
        var x = new Border { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 2, 0, 2), ToolTip = "Remove this snippet",
            Child = new Icon { Kind = "X", Size = 12, Foreground = Dim } };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; ToggleSaved(t); };
        tg.Children.Add(x);
        top.Child = tg;
        g.Children.Add(top);
        var text = new TextBlock { Text = t.Length > 300 ? t[..300] : t, FontSize = 12, FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(9, 7, 9, 9) };
        Grid.SetRow(text, 1);
        g.Children.Add(text);
        card.Child = g;
        card.MouseEnter += (_, _) => card.Background = new SolidColorBrush(Tones.TileHover);
        card.MouseLeave += (_, _) => card.Background = TileBg;
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; CopySnippet(t); };
        return card;
    }

    static string Ago(DateTime at)
    {
        var d = DateTime.Now - at;
        return d.TotalMinutes < 1 ? "Now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m" : d.TotalDays < 1 ? $"{(int)d.TotalHours}h" : $"{(int)d.TotalDays}d";
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string pszPath, uint attr, ref SHFILEINFO psfi, uint cb, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}
