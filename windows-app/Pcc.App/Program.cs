// PCC for Windows starts here.
//   PCC.exe [--hidden] [--data <folder>] [--dev]
//     --hidden   start in the tray (used when starting with Windows)
//     --data     keep everything in this folder instead of %APPDATA%\PCC (for testing)
//     --import-from <folder>  (test copies only) move across from this Electron PCC folder instead
//     --dev      developer extras: F12 opens the dashboard's DevTools, test commands in <data>\debug\cmd.txt
using System;
using System.Linq;
using System.Windows;
using Pcc.Core;
using Pcc.App.Platform;
using Velopack;

namespace Pcc.App;

public sealed record Options(bool Hidden, string? Data, bool Dev, string? ImportFrom = null)
{
    public static Options Parse(string[] args)
    {
        string? data = null;
        int i = Array.IndexOf(args, "--data");
        if (i >= 0 && i + 1 < args.Length) data = args[i + 1];
        string? from = null;
        int j = Array.IndexOf(args, "--import-from");
        if (j >= 0 && j + 1 < args.Length) from = args[j + 1];
        return new Options(args.Contains("--hidden"), data, args.Contains("--dev"), from);
    }
}

public static class Program
{
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [STAThread]
    public static void Main(string[] args)
    {
        // PCC.exe --agent-hook codex PORT: passes a Codex hook on to the island (see Island/IslandAgents.cs); first, so it's quick.
        if (args.Length >= 3 && args[0] == "--agent-hook") { Environment.Exit(Island.IslandAgents.Relay(args[1], args[2])); return; }

        // PCC.exe --taskbar-guard PID STATE FLAG: brings Windows' taskbar back if PCC ends without doing it (Taskbar/TaskbarGuard.cs).
        if (args.Length >= 4 && args[0] == "--taskbar-guard") { Environment.Exit(Taskbar.TaskbarGuard.Run(args[1], args[2], args[3])); return; }

        // Install / update / uninstall steps run here and exit early when the installer asks.
        VelopackApp.Build().Run();

        // PCC.exe --nightlight get|on|off: the island's Night light helper (see Island/NightLight.cs).
        if (args.Length >= 2 && args[0] == "--nightlight") { Environment.Exit(Island.NightLight.Helper(args[1])); return; }

        var options = Options.Parse(args);
        // PCC's own app id for the taskbar. Velopack sets "velopack.PCC", and Windows' taskbar then shows a
        // blank generic picture for PCC's button instead of its icon; with an id of its own the button uses
        // the window's icon. Test copies get another id, so they don't merge with the real PCC's button.
        // The same identity as the Start menu shortcut Velopack makes ("velopack." + packId), so Windows sees one app
        // (name, icon, taskbar button, search) instead of the shortcut plus a nameless "PCC.exe".
        SetCurrentProcessExplicitAppUserModelID(options.Data == null ? "velopack.PCC" : "Partisan.PCC.Test");
        var paths = new AppPaths(options.Data);
        using var single = new SingleInstance(paths.InstanceKey);
        if (!single.IsFirst)
        {
            single.Tell(options.Hidden ? "start" : "show");
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new Host(app, paths, options, single);
        app.Startup += (_, _) => host.Start();
        app.Run();
    }
}
