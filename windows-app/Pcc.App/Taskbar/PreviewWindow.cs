// Live window previews above a taskbar app, from NotchPixel's layout (core/Y/Yv.cs) and look (clean/o/ov.cs):
// cards up to 220 wide (falling back to more rows, at most 3, when the screen is too narrow), card height
// 46 + (width - 16) x 0.5625, 8 px padding, 6 px gaps; each card has a 24 px header (16 px icon, title,
// 24 px close button that turns red) and the window's live picture (DWM thumbnail) fitted below.
// The panel is a rounded-16 dark card with a hairline, fading in while it rises 6 px.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Pcc.App.Platform;

namespace Pcc.App.Taskbar;

internal sealed class PreviewWindow : Window
{
    const double CardMax = 220, CardMin = 150, Pad = 8, GapC = 6, Header = 24, Close = 24, IconS = 16;

    sealed record Card(Rect Box, Rect Head, Rect Icon, Rect Title, Rect CloseBox, Rect Picture, OpenWindow Win, ImageSource? AppIcon);

    readonly View _view;
    IntPtr _hwnd;
    readonly List<(IntPtr thumb, OpenWindow win)> _thumbs = [];
    List<Card> _cards = [];
    double _fade, _fadeTarget;
    bool _animating;
    readonly System.Diagnostics.Stopwatch _clock = new();
    double _k = 1;   // screen pixels per DIP

    public event Action<IntPtr>? Chosen;     // a card was clicked
    public event Action<IntPtr>? CloseWanted;

    public AppSlot? ShowingFor { get; private set; }
    public bool PointerInside { get; private set; }
    public bool Open => _fadeTarget > 0;

    public PreviewWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "PCC previews";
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

    // ===== Layout (NotchPixel's numbers) =====

    static double CardHeight(double w) => 46 + Math.Round((w - 16) * 0.5625);

    // How many per row, how many shown, and how wide, for n windows in the room there is.
    static (int perRow, int shown, double cw) Grid(int n, double availW, double maxH)
    {
        double avail = availW - 32;
        double cw = (avail - (n - 1) * GapC) / n;
        if (cw >= CardMin) return (n, n, Math.Min(CardMax, cw));
        int cols = Math.Max(1, (int)Math.Floor((avail + GapC) / (CardMin + GapC)));
        int rows = Math.Min(3, (n + cols - 1) / cols);
        (int, int, double) G(int rws)
        {
            int shown = Math.Min(n, rws * cols);
            int perRow = (shown + rws - 1) / rws;
            return (perRow, shown, Math.Max(40, Math.Min(CardMax, (avail - (perRow - 1) * GapC) / perRow)));
        }
        double PanelH((int perRow, int shown, double cw) g) { int r = (g.shown + g.perRow - 1) / g.perRow; return 16 + r * CardHeight(g.cw) + (r - 1) * GapC; }
        var res = G(rows);
        while (rows > 1 && PanelH(res) > maxH) res = G(--rows);
        return res;
    }

    /// <summary>Shows the previews for an app's windows above its button.</summary>
    /// <param name="anchorX">the button's middle, in screen pixels</param>
    /// <param name="barTop">the top of the bar (bulge included), in screen pixels</param>
    public void ShowFor(AppSlot app, double anchorX, double barTop)
    {
        var m = ScreenAt(anchorX, barTop - 1);
        if (m == null || app.Windows.Count == 0) { HideNow(); return; }
        if (!IsVisible) Show();
        _k = m.Scale;
        double screenW = (m.Bounds.Right - m.Bounds.Left) / _k;
        double maxH = (barTop - m.Bounds.Top) / _k - 8;
        var wins = app.Windows;
        var (perRow, shown, cw) = Grid(wins.Count, screenW, maxH);
        double ch = CardHeight(cw);
        int rows = (shown + perRow - 1) / perRow;
        double panelW = 16 + perRow * cw + (perRow - 1) * GapC;
        double panelH = 16 + rows * ch + (rows - 1) * GapC;
        bool same = ShowingFor?.Key == app.Key && _cards.Count == shown && _cards.Select(c => c.Win.Handle).SequenceEqual(wins.Take(shown).Select(w => w.Handle));
        ShowingFor = app;

        if (!same)
        {
            ClearThumbs();
            var cards = new List<Card>();
            for (int j = 0; j < shown; j++)
            {
                int row = j / perRow, inRow = Math.Min(perRow, shown - row * perRow);
                double x = (panelW - (inRow * cw + (inRow - 1) * GapC)) / 2 + (j - row * perRow) * (cw + GapC);
                double y = Pad + row * (ch + GapC);
                var box = new Rect(x, y, cw, ch);
                var inner = new Rect(box.X + 8, box.Y + 8, box.Width - 16, box.Height - 16);
                var head = new Rect(inner.X, inner.Y, inner.Width, Header);
                var icon = new Rect(head.X, head.Y + 4, IconS, IconS);
                var close = new Rect(head.Right - Close, head.Y, Close, Close);
                var title = new Rect(icon.Right + 8, head.Y, Math.Max(0, close.X - 8 - (icon.Right + 8)), Header);
                var pic = new Rect(inner.X, head.Bottom + 6, inner.Width, inner.Bottom - (head.Bottom + 6));
                cards.Add(new Card(box, head, icon, title, close, pic, wins[j], app.Icon));
            }
            _cards = cards;
        }

        // Where the panel goes: centred over the button, 8 px above the bar, kept 8 px from the screen's edges.
        double anchor = (anchorX - m.Bounds.Left) / _k;
        double left = Math.Clamp(anchor - panelW / 2, 8, Math.Max(8, screenW - 8 - panelW));
        int px = m.Bounds.Left + (int)Math.Round(left * _k);
        int pw = (int)Math.Ceiling(panelW * _k), ph = (int)Math.Ceiling((panelH + 6) * _k);
        int py = (int)Math.Round(barTop - 8 * _k - panelH * _k);   // the 6 px it rises by hangs below, as NotchPixel does
        Width = pw / _k; Height = ph / _k;
        if (_hwnd != IntPtr.Zero) Monitors.SetWindowPos(_hwnd, new IntPtr(-1), px, py, pw, ph, Monitors.SWP_NOACTIVATE | Monitors.SWP_SHOWWINDOW);
        _view.PanelSize = new Size(panelW, panelH);
        if (!same) MakeThumbs();
        _fadeTarget = 1;
        Animate();
    }

    internal static Monitor? ScreenAt(double x, double y)
    {
        var all = Monitors.ForTaskbar();
        for (int i = all.Count - 1; i >= 0; i--) { var b = all[i].Bounds; if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) return all[i]; }
        return all.FirstOrDefault();
    }

    public void HideSoon() { _fadeTarget = 0; Animate(); }
    public void HideNow()
    {
        _fadeTarget = 0; _fade = 0;
        ClearThumbs();
        ShowingFor = null;
        _cards = [];
        if (IsVisible) Hide();
    }

    // ===== Live pictures (DWM thumbnails) =====

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)]
    struct THUMBPROPS { public uint dwFlags; public RECT rcDestination; public RECT rcSource; public byte opacity; [MarshalAs(UnmanagedType.Bool)] public bool fVisible; [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly; }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS p);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    void MakeThumbs()
    {
        if (_hwnd == IntPtr.Zero) return;
        foreach (var c in _cards)
        {
            if (ShellWindows.IsIconic(c.Win.Handle)) continue;   // a minimised window has no picture; its card shows the app's icon
            if (DwmRegisterThumbnail(_hwnd, c.Win.Handle, out var t) == 0) _thumbs.Add((t, c.Win));
        }
        PlaceThumbs();
    }

    void ClearThumbs()
    {
        foreach (var (t, _) in _thumbs) DwmUnregisterThumbnail(t);
        _thumbs.Clear();
    }

    // Each picture fitted (never enlarged) into its card's picture area, moving with the panel's rise and fade.
    void PlaceThumbs()
    {
        double rise = 6 * (1 - _fade);
        foreach (var (t, w) in _thumbs)
        {
            var c = _cards.FirstOrDefault(x => x.Win.Handle == w.Handle);
            if (c == null) continue;
            var fit = Fit(t, c.Picture);
            var p = new THUMBPROPS
            {
                dwFlags = 0x1 | 0x4 | 0x8 | 0x10,   // destination, opacity, visible, client area only: off
                rcDestination = new RECT { Left = (int)Math.Round(fit.Left * _k), Top = (int)Math.Round((fit.Top + rise) * _k), Right = (int)Math.Round(fit.Right * _k), Bottom = (int)Math.Round((fit.Bottom + rise) * _k) },
                opacity = (byte)Math.Round(255 * Math.Clamp(_fade, 0, 1)),
                fVisible = _fade > 0.01,
                fSourceClientAreaOnly = false,
            };
            DwmUpdateThumbnailProperties(t, ref p);
        }
    }

    Rect Fit(IntPtr thumb, Rect area)
    {
        if (DwmQueryThumbnailSourceSize(thumb, out var s) != 0 || s.cx <= 0 || s.cy <= 0) return area;
        double ww = s.cx / _k, wh = s.cy / _k;
        double f = Math.Min(1, Math.Min(area.Width / ww, area.Height / wh));
        double w = ww * f, h = wh * f;
        return new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    // ===== Frames =====

    void Animate()
    {
        if (_animating) return;
        _animating = true;
        _clock.Restart();
        CompositionTarget.Rendering += Step;
    }

    void Step(object? s, EventArgs e)
    {
        double dt = Math.Clamp(_clock.Elapsed.TotalSeconds, 0.001, 0.05);
        _clock.Restart();
        _fade += (_fadeTarget - _fade) * (1 - Math.Exp(-dt * (_fadeTarget > _fade ? 16 : 20)));
        if (Math.Abs(_fadeTarget - _fade) < 0.01) _fade = _fadeTarget;
        _view.Pointer = Cursor();
        PointerInside = _view.Pointer is Point p && new Rect(_view.PanelSize).Contains(p);
        PlaceThumbs();
        _view.InvalidateVisual();
        if (_fade == 0 && _fadeTarget == 0)
        {
            CompositionTarget.Rendering -= Step;
            _animating = false;
            HideNow();
            return;
        }
        if (_fade == _fadeTarget && !PointerInside && _view.Hot == null) { /* settled: keep going only while open, to follow the pointer */ }
    }

    Point? Cursor()
    {
        if (_hwnd == IntPtr.Zero || !Native.GetCursorPos(out var c) || !Native.GetWindowRect(_hwnd, out var r)) return null;
        var p = new Point((c.X - r.Left) / _k, (c.Y - r.Top) / _k - 6 * (1 - _fade));
        return p.X >= 0 && p.Y >= 0 && p.X < (r.Right - r.Left) / _k && p.Y < (r.Bottom - r.Top) / _k ? p : null;
    }

    // ===== Drawing and clicks =====

    sealed class View : FrameworkElement
    {
        readonly PreviewWindow _w;
        public Size PanelSize;
        public Point? Pointer;
        public (Card card, bool close)? Hot;
        static readonly Brush Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C)));
        static readonly Pen Edge = FrozenPen(Color.FromArgb(30, 255, 255, 255));
        static readonly Brush CardHot = Frozen(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)));
        static readonly Brush CardHotClose = Frozen(new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)));
        static readonly Brush CardFront = Frozen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)));
        static readonly Brush PicBack = Frozen(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)));
        static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromArgb(242, 255, 255, 255)));
        static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)));
        static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(229, 62, 53)));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }
        static Pen FrozenPen(Color c) { var p = new Pen(new SolidColorBrush(c), 1); p.Freeze(); return p; }

        public View(PreviewWindow w) { _w = w; }

        (Card, bool)? HitCard(Point p)
        {
            foreach (var c in _w._cards)
            {
                if (c.CloseBox.Contains(p)) return (c, true);
                if (c.Box.Contains(p)) return (c, false);
            }
            return null;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_w._fade <= 0.001 || _w._cards.Count == 0) return;
            Hot = Pointer is Point pp ? HitCard(pp) : null;
            dc.PushOpacity(Math.Clamp(_w._fade, 0, 1));
            dc.PushTransform(new TranslateTransform(0, 6 * (1 - _w._fade)));
            var panel = new Rect(PanelSize);
            dc.DrawRoundedRectangle(Fill, null, panel, 16, 16);
            dc.DrawRoundedRectangle(null, Edge, new Rect(0.5, 0.5, panel.Width - 1, panel.Height - 1), 15.5, 15.5);
            var front = ShellWindows.GetForegroundWindow();
            foreach (var c in _w._cards)
            {
                bool hot = Hot?.card == c;
                if (hot) dc.DrawRoundedRectangle(Hot!.Value.close ? CardHotClose : CardHot, null, c.Box, 10, 10);
                else if (c.Win.Handle == front) dc.DrawRoundedRectangle(CardFront, null, c.Box, 10, 10);
                if (c.AppIcon != null) dc.DrawImage(c.AppIcon, c.Icon);
                if (c.Title.Width > 4)
                {
                    var t = new FormattedText(c.Win.Title, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(_w.FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), 12, Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                    { MaxTextWidth = c.Title.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                    dc.DrawText(t, new Point(c.Title.X, c.Title.Y + (Header - t.Height) / 2));
                }
                bool closeHot = hot && Hot!.Value.close;
                if (closeHot) dc.DrawRoundedRectangle(Red, null, c.CloseBox, 7, 7);
                DrawX(dc, c.CloseBox, closeHot ? Brushes.White : Dim);
                dc.DrawRoundedRectangle(PicBack, null, c.Picture, 4, 4);
                if (ShellWindows.IsIconic(c.Win.Handle) || !_w._thumbs.Any(x => x.win.Handle == c.Win.Handle))
                {
                    double s = Math.Min(32, Math.Min(c.Picture.Width, c.Picture.Height) - 8);
                    if (s > 4 && c.AppIcon != null) dc.DrawImage(c.AppIcon, new Rect(c.Picture.X + (c.Picture.Width - s) / 2, c.Picture.Y + (c.Picture.Height - s) / 2, s, s));
                }
            }
            dc.Pop(); dc.Pop();
        }

        static void DrawX(DrawingContext dc, Rect r, Brush b)
        {
            var g = Pcc.App.Island.Icon.Find("X");
            if (g == null) return;
            var pen = new Pen(b, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            double s = 11;
            dc.PushTransform(new TranslateTransform(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2));
            dc.PushTransform(new ScaleTransform(s / 24, s / 24));
            dc.DrawGeometry(null, pen, g);
            dc.Pop(); dc.Pop();
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters h) => new Rect(PanelSize).Contains(h.HitPoint) ? new PointHitTestResult(this, h.HitPoint) : null;

        protected override void OnMouseUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            var hit = HitCard(new Point(e.GetPosition(this).X, e.GetPosition(this).Y - 6 * (1 - _w._fade)));
            if (hit is not (Card c, bool close)) return;
            e.Handled = true;
            if (close || e.ChangedButton == System.Windows.Input.MouseButton.Middle) _w.CloseWanted?.Invoke(c.Win.Handle);
            else if (e.ChangedButton == System.Windows.Input.MouseButton.Left) { _w.Chosen?.Invoke(c.Win.Handle); _w.HideNow(); }
        }
    }
}
