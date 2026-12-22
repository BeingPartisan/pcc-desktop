// What the island shows, handed from PCC (the WPF thread) to the island's own thread as immutable
// snapshots, and what the island asks PCC to do (run back on the WPF thread).
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed record MediaSnap(string Title, string Artist, string App, bool Playing, TimeSpan Position, TimeSpan Duration,
    DateTimeOffset At, SKImage? Art, SKImage? AppIcon, bool CanPrev, bool CanNext)
{
    public bool HasDuration => Duration > TimeSpan.Zero;
    /// <summary>Synced lyrics (Settings > Island > Lyrics), when found.</summary>
    public System.Collections.Generic.List<Pcc.Core.Island.LyricLine>? Lyrics { get; init; }
    public string LyricNow(DateTimeOffset now) => Lyrics == null ? "" : Pcc.Core.Island.Lyrics.At(Lyrics, PositionNow(now) + TimeSpan.FromMilliseconds(250));
    public TimeSpan PositionNow(DateTimeOffset now)
    {
        var p = Playing ? Position + (now - At) : Position;
        if (p < TimeSpan.Zero) p = TimeSpan.Zero;
        return HasDuration && p > Duration ? Duration : p;
    }
    public float Fraction(DateTimeOffset now) => HasDuration ? (float)Math.Clamp(PositionNow(now) / Duration, 0, 1) : 0;
    /// <summary>The island's time format: m:ss under an hour, else h:mm:ss.</summary>
    public static string Fmt(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}

sealed partial class IslandFeed
{
    volatile MediaSnap? _media;
    public MediaSnap? Media { get => _media; set { _media = value; Changed?.Invoke(); } }

    /// <summary>PCC's own closed-island look settings (music look, bars, notch).</summary>
    public volatile PccLookSnap? Look;
    /// <summary>PCC's closed-pill line when something's up and no music plays; null when all quiet.</summary>
    public volatile PillLine? Line;
    /// <summary>A new message or the break reminder holds the pill: a shy island (until pointed at) shows itself for it.</summary>
    public volatile bool Alert;
    public volatile HudSnap? Hud;
    // PCC's text box (ComposeBar): modes + thread in, sends out (run on the WPF thread).
    public volatile ComposeSnap? Compose;
    public volatile ComposeResult? ComposeResult;
    public volatile string ComposeMode = "";
    public Action? ComposeRefresh;
    public Action<string, string, bool>? ComposeSend;   // mode, text, isNudge
    /// <summary>Messages tab: reply to a chat in the text box (island thread).</summary>
    public Action<string>? StartReply;
    /// <summary>Files dropped on the island (WPF thread): true = pin them in the Launcher, false = the Shelf.</summary>
    public Action<string[], bool>? FilesDropped;
    /// <summary>System sound levels (n bands, 0..1) while PCC listens; null otherwise. Thread-safe.</summary>
    public Func<int, float[]?>? Bands;

    /// <summary>Raised (on any thread) when something changed; the overlay redraws.</summary>
    public event Action? Changed;
    public void Touch() => Changed?.Invoke();
    /// <summary>Remembered view choices (Clipboard and Launcher grid view), kept between runs.</summary>
    public Func<string, bool> Flag = _ => false;
    public Action<string, bool> SetFlag = (_, _) => { };
    /// <summary>Something is using the mic / camera: the privacy dot.</summary>
    public volatile bool MicInUse, CameraInUse;

    /// <summary>Runs an action on PCC's WPF thread.</summary>
    public Action<Action> OnUi = a => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);

    // What the island's buttons do (set by the host).
    public Action? PlayPause, Next, Previous, OpenPcc, OpenSettings, OpenMusicApp;
    public Action? Menu;                  // right-click on the closed island
    public Action<double>? Seek;          // 0..1
    public Action<object>? Act;           // dashboard island actions (same objects as the old island)

    public void Do(Action? a) { if (a != null) OnUi(a); }
}
