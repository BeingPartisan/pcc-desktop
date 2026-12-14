// PCC's taskbar, drawn to NotchPixel's spec (notchpixel-design-spec.md, section 8): a 46 px bar that
// fits its content and hangs from the bottom edge (Notch) or floats above it (Island). Left to right:
// Start, pinned and open apps, a divider, the tray arrow, quick settings, the clock, the bell and the
// show-desktop sliver. Apps swell under the pointer like a dock. Everything is drawn in one OnRender;
// the window spans the screen's width and is see-through (and click-through) outside the bar.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pcc.App.Platform;

namespace Pcc.App.Taskbar;

/// <summary>An app button: a pin, a running app, or both.</summary>
internal sealed class AppSlot
{
    public string Key = "";          // app id, or the program's path
    public string Name = "";
    public string Launch = "";       // what opens a new one: the pin's shortcut, an app id or the program
    public bool Pinned;
    public ImageSource? Icon;
    public List<OpenWindow> Windows = [];
}

internal sealed class TaskbarWindow : Window
{
    public const double BarH = 46, Room = 56, Pad = 10, Gap = 2, Flare = 11, Corner = 15;
    const double Reach = 105;   // how far the dock's swell spreads from the pointer

    readonly BarView _view;
    IntPtr _hwnd;
    public IntPtr Handle => _hwnd;
    int _placedW;
    /// <summary>The screen this bar is on (null: the main screen); extra screens' bars have no tray or quick settings.</summary>
    public string? ScreenKey;
    public bool Main => ScreenKey == null;
    public Monitor? Screen() { var all = Monitors.ForTaskbar(); return ScreenKey == null ? all.FirstOrDefault() : all.FirstOrDefault(m => m.Key == ScreenKey); }
    public bool Hovered { get; private set; }
    public DateTime LeftAt { get; private set; }

    internal void Resized() { var m = Screen(); if (m != null && Math.Abs(Math.Ceiling(_view.WantWidth * m.Scale) - _placedW) > 1) Place(); }

    public string Style { get => _view.Style; set { _view.Style = value; _view.InvalidateVisual(); } }
    public bool Dock { get => _view.Dock; set => _view.Dock = value; }
    public double DockSize { get => _view.DockSize; set => _view.DockSize = Math.Clamp(value, 1.1, 1.7); }
    public Color Accent { get => _view.Accent; set { _view.Accent = value; _view.InvalidateVisual(); } }

    public event Action<AppSlot, MouseButton>? AppClicked;
    public event Action<AppSlot>? AppMenu;
    /// <summary>An app was dragged to a new place: the apps in their new order.</summary>
    public event Action<List<AppSlot>>? AppsReordered;
    public event Action<string>? ButtonClicked;   // start, tray, quick, clock, bell, desktop
    /// <summary>A tray icon on the bar was clicked: which, with which button, where it is on screen (pixels).</summary>
    public event Action<TrayItem, MouseButton, Rect>? TrayClicked;
    public event Action<bool>? HoverChanged;
    /// <summary>The app under the pointer changed (null = none): its middle and the bar's top, in screen pixels.</summary>
    public event Action<AppSlot?, double, double>? AppHover;
    /// <summary>The previews are showing for this app: its name stays hidden.</summary>
    public string? PreviewFor { get => _view.PreviewFor; set { _view.PreviewFor = value; _view.InvalidateVisual(); } }

    public TaskbarWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "PCC taskbar";
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
        _view = new BarView(this);
        Content = _view;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0);
            Place();
        };
        _view.MouseLeave += (_, _) => { Hovered = false; LeftAt = DateTime.Now; HoverChanged?.Invoke(false); };
        _view.MouseEnter += (_, _) => { Hovered = true; HoverChanged?.Invoke(true); };
    }

    /// <summary>Across the bottom of the main screen.</summary>
    public void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var m = Screen();
        if (m == null) return;
        double k = m.Scale;
        var b = m.Bounds;
        // Only as wide as the bar plus room for the swell: a smaller see-through window redraws faster.
        int w = Math.Min(b.Right - b.Left, (int)Math.Ceiling(_view.WantWidth * k)), h = (int)Math.Round((BarH + Room + 8) * k);
        Width = w / k; Height = h / k;
        _placedW = w;
        Monitors.SetWindowPos(_hwnd, IntPtr.Zero, b.Left + (b.Right - b.Left - w) / 2, b.Bottom - h, w, h, Monitors.SWP_NOZORDER | Monitors.SWP_NOACTIVATE);
    }

    public void SetApps(List<AppSlot> apps) { _view.Apps = apps; _view.Relayout(); }
    public int AppCount => _view.Apps.Count;
    /// <summary>The tray icons: those marked OnBar sit on the bar; the arrow shows when any aren't (or there's no PCC tray).</summary>
    public void SetTray(List<TrayItem>? items) { _view.Tray = items; _view.Relayout(); }
    public void SetActive(IntPtr fg, HashSet<IntPtr> flashing) { _view.Front = fg; _view.Flashing = flashing; _view.InvalidateVisual(); }
    public void SetStatus(string wifi, string volume, string battery, int batteryPct, string tip)
    {
        if (_view.Wifi == wifi && _view.Volume == volume && _view.Battery == battery && _view.BatteryPct == batteryPct && _view.QuickTip == tip) return;
        _view.Wifi = wifi; _view.Volume = volume; _view.Battery = battery; _view.BatteryPct = batteryPct; _view.QuickTip = tip; _view.Relayout();
    }
    public void Tick() => _view.Relayout();

    /// <summary>Test command: pretend the pointer is over the Nth app (or nowhere).</summary>
    public void FakeHover(int? app) { _view.Fake(app); }
    /// <summary>Test command: hold the Nth app as if dragged over the Mth place (drop = let go there).</summary>
    public string FakeDrag(int from, int to, bool drop) => _view.FakeDrag(from, to, drop);

    /// <summary>Where the bar is heading: 0 = in place, 1 = tucked away below the screen edge. It slides there every frame.</summary>
    public double TuckTarget { get => _view.TuckTarget; set { if (_view.TuckTarget == value) return; _view.TuckTarget = value; _view.Animate(); } }
    public double Tuck => _view.Tuck;

    /// <summary>Where the bar is right now, in screen pixels (for "is the pointer on it?").</summary>
    public Rect BarOnScreen()
    {
        if (_hwnd == IntPtr.Zero) return Rect.Empty;
        Native.GetWindowRect(_hwnd, out var r);
        double k = (r.Right - r.Left) / Math.Max(1, ActualWidth);
        var bar = _view.BarRect;
        return new Rect(r.Left + bar.X * k, r.Top + (bar.Y - Room) * k, bar.Width * k, (bar.Height + Room) * k);
    }

    /// <summary>Where a button (start, tray, quick, clock...) is on screen, in screen pixels.</summary>
    public Rect? SlotOnScreen(string kind) => _view.SlotOnScreen(kind);

    internal void RaiseApp(AppSlot a, MouseButton b) => AppClicked?.Invoke(a, b);
    internal void RaiseMenu(AppSlot a) => AppMenu?.Invoke(a);
    internal void RaiseReorder(List<AppSlot> apps) => AppsReordered?.Invoke(apps);
    internal void RaiseButton(string id) => ButtonClicked?.Invoke(id);
    internal void RaiseTray(TrayItem t, MouseButton b, Rect at) => TrayClicked?.Invoke(t, b, at);

    // ===================================================================================

    sealed class BarView : FrameworkElement
    {
        readonly TaskbarWindow _w;
        public List<AppSlot> Apps = [];
        public List<TrayItem>? Tray;   // null: PCC isn't the tray (the arrow peeks at Windows' own)
        public IntPtr Front;
        public HashSet<IntPtr> Flashing = [];
        public string Style = "notch";
        public bool Dock = true;
        public double DockSize = 1.4;
        public Color Accent = Color.FromRgb(0x0A, 0x84, 0xFF);
        public string Wifi = "Wifi", Volume = "Volume2", Battery = "", QuickTip = "Wi-Fi, sound and battery";
        public int BatteryPct = -1;   // 0..100, or -1 with no battery
        public double Tuck, TuckTarget;
        public Rect BarRect;

        record Slot(string Kind, double Width, AppSlot? App = null, bool Swells = false, TrayItem? TrayIcon = null);
        readonly List<Slot> _slots = [];
        readonly List<(Rect rect, Slot slot, double scale)> _placed = [];

        Point? _pointer;          // the pointer, eased (NotchPixel: 1 - e^(-28 dt))
        double _peak;             // how swollen, 0..1 (eased 1 - e^(-14 dt))
        public double WantWidth = 800;
        FormattedText? _time, _date;
        Brush? _accentBrush;
        Color _accentFor;
        bool _animating;
        Slot? _hover, _pressed;
        string _tipFor = "";
        FormattedText? _tipText;
        static readonly Brush TipFill = Frozen(new SolidColorBrush(Color.FromRgb(28, 28, 30)));
        static readonly Brush TipInk = Frozen(new SolidColorBrush(Color.FromArgb(238, 255, 255, 255)));

        static readonly Brush Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C)));
        static readonly Pen Edge = FrozenPen(Color.FromArgb(30, 255, 255, 255), 1);
        static readonly Brush HoverFill = Frozen(new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)));
        static readonly Brush PressFill = Frozen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)));
        static readonly Brush Text1 = Frozen(new SolidColorBrush(Color.FromArgb(242, 255, 255, 255)));
        static readonly Brush BatGreen = Frozen(new SolidColorBrush(Color.FromRgb(0x4A, 0xDE, 0x80))), BatRed = Frozen(new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)));
        static readonly Brush Text2 = Frozen(new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)));
        static readonly Brush Running = Frozen(new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)));
        static readonly Brush Attention = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));
        static readonly Pen Divider = FrozenPen(Color.FromArgb(40, 255, 255, 255), 1);

        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Color c, double t) { var p = new Pen(new SolidColorBrush(c), t); p.Freeze(); return p; }

        public BarView(TaskbarWindow w)
        {
            _w = w;
        }

        // ===== Layout =====

        public void Relayout()
        {
            _slots.Clear();
            _slots.Add(new Slot("start", 42, Swells: true));
            foreach (var a in Apps) _slots.Add(new Slot("app", 42, a, true));
            _slots.Add(new Slot("divider", 11));
            if (_w.Main)
            {
                if (Tray != null) foreach (var t in Tray.Where(t => t.OnBar)) _slots.Add(new Slot("trayicon", 28, TrayIcon: t));
                if (Tray == null || Tray.Any(t => !t.OnBar)) _slots.Add(new Slot("tray", 24));
                int n = Battery == "" ? 2 : 3;
                double pctW = Battery != "" && BatteryPct >= 0 ? Measure(BatteryPct + "%", 12, FontWeights.SemiBold) + 5 : 0;
                _slots.Add(new Slot("quick", 24 + 16 * n + 8 * (n - 1) + pctW));
            }
            var (time, date) = ClockText();
            _slots.Add(new Slot("clock", Math.Max(Measure(time, 12.5, FontWeights.SemiBold), Measure(date, 11, FontWeights.Regular)) + 24));
            _slots.Add(new Slot("bell", 34));
            _slots.Add(new Slot("desktop", 12));
            if (_hover != null) _hover = _slots.FirstOrDefault(s => s.Kind == _hover.Kind && s.App?.Key == _hover.App?.Key && s.TrayIcon?.Key == _hover.TrayIcon?.Key);
            Slot? Again(Slot? old) => old == null ? null : _slots.FirstOrDefault(s => s.Kind == old.Kind && s.App?.Key == old.App?.Key && s.TrayIcon?.Key == old.TrayIcon?.Key);
            _dragging = Again(_dragging);
            _pressed = Again(_pressed);
            _time = Text(time, 12.5, FontWeights.SemiBold, Text1);
            _date = Text(date, 11, FontWeights.Regular, Text2);
            WantWidth = Pad * 2 + _slots.Sum(s => s.Width) + Gap * (_slots.Count - 1) + 2 * (Flare + 200);   // room for a long name (up to 396 wide) over the end apps
            _w.Resized();
            InvalidateVisual();
        }

        static (string time, string date) ClockText()
        {
            var now = DateTime.Now;
            return (now.ToString("t", CultureInfo.CurrentCulture), now.ToString("ddd d MMM", CultureInfo.CurrentCulture));
        }

        double Measure(string s, double size, FontWeight weight) => Text(s, size, weight, Text1).WidthIncludingTrailingWhitespace;

        FormattedText Text(string s, double size, FontWeight weight, Brush b) =>
            new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(_w.FontFamily, FontStyles.Normal, weight, FontStretches.Normal), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        // Positions every slot, with the dock's swell around the pointer; returns the bar's rectangle.
        Rect Arrange(out double bulge, out double bulgeX, out double bulgeR)
        {
            _placed.Clear();
            var order = DragOrder();
            double baseW = Pad * 2 + _slots.Sum(s => s.Width) + Gap * (_slots.Count - 1);
            double cx = ActualWidth / 2;
            double left0 = cx - baseW / 2;
            // The swell, worked out on where the slots would be without it.
            var scales = new double[_slots.Count];
            double x = left0 + Pad, extra = 0, maxS = 1;
            for (int i = 0; i < order.Count; i++)
            {
                var s = order[i];
                double c = x + s.Width / 2;
                double sc = 1;
                if (Dock && s.Swells && _dragging == null && _pointer is Point p && _peak > 0.001)
                {
                    double d = Math.Abs(p.X - c);
                    if (d < Reach) sc = 1 + (DockSize - 1) * 0.5 * (1 + Math.Cos(Math.PI * d / Reach)) * _peak;
                }
                scales[i] = sc;
                maxS = Math.Max(maxS, sc);
                extra += (sc - 1) * s.Width * 0.6;
                x += s.Width + Gap;
            }
            double width = baseW + extra;
            double bottom = ActualHeight - (Style == "island" ? 8 : 0) + Tuck * (BarH + 16);
            var bar = new Rect(cx - width / 2, bottom - BarH, width, BarH);
            x = bar.Left + Pad;
            for (int i = 0; i < order.Count; i++)
            {
                double w = order[i].Width + (scales[i] - 1) * order[i].Width * 0.6;
                _placed.Add((new Rect(x, bar.Top, w, BarH), order[i], scales[i]));
                x += w + Gap;
            }
            bulge = Dock ? 24 * (DockSize - 1) * _peak : 0;
            bulgeX = _pointer?.X ?? cx;
            bulgeR = Reach + extra / 2 + 30;
            return bar;
        }

        // ===== Dragging an app to a new place =====

        Slot? _dragging;
        double _downX, _dragX;
        int _dropAt = -1;   // where among the apps it would land

        // The slots with the dragged app moved to where it would drop: among its own kind (pins with pins).
        List<Slot> DragOrder()
        {
            if (_dragging == null) return _slots;
            var apps = _slots.Where(s => s.Kind == "app").ToList();
            int from = apps.IndexOf(_dragging);
            if (from < 0) return _slots;
            var others = apps.Where(s => s != _dragging).ToList();
            // Where the pointer is, measured on the bar laid out without the dragged app.
            double left = BarRect.Left + Pad + _slots[0].Width + Gap;
            int at = 0;
            for (int i = 0; i < others.Count; i++) { if (_dragX > left + (others[i].Width + Gap) / 2) at = i + 1; left += others[i].Width + Gap; }
            int pins = others.Count(s => s.App!.Pinned);
            at = _dragging.App!.Pinned ? Math.Min(at, pins) : Math.Max(at, pins);
            _dropAt = at;
            others.Insert(at, _dragging);
            var list = new List<Slot>(_slots.Count);
            int k = 0;
            foreach (var s in _slots) list.Add(s.Kind == "app" ? others[k++] : s);
            return list;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Animate();
            if (_pressed?.Kind != "app" || e.LeftButton != MouseButtonState.Pressed) return;
            double x = e.GetPosition(this).X;
            if (_dragging == null && Math.Abs(x - _downX) > 6) { _dragging = _pressed; _hover = null; }
            if (_dragging != null) { _dragX = x; InvalidateVisual(); }
        }

        // ===== Drawing =====

        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 10) return;
            var bar = Arrange(out var bulge, out var bx, out var br);
            BarRect = bar;
            var outline = DrawShape(dc, bar, bulge, bx, br);
            dc.PushClip(outline);   // grown icons stay inside the bar's (bulging) outline
            foreach (var (r, s, sc) in _placed)
            {
                bool swelling = Dock && s.Swells && _peak > 0.01;
                if ((s == _hover && !swelling) || s == _pressed)
                    dc.DrawRoundedRectangle(s == _pressed ? PressFill : HoverFill, null, new Rect(r.X + 1, r.Y + 6, Math.Max(0, r.Width - 2), r.Height - 12), 10, 10);
                double mid = r.Y + BarH / 2;
                switch (s.Kind)
                {
                    case "start": DrawStart(dc, r.X + r.Width / 2, mid - 2, sc); break;
                    case "app": if (s != _dragging) DrawApp(dc, r, s.App!, sc); break;
                    case "divider": dc.DrawLine(Divider, new Point(Math.Round(r.X + r.Width / 2) + 0.5, mid - 10), new Point(Math.Round(r.X + r.Width / 2) + 0.5, mid + 10)); break;
                    case "tray": DrawIcon(dc, "ChevronUp", r.X + r.Width / 2, mid, 14, Text2); break;
                    case "trayicon": if (s.TrayIcon!.Icon != null) dc.DrawImage(s.TrayIcon.Icon, new Rect(Math.Round(r.X + r.Width / 2 - 8), Math.Round(mid - 8), 16, 16)); break;
                    case "quick":
                        double ix = r.X + 12 + 8;
                        foreach (var ic in new[] { Wifi, Volume }) { DrawIcon(dc, ic, ix, mid, 16, Text1); ix += 24; }
                        if (Battery != "")
                        {
                            DrawIcon(dc, Battery, ix, mid, 16, Text1);
                            if (BatteryPct >= 0)
                            {
                                // The charge, filled inside the outline (red when low, green while charging), and the number beside it.
                                double k = 16 / 24.0, left = ix - 8 + 4.5 * k, top = mid - 8 + 8.5 * k, full = 11 * k;
                                var fill = Battery == "BatteryCharging" ? BatGreen : BatteryPct <= 20 ? BatRed : Text1;
                                if (Battery != "BatteryCharging") dc.DrawRoundedRectangle(fill, null, new Rect(left, top, Math.Max(1, full * BatteryPct / 100.0), 7 * k), 0.8, 0.8);
                                var t = Text(BatteryPct + "%", 12, FontWeights.SemiBold, Text1);
                                dc.DrawText(t, new Point(ix + 8 + 5, mid - t.Height / 2));
                            }
                        }
                        break;
                    case "clock":
                        if (_time != null && _date != null)
                        {
                            dc.DrawText(_time, new Point(r.X + (r.Width - _time.Width) / 2, mid - _time.Height + 1));
                            dc.DrawText(_date, new Point(r.X + (r.Width - _date.Width) / 2, mid + 0));
                        }
                        break;
                    case "bell": DrawIcon(dc, "Bell", r.X + r.Width / 2, mid, 16, Text1); break;
                    case "desktop": dc.DrawLine(Divider, new Point(r.X + 1.5, mid - 12), new Point(r.X + 1.5, mid + 12)); break;
                }
            }
            dc.Pop();
            if (_dragging != null)   // the dragged app follows the pointer, lifted a little
            {
                var r = _placed.FirstOrDefault(x => x.slot == _dragging).rect;
                DrawApp(dc, new Rect(_dragX - r.Width / 2, r.Y - 6, r.Width, r.Height), _dragging.App!, 1.1);
            }
            DrawTip(dc, bar.Top - bulge);
        }

        // The hovered thing's name: 8 px above the top of the (bulging) bar, a 28 px dark pill as wide as
        // the text + 24 (at most 396 wide, then "…"), kept 8 px inside the edges. As NotchPixel does it.
        void DrawTip(DrawingContext dc, double top)
        {
            if (_hover == null || _pressed != null || _dragging != null) return;
            if (_hover.Kind == "app" && _hover.App!.Key == PreviewFor) return;
            string text = TipText(_hover);
            if (text == "") return;
            if (_tipText == null || _tipFor != text)
            {
                _tipFor = text;
                _tipText = Text(text, 12, FontWeights.Medium, TipInk);
                _tipText.MaxTextWidth = 396;
                _tipText.MaxLineCount = 1;
                _tipText.Trimming = TextTrimming.CharacterEllipsis;
            }
            var r = _placed.FirstOrDefault(x => x.slot == _hover).rect;
            double w = Math.Min(396, _tipText.WidthIncludingTrailingWhitespace) + 24;
            double x = Math.Clamp(r.X + r.Width / 2 - w / 2, 8, Math.Max(8, ActualWidth - w - 8));
            var pill = new Rect(x, top - 8 - 28, w, 28);
            dc.DrawRoundedRectangle(TipFill, null, pill, 14, 14);
            dc.DrawText(_tipText, new Point(pill.X + 12, pill.Y + (28 - _tipText.Height) / 2));
        }

        Geometry DrawShape(DrawingContext dc, Rect bar, double bulge, double bx, double br)
        {
            double L = bar.Left, R = bar.Right, T = bar.Top, B = bar.Bottom;
            double Top(double x)
            {
                if (bulge <= 0) return T;
                double d = Math.Abs(x - bx);
                return d < br ? T - bulge * 0.5 * (1 + Math.Cos(Math.PI * d / br)) : T;
            }
            var outline = new StreamGeometry();
            var edge = new StreamGeometry();
            using (var g = outline.Open())
            using (var e = edge.Open())
            {
                void Body(StreamGeometryContext c, bool close, double r)
                {
                    if (Style == "island")
                    {
                        c.BeginFigure(new Point(L, B - r), true, close);
                        c.LineTo(new Point(L, T + r), true, false);
                    }
                    else
                    {
                        c.BeginFigure(new Point(L - Flare, B), true, close);
                        c.ArcTo(new Point(L, B - Flare), new Size(Flare, Flare), 0, false, SweepDirection.Counterclockwise, true, false);
                        c.LineTo(new Point(L, Top(L) + r), true, false);
                    }
                    c.ArcTo(new Point(L + r, Top(L + r)), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                    for (double x = L + r + 3; x < R - r; x += 3) c.LineTo(new Point(x, Top(x)), true, true);
                    c.LineTo(new Point(R - r, Top(R - r)), true, true);
                    c.ArcTo(new Point(R, Top(R) + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                    if (Style == "island")
                    {
                        c.LineTo(new Point(R, B - r), true, false);
                        c.ArcTo(new Point(R - r, B), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                        c.LineTo(new Point(L + r, B), true, false);
                        c.ArcTo(new Point(L, B - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                    }
                    else
                    {
                        c.LineTo(new Point(R, B - Flare), true, false);
                        c.ArcTo(new Point(R + Flare, B), new Size(Flare, Flare), 0, false, SweepDirection.Counterclockwise, true, false);
                    }
                }
                double rad = Style == "island" ? BarH / 2 : Corner;
                Body(g, true, rad);
                Body(e, false, rad);   // the hairline doesn't run along the screen edge
            }
            outline.Freeze(); edge.Freeze();
            dc.DrawGeometry(Fill, null, outline);
            if (Style != "island") dc.DrawRectangle(Fill, null, new Rect(L - Flare, B - 0.5, R - L + 2 * Flare, 3));   // no hairline gap at the screen edge
            dc.DrawGeometry(null, Edge, edge);
            return outline;
        }

        void DrawStart(DrawingContext dc, double cx, double cy, double sc)
        {
            double sq = 8 * sc, gap = 1.6 * sc, r = 1.4 * sc;
            double bottom = cy + 12, size = sq * 2 + gap;
            double top = bottom - size - (sc - 1) * 6, left = cx - size / 2;
            for (int i = 0; i < 4; i++)
                dc.DrawRoundedRectangle(Text1, null, new Rect(left + (i % 2) * (sq + gap), top + (i / 2) * (sq + gap), sq, sq), r, r);
        }

        void DrawApp(DrawingContext dc, Rect r, AppSlot a, double sc)
        {
            double size = 24 * sc;
            double cx = r.X + r.Width / 2, bottom = r.Y + BarH / 2 - 2 + 12;
            var box = new Rect(cx - size / 2, bottom - size, size, size);
            if (a.Icon != null) dc.DrawImage(a.Icon, box);
            else dc.DrawRoundedRectangle(Running, null, box, 6, 6);
            if (a.Windows.Count == 0) return;
            bool front = a.Windows.Any(w => w.Handle == Front);
            bool flash = !front && a.Windows.Any(w => Flashing.Contains(w.Handle));
            double pw = front ? 16 : 6;
            if (_accentBrush == null || _accentFor != Accent) { _accentBrush = new SolidColorBrush(Accent); _accentBrush.Freeze(); _accentFor = Accent; }
            var brush = flash ? Attention : front ? _accentBrush : Running;
            dc.DrawRoundedRectangle(brush, null, new Rect(cx - pw / 2, r.Bottom - 6.5 - 1.5, pw, 3), 1.5, 1.5);
            if (a.Windows.Count > 1)
            {
                // A small count at the icon's corner for an app with several windows.
                var t = Text(a.Windows.Count.ToString(), 9, FontWeights.SemiBold, Text1);
                var badge = new Rect(box.Right - 9, box.Bottom - 9, Math.Max(13, t.Width + 6), 13);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)), new Pen(Fill, 1.5), badge, 6.5, 6.5);
                dc.DrawText(t, new Point(badge.X + (badge.Width - t.Width) / 2, badge.Y + (badge.Height - t.Height) / 2));
            }
        }

        static readonly Dictionary<(string, Brush), Pen> Pens = new();
        static void DrawIcon(DrawingContext dc, string kind, double cx, double cy, double size, Brush b)
        {
            var g = Pcc.App.Island.Icon.Find(kind);
            if (g == null) return;
            if (!Pens.TryGetValue((kind, b), out var pen)) { pen = new Pen(b, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; pen.Freeze(); Pens[(kind, b)] = pen; }
            dc.PushTransform(new TranslateTransform(cx - size / 2, cy - size / 2));
            dc.PushTransform(new ScaleTransform(size / 24, size / 24));
            dc.DrawGeometry(null, pen, g);
            dc.Pop(); dc.Pop();
        }

        // ===== Pointer =====

        Slot? SlotAt(Point p)
        {
            if (!BarRect.Contains(p)) return null;
            foreach (var (r, s, _) in _placed) if (p.X >= r.Left - Gap / 2 && p.X < r.Right + Gap / 2) return s.Kind == "divider" ? null : s;
            return null;
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters h) =>
            BarRect.Contains(h.HitPoint) || (Dock && _peak > 0.05 && new Rect(BarRect.X, BarRect.Y - Room, BarRect.Width, Room).Contains(h.HitPoint) && SlotAt(new Point(h.HitPoint.X, BarRect.Y + 1)) != null)
                ? new PointHitTestResult(this, h.HitPoint) : null;

        protected override void OnMouseEnter(MouseEventArgs e) => Animate();
        protected override void OnMouseLeave(MouseEventArgs e) => Animate();

        // Where the pointer really is, in this element's units (null when it's off the window).
        public string? PreviewFor;
        public double? FakeX;   // test command: pretend the pointer is here
        Point? Cursor()
        {
            if (FakeX is double fx) return new Point(fx, BarRect.Top + 20);
            if (_w._hwnd == IntPtr.Zero || !Native.GetCursorPos(out var c) || !Native.GetWindowRect(_w._hwnd, out var r)) return null;
            double k = (r.Right - r.Left) / Math.Max(1, ActualWidth);
            var p = new Point((c.X - r.Left) / k, (c.Y - r.Top) / k);
            return p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y <= ActualHeight + 1 ? p : null;
        }

        bool Over(Point p) => p.X >= BarRect.Left - Flare && p.X <= BarRect.Right + Flare && p.Y >= BarRect.Top - (Dock ? 24 * (DockSize - 1) * _peak : 0) - 2;

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            _pressed = _hover;
            _downX = e.GetPosition(this).X;
            InvalidateVisual();
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            ReleaseMouseCapture();
            var s = _pressed;
            _pressed = null;
            if (_dragging != null)
            {
                var moved = DragOrder().Where(x => x.Kind == "app").Select(x => x.App!).ToList();
                _dragging = null;
                InvalidateVisual();
                e.Handled = true;
                if (!moved.SequenceEqual(Apps)) _w.RaiseReorder(moved);
                return;
            }
            InvalidateVisual();
            if (s == null || s != _hover) return;
            e.Handled = true;
            if (s.Kind == "app")
            {
                if (e.ChangedButton == MouseButton.Right) _w.RaiseMenu(s.App!);
                else _w.RaiseApp(s.App!, e.ChangedButton);
            }
            else if (s.Kind == "trayicon")
            {
                if (e.ChangedButton is MouseButton.Left or MouseButton.Right && Native.GetWindowRect(_w._hwnd, out var wr))
                {
                    var rc = _placed.FirstOrDefault(x => x.slot == s).rect;
                    double k = (wr.Right - wr.Left) / Math.Max(1, ActualWidth);
                    _w.RaiseTray(s.TrayIcon!, e.ChangedButton, new Rect(wr.Left + rc.X * k, wr.Top + rc.Y * k, rc.Width * k, rc.Height * k));
                }
            }
            else if (e.ChangedButton == MouseButton.Left) _w.RaiseButton(s.Kind);
        }

        void ShowTip() => InvalidateVisual();

        public Rect? SlotOnScreen(string kind)
        {
            var found = _placed.FirstOrDefault(x => x.slot.Kind == kind);
            if (found.slot == null || !Native.GetWindowRect(_w._hwnd, out var r)) return null;
            double k = (r.Right - r.Left) / Math.Max(1, ActualWidth);
            return new Rect(r.Left + found.rect.X * k, r.Top + found.rect.Y * k, found.rect.Width * k, found.rect.Height * k);
        }

        AppSlot? _reported;
        void ReportHover()
        {
            var app = _hover?.Kind == "app" ? _hover.App : null;
            if (app == null && _reported == null) return;
            if (app == null || !Native.GetWindowRect(_w._hwnd, out var r)) { _reported = null; _w.AppHover?.Invoke(null, 0, 0); return; }
            double k = (r.Right - r.Left) / Math.Max(1, ActualWidth);
            var rect = _placed.FirstOrDefault(x => x.slot == _hover).rect;
            double bump = Dock ? 24 * (DockSize - 1) * _peak : 0;
            _reported = app;
            _w.AppHover?.Invoke(app, r.Left + (rect.X + rect.Width / 2) * k, r.Top + (BarRect.Top - bump) * k);
        }

        string TipText(Slot s) => s.Kind switch
        {
            "app" => s.App!.Windows.Count == 1 ? s.App.Windows[0].Title : s.App.Name,
            "start" => "Start",
            "tray" => Tray == null ? "Tray icons (Windows' taskbar)" : "Show hidden icons",
            "trayicon" => s.TrayIcon!.Title,
            "quick" => QuickTip,
            "clock" => DateTime.Now.ToString("dddd d MMMM yyyy", CultureInfo.CurrentCulture),
            "bell" => "Notifications",
            "desktop" => "Show the desktop",
            _ => "",
        };

        // Every frame while the pointer is near: read it, ease the swell towards it (NotchPixel's
        // numbers), and redraw. Stops by itself once the pointer has gone and the swell has settled.
        public string FakeDrag(int from, int to, bool drop)
        {
            var apps = _placed.Where(x => x.slot.Kind == "app").ToList();
            if (from < 0 || from >= apps.Count || to < 0 || to >= apps.Count) return $"no such app ({apps.Count} placed)";
            if (_dragging == null) { _dragging = apps[from].slot; _dragX = apps[to].rect.X + apps[to].rect.Width / 2 + (to > from ? 4 : -4); }
            InvalidateVisual();
            if (!drop) return $"holding at {_dragX:0}, would drop at {_dropAt}";
            var moved = DragOrder().Where(x => x.Kind == "app").Select(x => x.App!).ToList();
            _dragging = null;
            InvalidateVisual();
            if (!moved.SequenceEqual(Apps)) _w.RaiseReorder(moved);
            return $"dropped at {_dropAt}: " + string.Join(", ", moved.Select(a => a.Name));
        }

        public void Fake(int? app)
        {
            var apps = _placed.Where(x => x.slot.Kind == "app").ToList();
            FakeX = app is int i && i >= 0 && i < apps.Count ? apps[i].rect.X + apps[i].rect.Width / 2 : null;
            Animate();
        }

        public void Animate()
        {
            if (_animating) return;
            _animating = true;
            _clock.Restart();
            CompositionTarget.Rendering += Step;
        }

        readonly System.Diagnostics.Stopwatch _clock = new();
        void Step(object? sender, EventArgs e)
        {
            double dt = Math.Clamp(_clock.Elapsed.TotalSeconds, 0.001, 0.05);
            _clock.Restart();
            var cur = Cursor();
            bool over = _pressed != null || (cur is Point c0 && Over(c0));
            if (over && cur is Point c)
            {
                _pointer = _pointer is Point p0 && _peak > 0.002 ? new Point(p0.X + (c.X - p0.X) * (1 - Math.Exp(-dt * 28)), c.Y) : c;
                var s = SlotAt(new Point(c.X, Math.Max(c.Y, BarRect.Top + 1)));
                if (s != _hover) { _hover = s; ShowTip(); }
            }
            else if (_hover != null) { _hover = null; InvalidateVisual(); }
            ReportHover();
            double target = over ? 1 : 0;
            _peak += (target - _peak) * (1 - Math.Exp(-dt * 14));
            if (Math.Abs(target - _peak) < 0.002) _peak = target;
            // Sliding away or back: quick out of the way, a touch quicker coming back.
            Tuck += (TuckTarget - Tuck) * (1 - Math.Exp(-dt * (TuckTarget < Tuck ? 16 : 11)));
            if (Math.Abs(TuckTarget - Tuck) < 0.002) Tuck = TuckTarget;
            InvalidateVisual();
            if (!over && _peak == 0 && Tuck == TuckTarget)
            {
                _pointer = null;
                CompositionTarget.Rendering -= Step;
                _animating = false;
            }
        }
    }
}
