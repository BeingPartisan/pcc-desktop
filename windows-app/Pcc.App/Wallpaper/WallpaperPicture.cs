// The wallpaper picture and how Windows fits it to the screen, so Desktop mode's cards can show
// a blurred copy of what's behind them (frosted glass): a see-through window can't blur the real
// desktop by itself. The cards only ever show it heavily blurred, so a small copy (640 px wide)
// looks the same and saves holding a full-size (often 4K) picture in memory. Same as desktop.js.
using System;
using System.IO;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Pcc.App.Wallpaper;

static class WallpaperPicture
{
    const int CopyWidth = 640;

    public readonly record struct Found(string File, long Version, string Fit)
    {
        public string Key => $"{File}|{Version}|{Fit}";
    }

    /// <summary>The picture the user picked (or Windows' own copy of it), or null for a solid colour.</summary>
    public static Found? Find()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            string Value(string name) => key?.GetValue(name)?.ToString()?.Trim() ?? "";
            string fit = Value("TileWallpaper") == "1" ? "tile" : Value("WallpaperStyle") switch
            {
                "10" => "fill", "6" => "fit", "2" => "stretch", "0" => "center", "22" => "span", _ => "fill",
            };
            var candidates = new[] { Value("WallPaper"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper") };
            foreach (var file in candidates)
            {
                try
                {
                    if (string.IsNullOrEmpty(file)) continue;
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length == 0) continue;
                    return new Found(file, new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(), fit);
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    /// <summary>{ url: a small JPEG as a data: URL, fit, w, h: the real picture's size } or null.</summary>
    public static object? SmallCopy(Found found)
    {
        try
        {
            var bytes = File.ReadAllBytes(found.File);
            // Its real size, which is what Windows fits to the screen (Windows' own copy has no extension; the decoder sniffs it).
            var frame = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            int w = frame.PixelWidth, h = frame.PixelHeight;
            var small = new BitmapImage();
            small.BeginInit();
            small.CacheOption = BitmapCacheOption.OnLoad;
            if (w > CopyWidth) small.DecodePixelWidth = CopyWidth;
            small.StreamSource = new MemoryStream(bytes);
            small.EndInit();
            small.Freeze();
            return new { url = Jpeg(small, 85), fit = found.Fit, w, h };
        }
        catch { return null; }
    }

    /// <summary>A picture as a JPEG data: URL.</summary>
    public static string Jpeg(BitmapSource img, int quality)
    {
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
    }
}
