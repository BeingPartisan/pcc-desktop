// The native island: rests as a small pill (or notch) at the top of the screen, opens
// when the pointer rests on it, shows a volume pop-up when the volume changes, and
// gets out of the way of full-screen apps. While resting it never takes a click:
// clicks go straight through to whatever is underneath.
using System;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pcc.App.Platform;

namespace Pcc.App.Island;

public partial class IslandWindow : Window
{
    enum Mode { Closed, Hud, Open }

    Mode _mode = Mode.Closed;
    IntPtr _hwnd;
    readonly DispatcherTimer _tick;
    readonly MediaWatcher _mediaWatcher;
    readonly VolumeWatcher? _volume;
    MediaInfo? _media;
    DateTime _hoverSince = DateTime.MaxValue, _awaySince = DateTime.MaxValue, _hudUntil, _lastSlow;
    bool _hidden, _sliderSync, _pinned;   // pinned: opened for testing, stays until closed
    string _position;
    string _lastTab = "";
    JsonElement? _today;

    public event Action? OpenPccRequested;
    public event Action<bool>? ShapeChanged;
    public bool IsNotch => Shape.Notch;

    public IslandWindow(MediaWatcher media, VolumeWatcher? volume, bool notch, string position)
    {
        InitializeComponent();
        _mediaWatcher = media;
        _volume = volume;
        _position = position;
        Shape.Notch = notch;
        (notch ? ShapeNotch : ShapePill).IsChecked = true;
        Shape.ShapeMoved += UpdateHost;
        Shape.SizeChanged += (_, _) => UpdateHost();

        media.Changed += OnMedia;
        if (volume != null)
        {
            volume.Changed += (v, m, ours) => Dispatcher.BeginInvoke(new Action(() => OnVolume(v, m, ours)));
            SyncSlider(volume.Volume, volume.Muted);
        }

        _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _tick.Tick += (_, _) => Tick();
        Loaded += (_, _) => { Place(); SetShapeSize(CompactSize(), false); ShowCompact(); _tick.Start(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT, 0);
    }

    // --- Where and how big ---

    void Place()
    {
        double sw = SystemParameters.PrimaryScreenWidth;
        double cx = _position == "left" ? sw * 0.30 : sw / 2;
        Left = Math.Round(cx - Width / 2);
        Top = 0;
    }

    (double w, double h, double r) CompactSize()
    {
        bool music = _media != null;
        double w = music ? 260 : 200;
        return Shape.Notch ? (w + 10, 32, 14) : (w, 34, 17);
    }
    (double w, double h, double r) HudSize() => Shape.Notch ? (300, 36, 16) : (290, 38, 19);
    (double w, double h, double r) OpenSize() => (460, 236, Shape.Notch ? 30 : 28);

    void SetShapeSize((double w, double h, double r) s, bool animate, bool opening = false)
    {
        if (!animate)
        {
            Shape.BeginAnimation(IslandShape.ShapeWidthProperty, null);
            Shape.BeginAnimation(IslandShape.ShapeHeightProperty, null);
            Shape.BeginAnimation(IslandShape.RadiusProperty, null);
            Shape.ShapeWidth = s.w; Shape.ShapeHeight = s.h; Shape.Radius = s.r;
            return;
        }
        var dur = TimeSpan.FromMilliseconds(opening ? 420 : 300);
        IEasingFunction ease = opening ? new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseOut };
        Shape.BeginAnimation(IslandShape.ShapeWidthProperty, new DoubleAnimation(s.w, dur) { EasingFunction = ease });
        Shape.BeginAnimation(IslandShape.ShapeHeightProperty, new DoubleAnimation(s.h, dur) { EasingFunction = ease });
        Shape.BeginAnimation(IslandShape.RadiusProperty, new DoubleAnimation(s.r, dur) { EasingFunction = ease });
    }

    // The content area follows the outline as it animates, clipped to it.
    void UpdateHost()
    {
        var b = Shape.Body;
        Host.Margin = new Thickness(b.X, b.Y, 0, 0);
        Host.Width = Math.Max(1, b.Width);
        Host.Height = Math.Max(1, b.Height);
        var g = Shape.BodyGeometry().Clone();
        g.Transform = new TranslateTransform(-b.X, -b.Y);
        Host.Clip = g;
    }

    static void Fade(UIElement el, double to, int ms, int delay = 0)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay) };
        el.BeginAnimation(OpacityProperty, a);
        el.IsHitTestVisible = to > 0.5;
    }

    // --- Opening and closing ---

    public void OpenIsland(bool pin = false)
    {
        _pinned = pin;
        if (_mode == Mode.Open) return;
        _mode = Mode.Open;
        Native.SetExStyle(_hwnd, 0, Native.WS_EX_TRANSPARENT);
        if (_hidden) { _hidden = false; Root.Opacity = 1; }
        string tab = _lastTab != "" ? _lastTab : (_media != null ? "music" : "today");
        SelectTab(tab);
        SetShapeSize(OpenSize(), true, opening: true);
        Fade(Compact, 0, 120);
        Fade(Hud, 0, 120);
        Fade(Expanded, 1, 220, 90);
    }

    public void CloseIsland()
    {
        _pinned = false;
        if (_mode == Mode.Closed) return;
        _mode = Mode.Closed;
        Native.SetExStyle(_hwnd, Native.WS_EX_TRANSPARENT, 0);
        SetShapeSize(CompactSize(), true);
        ShowCompact();
    }

    void ShowCompact()
    {
        Fade(Expanded, 0, 120);
        Fade(Hud, 0, 120);
        Fade(Compact, 1, 200, 110);
        Compact.IsHitTestVisible = false;
    }

    public void ShowVolumeHud(float vol, bool muted)
    {
        HudGlyph.Text = VolumeGlyph(vol, muted);
        HudText.Text = muted ? "Muted" : ((int)Math.Round(vol * 100)).ToString();
        HudFill.RenderTransform = new ScaleTransform(muted ? 0 : vol, 1);
        _hudUntil = DateTime.Now.AddMilliseconds(1600);
        if (_mode == Mode.Open) return;
        if (_mode != Mode.Hud)
        {
            _mode = Mode.Hud;
            SetShapeSize(HudSize(), true, opening: true);
            Fade(Compact, 0, 100);
            Fade(Hud, 1, 180, 60);
            Hud.IsHitTestVisible = false;
        }
    }

    static string VolumeGlyph(float v, bool muted) => muted || v <= 0.001 ? "" : v < 0.34 ? "" : v < 0.67 ? "" : "";

    // --- Every frame: hover, the volume pop-up's end, progress, the little bars ---

    void Tick()
    {
        var now = DateTime.Now;
        if (!Native.GetCursorPos(out var cp)) return;
        Point p;
        try { p = PointFromScreen(new Point(cp.X, cp.Y)); } catch { return; }
        var body = Shape.Body;

        if (_mode != Mode.Open)
        {
            var hot = body; hot.Inflate(6, 4);
            if (!_hidden && hot.Contains(p))
            {
                if (_hoverSince == DateTime.MaxValue) _hoverSince = now;
                else if ((now - _hoverSince).TotalMilliseconds >= 220) { _hoverSince = DateTime.MaxValue; OpenIsland(); }
            }
            else _hoverSince = DateTime.MaxValue;
            if (_mode == Mode.Hud && now > _hudUntil) { _mode = Mode.Closed; SetShapeSize(CompactSize(), true); ShowCompact(); }
        }
        else
        {
            var keep = body; keep.Inflate(18, 18);
            if (!_pinned && !keep.Contains(p) && Mouse.LeftButton != MouseButtonState.Pressed)
            {
                if (_awaySince == DateTime.MaxValue) _awaySince = now;
                else if ((now - _awaySince).TotalMilliseconds >= 380) { _awaySince = DateTime.MaxValue; CloseIsland(); }
            }
            else _awaySince = DateTime.MaxValue;
        }

        // The little bars dance while music plays (on their own; the trial doesn't listen to the sound).
        if (_media?.Playing == true && _mode == Mode.Closed)
        {
            double t = Environment.TickCount64 / 1000.0;
            Rectangle[] bars = { Eq0, Eq1, Eq2, Eq3 };
            for (int i = 0; i < bars.Length; i++)
                bars[i].Height = 3 + 11 * Math.Abs(Math.Sin(t * (5.1 + i * 1.7) + i * 1.3)) * (0.6 + 0.4 * Math.Abs(Math.Sin(t * 0.9 + i)));
        }

        if ((now - _lastSlow).TotalMilliseconds >= 250)
        {
            _lastSlow = now;
            UpdateProgress();
            UpdateClock();
            // Out of the way of full-screen games and videos (unless it's open).
            bool full = Native.ForegroundIsFullScreen(_hwnd);
            if (full != _hidden && _mode != Mode.Open)
            {
                _hidden = full;
                Root.BeginAnimation(OpacityProperty, new DoubleAnimation(full ? 0 : 1, TimeSpan.FromMilliseconds(200)));
            }
        }
    }

    void UpdateClock()
    {
        if (_media != null) return;
        var n = DateTime.Now;
        CompactText.Text = n.ToString("h:mm tt");
        CompactRight.Text = n.ToString("ddd d");
    }

    void UpdateProgress()
    {
        var m = _media;
        if (m == null || m.Duration.TotalSeconds < 1) { ProgressFill.Width = 0; PosText.Text = ""; DurText.Text = ""; return; }
        var pos = m.Position;
        if (m.Playing) pos += DateTimeOffset.Now - m.PositionAt;
        if (pos > m.Duration) pos = m.Duration;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        double full = Math.Max(0, ((FrameworkElement)ProgressFill.Parent).ActualWidth);
        ProgressFill.Width = full * pos.TotalSeconds / m.Duration.TotalSeconds;
        PosText.Text = Fmt(pos);
        DurText.Text = Fmt(m.Duration);
    }

    static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // --- Music ---

    void OnMedia(MediaInfo? m)
    {
        bool had = _media != null;
        _media = m;
        if (m == null)
        {
            CompactArt.Visibility = Visibility.Collapsed;
            CompactGlyph.Visibility = Visibility.Visible;
            Eq.Visibility = Visibility.Collapsed;
            CompactRight.Visibility = Visibility.Visible;
            MusicSomething.Visibility = Visibility.Collapsed;
            MusicNothing.Visibility = Visibility.Visible;
            Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
            UpdateClock();
        }
        else
        {
            CompactArtBrush.ImageSource = m.Art;
            CompactArt.Visibility = m.Art != null ? Visibility.Visible : Visibility.Collapsed;
            CompactGlyph.Visibility = m.Art != null ? Visibility.Collapsed : Visibility.Visible;
            CompactGlyph.Text = "";
            CompactText.Text = string.IsNullOrEmpty(m.Artist) ? m.Title : $"{m.Title}  ·  {m.Artist}";
            Eq.Visibility = m.Playing ? Visibility.Visible : Visibility.Collapsed;
            CompactRight.Visibility = Visibility.Collapsed;
            MusicSomething.Visibility = Visibility.Visible;
            MusicNothing.Visibility = Visibility.Collapsed;
            SongTitle.Text = m.Title;
            SongArtist.Text = m.Artist;
            ArtBrush.ImageSource = m.Art;
            PlayGlyph.Text = m.Playing ? "" : "";
            var c = m.Tint;
            TintStop.Color = Color.FromArgb(170, c.R, c.G, c.B);
            if (_lastTab == "music" || _mode != Mode.Open) Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(_lastTab == "music" ? 1 : 0, TimeSpan.FromMilliseconds(300)));
        }
        if (had != (m != null) && _mode == Mode.Closed) SetShapeSize(CompactSize(), true);
        UpdateProgress();
    }

    void Prev_Click(object s, RoutedEventArgs e) => _mediaWatcher.Previous();
    void Next_Click(object s, RoutedEventArgs e) => _mediaWatcher.Next();
    void Play_Click(object s, RoutedEventArgs e) => _mediaWatcher.Toggle();

    // --- Tabs ---

    public void SelectTab(string tab)
    {
        var rb = tab switch { "today" => TabToday, "controls" => TabControls, _ => TabMusic };
        if (rb.IsChecked == true) Tab_Checked(rb, new RoutedEventArgs()); else rb.IsChecked = true;
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageMusic == null) return;   // still loading
        string tab = sender == TabToday ? "today" : sender == TabControls ? "controls" : "music";
        _lastTab = tab;
        PageMusic.Visibility = tab == "music" ? Visibility.Visible : Visibility.Collapsed;
        PageToday.Visibility = tab == "today" ? Visibility.Visible : Visibility.Collapsed;
        PageControls.Visibility = tab == "controls" ? Visibility.Visible : Visibility.Collapsed;
        Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(tab == "music" && _media != null ? 1 : 0, TimeSpan.FromMilliseconds(250)));
        if (tab == "today") RenderToday();
    }

    // Scrolling over the open island moves between tabs.
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_mode != Mode.Open) return;
        string[] order = { "music", "today", "controls" };
        int i = Array.IndexOf(order, _lastTab);
        i = Math.Clamp(i + (e.Delta < 0 ? 1 : -1), 0, order.Length - 1);
        SelectTab(order[i]);
    }

    void OpenPcc_Click(object s, RoutedEventArgs e) => OpenPccRequested?.Invoke();

    // --- Controls ---

    void OnVolume(float v, bool muted, bool ours)
    {
        SyncSlider(v, muted);
        if (!ours) ShowVolumeHud(v, muted);
    }

    void SyncSlider(float v, bool muted)
    {
        _sliderSync = true;
        VolSlider.Value = Math.Round(v * 100);
        _sliderSync = false;
        VolText.Text = muted ? "Muted" : ((int)Math.Round(v * 100)).ToString();
        MuteGlyph.Text = VolumeGlyph(v, muted);
    }

    void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_sliderSync || _volume == null) return;
        _volume.SetVolume((float)(e.NewValue / 100));
        if (_volume.Muted) _volume.SetMuted(false);
        SyncSlider(_volume.Volume, false);
    }

    void Mute_Click(object s, RoutedEventArgs e)
    {
        if (_volume == null) return;
        _volume.SetMuted(!_volume.Muted);
        SyncSlider(_volume.Volume, _volume.Muted);
    }

    void Shape_Checked(object s, RoutedEventArgs e)
    {
        if (Shape == null || !IsLoaded) return;
        SetNotch(s == ShapeNotch);
    }

    public void SetNotch(bool notch)
    {
        if (Shape.Notch == notch) return;
        Shape.Notch = notch;
        (notch ? ShapeNotch : ShapePill).IsChecked = true;
        Shape.InvalidateVisual();
        UpdateHost();
        SetShapeSize(_mode == Mode.Open ? OpenSize() : _mode == Mode.Hud ? HudSize() : CompactSize(), true);
        ShapeChanged?.Invoke(notch);
    }

    public void SetPosition(string pos) { _position = pos; Place(); }

    // --- Today, from PCC's dashboard (its island snapshot) ---

    public void SetToday(JsonElement snapshot)
    {
        _today = snapshot.Clone();
        if (snapshot.TryGetProperty("accent", out var a) && a.ValueKind == JsonValueKind.String)
        {
            try { Resources["Accent"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(a.GetString()!)); } catch { }
        }
        if (_lastTab == "today") RenderToday();
    }

    void RenderToday()
    {
        var now = DateTime.Now;
        TodayDate.Text = now.ToString("dddd, d MMMM");
        TodayRows.Children.Clear();
        if (_today is not JsonElement s)
        {
            TodaySub.Text = "Open PCC once and this fills in with your classes, timer and mail.";
            return;
        }
        int rows = 0;
        long nowMs = DateTimeOffset.Now.ToUnixTimeMilliseconds();

        if (s.TryGetProperty("timer", out var t) && t.TryGetProperty("running", out var run) && run.ValueKind == JsonValueKind.True
            && t.TryGetProperty("endsAt", out var ends) && ends.ValueKind == JsonValueKind.Number)
        {
            int mins = (int)Math.Ceiling((ends.GetDouble() - nowMs) / 60000);
            AddRow("", "Focus timer", $"{Math.Max(0, mins)} min left"); rows++;
        }
        if (s.TryGetProperty("classes", out var cls) && cls.ValueKind == JsonValueKind.Array)
        {
            var next = cls.EnumerateArray().Where(c => c.GetProperty("end").GetDouble() > nowMs).Take(2);
            foreach (var c in next)
            {
                var start = DateTimeOffset.FromUnixTimeMilliseconds((long)c.GetProperty("start").GetDouble()).ToLocalTime();
                bool on = c.GetProperty("start").GetDouble() <= nowMs;
                string room = c.TryGetProperty("room", out var r) ? r.GetString() ?? "" : "";
                AddRow("", c.GetProperty("subject").GetString() ?? "Class", (on ? "On now" : start.ToString("h:mm tt")) + (room != "" ? $" · {room}" : ""));
                rows++;
            }
        }
        if (s.TryGetProperty("mail", out var mail) && mail.TryGetProperty("count", out var mc) && mc.GetInt32() > 0)
        {
            string latest = mail.TryGetProperty("latest", out var l) && l.ValueKind == JsonValueKind.Object ? l.GetProperty("subject").GetString() ?? "" : "";
            AddRow("", $"{mc.GetInt32()} important email{(mc.GetInt32() == 1 ? "" : "s")}", latest); rows++;
        }
        if (s.TryGetProperty("countdowns", out var cds) && cds.ValueKind == JsonValueKind.Array)
            foreach (var c in cds.EnumerateArray().Take(2)) { AddRow("", c.GetProperty("title").GetString() ?? "", c.GetProperty("text").GetString() ?? ""); rows++; }

        TodaySub.Text = rows == 0 ? "A clear day. Rare. Enjoy it." : "";
    }

    void AddRow(string glyph, string main, string sub)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        g.Children.Add(icon);
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = main, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
        if (sub != "") sp.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(sp, 1);
        g.Children.Add(sp);
        TodayRows.Children.Add(g);
    }
}
