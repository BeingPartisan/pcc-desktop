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

    public string Key(string tab) => $"call{_version}";

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    internal string? MeetingLine()
    {
        if (Meeting?.Invoke() is not { } m) return null;
        var left = m.Ends - DateTime.Now;
        if (left <= TimeSpan.Zero) return null;
        return $"{m.Name} ends in {(left.TotalMinutes < 1 ? "under a minute" : left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{(int)Math.Ceiling(left.TotalMinutes)} min")}";
    }

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        var dim = (Brush)w.FindResource("Dim");
        if (_since == null)
        {
            w.Empty("Headphones", "No call right now", _lastLength > TimeSpan.FromSeconds(5)
                ? $"Your last call ran {Clock(_lastLength)}." : "When an app uses your mic, the call timer and Mute show up here.");
            return;
        }
        var g = new Grid { Margin = new Thickness(6, 8, 6, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var who = new StackPanel { Orientation = Orientation.Horizontal };
        who.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(48, 209, 88)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        who.Children.Add(new TextBlock { Text = string.Join(", ", _micApps), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = dim, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 });
        info.Children.Add(who);
        info.Children.Add(new TextBlock { Text = Clock(DateTime.Now - _since.Value), FontSize = 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 1, 0, 0) });
        var extra = MeetingLine() ?? (_camApps.Count > 0 ? "Camera on · " + string.Join(", ", _camApps) : null);
        if (extra != null) info.Children.Add(new TextBlock { Text = extra, FontSize = 11.5, Foreground = dim, TextTrimming = TextTrimming.CharacterEllipsis });
        g.Children.Add(info);
        bool muted = Mic?.Muted ?? false;
        var mute = Round(muted ? "MicOff" : "Mic", muted ? "Unmute your mic (every app)" : "Mute your mic (every app)", 64, muted, () => { try { Mic?.SetMuted(!muted); } catch { } Bump(); });
        mute.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(mute, 1);
        g.Children.Add(mute);
        body.Add(g);
    }

    static Border Round(string icon, string tip, double size, bool red, Action click)
    {
        var b = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Cursor = Cursors.Hand, Margin = new Thickness(8, 0, 0, 0), ToolTip = tip,
            Background = new SolidColorBrush(red ? Color.FromRgb(255, 69, 58) : Tones.Tile),
            Child = new Icon { Kind = icon, Size = size * 0.38, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        if (!red)
        {
            b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Tones.TileHover);
            b.MouseLeave += (_, _) => b.Background = new SolidColorBrush(Tones.Tile);
        }
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}
