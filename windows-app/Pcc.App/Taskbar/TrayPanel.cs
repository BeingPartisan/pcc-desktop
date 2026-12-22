// The tray icons behind the bar's arrow: a small rounded dark panel above it (the previews' look), icons in a
// grid of 32 px cells (16 px icons, up to 6 a row), the pointed-at icon's name along the bottom.
// Left or right click goes to the icon's app, which then shows its own window or menu.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pcc.App.Platform;

namespace Pcc.App.Taskbar;

internal sealed class TrayPanel : Window
{
    const double Cell = 32, Pad = 8, Foot = 26;
    const int PerRow = 6;

    readonly View _view;
    IntPtr _hwnd;
    double _k = 1;
    List<TrayItem> _items = [];
    public bool Open => IsVisible;
    public bool PointerInside => _view.IsMouseOver;

    /// <summary>An icon was clicked: which, with which button, and where it is on screen (pixels).</summary>
    public event Action<TrayItem, MouseButton, Rect>? Clicked;

    public TrayPanel()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "PCC tray icons";
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
        _view = new View(this);
        Content = _view;
        Width = 10; Height = 10; Left = -10000; Top = -10000;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, 0);
        };
    }

    Size PanelSize()
    {
        int n = Math.Max(1, _items.Count), cols = Math.Min(PerRow, n), rows = (n + PerRow - 1) / PerRow;
        return new Size(Math.Max(Pad * 2 + cols * Cell, 140), Pad * 2 + rows * Cell + Foot);
    }

    /// <summary>Opens above the arrow (its middle and the bar's top, in screen pixels).</summary>
    public void ShowAt(List<TrayItem> items, double anchorX, double barTop)
    {
        var m = PreviewWindow.ScreenAt(anchorX, barTop - 1);
        if (m == null) return;
        if (!IsVisible) Show();
        _k = m.Scale;
        _items = items;
        var size = PanelSize();
        int pw = (int)Math.Ceiling(size.Width * _k), ph = (int)Math.Ceiling(size.Height * _k);
        int px = (int)Math.Clamp(anchorX - pw / 2.0, m.Bounds.Left + 8 * _k, m.Bounds.Right - 8 * _k - pw);
        int py = (int)Math.Round(barTop - 8 * _k) - ph;
        Width = pw / _k; Height = ph / _k;
        if (_hwnd != IntPtr.Zero) Monitors.SetWindowPos(_hwnd, new IntPtr(-1), px, py, pw, ph, Monitors.SWP_NOACTIVATE | Monitors.SWP_SHOWWINDOW);
        _view.InvalidateVisual();
        Shown?.Invoke($"panel {px},{py} {pw}x{ph} hwnd={_hwnd}");
    }
    public event Action<string>? Shown;

    /// <summary>The icons changed while open.</summary>
    public void Update(List<TrayItem> items)
    {
        if (!IsVisible) return;
        if (items.Count == 0) { HideNow(); return; }
        _items = items;
        var size = PanelSize();
        if (_hwnd != IntPtr.Zero && Native.GetWindowRect(_hwnd, out var r))
        {
            int pw = (int)Math.Ceiling(size.Width * _k), ph = (int)Math.Ceiling(size.Height * _k);
            if (pw != r.Right - r.Left || ph != r.Bottom - r.Top)
            {
                Width = pw / _k; Height = ph / _k;
                Monitors.SetWindowPos(_hwnd, new IntPtr(-1), r.Left + (r.Right - r.Left - pw) / 2, r.Bottom - ph, pw, ph, Monitors.SWP_NOACTIVATE);
            }
        }
        _view.InvalidateVisual();
    }

    public void HideNow() { if (IsVisible) { Hide(); Shown?.Invoke("panel closed"); } _view.Hot = -1; }

    Rect CellRect(int i) => new(Pad + (i % PerRow) * Cell + Math.Max(0, (PanelSize().Width - Pad * 2 - Math.Min(PerRow, _items.Count) * Cell) / 2), Pad + (i / PerRow) * Cell, Cell, Cell);

    sealed class View : FrameworkElement
    {
        readonly TrayPanel _w;
        public int Hot = -1, Pressed = -1;
        static readonly Brush Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C)));
        static readonly Pen Edge = FrozenPen(Color.FromArgb(30, 255, 255, 255));
        static readonly Brush HotFill = Frozen(new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)));
        static readonly Brush PressFill = Frozen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)));
        static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Color c) { var p = new Pen(new SolidColorBrush(c), 1); p.Freeze(); return p; }

        public View(TrayPanel w) { _w = w; }

        int At(Point p) { for (int i = 0; i < _w._items.Count; i++) if (_w.CellRect(i).Contains(p)) return i; return -1; }

        protected override void OnRender(DrawingContext dc)
        {
            var size = _w.PanelSize();
            var panel = new Rect(size);
            dc.DrawRoundedRectangle(Fill, null, panel, 16, 16);
            dc.DrawRoundedRectangle(null, Edge, new Rect(0.5, 0.5, panel.Width - 1, panel.Height - 1), 15.5, 15.5);
            for (int i = 0; i < _w._items.Count; i++)
            {
                var c = _w.CellRect(i);
                if (i == Pressed || i == Hot) dc.DrawRoundedRectangle(i == Pressed ? PressFill : HotFill, null, new Rect(c.X + 2, c.Y + 2, c.Width - 4, c.Height - 4), 8, 8);
                var icon = _w._items[i].Icon;
                if (icon != null) dc.DrawImage(icon, new Rect(c.X + 8, c.Y + 8, 16, 16));
            }
            string foot = Hot >= 0 && Hot < _w._items.Count ? _w._items[Hot].Title : "Tray icons";
            var t = new FormattedText(foot, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(_w.FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), 11.5, Dim, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(10, size.Width - 24), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(t, new Point((size.Width - t.Width) / 2, size.Height - Pad - Foot + (Foot - t.Height) / 2));
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters h) => new Rect(_w.PanelSize()).Contains(h.HitPoint) ? new PointHitTestResult(this, h.HitPoint) : null;

        protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.GetPosition(this)); if (i != Hot) { Hot = i; InvalidateVisual(); } }
        protected override void OnMouseLeave(MouseEventArgs e) { Hot = -1; Pressed = -1; InvalidateVisual(); }
        protected override void OnMouseDown(MouseButtonEventArgs e) { Pressed = At(e.GetPosition(this)); InvalidateVisual(); e.Handled = true; }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            int i = At(e.GetPosition(this));
            bool same = i >= 0 && i == Pressed;
            Pressed = -1; InvalidateVisual();
            if (!same || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            e.Handled = true;
            var c = _w.CellRect(i);
            Rect screen = Rect.Empty;
            if (Native.GetWindowRect(_w._hwnd, out var r)) screen = new Rect(r.Left + c.X * _w._k, r.Top + c.Y * _w._k, c.Width * _w._k, c.Height * _w._k);
            var item = _w._items[i];
            _w.HideNow();
            _w.Clicked?.Invoke(item, e.ChangedButton, screen);
        }
    }
}
