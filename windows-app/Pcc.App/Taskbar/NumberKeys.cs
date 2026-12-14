// Win+1..9 and Win+0 open the 1st..10th taskbar app (Win+Shift+number opens a new one), as on Windows'
// own taskbar. Windows keeps those keys for its taskbar even while it's put away, so (like NotchPixel)
// PCC watches the keyboard on its own thread, takes those key presses, and taps a harmless unused key
// afterwards so letting go of the Windows key doesn't also open Start. Only while PCC's taskbar is on.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pcc.App.Taskbar;

internal sealed class NumberKeys : IDisposable
{
    readonly Func<int, bool> _has;            // is there an Nth app? (asked on the watching thread: keep it quick)
    readonly Action<int, bool> _open;         // open the Nth app (index, new one?), called on the watching thread
    readonly Thread _thread;
    readonly HookProc _proc;                  // kept alive: Windows calls it
    readonly HashSet<uint> _taken = [];
    readonly Func<bool>? _startWanted;        // PCC's Start is on (the Windows key alone opens it)
    readonly Action? _openStart;
    bool _winAlone;
    uint _threadId;
    IntPtr _hook;
    const uint Mine = 0x50434331;             // marks the key PCC taps itself ("PCC1")

    public NumberKeys(Func<int, bool> has, Action<int, bool> open, Func<bool>? startWanted = null, Action? openStart = null)
    {
        _has = has; _open = open; _startWanted = startWanted; _openStart = openStart;
        _proc = Hook;
        _thread = new Thread(Run) { IsBackground = true, Name = "PCC taskbar number keys" };
        _thread.Start();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) return;
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        UnhookWindowsHookEx(_hook);
    }

    IntPtr Hook(int code, IntPtr msg, IntPtr data)
    {
        if (code >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
                if (k.dwExtraInfo == (IntPtr)Mine) return CallNextHookEx(IntPtr.Zero, code, msg, data);
                int m = msg.ToInt32();
                bool down = m is 0x100 or 0x104, up = m is 0x101 or 0x105;
                bool number = k.vkCode is >= 0x30 and <= 0x39;
                // The Windows key pressed and let go on its own: PCC's Start instead of Windows'.
                bool winKey = k.vkCode is 0x5B or 0x5C;
                if (winKey && down && !Held(0x5B ^ 0x5C ^ (int)k.vkCode)) { if (!_winHeld) _winAlone = true; _winHeld = true; }
                else if (down && !winKey) _winAlone = false;
                if (winKey && up)
                {
                    _winHeld = false;
                    if (_winAlone && _startWanted?.Invoke() == true)
                    {
                        _winAlone = false;
                        // Windows opens its Start when the key comes up alone: slip a harmless key in first, then let it up.
                        Send([(0xE8, false), (0xE8, true), ((ushort)k.vkCode, true)]);
                        _openStart?.Invoke();
                        return (IntPtr)1;
                    }
                    _winAlone = false;
                }
                if (up && _taken.Remove(k.vkCode)) return (IntPtr)1;
                if (down && (number || _taken.Contains(k.vkCode)))
                {
                    bool win = Held(0x5B) || Held(0x5C);
                    if (_taken.Contains(k.vkCode)) { if (win) return (IntPtr)1; _taken.Remove(k.vkCode); }
                    else if (win && !Held(0x11) && !Held(0x12))
                    {
                        int index = k.vkCode == 0x30 ? 9 : (int)k.vkCode - 0x31;
                        if (_has(index))
                        {
                            _taken.Add(k.vkCode);
                            _open(index, Held(0x10));
                            TapQuietKey();
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch { }
        }
        return CallNextHookEx(IntPtr.Zero, code, msg, data);
    }

    static bool Held(int vk) => GetAsyncKeyState(vk) < 0;
    bool _winHeld;

    static void Send((ushort vk, bool up)[] keys)
    {
        var inputs = keys.Select(x => new INPUT { type = 1, ki = new KEYBDINPUT { wVk = x.vk, dwFlags = (x.up ? 2u : 0u) | (x.vk is 0x5B or 0x5C ? 1u : 0u), dwExtraInfo = (IntPtr)Mine } }).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    // An unassigned key (0xE8), so Windows sees "something was pressed with the Windows key" and skips Start.
    static void TapQuietKey()
    {
        var inputs = new INPUT[2];
        for (int i = 0; i < 2; i++)
            inputs[i] = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = 0xE8, dwFlags = i == 1 ? 2u : 0u, dwExtraInfo = (IntPtr)Mine } };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, 0x12 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
    }

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint id, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
