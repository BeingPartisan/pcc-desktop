// The screens, in physical pixels with their own scale, so the island can sit on each one
// (PCC is per-monitor DPI aware: a 150% laptop screen and a 100% monitor each get it right).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Pcc.App.Platform;

internal sealed record Monitor(IntPtr Handle, Native.RECT Bounds, Native.RECT Work, double Scale, bool Primary)
{
    public string Key => $"{Bounds.Left},{Bounds.Top},{Bounds.Right},{Bounds.Bottom}";
}

internal static class Monitors
{
    delegate bool EnumProc(IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumProc proc, IntPtr data);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    public const uint SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 0x4, SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;

    public static List<Monitor> All()
    {
        var list = new List<Monitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d) =>
        {
            var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
            if (Native.GetMonitorInfo(h, ref mi))
            {
                double scale = GetDpiForMonitor(h, 0, out var dx, out _) == 0 ? dx / 96.0 : 1;
                list.Add(new Monitor(h, mi.rcMonitor, mi.rcWork, scale, (mi.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        list.Sort((a, b) => b.Primary.CompareTo(a.Primary));   // the main screen first
        return list;
    }

    public static Monitor? Primary() { var all = All(); return all.Count > 0 ? all[0] : null; }

    /// <summary>Test command: pretend this part of the main screen is another screen (the taskbar only).</summary>
    public static Native.RECT? FakeScreen;

    /// <summary>The screens as the taskbar sees them: the real ones, plus the pretend one while testing.</summary>
    public static List<Monitor> ForTaskbar()
    {
        var all = All();
        if (FakeScreen is Native.RECT f && all.Count > 0) all.Add(new Monitor(new IntPtr(-2), f, f, all[0].Scale, false));
        return all;
    }

    /// <summary>Which screen (of these, main screen first) a window is on: where its middle is, or for a minimised one, where Windows says.</summary>
    public static Monitor ScreenOf(IntPtr hwnd, List<Monitor> screens)
    {
        if (!Taskbar.ShellWindows.IsIconic(hwnd) && Native.GetWindowRect(hwnd, out var r))
        {
            int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
            for (int i = screens.Count - 1; i >= 1; i--)
            {
                var b = screens[i].Bounds;
                if (cx >= b.Left && cx < b.Right && cy >= b.Top && cy < b.Bottom) return screens[i];
            }
        }
        else
        {
            var h = Native.MonitorFromWindow(hwnd, 2);
            foreach (var m in screens) if (m.Handle == h) return m;
        }
        return screens[0];
    }

    /// <summary>The screen a window is on (for "is that maximised window on my screen?").</summary>
    public static IntPtr Of(IntPtr hwnd) => Native.MonitorFromWindow(hwnd, 2);
}
