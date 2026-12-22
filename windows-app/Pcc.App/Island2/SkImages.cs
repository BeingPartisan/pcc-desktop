// Turns WPF pictures (album art, app icons) into Skia images the island can draw.
// Call on the WPF thread; the result is immutable and safe to hand to the island's thread.
using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace Pcc.App.Island2;

static class SkImages
{
    public static SKImage? From(ImageSource? src, int maxSide = 256)
    {
        if (src is not BitmapSource b) return null;
        try
        {
            double k = Math.Min(1.0, maxSide / (double)Math.Max(b.PixelWidth, b.PixelHeight));
            BitmapSource s = k < 1 ? new TransformedBitmap(b, new ScaleTransform(k, k)) : b;
            if (s.Format != PixelFormats.Pbgra32) s = new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0);
            int w = s.PixelWidth, h = s.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            s.CopyPixels(px, stride, 0);
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            return SKImage.FromPixelCopy(info, px, stride);
        }
        catch { return null; }
    }

    public static SKColor Sk(this Color c) => new(c.R, c.G, c.B, c.A);
}
