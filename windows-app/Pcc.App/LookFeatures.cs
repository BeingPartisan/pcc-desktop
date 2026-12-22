// Look (Settings > Appearance), Sounds and actions, and the charger/battery moments, the same
// answers as Electron PCC's main.js.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using Pcc.App.Dashboard;
using Pcc.Core;

namespace Pcc.App;

public sealed class LookFeatures : IDisposable
{
    readonly Log _log;
    readonly Bridge _bridge;
    readonly LocalFiles _files;
    readonly System.Windows.Threading.DispatcherTimer _battery;
    bool? _onAc;
    bool _lowSaid;
    bool? _fullSaid;

    /// <summary>Whether PCC is showing dark or light (for the window frame).</summary>
    public event Action<bool>? DarkChanged;

    public LookFeatures(AppPaths paths, Log log, Bridge bridge, Func<Window?> owner, Action<string> setTooltip)
    {
        _log = log; _bridge = bridge;
        _files = new LocalFiles(paths);
        Files = _files;

        bridge.Handle("getSystemAccent", _ => SystemAccent());
        bridge.Handle("setThemeSource", a =>
        {
            var source = Bridge.Str(a, 0);
            bool dark = source switch { "light" => false, "dark" => true, _ => SystemIsDark() };
            if (source is "light" or "dark" or "system") DarkChanged?.Invoke(dark);
            return dark;
        });
        bridge.Handle("setAppName", a =>
        {
            var name = Bridge.Str(a, 0).Trim();
            if (name != "") setTooltip(name.Length > 60 ? name[..60] : name);
            return new { ok = true };
        });

        bridge.Handle("getCustomImage", a => _files.CustomImageUrl(Bridge.Str(a, 0)));
        bridge.Handle("pickCustomImage", a =>
        {
            var kind = Bridge.Str(a, 0);
            if (Array.IndexOf(LocalFiles.ImageKinds, kind) < 0) return new { ok = false, error = "Unknown image kind" };
            var dlg = new OpenFileDialog
            {
                Title = kind == "logo" ? "Choose a logo image" : kind == "avatar" ? "Choose your picture" : "Choose a background image",
                Filter = "Images|*.png;*.jpg;*.jpeg;*.webp;*.gif",
            };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            try
            {
                RemoveCustomImage(paths, kind);
                File.Copy(dlg.FileName, paths.File($"custom-{kind}{Path.GetExtension(dlg.FileName).ToLowerInvariant()}"));
                log.Info("look", $"custom {kind} image set");
                return (object)new { ok = true, url = _files.CustomImageUrl(kind) };
            }
            catch (Exception ex) { log.Error("look", $"could not set custom {kind} image: {ex.Message}"); return new { ok = false, error = ex.Message }; }
        });
        bridge.Handle("removeCustomImage", a =>
        {
            var kind = Bridge.Str(a, 0);
            if (Array.IndexOf(LocalFiles.ImageKinds, kind) >= 0) RemoveCustomImage(paths, kind);
            return new { ok = true };
        });
        bridge.Handle("getWindowsWallpaper", _ => LocalFiles.WallpaperUrl());

        // Sounds of your own, copied in as sounds\<id><ext>.
        bridge.Handle("pickSoundFile", _ =>
        {
            var dlg = new OpenFileDialog { Title = "Choose a sound", Filter = "Audio|*.mp3;*.wav;*.ogg;*.m4a;*.aac;*.flac;*.opus;*.webm" };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            try
            {
                if (new FileInfo(dlg.FileName).Length > 15 * 1024 * 1024) return new { ok = false, error = "That file is over 15 MB. Pick a shorter clip." };
                var id = "s" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
                Directory.CreateDirectory(_files.SoundDir);
                File.Copy(dlg.FileName, Path.Combine(_files.SoundDir, id + Path.GetExtension(dlg.FileName).ToLowerInvariant()));
                log.Info("sounds", "sound file added");
                return (object)new { ok = true, id, name = Path.GetFileNameWithoutExtension(dlg.FileName), url = _files.SoundUrl(id) };
            }
            catch (Exception ex) { log.Error("sounds", "could not add a sound file: " + ex.Message); return new { ok = false, error = ex.Message }; }
        });
        bridge.Handle("soundFileUrl", a => _files.SoundUrl(Bridge.Str(a, 0)));
        bridge.Handle("removeSoundFile", a =>
        {
            if (_files.Sound(Bridge.Str(a, 0)) is { } f) try { File.Delete(f); } catch { }
            return new { ok = true };
        });

        // Charger in/out straight away; battery low/full checked every minute (first after 15 s).
        _onAc = OnAc();
        SystemEvents.PowerModeChanged += OnPowerMode;
        _battery = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _battery.Tick += (_, _) => { _battery.Interval = TimeSpan.FromMinutes(1); CheckBattery(); };
        _battery.Start();
    }

    public LocalFiles Files { get; }

    static void RemoveCustomImage(AppPaths paths, string kind)
    {
        if (!Directory.Exists(paths.Data)) return;
        foreach (var f in Directory.GetFiles(paths.Data, $"custom-{kind}.*")) try { File.Delete(f); } catch { }
    }

    /// <summary>Windows' accent colour as #rrggbb (DWM keeps it as 0xAABBGGRR), or null.</summary>
    public static string? SystemAccent()
    {
        try
        {
            if (Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM")?.GetValue("AccentColor") is int v)
            {
                uint c = unchecked((uint)v);
                return $"#{c & 0xff:x2}{(c >> 8) & 0xff:x2}{(c >> 16) & 0xff:x2}";
            }
        }
        catch { }
        return null;
    }

    public static bool SystemIsDark()
    {
        try { return Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")?.GetValue("AppsUseLightTheme") is int v && v == 0; }
        catch { return true; }
    }

    // --- power ---
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    /// <summary>(has a battery, percent, charging/plugged in)</summary>
    public static (bool has, int percent, bool charging) Battery()
    {
        if (!GetSystemPowerStatus(out var s) || (s.BatteryFlag & 128) != 0 || s.BatteryFlag == 255 || s.BatteryLifePercent > 100) return (false, 100, false);
        return (true, s.BatteryLifePercent, s.ACLineStatus == 1);
    }
    static bool? OnAc() => GetSystemPowerStatus(out var s) && s.ACLineStatus != 255 ? s.ACLineStatus == 1 : null;

    void OnPowerMode(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.StatusChange) return;
        var now = OnAc();
        if (now == null || now == _onAc) return;
        _onAc = now;
        Moment(now.Value ? "charger-in" : "charger-out");
    }

    void CheckBattery()
    {
        var (has, pct, charging) = Battery();
        if (!has) return;
        _fullSaid ??= charging && pct >= 100;   // don't announce what was already true at start
        if (!charging && pct <= 20 && !_lowSaid) { _lowSaid = true; Moment("battery-low", $"Battery is at {pct}%"); }
        if (charging || pct > 25) _lowSaid = false;
        if (charging && pct >= 100 && _fullSaid == false) { _fullSaid = true; Moment("battery-full", "Battery full"); }
        if (pct < 95) _fullSaid = false;
    }

    /// <summary>charger-in, charger-out, battery-low, battery-full (for the island's pop-ups).</summary>
    public event Action<string>? PowerMoment;

    void Moment(string type, string? detail = null)
    {
        _log.Info("power", type);
        _bridge.Emit("onPowerMoment", new { type, detail });
        PowerMoment?.Invoke(type);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerMode;
        _battery.Stop();
    }
}
