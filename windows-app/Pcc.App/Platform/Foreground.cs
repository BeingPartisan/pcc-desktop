// What's in front right now, the same five answers as Electron PCC's media-helper.ps1 (Get-Front):
//   self        a PCC window
//   desktop     the bare desktop or the taskbar
//   maximized   a maximised window (checked first: with an auto-hiding taskbar it covers the screen too)
//   fullscreen  a window covering its whole monitor (a game, a video, a slideshow)
//   normal      anything else
// Used by the island's hide rules, Desktop mode and the visualiser. Watch() polls every 0.5 s,
// like Electron, and raises Changed only when the answer changes.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Pcc.App.Platform;

public static class Foreground
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);

    /// <summary>The class name of the window in front (for the log).</summary>
    public static string FrontClass() { var cls = new StringBuilder(256); Native.GetClassName(GetForegroundWindow(), cls, cls.Capacity); return cls.ToString(); }

    static readonly uint Self = (uint)Environment.ProcessId;
    static readonly string[] DesktopClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static string Kind()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "desktop";
        GetWindowThreadProcessId(h, out var pid);
        if (pid == Self) return "self";
        var cls = new StringBuilder(256);
        Native.GetClassName(h, cls, cls.Capacity);
        if (Array.IndexOf(DesktopClasses, cls.ToString()) >= 0) return "desktop";
        // A window you can't see (a closed Store app's leftover frame is "cloaked") doesn't count as full screen.
        if (!IsWindowVisible(h) || (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out var cloaked, 4) == 0 && cloaked != 0)) return "normal";
        if (IsZoomed(h)) return "maximized";
        if (!Native.GetWindowRect(h, out var r)) return "normal";
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(h, 2), ref mi)) return "normal";
        var b = mi.rcMonitor;
        return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom ? "fullscreen" : "normal";
    }

    static DispatcherTimer? _timer;
    public static string Current { get; private set; } = "normal";
    /// <summary>Raised on the UI thread when what's in front changes kind.</summary>
    public static event Action<string>? Changed;

    /// <summary>Starts watching (once; call on the UI thread).</summary>
    public static void Watch()
    {
        if (_timer != null) return;
        Current = Kind();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) =>
        {
            string k;
            try { k = Kind(); } catch { return; }
            if (k == Current) return;
            Current = k;
            Changed?.Invoke(k);
        };
        _timer.Start();
    }
}
