// Synced lyrics from LRCLIB (lrclib.net: free, no account, no key). Off by default; when on,
// only the song's title, artist, album and length are sent, to find the lyrics.
// Results are kept in memory per song, so each song is asked for once.
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pcc.Core.Island;

public sealed record LyricLine(TimeSpan At, string Text);

public static partial class Lyrics
{
    static readonly HttpClient Http = MakeClient();
    static readonly Dictionary<string, List<LyricLine>?> Cache = new();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        // LRCLIB asks apps to say who they are; a generic name, nothing about the user.
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCC/3.0 (https://github.com/BeingPartisan/pcc-desktop)");
        return c;
    }

    public static string Url(string title, string artist, string album, TimeSpan duration)
    {
        var q = $"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        if (album != "") q += $"&album_name={Uri.EscapeDataString(album)}";
        if (duration.TotalSeconds >= 1) q += $"&duration={(int)Math.Round(duration.TotalSeconds)}";
        return "https://lrclib.net/api/get?" + q;
    }

    [GeneratedRegex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]")]
    private static partial Regex Stamp();

    /// <summary>Reads LRC text ("[01:02.34] words") into timed lines, in order.</summary>
    public static List<LyricLine> Parse(string lrc)
    {
        var lines = new List<LyricLine>();
        foreach (var raw in lrc.Replace("\r", "").Split('\n'))
        {
            var stamps = Stamp().Matches(raw);
            if (stamps.Count == 0) continue;
            string text = Stamp().Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                double sec = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                lines.Add(new LyricLine(TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value)) + TimeSpan.FromSeconds(sec), text));
            }
        }
        lines.Sort((a, b) => a.At.CompareTo(b.At));
        return lines;
    }

    /// <summary>The line being sung at this point ("" between lines or before the first).</summary>
    public static string At(List<LyricLine>? lines, TimeSpan pos)
    {
        if (lines == null || lines.Count == 0) return "";
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi) { int mid = (lo + hi) / 2; if (lines[mid].At <= pos) { found = mid; lo = mid + 1; } else hi = mid - 1; }
        return found < 0 ? "" : lines[found].Text;
    }

    /// <summary>The song's synced lyrics, or null if LRCLIB has none (asked once per song).</summary>
    public static async Task<List<LyricLine>?> Get(string title, string artist, string album, TimeSpan duration)
    {
        if (title == "") return null;
        string key = $"{title}|{artist}|{(int)duration.TotalSeconds}";
        lock (Cache) if (Cache.TryGetValue(key, out var hit)) return hit;
        List<LyricLine>? result = null;
        try
        {
            using var res = await Http.GetAsync(Url(title, artist, album, duration));
            if (res.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String)
                    result = Parse(s.GetString()!);
            }
            lock (Cache) Cache[key] = result is { Count: > 0 } ? result : null;
        }
        catch { /* offline: try again next time this song plays */ }
        return result is { Count: > 0 } ? result : null;
    }
}
