// Developer test hooks (only with --dev): lines written to <data>\debug\cmd.txt are carried out,
// so PCC can be tested without moving the mouse. Results go to the log (logs\pcc.log).
//   show | hide | unload | js <script> | shot <file.png> | island open|close|tab <name>|notch|pill|hud
//   notify <text> | snooze <minutes> | built | close-signin | quit
using System;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Pcc.Core;

namespace Pcc.App;

public static class DevCommands
{
    public static void Watch(AppPaths paths, Host host)
    {
        string dir = Path.Combine(paths.Data, "debug");
        Directory.CreateDirectory(dir);
        var w = new FileSystemWatcher(dir, "cmd.txt") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size, EnableRaisingEvents = true };
        void Run() => host.App.Dispatcher.BeginInvoke(new Action(() => Execute(Path.Combine(dir, "cmd.txt"), host)), DispatcherPriority.Background);
        w.Changed += (_, _) => Run();
        w.Created += (_, _) => Run();
        GC.KeepAlive(w);
        _watcher = w;
        host.Logger.Info("dev", "test commands on: " + Path.Combine(dir, "cmd.txt"));
    }

    static FileSystemWatcher? _watcher;

    static Pcc.App.Island2.SkiaIsland? s_test;

    static async void Execute(string file, Host host)
    {
        string[] lines;
        try { lines = File.ReadAllLines(file); File.Delete(file); } catch { return; }
        var log = host.Logger;
        foreach (var raw in lines.Select(l => l.Trim()).Where(l => l != ""))
        {
            log.Info("dev", "> " + raw);
            int sp = raw.IndexOf(' ');
            string cmd = sp > 0 ? raw[..sp] : raw, rest = sp > 0 ? raw[(sp + 1)..] : "";
            try
            {
                switch (cmd)
                {
                    case "show": host.Dashboard?.ShowAndFocus(); break;
                    case "hide": host.Dashboard?.Hide(); break;
                    case "js": if (host.Dashboard != null) log.Info("dev", "= " + await host.Dashboard.Eval(rest)); break;
                    case "shot": if (host.Dashboard != null) { await host.Dashboard.Screenshot(rest); log.Info("dev", "shot saved"); } break;
                    case "notify": host.NotifyTest(rest); break;
                    case "snooze": host.Snooze(double.TryParse(rest, out var m) ? m : 0); break;
                    case "built": log.Info("dev", "not built yet: " + string.Join(", ", host.BridgeApi.NotBuilt)); break;
                    case "island2":
                    {
                        var p2 = rest.Split(' ', 2);
                        if (p2[0] == "stop") { s_test?.Dispose(); s_test = null; break; }
                        if (s_test == null && host.NewIslands.Any() && p2[0] is "open" or "close" or "tab")
                        {
                            foreach (var ni in host.NewIslands)
                                if (p2[0] == "open") ni.WithScene(sc => sc.Open(true));
                                else if (p2[0] == "close") ni.WithScene(sc => sc.Close());
                                else if (Enum.TryParse<Pcc.App.Island2.Panel>(p2.Length > 1 ? p2[1] : "", true, out var np)) ni.WithScene(sc => { sc.Open(true); sc.SelectTab(np); });
                            break;
                        }
                        if (p2[0] == "state") { foreach (var ni in host.NewIslands) log.Info("dev", "new island: " + ni.Describe()); break; }
                        if (s_test == null || p2[0] == "start")
                        {
                            s_test?.Dispose();
                            s_test = new Pcc.App.Island2.SkiaIsland(host, host.Media!, (k, f) => Pcc.App.Island2.TabSet.Make(k, f));
                            s_test.Overlay.Failed += e => log.Warn("island2", e);
                            log.Info("dev", "island2 on " + s_test.Adapter);
                        }
                        switch (p2[0])
                        {
                            case "open": s_test.WithScene(sc => sc.Open(true)); break;
                            case "close": s_test.WithScene(sc => sc.Close()); break;
                            case "tab": if (Enum.TryParse<Pcc.App.Island2.Panel>(p2.Length > 1 ? p2[1] : "", true, out var pn)) s_test.WithScene(sc => sc.SelectTab(pn)); break;
                        }
                        break;
                    }
                    case "island":
                        var isl = host.IslandWin;
                        var parts = rest.Split(' ', 2);
                        if (parts[0] == "call") { host.IslandCtl?.Call?.SetUse(parts.Length > 1 && parts[1] != "end" ? [parts[1]] : [], []); break; }
                        if (parts[0] == "notes") { host.IslandCtl?.Notifications?.AddTest(parts.Length > 1 && int.TryParse(parts[1], out var tn) ? tn : 12); break; }
                        if (parts[0] == "update") { host.IslandCtl?.SetUpdate(new Pcc.Core.Island.IslandUpdate(parts.Length > 1 ? parts[1] : "available", "3.0.1", 40)); break; }
                        if (isl == null) { log.Info("dev", "island is off"); break; }
                        switch (parts[0])
                        {
                            case "open": isl.OpenIsland(pin: true); break;
                            case "close": isl.CloseIsland(); break;
                            case "tab": isl.SelectTab(parts.Length > 1 ? parts[1] : "music"); break;
                            case "notch": isl.SetNotch(true); break;
                            case "pill": isl.SetNotch(false); break;
                            case "hud": isl.ShowVolumeHud(0.5f, false); break;
                            case "nudge": host.IslandCtl?.SetNudge(new Pcc.Core.Island.IslandNudge(90)); break;
                            case "party": case "dance": case "confetti": isl.Celebrate(parts[0]); break;
                            case "web": if (host.IslandCtl?.Web is { } web) web.OpenByName(isl, parts.Length > 1 ? parts[1] : "YouTube Music"); break;
                            case "call": host.IslandCtl?.Call?.SetUse(parts.Length > 1 && parts[1] != "end" ? [parts[1]] : [], []); break;
                            case "phone": if (host.IslandCtl?.Phone is { } ph) { if (parts.Length > 1 && parts[1] == "stop") ph.Stop(); else ph.Start(parts.Length > 1 && parts[1] == "force"); log.Info("dev", "phone url: " + ph.Url); } break;
                            case "captures": if (host.IslandCtl?.Launcher is { } la) la.ShowCaptures(); break;
                            case "remind": host.IslandCtl?.Reminders?.Add(parts.Length > 1 ? parts[1] : "stretch in 1 min"); break;
                            case "save": host.IslandCtl?.Shelf?.ToggleSaved(parts.Length > 1 ? parts[1] : "Champ's test snippet"); break;
                            case "clips": host.IslandCtl?.Shelf?.SetFilter(parts.Length > 1 ? parts[1] : "all"); break;
                            case "mini": isl.SetMini(parts.Length < 2 || parts[1] != "off"); break;
                            case "notes": host.IslandCtl?.Notifications?.AddTest(parts.Length > 1 && int.TryParse(parts[1], out var nn) ? nn : 12); break;
                            case "measure": log.Info("dev", "island measure: " + await isl.Measure()); break;
                            case "state": log.Info("dev", "island state: " + isl.DebugState() + " | front " + Pcc.App.Platform.Foreground.Current); break;
                            case "update": host.IslandCtl?.SetUpdate(new Pcc.Core.Island.IslandUpdate(parts.Length > 1 ? parts[1] : "available", "3.0.1", 40)); break;
                        }
                        break;
                    case "close-signin":
                        foreach (var win in host.App.Windows.OfType<System.Windows.Window>().Where(x => x.Title == "Sign in to Digiicampus").ToList()) win.Close();
                        break;
                    case "taskbar":
                        { var tp = rest.Split(' '); if (tp.Length > 1 && tp[0] == "hover") host.TaskbarCtl?.FakeHover(int.TryParse(tp[1], out var hi) ? hi : null); if (tp.Length > 1 && tp[0] == "click") host.TaskbarCtl?.FakeClick(tp[1]); if (tp.Length > 2 && tp[0] == "drag" && int.TryParse(tp[1], out var df) && int.TryParse(tp[2], out var dt)) host.TaskbarCtl?.FakeDrag(df, dt, tp.Length > 3 && tp[3] == "drop"); if (tp.Length > 1 && tp[0] == "fakescreen") host.TaskbarCtl?.FakeScreen(tp[1] == "on"); if (tp.Length > 1 && tp[0] == "hover2") host.TaskbarCtl?.FakeHoverExtra(int.TryParse(tp[1], out var h2) ? h2 : null); if (tp.Length > 1 && tp[0] == "alttab") log.Info("dev", "alttab: " + (host.TaskbarCtl?.FakeAltTab(tp[1], string.Join(" ", tp.Skip(2))) ?? "none")); if (tp.Length > 1 && tp[0] == "start") log.Info("dev", "start: " + (host.TaskbarCtl?.FakeStart(tp[1], string.Join(" ", tp.Skip(2))) ?? "none")); if (tp.Length > 2 && tp[0] == "trayclick") host.TaskbarCtl?.FakeTrayClick(tp[1], tp[2] == "right"); }
                        log.Info("dev", "taskbar: " + (host.TaskbarCtl?.DebugState() ?? "none"));
                        break;
                    case "livewall":   // livewall file <path> | clear | state
                        {
                            var parts2 = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                            if (host.Wall is { } wall)
                            {
                                if (parts2.Length > 1 && parts2[0] == "js") { log.Info("dev", "livewall = " + await wall.LiveEval(parts2[1])); break; }
                                if (parts2.Length > 0 && parts2[0] == "maketest") { var made = await WallpaperFeatures.MakeTestVideo(System.IO.Path.Combine(host.DataDir, "test-video")); log.Info("dev", "test video: " + made); wall.SetLiveFileForTest(made); }
                                else if (parts2.Length > 1 && parts2[0] == "file") wall.SetLiveFileForTest(parts2[1].Trim('"'));
                                else if (parts2.Length > 0 && parts2[0] == "clear") wall.SetLiveFileForTest("");
                                log.Info("dev", "live wallpaper: " + wall.LiveState + " | page: " + await wall.LivePage());
                            }
                            break;
                        }
                    case "quit": host.Quit(); return;
                }
            }
            catch (Exception ex) { log.Error("dev", raw + " failed: " + ex.Message); }
        }
    }
}
