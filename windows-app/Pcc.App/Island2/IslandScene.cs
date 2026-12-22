// The new island: a #0B0B0C rounded shape centred at
// the top, 6 DIP down, that springs between the closed pill and the 400-wide card; hover opens it
// after 0.15 s and leaving for 0.2 s closes it; the card's content cross-fades with the open progress;
// tabs switch by fading out, swapping and resizing; a 1 DIP white hairline (alpha 20) on top.
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed class IslandScene : IOverlayScene
{
    readonly Kit _k = new();
    readonly IslandFeed _feed;
    readonly IslandModel _m = new();
    readonly MediaTab _media;
    readonly PccLook _look = new();
    readonly PetPainter _pet = new();
    readonly ComposeBar _compose;
    float _composeH, _chatA;
    /// <summary>Asks the window to drag these files out (runs Windows' drag loop between frames).</summary>
    public Action<string[]>? DragOutWanted;
    SKPoint _downAt;
    bool _dragMaybe, _dropping;
    string _dnd = "";
    Panel? _dragTab;
    double _dragTabSince;
    public Action<bool>? KeyboardWanted { get => _compose.WantKeyboard; set => _compose.WantKeyboard = value; }
    HudSnap? _hud;
    // The busy pill's living Calypso ("Syncing your timetable"): thinks while PCC works, fills for downloads.
    readonly CalypsoMark _calypso = new();
    string _busyLast = "";
    long _hudSeen;
    double _hudUntil;
    float _hudA, _pillA, _shyA = 1;
    string _pill = "";
    readonly Dictionary<Panel, Tab> _tabs = new();
    float _stageW = 480, _stageH = 480;
    readonly Celebration _party = new();

    /// <summary>Confetti, a party glow or a dance (finished tasks, easter eggs, dev command).</summary>
    public void Celebrate(string kind) { var r = ShapeRect; _party.Start(kind, new SKPoint(r.MidX, r.MidY)); }
    double _now, _hoverSince = -1, _leftSince = -1;
    bool _animating = true, _pinned;
    float _wheelSum;
    Panel _drawnPanel;

    public IslandScene(IslandFeed feed, Func<Kit, IslandFeed, IEnumerable<Tab>> extraTabs)
    {
        _feed = feed;
        _media = new MediaTab(_k, feed);
        _tabs[Panel.Media] = _media;
        foreach (var t in extraTabs(_k, feed)) _tabs[t.Id] = t;
        _m.Allowed = p => _tabs.TryGetValue(p, out var t) && t.Available;
        _compose = new ComposeBar(_k, feed);
        feed.StartReply = ch => _compose.Reply(ch, _now);
        // Replying to someone: just the tab bar and the chat (the page steps aside).
        _m.HeightOf = p => (_compose.ChatMode(p) ? 34 : _tabs.TryGetValue(p, out var t) ? t.Height : 150) + _compose.Height(p);
        _m.Start(_tabs.Keys.FirstOrDefault(p => p != Panel.Media));
    }

    public IslandModel Model => _m;

    /// <summary>Opens and keeps the island open until Close (dev commands, clicks).</summary>
    public void Open(bool pin) { _pinned = pin; _m.Open(); }
    public void Close() { _pinned = false; _m.Close(); }
    public void SelectTab(Panel p) => _m.SelectTab(p);

    SKRect ShapeRect
    {
        get
        {
            float w = _m.W.Value * _m.Bump.Value, h = _m.H.Value * _m.Bump.Value;
            if (_m.Side)
            {
                // On a side edge: hugging that edge, halfway down.
                float sl = _m.Edge == "left" ? 0 : _stageW - w, st = MathF.Round((_stageH - h) / 2f);
                return new SKRect(sl, st, sl + w, st + h);
            }
            float left = (_stageW - w) / 2f;
            return new SKRect(left, _m.Top.Value, left + w, _m.Top.Value + h);
        }
    }

    /// <summary>The shape, or nothing while it's out of sight (hidden until pointed at), so the wheel isn't caught there.</summary>
    SKPaint? _shyPaint;
    public bool BlurOn => _feed.Look?.Blur == true;
    /// <summary>Where the frosted glass goes (dip, window space) its corner radius and how much it shows (0 = none).</summary>
    public (SKRect Rect, float Radius, float Alpha) Backdrop { get; private set; }

    public SKRect Bounds => _shyA > 0.05f ? ShapeRect : SKRect.Create(ShapeRect.MidX, ShapeRect.MidY, 0, 0);
    public string Describe() => $"shy={_shyA:0.##} mode={_m.Mode} strip={_m.Strip} mini={_m.Mini} dnd={_dnd} shape={ShapeRect} stage={_stageW} pointer={_k.Pointer}";

    /// <summary>The mouse pointer to show here: 0 arrow, 1 hand (something to click), 2 text cursor.</summary>
    public int CursorAt(float x, float y) => _k.HitAt(x, y) switch
    {
        null or { Kind: Hit.Body or Hit.None } => 0,
        { Kind: Hit.ComposeInput } => 2,
        _ => 1,
    };

    public bool Catches(float x, float y) => _shyA > 0.5f && (HoverZone().Contains(x, y) && (_m.Mode == Mode.Expanded || ShapeRect.Contains(x, y))) || (_dragMaybe && DropZone().Contains(x, y));

    /// <summary>While something is being dragged from elsewhere, a roomier target so a small resting island is easy to drop on.</summary>
    SKRect DropZone() { var r = ShapeRect; if (_m.Side) { r.Inflate(40, 40); return r; } r.Inflate(40, 0); r.Top = 0; r.Bottom = MathF.Max(r.Bottom, 40); return r; }

    static bool IsApp(string p) => System.IO.Path.GetExtension(p).ToLowerInvariant() is ".exe" or ".lnk" or ".url" or ".appref-ms";

    // ---------- drag and drop ----------
    public bool DragEnter(string[] files, float x, float y)
    {
        // Apps and shortcuts go to the Launcher (to pin), anything else to the Shelf.
        var to = Array.TrueForAll(files, IsApp) && _m.Allowed(Panel.Launcher) ? Panel.Launcher : Panel.Shelf;
        _dnd = $"enter {files.Length} to {to}";
        if (!_m.Allowed(to)) return false;
        _dropping = true;
        if (_compose.Focused) _compose.Stop();
        if (_m.Mode == Mode.Expanded) { if (_m.Panel is not (Panel.Shelf or Panel.Launcher)) _m.SelectTab(to); }
        else { _m.Start(to); _m.Open(); }
        return true;
    }

    public void DragOver(float x, float y)
    {
        // Resting a file on the Shelf or Launcher tab icon (a third of a second) switches to it, so you choose where it lands.
        Panel? over = _k.HitAt(x, y) is { Kind: Hit.Tab } h && (Panel)h.Index is Panel.Shelf or Panel.Launcher ? (Panel)h.Index : null;
        if (over != _dragTab) { _dragTab = over; _dragTabSince = _now; return; }
        if (over is { } t && t != _m.Panel && _now - _dragTabSince >= 0.35) _m.SelectTab(t);
    }

    public void DragLeave() => _dropping = false;

    public void Drop(string[] files, float x, float y)
    {
        _dropping = false;
        _dnd = $"drop {files.Length} on {_m.Panel}";
        bool pin = _m.Panel == Panel.Launcher;
        _feed.Do(() => _feed.FilesDropped?.Invoke(files, pin));
    }

    SKRect HoverZone()
    {
        var r = ShapeRect;
        if (_m.Side)
        {
            r.Inflate(12, 12);
            if (_m.Edge == "left") r.Left = 0; else r.Right = _stageW;
            return r;
        }
        if (_m.Mode == Mode.Expanded) { r.Inflate(12, 12); r.Top = 0; }
        return r;
    }

    /// <summary>Hidden until pointed at: how close the pointer must come for the island to show itself.</summary>
    SKRect NearZone()
    {
        var r = ShapeRect;
        r.Inflate(60, 40);
        if (_m.Side) { if (_m.Edge == "left") r.Left = 0; else r.Right = _stageW; }
        else r.Top = 0;
        return r;
    }

    // ---------- per frame ----------
    public bool Step(double dt, OverlayPointer p)
    {
        _now += dt;
        _k.Now = _now; _k.Dt = (float)Math.Clamp(dt, 0, 0.1);
        _k.Pointer = p.Inside ? new SKPoint(p.X, p.Y) : null;
        _k.PointerDown = p.LeftDown;

        var media = _feed.Media;
        bool hadMusic = _m.HasMusic;
        _m.HasMusic = media != null;
        if (hadMusic != _m.HasMusic) _m.Refresh();
        var lk = _feed.Look;
        bool notch = lk?.Notch == true;
        // PCC's resting looks: the thin strip when nothing's up (pet and desktop get the pill), and over PCC itself.
        var line = media == null && lk?.Mini != true ? _feed.Line : null;
        float lineW = 0;
        if (line != null)
        {
            // As wide as the line needs, 150 to 300 (PCC's pill).
            float tw = _k.Measure(_k.Body, line.Text), sw = line.Side == "" ? 0 : _k.Measure(_k.Mono, line.Side) + 10;
            lineW = Math.Clamp(MathF.Ceiling(30 + tw + sw + 16 + 2), 150, 300);
        }
        if (MathF.Abs(lineW - _m.LineWidth) > 0.5f) { _m.LineWidth = lineW; _m.Refresh(); }
        // HUD moments (volume, brightness, a new notification) take over the closed island for a moment.
        var hs = _feed.Hud;
        if (hs != null && hs.Stamp != _hudSeen && _m.Mode != Mode.Expanded)
        {
            _hudSeen = hs.Stamp; _hud = hs;
            _hudUntil = _now + (hs.Kind == "notice" ? 5 : hs.Kind == "busy" ? (hs.Text == "" ? 1.3 : 45) : hs.Kind is "battery" or "bluetooth" or "phone" or "agent" or "reminder" ? 2.5 : 1.4);
            if (hs.Kind == "busy")
            {
                if (hs.Text == "") { _calypso.Progress = null; _calypso.Mood = CalypsoMood.Still; }        // done: settle into the logo
                else if (hs.Level >= 0) _calypso.Progress = hs.Level;                                       // a download: fill toward a full moon
                else { _calypso.Progress = null; _calypso.Mood = CalypsoMood.Think; }
            }
            float hw = hs.Kind == "notice" ? 380 : hs.Kind == "busy" ? 256 : 236, hh = hs.Kind == "notice" ? 72 : 36;
            if (_m.HudW != hw || _m.HudH != hh) { _m.HudW = hw; _m.HudH = hh; _m.Refresh(); }
        }
        if (_hud != null && (_now > _hudUntil || _m.Mode == Mode.Expanded))
        {
            _hud = null; _m.HudW = _m.HudH = 0; _m.Refresh();
        }
        _hudA = _k.Smooth(_hudA, _hud != null ? 1 : 0, 12);
        // Live pills (the island's order): a call, then a working agent, then the focus timer.
        var call = _feed.CallState; var ag = _feed.AgentsState; var tmr = _feed.Today?.Timer;
        string pill = call is { InCall: true } ? "call"
            : ag != null && ag.Sessions.Any(s => s.State is AgentState.Working or AgentState.Waiting) ? "agent"
            : tmr is { Running: true } ? "timer" : "";
        // "Stay full while something's on": a timer, call or agent pill, or music playing, keeps the full island over a maximised window.
        bool busy = lk?.StayBusy == true && (pill != "" || media?.Playing == true);
        if (lk?.Mini == true && !busy) pill = "";
        if (pill != _pill)
        {
            _pill = pill;
            _m.PillW = pill switch { "call" => 186, "agent" => 290, "timer" => 150, _ => 0 };
            _m.Refresh();
        }
        _pillA = _k.Smooth(_pillA, _pill != "" ? 1 : 0, 12);
        if (_pill == "timer") _animating = true;
        if (_hud != null) _animating = true;
        if (_hud?.Kind == "busy") _calypso.Step((float)dt);
        // Mini (over PCC itself / shrink rule): the slim bar, a small handle with the music look, or the strip.
        string mini = lk?.Mini != true || _hud != null || busy ? ""
            : lk.Slim ? "slim"
            : media?.Playing == true && lk.Look != "off" ? "handle" : "strip";
        if (mini != _m.Mini) { _m.Mini = mini; _m.Refresh(); }
        bool strip = _hud == null && _pill == "" && media == null && line == null && lk != null && !lk.Mini && lk.Rest == "strip" && !lk.Desktop && lk.Pet == "off";
        if (strip != _m.Strip) { _m.Strip = strip; _m.Refresh(); }
        _m.Top.SetTarget(notch || ((strip || mini == "strip") && _m.Mode != Mode.Expanded) ? 0 : mini == "slim" && _m.Mode != Mode.Expanded ? 2 : IslandModel.TopOffset);
        bool lookOn = lk != null && lk.Look != "off" && media?.Playing == true && _m.Mode != Mode.Expanded && mini == "handle";   // only on the shrunk handle: over the full pill or notch it looks busy
        if (lookOn || _look.Visible) { _look.Step(_feed.Bands?.Invoke(16), lookOn, dt); _animating = true; }
        if (lk?.Bars == true && media?.Playing == true) _look.StepEq(_feed.Bands?.Invoke(4));
        // PCC's pet lives on the resting pill when nothing is up (music, open card).
        if (_pet.Step(lk?.Pet ?? "off", _m.Mode == Mode.Idle && !_m.HasMusic, dt)) _animating = true;
        _media.Update(media, _m.Mode == Mode.Expanded && _m.Shown == Panel.Media, _m.TrackChanged);

        // A drag from another app (button held, not pressed on us): give it a roomier target.
        _dragMaybe = p.LeftDown && _k.Pressed == null && !_k.PointerDown && p.Inside;
        // Dragging a Shelf file or a screenshot out: past 8 dip from where the button went down.
        if (_k.PointerDown && p.LeftDown && _k.Pressed is var (ph, pi) && SKPoint.Distance(new SKPoint(p.X, p.Y), _downAt) > 8)
        {
            string? path = ph == Hit.ShelfItem && _feed.Shelf is { } sh && pi >= 0 && pi < sh.Length ? sh[pi].Path
                : ph == Hit.CaptureCard && _tabs.TryGetValue(Panel.Launcher, out var lt) && lt is LauncherTab ltab ? ltab.CapturePath(pi) : null;
            if (path != null && DragOutWanted != null) { _k.Pressed = null; _k.PointerDown = false; _k.ClearHover(); DragOutWanted([path]); }
        }
        // Hover: open after 0.15 s in the zone, close 0.2 s after leaving it.
        bool inZone = p.Inside && HoverZone().Contains(p.X, p.Y);
        bool timing = false;
        if (_m.Mode != Mode.Expanded)
        {
            _leftSince = -1;
            if (!inZone) _hoverPaused = false;
            if (inZone && !_hoverPaused) { if (_hoverSince < 0) _hoverSince = _now; if (_now - _hoverSince >= (_m.Strip || _m.Mini != "" ? 0.4 : 0.15)) { _m.Open(); _hoverSince = -1; } else timing = true; }
            else _hoverSince = -1;
        }
        else
        {
            _hoverSince = -1;
            if (inZone || _pinned || p.LeftDown || _compose.Focused || _dropping) _leftSince = -1;
            else { if (_leftSince < 0) _leftSince = _now; if (_now - _leftSince >= 0.2) { _m.Close(); _leftSince = -1; } else timing = true; }
        }
        if (!_m.Allowed(_m.Panel) && _m.Mode == Mode.Expanded && _tabs.Keys.FirstOrDefault(_m.Allowed) is var first) _m.SelectTab(first);
        // Hidden until pointed at: out of sight unless the pointer is near, it's open, or something is worth seeing
        // (a pop-up, a live pill, a new message or the break reminder, a celebration, a file being dropped, typing).
        bool shy = lk?.Shy == true;
        bool show = !shy || _m.Mode == Mode.Expanded || _m.Q > 0.02f || _pinned || _hud != null || _pill != "" || _feed.Alert
            || _compose.Focused || _party.Active || _dropping || (p.Inside && NearZone().Contains(p.X, p.Y));
        float shyWas = _shyA;
        _shyA = _k.Smooth(_shyA, show ? 1 : 0, 10);
        if (MathF.Abs(_shyA - (show ? 1 : 0)) < 0.004f) _shyA = show ? 1 : 0;
        if (_shyA != shyWas) timing = true;

        _compose.Step(_m.Panel, _now, _m.Mode == Mode.Expanded);
        float chNow = _compose.Height(_m.Panel) + (_compose.ChatMode(_m.Panel) ? 10000 : 0);
        if (MathF.Abs(chNow - _composeH) > 0.5f) { _composeH = chNow; _m.Refresh(); }
        _chatA = _k.Smooth(_chatA, _compose.ChatMode(_m.Panel) ? 1 : 0, 14);
        if (_compose.Animating(_now) || (_chatA > 0.002f && _chatA < 0.998f)) _animating = true;
        _party.Step(dt, _stageH);
        if (_party.Active) _animating = true;
        _m.Step((float)dt);
        if (_m.Mode == Mode.Expanded && _tabs.TryGetValue(_m.Panel, out var tab)) tab.Step(_k.Dt);
        return _m.Moving || _animating || timing || inZone;
    }

    public void Draw(SKCanvas c, float widthDip, float heightDip)
    {
        _stageW = widthDip; _stageH = heightDip;
        _k.Animating = false;
        _k.ClearHits();
        if (_drawnPanel != _m.Panel) { _drawnPanel = _m.Panel; _k.ClearHover(); }

        var r = ShapeRect;
        float radius = _m.Radius;
        bool notch = _feed.Look?.Notch == true && !_m.Side;
        float flare = notch ? 10f * (1 - Math.Clamp(_m.Top.Value / 1f, 0, 1)) : 0;
        var lk0 = _feed.Look;
        // Frosted glass: Windows blurs what's behind the island's shape (the window's backdrop, see IslandBackdrop);
        // the body turns partly see-through so it shows. Not on the 4 DIP slim bar, nor while it dances.
        bool blur = lk0?.Blur == true && r.Height >= 8 && r.Width >= 8 && _shyA > 0.01f && _party.Wiggle == 0;
        if (blur)
        {
            // The blur is a rounded rectangle: where the drawn shape has square corners (against the screen edge,
            // under the notch's shoulders) it reaches past the window's edge, so only the shape's own curve shows.
            var br = r; br.Inflate(-0.5f, -0.5f);
            float ext = flare > 0.01f ? radius * flare / 10f : 0;
            if (_m.Side) { if (_m.Edge == "left") br.Left -= radius; else br.Right += radius; }
            else br.Top -= ext;
            Backdrop = (br, MathF.Max(0, MathF.Min(radius - 0.5f, MathF.Min(br.Width, br.Height) / 2f)), _shyA);
        }
        else Backdrop = (SKRect.Empty, 0, 0);
        if (_shyA <= 0.002f) { _animating = _party.Active; return; }   // hidden until pointed at: nothing to draw
        int shyLayer = -1;
        if (_shyA < 0.998f)
        {
            _shyPaint ??= new SKPaint();
            _shyPaint.Color = SKColors.White.WithAlpha((byte)(255 * _shyA));
            shyLayer = c.SaveLayer(_shyPaint);
        }
        using var path = _m.Side ? SidePath(r, radius, _m.Edge == "left") : IslandPath(r, radius, flare);
        int danced = c.Save();
        if (_party.Wiggle != 0) c.RotateDegrees(_party.Wiggle, r.MidX, r.MidY);
        _party.DrawGlow(c, path);
        _k.AddHit(Hit.Body, r);
        _k.FillP.Color = blur ? Kit.A(Kit.Fill, lk0!.Themed ? 0xB4 : 0xC0) : Kit.Fill;
        c.DrawPath(path, _k.FillP);
        if (blur && flare > 0.01f)
        {
            // The notch's shoulders sit outside the blur's rectangle: keep them solid.
            using var body = new SKPath();
            body.AddRoundRect(new SKRoundRect(new SKRect(r.Left, r.Top - radius, r.Right, r.Bottom), radius));
            using var shoulders = path.Op(body, SKPathOp.Difference);
            if (shoulders != null) { _k.FillP.Color = Kit.Fill; c.DrawPath(shoulders, _k.FillP); }
        }

        c.Save();
        c.ClipPath(path, SKClipOperation.Intersect, true);
        float q = _m.Q, K = _m.Side ? 0 : _m.CompactAlpha, x = _m.ContentAlpha;   // the side tab is too small for the resting content
        bool expanded = _m.Mode == Mode.Expanded;
        bool onMedia = _m.Panel == Panel.Media;
        var art = SKRect.Create(r.Left + _m.ArtX.Value, r.Top + _m.ArtY.Value, _m.ArtSize.Value, _m.ArtSize.Value);
        _media.ArtRect = art;
        if (_m.HasMusic)
        {
            _media.DrawBackground(c, r, onMedia, x, K, art);
            float miniOff = (_m.Mini != "" || _m.Side) && !expanded ? 0 : 1;   // the side tab is too thin for the art
            float artAlpha = (onMedia || !expanded ? 1 : K) * (expanded ? 1 : (1 - _hudA) * (1 - _pillA)) * miniOff;
            _media.DrawArt(c, art, _m.ArtRadius.Value, onMedia, x, artAlpha);
            var lk = _feed.Look;
            if (lk != null && lk.Look != "off" && _look.Visible)
            {
                // PCC's music look sits behind the pill's content, over its top 34 DIP.
                var colors = lk.Colors switch
                {
                    "accent" => new[] { Kit.Accent, Kit.Accent, Kit.Accent },
                    "rainbow" => Array.ConvertAll(Pcc.App.Island.MusicLook.Rainbow(Environment.TickCount64 / 1000.0), x => x.Sk()),
                    _ => lk.Album,
                };
                _look.Draw(c, new SKRect(r.Left, r.Top, r.Right, r.Top + MathF.Min(r.Height, 34)), lk.Look, colors, K * (1 - _hudA) * (1 - _pillA) * (_m.Mini == "handle" && !expanded ? 1 : 0));
            }
            _media.DrawCompact(c, r, K * (1 - _hudA) * (1 - _pillA) * miniOff, _m.ShowTitle, lk?.Bars == true ? _look : null);
        }
        if (_hud != null && _hudA > 0.001f)
        {
            float ha = _hudA * K;
            switch (_hud.Kind)
            {
                case "volume": IslandUi.VolumeHud(_k, c, r, ha, _hud.Level, _hud.Muted); break;
                case "brightness": IslandUi.BrightnessHud(_k, c, r, ha, (int)MathF.Round(_hud.Level * 100)); break;
                case "notice" when _hud.Notice != null: NotificationsTab.DrawBanner(_k, c, r, _hud.Notice, ha); break;
                case "text": IslandUi.TextHud(_k, c, r, ha, _hud.Icon, _hud.Text, _hud.Side, _hud.Muted ? new SKColor(255, 90, 80) : Kit.Ink); break;
                case "busy":
                    _calypso.Draw(c, SKRect.Create(r.Left + 14, r.MidY - 11, 22, 22), new SKColor(0xE9, 0xED, 0xF2, (byte)(255 * ha)));   // identity moonlight
                    IslandUi.TextHud(_k, c, r, ha, "", _hud.Text == "" ? _busyLast : (_busyLast = _hud.Text), "", Kit.Ink);
                    break;
            }
        }
        else if (_pill != "" && _pillA > 0.001f) DrawPill(c, r, _pillA * K);
        else if (!_m.HasMusic && _m.LineWidth > 0 && _feed.Line is { } ln && K > 0.001f) DrawLine(c, r, ln, K);
        else if (_m.Mini == "") _pet.Draw(c, r, _feed.Look?.Pet ?? "off", Kit.Ink, K);
        // Privacy dot: green for the camera, orange for the mic, on the resting island.
        if ((_feed.MicInUse || _feed.CameraInUse) && _m.Mini == "" && !_m.HasMusic && _hud == null && _pill == "" && K > 0.01f)
            _k.Circle(c, r.Right - 12, r.MidY, 3.5f, Kit.A(_feed.CameraInUse ? new SKColor(48, 209, 88) : new SKColor(255, 159, 10), 240 * K));
        if ((expanded || q > 0.3f) && x > 0.001f && _tabs.TryGetValue(_m.Panel, out var tab))
        {
            int hits = _k.HitCount, save = c.Save();
            float cbh = _compose.Height(_m.Panel);
            var tr = r; tr.Bottom -= cbh;
            try
            {
                // The page fades out of the way while a chat is open (and its buttons stop catching clicks).
                if (_chatA < 0.98f)
                {
                    int th = _k.HitCount, ts = c.Save();
                    c.ClipRect(tr);
                    tab.Draw(c, tr, x * (1 - _chatA));
                    c.RestoreToCount(ts);
                    if (_chatA > 0.3f) _k.DropHitsFrom(th);
                }
                if (cbh > 0) _compose.Draw(c, new SKRect(r.Left, tr.Bottom, r.Right, r.Bottom), _m.Panel, x, _now);
            }
            catch (Exception e) { _k.Text(c, "This tab hit a problem: " + e.Message, r.Left + 22, r.Top + 60, SKTextAlign.Left, _k.Caption, Kit.T(153, x)); }
            finally { c.RestoreToCount(save); }
            if (!expanded) _k.DropHitsFrom(hits);
            TabBar(c, r, x);
        }
        c.Restore();

        // The hairline border, on top.
        var b = r; b.Inflate(-0.5f, -0.5f);
        _k.StrokeP.StrokeWidth = 1; _k.StrokeP.Color = new SKColor(255, 255, 255, 20);
        using (var border = IslandPath(b, MathF.Max(0, radius - 0.5f), flare))
        {
            c.Save();
            if (flare > 0.01f) c.ClipRect(new SKRect(r.Left + 0.5f - flare + 1, r.Top, r.Right - 0.5f + flare - 1, r.Bottom + 2));
            c.DrawPath(border, _k.StrokeP);
            c.Restore();
        }
        c.RestoreToCount(danced);
        _party.DrawBits(c);
        if (shyLayer >= 0) c.RestoreToCount(shyLayer);
        _animating = _k.Animating || _party.Active;
    }

    void DrawPill(SKCanvas c, SKRect r, float a)
    {
        var now = DateTimeOffset.Now;
        switch (_pill)
        {
            case "call" when _feed.CallState is { } cs:
                IslandUi.CallPill(_k, c, r, a, cs.Muted, cs.Since is { } since ? DateTime.Now - since : TimeSpan.Zero, cs.Meeting ?? (cs.Apps.Count > 0 ? cs.Apps[0] : ""));
                break;
            case "agent" when _feed.AgentsState is { } ag:
                var s = ag.Sessions.FirstOrDefault(x => x.State == AgentState.Waiting) ?? ag.Sessions.First(x => x.State == AgentState.Working);
                IslandUi.AgentPill(_k, c, r, a, s, ag.Sessions, now);
                _animating = true;
                break;
            case "timer" when _feed.Today?.Timer is { } t:
                double left = Math.Max(0, (t.EndsAtMs - now.ToUnixTimeMilliseconds()) / 1000.0);
                float prog = t.Total > 0 ? (float)Math.Clamp(1 - left / t.Total, 0, 1) : 0;
                IslandUi.TimerPill(_k, c, r, a, prog, left, t.Break, false);
                break;
        }
    }

    /// <summary>PCC's closed-pill line: a dot (breathing when live), the text, and the side note (countdown, time).</summary>
    void DrawLine(SKCanvas c, SKRect r, PillLine ln, float a)
    {
        float cy = r.MidY;
        float pulse = ln.Pulse ? 0.55f + 0.45f * MathF.Sin((float)_now * 4f) : 1f;
        if (ln.Pulse) _animating = true;
        _k.FillP.Color = Kit.A(Kit.Accent, 255 * a * pulse);
        c.DrawCircle(r.Left + 18, cy, 3.5f, _k.FillP);
        float sideW = ln.Side == "" ? 0 : _k.Measure(_k.Mono, ln.Side);
        float right = r.Right - 16;
        if (sideW > 0) _k.Text(c, ln.Side, right, cy + 4, SKTextAlign.Right, _k.Mono, Kit.T(153, a));
        float maxW = right - (sideW > 0 ? sideW + 10 : 0) - (r.Left + 30);
        _k.Text(c, _k.Ellipsize(ln.Text, _k.Body, maxW), r.Left + 30, cy + 4.5f, SKTextAlign.Left, _k.Body, Kit.T(255, a));
    }

    /// <summary>The outline (spec 1.6): a rounded rectangle, or with the notch shape concave shoulders into the screen edge.</summary>
    /// <summary>On a side edge: square corners against the screen edge, round ones facing in.</summary>
    static SKPath SidePath(SKRect r, float radius, bool left)
    {
        float rr = MathF.Min(radius, MathF.Min(r.Width, r.Height) / 2f);
        var rr4 = new SKRoundRect();
        var z = new SKPoint(0, 0); var c = new SKPoint(rr, rr);
        // Corner order: top-left, top-right, bottom-right, bottom-left.
        rr4.SetRectRadii(r, left ? new[] { z, c, c, z } : new[] { c, z, z, c });
        var p = new SKPath(); p.AddRoundRect(rr4); return p;
    }

    static SKPath IslandPath(SKRect r, float radius, float flare)
    {
        var p = new SKPath();
        if (flare <= 0.01f) { p.AddRoundRect(new SKRoundRect(r, radius)); return p; }
        float L = r.Left, T = r.Top, R = r.Right, B = r.Bottom;
        float rr = MathF.Min(radius, MathF.Min(r.Width, r.Height) / 2f), f = MathF.Min(flare, (B - T) / 2f);
        p.MoveTo(L - f, T - 4f); p.LineTo(L - f, T);
        p.ArcTo(new SKRect(L - 2 * f, T, L, T + 2 * f), -90f, 90f, false);
        p.LineTo(L, B - rr);
        p.ArcTo(new SKRect(L, B - 2 * rr, L + 2 * rr, B), 180f, -90f, false);
        p.LineTo(R - rr, B);
        p.ArcTo(new SKRect(R - 2 * rr, B - 2 * rr, R, B), 90f, -90f, false);
        p.LineTo(R, T + f);
        p.ArcTo(new SKRect(R, T, R + 2 * f, T + 2 * f), 180f, 90f, false);
        p.LineTo(R + f, T - 4f);
        p.Close();
        return p;
    }

    static readonly Panel[] Order = { Panel.Media, Panel.Web, Panel.Notifications, Panel.Chat, Panel.Mail, Panel.Agents, Panel.Shelf, Panel.Clipboard,
        Panel.Widgets, Panel.Controls, Panel.Launcher, Panel.Deck, Panel.Tiles, Panel.Call };

    static string IconOf(Panel p) => p switch
    {
        Panel.Media => "Music", Panel.Web => "Globe", Panel.Notifications => "Bell", Panel.Chat => "MessageCircle", Panel.Mail => "Mail",
        Panel.Agents => "Terminal", Panel.Shelf => "Folder", Panel.Clipboard => "Clipboard", Panel.Widgets => "LayoutGrid",
        Panel.Controls => "SlidersHorizontal", Panel.Launcher => "GripHorizontal", Panel.Deck => "Smartphone", Panel.Tiles => "Gauge",
        Panel.Call => "Headphones", _ => "Square",
    };

    void TabBar(SKCanvas c, SKRect r, float alpha)
    {
        var tabs = Order.Where(_m.Allowed).ToArray();
        if (tabs.Length < 2) return;
        const float size = 12, pitch = 22, top = 7;
        float total = tabs.Length * pitch + 10;
        float x0 = r.MidX - total / 2f;
        float cy = r.Top + top + size / 2;
        for (int i = 0; i < tabs.Length; i++)
        {
            float cx = x0 + i * pitch;
            bool sel = tabs[i] == _m.Panel;
            _k.Icon(c, IconOf(tabs[i]), cx, cy, size * 1.25f, Kit.T(sel ? 255 : 102, alpha));
            if (sel)
            {
                float sq = MathF.Max(2, size * 0.22f);
                float scx = Kit.SnapCentre(c, cx, size * 1.25f);
                _k.PixelSquare(c, scx, cy + size * 0.5f + size * 0.32f, sq, Kit.A(Kit.Accent, 255 * alpha));
            }
            _k.AddHit(Hit.Tab, SKRect.Create(cx - pitch / 2, r.Top, pitch, top + size + 8), (int)tabs[i]);
        }
        float gx = x0 + tabs.Length * pitch + 10;
        _k.Rect(c, SKRect.Create(gx - pitch / 2 - 5 - 0.5f, cy - size * 0.45f, 1, size * 0.9f), Kit.T(46, alpha));
        _k.Icon(c, "Settings", gx, cy, size * 1.15f, Kit.T(102, alpha));
        _k.AddHit(Hit.Settings, SKRect.Create(gx - pitch / 2, r.Top, pitch, top + size + 8));
    }

    // ---------- input ----------
    public void MouseDown(float x, float y, bool right)
    {
        var h = _k.HitAt(x, y);
        _k.Pressed = h is { } hh ? (hh.Kind, hh.Index) : null;
        _k.PointerDown = true;
        _downAt = new SKPoint(x, y);
        if (h is { } d && _tabs.TryGetValue(_m.Panel, out var tab)) tab.Down(d.Kind, d.Index, new SKPoint(x, y));
    }

    // The island closes first: it sits above everything, so an open one would cover the menu.
    // Hovering would open it again straight away, so that waits until the pointer has left.
    void ShowMenu() { if (_feed.Menu == null) return; Close(); _hoverPaused = true; _feed.Do(_feed.Menu); }
    bool _hoverPaused;

    public void MouseUp(float x, float y, bool right)
    {
        var pressed = _k.Pressed;
        _k.PointerDown = false;
        var h = _k.HitAt(x, y);
        _k.Pressed = null;
        if (h is null && right) { ShowMenu(); return; }   // a gap on the island, e.g. between the tab icons
        if (h is not { } hit) return;
        // Sliders and the progress bar finish wherever the button comes up.
        if (pressed is { } pr && pr.Item1 is Hit.Progress or Hit.BrightnessSlider or Hit.VolumeSlider or Hit.MusicVolume) hit = (pr.Item1, pr.Item2, hit.Rect);
        else if (pressed != (hit.Kind, hit.Index)) return;
        var pt = new SKPoint(x, y);
        if (hit.Kind is Hit.ComposeMode or Hit.ComposeInput or Hit.ComposeSend or Hit.ComposeNudge) { _compose.Click(hit.Kind, hit.Index, _m.Panel, _now); return; }
        if (_compose.Focused) _compose.Stop();
        // Right-click on the island itself (not on something in a tab) opens PCC's menu. Hovering opens the
        // island first, so this has to work open as well as closed.
        if (right && (hit.Kind is Hit.Body or Hit.Tab or Hit.Settings || (hit.Kind is Hit.Notification && _m.Mode != Mode.Expanded)))
        { ShowMenu(); return; }
        switch (hit.Kind)
        {
            case Hit.Tab: _m.SelectTab((Panel)hit.Index); return;
            case Hit.Settings: _feed.Do(_feed.OpenSettings); return;
            case Hit.Body: if (_m.Mode != Mode.Expanded) _m.Open(); return;
            case Hit.Notification when _m.Mode != Mode.Expanded: _m.Open(); _m.SelectTab(Panel.Notifications); return;
            case Hit.AgentPill when _m.Mode != Mode.Expanded: _m.Open(); _m.SelectTab(Panel.Agents); return;
            case Hit.MicToggle when _m.Mode != Mode.Expanded:
                if (_tabs.TryGetValue(Panel.Call, out var callTab)) callTab.Click(hit.Kind, hit.Index, pt, right);
                return;
        }
        if (_m.Panel == Panel.Media && _media.Click(hit.Kind, hit.Index, pt, right)) return;
        if (_tabs.TryGetValue(_m.Panel, out var tab)) tab.Click(hit.Kind, hit.Index, pt, right);
    }

    public void Char(char ch) => _compose.Char(ch, _now);
    public void Key(int vk, bool ctrl) => _compose.Key(vk, ctrl, _now);
    public void FocusLost() => _compose.Stop();

    double _tabScrolledAt = -10;
    Panel? _scrolls;

    public void Wheel(float x, float y, int delta, bool horizontal)
    {
        if (_m.Mode != Mode.Expanded) return;
        if (_tabs.TryGetValue(_m.Panel, out var tab) && tab.Wheel(-delta / 120f, horizontal)) { _wheelSum = 0; _tabScrolledAt = _now; _scrolls = _m.Panel; return; }
        if (horizontal) return;
        // A tab that scrolls doesn't flip to the next one just by reaching its end: stop for a moment,
        // then keep scrolling (two notches).
        bool scrolls = _scrolls == _m.Panel;
        if (scrolls && _now - _tabScrolledAt < 0.65) { _tabScrolledAt = _now; _wheelSum = 0; return; }
        if (_wheelSum != 0 && MathF.Sign(_wheelSum) != Math.Sign(delta)) _wheelSum = 0;
        _wheelSum += delta;
        if (MathF.Abs(_wheelSum) < (scrolls ? 240 : 120)) return;
        int dir = _wheelSum <= 0 ? 1 : -1;
        _wheelSum = 0;
        var tabs = Order.Where(_m.Allowed).ToList();
        if (tabs.Count < 2) return;
        int i = tabs.IndexOf(_m.Shown);
        _m.SelectTab(tabs[((i < 0 ? 0 : i) + dir + tabs.Count) % tabs.Count]);
    }
}
