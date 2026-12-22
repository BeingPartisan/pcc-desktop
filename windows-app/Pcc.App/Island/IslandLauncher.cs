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
