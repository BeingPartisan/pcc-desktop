// The main screen's size and the room the taskbar takes, in real pixels and in the page's
// scaled pixels. Desktop mode and the visualiser only ever cover the main screen, like Electron PCC.
using System;
using System.Runtime.InteropServices;
using Pcc.App.Platform;

namespace Pcc.App.Wallpaper;

readonly record struct ScreenInfo(Native.RECT Bounds, Native.RECT Work, double Scale)
{
    public int X => Bounds.Left;
    public int Y => Bounds.Top;
    public int W => Bounds.Right - Bounds.Left;
    public int H => Bounds.Bottom - Bounds.Top;

    /// <summary>How far the taskbar (and anything else docked) reaches in from each edge, in page pixels.</summary>
    public object Inset => new
    {
        top = Dip(Work.Top - Bounds.Top),
        left = Dip(Work.Left - Bounds.Left),
        right = Dip(Bounds.Right - Work.Right),
        bottom = Dip(Bounds.Bottom - Work.Bottom),
    };
    public int BottomInset => Dip(Bounds.Bottom - Work.Bottom);
    public int Dip(int px) => (int)Math.Round(px / Scale);
    /// <summary>Same screen, same taskbar, same scale: nothing to rebuild.</summary>
    public string Key => $"{Bounds.Left},{Bounds.Top},{Bounds.Right},{Bounds.Bottom}|{Work.Left},{Work.Top},{Work.Right},{Work.Bottom}|{Scale}";
}

static class PrimaryScreen
{
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT pt, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);

    public static ScreenInfo Get()
    {
        var mon = MonitorFromPoint(new Native.POINT { X = 0, Y = 0 }, 1);   // MONITOR_DEFAULTTOPRIMARY
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(mon, ref mi))
        {
            var s = System.Windows.Forms.Screen.PrimaryScreen!;
            mi.rcMonitor = new Native.RECT { Left = s.Bounds.Left, Top = s.Bounds.Top, Right = s.Bounds.Right, Bottom = s.Bounds.Bottom };
            mi.rcWork = new Native.RECT { Left = s.WorkingArea.Left, Top = s.WorkingArea.Top, Right = s.WorkingArea.Right, Bottom = s.WorkingArea.Bottom };
        }
        double scale = 1;
        try { if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
        return new ScreenInfo(mi.rcMonitor, mi.rcWork, scale);
    }
}
