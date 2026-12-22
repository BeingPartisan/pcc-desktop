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
                    case "traymenu": await host.TrayShot(rest); log.Info("dev", "tray menu shot saved"); break;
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
                    {
                        var parts = rest.Split(' ', 2);
                        var ih = host.IslandCtl;
                        string arg = parts.Length > 1 ? parts[1] : "";
                        void Each(Action<Pcc.App.Island2.IslandScene> a) { foreach (var ni in host.NewIslands) ni.WithScene(a); }
                        switch (parts[0])
                        {
                            case "open": Each(sc => sc.Open(true)); break;
                            case "close": Each(sc => sc.Close()); break;
                            case "menu": foreach (var ni in host.NewIslands) { ni.Feed.Do(ni.Feed.Menu); break; } break;   // the right-click menu, at the mouse
                            case "tab": if (Enum.TryParse<Pcc.App.Island2.Panel>(arg, true, out var np)) Each(sc => { sc.Open(true); sc.SelectTab(np); }); break;
                            case "notch": ih?.SetNotch(true); break;
                            case "pill": ih?.SetNotch(false); break;
                            case "nudge": ih?.SetNudge(new Pcc.Core.Island.IslandNudge(90)); break;
                            case "party": case "dance": case "confetti": ih?.Celebrate(parts[0]); break;
                            case "web": ih?.Web?.OpenByName(arg == "" ? "YouTube Music" : arg); break;
                            case "call": ih?.Call?.SetUse(arg != "" && arg != "end" ? [arg] : [], []); break;
                            case "phone": if (ih?.Phone is { } ph) { if (arg == "stop") ph.Stop(); else ph.Start(arg == "force"); log.Info("dev", "phone url: " + ph.Url); } break;
                            case "captures": ih?.Launcher?.ShowCaptures(); break;
                            case "remind": ih?.Reminders?.Add(arg == "" ? "stretch in 1 min" : arg); break;
                            case "shelf" when arg != "": ih?.Shelf?.Add([arg]); break;   // "island shelf <path>": put a file on the Shelf
                            case "tophone": _ = host.SendToPhone((ih?.Shelf?.Files ?? []).ToArray()).ContinueWith(t => log.Info("dev", "send to phone: " + (t.IsFaulted ? t.Exception!.GetBaseException().Message : t.Result))); break;
                            case "save": ih?.Shelf?.ToggleSaved(arg == "" ? "Champ's test snippet" : arg); break;
                            case "clips": ih?.Shelf?.SetFilter(arg == "" ? "all" : arg); break;
                            // A clip without touching the real clipboard: "cliptest add <text>", "cliptest pin <text>", "cliptest list".
                            case "cliptest" when ih?.Shelf is { } sh:
                                var ca = arg.Split(' ', 2); string ct = ca.Length > 1 ? ca[1] : "Champ's test clip";
                                if (ca[0] == "add") sh.AddClipForTest(ct);
                                else if (ca[0] == "pin") sh.TogglePin("text\u0001" + ct);
                                log.Info("dev", "clips: " + string.Join(" | ", sh._clips.Select(c => (c.Pinned ? "[pinned] " : "") + c.Text)));
                                break;
                            case "notes": ih?.Notifications?.AddTest(int.TryParse(arg, out var nn) ? nn : 12); break;
                            case "state": foreach (var ni in host.NewIslands) log.Info("dev", "island state: " + ni.Describe() + " | front " + Pcc.App.Platform.Foreground.Current); break;
                            case "update": ih?.SetUpdate(new Pcc.Core.Island.IslandUpdate(arg == "" ? "available" : arg, "3.0.1", 40)); break;
                        }
                        break;
                    }
                    case "close-signin":
                        foreach (var win in host.App.Windows.OfType<System.Windows.Window>().Where(x => x.Title == "Sign in to Digiicampus").ToList()) win.Close();
                        break;
                    case "taskbar":
                        { var tp = rest.Split(' '); if (tp.Length > 1 && tp[0] == "hover") host.TaskbarCtl?.FakeHover(int.TryParse(tp[1], out var hi) ? hi : null); if (tp.Length > 1 && tp[0] == "click") host.TaskbarCtl?.FakeClick(tp[1]); if (tp.Length > 2 && tp[0] == "drag" && int.TryParse(tp[1], out var df) && int.TryParse(tp[2], out var dt)) host.TaskbarCtl?.FakeDrag(df, dt, tp.Length > 3 && tp[3] == "drop"); if (tp.Length > 1 && tp[0] == "fakescreen") host.TaskbarCtl?.FakeScreen(tp[1] == "on"); if (tp.Length > 1 && tp[0] == "hover2") host.TaskbarCtl?.FakeHoverExtra(int.TryParse(tp[1], out var h2) ? h2 : null); if (tp.Length > 1 && tp[0] == "alttab") log.Info("dev", "alttab: " + (host.TaskbarCtl?.FakeAltTab(tp[1], string.Join(" ", tp.Skip(2))) ?? "none")); if (tp.Length > 1 && tp[0] == "start") log.Info("dev", "start: " + (host.TaskbarCtl?.FakeStart(tp[1], string.Join(" ", tp.Skip(2))) ?? "none")); if (tp.Length > 2 && tp[0] == "trayclick") host.TaskbarCtl?.FakeTrayClick(tp[1], tp[2] == "right"); }
                        log.Info("dev", "taskbar: " + (host.TaskbarCtl?.DebugState() ?? "none"));
                        break;
                    case "deck":   // deck here: what this PC would answer a phone's hello (address included)
                        log.Info("dev", "deck = " + (host.DeckCtl?.DevHere(rest.Trim() == "anynet") ?? "no Deck (sync not running)"));
                        break;
                    case "desktop":   // desktop edit | done | state | js <script>
                        {
                            var dp = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                            if (host.Wall is not { } dw) { log.Info("dev", "desktop: no wallpaper features"); break; }
                            switch (dp.Length > 0 ? dp[0] : "state")
                            {
                                case "edit": dw.EditDesktop(); break;
                                case "done": dw.DoneEditingDesktop(); break;
                                case "layers": log.Info("dev", "desktop layers (top first): " + Pcc.App.Wallpaper.Embed.Layers()); break;
                                case "js" when dp.Length > 1: log.Info("dev", "desktop = " + await dw.DesktopEval(dp[1])); break;
                                default: log.Info("dev", "desktop: " + dw.DesktopDescribe()); break;
                            }
                            break;
                        }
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
