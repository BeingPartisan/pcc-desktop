// CPU, memory and battery for the island's stats tile. Read straight from Windows, at most every 2 s.
using System;
using System.Runtime.InteropServices;

namespace Pcc.App.Island;

static class SystemStats
{
    public readonly record struct Stats(int Cpu, int Memory, double MemoryUsedGb, double MemoryTotalGb, int? Battery, bool Charging);

    static long _idle, _kernel, _user;
    static Stats _last;
    static DateTime _at = DateTime.MinValue;

    public static Stats Now()
    {
        if (DateTime.Now - _at < TimeSpan.FromSeconds(2)) return _last;
        _at = DateTime.Now;
        int cpu = _last.Cpu;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long di = idle - _idle, dk = kernel - _kernel, du = user - _user;
            if (_kernel != 0 && dk + du > 0) cpu = (int)Math.Clamp(Math.Round(100.0 * (dk + du - di) / (dk + du)), 0, 100);
            _idle = idle; _kernel = kernel; _user = user;
        }
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        int memPc = 0; double used = 0, total = 0;
        if (GlobalMemoryStatusEx(ref mem))
        {
            memPc = (int)mem.dwMemoryLoad;
            total = mem.ullTotalPhys / 1073741824.0;
            used = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
        }
        int? battery = null; bool charging = false;
        if (GetSystemPowerStatus(out var ps) && ps.BatteryLifePercent <= 100 && (ps.BatteryFlag & 128) == 0)
        {
            battery = ps.BatteryLifePercent;
            charging = ps.ACLineStatus == 1;
        }
        return _last = new Stats(cpu, memPc, used, total, battery, charging);
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
}
