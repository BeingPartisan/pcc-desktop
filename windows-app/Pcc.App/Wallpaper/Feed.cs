// What Desktop mode and the visualiser both need to know: what's playing (and its cover),
// what's in front, the Performance profile and any app update. Kept here once, read by both.
using System;
using System.Text.Json;
using System.Windows.Threading;
using Pcc.App.Island;

namespace Pcc.App.Wallpaper;

sealed class Feed
{
    public MediaInfo? Info;
    public string Cover = "";          // the playing track's cover as a data: URL, or ''
    public object? Update;             // { state, version, percent } or null
    public JsonElement Perf = DefaultPerf;         // Settings > Performance (barsFps, sceneFps, particles, statsMs, glass, idleAnims, pauseGaming...)
    public string Front = "normal";    // Foreground.Kind(): self | desktop | maximized | fullscreen | normal
    public bool Dev;

    /// <summary>What's playing, in the shape Electron's media helper reported it.</summary>
    public object Media()
    {
        var m = Info;
        string status = m == null ? "none" : m.Playing ? "playing" : "paused";
        return new { status, title = m?.Title ?? "", artist = m?.Artist ?? "", app = m?.App ?? "", front = Front };
    }

    public bool Playing => Info is { Playing: true };

    public double PerfNumber(string name, double fallback) =>
        Perf.ValueKind == JsonValueKind.Object && Perf.TryGetProperty(name, out var v) && v.TryGetDouble(out var d) ? d : fallback;

    public bool PerfFlag(string name, bool fallback) =>
        Perf.ValueKind == JsonValueKind.Object && Perf.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    // Balanced, until the real profile arrives.
    public static readonly JsonElement DefaultPerf = JsonDocument.Parse(
        """{"barsFps":60,"sceneFps":40,"particles":1,"statsMs":2000,"glass":"blur","idleAnims":true,"mode":"balanced","chosen":"balanced","onBattery":false,"savingForBattery":false,"pauseGaming":true}""").RootElement.Clone();

    /// <summary>Runs once, after a while, on the UI thread.</summary>
    public static DispatcherTimer Later(TimeSpan after, Action then)
    {
        var t = new DispatcherTimer { Interval = after };
        t.Tick += (_, _) => { t.Stop(); then(); };
        t.Start();
        return t;
    }
}
