// A small watcher for Windows' taskbar. While PCC's taskbar has Windows' bar put away, a second, tiny copy of
// PCC (PCC.exe --taskbar-guard PID STATE FLAGFILE) waits in the background. If PCC ends without bringing
// Windows' bar back (End task, a crash, its parent closing it), the watcher brings it back, so you're never
// left with no taskbar at all. PCC keeps a flag file while Windows' bar is away; once PCC puts the bar back
// itself it removes the flag and the watcher just leaves.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pcc.App.Taskbar;

internal static class TaskbarGuard
{
    /// <summary>The watcher itself (run from Program.Main).</summary>
    public static int Run(string pid, string state, string flag)
    {
        try
        {
            using var pcc = Process.GetProcessById(int.Parse(pid));
            // Wait for PCC to end; stop watching early if PCC has put Windows' bar back by itself.
            while (!pcc.WaitForExit(2000))
                if (!File.Exists(flag)) return 0;
        }
        catch (ArgumentException) { }   // PCC already gone
        catch { return 1; }
        if (!File.Exists(flag)) return 0;
        Thread.Sleep(500);   // let Windows notice PCC's tray window is gone
        ShellWindows.ShowWindowsBar(int.TryParse(state, out var s) ? s : 2);
        try { File.Delete(flag); } catch { }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    /// <summary>Starts the watcher, outside PCC's process group where Windows allows it (so it outlives whatever ends PCC).</summary>
    public static bool Start(int state, string flag)
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return false;
        string cmd = $"\"{exe}\" --taskbar-guard {Environment.ProcessId} {state} \"{flag}\"";
        const uint NoWindow = 0x08000000, Breakaway = 0x01000000;
        foreach (var flags in new[] { NoWindow | Breakaway, NoWindow })
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out var pi))
            {
                CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                return true;
            }
        }
        return false;
    }
}
