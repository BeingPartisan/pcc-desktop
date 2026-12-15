// The native island: rests as a small pill (or notch) at the top of the screen, opens into a
// tabbed card (Today, Music, Messages, Mail, Controls) when the pointer rests on it, shows a
// volume pop-up when the volume changes, and gets out of the way by the rules chosen in Settings.
// What it says comes from Pcc.Core.Island.IslandModel (the same as Electron PCC's island);
// this file draws it. While resting it never takes a click: clicks go straight through.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core.Island;

namespace Pcc.App.Island;

public partial class IslandWindow : Window
{
    enum Mode { Closed, Hud, Open }

    static readonly string[] TabOrder = { "music", "web", "notifications", "messages", "mail", "agents", "shelf", "clipboard", "today", "controls", "launcher", "phone", "call" };
    Dictionary<string, RadioButton> _tabButtons = new();
    /// <summary>Which tabs show (Settings, and whether a feature is there to draw it).</summary>
    public Func<string, bool>? TabShown { get; set; }
    string[] ShownTabs => TabOrder.Where(t => TabShown?.Invoke(t) ?? t is "music" or "messages" or "mail" or "today" or "controls").ToArray();

    /// <summary>Shows only the tabs that are on; moves off a tab that was just switched off.</summary>
    public void ApplyTabs()
    {
        var shown = ShownTabs;
        foreach (var (id, rb) in _tabButtons) rb.Visibility = shown.Contains(id) ? Visibility.Visible : Visibility.Collapsed;
        // Keep the same space on both sides of the row, clear of the corner buttons: narrower tabs when there are many.
        double room = 400 - 28 - 2 * (26 + 10) - (13 + 24);
        double tw = Math.Clamp(Math.Floor(room / Math.Max(1, shown.Length)), 18, 22);
        foreach (var rb in _tabButtons.Values) rb.Width = tw;
        if (_lastTab != "" && !shown.Contains(_lastTab) && shown.Length > 0) SelectTab(shown.Contains("today") ? "today" : shown[0]);
    }

    Mode _mode = Mode.Closed;
    IntPtr _hwnd;
    readonly DispatcherTimer _tick;
    readonly MediaWatcher _mediaWatcher;
    readonly VolumeWatcher? _volume;
    MediaInfo? _media;
    DateTime _hoverSince = DateTime.MaxValue, _awaySince = DateTime.MaxValue, _hudUntil, _lastSlow, _lastFrame = DateTime.Now;
    bool _sliderSync, _pinned, _composing, _mini, _hiddenByRule;
    string _position, _lastTab;
    string _composeMode = "note", _sentNote = "";
    DispatcherTimer? _sentTimer;
    JsonElement _state;
    bool _hasState;
    IslandUpdate? _update;
    IslandNudge? _nudge;
    IslandView _view = new();
    Color[] _albumColors = { Color.FromRgb(138, 180, 255), Color.FromRgb(255, 143, 199), Color.FromRgb(134, 198, 255) };
    readonly double[] _eq = new double[4];
    IslandOptions _opt = new();
    string? _screenKey;                 // which screen (Monitors key); null = the main one
    IslandBackdrop? _backdrop;
    List<LyricLine>? _lyrics;
    string _lyricsFor = "", _lyric = "";
    double _rootTarget = 1;
    string _miniKind = "handle";        // handle | slim

    /// <summary>A button was pressed: the same action objects as Electron's island sends.</summary>
    public event Action<object>? ActionRequested;
    public event Action? OpenPccRequested;
    public event Action<bool>? ShapeChanged;
    public event Action<string>? TabChanged;
    /// <summary>System sound levels (n bands 0..1), or null when nothing is listening.</summary>
    public Func<int, float[]?>? Bands { get; set; }
    /// <summary>Asks for the system sound to be listened to (true) or not (false).</summary>
    public event Action<bool>? ListenWanted;
    public bool IsNotch => Shape.Notch;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    /// <summary>Files were dropped on the island.</summary>
    public event Action<string[]>? FilesDropped;
    /// <summary>The tab that's open (where a drop lands).</summary>
    public string CurrentTab => _lastTab;
    public void SetNoteBadge(bool on) => NoteBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The Shelf or Clipboard changed: draw the open page again.</summary>
    public void RefreshPage() { _pageKey = ""; if (_mode == Mode.Open) RenderPage(); }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (_mode == Mode.Open && _lastTab is "launcher" or "shelf") return;   // already where the drop is going
        // Apps and shortcuts go to the Launcher (to pin), anything else to the Shelf.
        bool apps = e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 && f.All(IsApp);
        string to = apps && TabShown?.Invoke("launcher") == true ? "launcher" : "shelf";
        if (TabShown?.Invoke(to) != true) return;
        if (_mode != Mode.Open) OpenIsland();
        if (_lastTab != to) SelectTab(to);
    }

    static bool IsApp(string p) => System.IO.Path.GetExtension(p).ToLowerInvariant() is ".exe" or ".lnk" or ".url" or ".appref-ms";

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        // Hovering a file over the Shelf or Launcher tab switches to it, so you choose where it lands.
        foreach (var id in new[] { "shelf", "launcher" })
        {
            if (!_tabButtons.TryGetValue(id, out var rb) || rb.Visibility != Visibility.Visible || _lastTab == id) continue;
            var pt = e.GetPosition(rb);
            if (pt.X >= 0 && pt.Y >= 0 && pt.X <= rb.ActualWidth && pt.Y <= rb.ActualHeight) SelectTab(id);
        }
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) FilesDropped?.Invoke(files);
        e.Handled = true;
    }

    public IslandWindow(MediaWatcher media, VolumeWatcher? volume, bool notch, string position, string lastTab = "", string? screenKey = null)
    {
        InitializeComponent();
        PetLayer.Wanted = () => _mode == Mode.Closed && PetRest;
        _tabButtons = new()
        {
            ["music"] = TabMusic, ["web"] = TabWeb, ["notifications"] = TabNotifications, ["messages"] = TabMessages, ["mail"] = TabMail,
            ["agents"] = TabAgents, ["shelf"] = TabShelf, ["clipboard"] = TabClipboard, ["today"] = TabToday, ["controls"] = TabControls,
            ["launcher"] = TabLauncher, ["phone"] = TabPhone, ["call"] = TabCall,
        };
        SystemStats.Now();   // first CPU reading, so the stats tile has a real number when it opens
        _screenKey = screenKey;
        _rawMedia = media.Current;
        _mediaWatcher = media;
        _volume = volume;
        _position = position;
        _lastTab = TabOrder.Contains(lastTab) ? lastTab : "";
        Shape.Notch = notch;
        Shape.Align = position;
        SetupControls();
        AllowDrop = true;
        Shape.ShapeMoved += UpdateHost;
        Shape.SizeChanged += (_, _) => UpdateHost();

        media.Changed += m => Dispatcher.BeginInvoke(new Action(() => { _rawMedia = m; OnMedia(Filter(m)); }));
        if (volume != null)
        {
            volume.Changed += (v, m, ours) => Dispatcher.BeginInvoke(new Action(() => OnVolume(v, m, ours)));
            SyncSlider(volume.Volume, volume.Muted);
        }
        Deactivated += (_, _) => StopComposing();

        _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _tick.Tick += (_, _) => Tick();
        Loaded += (_, _) => { Place(); OnMedia(Filter(_rawMedia)); Refresh(); SetShapeSize(CompactSize(), false); ShowCompact(); _tick.Start(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplays;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(Place), DispatcherPriority.Background);
        IsVisibleChanged += (_, _) => StepBackdrop();
        Closed += (_, _) => { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplays; _backdrop?.Dispose(); _backdrop = null; };
    }

    void OnDisplays(object? s, EventArgs e) => Dispatcher.BeginInvoke(new Action(Place));
    MediaInfo? _rawMedia;

    // Music from apps chosen to be left out doesn't show (a browser's video, say).
    MediaInfo? Filter(MediaInfo? m) =>
        m == null || _opt.IgnoreApps.Any(a => a != "" && m.App.Contains(a, StringComparison.OrdinalIgnoreCase)) ? null : m;

    /// <summary>The island's look and place from Settings.</summary>
    public void SetOptions(IslandOptions o)
    {
        var old = _opt;
        _opt = o;
        Shape.Side = o.Edge != "top";
        if (Shape.Side && Shape.Notch) Shape.Notch = false;
        if (old.Edge != o.Edge) Place();
        if (!o.Blur) { _backdrop?.Dispose(); _backdrop = null; }
        ApplyFill();
        PetLayer.Kind = o.Pet;
        if (old.Lyrics != o.Lyrics) { _lyricsFor = ""; _lyrics = null; _lyric = ""; }
        if (!old.IgnoreApps.SequenceEqual(o.IgnoreApps)) OnMedia(Filter(_rawMedia));
        Progress.Look = o.Progress;
        if (_mode == Mode.Closed) SetShapeSize(CompactSize(), true);
        Refresh();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0);
        // Drawn by the graphics card, like NotchPixel's island: an ordinary window whose see-through parts
        // DWM shows through (WPF's AllowsTransparency draws everything on the processor instead, every frame).
        // Clicks outside the island's shape pass through because the window's region is just the shape.
        if (HwndSource.FromHwnd(_hwnd) is { } src) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var all = new Margins { L = -1, R = -1, T = -1, B = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref all);
        int square = 1, noBorder = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(_hwnd, 33, ref square, 4);     // no rounded window corners
        DwmSetWindowAttribute(_hwnd, 34, ref noBorder, 4);   // no window border colour
        _wheel = new IslandWheel(_hwnd);
        Closed += (_, _) => _wheel?.Dispose();
    }

    IslandWheel? _wheel;
    struct Margins { public int L, R, T, B; }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);

    // ===== Every frame (vsync): springs and smooth scrolling =====

    readonly Spring _sw = new(0.45, 1.0, 200), _sh = new(0.45, 1.0, 34), _sr = new(0.45, 1.0, 17);
    readonly Spring _ow = new(0.42, 0.8, 200), _oh = new(0.42, 0.8, 34), _or = new(0.42, 0.8, 17);   // opening: a hint of overshoot
    bool _opening;
    TimeSpan _lastRender;
    double _scrollTarget = -1, _stripTarget = -1;
    ScrollViewer? _strip;

    // Only listening for frames while something moves: listening makes WPF draw every frame, even idle.
    bool _framing;
    void Frames()
    {
        if (_framing) return;
        _framing = true; _lastRender = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        if (!_shapeAnimating && _scrollTarget < 0 && _stripTarget < 0) { CompositionTarget.Rendering -= OnFrame; _framing = false; return; }
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastRender) return;
        double dt = _lastRender == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.1, (now - _lastRender).TotalSeconds);
        _lastRender = now;

        if (_shapeAnimating)
        {
            var (w, h, r) = _opening ? (_ow, _oh, _or) : (_sw, _sh, _sr);
            bool moving = w.Step(dt) | h.Step(dt) | r.Step(dt);
            Shape.ShapeWidth = w.Value; Shape.ShapeHeight = h.Value; Shape.Radius = Math.Max(0, r.Value);
            if (!moving) { _shapeAnimating = false; _opening = false; UpdateRegion(); }
        }
        // Scrolling glides after its target, like NotchPixel: v += (target - v)(1 - e^(-14 dt)).
        double k = 1 - Math.Exp(-14 * dt);
        if (_scrollTarget >= 0)
        {
            double cur = PageScroll.VerticalOffset, next = cur + (_scrollTarget - cur) * k;
            if (Math.Abs(_scrollTarget - next) < 0.5) { next = _scrollTarget; _scrollTarget = -1; }
            PageScroll.ScrollToVerticalOffset(next);
        }
        if (_stripTarget >= 0 && _strip != null)
        {
            double cur = _strip.HorizontalOffset, next = cur + (_stripTarget - cur) * k;
            if (Math.Abs(_stripTarget - next) < 0.5) { next = _stripTarget; _stripTarget = -1; }
            _strip.ScrollToHorizontalOffset(next);
        }
    }

    /// <summary>A horizontal strip (the Shelf's files) scrolls smoothly too.</summary>
    internal void SmoothStrip(ScrollViewer sv, double delta)
    {
        if (_strip != sv) { _strip = sv; _stripTarget = -1; }
        double from = _stripTarget >= 0 ? _stripTarget : sv.HorizontalOffset;
        _stripTarget = Math.Clamp(from - delta / 120 * 76, 0, sv.ScrollableWidth);
        Frames();
    }

    // The window's clickable area: the island's shape (and where it's heading), a little bigger for its
    // edge, shadow and glow. While confetti flies, the whole window.
    System.Windows.Int32Rect _region;
    Rect _animFrom;   // where the shape was when this animation started: the region covers it and the target
    void UpdateRegion()
    {
        if (_hwnd == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect a = _shapeAnimating ? _animFrom : Shape.Body, b = a;
        if (_shapeAnimating) { var t = _opening ? (_ow.Target, _oh.Target) : (_sw.Target, _sh.Target); b = new Rect(a.X + (a.Width - t.Item1) / 2, a.Y, t.Item1, t.Item2); }
        var u = Rect.Union(a, b);
        // Open or moving: room for the edge, shadow and glow. Closed: hug it, so a slim strip over a maximised
        // window doesn't catch clicks meant for that window's top (browser tabs, say).
        double pad = _glowMode != null ? 22 : _mode == Mode.Open || _shapeAnimating ? 12 : 3;
        u.Inflate(pad + (Shape.Notch ? Shape.Ear : 0), pad);
        if (_bits.Count > 0) u = new Rect(0, 0, ActualWidth, ActualHeight);
        u.Intersect(new Rect(0, 0, ActualWidth, ActualHeight));
        if (u.IsEmpty) return;
        var px = new System.Windows.Int32Rect((int)Math.Floor(u.X * dpi.DpiScaleX), (int)Math.Floor(u.Y * dpi.DpiScaleY),
            (int)Math.Ceiling(u.Width * dpi.DpiScaleX), (int)Math.Ceiling(u.Height * dpi.DpiScaleY));
        try
        {
            var tl = PointToScreen(new Point(u.X, u.Y)); var br = PointToScreen(new Point(u.Right, u.Bottom));
            _wheel?.SetArea((int)tl.X, (int)tl.Y, (int)Math.Ceiling(br.X), (int)Math.Ceiling(br.Y));
        }
        catch (InvalidOperationException) { }
        if (px == _region) return;
        _region = px;
        int rr = (int)Math.Round((Shape.Radius + pad) * 2 * dpi.DpiScaleX);
        SetWindowRgn(_hwnd, Shape.Notch ? CreateRectRgn(px.X, px.Y, px.X + px.Width, px.Y + px.Height)
            : CreateRoundRectRgn(px.X, px.Y, px.X + px.Width + 1, px.Y + px.Height + 1, rr, rr), true);
    }

    // ===== What to show =====

    public void SetState(JsonElement state) { _state = state.Clone(); _hasState = true; ApplyAccent(); Refresh(); }
    public void SetUpdate(IslandUpdate? update) { _update = update; Refresh(); }
    public void SetNudge(IslandNudge? nudge) { _nudge = nudge; Refresh(); }

    /// <summary>Apps using the mic / camera right now: a dot on the pill (green for the camera, orange for the mic, like phones).</summary>
    public void SetInUse(System.Collections.Generic.IReadOnlyList<string> mic, System.Collections.Generic.IReadOnlyList<string> cam)
    {
        bool any = mic.Count + cam.Count > 0;
        var color = cam.Count > 0 ? Color.FromRgb(48, 209, 88) : Color.FromRgb(255, 159, 10);
        UseDot.Fill = InUseDot.Fill = new SolidColorBrush(color);
        UseDot.Visibility = InUse.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        var parts = new System.Collections.Generic.List<string>();
        if (cam.Count > 0) parts.Add("Camera: " + string.Join(", ", cam));
        if (mic.Count > 0) parts.Add("Mic: " + string.Join(", ", mic));
        InUseText.Text = string.Join(" · ", parts);
        InUse.ToolTip = InUseText.Text;
        if (_mode == Mode.Closed) SetShapeSize(CompactSize(), true);
    }

    /// <summary>Shown as a small handle (over PCC itself, or over a maximised window when the rule says shrink).</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);

    /// <summary>Windows sometimes pushes the island under other windows (a picture or app going maximised or
    /// full screen). If any ordinary window is above it now, put it back on top.</summary>
    public bool KeepOnTop()
    {
        if (_hwnd == IntPtr.Zero || _hiddenByRule || !IsVisible) return false;
        bool buried = false;
        for (IntPtr h = GetWindow(_hwnd, 3 /* the one above */); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (IsWindowVisible(h) && (GetWindowLong(h, -20) & 0x8 /* topmost */) == 0) { buried = true; break; }
        if (!buried) return false;
        Monitors.SetWindowPos(_hwnd, new IntPtr(-1) /* topmost */, 0, 0, 0, 0, Monitors.SWP_NOMOVE | Monitors.SWP_NOSIZE | Monitors.SWP_NOACTIVATE);
        return true;
    }

    /// <summary>Test command "island measure": opens, switches tabs and closes, timing every frame WPF draws
    /// and the processor time PCC used, so changes to how the island is drawn can be compared.</summary>
    public async System.Threading.Tasks.Task<string> Measure()
    {
        var gaps = new System.Collections.Generic.List<double>();
        TimeSpan last = TimeSpan.Zero;
        EventHandler onFrame = (_, e) =>
        {
            var t = ((RenderingEventArgs)e).RenderingTime;
            if (t == last) return;
            if (last != TimeSpan.Zero) gaps.Add((t - last).TotalMilliseconds);
            last = t;
        };
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        var cpu0 = proc.TotalProcessorTime; var wall = System.Diagnostics.Stopwatch.StartNew();
        CompositionTarget.Rendering += onFrame;
        try
        {
            var shown = ShownTabs;
            for (int round = 0; round < 3; round++)
            {
                OpenIsland(pin: true); await System.Threading.Tasks.Task.Delay(700);
                foreach (var t in shown.Take(4)) { SelectTab(t); await System.Threading.Tasks.Task.Delay(450); }
                CloseIsland(); await System.Threading.Tasks.Task.Delay(700);
            }
        }
        finally { CompositionTarget.Rendering -= onFrame; }
        proc.Refresh();
        double cpu = (proc.TotalProcessorTime - cpu0).TotalMilliseconds, secs = wall.Elapsed.TotalSeconds;
        gaps.Sort();
        string pct(double q) => gaps.Count == 0 ? "-" : gaps[Math.Min(gaps.Count - 1, (int)(gaps.Count * q))].ToString("0.0");
        return $"{gaps.Count} frames in {secs:0.0}s, gap p50 {pct(0.5)} p95 {pct(0.95)} max {pct(1)} ms, over 25 ms: {gaps.Count(g => g > 25)}, CPU {cpu / secs / 10 / Environment.ProcessorCount:0.0}% of the PC ({cpu:0} ms)";
    }

    /// <summary>Everything that decides whether it can be seen (test command "island state").</summary>
    public string DebugState()
    {
        var b = Shape.Body;
        return $"{_wheel?.Describe()} tab={_lastTab} scroll={PageScroll.VerticalOffset:0}/{PageScroll.ScrollableHeight:0} visible={IsVisible} vis={Visibility} win={Left:0},{Top:0} {ActualWidth:0}x{ActualHeight:0} mode={_mode} mini={_mini}/{_miniKind} hiddenByRule={_hiddenByRule} desktop={_desktop} " +
               $"root={Root.Opacity:0.00}/{_rootTarget:0.00} shape={Shape.Opacity:0.00} body={b.X:0},{b.Y:0} {b.Width:0}x{b.Height:0} compact={Compact.Opacity:0.00} look={Look.Opacity:0.00} " +
               $"quiet={Quiet} pet={PetRest} host={Host.Width:0}x{Host.Height:0} rootVis={Root.Visibility} winOpacity={Opacity:0.00}";
    }

    public void SetMini(bool mini, string kind = "handle")
    {
        if (_mini == mini && _miniKind == kind) return;
        _mini = mini;
        _miniKind = kind;
        // The slim strip sits right at the top edge.
        Shape.TopGap = mini && kind == "slim" ? 2 : 6;
        UpdateHost();
        if (_mode == Mode.Closed) { SetShapeSize(CompactSize(), true); _wasQuiet = Quiet; Fade(Compact, Quiet ? 0 : 1, 160); Compact.IsHitTestVisible = false; }
        Refresh();
    }

    /// <summary>Hidden by a rule (a full-screen app, a maximised window): fades away, comes back.</summary>
    public void SetHiddenByRule(bool hidden)
    {
        if (_hiddenByRule == hidden) return;
        _hiddenByRule = hidden;
        // (the tick fades it; never while it's open or being typed in)
    }

    /// <summary>"classic" = NotchPixel's black and white (the default); "theme" = PCC's colour theme.</summary>
    string IslandStyle => _hasState && _state.TryGetProperty("islandStyle", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() == "theme" ? "theme" : "classic";

    void ApplyAccent()
    {
        if (!_hasState) return;
        if (IslandStyle == "classic")
        {
            Resources["Accent"] = new SolidColorBrush(Colors.White);
            Resources["AccentInk"] = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C));
            Resources["Dim"] = new SolidColorBrush(Color.FromArgb(0x99, 0xEF, 0xED, 0xE8));
            Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0xED, 0xE8));
            Glow.Color = Color.FromRgb(0xF5, 0xF5, 0xF7);
            _themeFill = Color.FromRgb(0x0B, 0x0B, 0x0C);
            ApplyFill();
            return;
        }
        Color? Parse(string name) { try { return _state.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.String ? (Color)ColorConverter.ConvertFromString(a.GetString()!) : null; } catch { return null; } }
        if (Parse("accent") is Color ac) { Resources["Accent"] = new SolidColorBrush(ac); Glow.Color = ac; }
        if (Parse("accentInk") is Color ink) Resources["AccentInk"] = new SolidColorBrush(ink);
        // PCC's colour theme reaches the island: its body, text and dim text (always the dark version).
        if (_state.TryGetProperty("islandTheme", out var th) && th.ValueKind == JsonValueKind.Object)
        {
            Color? T(string n) { try { return th.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? (Color)ColorConverter.ConvertFromString(v.GetString()!) : null; } catch { return null; } }
            _themeFill = T("fill") ?? _themeFill;
            if (T("ink") is Color ti) Foreground = new SolidColorBrush(ti);
            if (T("dim") is Color td) Resources["Dim"] = new SolidColorBrush(td);
        }
        ApplyFill();
    }

    Color _themeFill = Color.FromRgb(0x0B, 0x0B, 0x0B);
    Color? _fillTint;   // the album's colour, mixed in while the pill shows the track
    void ApplyFill()
    {
        var c = _themeFill;
        if (_fillTint is Color t) c = Color.FromRgb((byte)(c.R + (t.R - c.R) * 0.22), (byte)(c.G + (t.G - c.G) * 0.22), (byte)(c.B + (t.B - c.B) * 0.22));
        // With the blur behind it, the body is see-through so the blur shows.
        Shape.Fill = new SolidColorBrush(Color.FromArgb(_opt.Blur ? (IslandStyle == "classic" ? (byte)0xEB : (byte)0xC4) : (byte)0xFF, c.R, c.G, c.B));
        Shape.InvalidateVisual();
    }

    IslandMedia MediaNow() => _media == null ? IslandMedia.None : new IslandMedia(_media.Playing ? "playing" : "paused", _media.Title, _media.Artist);

    /// <summary>Works out what to say and updates the pill (and the open page). Every 0.5 s and on every change.</summary>
    void Refresh()
    {
        var state = _hasState ? _state : default;
        bool showMedia = !_hasState || !_state.TryGetProperty("media", out var mm) || mm.ValueKind != JsonValueKind.False;
        var media = showMedia ? MediaNow() : IslandMedia.None;
        _view = IslandModel.Build(state, media, _update, _nudge, DateTime.Now, _composeMode, _sentNote);
        if (_view.Wish && _wishTold != DateTime.Now.ToString("yyyyMMddHH")) { _wishTold = DateTime.Now.ToString("yyyyMMddHH"); Act(new { type = "egg", id = "wish" }); }

        var line = _view.Pill;
        CompactText.Text = line.ShowsTrack && _lyric != "" ? _lyric : line.Text;
        CompactRight.Text = line.Side;
        if (DesktopRest) { CompactText.Text = ""; }   // just the dot and the clock
        bool track = line.ShowsTrack && _media?.Art != null;
        CompactArt.Visibility = track ? Visibility.Visible : Visibility.Collapsed;
        CompactArtBrush.ImageSource = track ? _media!.Art : null;
        Dot.Visibility = track ? Visibility.Collapsed : Visibility.Visible;
        Color? tint = line.ShowsTrack && _mode == Mode.Closed ? _albumColors[0] : null;
        if (tint != _fillTint) { _fillTint = tint; ApplyFill(); }
        bool lookOn = LookActive();
        Eq.Visibility = _view.MusicBars && !lookOn && line.ShowsTrack && media.Playing ? Visibility.Visible : Visibility.Collapsed;
        ListenWanted?.Invoke(media.Playing && (_view.MusicBars || _view.MusicLook != "off"));

        // Badges on the tabs
        int unread = _hasState && _state.TryGetProperty("unreadCount", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : 0;
        MsgBadge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        TabMessages.ToolTip = unread > 0 ? $"Messages ({unread})" : "Messages";
        MailBadge.Visibility = _view.MailCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        TabMail.ToolTip = _view.MailCount > 0 ? $"Mail ({_view.MailCount})" : "Mail";

        // The break nudge: a slow glow around the island (party/dance glows take over while they run).
        if (_celebrateUntil < DateTime.Now)
        {
            if (_nudge != null && _glowMode != "nudge")
            {
                _glowMode = "nudge"; UpdateRegion();
                Glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.1, 0.95, TimeSpan.FromSeconds(1.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            }
            else if (_nudge == null && _glowMode == "nudge") { _glowMode = null; UpdateRegion(); Glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300))); }
        }

        RefreshControls();
        if (_mode == Mode.Closed && Quiet != _wasQuiet) { _wasQuiet = Quiet; Fade(Compact, Quiet ? 0 : 1, 160, Quiet ? 0 : 140); Compact.IsHitTestVisible = false; }
        if (_mode == Mode.Closed && !_shapeAnimating) SetShapeSize(CompactSize(), true);
        if (_mode == Mode.Open) RenderPage();
    }
    string _wishTold = "";
    string? _glowMode;
    bool _shapeAnimating;

    bool LookActive() => _view.MusicLook != "off" && _media?.Playing == true && MediaNow().Has;

    // ===== Where and how big =====

    /// <summary>Puts the window on its screen: top (left, centre or right) or the middle of a side edge.</summary>
    void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var all = Monitors.All();
        var m = all.FirstOrDefault(x => x.Key == _screenKey) ?? all.FirstOrDefault();
        if (m == null) return;
        double k = m.Scale;
        var work = m.Work;
        Shape.Align = _opt.Edge switch { "left" => "left", "right" => "right", _ => _position };
        Shape.SideGap = _opt.Edge == "top" ? 18 : 6;
        int w = (int)Math.Round(Width * k), h = (int)Math.Round(Height * k);
        int x, y;
        if (_opt.Edge == "left") { x = work.Left; y = work.Top + (work.Bottom - work.Top - h) / 2; }
        else if (_opt.Edge == "right") { x = work.Right - w; y = work.Top + (work.Bottom - work.Top - h) / 2; }
        else
        {
            x = _position == "left" ? work.Left + (int)Math.Round((6 - Shape.SideGap) * k)
              : _position == "right" ? work.Right - w - (int)Math.Round((6 - Shape.SideGap) * k)
              : work.Left + (work.Right - work.Left - w) / 2;
            y = work.Top;   // the pill sits TopGap (6) below the top, like NotchPixel
        }
        Monitors.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h, Monitors.SWP_NOZORDER | Monitors.SWP_NOACTIVATE);
        UpdateHost();
    }

    public string? ScreenKey => _screenKey;

    double _compactW = 200;
    (double w, double h, double r) CompactSize()
    {
        bool fresh = _view.Pill.Pulse && _view.Pill.Side.StartsWith('+');
        if (Shape.Side) return (10, 72, 5);   // on a side edge it rests as a small tab
        // Nothing happening: NotchPixel's thin bar against the top edge.
        if (PetRest) { Shape.TopGap = 6; return Shape.Notch ? (138, 32, 14) : (128, 32, 16); }   // room for the pet to walk
        if (Strip && !_mini) { Shape.TopGap = 0; return (96, 5, 2.5); }
        if (DesktopRest && !_mini) { Shape.TopGap = 6; return Shape.Notch ? (138, 32, 14) : (128, 32, 16); }
        Shape.TopGap = _mini && _miniKind == "slim" ? 2 : 6;
        if (_mini && !fresh)
        {
            if (_miniKind == "slim") return (220, 4, 2);
            if (LookActive()) return (96, 18, 9);
            Shape.TopGap = 0;          // NotchPixel's thin bar, flush with the top
            return (96, 5, 2.5);
        }
        // As wide as the line needs, 150 to 300 px (like Electron's pill).
        var ft = new FormattedText(CompactText.Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(CompactText.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), CompactText.FontSize, Brushes.White, 1);
        var side = new FormattedText(CompactRight.Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(CompactRight.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), CompactRight.FontSize, Brushes.White, 1);
        double w = 28 + 16 + ft.WidthIncludingTrailingWhitespace + (CompactRight.Text != "" ? side.Width + 10 : 0) + (Eq.Visibility == Visibility.Visible ? 28 : 0) + (UseDot.Visibility == Visibility.Visible ? 14 : 0);
        _compactW = Math.Clamp(Math.Ceiling(w), 150, 300);
        // NotchPixel: 36 tall with fully round ends (the notch hangs flush, 32 tall).
        return Shape.Notch ? (_compactW + 10, 32, 14) : (_compactW, 36, 18);
    }
    (double w, double h, double r) HudSize(double w = 236) => Shape.Notch ? (w + 10, 36, 16) : (w, 36, 18);
    /// <summary>Resting as the thin bar: the "nothing's up" look is on and nothing's up.</summary>
    bool Strip => _opt.Rest == "strip" && _view.Idle && !Shape.Side && _nudge == null && !_desktop && !PetRest;
    /// <summary>Nothing's up and a pet is chosen: the resting pill is the pet's.</summary>
    bool PetRest => _opt.Pet != "off" && _view.Idle && !Shape.Side && _nudge == null && !_mini;
    /// <summary>Nothing's up and the desktop is showing: NotchPixel's small resting pill (or notch) with the clock.</summary>
    bool DesktopRest => _opt.Rest == "strip" && _view.Idle && !Shape.Side && _nudge == null && _desktop && !PetRest;
    bool _desktop;

    /// <summary>The desktop is in front (no app window): the thin bar becomes the resting pill or notch.</summary>
    public void SetDesktop(bool desktop) { if (_desktop == desktop) return; _desktop = desktop; Refresh(); }
    /// <summary>The resting line is hidden (handle, strip or side tab).</summary>
    bool Quiet => _mini || Shape.Side || Strip || PetRest;
    bool _wasQuiet;

    (double w, double h, double r) OpenSize()
    {
        Shape.TopGap = 6;
        double h = _lastTab switch
        {
            "music" => 166,
            "controls" => 222,
            "shelf" => 166,
            "clipboard" => 204,
            "today" => 330,
            "web" or "notifications" => 232,
            "agents" => 220,
            "launcher" => 180,
            "phone" => 216,
            "call" => 176,
            _ => ComposeBar.Visibility == Visibility.Visible ? 262 : 214,
        };
        if (_lastTab == "messages" && _composing) h = 300;
        if (_chatMode && ComposeBar.Visibility == Visibility.Visible)
        {
            // Chat mode: just the tab bar and the chat, with room around it.
            ComposeBar.Measure(new Size(372, double.PositiveInfinity));
            h = Math.Clamp(34 + 6 + ComposeBar.DesiredSize.Height + 4, 214, 460);
        }
        Expanded.Width = 400; Expanded.Height = h;
        return (400, h, 36);
    }

    (double w, double h, double r) _target;
    void SetShapeSize((double w, double h, double r) s, bool animate, bool opening = false)
    {
        if (animate && s == _target) return;
        _target = s;
        if (!animate)
        {
            _shapeAnimating = false; _opening = false;
            foreach (var (sp, v) in new[] { (_sw, s.w), (_ow, s.w), (_sh, s.h), (_oh, s.h), (_sr, s.r), (_or, s.r) }) sp.Snap(v);
            Shape.ShapeWidth = s.w; Shape.ShapeHeight = s.h; Shape.Radius = s.r;
            UpdateRegion();
            return;
        }
        // Springs carry on from wherever the shape is now (even mid-animation), like NotchPixel's island:
        // opening (0.42 s, 0.8: a hint of overshoot), everything else (0.45 s, 1.0: no bounce).
        bool useOpen = opening || (_opening && _shapeAnimating && _mode == Mode.Open);
        var (w, h, r) = useOpen ? (_ow, _oh, _or) : (_sw, _sh, _sr);
        if (useOpen != _opening || !_shapeAnimating)
        {
            var (fw, fh, fr) = _opening ? (_ow, _oh, _or) : (_sw, _sh, _sr);
            if (!_shapeAnimating) { fw.Snap(Shape.ShapeWidth); fh.Snap(Shape.ShapeHeight); fr.Snap(Shape.Radius); }
            w.Snap(fw.Value); h.Snap(fh.Value); r.Snap(fr.Value);
        }
        w.Target = s.w; h.Target = s.h; r.Target = s.r;
        _opening = useOpen;
        if (!_shapeAnimating) _animFrom = Shape.Body; else _animFrom = Rect.Union(_animFrom, Shape.Body);
        _shapeAnimating = true;
        Frames();
        UpdateRegion();
    }

    // The content area follows the outline as it animates, clipped to it; the music look sits behind the line.
    void UpdateHost()
    {
        UpdateRegion();
        var b = Shape.Body;
        Host.Margin = new Thickness(b.X, b.Y, 0, 0);
        Host.Width = Math.Max(1, b.Width);
        Host.Height = Math.Max(1, b.Height);
        var g = Shape.BodyGeometry().Clone();
        g.Transform = new TranslateTransform(-b.X, -b.Y);
        Host.Clip = g;
        bool handleLook = _mini && _mode == Mode.Closed && LookActive();
        var lb = handleLook ? new Rect(b.X - 8, b.Y - 6, b.Width + 16, b.Height + 12) : new Rect(b.X, b.Y, b.Width, Math.Min(b.Height, 34));
        Look.Margin = new Thickness(lb.X, lb.Y, 0, 0);
        Look.Width = Math.Max(1, lb.Width);
        Look.Height = Math.Max(1, lb.Height);
        Look.Clip = handleLook ? null : new RectangleGeometry(new Rect(0, 0, lb.Width, lb.Height), Math.Min(Shape.Radius, lb.Height / 2), Math.Min(Shape.Radius, lb.Height / 2));
    }

    static void Fade(UIElement el, double to, int ms, int delay = 0)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay) };
        el.BeginAnimation(OpacityProperty, a);
        el.IsHitTestVisible = to > 0.5;
    }

    // ===== Opening and closing =====

    public void OpenIsland(bool pin = false)
    {
        _pinned = pin;
        if (_mode == Mode.Open) return;
        _mode = Mode.Open;
        Native.SetExStyle(_hwnd, 0, Native.WS_EX_TRANSPARENT);
        _wheel?.Enable(true);
        string tab = _lastTab != "" ? _lastTab : (_media != null ? "music" : "today");
        SelectTab(tab);
        SetShapeSize(OpenSize(), true, opening: true);
        Fade(Compact, 0, 60);
        Fade(Hud, 0, 60);
        Fade(Expanded, 1, 120, 50);
        UpdateHost();
    }

    public void CloseIsland()
    {
        _pinned = false;
        if (_mode == Mode.Closed) return;
        StopComposing();
        _mode = Mode.Closed;
        Native.SetExStyle(_hwnd, Native.WS_EX_TRANSPARENT, 0);
        _wheel?.Enable(false);
        SetShapeSize(CompactSize(), true);
        ShowCompact();
    }

    void ShowCompact()
    {
        Fade(Expanded, 0, 120);
        Fade(Hud, 0, 120);
        Fade(Compact, Quiet ? 0 : 1, 200, 110);
        Compact.IsHitTestVisible = false;
        Shape.Opacity = 1;
    }

    public void ShowVolumeHud(float vol, bool muted) =>
        ShowPop(new Pop("volume", VolumeGlyph(vol, muted), "Volume", muted ? 0 : vol, muted ? "Muted" : ((int)Math.Round(vol * 100)).ToString()));

    /// <summary>The Lucide icon for a pop-up ("" = use its own glyph).</summary>
    static string PopIcon(Pop p) => p.Kind switch
    {
        "volume" => p.Side == "Muted" || p.Value <= 0.001 ? "VolumeX" : p.Value < 0.5 ? "Volume1" : "Volume2",
        "brightness" => "Sun",
        "battery" => p.Text == "Charging" ? "BatteryCharging" : "Battery",
        "bluetooth" => "Headphones",
        "caps" => "Type",
        "num" => "Keyboard",
        "copied" => "Copy",
        "shot" => "Image",
        "reminder" => "AlarmClock",
        "notification" => "Bell",
        "agent" => "Terminal",
        "phone" => "Smartphone",
        "mic" => p.Text.Contains("muted", StringComparison.OrdinalIgnoreCase) ? "MicOff" : "Mic",
        _ => "",
    };

    /// <summary>A quick pop-up in the island: volume, brightness, battery, Caps Lock, Copied...</summary>
    public void ShowPop(Pop pop)
    {
        HudGlyph.Text = pop.Glyph;
        HudIcon.Kind = PopIcon(pop);
        HudGlyph.Visibility = HudIcon.Kind == "" ? Visibility.Visible : Visibility.Collapsed;
        bool bar = pop.Value is double;
        HudBar.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        HudLabel.Visibility = bar ? Visibility.Collapsed : Visibility.Visible;
        HudLabel.Text = pop.Text;
        if (bar) HudFill.RenderTransform = new ScaleTransform(Math.Clamp(pop.Value!.Value, 0, 1), 1);
        HudText.Text = pop.Side;
        HudText.Visibility = pop.Side != "" ? Visibility.Visible : Visibility.Collapsed;
        _hudUntil = DateTime.Now.AddMilliseconds(bar ? 1600 : pop.Kind == "reminder" ? 6000 : 1900);
        if (_mode == Mode.Open || _hiddenByRule) return;
        Shape.TopGap = 6;
        var size = HudSize(bar ? 236 : PopWidth(pop));
        if (_mode != Mode.Hud)
        {
            _mode = Mode.Hud;
            SetShapeSize(size, true, opening: true);
            Fade(Compact, 0, 100);
            Fade(Hud, 1, 180, 60);
            Hud.IsHitTestVisible = false;
        }
        else SetShapeSize(size, true);
    }

    double PopWidth(Pop p)
    {
        var ft = new FormattedText(p.Text + "  " + p.Side, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(HudLabel.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12.5, Brushes.White, 1);
        return Math.Clamp(Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + 80, 170, 330);
    }

    static string VolumeGlyph(float v, bool muted) => muted || v <= 0.001 ? "î" : v < 0.34 ? "î¦“" : v < 0.67 ? "î¦”" : "î¦•";

    // ===== Every frame =====

    void Tick()
    {
        var now = DateTime.Now;
        double dt = Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        StepConfetti(dt);
        StepLook(dt);
        StepEq();
        StepDot();
        StepRoot(dt);
        StepBackdrop();
        if (_mode == Mode.Open && _lastTab == "music") UpdateProgress(fast: true);

        if (!Native.GetCursorPos(out var cp)) return;
        Point p;
        try { p = PointFromScreen(new Point(cp.X, cp.Y)); } catch { return; }
        var body = Shape.Body;

        if (_mode != Mode.Open)
        {
            var hot = body; hot.Inflate(6, _mini ? 8 : 4);
            bool visible = !_hiddenByRule;
            if (Shape.Side) hot.Inflate(6, 0);
            if (visible && hot.Contains(p))
            {
                if (_hoverSince == DateTime.MaxValue) _hoverSince = now;
                else if ((now - _hoverSince).TotalMilliseconds >= (Strip || _mini ? 400 : 150))
                {
                    _hoverSince = DateTime.MaxValue;
                    // Something being dragged over it: open on the Shelf, ready for the drop.
                    bool dragging = (GetAsyncKeyState(0x01) & 0x8000) != 0;
                    OpenIsland();
                    if (dragging && TabShown?.Invoke("shelf") == true) SelectTab("shelf");
                }
            }
            else _hoverSince = DateTime.MaxValue;
            if (_mode == Mode.Hud && now > _hudUntil) { _mode = Mode.Closed; SetShapeSize(CompactSize(), true); ShowCompact(); }
        }
        else
        {
            var keep = body; keep.Inflate(12, 12);
            if (!_pinned && !_composing && !keep.Contains(p) && (GetAsyncKeyState(0x01) & 0x8000) == 0)
            {
                if (_awaySince == DateTime.MaxValue) _awaySince = now;
                else if ((now - _awaySince).TotalMilliseconds >= 200) { _awaySince = DateTime.MaxValue; CloseIsland(); }
            }
            else _awaySince = DateTime.MaxValue;
        }

        if ((now - _lastSlow).TotalMilliseconds >= 500)
        {
            _lastSlow = now;
            UpdateProgress();
            StepLyrics();
            Refresh();
        }
    }

    void StepDot()
    {
        // pulse: a slow breathe; beat: a heartbeat (a message sent as a nudge)
        double t = Environment.TickCount64 / 1000.0;
        double s = 1, o = 1;
        if (_view.Pill.Beat)
        {
            double k = t % 1.2 / 1.2;
            s = k < 0.15 ? 1 + 4.7 * k : k < 0.3 ? 1.7 - 4.7 * (k - 0.15) : k < 0.45 ? 1 + 3.3 * (k - 0.3) : k < 0.6 ? 1.5 - 3.3 * (k - 0.45) : 1;
        }
        else if (_view.Pill.Pulse) { double k = (Math.Sin(t * Math.PI / 0.8) + 1) / 2; s = 0.8 + 0.2 * k; o = 0.35 + 0.65 * k; }
        DotScale.ScaleX = DotScale.ScaleY = s;
        Dot.Opacity = o;
    }

    void StepEq()
    {
        if (Eq.Visibility != Visibility.Visible) return;
        var b = Bands?.Invoke(4);
        double t = Environment.TickCount64 / 1000.0;
        Rectangle[] bars = { Eq0, Eq1, Eq2, Eq3 };
        for (int i = 0; i < 4; i++)
        {
            double v = b != null ? Math.Min(1, Math.Pow(b[i], 1.4) * (i > 0 ? 1.15 : 1)) : 0.35 + 0.3 * Math.Sin(t * (3 + i) + i);
            _eq[i] = v > _eq[i] ? _eq[i] + (v - _eq[i]) * 0.55 : _eq[i] * 0.85 + v * 0.15;
            ((ScaleTransform)bars[i].RenderTransform).ScaleY = 0.15 + _eq[i] * 0.85;
        }
    }

    void StepLook(double dt)
    {
        bool active = LookActive() && _mode != Mode.Open && !_hiddenByRule;
        if (!active && Look.Opacity <= 0)
        {
            // The look is gone: the black pill must come back (it was hidden while the look stood in for it).
            if (Shape.Opacity < 1) Shape.Opacity = Math.Min(1, Shape.Opacity + Math.Min(1, dt * 6));
            return;
        }
        Look.Look = _view.MusicLook;
        Look.Handle = _mini && _mode == Mode.Closed;
        Look.Colors = _view.MusicColors switch
        {
            "accent" => new[] { Glow.Color, Glow.Color, Glow.Color },
            "rainbow" => MusicLook.Rainbow(Environment.TickCount64 / 1000.0),
            _ => _albumColors,
        };
        Look.Step(Bands?.Invoke(16), active, dt);
        // The black pill always stays under the look: with dark album colours the look alone can't be seen,
        // and the island would seem to vanish.
        if (Shape.Opacity < 1) Shape.Opacity = Math.Min(1, Shape.Opacity + Math.Min(1, dt * 6));
    }

    TimeSpan _pos;
    void UpdateProgress(bool fast = false)
    {
        var m = _media;
        if (m == null || m.Duration.TotalSeconds < 1) { Progress.Value = 0; Progress.Playing = false; PosText.Text = ""; DurText.Text = ""; return; }
        var pos = m.Position;
        if (m.Playing) pos += DateTimeOffset.Now - m.PositionAt;
        if (pos > m.Duration) pos = m.Duration;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        Progress.Value = pos.TotalSeconds / m.Duration.TotalSeconds;
        Progress.Playing = m.Playing;
        Progress.Colors = _albumColors;
        Progress.InvalidateVisual();
        _pos = pos;
        if (fast) return;
        PosText.Text = Fmt(pos);
        DurText.Text = "-" + Fmt(m.Duration - pos < TimeSpan.Zero ? TimeSpan.Zero : m.Duration - pos);
    }

    static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    // Fades the whole island in and out: hidden by a rule, or "hidden until hover" while resting.
    void StepRoot(double dt)
    {
        bool busy = _mode == Mode.Open || _composing || _mode == Mode.Hud || _bits.Count > 0 || _nudge != null || (_view.Pill.Pulse && _view.Pill.Side.StartsWith('+'));
        double target;
        if (busy) target = 1;
        else if (_hiddenByRule) target = 0;
        else if (_opt.HoverOnly)
        {
            // Shown while the pointer is near it (or near the top edge above it).
            bool near = false;
            if (Native.GetCursorPos(out var cp))
            {
                try { var p = PointFromScreen(new Point(cp.X, cp.Y)); var zone = Shape.Body; zone.Inflate(60, 40); near = zone.Contains(p); } catch { }
            }
            target = near ? 1 : 0;
        }
        else target = 1;
        _rootTarget = target;
        if (Math.Abs(Root.Opacity - target) > 0.005) Root.Opacity += (target - Root.Opacity) * Math.Min(1, dt * 9);
        else Root.Opacity = target;
    }

    // The real blur, kept right under the island's body.
    void StepBackdrop()
    {
        bool show = _opt.Blur && IsVisible && Root.Opacity > 0.6 && Shape.Opacity > 0.6 && _hwnd != IntPtr.Zero && !(_mini && _mode == Mode.Closed && _miniKind == "slim");
        if (!show) { _backdrop?.Update(_hwnd, 0, 0, 0, 0, 0, false); return; }
        _backdrop ??= new IslandBackdrop();
        var b = Shape.Body;
        Point tl, br;
        try { tl = PointToScreen(b.TopLeft); br = PointToScreen(b.BottomRight); } catch { return; }
        double k = (br.X - tl.X) / Math.Max(1, b.Width);
        _backdrop.Update(_hwnd, (int)Math.Round(tl.X), (int)Math.Round(tl.Y), (int)Math.Round(br.X - tl.X), (int)Math.Round(br.Y - tl.Y), (int)Math.Round(Math.Min(Shape.Radius, b.Height / 2) * k), true);
    }

    // Synced lyrics (LRCLIB), when switched on: the line being sung shows in the pill and on the Music tab.
    void StepLyrics()
    {
        var m = _media;
        if (!_opt.Lyrics || m == null || m.Title == "") { if (_lyric != "") { _lyric = ""; LyricText.Visibility = Visibility.Collapsed; } return; }
        string key = m.Title + "|" + m.Artist;
        if (key != _lyricsFor)
        {
            _lyricsFor = key; _lyrics = null; _lyric = "";
            var (t, a, d) = (m.Title, m.Artist, m.Duration);
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                var got = await Lyrics.Get(t, a, "", d);
                Dispatcher.BeginInvoke(new Action(() => { if (_lyricsFor == key) _lyrics = got; }));
            });
        }
        var pos = m.Position + (m.Playing ? DateTimeOffset.Now - m.PositionAt : TimeSpan.Zero);
        _lyric = Lyrics.At(_lyrics, pos + TimeSpan.FromMilliseconds(250));
        LyricText.Text = _lyric;
        LyricText.Visibility = _lyric != "" ? Visibility.Visible : Visibility.Collapsed;
    }

    // ===== Music =====

    void OnMedia(MediaInfo? m)
    {
        _media = m;
        if (m == null)
        {
            MusicSomething.Visibility = Visibility.Collapsed;
            MusicNothing.Visibility = Visibility.Visible;
            Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
        }
        else
        {
            MusicSomething.Visibility = Visibility.Visible;
            MusicNothing.Visibility = Visibility.Collapsed;
            SongTitle.Text = m.Title;
            SongArtist.Text = m.Artist;
            ArtBrush.ImageSource = m.Art;
            PlayIcon.Kind = m.Playing ? "Pause" : "Play";
            if (MusicLook.AlbumColors(m.Art) is { } cols) _albumColors = cols;
            var c = _albumColors[0];
            TintStop.Color = Color.FromArgb(150, c.R, c.G, c.B);
            TintStop2.Color = Color.FromArgb(0, _albumColors[1].R, _albumColors[1].G, _albumColors[1].B);
            if (_mode == Mode.Open) Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(_lastTab == "music" ? 1 : 0, TimeSpan.FromMilliseconds(300)));
        }
        UpdateProgress();
        Refresh();
    }

    void Prev_Click(object s, RoutedEventArgs e) => Act(new { type = "media", command = "prev" });
    void Next_Click(object s, RoutedEventArgs e) => Act(new { type = "media", command = "next" });
    void Play_Click(object s, RoutedEventArgs e) => Act(new { type = "media", command = "toggle" });
    void Look_Click(object s, RoutedEventArgs e) => Act(new { type = "music-look" });
    void VizLayer_Click(object s, RoutedEventArgs e) => Act(new { type = "visualizer-layer" });

    void RenderMusic()
    {
        if (_view.Media is { } md) { MediaLabel.Text = md.Label; SongTitle.Text = md.Title; SongArtist.Text = md.Artist; }
        bool lookOn = _view.MusicLook != "off";
        MusicTools.Visibility = _lastTab == "music" && _media != null ? Visibility.Visible : Visibility.Collapsed;
        LookToggle.Tag = lookOn ? "on" : null;
        LookToggle.ToolTip = lookOn ? "Stop the island moving with the music" : "Make the island move with the music";
        VizLayer.Visibility = _view.Visualizer != "off" ? Visibility.Visible : Visibility.Collapsed;
        bool over = _view.VisualizerLayer == "top";
        VizLayer.Tag = over ? "on" : null;
        VizLayer.ToolTip = over ? "Put the visualiser back on the wallpaper" : "Show the visualiser over your windows";
    }

    // ===== Tabs =====

    public void SelectTab(string tab)
    {
        var rb = _tabButtons.TryGetValue(tab, out var b) ? b : TabMusic;
        if (rb.IsChecked == true) Tab_Checked(rb, new RoutedEventArgs()); else rb.IsChecked = true;
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageMusic == null) return;   // still loading
        string tab = _tabButtons.FirstOrDefault(kv => kv.Value == sender).Key ?? "music";
        if (tab != _lastTab) TabChanged?.Invoke(tab);
        _lastTab = tab;
        PageMusic.Visibility = tab == "music" ? Visibility.Visible : Visibility.Collapsed;
        PageControls.Visibility = tab == "controls" ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.Visibility = tab is not ("music" or "controls") ? Visibility.Visible : Visibility.Collapsed;
        Tint.BeginAnimation(OpacityProperty, new DoubleAnimation(tab == "music" && _media != null ? 1 : 0, TimeSpan.FromMilliseconds(250)));
        _pageKey = "";
        _scrollTarget = -1; _wheelSum = 0;
        PageScroll.ScrollToTop();
        if (_mode == Mode.Open)
        {
            UIElement page = tab == "music" ? PageMusic : tab == "controls" ? PageControls : PageScroll;
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(160)));
        }
        RenderPage();
        if (tab == "controls") { RefreshBrightness(); RefreshSystem(); }
        if (_mode == Mode.Open) SetShapeSize(OpenSize(), true);
    }

    // Scrolling over the tabs moves between them; over a page that scrolls, it scrolls the page.
    // Like NotchPixel: every bit of a touchpad's scroll counts (52 px per notch, gliding there), and a page
    // that can't scroll any further collects the scroll until a whole notch (120) has built up to change tab.
    // The closed pill now catches clicks (the window's region is its shape): a click opens it.
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (_mode != Mode.Open && !_hiddenByRule) { OpenIsland(); e.Handled = true; }
    }

    int _wheelSum;
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (_mode != Mode.Open || e.Handled) return;
        // Sideways strips (Shelf, Clipboard) and the Controls page's sliders handle their own scrolling.
        if (e.OriginalSource is DependencyObject d && (Within(d, PageControls) || Within(d, PageMusic) || InSidewaysStrip(d))) return;
        if (!PageScroll.IsVisible || !Within(e.OriginalSource as DependencyObject, PageScroll)) return;
        e.Handled = true;   // the page's own ScrollViewer would swallow it even when it can't move
        if (PageScroll.ScrollableHeight > 0.5)
        {
            double from = _scrollTarget >= 0 ? _scrollTarget : PageScroll.VerticalOffset;
            double to = Math.Clamp(from - e.Delta / 120.0 * 52, 0, PageScroll.ScrollableHeight);
            if (Math.Abs(to - from) > 0.01) { _scrollTarget = to; _wheelSum = 0; _lastPageScroll = DateTime.UtcNow; Frames(); return; }
            // At the end of a page that scrolls: reaching the end never flips the tab by itself. Stop for a
            // moment, then keep scrolling (two notches) to go to the next tab.
            if (DateTime.UtcNow - _lastPageScroll < EdgeRest) { _lastPageScroll = DateTime.UtcNow; _wheelSum = 0; return; }
            SwitchByWheel(e.Delta, 240);
            return;
        }
        SwitchByWheel(e.Delta);
    }

    static readonly TimeSpan EdgeRest = TimeSpan.FromMilliseconds(650);
    DateTime _lastPageScroll;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_mode != Mode.Open || e.Handled) return;
        e.Handled = true;
        SwitchByWheel(e.Delta);
    }

    void SwitchByWheel(int delta, int needed = 120)
    {
        var shown = ShownTabs;
        if (shown.Length == 0) return;
        if (_wheelSum != 0 && Math.Sign(_wheelSum) != Math.Sign(delta)) _wheelSum = 0;
        _wheelSum += delta;
        if (Math.Abs(_wheelSum) < needed) return;
        int step = _wheelSum < 0 ? 1 : -1;
        _wheelSum = 0;
        int i = Math.Clamp(Array.IndexOf(shown, _lastTab) + step, 0, shown.Length - 1);
        if (shown[i] != _lastTab) SelectTab(shown[i]);
    }

    static bool Within(DependencyObject? d, DependencyObject parent)
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }

    static bool InSidewaysStrip(DependencyObject? d)
    {
        for (; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ScrollViewer sv && sv.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled && sv.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) return true;
        return false;
    }

    void OpenPcc_Click(object s, RoutedEventArgs e) { Act(new { type = "open" }); OpenPccRequested?.Invoke(); }
    // The gear: PCC's Settings, on the Island section.
    void IslandSettings_Click(object s, RoutedEventArgs e) { Act(new { type = "open-settings", tab = "island" }); OpenPccRequested?.Invoke(); }

    // ===== Controls =====

    void OnVolume(float v, bool muted, bool ours)
    {
        SyncSlider(v, muted);
        if (!ours) ShowVolumeHud(v, muted);
    }

    bool _lastMuted;
    void SyncSlider(float v, bool muted)
    {
        _lastMuted = muted;
        _sliderSync = true;
        VolTile.IconKind = muted || v <= 0.001 ? "VolumeX" : v < 0.5 ? "Volume1" : "Volume2";
        VolTile.Set(muted ? 0 : v, false, muted ? "Muted" : null);
        _sliderSync = false;
        RefreshControls();
    }

    void SetupControls()
    {
        VolTile.Changed += v =>
        {
            if (_sliderSync || _volume == null) return;
            _volume.SetVolume((float)v);
            if (_volume.Muted) _volume.SetMuted(false);
            SyncSlider(_volume.Volume, false);
        };
        BrightTile.Changed += v => { _brightSetAt = DateTime.Now; System.Threading.Tasks.Task.Run(() => Brightness.Set(v)); };
        TileFocus.Clicked += () => Act(new { type = "pomo-toggle" });
        TileMute.Clicked += () => { if (_volume == null) return; _volume.SetMuted(!_volume.Muted); SyncSlider(_volume.Volume, _volume.Muted); };
        TileWifi.Clicked += () => FlipRadio(Windows.Devices.Radios.RadioKind.WiFi, _wifi, "network-wifi");
        TileBt.Clicked += () => FlipRadio(Windows.Devices.Radios.RadioKind.Bluetooth, _bt, "bluetooth");
        TileNight.Clicked += async () =>
        {
            if (_night is not bool n) { SystemToggles.OpenSettings("nightlight"); return; }
            _night = !n; RefreshControls();                 // show it straight away
            var now = await NightLight.SetAsync(!n);
            if (now == null) { _night = n; SystemToggles.OpenSettings("nightlight"); }
            else _night = now;
            RefreshControls();
        };
        TileBattery.Clicked += () => SystemToggles.OpenSettings("batterysaver");
        TileShape.Clicked += () => SetNotch(!Shape.Notch);
        TileLock.Clicked += () => { CloseIsland(); LockWorkStation(); };
        PowerPick.SetItems(("battery", "Battery"), ("balanced", "Balanced"), ("performance", "Performance"));
        PowerPick.Picked += id => { if (!SystemToggles.SetPowerMode(id)) SystemToggles.OpenSettings("powersleep"); RefreshSystem(); };
        TilePages.PreviewMouseWheel += (_, e) => { e.Handled = true; ShowTilePage(e.Delta < 0 ? 2 : 1); };
        TileLook.Clicked += () => Act(new { type = "music-look" });
        TileHide30.Clicked += () => Act(new { type = "snooze", minutes = "30" });
        TileHide120.Clicked += () => Act(new { type = "snooze", minutes = "120" });
        TilePcc.Clicked += () => { Act(new { type = "open" }); OpenPccRequested?.Invoke(); };
        RefreshControls();
    }

    DateTime _brightSetAt = DateTime.MinValue;
    bool? _wifi, _bt, _night;
    string? _power;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool LockWorkStation();

    void ShowTilePage(int page)
    {
        TilesSystem.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        TilesPcc.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageDot1.Opacity = page == 1 ? 1 : 0.35; PageDot2.Opacity = page == 2 ? 1 : 0.35;
        PageDot1.Fill = PageDot2.Fill = new SolidColorBrush(Color.FromRgb(0xEF, 0xED, 0xE8));
    }

    async void FlipRadio(Windows.Devices.Radios.RadioKind kind, bool? now, string settings)
    {
        if (now == null || !await SystemToggles.SetRadio(kind, !now.Value)) { SystemToggles.OpenSettings(settings); return; }
        await System.Threading.Tasks.Task.Delay(400);
        RefreshSystem();
    }

    /// <summary>Reads Wi-Fi, Bluetooth, Night light and the power mode (when the Controls tab opens).</summary>
    async void RefreshSystem()
    {
        _wifi = await SystemToggles.RadioOn(Windows.Devices.Radios.RadioKind.WiFi);
        _bt = await SystemToggles.RadioOn(Windows.Devices.Radios.RadioKind.Bluetooth);
        _night = await NightLight.GetAsync();
        _power = SystemToggles.PowerMode();
        RefreshControls();
    }
    void RefreshBrightness()
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            var b = Brightness.Get();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                BrightCol.Width = new GridLength(b == null ? 0 : 64);
                BrightTile.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
                if (b is double v && (DateTime.Now - _brightSetAt).TotalSeconds > 2) BrightTile.Set(v);
            }));
        });
    }

    /// <summary>Brightness changed outside (keys, Windows): the tile follows.</summary>
    public void OnBrightness(double v) { if ((DateTime.Now - _brightSetAt).TotalSeconds > 2) BrightTile.Set(v); }

    void RefreshControls()
    {
        if (TileFocus == null) return;
        var v = _view;
        TileFocus.Set("Timer", v.TimerLabel != "" ? v.TimerLabel : "Focus", v.TimerRunning ? v.TimerTime : "Off", v.TimerRunning, Tones.Orange);
        bool muted = _lastMuted;
        TileMute.Set(muted ? "VolumeX" : "Volume2", "Mute", muted ? "Muted" : "Off", muted, Tones.Red);
        bool look = v.MusicLook != "off";
        TileLook.Set("Sparkles", "Music look", look ? "On" : "Off", look, Tones.Purple);
        TileHide30.Set("EyeOff", "Hide", v.Hide30 != "" ? v.Hide30 : "30 min", false);
        TileHide120.Set("EyeOff", "Hide", v.Hide120 != "" ? v.Hide120 : "2 hours", false);
        TilePcc.Set("LayoutDashboard", "PCC", "Open it", false, Tones.Blue);
        TileShape.Set(Shape.Notch ? "PanelTop" : "Minus", "Shape", Shape.Notch ? "Notch" : "Pill", false);
        TileLock.Set("Lock", "Lock", "This PC", false);
        TileWifi.Set(_wifi == false ? "WifiOff" : "Wifi", "Wi-Fi", _wifi == null ? "â€”" : _wifi.Value ? "On" : "Off", _wifi == true, Tones.Blue);
        TileBt.Set("Bluetooth", "Bluetooth", _bt == null ? "â€”" : _bt.Value ? "On" : "Off", _bt == true, Tones.Blue);
        TileNight.Set("Moon", "Night light", _night == null ? "Settings" : _night.Value ? "On" : "Off", _night == true, Tones.Orange);
        var (has, pct, charging) = LookFeatures.Battery();
        TileBattery.Set(charging ? "BatteryCharging" : "Battery", has ? pct + "%" : "Power", has ? (charging ? "Plugged in" : "On battery") : "Plugged in", charging, Tones.Green);
        PowerPick.Select(_power ?? "");
    }

    public void SetNotch(bool notch)
    {
        if (Shape.Notch == notch) return;
        Shape.Notch = notch;
        Place();
        RefreshControls();
        Shape.InvalidateVisual();
        SetShapeSize(_mode == Mode.Open ? OpenSize() : _mode == Mode.Hud ? HudSize() : CompactSize(), true);
        ShapeChanged?.Invoke(notch);
    }

    public void SetPosition(string pos) { _position = pos is "left" or "right" ? pos : "center"; Place(); }

    void Act(object action) => ActionRequested?.Invoke(action);

    // ===== Celebrations =====

    DateTime _celebrateUntil = DateTime.MinValue;
    sealed class Bit { public Rectangle R = null!; public double X, Y, Vx, Vy, Rot, Vr, Life; }
    readonly List<Bit> _bits = new();
    static readonly Color[] Party = { Color.FromRgb(255, 143, 199), Color.FromRgb(134, 198, 255), Color.FromRgb(201, 242, 108), Color.FromRgb(244, 184, 96), Color.FromRgb(190, 150, 255) };

    /// <summary>'confetti' bursts from the island; 'party' lights it up in colours too; 'dance' also makes it wiggle.</summary>
    public void Celebrate(string kind)
    {
        var rnd = new Random();
        var b = Shape.Body;
        double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
        int count = kind == "dance" ? 180 : 120;
        for (int i = 0; i < count; i++)
        {
            double a = -Math.PI / 2 + (rnd.NextDouble() - 0.5) * Math.PI * 0.85 * 2;
            double v = 140 + rnd.NextDouble() * 320;
            var r = new Rectangle { Width = 4 + rnd.NextDouble() * 5, Height = 3 + rnd.NextDouble() * 4, Fill = new SolidColorBrush(Party[rnd.Next(Party.Length)]), RenderTransformOrigin = new Point(0.5, 0.5) };
            Confetti.Children.Add(r);
            _bits.Add(new Bit { R = r, X = cx, Y = cy, Vx = Math.Cos(a) * v, Vy = Math.Sin(a) * v * 0.6 - 60, Rot = rnd.NextDouble() * 360, Vr = (rnd.NextDouble() - 0.5) * 720, Life = 1.6 + rnd.NextDouble() * 1.2 });
        }
        UpdateRegion();
        if (kind is "party" or "dance")
        {
            double secs = kind == "dance" ? 6 : 2.4;
            _celebrateUntil = DateTime.Now.AddSeconds(secs);
            _glowMode = "party"; UpdateRegion();
            var colors = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(2.4), RepeatBehavior = new RepeatBehavior(TimeSpan.FromSeconds(secs)) };
            foreach (var (c, at) in new[] { (Party[0], 0.12), (Party[1], 0.35), (Party[2], 0.6), (Party[3], 0.85), (Party[0], 1.0) })
                colors.KeyFrames.Add(new LinearColorKeyFrame(c, KeyTime.FromPercent(at)));
            Glow.BeginAnimation(DropShadowEffect.ColorProperty, colors);
            var op = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(secs) };
            op.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.1)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.85)));
            op.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));
            op.Completed += (_, _) =>
            {
                Glow.BeginAnimation(DropShadowEffect.ColorProperty, null);
                _glowMode = null; UpdateRegion();
                ApplyAccent();
                Refresh();   // back to the nudge glow if one is up
            };
            Glow.BeginAnimation(DropShadowEffect.OpacityProperty, op);
        }
        if (kind == "dance")
        {
            var wig = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.5), RepeatBehavior = new RepeatBehavior(12) };
            wig.KeyFrames.Add(new EasingDoubleKeyFrame(-4, KeyTime.FromPercent(0.25), new SineEase()));
            wig.KeyFrames.Add(new EasingDoubleKeyFrame(4, KeyTime.FromPercent(0.75), new SineEase()));
            wig.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new SineEase()));
            Wiggle.BeginAnimation(RotateTransform.AngleProperty, wig);
        }
    }

    void StepConfetti(double dt)
    {
        if (_bits.Count == 0) return;
        for (int i = _bits.Count - 1; i >= 0; i--)
        {
            var b = _bits[i];
            b.Life -= dt;
            b.Vy += 520 * dt;          // gravity
            b.Vx *= 1 - 0.9 * dt;      // air
            b.X += b.Vx * dt; b.Y += b.Vy * dt; b.Rot += b.Vr * dt;
            if (b.Life <= 0 || b.Y > ActualHeight + 10) { Confetti.Children.Remove(b.R); _bits.RemoveAt(i); if (_bits.Count == 0) UpdateRegion(); continue; }
            Canvas.SetLeft(b.R, b.X); Canvas.SetTop(b.R, b.Y);
            b.R.RenderTransform = new RotateTransform(b.Rot);
            b.R.Opacity = Math.Min(1, b.Life / 0.5);
        }
    }
}
