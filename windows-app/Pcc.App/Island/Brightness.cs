using System;
using System.Linq;
using System.Management;

namespace Pcc.App.Island;

/// <summary>The built-in screen's brightness (laptops), through WMI. Null when there is no such screen.</summary>
static class Brightness
{
    static bool? _has;

    public static double? Get()
    {
        if (_has == false) return null;
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness"));
            foreach (ManagementObject o in s.Get())
            {
                _has = true;
                return Convert.ToDouble(o["CurrentBrightness"]) / 100.0;
            }
        }
        catch { }
        _has = false;
        return null;
    }

    public static void Set(double v)
    {
        if (_has == false) return;
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("SELECT * FROM WmiMonitorBrightnessMethods"));
            foreach (ManagementObject o in s.Get())
                o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(Math.Round(v * 100), 0, 100) });
        }
        catch { }
    }
}
