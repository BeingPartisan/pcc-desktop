// Settings > System and the Today page's system card: the same answer shape as Electron PCC's
// get-system-info (which used the systeminformation package), read straight from Windows.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pcc.App.Platform;

public static class SystemInfo
{
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    static string F(double v, int d) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
    const double GB = 1024.0 * 1024 * 1024;

    /// <summary>CPU use over a short sample (systeminformation measured since its last call).</summary>
    public static async Task<double> CpuLoad(int ms = 250)
    {
        GetSystemTimes(out var i1, out var k1, out var u1);
        await Task.Delay(ms);
        GetSystemTimes(out var i2, out var k2, out var u2);
        double total = (k2 - k1) + (u2 - u1), idle = i2 - i1;   // kernel time includes idle
        return total <= 0 ? 0 : Math.Clamp(100 * (total - idle) / total, 0, 100);
    }

    public static async Task<object> Get()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        double load = await CpuLoad();

        string brand = "", manufacturer = "";
        double speed = 0;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            brand = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
            var vendor = k?.GetValue("VendorIdentifier") as string ?? "";
            manufacturer = vendor.Contains("Intel") ? "Intel" : vendor.Contains("AMD") ? "AMD" : vendor;
            if (k?.GetValue("~MHz") is int mhz) speed = Math.Round(mhz / 1000.0, 2);
            // systeminformation drops the maker's name and "Processor"/"CPU @ ..." from the brand.
            foreach (var w in new[] { "Intel(R)", "AMD", "(R)", "(TM)", "CPU", "Processor" }) brand = brand.Replace(w, "");
            int at = brand.IndexOf('@');
            if (at >= 0) brand = brand[..at];
            brand = string.Join(' ', brand.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        catch { }

        string distro = "Microsoft Windows";
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            distro = "Microsoft " + (k?.GetValue("ProductName") as string ?? "Windows");
            if (Environment.OSVersion.Version.Build >= 22000) distro = distro.Replace("Windows 10", "Windows 11");
        }
        catch { }

        var (hasBattery, percent, charging) = LookFeatures.Battery();
        var disks = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => new
        {
            mount = d.Name.TrimEnd('\\'),
            sizeGB = F(d.TotalSize / GB, 1),
            usedGB = F((d.TotalSize - d.TotalFreeSpace) / GB, 1),
            usePercent = Math.Round(100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize, 2),
        }).ToArray();

        var v = Environment.OSVersion.Version;
        return new
        {
            cpu = new { manufacturer, brand, cores = Environment.ProcessorCount, speed },
            memory = new { totalGB = F(m.ullTotalPhys / GB, 2), usedGB = F((m.ullTotalPhys - m.ullAvailPhys) / GB, 2), freeGB = F(m.ullAvailPhys / GB, 2) },
            os = new { platform = "Windows", distro, release = $"{v.Major}.{v.Minor}.{v.Build}", arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64" },
            load = new { currentLoadPercent = F(load, 1) },
            battery = new { hasBattery, percent, isCharging = charging },
            disks,
        };
    }
}
