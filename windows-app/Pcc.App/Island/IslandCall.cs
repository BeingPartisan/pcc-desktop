// The island's Call tab: while an app is using your mic (a call, a meeting, a voice chat) it shows
// how long it's been going, which app has the mic (and the camera), a big Mute button, and how long
// the class you're in has left. "In a call" comes from Windows' own record of which apps use the mic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandCall : IIslandTab
{
    readonly Log _log;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    VolumeWatcher? _mic;
    internal IReadOnlyList<string> _micApps = [], _camApps = [];
    internal DateTime? _since;
    internal TimeSpan _lastLength;
    int _version;

    public string[] Tabs => ["call"];
    public event Action? Changed;
    /// <summary>A call started (app name) or ended (null).</summary>
    public event Action<string?>? CallChanged;
    public bool InCall => _since != null;
    /// <summary>What you're in right now and when it ends (a class from the timetable), if anything.</summary>
    public Func<(string Name, DateTime Ends)?>? Meeting { get; set; }

    public IslandCall(Log log)
    {
        _log = log;
        _tick.Tick += (_, _) => { if (!InCall) _tick.Stop(); Bump(); };
    }

    internal void Bump() { _version++; Changed?.Invoke(); }

    internal VolumeWatcher? Mic
    {
        get
        {
            if (_mic != null) return _mic;
            try { _mic = new VolumeWatcher(1); _mic.Changed += (_, _, _) => Application.Current?.Dispatcher.BeginInvoke(new Action(Bump)); }
            catch (Exception ex) { _log.Warn("call", "no microphone: " + ex.Message); }
            return _mic;
        }
    }

    /// <summary>Which apps have the mic and the camera right now.</summary>
    public void SetUse(IReadOnlyList<string> mic, IReadOnlyList<string> cam)
    {
        _micApps = mic.Where(a => !a.Equals("PCC", StringComparison.OrdinalIgnoreCase)).ToList();
        _camApps = cam.Where(a => !a.Equals("PCC", StringComparison.OrdinalIgnoreCase)).ToList();
        bool on = _micApps.Count > 0;
        if (on && _since == null) { _since = DateTime.Now; _tick.Start(); CallChanged?.Invoke(_micApps[0]); }
        else if (!on && _since != null) { _lastLength = DateTime.Now - _since.Value; _since = null; CallChanged?.Invoke(null); }
        Bump();
    }

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    internal string? MeetingLine()
    {
        if (Meeting?.Invoke() is not { } m) return null;
        var left = m.Ends - DateTime.Now;
        if (left <= TimeSpan.Zero) return null;
        return $"{m.Name} ends in {(left.TotalMinutes < 1 ? "under a minute" : left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{(int)Math.Ceiling(left.TotalMinutes)} min")}";
    }

}
