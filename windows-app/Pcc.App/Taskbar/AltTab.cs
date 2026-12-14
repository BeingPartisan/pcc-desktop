// PCC's Alt+Tab (opt-in, off by default; NotchPixel's idea): your open windows in 3D, the chosen one in front.
// Three styles: Ring (NotchPixel's: a ring that turns) and two of PCC's own: Polaroids (instant photos scattered
// on a table, the chosen one picked up) and Spotlight (a dark stage, the chosen one under a light in your accent). Tab / Shift+Tab or the arrow keys move, letting go of Alt switches, Esc stays, Delete closes
// the chosen window, a click picks one. It never takes over in a game (a full-screen window keeps Windows' own).
//
// Windows keeps Alt+Tab for itself, so (like NotchPixel) PCC watches the keyboard on its own thread and takes
// the Tab presses while Alt is down. Letting go of Alt alone would open the front app's menu bar, so PCC slips
// a harmless unused key (0xE8) in first. Window pictures: PrintWindow with full content (up to 720 px wide),
// and each window's picture is remembered 0.7 s after it comes forward, because a minimised window can't be.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core;

namespace Pcc.App.Taskbar;

internal sealed class AltTab : IDisposable
{
    readonly Log _log;
    readonly Dispatcher _ui;
    readonly Thread _thread;
    readonly HookProc _proc;
    readonly HashSet<uint> _swallowUp = [];
    uint _threadId;
    IntPtr _hook;
    volatile bool _active;          // the switcher is in charge of the keys (Alt still down)
    const uint Mine = 0x50434332;   // "PCC2": keys PCC sends itself
    Switcher? _view;
    readonly DispatcherTimer _remember;
    IntPtr _lastFront;
    public string Style = "ring";

    public AltTab(Log log)
    {
        _log = log;
        _ui = Dispatcher.CurrentDispatcher;
        _proc = Hook;
        _thread = new Thread(Run) { IsBackground = true, Name = "PCC Alt+Tab keys" };
        _thread.Start();
        // Remember each window's picture a moment after it comes forward (it may be minimised when Alt+Tab opens).
        _remember = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _remember.Tick += (_, _) =>
        {
            var h = ShellWindows.GetForegroundWindow();
            if (h == _lastFront || (_view?.IsVisible ?? false)) return;
            _lastFront = h;
            Task.Delay(700).ContinueWith(_ => { if (ShellWindows.GetForegroundWindow() == h) Pictures.Remember(h); });
        };
        _remember.Start();
        _log.Info("alttab", "on");
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) { _log.Warn("alttab", "the keys can't be watched; Windows' own Alt+Tab stays"); return; }
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        UnhookWindowsHookEx(_hook);
    }

    IntPtr Hook(int code, IntPtr msg, IntPtr data)
    {
        if (code >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(data);
                if (k.dwExtraInfo == (IntPtr)Mine) return CallNextHookEx(IntPtr.Zero, code, msg, data);
                int m = msg.ToInt32();
                bool down = m is 0x100 or 0x104, up = m is 0x101 or 0x105;
                uint vk = k.vkCode;
                bool alt = (k.flags & 0x20) != 0 || Held(0x12);
                if (up && _swallowUp.Remove(vk)) return (IntPtr)1;
                if (!_active)
                {
                    if (down && vk == 0x09 && alt && !Held(0x11) && !Held(0x5B) && !Held(0x5C) && Foreground.Current != "fullscreen")
                    {
                        _active = true;
                        _swallowUp.Add(vk);
                        bool back = Held(0x10);
                        _ui.BeginInvoke(() => Begin(back ? -1 : 1));
                        return (IntPtr)1;
                    }
                    return CallNextHookEx(IntPtr.Zero, code, msg, data);
                }
                // While it's open, these keys belong to the switcher.
                if (up && vk is 0x12 or 0xA4 or 0xA5)
                {
                    _active = false;
                    Send([(0xE8, false), (0xE8, true), ((ushort)vk, true)]);   // so the front app doesn't open its menu bar
                    _ui.BeginInvoke(Commit);
                    return (IntPtr)1;
                }
                if (down)
                {
                    int step = vk switch { 0x09 => Held(0x10) ? -1 : 1, 0x27 or 0x28 => 1, 0x25 or 0x26 => -1, _ => 0 };
                    if (step != 0) { _swallowUp.Add(vk); _ui.BeginInvoke(() => _view?.Step(step)); return (IntPtr)1; }
                    if (vk == 0x1B) { _swallowUp.Add(vk); _active = false; ReleaseAltQuietly(); _ui.BeginInvoke(Cancel); return (IntPtr)1; }
                    if (vk == 0x2E) { _swallowUp.Add(vk); _ui.BeginInvoke(() => _view?.CloseChosen()); return (IntPtr)1; }
                    if (vk == 0x0D) { _swallowUp.Add(vk); _active = false; ReleaseAltQuietly(); _ui.BeginInvoke(Commit); return (IntPtr)1; }
                }
            }
            catch { }
        }
        return CallNextHookEx(IntPtr.Zero, code, msg, data);
    }

    // Alt is still held but the switcher is done (Esc, Enter, a click): the quiet key keeps the menu bar shut.
    static void ReleaseAltQuietly() => Send([(0xE8, false), (0xE8, true)]);

    // ===== On the UI thread =====

    void Begin(int dir)
    {
        var wins = ShellWindows.List();
        if (wins.Count == 0) { _active = false; return; }
        Pictures.Remember(wins[0].Handle);   // the window in front, as you see it, before the view covers it
        _view ??= new Switcher(_log);
        _view.Picked += h => { if (_active) { _active = false; ReleaseAltQuietly(); } Commit(); };
        _view.Open(wins, dir, Style);
    }

    void Commit()
    {
        var h = _view?.Chosen ?? IntPtr.Zero;
        _view?.Close2();
        if (h != IntPtr.Zero) ShellWindows.Activate(h);
    }

    void Cancel() => _view?.Close2();

    public string Describe() => _view?.Describe() ?? "closed";
    public void FakeOpen(int dir) { if (!(_view?.IsVisible ?? false)) Begin(dir); else _view.Step(dir); }
    public void FakeCancel() => Cancel();

    public void Dispose()
    {
        _remember.Stop();
        _view?.Close2(); _view?.Close();
        if (_threadId != 0) PostThreadMessage(_threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
        _log.Info("alttab", "off");
    }

    static bool Held(int vk) => GetAsyncKeyState(vk) < 0;
    static void Send((ushort vk, bool up)[] keys)
    {
        var inputs = keys.Select(x => new INPUT { type = 1, ki = new KEYBDINPUT { wVk = x.vk, dwFlags = x.up ? 2u : 0u, dwExtraInfo = (IntPtr)Mine } }).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint id, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}

/// <summary>Window pictures: taken with PrintWindow (full content), up to 720 px wide, remembered per window.</summary>
internal static class Pictures
{
    static readonly ConcurrentDictionary<IntPtr, BitmapSource> Saved = new();

    static readonly ConcurrentDictionary<IntPtr, BitmapSource> Printed = new();

    /// <summary>The best picture: one taken off the screen while it was in front (browsers and games draw on the
    /// graphics card, which PrintWindow often misses), else PrintWindow's.</summary>
    public static BitmapSource? Get(IntPtr h)
    {
        if (Saved.TryGetValue(h, out var s)) return s;
        if (!ShellWindows.IsIconic(h)) { var b = Take(h); if (b != null) { Printed[h] = b; return b; } }
        return Printed.TryGetValue(h, out var p) ? p : null;
    }

    /// <summary>The front window, straight off the screen (call before anything covers it).</summary>
    public static void Remember(IntPtr h) { try { if (!ShellWindows.IsIconic(h) && FromScreen(h) is BitmapSource b) Saved[h] = b; } catch { } }

    static BitmapSource? FromScreen(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, 9, out var r, Marshal.SizeOf<Native.RECT>()) != 0) return null;
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromWindow(h, 2), ref mi)) return null;
        var b = mi.rcMonitor;
        int l = Math.Max(r.Left, b.Left), t = Math.Max(r.Top, b.Top), w = Math.Min(r.Right, b.Right) - l, hh = Math.Min(r.Bottom, b.Bottom) - t;
        if (w < 40 || hh < 40) return null;
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, hh);
        var old = SelectObject(dc, bmp);
        try
        {
            if (!BitBlt(dc, 0, 0, w, hh, screen, l, t, 0x00CC0020 /* SRCCOPY */)) return null;
            BitmapSource src = Solid(Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            double s = Math.Min(1, 720.0 / src.PixelWidth);
            if (s < 1) src = new TransformedBitmap(src, new ScaleTransform(s, s));
            var done = new WriteableBitmap(src);   // solid: captures carry junk in their see-through channel
            done.Freeze();
            return done;
        }
        catch { return null; }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
    }
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint op);

    static BitmapSource? Take(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var fr, Marshal.SizeOf<Native.RECT>()) != 0 && !Native.GetWindowRect(h, out fr)) return null;
        Native.GetWindowRect(h, out var wr);
        int w = wr.Right - wr.Left, hh = wr.Bottom - wr.Top;
        if (w < 40 || hh < 40 || w > 8000 || hh > 8000) return null;
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, hh);
        var old = SelectObject(dc, bmp);
        try
        {
            if (!PrintWindow(h, dc, 2 /* PW_RENDERFULLCONTENT */)) return null;
            var full = Solid(Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            // Just the visible window (without its invisible resize border).
            int cx = Math.Max(0, fr.Left - wr.Left), cy = Math.Max(0, fr.Top - wr.Top);
            int cw = Math.Min(w - cx, fr.Right - fr.Left), ch = Math.Min(hh - cy, fr.Bottom - fr.Top);
            BitmapSource src = cw > 20 && ch > 20 ? new CroppedBitmap(full, new Int32Rect(cx, cy, cw, ch)) : full;
            if (Blank(src)) return null;
            double s = Math.Min(1, 720.0 / src.PixelWidth);
            if (s < 1) src = new TransformedBitmap(src, new ScaleTransform(s, s));
            var done = new WriteableBitmap(src);   // solid: captures carry junk in their see-through channel   // its own copy, so the drawing above can go
            done.Freeze();
            return done;
        }
        catch { return null; }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
    }

    // Screen and PrintWindow pictures carry leftover junk in their see-through byte; read as see-through, text edges
    // turned into white specks. Take the raw pixels and mark every one fully solid.
    internal static BitmapSource Solid(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        b.CopyPixels(px, stride, 0);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        var o = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        o.Freeze();
        return o;
    }

    // A window that drew nothing (all one dark colour) has no picture worth showing.
    static bool Blank(BitmapSource b)
    {
        try
        {
            var px = new byte[4];
            int same = 0, n = 0;
            uint first = 0;
            for (int y = 1; y < 6; y++)
                for (int x = 1; x < 6; x++)
                {
                    b.CopyPixels(new Int32Rect(b.PixelWidth * x / 7, b.PixelHeight * y / 7, 1, 1), px, 4, 0);
                    uint v = BitConverter.ToUInt32(px, 0) & 0xFFFFFF;
                    if (n++ == 0) first = v;
                    if (v == first) same++;
                }
            return same == n && (first & 0xFF) < 12 && ((first >> 8) & 0xFF) < 12 && ((first >> 16) & 0xFF) < 12;
        }
        catch { return false; }
    }

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT r, int size);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}

/// <summary>The full-screen view: a dark veil, the windows in 3D, the chosen one's icon and title underneath.</summary>
/// <summary>The full-screen view: your screen dimmed behind, the windows in 3D, the chosen one's icon and title underneath.
/// The window is solid (a picture of the screen as its background), so the graphics card draws it smoothly.</summary>
internal sealed class Switcher : Window
{
    readonly Log _log;
    readonly Canvas _stage = new();
    double _fov = 45, _camX, _camY, _camZ;   // NotchPixel's camera, shared by every card's layer
    readonly TextBlock _title = new() { FontSize = 15, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 700, VerticalAlignment = VerticalAlignment.Center };
    readonly Image _icon = new() { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) };
    readonly Image _desk = new() { Stretch = Stretch.Fill };
    readonly Border _veil = new();
    readonly Border _pill;
    readonly System.Windows.Shapes.Polygon _beam;
    readonly System.Windows.Shapes.Ellipse _pool;
    readonly RotateTransform _beamTurn = new();
    readonly Grid _root;
    IntPtr _hwnd;
    List<OpenWindow> _wins = [];
    readonly List<Card> _list = [];
    double _t, _target;              // the chosen place, moving smoothly (a whole number at rest)
    int _sel;
    string _style = "ring";
    double _W = 1920, _H = 1080;     // the screen, in the window's own units
    readonly System.Diagnostics.Stopwatch _clock = new();
    double _lastT, _worst;
    int _frames;
    public string LastMove = "";
    bool _shown, _running;
    DateTime _openedAt;
    readonly DispatcherTimer _showSoon;
    CancellationTokenSource? _work;
    static Color Accent => PccMenu.Accent;   // PCC's accent colour
    static readonly Dictionary<string, BitmapSource> Placeholders = new();

    public event Action<IntPtr>? Picked;
    public IntPtr Chosen => _sel >= 0 && _sel < _wins.Count ? _wins[_sel].Handle : IntPtr.Zero;

    // Each card's transforms are made once and only their numbers change from frame to frame.
    sealed class Card
    {
        public required OpenWindow Win;
        public required GeometryModel3D Model, Glow;
        public required ImageBrush Face, GlowBrush;
        public readonly ScaleTransform3D Size = new(), Edge = new();
        public readonly AxisAngleRotation3D Rz = new(new Vector3D(0, 0, 1), 0), Rx = new(new Vector3D(1, 0, 0), 0), Ry = new(new Vector3D(0, 1, 0), 0);
        public readonly TranslateTransform3D Move = new();
        public double PicW = 1280, PicH = 800;   // the window's own size (Ring sizes cards by it)
        public double Aspect = 0.62;
        public BitmapSource? Shown;
        public double Depth;
        public Viewport3D? Layer;
    }

    public Switcher(Log log)
    {
        _log = log;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        AllowsTransparency = false; Background = Brushes.Black;
        Title = "PCC Alt+Tab";
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
        Width = 10; Height = 10; Left = -10000; Top = -10000;

        RenderOptions.SetBitmapScalingMode(_stage, BitmapScalingMode.Linear);   // (mip-mapped HighQuality speckled the pictures with white dots)

        var caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _icon, _title } };
        _pill = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 0x14, 0x14, 0x16)), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 8, 18, 8), Child = caption, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 90) };
        // Spotlight's light: a soft beam from the top and a pool on the floor, in the accent colour.
        _beam = new System.Windows.Shapes.Polygon
        {
            Points = [new Point(0.44, 0), new Point(0.56, 0), new Point(1, 1), new Point(0, 1)], Stretch = Stretch.Fill,
            Width = 980, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0), RenderTransform = _beamTurn,
            // Soft edges from a fade across it (a blur effect made every frame slow).
            OpacityMask = new LinearGradientBrush(new GradientStopCollection { new(Colors.Transparent, 0), new(Colors.White, 0.32), new(Colors.White, 0.68), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(1, 0)),
        };
        _pool = new System.Windows.Shapes.Ellipse { Width = 1000, Height = 170, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        _root = new Grid { Children = { _desk, _veil, _beam, _pool, _stage, _pill } };
        Content = _root;
        PccMenu.Crisp(_pill);
        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0); };
        _stage.MouseLeftButtonUp += OnClick;
        _stage.Background = Brushes.Transparent;
        _showSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _showSoon.Tick += (_, _) => { _showSoon.Stop(); Reveal(); };
    }

    public void Open(List<OpenWindow> wins, int dir, string style)
    {
        _wins = wins.Take(16).ToList();   // NotchPixel's ring holds 16
        _style = style is "polaroid" or "spotlight" ? style : "ring";
        _sel = _wins.Count > 1 ? (dir > 0 ? 1 : _wins.Count - 1) : 0;
        _t = 0; _target = _sel;
        if (_style == "ring" && dir < 0) _target = -1;
        _openedAt = DateTime.Now;
        _shown = false;
        Build();
        _showSoon.Start();   // a quick Alt+Tab tap switches straight away without flashing anything up
    }

    void Reveal()
    {
        if (_shown || _wins.Count == 0) return;
        _shown = true;
        var screens = Monitors.All();
        if (screens.Count == 0) return;
        var m = Monitors.ScreenOf(_wins[0].Handle, screens);
        int w = m.Bounds.Right - m.Bounds.Left, h = m.Bounds.Bottom - m.Bounds.Top;
        _W = w / m.Scale; _H = h / m.Scale;
        _desk.Source = ScreenPicture(m.Bounds);   // the screen as it is, dimmed below: no see-through window needed
        _veil.Background = new SolidColorBrush(_style switch { "spotlight" => Color.FromArgb(215, 0, 0, 0), "polaroid" => Color.FromArgb(175, 0x1E, 0x16, 0x10), _ => Color.FromArgb(150, 0, 0, 0) });
        bool stage = _style == "spotlight";
        _beam.Visibility = _pool.Visibility = stage ? Visibility.Visible : Visibility.Collapsed;
        _beam.Height = _H * 0.72;
        _beam.Fill = new LinearGradientBrush(Color.FromArgb(70, Accent.R, Accent.G, Accent.B), Color.FromArgb(14, Accent.R, Accent.G, Accent.B), 90);
        _pool.Fill = new RadialGradientBrush(Color.FromArgb(95, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B));
        _pool.Margin = new Thickness(0, _H * 0.42, 0, 0);
        _pill.Visibility = _style == "polaroid" ? Visibility.Collapsed : Visibility.Visible;
        // NotchPixel's camera: 1.2 screen widths away, looking at a point 40% down the screen. The 3D view is made
        // taller so that point is its middle, and then one unit is one screen pixel on the front plane.
        double d = _W * 1.2;
        _fov = 2 * Math.Atan(_W / 2 / d) * 180 / Math.PI;
        _camX = _W / 2; _camY = -_H * 0.4; _camZ = d;
        foreach (var c in _list) Place(c);
        Layout();
        Width = _W; Height = _H;
        Show();
        Monitors.SetWindowPos(_hwnd, new IntPtr(-1), m.Bounds.Left, m.Bounds.Top, w, h, Monitors.SWP_NOACTIVATE | Monitors.SWP_SHOWWINDOW);
        Run();
        _log.Info("alttab", $"{_style}: {_wins.Count} windows");
    }

    void Run()
    {
        if (_running) return;
        _running = true;
        _clock.Restart(); _lastT = 0;
        CompositionTarget.Rendering += Frame;
    }

    void Rest() { if (!_running) return; _running = false; CompositionTarget.Rendering -= Frame; }

    public void Close2()
    {
        _showSoon.Stop();
        _work?.Cancel();
        Rest();
        if (IsVisible) Hide();
        _desk.Source = null;
        _shown = false;
    }

    public void Step(int d)
    {
        if (_wins.Count == 0) return;
        _sel = ((_sel + d) % _wins.Count + _wins.Count) % _wins.Count;
        if (_style == "ring") _target += d; else _target = _sel;
        if (_style == "spotlight") Swing(d);
        Caption();
        if (!_shown && (DateTime.Now - _openedAt).TotalMilliseconds > 60) { _showSoon.Stop(); Reveal(); }
        Run();
    }

    // The light swings over to the next window.
    void Swing(int d) => _beamTurn.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(Math.Clamp(d, -1, 1) * 16, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = 0.35, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });

    public void CloseChosen()
    {
        if (_wins.Count == 0) return;
        var w = _wins[_sel];
        _log.Info("alttab", "Delete closes " + w.Title);
        ShellWindows.Close(w.Handle);
        var c = _list[_sel];
        _stage.Children.Remove(c.Layer);
        _list.RemoveAt(_sel); _wins.RemoveAt(_sel);
        if (_wins.Count == 0) { Close2(); return; }
        _sel %= _wins.Count;
        _target = _sel; _t = _sel;
        Caption();
        Run();
    }

    // ===== Building the cards =====

    void Build()
    {
        _stage.Children.Clear();
        _list.Clear();
        foreach (var w in _wins)
        {
            var ph = Placeholder(w);
            if (_style == "polaroid") ph = Polaroid(ph, w.Title);
            var face = new ImageBrush(ph) { Stretch = Stretch.Fill };
            var glowBrush = new ImageBrush(Ring) { Stretch = Stretch.Fill, Opacity = 0 };
            var c = new Card
            {
                Win = w, Face = face, GlowBrush = glowBrush,
                Model = new GeometryModel3D(Quad(), new DiffuseMaterial(face)) { BackMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1C))) },
                Glow = new GeometryModel3D(Quad(), new DiffuseMaterial(glowBrush)),
                Aspect = (double)ph.PixelHeight / ph.PixelWidth,
            };
            if (Native.GetWindowRect(w.Handle, out var r) && !ShellWindows.IsIconic(w.Handle)) { c.PicW = Math.Max(200, r.Right - r.Left); c.PicH = Math.Max(150, r.Bottom - r.Top); }
            var g = new Transform3DGroup { Children = { c.Size, new RotateTransform3D(c.Rz), new RotateTransform3D(c.Rx), new RotateTransform3D(c.Ry), c.Move } };
            c.Model.Transform = g;
            // The outline sits a little behind the card: two layers at the same depth flicker in stripes as they turn.
            c.Glow.Transform = new Transform3DGroup { Children = { c.Edge, new TranslateTransform3D(0, 0, -20), g } };
            _list.Add(c);
        }
        // Each card on its own 3D layer, the layers stacked back to front: cards passing each other never fight over
        // which is in front pixel by pixel (that showed as flickering stripes, like an old TV).
        foreach (var c in _list)
        {
            var group = new Model3DGroup();
            group.Children.Add(new AmbientLight(Colors.White));
            if (_style == "spotlight") group.Children.Add(c.Glow);
            group.Children.Add(c.Model);
            c.Layer = new Viewport3D { ClipToBounds = false, IsHitTestVisible = true };
            c.Layer.Children.Add(new ModelVisual3D { Content = group });
            Place(c);
            _stage.Children.Add(c.Layer);
        }
        Caption();
        // Pictures on their own thread (they need drawing too), the chosen window first; the chosen one keeps refreshing.
        _work?.Cancel();
        var cts = _work = new CancellationTokenSource();
        var handles = _wins.Select(x => (x.Handle, x.Title)).ToList();
        int first = _sel;
        string style = _style;
        var th = new Thread(() =>
        {
            var have = new Dictionary<IntPtr, BitmapSource>();
            void One(IntPtr h, string title)
            {
                var b = Pictures.Get(h);
                if (b == null || (have.TryGetValue(h, out var old) && old == b)) return;
                have[h] = b;
                var tex = style == "polaroid" ? Polaroid(b, title) : Rounded(b);
                double pw = b.PixelWidth, phh = b.PixelHeight;
                Dispatcher.BeginInvoke(() => SetPicture(h, tex, pw, phh));
            }
            try
            {
                foreach (int i in Enumerable.Range(0, handles.Count).OrderBy(i => i == first ? 0 : 1))
                {
                    if (cts.IsCancellationRequested) return;
                    One(handles[i].Handle, handles[i].Title);
                }
                while (!cts.Token.WaitHandle.WaitOne(400))
                {
                    IntPtr h = IntPtr.Zero;
                    Dispatcher.Invoke(() => h = Chosen);
                    var t = handles.FirstOrDefault(x => x.Handle == h);
                    if (h != IntPtr.Zero) One(h, t.Title ?? "");
                }
            }
            catch { }
        }) { IsBackground = true, Name = "PCC Alt+Tab pictures" };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }

    void SetPicture(IntPtr h, BitmapSource tex, double w, double hh)
    {
        var c = _list.FirstOrDefault(x => x.Win.Handle == h);
        if (c == null || c.Shown == tex) return;
        c.Shown = tex;
        c.Face.ImageSource = tex;
        c.Aspect = Math.Clamp((double)tex.PixelHeight / tex.PixelWidth, 0.4, 1.4);
        if (ShellWindows.IsIconic(h)) { c.PicW = 1280; c.PicH = 1280 * hh / Math.Max(1, w); }
        if (!_running) Layout();
    }

    // A card's layer: the whole screen (a little taller, so the camera's centre is 40% down), with the shared camera.
    void Place(Card c)
    {
        if (c.Layer == null) return;
        c.Layer.Camera = new PerspectiveCamera(new Point3D(_camX, _camY, _camZ), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), _fov)
        {
            // A tight near/far range: with the default (0.125 to infinity) the depth test was too coarse at this distance,
            // and the card and its outline flickered through each other in stripes.
            NearPlaneDistance = _camZ * 0.3, FarPlaneDistance = _camZ * 4,
        };
        c.Layer.Width = _W; c.Layer.Height = _H * 1.2;
        Canvas.SetTop(c.Layer, -_H * 0.2);
    }

    // The screen right now, for the dimmed background.
    static BitmapSource? ScreenPicture(Native.RECT b)
    {
        int w = b.Right - b.Left, h = b.Bottom - b.Top;
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(dc, bmp);
        try
        {
            if (!BitBlt(dc, 0, 0, w, h, screen, b.Left, b.Top, 0x00CC0020)) return null;
            var src = Pictures.Solid(Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
            src.Freeze();
            return src;
        }
        catch { return null; }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
    }
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint op);

    // Rounded corners baked into the picture.
    static BitmapSource Rounded(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double r = Math.Max(8, w / 40.0);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), r, r));
            dc.DrawImage(b, new Rect(0, 0, w, h));
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 2), new Rect(1, 1, w - 2, h - 2), r, r);
        }
        var rt = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        rt.Freeze();
        return rt;
    }

    // Polaroids: the picture in a white instant-photo frame, its name handwritten on the wide bottom strip.
    static BitmapSource Polaroid(BitmapSource b, string title)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        int side = Math.Max(14, w / 22), bottom = Math.Max(60, w / 6);
        int W = w + side * 2, H = h + side + bottom;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xF7, 0xF4, 0xEC)), null, new Rect(0, 0, W, H), 6, 6);
            dc.DrawImage(b, new Rect(side, side, w, h));
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 1), new Rect(side, side, w, h));
            var t = new FormattedText(title, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Ink Free, Segoe Print, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                bottom * 0.36, new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x33)), 1) { MaxTextWidth = W - side * 4, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(t, new Point((W - t.Width) / 2, h + side + (bottom - t.Height) / 2));
        }
        var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        rt.Freeze();
        return rt;
    }

    // No picture yet (or ever, for a minimised window never seen): the app's icon on a dark card.
    static BitmapSource Placeholder(OpenWindow w)
    {
        string key = w.ExePath != "" ? w.ExePath : w.AppId;
        lock (Placeholders) if (Placeholders.TryGetValue(key + "|" + w.Title, out var hit)) return hit;
        var made = MakePlaceholder(w);
        lock (Placeholders) Placeholders[key + "|" + w.Title] = made;
        return made;
    }

    static BitmapSource MakePlaceholder(OpenWindow w)
    {
        const int W = 640, H = 400;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1F)), new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 2), new Rect(1, 1, W - 2, H - 2), 18, 18);
            var icon = ShellWindows.Icon(w.ExePath != "" ? w.ExePath : w.AppId, 128);
            if (icon != null) dc.DrawImage(icon, new Rect((W - 112) / 2.0, (H - 112) / 2.0 - 14, 112, 112));
            var t = new FormattedText(w.Title, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 22, new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), 1) { MaxTextWidth = W - 60, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(t, new Point((W - t.Width) / 2, H / 2.0 + 62));
        }
        var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        rt.Freeze();
        return rt;
    }

    // The chosen card's edge: a thin rounded outline in the accent colour (drawn once, stretched to each card).
    static BitmapSource? _ring;
    static Color _ringFor;
    static BitmapSource Ring { get { if (_ring == null || _ringFor != Accent) { _ringFor = Accent; _ring = MakeRing(); } return _ring; } }
    static BitmapSource MakeRing()
    {
        const int W = 800, H = 500;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Accent), 7), new Rect(4, 4, W - 8, H - 8), 22, 22);
        var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rt.Render(dv);
        rt.Freeze();
        return rt;
    }

    static MeshGeometry3D Quad()
    {
        var m = new MeshGeometry3D
        {
            Positions = [new Point3D(-0.5, -0.5, 0), new Point3D(0.5, -0.5, 0), new Point3D(0.5, 0.5, 0), new Point3D(-0.5, 0.5, 0)],
            TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)],
            TriangleIndices = [0, 1, 2, 0, 2, 3],
        };
        return m;
    }


    void Caption()
    {
        if (_wins.Count == 0) return;
        var w = _wins[_sel];
        _title.Text = w.Title;
        _icon.Source = ShellWindows.Icon(w.ExePath != "" ? w.ExePath : w.AppId, 48);
    }

    // ===== Moving =====

    void Frame(object? s, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds, raw = now - _lastT, dt = Math.Min(0.05, raw);
        if (_lastT > 0) { _frames++; _worst = Math.Max(_worst, raw); }
        _lastT = now;
        _t += (_target - _t) * (1 - Math.Exp(-dt * 12));
        bool still = Math.Abs(_target - _t) < 0.0015;
        if (still) _t = _target;
        Layout();
        if (still) { Rest(); if (_worst > 0.05) _log.Info("alttab", $"a slow move: {_frames} frames, longest gap {_worst * 1000:0} ms"); LastMove = $"{_frames} frames, longest gap {_worst * 1000:0} ms"; _frames = 0; _worst = 0; }   // nothing moving: stop drawing frames
    }

    void Layout()
    {
        int n = _list.Count;
        if (n == 0) return;
        double U = _W / 5.85;   // PCC's own styles are laid out in card units; one unit in screen pixels on the front plane
        for (int i = 0; i < n; i++)
        {
            var c = _list[i];
            double d = i - _t, op = 1, glow = 0;
            c.Rz.Angle = 0; c.Rx.Angle = 0; c.Ry.Angle = 0;
            switch (_style)
            {
                case "ring":
                {
                    // NotchPixel's ring (core Yw): a wide oval, cards keep their windows' shape and turn at most 26°.
                    double a = n > 1 ? 2 * Math.PI * d / n : 0, sin = Math.Sin(a), cos = Math.Cos(a);
                    double k = Math.Min(1, Math.Min(0.34 * _W / c.PicW, 0.44 * _H / c.PicH));
                    double depth = _W * 0.5 * (1 - cos);
                    c.Size.ScaleX = c.PicW * k; c.Size.ScaleY = c.PicW * k * c.Aspect;
                    c.Ry.Angle = sin * 26;
                    c.Move.OffsetX = _W * (0.5 + 0.37 * sin); c.Move.OffsetY = -(_H * 0.52 - depth * 0.2); c.Move.OffsetZ = -depth;
                    op = 0.4 + 0.6 * (1 + cos) / 2;
                    c.Depth = -depth;
                    break;
                }
                case "polaroid":
                {
                    // Scattered on a table (the same spots every time), tilted a little; the chosen one picked up and straightened.
                    const double cw = 1.9;
                    int cols = (int)Math.Ceiling(Math.Sqrt(n * 1.6)), rows = (int)Math.Ceiling(n / (double)cols);
                    double jx = (Hash(i, 1) - 0.5) * 0.5, jy = (Hash(i, 2) - 0.5) * 0.4, tilt = (Hash(i, 3) - 0.5) * 18;
                    double tx = (i % cols - (cols - 1) / 2.0) * 1.75 + jx, ty = ((rows - 1) / 2.0 - i / cols) * 1.45 + jy;
                    double up = Math.Max(0, 1 - Math.Abs(d));
                    up = up * up * (3 - 2 * up);
                    double size = 0.6 + 0.32 * up;
                    c.Size.ScaleX = cw * size * U; c.Size.ScaleY = cw * c.Aspect * size * U;
                    c.Rz.Angle = tilt * (1 - up);
                    c.Rx.Angle = -16 * (1 - up);
                    c.Move.OffsetX = _W / 2 + tx * (1 - up) * U; c.Move.OffsetY = -_H / 2 + (ty * (1 - up) + 0.1 * up) * U; c.Move.OffsetZ = (-0.6 + 1.3 * up + Hash(i, 4) * 0.05) * U;
                    op = 0.55 + 0.45 * up;
                    c.Depth = up + Hash(i, 4) * 0.01;
                    break;
                }
                default:   // Spotlight: the chosen one centre stage, the others waiting in the dark either side
                {
                    const double cw = 1.9;
                    double ad = Math.Abs(d), sgn = Math.Sign(d), near = Math.Min(ad, 1);
                    c.Size.ScaleX = cw * U; c.Size.ScaleY = cw * c.Aspect * U;
                    c.Ry.Angle = -sgn * 34 * near;
                    c.Move.OffsetX = _W / 2 + sgn * (near * 2.55 + Math.Max(0, ad - 1) * 1.25) * U;
                    c.Move.OffsetY = -_H / 2;
                    c.Move.OffsetZ = (0.5 - near * 1.5 - Math.Max(0, ad - 1) * 0.35) * U;
                    op = ad > 5.5 ? 0 : 1 - 0.68 * near;
                    glow = 1 - near;
                    c.Depth = -ad;
                    break;
                }
            }
            c.Face.Opacity = op;
            // A thin accent edge just behind the chosen card (Spotlight only; NotchPixel's ring has none).
            c.GlowBrush.Opacity = glow * op;
            double edge = 0.045 * U;
            c.Edge.ScaleX = 1 + edge / Math.Max(1, c.Size.ScaleX); c.Edge.ScaleY = 1 + edge / Math.Max(1, c.Size.ScaleY); c.Edge.CenterZ = 0;
        }
        // Draw far cards first, so the faded ones behind don't cover the near ones (only re-ordered when the order changes).
        var order = _list.OrderBy(x => x.Depth).ToList();
        for (int i = 0; i < order.Count; i++) if (order[i].Layer is Viewport3D v && Panel.GetZIndex(v) != i) Panel.SetZIndex(v, i);
    }

    static double Hash(int i, int salt) { uint h = (uint)(i * 374761393 + salt * 668265263); h = (h ^ (h >> 13)) * 1274126177; return (h ^ (h >> 16)) % 1000 / 1000.0; }

    void OnClick(object s, MouseButtonEventArgs e)
    {
        Card? c = null;
        foreach (var x in _list.Where(x => x.Layer != null).OrderByDescending(x => Panel.GetZIndex(x.Layer!)))
            if (VisualTreeHelper.HitTest(x.Layer!, e.GetPosition(x.Layer!)) is RayMeshGeometry3DHitTestResult) { c = x; break; }
        if (c == null) return;
        _sel = _list.IndexOf(c);
        Picked?.Invoke(c.Win.Handle);
    }

    public string Describe() => !IsVisible ? $"closed (last {_style}, {_wins.Count} windows, last move: {LastMove})" : $"open {_style} chosen={_sel}:{(_wins.Count > 0 ? _wins[_sel].Title : "")} of {_wins.Count} t={_t:0.00} drawing={_running} last move: {LastMove}";
}
