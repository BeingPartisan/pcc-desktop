// Moving people from Electron PCC (2.x) to this one, with nothing for them to do.
// Electron PCC 2.11+ finds 3.0 on GitHub, downloads and installs it, and leaves a note in its own data
// folder (switch-to-3.json) before it closes. On the first start that finds that note, after the data has
// come across (Host.ImportFromElectron), this takes over:
//   1. "Start with Windows" moves across: if Electron PCC's Run line exists, PCC's own is set and the old one goes.
//   2. Electron PCC is uninstalled quietly (its own uninstaller, /S). Its data folder stays, as a backup:
//      the Electron uninstaller keeps it and some of PCC's files still read from it.
//   3. The note is renamed to switch-to-3.done.json with what happened, so it only runs once.
// Without the note (someone trying 3.0 next to 2.x, like Partisan's trial week) nothing is touched.
// A test copy (--data) only says what it would do.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;
using Pcc.Core;

namespace Pcc.App.Platform;

public static class ElectronTakeover
{
    public const string NoteFile = "switch-to-3.json";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ElectronRunName = "com.partisan.pcc";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>True when Electron PCC asked to be replaced (its note is in its data folder).</summary>
    public static bool Asked(string? electronData) =>
        electronData != null && File.Exists(Path.Combine(electronData, NoteFile));

    /// <summary>Runs the takeover in the background. <paramref name="done"/> gets a short line for a pop-up, or null.</summary>
    public static void Start(string electronData, bool dryRun, Autostart autostart, Log log, Action<string?> done) =>
        Task.Run(() =>
        {
            string? said = null;
            try { said = Run(electronData, dryRun, autostart, log); }
            catch (Exception ex) { log.Error("switch", "taking over from Electron PCC failed: " + ex.Message); }
            done(said);
        });

    static string? Run(string electronData, bool dryRun, Autostart autostart, Log log)
    {
        string note = Path.Combine(electronData, NoteFile);
        string what = dryRun ? "would " : "";
        log.Info("switch", "Electron PCC asked to be replaced by PCC 3.0" + (dryRun ? " (test copy: only saying what it would do)" : ""));

        // 1. Start with Windows.
        bool hadAutostart;
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, !dryRun))
        {
            hadAutostart = run?.GetValue(ElectronRunName) is string;
            if (hadAutostart)
            {
                log.Info("switch", what + "move \"Start with Windows\" across");
                if (!dryRun) { autostart.Set(true); run!.DeleteValue(ElectronRunName, false); }
            }
        }

        // 2. Close what's left of Electron PCC (it quits itself before installing 3.0), then uninstall it.
        var (name, uninstall) = FindUninstaller();
        bool removed = false;
        if (uninstall == null) log.Info("switch", "Electron PCC isn't installed any more");
        else
        {
            log.Info("switch", $"{what}uninstall {name}");
            if (!dryRun)
            {
                foreach (var p in Process.GetProcessesByName("Personal Command Center"))
                    try { if (!p.WaitForExit(15000)) p.Kill(true); } catch { }
                removed = RunQuiet(uninstall, log);
            }
        }

        // 3. Once only.
        if (!dryRun)
        {
            var result = new { at = DateTime.Now.ToString("s"), autostartMoved = hadAutostart, uninstalled = removed, app = name };
            File.WriteAllText(Path.Combine(electronData, "switch-to-3.done.json"), JsonSerializer.Serialize(result));
            File.Delete(note);
        }
        log.Info("switch", dryRun ? "done (nothing changed)" : removed ? "old PCC removed, 3.0 has taken over" : "3.0 has taken over");
        return dryRun ? null : "Welcome to PCC 3.0. Everything came across, and the old PCC has been tidied away.";
    }

    /// <summary>Electron PCC's uninstall entry: its name and quiet uninstall command.</summary>
    static (string? name, string? command) FindUninstaller()
    {
        using var root = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (root == null) return (null, null);
        foreach (var id in root.GetSubKeyNames())
        {
            using var k = root.OpenSubKey(id);
            if (k?.GetValue("DisplayName") is not string n || !n.StartsWith("Personal Command Center", StringComparison.OrdinalIgnoreCase)) continue;
            var cmd = k.GetValue("QuietUninstallString") as string;
            if (string.IsNullOrWhiteSpace(cmd) && k.GetValue("UninstallString") is string u) cmd = u + " /S";
            return (n, cmd);
        }
        return (null, null);
    }

    static bool RunQuiet(string command, Log log)
    {
        // "C:\...\Uninstall Personal Command Center.exe" /currentuser /S
        string exe, args;
        if (command.StartsWith('"')) { int end = command.IndexOf('"', 1); exe = command[1..end]; args = command[(end + 1)..].Trim(); }
        else { int sp = command.IndexOf(' '); exe = sp < 0 ? command : command[..sp]; args = sp < 0 ? "" : command[(sp + 1)..]; }
        if (!File.Exists(exe)) { log.Warn("switch", "the old uninstaller is missing"); return false; }
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
        if (p == null) return false;
        if (!p.WaitForExit(180_000)) { log.Warn("switch", "the old uninstaller is taking too long"); return false; }
        log.Info("switch", "old uninstaller finished, code " + p.ExitCode);
        return p.ExitCode == 0;
    }
}
