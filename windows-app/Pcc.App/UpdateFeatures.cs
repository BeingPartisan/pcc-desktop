// Updates, through Velopack and PCC's GitHub releases: a port of Electron PCC's updater (main.js).
// Checks at start and every 30 minutes; nothing downloads or installs without a yes. Each stage
// goes to the dashboard as onUpdateStatus (its own dialog asks) and to the island's update row.
//   status.state: available | downloading | downloaded | none | error
// A copy that isn't installed (a dev or test run) walks through a made-up 9.9.9 instead, like Electron.
using System;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pcc.Core;
using Pcc.Core.Island;
using Velopack;
using Velopack.Sources;

namespace Pcc.App;

public sealed class UpdateFeatures
{
    const string Repo = "https://github.com/BeingPartisan/pcc-desktop";
    static readonly TimeSpan Every = TimeSpan.FromMinutes(30);

    readonly Log _log;
    readonly Bridge _bridge;
    readonly Dispatcher _ui;
    readonly Func<bool> _dashHidden;
    readonly Action<string, string, Action> _notify;
    readonly UpdateManager? _mgr;
    UpdateInfo? _info;
    JsonObject? _last;          // replayed when the dashboard asks (after a reload)
    bool _manual;
    string? _announced;
    DispatcherTimer? _timer, _preview;

    /// <summary>The island's row: only real updates (not "up to date" or errors).</summary>
    public event Action<IslandUpdate?>? IslandUpdate;
    /// <summary>Every status, as sent to the dashboard (Desktop mode shows it too).</summary>
    public event Action<JsonObject>? Status;
    /// <summary>Asked to quit so the update can be applied.</summary>
    public event Action? Quitting;

    public UpdateFeatures(Log log, Bridge bridge, Dispatcher ui, Func<bool> dashHidden, Action<string, string, Action> notify)
    {
        _log = log; _bridge = bridge; _ui = ui; _dashHidden = dashHidden; _notify = notify;
        try
        {
            var m = new UpdateManager(new GithubSource(Repo, null, false));
            if (m.IsInstalled) _mgr = m;
        }
        catch (Exception ex) { _log.Warn("updates", "updater unavailable: " + ex.Message); }

        bridge.Handle("checkForUpdates", _ => { _ui.BeginInvoke(new Action(() => Check(true))); return new { ok = _mgr != null }; });
        bridge.Handle("getUpdateStatus", _ => _last?.DeepClone());
        bridge.Handle("updateDownload", _ => _ui.Invoke(Download));
        bridge.Handle("updateInstall", _ => _ui.Invoke(Install));
    }

    public void Start()
    {
        Check(false);
        _timer = new DispatcherTimer { Interval = Every };
        _timer.Tick += (_, _) => Check(false);
        _timer.Start();
    }

    void Send(JsonObject status)
    {
        _last = status;
        string state = status["state"]?.GetValue<string>() ?? "";
        IslandUpdate?.Invoke(state is "available" or "downloading" or "downloaded"
            ? new IslandUpdate(state, status["version"]?.GetValue<string>() ?? "", Pcc.Core.Relay.Json.Num(status["percent"]) ?? 0) : null);
        _bridge.Emit("onUpdateStatus", status.DeepClone());
        Status?.Invoke((JsonObject)status.DeepClone());
    }

    JsonObject With(Action<JsonObject> change)
    {
        var s = (JsonObject?)_last?.DeepClone() ?? new JsonObject();
        change(s);
        return s;
    }

    /// <summary>Release notes arrive as Markdown; the dialog wants plain text (like Electron's plainReleaseNotes).</summary>
    public static string PlainNotes(string? md)
    {
        var t = (md ?? "").Replace("\r\n", "\n");
        t = Regex.Replace(t, @"^\s*#+\s*", "", RegexOptions.Multiline);
        t = Regex.Replace(t, @"^\s*[-*]\s+", "• ", RegexOptions.Multiline);
        t = Regex.Replace(t, @"\*\*(.+?)\*\*|__(.+?)__", "$1$2");
        t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]+\)", "$1");
        t = Regex.Replace(t, @"<[^>]+>", "");
        t = Regex.Replace(t, @"^\s*(Co-Authored-By|Signed-off-by):.*$", "", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
        if (t.Length <= 1200) return t;
        var lines = t.Split('\n');
        string last = lines[^1], rest = string.Join("\n", lines[..^1]);
        rest = Regex.Replace(rest[..Math.Min(1150, rest.Length)], @"\s+\S*$", "");
        return rest + "…\n\n" + last;
    }

    public void Check(bool manual)
    {
        if (_mgr == null) { if (manual) StartPreview(); return; }
        string? state = _last?["state"]?.GetValue<string>();
        if (state is "downloading" or "downloaded")
        {
            if (manual) Send(With(s => s["manual"] = true));
            return;
        }
        _manual = manual;
        _log.Info("updates", manual ? "Checking for updates (manual)..." : "Checking for updates...");
        _ = Task.Run(async () =>
        {
            try
            {
                var info = await _mgr.CheckForUpdatesAsync();
                _ui.Invoke(() => Found(info));
            }
            catch (Exception ex)
            {
                _log.Error("updates", "check failed: " + ex.Message);
                _ui.Invoke(() => { if (_manual) Send(Error(ex)); _manual = false; });
            }
        });
    }

    static JsonObject Error(Exception ex) => new() { ["state"] = "error", ["message"] = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message, ["manual"] = true };

    void Found(UpdateInfo? info)
    {
        _info = info;
        if (info == null)
        {
            _log.Info("updates", "No update available — running latest version");
            if (_manual) Send(new JsonObject { ["state"] = "none", ["current"] = Host.Version, ["manual"] = true });
            _manual = false;
            return;
        }
        string v = info.TargetFullRelease.Version.ToString();
        _log.Info("updates", $"Update available: v{v}");
        Send(new JsonObject { ["state"] = "available", ["version"] = v, ["current"] = Host.Version, ["notes"] = PlainNotes(info.TargetFullRelease.NotesMarkdown), ["manual"] = _manual });
        if (_dashHidden() && _announced != v)
        {
            _announced = v;
            _notify("Update available", $"Version {v} is ready to download. Click to open.", () => { });
        }
        _manual = false;
    }

    object Download()
    {
        if (_last?["state"]?.GetValue<string>() != "available") return new { ok = false };
        if (_last["preview"]?.GetValue<bool>() == true) { PreviewDownload(); return new { ok = true }; }
        if (_mgr == null || _info == null) return new { ok = false };
        _log.Info("updates", $"Downloading update v{_info.TargetFullRelease.Version}...");
        Send(With(s => { s["state"] = "downloading"; s["percent"] = 0; }));
        var info = _info;
        _ = Task.Run(async () =>
        {
            try
            {
                await _mgr.DownloadUpdatesAsync(info, p => _ui.BeginInvoke(new Action(() => { if (_last?["state"]?.GetValue<string>() == "downloading") Send(With(s => s["percent"] = p)); })));
                _ui.Invoke(() =>
                {
                    _log.Info("updates", $"Update v{info.TargetFullRelease.Version} downloaded, ready to install");
                    Send(With(s => { s["state"] = "downloaded"; s["percent"] = 100; }));
                });
            }
            catch (Exception ex)
            {
                _log.Error("updates", "download failed: " + ex.Message);
                _ui.Invoke(() => Send(Error(ex)));
            }
        });
        return new { ok = true };
    }

    object Install()
    {
        if (_last?["state"]?.GetValue<string>() != "downloaded") return new { ok = false };
        if (_last["preview"]?.GetValue<bool>() == true)
        {
            Send(new JsonObject { ["state"] = "none", ["current"] = Host.Version, ["manual"] = true, ["preview"] = true });
            return new { ok = true };
        }
        if (_mgr == null || _info == null) return new { ok = false };
        _log.Info("updates", "Restarting to install update...");
        // Velopack waits for PCC to close, swaps the files and starts the new version.
        _mgr.WaitExitThenApplyUpdates(_info.TargetFullRelease, silent: true, restart: true);
        Quitting?.Invoke();
        return new { ok = true };
    }

    /// <summary>The island's Download / Restart buttons.</summary>
    public void FromIsland(string type) { if (type == "update-download") Download(); else Install(); }

    // --- the preview (copies that aren't installed): nothing is downloaded or installed ---

    void StartPreview()
    {
        _preview?.Stop();
        Send(new JsonObject
        {
            ["state"] = "available", ["version"] = "9.9.9", ["current"] = Host.Version, ["manual"] = true, ["preview"] = true,
            ["notes"] = "This is a preview of the update dialog.\n• Release notes from GitHub appear here\n• Download and Restart only pretend\n• The island shows the same update when you point at it",
        });
    }

    void PreviewDownload()
    {
        int percent = 0;
        Send(With(s => { s["state"] = "downloading"; s["percent"] = percent; }));
        _preview?.Stop();
        _preview = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _preview.Tick += (_, _) =>
        {
            percent += 8;
            if (percent < 100) { Send(With(s => s["percent"] = percent)); return; }
            _preview!.Stop();
            Send(With(s => { s["state"] = "downloaded"; s["percent"] = 100; }));
        };
        _preview.Start();
    }

    public void Dispose() { _timer?.Stop(); _preview?.Stop(); }
}
