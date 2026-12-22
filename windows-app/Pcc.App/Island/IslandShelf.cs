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

public sealed record ClipItem(string Kind, string Text, string[] Files, DateTime At, bool Pinned = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Key => Kind + "\u0001" + Text;
}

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
    // Pinned clips: the only part of the clipboard kept across restarts, encrypted for this Windows user.
    // The rest of the history is never written to disk, on purpose.
    readonly Pcc.App.Platform.Secrets.FileSecret? _pinFile;
    string _filter = "all";
    int _version;
    DateTime _ignoreClipUntil = DateTime.MinValue;

    public event Action? Changed;
    public bool ClipboardOn { get; set; } = true;

    public IslandShelf(string file, Log log, string? snippetsFile = null, string? pinsFile = null)
    {
        _file = file; _log = log;
        if (pinsFile != null)
        {
            _pinFile = new Pcc.App.Platform.Secrets.FileSecret(pinsFile, "pcc-island-clip-pins");
            try { if (_pinFile.Load() is string j) _clips.AddRange((JsonSerializer.Deserialize<ClipItem[]>(j) ?? []).Select(c => c with { Pinned = true })); }
            catch (Exception ex) { _log.Warn("clipboard", "couldn't read pinned clips: " + ex.Message); }
        }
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
            bool wasPinned = _clips.Any(c => c.Key == item.Key && c.Pinned);
            _clips.RemoveAll(c => c.Key == item.Key);
            _clips.Insert(0, item with { Pinned = wasPinned });
            // Too many: the oldest unpinned ones go (pins stay).
            while (_clips.Count > MaxClips && _clips.FindLastIndex(c => !c.Pinned) is var i and >= 0) _clips.RemoveAt(i);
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

    public void ClearClips() { _clips.Clear(); SavePins(); Bump(); }

    /// <summary>Pins or unpins a clip by its key.</summary>
    internal void TogglePin(string key)
    {
        int i = _clips.FindIndex(c => c.Key == key);
        if (i < 0) return;
        _clips[i] = _clips[i] with { Pinned = !_clips[i].Pinned };
        SavePins(); Bump();
    }

    internal void RemoveClip(string key)
    {
        if (_clips.RemoveAll(c => c.Key == key) > 0) { SavePins(); Bump(); }
    }

    internal void ClearUnpinned() { _clips.RemoveAll(c => !c.Pinned); Bump(); }

    /// <summary>Dev command only: a text clip as if it had been copied, without touching the real clipboard.</summary>
    internal void AddClipForTest(string text) { _clips.RemoveAll(c => c.Key == "text\u0001" + text); _clips.Insert(0, new ClipItem("text", text, [], DateTime.Now)); Bump(); }

    void SavePins()
    {
        if (_pinFile == null) return;
        var pins = _clips.Where(c => c.Pinned).ToArray();
        try { _pinFile.Save(pins.Length == 0 ? null : JsonSerializer.Serialize(pins)); }
        catch (Exception ex) { _log.Warn("clipboard", "couldn't save pinned clips: " + ex.Message); }
    }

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
