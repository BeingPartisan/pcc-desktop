using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Pcc.App.Island;

/// <summary>A Lucide icon, drawn as a round 2px stroke on a 24-unit grid and scaled to Size.</summary>
public sealed class Icon : FrameworkElement
{
    static readonly Dictionary<string, Geometry?> Cache = new();

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElementForeground();
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static DependencyProperty TextElementForeground() =>
        System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(Icon),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>Optional fill (for solid play/pause glyphs).</summary>
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public Icon() { SnapsToDevicePixels = false; UseLayoutRounding = false; }

    public static Geometry? Find(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(kind, out var g)) return g;
            try
            {
                g = LucideData.Paths.TryGetValue(kind, out var d) ? Geometry.Parse(d) : null;
                g?.Freeze();
            }
            catch { g = null; }
            Cache[kind] = g;
            return g;
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        var g = Find(Kind);
        if (g == null) return;
        double s = Size / 24.0;
        var pen = new Pen(Foreground, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        // Centred in whatever space it was given.
        dc.PushTransform(new TranslateTransform(Math.Max(0, (ActualWidth - Size) / 2), Math.Max(0, (ActualHeight - Size) / 2)));
        dc.PushTransform(new ScaleTransform(s, s));
        dc.DrawGeometry(Fill, pen, g);
        dc.Pop();
        dc.Pop();
    }
}
