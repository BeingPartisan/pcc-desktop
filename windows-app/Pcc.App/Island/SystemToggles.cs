// The Controls tab's switches, like NotchPixel's: Wi-Fi and Bluetooth radios, Night light,
// and Windows' power mode (Best power efficiency / Balanced / Best performance).
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Devices.Radios;

namespace Pcc.App.Island;

static class SystemToggles
{
    // ===== Radios =====

    static async Task<Radio?> Find(RadioKind kind)
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            return radios.FirstOrDefault(r => r.Kind == kind);
        }
        catch { return null; }
    }

    /// <summary>On, off, or null when this PC has no such radio.</summary>
    public static async Task<bool?> RadioOn(RadioKind kind) => await Find(kind) is { } r ? r.State == RadioState.On : null;

    public static async Task<bool> SetRadio(RadioKind kind, bool on)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return false;
            var r = await Find(kind);
            if (r == null) return false;
            return await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
        }
        catch { return false; }
    }

    // ===== Night light =====
    // Windows keeps its state in a small binary blob in the registry; byte 18 says on (0x15) or off (0x13).

    const string NightKey = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    public static bool? NightLightOn()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(NightKey);
            return k?.GetValue("Data") is byte[] d && d.Length > 18 ? d[18] == 0x15 : null;
        }
        catch { return null; }
    }

    public static bool SetNightLight(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(NightKey, writable: true);
            if (k?.GetValue("Data") is not byte[] d || d.Length < 25) return false;
            bool now = d[18] == 0x15;
            if (now == on) return true;
            var list = d.ToList();
            if (on) { list[18] = 0x15; list.InsertRange(23, new byte[] { 0x10, 0x00 }); }
            else
            {
                list[18] = 0x13;
                if (list[23] == 0x10 && list[24] == 0x00) list.RemoveRange(23, 2);
            }
            // Bump the timestamp so Windows notices the change.
            for (int i = 10; i < 15; i++) if (list[i] != 0xFF) { list[i]++; break; }
            k.SetValue("Data", list.ToArray(), RegistryValueKind.Binary);
            return true;
        }
        catch { return false; }
    }

    // ===== Power mode =====

    static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    static readonly Guid Balanced = Guid.Empty;
    static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid mode);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);

    /// <summary>"battery", "balanced", "performance", or null when Windows won't say.</summary>
    public static string? PowerMode()
    {
        try
        {
            if (PowerGetEffectiveOverlayScheme(out var g) != 0) return null;
            return g == Efficiency ? "battery" : g == Performance ? "performance" : "balanced";
        }
        catch { return null; }
    }

    public static bool SetPowerMode(string mode)
    {
        try { return PowerSetActiveOverlayScheme(mode == "battery" ? Efficiency : mode == "performance" ? Performance : Balanced) == 0; }
        catch { return false; }
    }

    public static void OpenSettings(string page)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true }); } catch { }
    }
}
