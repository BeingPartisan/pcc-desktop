// What PCC's taskbar needs from Windows: the open windows (the same ones Alt+Tab shows), which app
// each belongs to, app icons, the apps pinned to Windows' taskbar, switching to a window, a few
// Windows shortcuts (Start, quick settings, notifications), and putting Windows' own taskbar away
// and back again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pcc.App.Platform;

namespace Pcc.App.Taskbar;

/// <summary>One open window.</summary>
internal sealed record OpenWindow(IntPtr Handle, string Title, string AppId, string ExePath);

internal static class ShellWindows
{
    // ===== Open windows =====

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder s, ref int size);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr pbc, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

    static readonly uint Self = (uint)Environment.ProcessId;
    static readonly Dictionary<uint, string> ExeCache = new();

    /// <summary>Windows you can switch to, front-most first (Alt+Tab's rules).</summary>
    public static List<OpenWindow> List()
    {
        var list = new List<OpenWindow>();
        EnumWindows((h, _) =>
        {
            try { if (Switchable(h)) list.Add(Describe(h)); } catch { }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static bool Switchable(IntPtr h)
    {
        if (!IsWindowVisible(h)) return false;
        int ex = GetWindowLong(h, -20);
        bool appWindow = (ex & 0x40000) != 0;   // WS_EX_APPWINDOW
        if ((ex & 0x80) != 0 && !appWindow) return false;   // a tool window
        if (GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero && !appWindow) return false;
        if ((ex & 0x08000000) != 0 && !appWindow) return false;   // never takes focus
        if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) == 0 && cloaked != 0) return false;   // on another desktop, or a closed Store app's frame
        if (GetWindowTextLength(h) == 0) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == Self) return ClassOf(h) == "Chrome_WidgetWin_1" || Title(h).StartsWith("PCC");   // the dashboard yes, the island no
        var cls = ClassOf(h);
        return cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    static string ClassOf(IntPtr h) { var s = new StringBuilder(128); GetClassName(h, s, s.Capacity); return s.ToString(); }
    static string Title(IntPtr h) { var s = new StringBuilder(Math.Min(GetWindowTextLength(h) + 1, 512)); GetWindowText(h, s, s.Capacity); return s.ToString(); }

    static OpenWindow Describe(IntPtr h)
    {
        GetWindowThreadProcessId(h, out var pid);
        string exe = ExePath(pid);
        string id = WindowAppId(h);
        if (id == "") id = exe;
        return new OpenWindow(h, Title(h), id, exe);
    }

    public static string ExePath(uint pid)
    {
        lock (ExeCache) if (ExeCache.TryGetValue(pid, out var c)) return c;
        string path = "";
        var p = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (p != IntPtr.Zero)
        {
            var s = new StringBuilder(1024); int n = s.Capacity;
            if (QueryFullProcessImageName(p, 0, s, ref n)) path = s.ToString();
            CloseHandle(p);
        }
        lock (ExeCache) { if (ExeCache.Count > 500) ExeCache.Clear(); ExeCache[pid] = path; }
        return path;
    }

    // System.AppUserModel.ID: what Windows itself groups taskbar buttons by.
    static readonly PROPERTYKEY AppIdKey = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
    static readonly PROPERTYKEY LinkTargetKey = new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);
    static Guid StoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

    static string WindowAppId(IntPtr h)
    {
        try
        {
            if (SHGetPropertyStoreForWindow(h, ref StoreIid, out var store) != 0) return "";
            try { return Read(store, AppIdKey); } finally { Marshal.ReleaseComObject(store); }
        }
        catch { return ""; }
    }

    static string Read(IPropertyStore store, PROPERTYKEY key)
    {
        var k = key;
        if (store.GetValue(ref k, out var pv) != 0) return "";
        try { return pv.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(pv.p) ?? "" : ""; }
        finally { PropVariantClear(ref pv); }
    }

    // ===== Pinned apps (the shortcuts Windows keeps for its own taskbar) =====

    public static string WindowsPinsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>What a shortcut opens: its app id (if it has one) and the program's path.</summary>
    public static (string appId, string target) ShortcutInfo(string lnk)
    {
        try
        {
            if (SHGetPropertyStoreFromParsingName(lnk, IntPtr.Zero, 0, ref StoreIid, out var store) != 0) return ("", "");
            try { return (Read(store, AppIdKey), Read(store, LinkTargetKey)); } finally { Marshal.ReleaseComObject(store); }
        }
        catch { return ("", ""); }
    }

    // ===== Icons =====

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName")]
    static extern int SHCreateItem(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
    [DllImport("gdi32.dll")] static extern int GetBitmapBits(IntPtr h, int count, byte[] bits);
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A crisp icon (with see-through edges) for an app: by its app id, a shortcut, or a program's path.</summary>
    public static ImageSource? Icon(string what, int px = 48)
    {
        if (string.IsNullOrEmpty(what)) return null;
        string key = what + "|" + px;
        if (Icons.TryGetValue(key, out var img)) return img;
        img = null;
        string path = File.Exists(what) || Directory.Exists(what) ? what : @"shell:AppsFolder\" + what;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItem(path, IntPtr.Zero, ref iid, out var f) == 0)
            {
                // 0x4 = the icon only (not a thumbnail of the file)
                if (((IShellItemImageFactory)f).GetImage(new SIZE { cx = px, cy = px }, 0x4, out var hbmp) == 0 && hbmp != IntPtr.Zero)
                {
                    img = FromHBitmap(hbmp);
                    DeleteObject(hbmp);
                }
                Marshal.ReleaseComObject(f);
            }
        }
        catch { }
        Icons[key] = img;
        return img;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
    }
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name Windows shows for an app id (a Store app) or a file.</summary>
    public static string DisplayName(string what)
    {
        if (string.IsNullOrEmpty(what)) return "";
        if (Names.TryGetValue(what, out var n)) return n;
        n = "";
        string path = File.Exists(what) || Directory.Exists(what) ? what : @"shell:AppsFolder\" + what;
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItem(path, IntPtr.Zero, ref iid, out var o) == 0)
            {
                if (((IShellItem)o).GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out var p) == 0 && p != IntPtr.Zero)
                {
                    n = Marshal.PtrToStringUni(p) ?? "";
                    Marshal.FreeCoTaskMem(p);
                }
                Marshal.ReleaseComObject(o);
            }
        }
        catch { }
        if (n == "") n = File.Exists(what) ? Path.GetFileNameWithoutExtension(what) : what.Split('!')[0].Split('_')[0];
        Names[what] = n;
        return n;
    }

    /// <summary>Windows' own pins in Windows' order: shortcut files and Store app ids, read from the Taskband record
    /// (as NotchPixel does: the names sit in it as text, in pin order). Shortcuts it doesn't mention go last.</summary>
    public static List<string> WindowsPinsInOrder()
    {
        var lnks = Directory.Exists(WindowsPinsFolder) ? Directory.GetFiles(WindowsPinsFolder, "*.lnk").ToList() : [];
        byte[]? fav = null;
        try { fav = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband", "Favorites", null) as byte[]; } catch { }
        var texts = fav == null || fav.Length < 2 ? [] : new[] { System.Text.Encoding.Unicode.GetString(fav, 0, fav.Length & ~1), System.Text.Encoding.Unicode.GetString(fav, 1, (fav.Length - 1) & ~1) };
        long At(string s)
        {
            long best = -1;
            for (int i = 0; i < texts.Length; i++) { int x = texts[i].IndexOf(s, StringComparison.OrdinalIgnoreCase); if (x >= 0 && (best < 0 || 2L * x + i < best)) best = 2L * x + i; }
            return best;
        }
        var found = new List<(long at, string what)>();
        var later = new List<string>();
        foreach (var l in lnks) { long a = At(Path.GetFileName(l)); if (a >= 0) found.Add((a, l)); else later.Add(l); }
        var store = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var rx = new System.Text.RegularExpressions.Regex(@"[A-Za-z0-9][A-Za-z0-9.\-]*_[a-z0-9]{13}![A-Za-z0-9][A-Za-z0-9.\-_]*");
        for (int i = 0; i < texts.Length; i++)
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(texts[i]))
            {
                long a = 2L * m.Index + i;
                if (!store.TryGetValue(m.Value, out var was) || a < was) store[m.Value] = a;
            }
        found.AddRange(store.Select(kv => (kv.Value, kv.Key)));
        return found.OrderBy(f => f.at).Select(f => f.what).Concat(later.Order(StringComparer.OrdinalIgnoreCase)).ToList();
    }

    // CreateBitmapSourceFromHBitmap drops the see-through edges; read the pixels as they are instead.
    static BitmapSource? FromHBitmap(IntPtr hbmp)
    {
        if (GetObject(hbmp, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBitsPixel != 32) return null;
        int h = Math.Abs(bm.bmHeight), stride = bm.bmWidthBytes;
        var bits = new byte[stride * h];
        if (GetBitmapBits(hbmp, bits.Length, bits) == 0) return null;
        bool anyAlpha = false;
        for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { anyAlpha = true; break; }
        if (!anyAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
        var src = BitmapSource.Create(bm.bmWidth, h, 96, 96, anyAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, bits, stride);
        src.Freeze();
        return src;
    }

    // ===== Doing things =====

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    /// <summary>Brings a window to the front (restoring it if it was minimised).</summary>
    public static void Activate(IntPtr h)
    {
        if (IsIconic(h)) ShowWindow(h, 9 /* SW_RESTORE */);
        if (!SetForegroundWindow(h))
        {
            // Windows only lets the app you last used change the front window; a tap of Alt counts.
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(h);
        }
    }

    /// <summary>One of PCC's own helper windows (its taskbars, previews, menus), not the dashboard. Clicking
    /// PCC's bar can make it the front window, because it shares a thread with the dashboard.</summary>
    public static bool IsPccChrome(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        return pid == Self && !(ClassOf(h).StartsWith("HwndWrapper") && Title(h) == "PCC");
    }

    public static void Minimise(IntPtr h) => ShowWindow(h, 6 /* SW_MINIMIZE */);
    public static void Close(IntPtr h) => PostMessage(h, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Opens an app (a shortcut, a program or an app id) the way Explorer would.</summary>
    public static void Launch(string what)
    {
        try
        {
            if (File.Exists(what)) Process.Start(new ProcessStartInfo(what) { UseShellExecute = true });
            else Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + what) { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>Presses Windows key shortcuts: none = Start, 'A' = quick settings, 'N' = notifications, 'B' = the tray.</summary>
    public static void WinKey(char key = '\0')
    {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero);
        if (key != '\0') { keybd_event((byte)key, 0, 0, UIntPtr.Zero); keybd_event((byte)key, 0, 2, UIntPtr.Zero); }
        keybd_event(0x5B, 0, 2, UIntPtr.Zero);
    }

    /// <summary>Shows the desktop, or brings the windows back (like the far corner of Windows' taskbar).</summary>
    public static void ToggleDesktop()
    {
        try
        {
            var t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return;
            dynamic shell = Activator.CreateInstance(t)!;
            shell.ToggleDesktop();
            Marshal.ReleaseComObject(shell);
        }
        catch { WinKey('D'); }
    }

    // ===== Windows' own taskbar =====

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public Native.RECT rc; public IntPtr lParam; }


    /// <summary>Windows' own taskbar (not PCC's tray window, which has the same class so apps find it).</summary>
    public static IntPtr ExplorerBar()
    {
        for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null))
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid != (uint)Environment.ProcessId) return h;
        }
        return IntPtr.Zero;
    }

    static IEnumerable<IntPtr> WindowsBars()
    {
        var main = ExplorerBar();
        if (main != IntPtr.Zero) yield return main;
        for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null))
            yield return h;
    }

    /// <summary>Windows' taskbar setting: 1 = hides itself, 2 = always on top (the usual).</summary>
    public static int WindowsBarState()
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = ExplorerBar() };
        return (int)SHAppBarMessage(4 /* ABM_GETSTATE */, ref d);
    }

    static void SetWindowsBarState(int state)
    {
        var d = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = ExplorerBar(), lParam = (IntPtr)state };
        SHAppBarMessage(10 /* ABM_SETSTATE */, ref d);
    }

    /// <summary>Whether any of Windows' taskbars is showing.</summary>
    public static bool WindowsBarVisible => WindowsBars().Any(IsWindowVisible);

    /// <summary>Puts Windows' taskbar away: set to hide itself (so windows get the whole screen), and hidden.</summary>
    public static void HideWindowsBar()
    {
        if ((WindowsBarState() & 1) == 0) SetWindowsBarState(1 | (WindowsBarState() & 2));
        foreach (var h in WindowsBars()) ShowWindow(h, 0 /* SW_HIDE */);
    }

    /// <summary>Brings Windows' taskbar back as it was (state from before PCC changed it).</summary>
    public static void ShowWindowsBar(int state)
    {
        foreach (var h in WindowsBars()) ShowWindow(h, 8 /* SW_SHOWNA */);
        if (state >= 0 && state != WindowsBarState()) SetWindowsBarState(state);
    }

    /// <summary>Shows Windows' taskbar for a moment, with the tray in focus (for the tray icons PCC can't draw).</summary>
    public static void PeekWindowsBar()
    {
        foreach (var h in WindowsBars()) ShowWindow(h, 8 /* SW_SHOWNA */);
        WinKey('B');
    }

    // ===== COM bits =====

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct PROPERTYKEY { public Guid fmtid; public uint pid; public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; } }

    [StructLayout(LayoutKind.Explicit)]
    struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(16)] public IntPtr p2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }
}
