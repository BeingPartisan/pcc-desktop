// The island's tiles, in NotchPixel's style: tall level tiles (brightness, volume) and square toggle tiles.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pcc.App.Island;

static class Tones
{
    public static readonly Color Tile = Color.FromRgb(0x1C, 0x1C, 0x1E);
    public static readonly Color TileHover = Color.FromRgb(0x26, 0x26, 0x29);
    public static readonly Color Ink = Color.FromRgb(0xF5, 0xF5, 0xF7);
    public static readonly Color Dim = Color.FromRgb(0x8E, 0x8E, 0x93);
    public static readonly Color Chip = Color.FromRgb(0x2C, 0x2C, 0x2E);
    public static readonly Color Blue = Color.FromRgb(0x0A, 0x84, 0xFF);
    public static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x3A);
    public static readonly Color Orange = Color.FromRgb(0xFF, 0x9F, 0x0A);
    public static readonly Color Green = Color.FromRgb(0x30, 0xD1, 0x58);
    public static readonly Color Purple = Color.FromRgb(0xBF, 0x5A, 0xF2);
    public static SolidColorBrush B(Color c, byte a = 255) => new(Color.FromArgb(a, c.R, c.G, c.B));
}

/// <summary>A tall tile that fills from the bottom: drag or scroll to change it. Label on top, icon at the bottom.</summary>
public sealed class LevelTile : Border
{
    readonly Border _fill = new() { VerticalAlignment = VerticalAlignment.Bottom, Background = Tones.B(Tones.Ink) };
    readonly TextBlock _label = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0) };
    readonly Icon _icon = new() { Size = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10) };
    readonly Grid _grid = new() { ClipToBounds = true };
    double _value;
    string? _text;
    bool _dragging;

    public event Action<double>? Changed;
    public string? Text { get; set; }

    public LevelTile()
    {
        CornerRadius = new CornerRadius(16);
        Background = Tones.B(Tones.Tile);
        Cursor = Cursors.Hand;
        _grid.Children.Add(_fill);
        _grid.Children.Add(_label);
        _grid.Children.Add(_icon);
        Child = _grid;
        SizeChanged += (_, _) => { Layout(); ClipGrid(); };
        MouseLeftButtonDown += (_, e) => { _dragging = true; CaptureMouse(); FromPointer(e); e.Handled = true; };
        MouseMove += (_, e) => { if (_dragging) FromPointer(e); };
        MouseLeftButtonUp += (_, _) => { _dragging = false; ReleaseMouseCapture(); };
        MouseWheel += (_, e) => { Set(Math.Clamp(_value + (e.Delta > 0 ? 0.05 : -0.05), 0, 1), true); e.Handled = true; };
    }

    void ClipGrid() => _grid.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), CornerRadius.TopLeft, CornerRadius.TopLeft);

    void FromPointer(MouseEventArgs e)
    {
        double h = Math.Max(1, ActualHeight);
        Set(Math.Clamp(1 - e.GetPosition(this).Y / h, 0, 1), true);
    }

    public string IconKind { get => _icon.Kind; set => _icon.Kind = value; }
    public double Value => _value;

    public void Set(double v, bool user = false, string? text = null)
    {
        _value = Math.Clamp(v, 0, 1);
        _text = text;
        Layout();
        if (user) Changed?.Invoke(_value);
    }

    void Layout()
    {
        _fill.Height = Math.Max(0, ActualHeight * _value);
        _label.Text = _text ?? Text ?? $"{Math.Round(_value * 100)}%";
        // The icon sits on the white fill once the level covers it.
        bool onFill = _value * ActualHeight > 14;
        _icon.Foreground = onFill ? Tones.B(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Tones.B(Tones.Ink);
        _label.Foreground = _value * ActualHeight > ActualHeight - 28 ? Tones.B(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Tones.B(Tones.Ink);
    }
}

/// <summary>A square tile: an icon in a circle, a name and a state. Lit in its colour when on.</summary>
public sealed class ToggleTile : Border
{
    readonly Border _dot = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Icon _icon = new() { Size = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _title = new() { FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, -1) };
    readonly TextBlock _sub = new() { FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
    Color _tone = Tones.Blue;
    bool _on, _hover;

    public event Action? Clicked;

    public ToggleTile()
    {
        CornerRadius = new CornerRadius(16);
        Padding = new Thickness(10, 0, 8, 0);
        Cursor = Cursors.Hand;
        _dot.Child = _icon;
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(_dot); s.Children.Add(_title); s.Children.Add(_sub);
        Child = s;
        MouseEnter += (_, _) => { _hover = true; Paint(); };
        MouseLeave += (_, _) => { _hover = false; Paint(); };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(); };
        Paint();
    }

    public void Set(string icon, string title, string sub, bool on, Color? tone = null)
    {
        _icon.Kind = icon; _title.Text = title; _sub.Text = sub; _on = on;
        if (tone is Color t) _tone = t;
        ToolTip = sub == "" ? title : $"{title}: {sub}";
        Paint();
    }

    void Paint()
    {
        // Lit tiles get a dark wash of their colour, like NotchPixel's.
        var bg = _on ? Mix(Tones.Tile, _tone, 0.28) : Tones.Tile;
        if (_hover) bg = Mix(bg, Colors.White, 0.06);
        Background = Tones.B(bg);
        _dot.Background = Tones.B(_on ? _tone : Tones.Chip);
        _icon.Foreground = Tones.B(Tones.Ink);
        _title.Foreground = Tones.B(Tones.Ink);
        _sub.Foreground = Tones.B(_on ? Mix(Tones.Ink, _tone, 0.35) : Tones.Dim);
    }

    static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

/// <summary>A row of choices on a dark track; the chosen one is a light pill (NotchPixel's power-mode bar).</summary>
public sealed class Segmented : Border
{
    readonly Grid _grid = new();
    string[] _ids = Array.Empty<string>();
    string _selected = "";
    public event Action<string>? Picked;

    public Segmented()
    {
        CornerRadius = new CornerRadius(14);
        Background = Tones.B(Tones.Tile);
        Padding = new Thickness(3);
        Child = _grid;
    }

    public void SetItems(params (string Id, string Label)[] items)
    {
        _grid.Children.Clear(); _grid.ColumnDefinitions.Clear();
        _ids = new string[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            _ids[i] = items[i].Id;
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
            string id = items[i].Id;
            var b = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(0, 5, 0, 5), Cursor = Cursors.Hand, Background = Brushes.Transparent, Tag = id,
                Child = new TextBlock { Text = items[i].Label, FontSize = 12.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center } };
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Select(id); Picked?.Invoke(id); };
            Grid.SetColumn(b, i);
            _grid.Children.Add(b);
        }
        Select(_selected);
    }

    public void Select(string id)
    {
        _selected = id;
        foreach (Border b in _grid.Children)
        {
            bool on = (string)b.Tag == id;
            b.Background = on ? Tones.B(Color.FromRgb(0xEE, 0xEE, 0xEA)) : Brushes.Transparent;
            ((TextBlock)b.Child).Foreground = on ? Tones.B(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Tones.B(Color.FromRgb(0xC7, 0xC7, 0xCC));
        }
    }
}
