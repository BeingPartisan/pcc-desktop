// The island's Launcher tab: your pinned apps in a row, one click to open.
// Drop an app, a shortcut, a file or a folder on the tab to pin it; hover one and press × to unpin.
// Starts with a few of Windows' own handy apps, plus Snip (Windows' screenshot tool).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandLauncher : IIslandTab
{
    /// <summary>A pinned thing: a path (app, shortcut, file, folder) or a Windows link (ms-settings:), with a Lucide icon for links.</summary>
    public sealed record Pin(string Name, string Target, string? Icon = null);

    const int Max = 24;
    readonly string _file;
    readonly Log _log;
    internal readonly List<Pin> _pins = new();
    int _version;

    public string[] Tabs => ["launcher"];
    public event Action? Changed;

    public IslandLauncher(string file, Log log)
    {
        _file = file; _log = log;
        try
        {
            if (File.Exists(file)) _pins.AddRange(JsonSerializer.Deserialize<List<Pin>>(File.ReadAllText(file)) ?? []);
            else _pins.AddRange(Defaults());
        }
        catch (Exception ex) { _log.Warn("launcher", "couldn't read pinned apps: " + ex.Message); _pins.AddRange(Defaults()); }
    }

    static IEnumerable<Pin> Defaults()
    {
        yield return new Pin("Snip", "ms-screenclip:", "Scissors");
        yield return new Pin("Files", "explorer.exe", "Folder");
        yield return new Pin("Settings", "ms-settings:", "Settings");
        string sys = Environment.SystemDirectory;
        if (File.Exists(Path.Combine(sys, "calc.exe"))) yield return new Pin("Calculator", "calc.exe", "Calculator");
        if (File.Exists(Path.Combine(sys, "Taskmgr.exe"))) yield return new Pin("Task Manager", "taskmgr.exe", "Activity");
        yield return new Pin("Notepad", "notepad.exe", "NotebookPen");
    }

    void Save()
    {
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_pins)); } catch (Exception ex) { _log.Warn("launcher", "couldn't save pinned apps: " + ex.Message); }
        _version++;
        Changed?.Invoke();
    }

    /// <summary>Things dropped on the Launcher tab get pinned.</summary>
    public void PinPaths(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (_pins.Any(x => string.Equals(x.Target, p, StringComparison.OrdinalIgnoreCase))) continue;
            string name = Directory.Exists(p) ? new DirectoryInfo(p).Name : Path.GetFileNameWithoutExtension(p);
            _pins.Add(new Pin(name, p));
        }
        while (_pins.Count > Max) _pins.RemoveAt(0);
        Save();
    }

    internal void Unpin(Pin p) { _pins.Remove(p); Save(); }

    internal void Open(Pin p)
    {
        try { Process.Start(new ProcessStartInfo(p.Target) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn("launcher", $"couldn't open {p.Name}: {ex.Message}"); }
    }

    // ===== Captures: your latest screenshots and screen recordings =====

    bool _captures;
    public void ShowCaptures() { _captures = true; _version++; Changed?.Invoke(); }

    /// <summary>Starts a screen recording with Windows' Snipping Tool (pick an area, then Start).</summary>
    public void Record()
    {
        try { Process.Start(new ProcessStartInfo("ms-screenclip://capture/video?enabledModes=RecordAllModes&user-agent=PCC") { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn("launcher", "couldn't start a recording: " + ex.Message); }
    }

    internal static string RecordingsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Screen Recordings");

    internal static List<FileInfo> Captures()
    {
        var list = new List<FileInfo>();
        void Add(string? dir, params string[] exts)
        {
            try
            {
                if (dir == null || !Directory.Exists(dir)) return;
                list.AddRange(new DirectoryInfo(dir).EnumerateFiles().Where(f => exts.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTime).Take(12));
            }
            catch { }
        }
        Add(IslandShelf.ScreenshotsFolder(), ".png", ".jpg", ".jpeg");
        Add(RecordingsFolder, ".mp4", ".mkv", ".gif");
        return list.OrderByDescending(f => f.LastWriteTime).Take(12).ToList();
    }

    public string Key(string tab) => _captures ? $"launcher{_version}|c|{Captures().FirstOrDefault()?.FullName}" : $"launcher{_version}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        if (_captures) { BuildCaptures(w, body); return; }
        if (_pins.Count == 0)
            w.Empty("GripHorizontal", "Nothing pinned", "Drop an app or a shortcut here to pin it.");
        else if (_pins.Count <= 6)
        {
            // Up to six: spread evenly across the island.
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6, Margin = new Thickness(0, 4, 0, 0), ToolTip = "Drop an app here to pin it" };
            foreach (var p in _pins) grid.Children.Add(Tile(w, p));
            body.Add(grid);
        }
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var p in _pins) row.Children.Add(Tile(w, p));
            body.Add(IslandShelf.Sideways(row));
        }
        body.Add(Chips(w, ("Record screen", "Pick an area, then press Start (Windows' Snipping Tool)", Record), ("Captures", "Your latest screenshots and recordings", () => { _captures = true; _version++; Changed?.Invoke(); })));
    }

    void BuildCaptures(IslandWindow w, UIElementCollection body)
    {
        var items = Captures();
        if (items.Count == 0) w.Empty("Image", "No captures yet", "Screenshots and screen recordings show up here.");
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            foreach (var f in items) row.Children.Add(CaptureTile(w, f));
            body.Add(IslandShelf.Sideways(row));
        }
        body.Add(Chips(w, ("Apps", "Back to your apps", () => { _captures = false; _version++; Changed?.Invoke(); }), ("Record screen", "Pick an area, then press Start (Windows' Snipping Tool)", Record),
            ("Open folder", "Your recordings folder", () => { try { Process.Start(new ProcessStartInfo(Directory.Exists(RecordingsFolder) ? RecordingsFolder : IslandShelf.ScreenshotsFolder() ?? "explorer.exe") { UseShellExecute = true }); } catch { } })));
    }

    static UIElement Chips(IslandWindow w, params (string Text, string Tip, Action Click)[] chips)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (text, tip, click) in chips)
        {
            var b = new Button { Content = text, Style = (Style)w.FindResource("Chip"), Margin = new Thickness(3, 0, 3, 0), ToolTip = tip };
            b.Click += (_, e) => { e.Handled = true; click(); };
            row.Children.Add(b);
        }
        return row;
    }

    UIElement CaptureTile(IslandWindow w, FileInfo f)
    {
        bool video = f.Extension.ToLowerInvariant() is ".mp4" or ".mkv";
        var tile = new StackPanel { Width = 112, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = f.FullName };
        var face = new Border { Width = 112, Height = 63, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Tones.Tile), ClipToBounds = true };
        var g = new Grid();
        var thumb = ShellThumb.Get(f.FullName, 224);
        if (thumb != null) g.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = new ImageBrush(thumb) { Stretch = Stretch.UniformToFill } });
        else g.Children.Add(new Icon { Kind = video ? "Film" : "Image", Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (video) g.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), Child = new Icon { Kind = "Play", Size = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        face.Child = g;
        tile.Children.Add(face);
        var d = DateTime.Now - f.LastWriteTime;
        string when = d.TotalHours < 1 ? $"{Math.Max(1, (int)d.TotalMinutes)} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : f.LastWriteTime.ToString("d MMM");
        tile.Children.Add(new TextBlock { Text = (video ? "Recording · " : "Screenshot · ") + when, FontSize = 10.5, Foreground = (Brush)w.FindResource("Dim"), Margin = new Thickness(2, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        // Click opens it; drag it out to drop it anywhere (a copy).
        Point? down = null;
        tile.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(tile);
        tile.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point p0 || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(tile);
            if (Math.Abs(p.X - p0.X) < 4 && Math.Abs(p.Y - p0.Y) < 4) return;
            down = null;
            try { DragDrop.DoDragDrop(tile, new DataObject(DataFormats.FileDrop, new[] { f.FullName }), DragDropEffects.Copy); } catch { }
        };
        tile.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (down == null) return;
            down = null; e.Handled = true;
            try { Process.Start(new ProcessStartInfo(f.FullName) { UseShellExecute = true }); } catch { }
        };
        return tile;
    }

    UIElement Tile(IslandWindow w, Pin p)
    {
        var tile = new Border { Width = 58, Height = 74, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Margin = new Thickness(0, 0, _pins.Count <= 6 ? 0 : 4, 0), Cursor = Cursors.Hand, ToolTip = p.Target.StartsWith("ms-") ? p.Name : p.Target };
        var g = new Grid();
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var face = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Tones.Tile), HorizontalAlignment = HorizontalAlignment.Center };
        var img = p.Icon == null ? IslandShelf.ShellIcon(p.Target) : null;
        face.Child = img != null
            ? new Image { Source = img, Width = 28, Height = 28 }
            : new Icon { Kind = p.Icon ?? "AppWindow", Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(face);
        s.Children.Add(new TextBlock { Text = p.Name, FontSize = 10.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 56, Margin = new Thickness(0, 5, 0, 0) });
        g.Children.Add(s);
        var x = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Tones.Chip), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 4, 0),
            Child = new Icon { Kind = "X", Size = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Visibility = Visibility.Collapsed, ToolTip = "Unpin" };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; Unpin(p); };
        g.Children.Add(x);
        tile.Child = g;
        tile.MouseEnter += (_, _) => { face.Background = new SolidColorBrush(Tones.TileHover); x.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { face.Background = new SolidColorBrush(Tones.Tile); x.Visibility = Visibility.Collapsed; };
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; Open(p); };
        return tile;
    }
}

/// <summary>Windows' own thumbnail for a file (pictures and videos too), as Explorer shows it.</summary>
static class ShellThumb
{
    public static ImageSource? Get(string path, int size)
    {
        try
        {
            var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var obj) != 0) return null;
            ((IShellItemImageFactory)obj).GetImage(new SIZE { cx = size, cy = size }, 0x1 /* big enough */, out var h);
            if (h == IntPtr.Zero) return null;
            try
            {
                var bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                return bs;
            }
            finally { DeleteObject(h); }
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { void GetImage(SIZE size, int flags, out IntPtr phbm); }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)] out object ppv);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
}
