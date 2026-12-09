// Real Windows blur behind the island. A see-through WPF window can't ask Windows to blur
// what's behind it, so a second, ordinary window sits right under the island's body with
// Windows 11's own acrylic backdrop and Windows' rounded corners (older Windows: the accent
// blur). Windows ignores cut-out regions for blur, so instead the blur window is kept a few
// pixels inside the island's outline, where its small corners stay hidden under the island's
// bigger ones. It never takes clicks or the keyboard, and follows the shape as it animates.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Pcc.App.Platform;

namespace Pcc.App.Island;

public sealed class IslandBackdrop : IDisposable
{
    readonly Window _win;
    IntPtr _hwnd;
    (int x, int y, int w, int h) _last;
    bool _shown;

    [StructLayout(LayoutKind.Sequential)] struct Margins { public int L, R, T, B; }
    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int State, Flags; public uint Gradient; public int Anim; }
    [StructLayout(LayoutKind.Sequential)] struct WinCompData { public int Attr; public IntPtr Data; public int Size; }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WinCompData d);

    public IslandBackdrop()
    {
        _win = new Window
        {
            Title = "PCC island blur", WindowStyle = WindowStyle.None, AllowsTransparency = false, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.Transparent,
            Width = 1, Height = 1, Left = -10000, Top = -10000, Focusable = false, IsHitTestVisible = false,
        };
        new WindowInteropHelper(_win).EnsureHandle();
        Setup();
    }

    void Setup()
    {
        _hwnd = new WindowInteropHelper(_win).Handle;
        if (HwndSource.FromHwnd(_hwnd) is { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
        Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT, 0);
        var m = new Margins { L = -1, R = -1, T = -1, B = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref m);
        int dark = 1; DwmSetWindowAttribute(_hwnd, 20 /* immersive dark mode */, ref dark, 4);
        int round = 2; DwmSetWindowAttribute(_hwnd, 33 /* corner preference: round */, ref round, 4);
        int noBorder = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(_hwnd, 34 /* border colour: none */, ref noBorder, 4);
        int acrylic = 3;
        if (Environment.OSVersion.Version.Build >= 22621 && DwmSetWindowAttribute(_hwnd, 38 /* system backdrop */, ref acrylic, 4) == 0) return;
        // Older Windows: the accent blur.
        var accent = new AccentPolicy { State = 3 };
        int size = Marshal.SizeOf(accent);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WinCompData { Attr = 19 /* WCA_ACCENT_POLICY */, Data = ptr, Size = size };
            SetWindowCompositionAttribute(_hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    /// <summary>Puts the blur under the island's body (screen rectangle in physical pixels, and the body's corner radius).</summary>
    public void Update(IntPtr island, int x, int y, int w, int h, int radius, bool show)
    {
        if (_hwnd == IntPtr.Zero) return;
        // Windows rounds the blur's corners by about 8 px (at this scale); keep that corner inside the island's own curve.
        int small = 10;
        int inset = radius > small ? (int)Math.Ceiling((radius - small) * (1 - 1 / Math.Sqrt(2))) + 1 : 1;
        x += inset; y += inset; w -= inset * 2; h -= inset * 2;
        if (!show || w < 12 || h < 12)
        {
            if (_shown) { Monitors.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, Monitors.SWP_HIDEWINDOW | Monitors.SWP_NOMOVE | Monitors.SWP_NOSIZE | Monitors.SWP_NOZORDER | Monitors.SWP_NOACTIVATE); _shown = false; }
            return;
        }
        var now = (x, y, w, h);
        if (now == _last && _shown)
        {
            // Windows can reshuffle the stack (a full-screen app coming and going): every half second, make sure
            // the blur is still under the island and not over it (it would hide the island behind a blurred box).
            if (Environment.TickCount64 - _lastStack > 500)
            {
                _lastStack = Environment.TickCount64;
                Monitors.SetWindowPos(island, new IntPtr(-1) /* topmost */, 0, 0, 0, 0, Monitors.SWP_NOMOVE | Monitors.SWP_NOSIZE | Monitors.SWP_NOACTIVATE);
                Monitors.SetWindowPos(_hwnd, island, 0, 0, 0, 0, Monitors.SWP_NOMOVE | Monitors.SWP_NOSIZE | Monitors.SWP_NOACTIVATE);
            }
            return;
        }
        _last = now;
        // Under the island (insert after it = just below it in the stack).
        Monitors.SetWindowPos(_hwnd, island, x, y, w, h, Monitors.SWP_NOACTIVATE | Monitors.SWP_SHOWWINDOW);
        _shown = true;
    }

    long _lastStack;

    public void Dispose() => _win.Close();
}
