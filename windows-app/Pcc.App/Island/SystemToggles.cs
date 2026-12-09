// The Controls tab's switches, like NotchPixel's: Wi-Fi and Bluetooth radios and Windows' power mode
// (Night light is in NightLight.cs) (Best power efficiency / Balanced / Best performance).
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
