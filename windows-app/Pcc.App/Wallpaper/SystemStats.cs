// Desktop mode's live gauges: CPU, memory, battery and network speed, read straight from
// Windows (no helper process), the same shape as Electron's desk-stats:
//   { cpu, memory, down, up, live, battery: { percent, charging, none } }
// CPU and network are "since the last reading", so the first reading shows 0.
using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Pcc.App.Wallpaper;

sealed class SystemStats
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    (long idle, long all)? _cpu;
    (long rx, long tx, long t)? _net;

    public void Reset() { _cpu = null; _net = null; }

    public object Read()
    {
        // CPU in use since the last reading (kernel time includes idle time).
        int cpu = 0;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var now = (idle, all: kernel + user);
            if (_cpu is { } before && now.all > before.all)
                cpu = (int)Math.Round(Math.Clamp(100.0 * (1 - (double)(now.idle - before.idle) / (now.all - before.all)), 0, 100));
            _cpu = now;
        }
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        int memory = GlobalMemoryStatusEx(ref m) ? (int)m.dwMemoryLoad : 0;

        // Network: bytes a second since the previous reading, over every connected adapter.
        double down = 0, up = 0;
        bool live = false;
        var bytes = NetBytes();
        if (bytes is { } b)
        {
            if (_net is { } mark && b.t > mark.t)
            {
                double seconds = (b.t - mark.t) / 1000.0;
                down = Math.Max(0, (b.rx - mark.rx) / seconds);
                up = Math.Max(0, (b.tx - mark.tx) / seconds);
                live = true;
            }
            _net = b;
        }

        var (has, percent, charging) = LookFeatures.Battery();
        var battery = has ? new { percent, charging, none = false } : new { percent = 100, charging = true, none = true };
        return new { cpu, memory, down = Math.Round(down), up = Math.Round(up), live, battery };
    }

    // Bytes received and sent so far on every adapter that's up (not the loopback or tunnels),
    // the same count Electron's media helper made.
    static (long rx, long tx, long t)? NetBytes()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up) continue;
                if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                try { var s = n.GetIPStatistics(); rx += s.BytesReceived; tx += s.BytesSent; } catch { }
            }
            return (rx, tx, Environment.TickCount64);
        }
        catch { return null; }
    }
}
