// Scrolling over the island. The island never takes focus (so typing elsewhere isn't interrupted), and
// Windows sends the mouse wheel to the focused window instead, so the island would never hear it.
// Like NotchPixel (clean/r/rB.cs in the study), a low-level mouse hook on its own thread catches wheel
// turns over the open island and hands them to it. It's only installed while the island is open, and
// only wheel messages are looked at; everything else passes straight on.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pcc.App.Island;

sealed class IslandWheel : IDisposable
{
    const int WH_MOUSE_LL = 14, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E, WM_QUIT = 0x0012;
    const int WM_APP_ON = 0x8001, WM_APP_OFF = 0x8002;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MSLL { public POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint msg; public IntPtr w, l; public uint time; public POINT pt; }
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);

    readonly IntPtr _target;
    readonly HookProc _proc;   // kept alive: the hook calls it
    readonly Thread _thread;
    uint _threadId;
    IntPtr _hook;
    volatile bool _on;
    public int Error;
    // The island's clickable area on screen (physical pixels): left, top, right, bottom.
    int _l, _t, _r, _b;

    public IslandWheel(IntPtr islandWindow)
    {
        _target = islandWindow;
        _proc = Hook;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            ready.Set();
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.msg == WM_APP_ON && _hook == IntPtr.Zero) { _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0); if (_hook == IntPtr.Zero) Error = Marshal.GetLastWin32Error(); }
                else if (m.msg == WM_APP_OFF && _hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
            }
            if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        }) { IsBackground = true, Name = "PCC island wheel" };
        _thread.Start();
        ready.Wait(2000);
    }

    /// <summary>Where the island is on screen, in physical pixels.</summary>
    public void SetArea(int left, int top, int right, int bottom) { _l = left; _t = top; _r = right; _b = bottom; }

    /// <summary>Catch the wheel over the island (while it's open) or stop.</summary>
    public void Enable(bool on)
    {
        if (on == _on) return;
        _on = on;
        PostThreadMessage(_threadId, on ? (uint)WM_APP_ON : WM_APP_OFF, IntPtr.Zero, IntPtr.Zero);
    }

    public int Seen, LastMsg;
    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        Seen++; LastMsg = (int)w;
        if (code >= 0 && _on && ((int)w == WM_MOUSEWHEEL || (int)w == WM_MOUSEHWHEEL))
        {
            var d = Marshal.PtrToStructure<MSLL>(l);
            if (d.pt.X >= _l && d.pt.X < _r && d.pt.Y >= _t && d.pt.Y < _b)
            {
                // Same message the window would have had: delta in the high word, screen position in lParam.
                IntPtr wp = (IntPtr)(int)(d.mouseData & 0xFFFF0000);
                IntPtr lp = (IntPtr)((d.pt.Y << 16) | (d.pt.X & 0xFFFF));
                PostMessage(_target, (uint)(int)w, wp, lp);
                Caught++;
                return (IntPtr)1;   // handled here, so the window underneath doesn't scroll too
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    public int Caught;
    public string Describe() => $"wheel hook {(_hook != IntPtr.Zero ? "on" : "off (error " + Error + ")")} want={_on} area={_l},{_t}-{_r},{_b} caught={Caught} seen={Seen} last=0x{LastMsg:X}";

    public void Dispose()
    {
        _on = false;
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }
}
