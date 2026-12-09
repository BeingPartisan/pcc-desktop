// The island's Call tab: while an app is using your mic (a call, a meeting, a voice chat) it shows
// how long it's been going, which app has the mic (and the camera), and a big Mute button.
// "In a call" comes from Windows' own privacy record of which apps are using the mic right now.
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
    IReadOnlyList<string> _micApps = [], _camApps = [];
    DateTime? _since;
    TimeSpan _lastLength;
    int _version;

    public string[] Tabs => ["call"];
    public event Action? Changed;
    /// <summary>A call started (app name) or ended (null).</summary>
    public event Action<string?>? CallChanged;
    public bool InCall => _since != null;

    public IslandCall(Log log)
    {
        _log = log;
        _tick.Tick += (_, _) => Bump();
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
        _camApps = cam;
        bool on = _micApps.Count > 0;
        if (on && _since == null) { _since = DateTime.Now; _tick.Start(); CallChanged?.Invoke(_micApps[0]); }
        else if (!on && _since != null) { _lastLength = DateTime.Now - _since.Value; _since = null; _tick.Stop(); CallChanged?.Invoke(null); }
        Bump();
    }

    public string Key(string tab) => $"call{_version}";

    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        if (_since == null)
        {
            string sub = _lastLength > TimeSpan.FromSeconds(5) ? $"Your last call ran {Clock(_lastLength)}." : "When an app uses your mic, the call timer and Mute show up here.";
            w.Empty("Headphones", "No call right now", sub);
            return;
        }
        var g = new Grid { Margin = new Thickness(6, 8, 6, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var who = new StackPanel { Orientation = Orientation.Horizontal };
        who.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Color.FromRgb(48, 209, 88)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        who.Children.Add(new TextBlock { Text = string.Join(", ", _micApps), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = (Brush)w.FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 });
        left.Children.Add(who);
        left.Children.Add(new TextBlock { Text = Clock(DateTime.Now - _since.Value), FontSize = 34, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) });
        if (_camApps.Count > 0)
            left.Children.Add(new TextBlock { Text = "Camera on · " + string.Join(", ", _camApps), FontSize = 11.5, Foreground = (Brush)w.FindResource("Dim") });
        g.Children.Add(left);

        bool muted = Mic?.Muted ?? false;
        var btn = new Border
        {
            Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(muted ? Color.FromRgb(255, 69, 58) : Tones.Tile),
            ToolTip = muted ? "Unmute your mic" : "Mute your mic",
            Child = new Icon { Kind = muted ? "MicOff" : "Mic", Size = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        btn.MouseLeftButtonUp += (_, e) => { e.Handled = true; try { Mic?.SetMuted(!muted); } catch { } Bump(); };
        Grid.SetColumn(btn, 1);
        g.Children.Add(btn);
        body.Add(g);
        body.Add(new TextBlock { Text = muted ? "Muted for every app" : "Mute works for every app at once", FontSize = 11, Foreground = (Brush)w.FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 4, 0) });
    }
}
