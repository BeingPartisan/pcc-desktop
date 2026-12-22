// The few local files the dashboard shows or plays: the custom logo and wallpaper, custom sounds,
// and the Windows wallpaper ("Match my wallpaper"). Electron gave the page file:// links; a page
// served from https://app.pcc/ can't load those, so they're served from https://files.pcc/ instead.
// Only these files can be reached that way, never anything else in the data folder.
//   https://files.pcc/custom/logo?t=...   https://files.pcc/sound/s1a2b3c4d   https://files.pcc/wallpaper?t=...
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Pcc.Core;

namespace Pcc.App.Dashboard;

public sealed partial class LocalFiles(AppPaths paths)
{
    public const string Host = "files.pcc";
    public static readonly string[] ImageKinds = { "logo", "wallpaper", "avatar" };   // avatar: your picture (Settings, instead of a letter)
    [GeneratedRegex("^s[a-z0-9]{6,20}$")] private static partial Regex SoundId();

    public string SoundDir => Path.Combine(paths.Data, "sounds");

    public string? CustomImage(string kind) =>
        ImageKinds.Contains(kind) && Directory.Exists(paths.Data)
            ? Directory.GetFiles(paths.Data, $"custom-{kind}.*").FirstOrDefault() : null;

    public string? Sound(string id)
    {
        if (!SoundId().IsMatch(id ?? "") || !Directory.Exists(SoundDir)) return null;
        return Directory.GetFiles(SoundDir, id + ".*").FirstOrDefault();
    }

    public static string? WindowsWallpaper()
    {
        try
        {
            var file = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")?.GetValue("WallPaper") as string;
            if (!string.IsNullOrWhiteSpace(file) && File.Exists(file)) return file;
            var cached = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (File.Exists(cached)) return cached;
        }
        catch { }
        return null;
    }

    static long Stamp(string f) { try { return new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeMilliseconds(); } catch { return 0; } }

    public string? CustomImageUrl(string kind) => CustomImage(kind) is { } f ? $"https://{Host}/custom/{kind}?t={Stamp(f)}" : null;
    public string? SoundUrl(string id) => Sound(id) != null ? $"https://{Host}/sound/{id}" : null;
    public static string? WallpaperUrl() => WindowsWallpaper() is { } f ? $"https://{Host}/wallpaper?t={Stamp(f)}" : null;

    /// <summary>The file a files.pcc address stands for, or null.</summary>
    public string? Resolve(Uri u)
    {
        if (!u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = u.AbsolutePath.Trim('/').Split('/');
        return parts switch
        {
            ["custom", var kind] => CustomImage(kind),
            ["sound", var id] => Sound(id),
            ["wallpaper"] => WindowsWallpaper(),
            _ => null,
        };
    }

    public static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", ".gif" => "image/gif", ".bmp" => "image/bmp",
        ".mp3" => "audio/mpeg", ".wav" => "audio/wav", ".ogg" or ".opus" => "audio/ogg", ".m4a" or ".aac" => "audio/mp4",
        ".flac" => "audio/flac", ".webm" => "audio/webm",
        _ => "application/octet-stream",   // TranscodedWallpaper has no extension; the browser sniffs it
    };
}
