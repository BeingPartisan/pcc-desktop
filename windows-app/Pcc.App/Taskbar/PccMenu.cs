// PCC's own right-click menu (NotchPixel's look instead of Windows' grey one): a dark rounded panel at the
// pointer with an icon on each row, rows that light up in the accent colour (red for the big ones like
// Shut down), thin dividers, and NotchPixel's opening (grows from 94% while fading in). Keys work too:
// Up/Down, Enter, Esc. It's a popup, so it never takes the focus away from Start.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Pcc.App.Taskbar;

internal sealed class PccMenu
{
    sealed record Item(string Text, string Glyph, Action? Run, bool Danger, bool Bold);

    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly FontFamily Font = new(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
    static readonly Color Red = Color.FromRgb(0xFF, 0x6B, 0x6B);
    public static Color Accent = Color.FromRgb(0x0A, 0x84, 0xFF);

    readonly List<Item?> _items = [];   // null = a divider
    string? _title;
    ImageSource? _titleIcon;
    Popup? _popup;
    readonly List<(Border Row, Item It)> _rows = [];
    int _sel = -1;

    public PccMenu Header(string text, ImageSource? icon = null) { _title = text; _titleIcon = icon; return this; }
    public PccMenu Add(string text, string glyph, Action run, bool danger = false, bool bold = false) { _items.Add(new Item(text, glyph, run, danger, bold)); return this; }
    public PccMenu Line() { if (_items.Count > 0 && _items[^1] != null) _items.Add(null); return this; }

    /// <summary>Opens at the pointer, inside the given window's element tree (so Start keeps the focus).</summary>
    public void Show(UIElement? over = null)
    {
        var stack = new StackPanel { MinWidth = 196 };
        if (_title != null)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 7, 12, 3) };
            if (_titleIcon != null) head.Children.Add(new Image { Source = _titleIcon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) });
            head.Children.Add(new TextBlock { Text = _title, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 });
            stack.Children.Add(head);
            stack.Children.Add(Divider());
        }
        if (_items.Count > 0 && _items[^1] == null) _items.RemoveAt(_items.Count - 1);
        foreach (var it in _items) stack.Children.Add(it == null ? Divider() : Row(it));

        var panel = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(5), Child = stack,
        };
        TextElement(panel);
        // The shadow is its own layer behind the panel: an effect on the panel itself would turn its text into a soft picture.
        var shadow = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)), CornerRadius = new CornerRadius(12),
            Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.55, Color = Colors.Black },
        };
        var layers = new Grid { Children = { shadow, panel }, RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0 };
        var host = new Border { Padding = new Thickness(14), Child = layers, Background = Brushes.Transparent, UseLayoutRounding = true, SnapsToDevicePixels = true };
        Crisp(host);
        _popup = new Popup
        {
            Child = host, AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.MousePoint,
            PlacementTarget = over, PopupAnimation = PopupAnimation.None, Focusable = true,
        };
        host.Focusable = true;
        host.PreviewKeyDown += OnKey;
        _popup.Opened += (_, _) =>
        {
            host.Focus();
            var scale = new ScaleTransform(0.94, 0.94);
            layers.RenderTransform = scale;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
            grow.Completed += (_, _) => layers.RenderTransform = null;   // at rest: no transform, so text sits on whole pixels
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            layers.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
        };
        _popup.Closed += (_, _) => { _watch?.Stop(); _watch = null; };
        _popup.IsOpen = true;
        Last = this;
        // Windows only tells a popup about outside clicks when its window has the focus, and the taskbar never takes
        // it, so the menu watches for itself: any click outside, or another window coming forward, closes it.
        _front = GetForegroundWindow();
        _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _watch.Tick += (_, _) =>
        {
            if (_popup == null || !_popup.IsOpen) { _watch?.Stop(); return; }
            bool down = GetAsyncKeyState(0x01) < 0 || GetAsyncKeyState(0x02) < 0 || GetAsyncKeyState(0x04) < 0;
            if (down && !layers.IsMouseOver) Close();
            else if (GetForegroundWindow() != _front && !layers.IsMouseOver) Close();
        };
        _watch.Start();
    }

    public static PccMenu? Last;
    public void Close() { _watch?.Stop(); _watch = null; if (_popup != null) _popup.IsOpen = false; }
    System.Windows.Threading.DispatcherTimer? _watch;
    IntPtr _front;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    /// <summary>Sharp text and icons on a see-through window: whole pixels, Windows' own text shapes, good icon scaling.</summary>
    internal static void Crisp(DependencyObject e)
    {
        TextOptions.SetTextFormattingMode(e, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(e, TextRenderingMode.ClearType);
        TextOptions.SetTextHintingMode(e, TextHintingMode.Fixed);
        RenderOptions.SetBitmapScalingMode(e, BitmapScalingMode.HighQuality);
        RenderOptions.SetClearTypeHint(e, ClearTypeHint.Enabled);
    }

    static void TextElement(FrameworkElement e) { System.Windows.Documents.TextElement.SetFontFamily(e, Font); System.Windows.Documents.TextElement.SetForeground(e, new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2))); }

    static Border Divider() => new() { Height = 1, Margin = new Thickness(10, 5, 10, 5), Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)) };

    Border Row(Item it)
    {
        var glyph = new TextBlock { Text = it.Glyph, FontFamily = Icons, FontSize = 14, Width = 26, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        var text = new TextBlock { Text = it.Text, FontSize = 13, FontWeight = it.Bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
        var fill = new SolidColorBrush(Colors.Transparent);
        var row = new Border
        {
            CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 7, 12, 7), Background = fill, Cursor = Cursors.Hand,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, text } },
        };
        _rows.Add((row, it));
        int index = _rows.Count - 1;
        row.MouseEnter += (_, _) => Select(index);
        row.MouseLeave += (_, _) => { if (_sel == index) Select(-1); };
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Run(it); };
        return row;
    }

    void Select(int i)
    {
        for (int n = 0; n < _rows.Count; n++)
        {
            var (row, it) = _rows[n];
            bool on = n == i;
            var c = it.Danger ? Red : Accent;
            var to = on ? Color.FromArgb((byte)(it.Danger ? 46 : 64), c.R, c.G, c.B) : Color.FromArgb(0, c.R, c.G, c.B);
            if (row.Background is SolidColorBrush b && !b.IsFrozen) b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(on ? 70 : 120)));
            if (row.Child is StackPanel sp && sp.Children[0] is TextBlock g && sp.Children[1] is TextBlock t)
            {
                var fg = on && it.Danger ? new SolidColorBrush(Red) : null;
                g.Foreground = fg ?? g.Foreground; t.Foreground = fg ?? t.Foreground;
                if (!on) { g.ClearValue(TextBlock.ForegroundProperty); t.ClearValue(TextBlock.ForegroundProperty); }
                g.Opacity = on ? 1 : 0.75;
            }
        }
        _sel = i;
    }

    void Run(Item it) { Close(); it.Run?.Invoke(); }

    void OnKey(object s, KeyEventArgs e)
    {
        if (_rows.Count == 0) return;
        if (e.Key == Key.Down) { Select(_sel < 0 ? 0 : (_sel + 1) % _rows.Count); e.Handled = true; }
        else if (e.Key == Key.Up) { Select(_sel <= 0 ? _rows.Count - 1 : _sel - 1); e.Handled = true; }
        else if (e.Key == Key.Return && _sel >= 0) { Run(_rows[_sel].It); e.Handled = true; }
        else if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }

    /// <summary>For test commands: what the menu offers.</summary>
    public string Describe() => (_title != null ? "[" + _title + "] " : "") + string.Join(" | ", _rows.ConvertAll(r => r.It.Text));
}
