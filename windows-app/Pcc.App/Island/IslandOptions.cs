// The island's look and place, from Settings (islandConfigure).
namespace Pcc.App.Island;

public sealed record IslandOptions
{
    public string Edge { get; init; } = "top";          // top | left | right
    public bool HoverOnly { get; init; }                // hidden until the pointer comes near
    public bool Blur { get; init; }                    // real Windows blur behind it
    public bool Lyrics { get; init; }                   // synced lyrics from LRCLIB (off by default)
    public string Progress { get; init; } = "line";     // line | wave | dots | glow
    public string[] IgnoreApps { get; init; } = [];     // music from these apps doesn't show
    public bool Popups { get; init; } = true;
    /// <summary>Tabs switched on in Settings (Web, Notifications, Agents, Shelf, Clipboard, Launcher, Phone, Call).</summary>
    public string[] Tabs { get; init; } = DefaultTabs;
    public static readonly string[] DefaultTabs = ["web", "notifications", "shelf", "clipboard", "launcher", "phone", "call"];   // Agents is opt-in, like NotchPixel
    public bool Shots { get; init; } = true;            // screenshots land on the Shelf
    public string Pet { get; init; } = "off";        // off | cat | dog | bunny: a pixel pet on the resting island
    public string Rest { get; init; } = "strip";       // strip (NotchPixel's thin bar when nothing's up) | line (always says something)           // Caps Lock, Copied, mic, brightness, battery, Bluetooth
}
