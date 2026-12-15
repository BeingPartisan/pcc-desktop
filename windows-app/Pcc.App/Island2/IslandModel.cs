// The island's state and motion, NotchPixel's "dq" (spec sections 1.2-2.4): which mode it's in,
// the springs for its size, top, open progress, album art and tab fade, and the tab switch:
// fade the old tab out to 0.08, swap, retarget the height, fade the new one in.
using System;

namespace Pcc.App.Island2;

enum Panel { Media, Web, Notifications, Chat, Mail, Agents, Shelf, Clipboard, Widgets, Controls, Launcher, Deck, Tiles, Call }
enum Mode { Idle, Compact, Expanded }

sealed class IslandModel
{
    public const float TopOffset = 6, ExpandedWidth = 400, ExpandedRadius = 36;

    public Mode Mode { get; private set; } = Mode.Idle;
    public Panel Panel { get; private set; } = Panel.Widgets;
    public Panel LastPanel = Panel.Widgets;
    Panel _pending;
    bool _switching;

    public readonly NpSpring W = new(SpringSpec.Calm, 128), H = new(SpringSpec.Calm, 32), Top = new(SpringSpec.Calm, TopOffset);
    public readonly NpSpring Progress = new(SpringSpec.Progress, 0);
    public readonly NpSpring ArtX = new(SpringSpec.Calm, 12), ArtY = new(SpringSpec.Calm, 6), ArtSize = new(SpringSpec.Calm, 24), ArtRadius = new(SpringSpec.Calm, 6);
    public readonly NpSpring Bump = new(SpringSpec.Bump, 1), TabFade = new(SpringSpec.Fade, 1);

    /// <summary>Tabs that are switched on, in NotchPixel's order.</summary>
    public Func<Panel, bool> Allowed = _ => true;
    /// <summary>Each tab's open height.</summary>
    public Func<Panel, float> HeightOf = _ => 150;
    public bool HasMusic;
    /// <summary>PCC's resting strip (96 x 5, flush with the top) instead of the 128 x 32 pill.</summary>
    public bool Strip;
    /// <summary>PCC's mini rest (over PCC itself, or a maximised window with the shrink rule): "strip" 96x5, "handle" 96x18 (music look), "slim" 220x4; "" = not mini.</summary>
    public string Mini = "";
    /// <summary>Width of PCC's text line on the closed pill (0 = none).</summary>
    public float LineWidth;
    /// <summary>A HUD moment's closed size (0 = none): 236 x 36 for volume / brightness, 380 x 72 for a notification.</summary>
    public float HudW, HudH;
    /// <summary>A live pill's width (call 186, agent 290, timer 150; 36 tall), 0 = none.</summary>
    public float PillW;
    public bool ShowTitle;          // closed music pill shows the title (280 wide)

    public float Q => Math.Clamp(Progress.Value, 0, 1);
    /// <summary>K: the closed pill's content alpha.</summary>
    public float CompactAlpha => 1 - Math.Clamp(Q / 0.3f, 0, 1);
    /// <summary>x: the open card's content alpha (includes the tab fade).</summary>
    public float ContentAlpha => Math.Clamp((Q - 0.3f) / 0.5f, 0, 1) * Math.Clamp(TabFade.Value, 0, 1);

    public float Radius
    {
        get
        {
            float collapsed = MathF.Min(W.Value, H.Value) / 2f;
            return collapsed + (ExpandedRadius - collapsed) * Q;
        }
    }

    public bool Moving => !(W.Settled && H.Settled && Top.Settled && Progress.Settled && ArtX.Settled && ArtY.Settled
        && ArtSize.Settled && ArtRadius.Settled && Bump.Settled && TabFade.Settled) || _switching;

    public void Step(float dt)
    {
        W.Step(dt); H.Step(dt); Top.Step(dt); Progress.Step(dt);
        ArtX.Step(dt); ArtY.Step(dt); ArtSize.Step(dt); ArtRadius.Step(dt); Bump.Step(dt); TabFade.Step(dt);
        if (Bump.Settled && Bump.Target > 1f) Bump.SetTarget(1f);
        if (_switching && TabFade.Value < 0.08f)
        {
            _switching = false;
            Panel = _pending;
            if (Mode == Mode.Expanded) H.SetTarget(HeightOf(Panel));
            TabFade.SetTarget(1f);
        }
    }

    void Specs(SpringSpec s) { W.Spec = H.Spec = ArtX.Spec = ArtY.Spec = ArtSize.Spec = ArtRadius.Spec = s; }

    public void Open()
    {
        if (Mode == Mode.Expanded) return;
        if (!_switching)
            Panel = Allowed(LastPanel) && (LastPanel != Panel.Media || HasMusic) ? LastPanel : HasMusic ? Panel.Media : Panel.Widgets;
        Mode = Mode.Expanded;
        Specs(SpringSpec.Open);
        W.SetTarget(ExpandedWidth); H.SetTarget(HeightOf(_switching ? _pending : Panel));
        ArtX.SetTarget(22); ArtY.SetTarget(32); ArtSize.SetTarget(74); ArtRadius.SetTarget(14);
        Progress.SetTarget(1);
    }

    public void Close()
    {
        if (Mode == Mode.Expanded) LastPanel = _switching ? _pending : Panel;
        if (_switching) { _switching = false; Panel = _pending; TabFade.SetTarget(1); }
        Mode = HasMusic ? Mode.Compact : Mode.Idle;
        Specs(SpringSpec.Calm);
        Collapse();
        Progress.SetTarget(0);
    }

    /// <summary>Re-targets the closed size (music started or stopped while closed).</summary>
    public void Refresh()
    {
        if (Mode == Mode.Expanded) { if (!_switching) H.SetTarget(HeightOf(Panel)); return; }
        Mode = HasMusic ? Mode.Compact : Mode.Idle;
        Collapse();
    }

    /// <summary>top, or left/right: the middle of a side edge, where it rests as a small tab.</summary>
    public string Edge = "top";
    public bool Side => Edge != "top";

    void Collapse()
    {
        if (Side) { W.SetTarget(10); H.SetTarget(72); ArtX.SetTarget(6); ArtY.SetTarget(6); ArtSize.SetTarget(24); ArtRadius.SetTarget(6); return; }
        if (HudW > 0) { W.SetTarget(HudW); H.SetTarget(HudH); }
        else if (PillW > 0) { W.SetTarget(PillW); H.SetTarget(36); }
        else if (Mini == "handle") { W.SetTarget(96); H.SetTarget(18); }
        else if (Mini == "slim") { W.SetTarget(220); H.SetTarget(4); }
        else if (Mini == "strip") { W.SetTarget(96); H.SetTarget(5); }
        else if (Mode == Mode.Compact) { W.SetTarget(ShowTitle ? 280 : 212); H.SetTarget(36); }
        else if (LineWidth > 0) { W.SetTarget(LineWidth); H.SetTarget(36); }
        else if (Strip) { W.SetTarget(96); H.SetTarget(5); }
        else { W.SetTarget(128); H.SetTarget(32); }
        ArtX.SetTarget(MathF.Max(6, 18 - 6)); ArtY.SetTarget(6); ArtSize.SetTarget(24); ArtRadius.SetTarget(6);
    }

    public void SelectTab(Panel p)
    {
        if (p == Panel || !Allowed(p)) return;
        if (Mode != Mode.Expanded) { Panel = p; LastPanel = p; return; }
        _pending = p; _switching = true;
        TabFade.SetTarget(0f);
    }

    public void Start(Panel p) { Panel = LastPanel = p; }

    public Panel Shown => _switching ? _pending : Panel;

    public void TrackChanged() { if (Bump.Value < 1.02f) Bump.SetTarget(1.035f); }
}
