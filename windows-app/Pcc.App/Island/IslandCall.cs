// The island's Call tab: while an app is using your mic (a call, a meeting, a voice chat) it shows
// how long it's been going, which app has the mic (and the camera), a big Mute button, and how long
// the class you're in has left. "Check camera" shows your camera (mirrored, like a mirror) only
// while you're looking. "In a call" comes from Windows' own record of which apps use the mic.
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
    readonly CameraMirror _cam;
    readonly Border _camBox;
    VolumeWatcher? _mic;
    IReadOnlyList<string> _micApps = [], _camApps = [];
    DateTime? _since;
    DateTime _lastBuild;
    TimeSpan _lastLength;
    bool _mirror = true;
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
        _cam = new CameraMirror(log);
        _cam.Changed += Bump;
        _camBox = new Border { Width = 176, Height = 99, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), ClipToBounds = true, Child = _cam.View };
        _cam.View.RenderTransformOrigin = new Point(0.5, 0.5);
        _tick.Tick += (_, _) =>
        {
            // The camera is let go as soon as the Call tab isn't on screen.
            if (_cam.On && DateTime.Now - _lastBuild > TimeSpan.FromSeconds(2.5)) _cam.Stop();
            if (!InCall && !_cam.On) _tick.Stop();
            Bump();
        };
    }

    void Bump() { _version++; Changed?.Invoke(); }

    VolumeWatcher? Mic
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

    /// <summary>Opens or closes the camera check (test command too).</summary>
    public void ToggleCamera()
    {
        if (_cam.On) _cam.Stop();
        else { _lastBuild = DateTime.Now; _ = _cam.StartAsync(); _tick.Start(); }
    }

    public string Key(string tab) => $"call{_version}";

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    string? MeetingLine()
    {
        if (Meeting?.Invoke() is not { } m) return null;
        var left = m.Ends - DateTime.Now;
        if (left <= TimeSpan.Zero) return null;
        return $"{m.Name} ends in {(left.TotalMinutes < 1 ? "under a minute" : left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{(int)Math.Ceiling(left.TotalMinutes)} min")}";
    }

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        _lastBuild = DateTime.Now;
        if (_camBox.Parent is Panel old) old.Children.Remove(_camBox);
        var dim = (Brush)w.FindResource("Dim");

        if (_since == null && !_cam.On)
        {
            string sub = _cam.Problem != "" ? _cam.Problem + "."
                : _lastLength > TimeSpan.FromSeconds(5) ? $"Your last call ran {Clock(_lastLength)}." : "When an app uses your mic, the call timer and Mute show up here.";
            w.Empty("Headphones", "No call right now", sub);
            var chk = new Button { Content = "Check camera", Style = (Style)w.FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), ToolTip = "See yourself before you join. Only you see this." };
            chk.Click += (_, e) => { e.Handled = true; ToggleCamera(); };
            body.Add(chk);
            return;
        }

        var g = new Grid { Margin = new Thickness(6, 8, 6, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left: the camera, when it's open.
        if (_cam.On)
        {
            _cam.View.RenderTransform = new ScaleTransform(_mirror ? -1 : 1, 1);
            _camBox.Margin = new Thickness(0, 0, 14, 0);
            g.Children.Add(_camBox);
        }

        // Middle: who, how long, what's left.
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (_since != null)
        {
            var who = new StackPanel { Orientation = Orientation.Horizontal };
            who.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(48, 209, 88)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            who.Children.Add(new TextBlock { Text = string.Join(", ", _micApps), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = dim, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = _cam.On ? 110 : 220 });
            mid.Children.Add(who);
            mid.Children.Add(new TextBlock { Text = Clock(DateTime.Now - _since.Value), FontSize = _cam.On ? 26 : 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 1, 0, 0) });
            var extra = MeetingLine() ?? (_camApps.Count > 0 ? "Camera on · " + string.Join(", ", _camApps) : null);
            if (extra != null) mid.Children.Add(new TextBlock { Text = extra, FontSize = 11.5, Foreground = dim, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        else
        {
            mid.Children.Add(new TextBlock { Text = "Camera check", FontSize = 15, FontWeight = FontWeights.SemiBold });
            mid.Children.Add(new TextBlock { Text = _cam.Problem != "" ? _cam.Problem : "Only you see this. It closes when you leave the tab.", FontSize = 11.5, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        }
        Grid.SetColumn(mid, 1);
        g.Children.Add(mid);

        // Right: the round buttons.
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        double big = _cam.On ? 44 : 56;
        if (_cam.On) btns.Children.Add(Round("FlipHorizontal2", _mirror ? "Show as others see you" : "Show as a mirror", big, false, () => { _mirror = !_mirror; Bump(); }));
        btns.Children.Add(Round(_cam.On ? "VideoOff" : "Video", _cam.On ? "Close the camera" : "Check your camera (only you see it)", big, false, ToggleCamera));
        if (_since != null)
        {
            bool muted = Mic?.Muted ?? false;
            btns.Children.Add(Round(muted ? "MicOff" : "Mic", muted ? "Unmute your mic (every app)" : "Mute your mic (every app)", big, muted, () => { try { Mic?.SetMuted(!muted); } catch { } Bump(); }));
        }
        Grid.SetColumn(btns, 2);
        g.Children.Add(btns);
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
