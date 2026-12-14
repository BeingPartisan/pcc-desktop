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
            BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            double s = Math.Min(1, 720.0 / src.PixelWidth);
            if (s < 1) src = new TransformedBitmap(src, new ScaleTransform(s, s));
            var done = new WriteableBitmap(src);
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
            var full = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            // Just the visible window (without its invisible resize border).
            int cx = Math.Max(0, fr.Left - wr.Left), cy = Math.Max(0, fr.Top - wr.Top);
            int cw = Math.Min(w - cx, fr.Right - fr.Left), ch = Math.Min(hh - cy, fr.Bottom - fr.Top);
            BitmapSource src = cw > 20 && ch > 20 ? new CroppedBitmap(full, new Int32Rect(cx, cy, cw, ch)) : full;
            if (Blank(src)) return null;
            double s = Math.Min(1, 720.0 / src.PixelWidth);
            if (s < 1) src = new TransformedBitmap(src, new ScaleTransform(s, s));
            var done = new WriteableBitmap(src);   // its own copy, so the drawing above can go
            done.Freeze();
            return done;
        }
        catch { return null; }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); }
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
internal sealed class Switcher : Window
{
    readonly Log _log;
    readonly Viewport3D _3d = new() { ClipToBounds = false };
    readonly Model3DGroup _cards = new();
    readonly TextBlock _title = new() { FontSize = 15, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 700, VerticalAlignment = VerticalAlignment.Center };
    readonly Image _icon = new() { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) };
    readonly Border _veil;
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
    DateTime _last = DateTime.Now, _openedAt;
    bool _shown;
    readonly DispatcherTimer _showSoon;
    CancellationTokenSource? _work;
    static Color Accent => PccMenu.Accent;   // PCC's accent colour

    public event Action<IntPtr>? Picked;
    public IntPtr Chosen => _sel >= 0 && _sel < _wins.Count ? _wins[_sel].Handle : IntPtr.Zero;

    sealed class Card
    {
        public required OpenWindow Win;
        public required GeometryModel3D Model;
        public required ImageBrush Face;
        public required GeometryModel3D Glow;
        public required ImageBrush GlowBrush;
        public double Aspect = 0.62;
        public double Depth;
    }

    public Switcher(Log log)
    {
        _log = log;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Title = "PCC Alt+Tab";
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
        Width = 10; Height = 10; Left = -10000; Top = -10000;

        _3d.Camera = new PerspectiveCamera(new Point3D(0, 0.6, 8.6), new Vector3D(0, -0.07, -1), new Vector3D(0, 1, 0), 38);
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.White));
        scene.Children.Add(_cards);
        _3d.Children.Add(new ModelVisual3D { Content = scene });

        var caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _icon, _title } };
        var pill = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 0x14, 0x14, 0x16)), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 8, 18, 8), Child = caption, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 90) };
        _veil = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Opacity = 0 };
        // Spotlight's light: a soft beam from the top and a pool on the floor, in the accent colour.
        _beam = new System.Windows.Shapes.Polygon
        {
            Points = [new Point(0.44, 0), new Point(0.56, 0), new Point(1, 1), new Point(0, 1)], Stretch = Stretch.Fill,
            Width = 980, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(Color.FromArgb(70, Accent.R, Accent.G, Accent.B), Color.FromArgb(14, Accent.R, Accent.G, Accent.B), 90),
            RenderTransformOrigin = new Point(0.5, 0), RenderTransform = _beamTurn, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 30 },
        };
        _pool = new System.Windows.Shapes.Ellipse
        {
            Width = 1000, Height = 170, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            Fill = new RadialGradientBrush(Color.FromArgb(95, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B)),
        };
        _root = new Grid { Children = { _veil, _beam, _pool, _3d, pill }, Opacity = 0 };
        Content = _root;
        PccMenu.Crisp(_root);
        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0); };
        _3d.MouseLeftButtonUp += OnClick;
        _showSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _showSoon.Tick += (_, _) => { _showSoon.Stop(); Reveal(); };
    }

    public void Open(List<OpenWindow> wins, int dir, string style)
    {
        _wins = wins;
        _style = style is "polaroid" or "spotlight" ? style : "ring";
        _sel = wins.Count > 1 ? (dir > 0 ? 1 : wins.Count - 1) : 0;
        _t = 0; _target = _sel;
        if (_style == "ring" && dir < 0) _target = -1;
        _openedAt = DateTime.Now;
        Build();
        // A quick Alt+Tab tap switches straight away without flashing anything up.
        _shown = false;
        _showSoon.Start();
    }

    void Reveal()
    {
        if (_shown || _wins.Count == 0) return;
        _shown = true;
        var screens = Monitors.All();
        var m = screens.Count > 0 ? Monitors.ScreenOf(ShellWindows.GetForegroundWindow(), screens) : null;
        if (m == null) return;
        Show();
        int w = m.Bounds.Right - m.Bounds.Left, h = m.Bounds.Bottom - m.Bounds.Top;
        Width = w / m.Scale; Height = h / m.Scale;
        Monitors.SetWindowPos(_hwnd, new IntPtr(-1), m.Bounds.Left, m.Bounds.Top, w, h, Monitors.SWP_NOACTIVATE | Monitors.SWP_SHOWWINDOW);
        _root.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        _veil.Opacity = 1;
        bool stage = _style == "spotlight";
        _veil.Background = new SolidColorBrush(_style switch { "spotlight" => Color.FromArgb(215, 0, 0, 0), "polaroid" => Color.FromArgb(175, 0x1E, 0x16, 0x10), _ => Color.FromArgb(150, 0, 0, 0) });
        _beam.Visibility = _pool.Visibility = stage ? Visibility.Visible : Visibility.Collapsed;
        _beam.Height = Height * 0.72;
        _beam.Fill = new LinearGradientBrush(Color.FromArgb(70, Accent.R, Accent.G, Accent.B), Color.FromArgb(14, Accent.R, Accent.G, Accent.B), 90);
        _pool.Fill = new RadialGradientBrush(Color.FromArgb(95, Accent.R, Accent.G, Accent.B), Color.FromArgb(0, Accent.R, Accent.G, Accent.B));
        _pool.Margin = new Thickness(0, Height * 0.42, 0, 0);
        _last = DateTime.Now;
        CompositionTarget.Rendering -= Frame;
        CompositionTarget.Rendering += Frame;
        _log.Info("alttab", $"{_style}: {_wins.Count} windows");
    }

    public void Close2()
    {
        _showSoon.Stop();
        _work?.Cancel();
        CompositionTarget.Rendering -= Frame;
        if (IsVisible) Hide();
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
        _cards.Children.Remove(c.Glow); _cards.Children.Remove(c.Model);
        _list.RemoveAt(_sel); _wins.RemoveAt(_sel);
        if (_wins.Count == 0) { Close2(); return; }
        _sel %= _wins.Count;
        _target = _sel; _t = _sel;
        Caption();
    }

    // ===== Building the cards =====

    void Build()
    {
        _cards.Children.Clear();
        _list.Clear();
        foreach (var w in _wins)
        {
            var ph = _style == "polaroid" ? Polaroid(Placeholder(w), w.Title) : Placeholder(w);
            var face = new ImageBrush(ph) { Stretch = Stretch.Fill };
            var mesh = Quad();
            var model = new GeometryModel3D(mesh, new DiffuseMaterial(face)) { BackMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1C))) };
            var glowBrush = new ImageBrush(Ring) { Stretch = Stretch.Fill, Opacity = 0 };
            var glow = new GeometryModel3D(Quad(), new DiffuseMaterial(glowBrush));
            _list.Add(new Card { Win = w, Model = model, Face = face, Glow = glow, GlowBrush = glowBrush, Aspect = (double)ph.PixelHeight / ph.PixelWidth });
        }
        foreach (var c in _list) { _cards.Children.Add(c.Glow); _cards.Children.Add(c.Model); }
        Caption();
        Layout();
        // Pictures in the background: the chosen window first, then the rest; the chosen one keeps refreshing.
        _work?.Cancel();
        var cts = _work = new CancellationTokenSource();
        var handles = _wins.Select(x => x.Handle).ToList();
        int first = _sel;
        Task.Run(() =>
        {
            foreach (int i in Enumerable.Range(0, handles.Count).OrderBy(i => i == first ? 0 : 1))
            {
                if (cts.IsCancellationRequested) return;
                var b = Pictures.Get(handles[i]);
                if (b != null) Dispatcher.BeginInvoke(() => SetPicture(handles[i], b));
            }
            while (!cts.Token.WaitHandle.WaitOne(400))
            {
                IntPtr h = IntPtr.Zero;
                Dispatcher.Invoke(() => h = Chosen);
                if (h != IntPtr.Zero && Pictures.Get(h) is BitmapSource b) Dispatcher.BeginInvoke(() => SetPicture(h, b));
            }
        });
    }

    void SetPicture(IntPtr h, BitmapSource b)
    {
        var c = _list.FirstOrDefault(x => x.Win.Handle == h);
        if (c == null) return;
        var tex = _style == "polaroid" ? Polaroid(b, c.Win.Title) : Rounded(b);
        c.Face.ImageSource = tex;
        c.Aspect = Math.Clamp((double)tex.PixelHeight / tex.PixelWidth, 0.4, 1.4);
    }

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
        var now = DateTime.Now;
        double dt = Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now;
        _t += (_target - _t) * (1 - Math.Exp(-dt * 13));
        if (Math.Abs(_target - _t) < 0.001) _t = _target;
        Layout();
    }

    void Layout()
    {
        int n = _list.Count;
        if (n == 0) return;
        const double cw = 1.9;   // card width
        double ringR = Math.Max(2.8, n * cw * 1.15 / (2 * Math.PI));
        for (int i = 0; i < n; i++)
        {
            var c = _list[i];
            double ch = cw * c.Aspect;
            double d = i - _t;
            var g = new Transform3DGroup();
            g.Children.Add(new ScaleTransform3D(cw, ch, 1));
            double op = 1, glow = 0;
            switch (_style)
            {
                case "ring":
                {
                    double a = 2 * Math.PI * d / n;
                    g.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), a * 180 / Math.PI)));
                    g.Children.Add(new TranslateTransform3D(ringR * Math.Sin(a), 0, ringR * Math.Cos(a) - ringR));
                    double front = (Math.Cos(a) + 1) / 2;
                    op = 0.25 + 0.75 * Math.Pow(front, 1.6);
                    glow = Math.Max(0, 1 - Math.Abs(Wrap(d, n)) * 2);
                    c.Depth = Math.Cos(a);
                    break;
                }
                case "polaroid":
                {
                    // Scattered on a table (the same spots every time), tilted a little; the chosen one picked up and straightened.
                    int cols = (int)Math.Ceiling(Math.Sqrt(n * 1.6));
                    int rows = (int)Math.Ceiling(n / (double)cols);
                    double jx = (Hash(i, 1) - 0.5) * 0.5, jy = (Hash(i, 2) - 0.5) * 0.4, tilt = (Hash(i, 3) - 0.5) * 18;
                    double tx = (i % cols - (cols - 1) / 2.0) * 1.75 + jx, ty = ((rows - 1) / 2.0 - i / cols) * 1.45 + jy;
                    double up = Math.Max(0, 1 - Math.Abs(d));
                    up = up * up * (3 - 2 * up);
                    double size = 0.6 + 0.32 * up;
                    g.Children.Clear();
                    g.Children.Add(new ScaleTransform3D(cw * size, ch * size, 1));
                    g.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), tilt * (1 - up))));
                    g.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -16 * (1 - up))));
                    g.Children.Add(new TranslateTransform3D(tx * (1 - up), ty * (1 - up) + 0.1 * up, -0.6 + 1.3 * up + Hash(i, 4) * 0.05));
                    op = 0.55 + 0.45 * up;
                    glow = 0;
                    c.Depth = up + Hash(i, 4) * 0.01;
                    break;
                }
                default:   // Spotlight: the chosen one centre stage, the others waiting in the dark either side
                {
                    double ad = Math.Abs(d), sgn = Math.Sign(d);
                    double near = Math.Min(ad, 1);
                    double x = sgn * (near * 2.55 + Math.Max(0, ad - 1) * 1.25);
                    g.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), -sgn * 34 * near)));
                    g.Children.Add(new TranslateTransform3D(x, 0, 0.5 - near * 1.5 - Math.Max(0, ad - 1) * 0.35));
                    op = ad > 5.5 ? 0 : 1 - 0.68 * near;
                    glow = 1 - near;
                    c.Depth = -ad;
                    break;
                }
            }
            c.Model.Transform = g;
            c.Face.Opacity = op;
            // The chosen card gets an accent edge just behind it.
            var gg = new Transform3DGroup();
            gg.Children.Add(new ScaleTransform3D(1 + 0.045 / cw, 1 + 0.045 / ch, 1));
            gg.Children.Add(new TranslateTransform3D(0, 0, -0.01));
            foreach (var t in g.Children) gg.Children.Add(t);
            c.Glow.Transform = gg;
            c.GlowBrush.Opacity = glow * op;
        }
        // Draw far cards first, so the faded ones behind don't cover the near ones.
        var order = _list.OrderBy(x => x.Depth).ToList();
        bool changed = false;
        for (int i = 0; i < order.Count && !changed; i++) changed = _cards.Children.Count != order.Count * 2 || _cards.Children[i * 2 + 1] != order[i].Model;
        if (changed) { _cards.Children.Clear(); foreach (var c in order) { _cards.Children.Add(c.Glow); _cards.Children.Add(c.Model); } }
    }

    static double Hash(int i, int salt) { uint h = (uint)(i * 374761393 + salt * 668265263); h = (h ^ (h >> 13)) * 1274126177; return (h ^ (h >> 16)) % 1000 / 1000.0; }

    static double Wrap(double d, int n) { d %= n; if (d > n / 2.0) d -= n; if (d < -n / 2.0) d += n; return d; }

    void OnClick(object s, MouseButtonEventArgs e)
    {
        var hit = VisualTreeHelper.HitTest(_3d, e.GetPosition(_3d)) as RayMeshGeometry3DHitTestResult;
        var c = _list.FirstOrDefault(x => x.Model == hit?.ModelHit || x.Glow == hit?.ModelHit);
        if (c == null) return;
        _sel = _list.IndexOf(c);
        Picked?.Invoke(c.Win.Handle);
    }

    public string Describe() => !IsVisible ? $"closed (last {_style}, {_wins.Count} windows)" : $"open {_style} chosen={_sel}:{(_wins.Count > 0 ? _wins[_sel].Title : "")} of {_wins.Count} t={_t:0.00}";
}
