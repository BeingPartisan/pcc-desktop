// Puts one of PCC's windows into the desktop's wallpaper layer: above the wallpaper picture,
// below the desktop icons. The icons stay on top and clickable, and every other window covers
// it. Electron PCC did this with wallpaper-helper.ps1; this is the same steps, without PowerShell.
//
// Windows keeps the wallpaper and the icons in Explorer's windows. Sending Progman the message
// 0x052C asks Explorer to split them, so there's a gap to slot into. Where that gap is depends
// on the Windows version:
//   Windows 11 24H2 and later ("raised"): the icons (SHELLDLL_DefView) and the wallpaper (WorkerW)
//     are both inside Progman; the window goes between them.
//   older Windows 10 / 11 ("classic"): the icons sit in a top-level WorkerW and the wallpaper in the
//     WorkerW right after it; the window goes inside that one.
// Several PCC windows can share the layer (Desktop mode and the visualiser). onTop says where this
// one goes among them: true = just below the icons, false = just above the picture. The picture
// itself always goes to the very bottom, so joining never hides a window that joined earlier.
using System;
using System.Runtime.InteropServices;

namespace Pcc.App.Wallpaper;

public static class Embed
{
    public readonly record struct Result(bool Ok, string Layout, string Reason);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);

    const int GWL_STYLE = -16;
    const uint WS_POPUP = 0x80000000, WS_CHILD = 0x40000000;
    const uint NOACTIVATE = 0x0010, SHOW = 0x0040, NOMOVE = 0x0002, NOSIZE = 0x0001;
    static readonly IntPtr Bottom = new(1);
    static readonly IntPtr NoTopMost = new(-2);
    const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8;

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>Moves the window into the wallpaper layer at these real-pixel screen bounds.
    /// inPicture: inside the wallpaper picture's own window rather than next to it (the live video).
    /// On the raised desktop, PCC's see-through layers (Desktop mode, the visualiser) show the picture
    /// window under them but not another PCC layer between them and it, so the video has to be part
    /// of the picture window to be seen through them.</summary>
    public static Result Into(IntPtr win, int x, int y, int w, int h, bool onTop, bool inPicture = false)
    {
        IntPtr progman = FindWindowW("Progman", null);
        if (progman == IntPtr.Zero) return new(false, "", "no desktop window (Explorer not running?)");
        SendMessageTimeoutW(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out _);
        SendMessageTimeoutW(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _);

        // Not "always on top" any more (edit mode makes it that): a topmost child would stay above the icons
        // whatever order it's given, and hide them.
        SetWindowPos(win, NoTopMost, 0, 0, 0, 0, NOACTIVATE | NOMOVE | NOSIZE);
        int ex = GetWindowLongW(win, GWL_EXSTYLE);
        if ((ex & WS_EX_TOPMOST) != 0) SetWindowLongW(win, GWL_EXSTYLE, ex & ~WS_EX_TOPMOST);
        // A child window, not a free-standing one.
        int style = GetWindowLongW(win, GWL_STYLE);
        SetWindowLongW(win, GWL_STYLE, (int)(((uint)style & ~WS_POPUP) | WS_CHILD));
        // Child windows are placed relative to their parent, which spans all screens from the top-left one.
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77);

        IntPtr icons = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (icons != IntPtr.Zero)
        {
            IntPtr wallpaper = FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);
            if (inPicture && wallpaper != IntPtr.Zero && GetWindowRect(wallpaper, out var pr))
            {
                SetParent(win, wallpaper);
                SetWindowPos(win, IntPtr.Zero, x - pr.Left, y - pr.Top, w, h, NOACTIVATE | SHOW);   // the top of the picture window
                SetWindowPos(wallpaper, Bottom, 0, 0, 0, 0, NOACTIVATE | NOMOVE | NOSIZE);
                return GetParent(win) == wallpaper ? new(true, "raised, in the picture", "") : Undo(win, style, "could not join the wallpaper picture");
            }
            SetParent(win, progman);
            SetWindowPos(win, onTop ? icons : Bottom, x - vx, y - vy, w, h, NOACTIVATE | SHOW);   // just below the icons, or lowest
            if (wallpaper != IntPtr.Zero) SetWindowPos(wallpaper, Bottom, 0, 0, 0, 0, NOACTIVATE | NOMOVE | NOSIZE);   // the picture under everything
            return GetParent(win) == progman ? new(true, "raised", "") : Undo(win, style, "could not join the desktop");
        }

        IntPtr target = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowExW(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) target = FindWindowExW(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        if (target == IntPtr.Zero) return Undo(win, style, "no wallpaper layer found");
        SetParent(win, target);
        SetWindowPos(win, onTop ? IntPtr.Zero : Bottom, x - vx, y - vy, w, h, NOACTIVATE | SHOW);   // IntPtr.Zero: the top of the layer
        return GetParent(win) == target ? new(true, "classic", "") : Undo(win, style, "could not join the desktop");
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int n);

    /// <summary>For testing: the desktop's windows, top first, with "TOPMOST" on any marked always-on-top.</summary>
    public static string Layers()
    {
        IntPtr progman = FindWindowW("Progman", null);
        var parts = new System.Collections.Generic.List<string>();
        for (IntPtr c = GetWindow(progman, 5); c != IntPtr.Zero && parts.Count < 30; c = GetWindow(c, 2))
        {
            var cls = new System.Text.StringBuilder(80); var t = new System.Text.StringBuilder(80);
            GetClassNameW(c, cls, 80); GetWindowTextW(c, t, 80);
            parts.Add($"{cls}{(t.Length > 0 ? " '" + t + "'" : "")}{((GetWindowLongW(c, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0 ? " TOPMOST" : "")}");
        }
        return string.Join(" | ", parts);
    }

    /// <summary>Takes the window back out of the wallpaper layer: a free-standing window over every other one,
    /// at these real-pixel screen bounds. Desktop mode does this while you edit its layout (under the icons
    /// nothing can be clicked), then joins the wallpaper again with Into.</summary>
    public static void Out(IntPtr win, int x, int y, int w, int h)
    {
        SetParent(win, IntPtr.Zero);
        int style = GetWindowLongW(win, GWL_STYLE);
        SetWindowLongW(win, GWL_STYLE, (int)(((uint)style & ~WS_CHILD) | WS_POPUP));
        SetWindowPos(win, new IntPtr(-1), x, y, w, h, SHOW);   // HWND_TOPMOST
    }

    // Back to a free-standing window, so a failed try doesn't leave a broken one behind.
    static Result Undo(IntPtr win, int style, string reason)
    {
        SetParent(win, IntPtr.Zero);
        SetWindowLongW(win, GWL_STYLE, style);
        return new(false, "", reason);
    }
}
