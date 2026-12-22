// Notices which app is in front, every 15 seconds, for Desktop mode's Screen time and Play time cards.
// Only runs while Desktop mode is on. Time away from the PC (no input for 5 minutes, unless something
// full screen is playing) doesn't count. Stays on this PC (UsageLog).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core.Usage;

namespace Pcc.App.Wallpaper;

sealed class AppUsage : IDisposable
{
    static readonly TimeSpan Every = TimeSpan.FromSeconds(15);
    static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(5);
    const int IdleMs = 5 * 60 * 1000;

    readonly UsageLog _log;
    DispatcherTimer? _timer;
    DateTime _lastSave = DateTime.Now;
    readonly Dictionary<uint, (string Name, bool Game)> _names = new();   // process id -> what it's called

    public event Action? Changed;

    public AppUsage(string file) { _log = new UsageLog(file); }

    public bool Running => _timer != null;

    public void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = Every };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void Stop()
    {
        _timer?.Stop(); _timer = null;
        _log.Save();
    }

    public object Snapshot() => _log.Snapshot(DateTime.Now);

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    static long IdleFor()
    {
        var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref li) ? unchecked((uint)Environment.TickCount - li.dwTime) : 0;
    }

    void Tick()
    {
        try
        {
            bool full = Foreground.Current == "fullscreen";
            if (IdleFor() > IdleMs && !full) return;
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return;
            string cls = Foreground.FrontClass();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return;   // the desktop and the taskbar aren't apps
            GetWindowThreadProcessId(h, out var pid);
            if (pid == 0) return;
            if (!_names.TryGetValue(pid, out var who))
            {
                who = Describe(pid, full);
                if (_names.Count > 300) _names.Clear();
                _names[pid] = who;
            }
            if (who.Name == "") return;
            _log.Add(DateTime.Now, who.Name, Every.TotalSeconds, who.Game || (full && LooksLikeGame(who.Name)));
            if (DateTime.Now - _lastSave > SaveEvery) { _lastSave = DateTime.Now; _log.Save(); }
            Changed?.Invoke();
        }
        catch { /* the next tick tries again */ }
    }

    // Folders games live in. A full-screen app that isn't a browser or a video player counts too.
    static readonly string[] GameFolders = { @"\steamapps\common\", @"\epic games\", @"\riot games\", @"\xboxgames\", @"\gog games\", @"\gog galaxy\games\", @"\ubisoft game launcher\games\", @"\ea games\", @"\battle.net\", @"\minecraft" };
    static readonly string[] NotGames = { "chrome", "edge", "firefox", "opera", "brave", "vivaldi", "vlc", "media player", "movies", "netflix", "youtube", "powerpoint", "photos", "mpc", "potplayer", "pcc", "explorer" };

    static bool LooksLikeGame(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var x in NotGames) if (n.Contains(x)) return false;
        return true;
    }

    static (string, bool) Describe(uint pid, bool full)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            string name = p.ProcessName, path = "";
            try { path = p.MainModule?.FileName ?? ""; } catch { /* elevated or protected: the process name will do */ }
            if (path != "")
            {
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(path);
                    string d = (v.FileDescription ?? "").Trim();
                    if (d.Length is > 1 and < 50 && !d.Contains(".exe", StringComparison.OrdinalIgnoreCase)) name = d;
                    else if ((v.ProductName ?? "").Trim() is { Length: > 1 and < 50 } pn) name = pn;
                }
                catch { }
            }
            name = Friendly(name);
            string lower = path.ToLowerInvariant();
            bool game = false;
            foreach (var f in GameFolders) if (lower.Contains(f)) { game = true; break; }
            return (name, game);
        }
        catch { return ("", false); }
    }

    // Tidy names Windows gives some apps.
    static string Friendly(string n) => n switch
    {
        "msedge" or "Microsoft Edge" => "Edge",
        "chrome" or "Google Chrome" => "Chrome",
        "firefox" or "Firefox" => "Firefox",
        "Code" or "Visual Studio Code" => "VS Code",
        "WINWORD" or "Microsoft Word" => "Word",
        "EXCEL" or "Microsoft Excel" => "Excel",
        "POWERPNT" or "Microsoft PowerPoint" => "PowerPoint",
        "explorer" or "Windows Explorer" => "File Explorer",
        "WindowsTerminal" => "Terminal",
        "Pcc" or "PCC" => "PCC",
        _ => n.Length > 0 ? char.ToUpperInvariant(n[0]) + n[1..] : n,
    };

    public void Dispose() => Stop();
}
