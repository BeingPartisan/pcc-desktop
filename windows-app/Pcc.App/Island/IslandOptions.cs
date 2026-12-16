// The island's look and place, from Settings (islandConfigure).
namespace Pcc.App.Island;

public sealed record IslandOptions
{
    public string Edge { get; init; } = "top";          // top | left | right
    public bool Lyrics { get; init; }                   // synced lyrics from LRCLIB (off by default)
    public string[] IgnoreApps { get; init; } = [];     // music from these apps doesn't show
    public bool Popups { get; init; } = true;
    /// <summary>Tabs switched on in Settings (Web, Notifications, Agents, Shelf, Clipboard, Launcher, Phone, Call).</summary>
    public string[] Tabs { get; init; } = DefaultTabs;
    public static readonly string[] DefaultTabs = ["web", "notifications", "shelf", "clipboard", "launcher", "phone", "call"];   // Agents is opt-in, like NotchPixel
    public bool Shots { get; init; } = true;            // screenshots land on the Shelf
    /// <summary>With the Shrink / Slim rule: stay the full pill or notch while a timer, a call, an agent or music is on.</summary>
    public bool ShrinkBusy { get; init; } = true;
    /// <summary>Hide rule "Until pointed at": invisible until the pointer comes near (pop-ups and live pills still show).</summary>
    public bool HoverOnly { get; init; }
    /// <summary>Frosted glass (Windows' own backdrop blur) behind the island's shape.</summary>
    public bool Blur { get; init; }
    public string Pet { get; init; } = "off";        // off | cat | dog | bunny: a pixel pet on the resting island
    public string Rest { get; init; } = "strip";       // strip (NotchPixel's thin bar when nothing's up) | line (always says something)           // Caps Lock, Copied, mic, brightness, battery, Bluetooth
}
