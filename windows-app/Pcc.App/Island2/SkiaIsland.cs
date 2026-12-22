// Runs the new Skia island: makes its overlay window at the top of the main screen and keeps its
// feed up to date from PCC's watchers. The old WPF island stays until every tab is ported.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Pcc.App.Island;
using SkiaSharp;

namespace Pcc.App.Island2;

sealed partial class SkiaIsland : IDisposable
{
    public readonly IslandFeed Feed = new();
    readonly IslandOverlay _overlay;
    IslandScene? _scene;
    readonly MediaWatcher _media;
    readonly Host _host;
    string _artKey = "", _lyricsFor = "";
    List<Pcc.Core.Island.LyricLine>? _lyrics;
    SKImage? _art, _icon;

    public SkiaIsland(Host host, MediaWatcher media, Func<Kit, IslandFeed, IEnumerable<Tab>> tabs)
    {
        _host = host; _media = media;
        var src = PresentationSource.FromVisual(Application.Current.MainWindow ?? new Window());
        double dpi = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.25;
        double sw = SystemParameters.PrimaryScreenWidth * dpi;
        int w = (int)(480 * dpi), h = (int)(480 * dpi), x = (int)(sw / 2 - w / 2);
        _overlay = new IslandOverlay(() => _scene = new IslandScene(Feed, tabs), x, 0, w, h);
        Feed.Changed += _overlay.Invalidate;
        Feed.PlayPause = media.Toggle; Feed.Next = media.Next; Feed.Previous = media.Previous;
        media.Changed += OnMedia;
        OnMedia(media.Current);
        WirePccLook();
        WireHud();
        WireNotifications(); WireControls(); WireWeb();
    }

    // Each group of tabs wires its own data in its own file (Feeds/*.cs).
    partial void WireNotifications();
    partial void WireControls();
    partial void WireWeb();

    public IslandOverlay Overlay => _overlay;
    public string Describe() => $"hidden={_hidden} mini={_mini} desktop={_desktop} " + _overlay.Describe();

    // ---- PCC's own look: music look / bars / notch (kept as PCC has them) ----
    SKColor[] _album = { new(138, 180, 255), new(255, 143, 199), new(134, 198, 255) };
    bool _listening, _desktop, _mini, _hidden;
    System.Windows.Threading.DispatcherTimer? _lineTimer;

    long _hudStamp;

    void WireHud()
    {
        var ih = _host.IslandCtl;
        if (ih == null) return;
        if (ih._volume is { } vol)
            vol.Changed += (v, muted, ours) =>
            {
                if (ours || !ih.PopupsOn) return;
                Feed.Hud = new HudSnap("volume", v, muted, null, ++_hudStamp); Feed.Touch();
            };
        ih.Busy += (text, progress) => { Feed.Hud = new HudSnap("busy", progress ?? -1, false, null, ++_hudStamp, "", text); Feed.Touch(); };
        ih.Popped += p =>
        {
            if (p.Kind == "brightness" && p.Value is double b) { Feed.Hud = new HudSnap("brightness", (float)b, false, null, ++_hudStamp); Feed.Touch(); return; }
            if (p.Kind is "volume" or "notification") return;     // these have their own pop-ups here
            string icon = p.Kind switch
            {
                "battery" => p.Text.Contains("Charging", StringComparison.OrdinalIgnoreCase) ? "BatteryCharging" : "Battery",
                "bluetooth" => "Bluetooth",
                "caps" => "Type",
                "num" => "Keyboard",
                "copied" => "Copy",
                "shot" => "Image",
                "reminder" => "AlarmClock",
                "agent" => "Terminal",
                "phone" => "Smartphone",
                "mic" => p.Text.Contains("muted", StringComparison.OrdinalIgnoreCase) ? "MicOff" : "Mic",
                _ => "Bell",
            };
            bool alarm = p.Kind == "mic" && icon == "MicOff";
            Feed.Hud = new HudSnap("text", 0, alarm, null, ++_hudStamp, icon, p.Text, p.Side); Feed.Touch();
        };
        if (ih.Notifications is { } notes)
            notes.Arrived += n =>
            {
                if (!ih.PopupsOn) return;
                SKImage? icon = null;
                try { icon = SkImages.From(IslandNotifications.AppIcon(n.AppId), 72); } catch { }
                Feed.Hud = new HudSnap("notice", 0, false, new NoticeSnap(n.Order, n.App, n.AppId, n.Title, n.Body, new DateTimeOffset(n.At), icon, n.AppId != ""), ++_hudStamp);
                Feed.Touch();
            };
    }

    string _composeKey = "";
    bool _simple;
    long _composeStamp;

    void Result(string note, bool clear, bool stop) { Feed.ComposeResult = new ComposeResult(note, clear, stop, ++_composeStamp); Feed.Touch(); }

    /// <summary>The text box's send, as PCC's island did it (WPF thread).</summary>
    void SendCompose(string mode, string text, bool nudge)
    {
        var ih = _host.IslandCtl;
        if (ih == null) return;
        string Sent() => Pcc.Core.Island.IslandModel.SentNote(_simple, DateTime.Now, mode);
        switch (mode)
        {
            case "note": ih.OnAction(new { type = "quick-note", text }); Result(Sent(), true, true); return;
            case "task": ih.OnAction(new { type = "quick-task", text }); Result(Sent(), true, true); return;
            case "remind":
            {
                var r = ih.Reminders?.Add(text);
                if (r == null) Result("Add a time, like “in 20 min” or “at 6pm”", false, false);
                else Result("Reminder set " + Pcc.Core.Island.PlainReminder.When(r.At, DateTime.Now), true, true);
                return;
            }
            case "sum":
            {
                string? answer = null;
                if (Pcc.Core.Island.QuickMath.Eval(text) is double v) answer = Pcc.Core.Island.QuickMath.Format(v);
                else if (Pcc.Core.Island.QuickMath.Currency(text) is { } cur)
                {
                    if (Rates.Cached(cur.From, cur.To) is double rate) answer = Pcc.Core.Island.QuickMath.Format(Math.Round(cur.Amount * rate, 2)) + " " + cur.To;
                    else
                    {
                        Result("Getting today's rate…", false, false);
                        _ = Rates.Get(cur.From, cur.To).ContinueWith(_ => System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => SendCompose(mode, text, nudge))));
                        return;
                    }
                }
                if (answer == null) { Result(Pcc.Core.Island.QuickMath.Currency(text) != null ? "Couldn't get today's rate" : "That doesn't add up. Try 18% of 2400", false, false); return; }
                try { System.Windows.Clipboard.SetText(answer.Split(' ')[0].Replace(",", "")); } catch { }
                Result($"{answer}, copied", true, true);
                return;
            }
            default:
                if (nudge) ih.OnAction(new { type = "send-message", channelId = mode, text, kind = "nudge" });
                else ih.OnAction(new { type = "send-message", channelId = mode, text });
                Result(Sent(), !nudge, false);
                return;
        }
    }

    void UpdateLine()
    {
        var ih = _host.IslandCtl;
        PillLine? line = null;
        bool alert = false;
        if (ih?.State is { } st)
        {
            try
            {
                var v = Pcc.Core.Island.IslandModel.Build(st, Pcc.Core.Island.IslandMedia.None, ih.Update, ih.Nudge, DateTime.Now, Feed.ComposeMode);
                if (!v.Idle && !v.Pill.ShowsTrack && v.Pill.Text != "") line = new PillLine(v.Pill.Text, v.Pill.Side, v.Pill.Pulse);
                alert = v.Alert && line != null;
                string key = string.Join("|", v.Modes.Select(m => m.Id + m.Label + m.Placeholder)) + "#" + string.Join("\n", v.Thread) + "#" + string.Join(",", v.NudgeChips) + Feed.ComposeMode + v.Capture;
                if (key != _composeKey)
                {
                    _composeKey = key;
                    Feed.Compose = new ComposeSnap(v.Modes.ToArray(), v.Thread.ToArray(), v.NudgeChips.ToArray(), Feed.ComposeMode, v.Capture);
                    Feed.Touch();
                }
                _simple = st.TryGetProperty("keepSimple", out var ks) && ks.ValueKind == System.Text.Json.JsonValueKind.True;
            }
            catch { }
        }
        if (line != Feed.Line || alert != Feed.Alert) { Feed.Line = line; Feed.Alert = alert; Feed.Touch(); }
    }

    /// <summary>PCC's hide rules (from IslandHost): hidden by a rule or snoozed, over PCC itself, desktop in front.</summary>
    public void SetRules(bool hidden, bool mini, bool desktop)
    {
        if (hidden != _hidden) { _hidden = hidden; if (hidden) WithScene(s => s.Close()); _overlay.SetVisible(!hidden && !_aside); }
        if (mini != _mini || desktop != _desktop) { _mini = mini; _desktop = desktop; if (mini) WithScene(s => s.Close()); UpdateLook(); }
    }

    bool _aside;
    /// <summary>While Desktop mode's layout is being edited, its edit bar takes the island's place.</summary>
    public void StepAside(bool on)
    {
        if (on == _aside) return;
        _aside = on;
        if (on) WithScene(s => s.Close());
        _overlay.SetVisible(!on && !_hidden);
    }

    /// <summary>Puts the island at the top of a screen (null = the main one), left, centre or right.</summary>
    public void PlaceOn(Pcc.App.Platform.Monitor? screen, string position, string edge = "top")
    {
        var m = screen ?? Pcc.App.Platform.Monitors.Primary();
        if (m == null) return;
        int w = (int)(480 * m.Scale), h = (int)(480 * m.Scale);
        WithScene(s => { if (s.Model.Edge != edge) { s.Model.Edge = edge; s.Model.Refresh(); } });
        if (edge is "left" or "right")
        {
            var wk = m.Work;
            _overlay.Place(edge == "left" ? wk.Left : wk.Right - w, wk.Top + (wk.Bottom - wk.Top - h) / 2, w, h);
            return;
        }
        int left = m.Bounds.Left, right = m.Bounds.Right, margin = (int)(24 * m.Scale);
        int x = position switch { "left" => left + margin - (int)(76 * m.Scale), "right" => right - margin - w + (int)(76 * m.Scale), _ => (left + right) / 2 - w / 2 };
        _overlay.Place(Math.Max(left, Math.Min(x, right - w)), m.Bounds.Top, w, h);
    }

    void WirePccLook()
    {
        Feed.Bands = n => Pcc.App.Audio.AudioTap.Shared.Listening ? Pcc.App.Audio.AudioTap.Shared.Bands(n) : null;
        if (_host.IslandCtl is { } ih)
        {
            ih.StateChanged += _ => UpdateLook();
            ih.OptionsChanged += UpdateLook;
            Feed.Flag = ih.Flag; Feed.SetFlag = ih.SetFlag;
            ih.Celebrated += kind => WithScene(s => s.Celebrate(kind));
            ih.InUseChanged += () => { Feed.MicInUse = ih.MicInUse; Feed.CameraInUse = ih.CameraInUse; Feed.Touch(); };
            ih.OptionsChanged += () => OnMedia(_media.Current);
            Feed.MicInUse = ih.MicInUse; Feed.CameraInUse = ih.CameraInUse;
            ih.StateChanged += _ => UpdateLine();
        }
        // The line counts down (focus timer) and its clock moves: refresh it each second.
        _lineTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lineTimer.Tick += (_, _) => UpdateLine();
        _lineTimer.Start();
        Feed.ComposeRefresh = UpdateLine;
        Feed.ComposeSend = SendCompose;
        Feed.FilesDropped = (files, pin) => { var ih = _host.IslandCtl; if (pin && ih?.Launcher is { } l) l.PinPaths(files); else ih?.Shelf?.Add(files); };
        UpdateLook();
    }

    void UpdateLook()
    {
        var ih = _host.IslandCtl;
        string look = "off", colors = "album"; bool bars = false, themed = false;
        if (ih?.State is { } st)
        {
            if (st.TryGetProperty("musicLook", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.String && a.GetString() is { Length: > 0 } l) look = l;
            if (st.TryGetProperty("musicColors", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.String && b.GetString() is { Length: > 0 } co) colors = co;
            bars = st.TryGetProperty("musicBars", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.True;
            themed = ApplyColours(st);
        }
        Feed.Look = new PccLookSnap(look, colors, bars, ih?.Notch == true, _album, ih?.Options.Pet ?? "off", ih?.Options.Rest ?? "strip", _desktop, _mini, _mini && ih?.MiniSlim == true, _mini && ih?.MiniByRule == true && ih.Options.ShrinkBusy,
            ih?.Options.HoverOnly == true, ih?.Options.Blur == true, themed);
        bool want = _media.Current?.Playing == true && (bars || look != "off");
        if (want != _listening)
        {
            _listening = want;
            if (want) Pcc.App.Audio.AudioTap.Shared.Acquire(this); else Pcc.App.Audio.AudioTap.Shared.Release(this);
        }
        Feed.Touch();
    }
    /// <summary>Settings > Island colours: Classic (the island's black and white) or My theme (the dark version of
    /// PCC's colour theme: body, text, accent). Shared by every island. True when the theme is in use.</summary>
    static bool ApplyColours(System.Text.Json.JsonElement st)
    {
        static SKColor? Col(System.Text.Json.JsonElement o, string name) =>
            o.ValueKind == System.Text.Json.JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String && SKColor.TryParse(v.GetString(), out var c) ? c.WithAlpha(255) : null;
        bool themed = st.TryGetProperty("islandStyle", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.String && s.GetString() == "theme"
            && st.TryGetProperty("islandTheme", out var th) && th.ValueKind == System.Text.Json.JsonValueKind.Object && Col(th, "fill") != null;
        if (!themed) { Kit.Fill = Kit.ClassicFill; Kit.Ink = Kit.ClassicInk; Kit.Accent = Kit.ClassicAccent; return false; }
        var t = st.GetProperty("islandTheme");
        var fill = Col(t, "fill")!.Value;
        // Keep it readable whatever the theme: a dark body, light text, an accent that stands out from the body.
        if (Luma(fill) > 0.18) fill = Kit.Lerp(fill, SKColors.Black, 0.7f);
        var ink = Col(t, "ink") ?? Kit.ClassicInk;
        if (Contrast(ink, fill) < 7) ink = Kit.ClassicInk;
        var accent = Col(t, "accent") ?? Kit.ClassicAccent;
        for (int i = 0; i < 6 && Contrast(accent, fill) < 3.5; i++) accent = Kit.Lerp(accent, SKColors.White, 0.25f);
        Kit.Fill = fill; Kit.Ink = ink; Kit.Accent = accent;
        return true;
    }

    static double Luma(SKColor c)
    {
        static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.Red) + 0.7152 * L(c.Green) + 0.0722 * L(c.Blue);
    }
    static double Contrast(SKColor a, SKColor b) { double x = Luma(a), y = Luma(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    public string Adapter => _overlay.Adapter;

    /// <summary>Runs something on the island's thread with its scene (dev commands).</summary>
    public void WithScene(Action<IslandScene> a) => _overlay.Post(() => { if (_scene != null) a(_scene); });

    void OnMedia(MediaInfo? m)
    {
        // Music from apps chosen to be left out doesn't show (a browser's video, say).
        if (m != null && _host.IslandCtl?.Options.IgnoreApps.Any(a => a != "" && m.App.Contains(a, StringComparison.OrdinalIgnoreCase)) == true) m = null;
        if (m == null || (m.Title == "" && m.Artist == "")) { Feed.Media = null; return; }
        string key = m.Title + "|" + m.Artist + "|" + m.App + "|" + (m.Art?.GetHashCode() ?? 0);
        if (key != _artKey)
        {
            _artKey = key;
            _art = SkImages.From(m.Art, 320);
            try { _icon = SkImages.From(IslandNotifications.AppIcon(m.App), 64); } catch { _icon = null; }
            if (MusicLook.AlbumColors(m.Art) is { } cols) _album = Array.ConvertAll(cols, x => x.Sk());
        }
        bool wantLyrics = _host.IslandCtl?.Options.Lyrics == true && m.Title != "";
        string lkey = wantLyrics ? m.Title + "|" + m.Artist : "";
        if (lkey != _lyricsFor)
        {
            _lyricsFor = lkey; _lyrics = null;
            if (lkey != "")
            {
                var (t, a, d) = (m.Title, m.Artist, m.Duration);
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var got = await Pcc.Core.Island.Lyrics.Get(t, a, "", d);
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => { if (_lyricsFor == lkey && got != null) { _lyrics = got; if (Feed.Media is { } fm) Feed.Media = fm with { Lyrics = got }; Feed.Touch(); } }));
                });
            }
        }
        Feed.Media = new MediaSnap(m.Title, m.Artist, m.App, m.Playing, m.Position, m.Duration,
            m.PositionAt == default ? DateTimeOffset.Now : m.PositionAt, _art, _icon, true, true) { Lyrics = _lyrics };
        UpdateLook();
    }

    public void Dispose()
    {
        _media.Changed -= OnMedia;
        _lineTimer?.Stop();
        if (_listening) Pcc.App.Audio.AudioTap.Shared.Release(this);
        _overlay.Dispose();
    }
}
