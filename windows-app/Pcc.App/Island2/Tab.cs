// One tab of the open island. Each draws itself through the Kit inside the card rect it's given
// (the island's own rect; the tab bar takes the top 27 DIP), with alpha = the card's content alpha.
using SkiaSharp;

namespace Pcc.App.Island2;

abstract class Tab
{
    protected readonly Kit K;
    protected readonly IslandFeed Feed;
    protected Tab(Kit kit, IslandFeed feed) { K = kit; Feed = feed; }

    public abstract Panel Id { get; }
    /// <summary>The open island's height on this tab (NotchPixel's per-tab heights).</summary>
    public abstract float Height { get; }
    public virtual bool Available => true;

    /// <summary>Per-frame animations of the tab itself (called every frame while open).</summary>
    public virtual void Step(float dt) { }
    public abstract void Draw(SKCanvas c, SKRect r, float alpha);

    /// <summary>A click on one of this tab's hits. Return true if handled.</summary>
    public virtual bool Click(Hit hit, int index, SKPoint p, bool right) => false;
    /// <summary>The button went down on a hit (sliders, scrubbing).</summary>
    public virtual void Down(Hit hit, int index, SKPoint p) { }
    /// <summary>The wheel over the open tab. Return true if it scrolled (else the island may switch tabs).</summary>
    public virtual bool Wheel(float notches, bool horizontal) => false;
}
