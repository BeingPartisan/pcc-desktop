// What the Web, Messages (Chat), Mail, Agents, Phone and Call tabs show, built on the WPF thread from PCC's
// island modules (IslandWeb, IslandAgents, IslandPhone, IslandCall) and the dashboard state IslandHost keeps,
// handed to the island as immutable snapshots. Rebuilt when a module says it changed, and twice a second
// (the dashboard state and Settings have no change event); the island is only told when something differs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Pcc.App.Island;
using SkiaSharp;
using CoreModel = Pcc.Core.Island.IslandModel;

namespace Pcc.App.Island2;

sealed record WebSite(string Name, string Url, SKImage? Favicon, bool Open, bool Audio);
sealed record WebSnap(IReadOnlyList<WebSite> Sites, bool CanAdd, bool DrawerShown, string? Current);

sealed record MessageItem(string Id, string From, string Head, string Text, string ChannelId);
sealed record MessagesSnap(string Label, IReadOnlyList<MessageItem> Items, string More, string Empty);
sealed record MailSnap(string Label, string Title, string From, int Count, string Empty);

sealed record AgentsSnap(IReadOnlyList<AgentInfo> Sessions, bool ClaudeOn, bool CodexOn, bool CodexInstalled);
sealed record PhoneSnap(bool Sharing, string Url, bool[][]? Qr, string Problem, int FilesReady, int Received, bool RemoteAllowed, int Remotes, string[]? Phones = null)
{
    public bool Connected => Phones is { Length: > 0 } || Remotes > 0;
    /// <summary>"Your phone is connected", "RMX3867 is connected", "2 phones connected (RMX3867, iPhone)".</summary>
    public string Who
    {
        get
        {
            var ps = Phones ?? [];
            var named = ps.Where(n => n != "").Distinct().ToArray();
            if (ps.Length <= 1) return named.Length == 1 ? named[0] + " is connected" : "Your phone is connected";
            return $"{ps.Length} phones connected" + (named.Length > 0 ? " (" + string.Join(", ", named) + ")" : "");
        }
    }
}
sealed record CallSnap(bool InCall, DateTime? Since, IReadOnlyList<string> Apps, IReadOnlyList<string> Cameras, bool Muted, string? Meeting, TimeSpan LastLength);

sealed partial class IslandFeed
{
    volatile WebSnap? _webSnap;
    volatile MessagesSnap? _msgSnap;
    volatile MailSnap? _mailSnap;
    volatile AgentsSnap? _agentsSnap;
    volatile PhoneSnap? _phoneSnap;
    volatile CallSnap? _callSnap;
    volatile string[] _webTabsOn = [];
    public WebSnap? WebState { get => _webSnap; set => _webSnap = value; }
    public MessagesSnap? MessagesState { get => _msgSnap; set => _msgSnap = value; }
    public MailSnap? MailState { get => _mailSnap; set => _mailSnap = value; }
    public AgentsSnap? AgentsState { get => _agentsSnap; set => _agentsSnap = value; }
    public PhoneSnap? PhoneState { get => _phoneSnap; set => _phoneSnap = value; }
    public CallSnap? CallState { get => _callSnap; set => _callSnap = value; }
    /// <summary>PCC's tab ids (web, messages, mail, agents, phone, call) that are switched on and have a module.</summary>
    public string[] WebTabsOn { get => _webTabsOn; set => _webTabsOn = value; }

    /// <summary>The island host, for the Web group's buttons. Touch only inside WebDo (the WPF thread).</summary>
    public IslandHost? WebHost;
    public void WebDo(Action<IslandHost> a) => OnUi(() => { if (WebHost is { } h) a(h); });
}

sealed partial class SkiaIsland
{
    DispatcherTimer? _webPoll;
    readonly Dictionary<ImageSource, SKImage?> _favicons = new();
    string _qrFor = "";
    bool[][]? _qr;
    string _webKey = "", _msgKey = "", _mailKey = "", _agKey = "", _phKey = "", _callKey = "", _tabsKey = "";
    int _agTicks;
    (bool, bool, bool) _hooks;
    IslandHost? _wired;

    partial void WireWeb()
    {
        _webPoll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _webPoll.Tick += (_, _) => PollWeb();
        _webPoll.Start();
        PollWeb();
    }

    void PollWeb()
    {
        var h = _host.IslandCtl;
        Feed.WebHost = h;
        if (h == null) return;
        Feed.Act ??= a => _host.IslandCtl?.OnAction(a);
        if (_wired != h)
        {
            // Modules say when they change; rebuild then too (not only on the poll).
            _wired = h;
            if (h.Web != null) h.Web.Changed += () => PollWeb();
            if (h.Agents != null) h.Agents.Changed += () => { _agTicks = 0; PollWeb(); };
            if (h.Phone != null) h.Phone.Changed += () => PollWeb();
            if (h.Call != null) h.Call.Changed += () => PollWeb();
        }
        bool changed = false;
        try
        {
            var on = new[] { "web", "messages", "mail", "agents", "phone", "call" }.Where(h.TabShown).ToArray();
            changed |= Set(ref _tabsKey, string.Join(",", on), () => Feed.WebTabsOn = on);
            if (h.Web is { } web) changed |= BuildWeb(web);
            changed |= BuildDash(h);
            if (h.Agents is { } ag) changed |= BuildAgents(ag);
            if (h.Phone is { } ph) changed |= BuildPhone(ph);
            if (h.Call is { } call) changed |= BuildCall(call);
        }
        catch (Exception) { }
        if (changed) Feed.Touch();
    }

    static bool Set(ref string key, string now, Action apply)
    {
        if (key == now) return false;
        key = now; apply();
        return true;
    }

    bool BuildWeb(IslandWeb web)
    {
        var sites = new List<WebSite>();
        foreach (var s in web._sites)
        {
            bool open = web._open.TryGetValue(s.Url, out var view);
            bool audio = false;
            try { audio = open && view!.CoreWebView2 is { } core && core.IsDocumentPlayingAudio; } catch { }
            SKImage? icon = null;
            if (web.IconFor(s.Url) is { } src)
            {
                if (!_favicons.TryGetValue(src, out icon)) _favicons[src] = icon = SkImages.From(src, 96);
            }
            sites.Add(new WebSite(s.Name, s.Url, icon, open, audio));
        }
        bool shown = web._drawer is { IsLoaded: true, IsVisible: true } d && d.WindowState != WindowState.Minimized;
        string? current = web._drawer?.Current is string u && web._open.ContainsKey(u) ? u : web._open.Keys.FirstOrDefault();
        string key = web._version + "|" + string.Join(",", sites.Select(x => x.Url + x.Open + x.Audio + (x.Favicon != null))) + "|" + shown + current;
        return Set(ref _webKey, key, () => Feed.WebState = new WebSnap(sites, web._sites.Count < 16, shown, current));
    }

    bool BuildDash(IslandHost h)
    {
        if (!h._hasState) return false;
        var state = h._state;
        var v = CoreModel.Build(state, Pcc.Core.Island.IslandMedia.None, null, null, DateTime.Now, "note");
        bool simple = state.ValueKind != JsonValueKind.Object || (state.TryGetProperty("keepSimple", out var k) && k.ValueKind == JsonValueKind.True);
        string emptyMsg = CoreModel.Say(simple, DateTime.Now, "No new messages", "No new messages. Nobody loves you (jk)", "Inbox zero, flex");
        string emptyMail = CoreModel.Say(simple, DateTime.Now, "No important emails", "No important emails. Adulting can wait", "Inbox chill, nothing important");
        var items = v.Messages.Select(m => new MessageItem(m.Id, m.From, m.Head, m.Text, m.ChannelId)).ToList();
        bool c1 = Set(ref _msgKey, v.MessagesLabel + "|" + string.Join("\n", v.Messages.Select(m => m.ToString())) + "|" + v.MessagesMore + "|" + emptyMsg,
            () => Feed.MessagesState = new MessagesSnap(v.MessagesLabel, items, v.MessagesMore, emptyMsg));
        var mail = v.Mail;
        bool c2 = Set(ref _mailKey, (mail?.ToString() ?? "") + "|" + v.MailCount + "|" + emptyMail,
            () => Feed.MailState = new MailSnap(mail?.Label ?? "", mail?.Title ?? "", mail?.From ?? "", mail == null ? 0 : Math.Max(1, v.MailCount), emptyMail));
        return c1 | c2;
    }

    bool BuildAgents(IslandAgents ag)
    {
        // Reading the hook files is disk work: on a change, then every 5 s.
        if (_agTicks-- <= 0) { _agTicks = 10; _hooks = (ag.Connected, ag.CodexConnected, IslandAgents.CodexInstalled); }
        var list = ag._agents.Values
            .OrderBy(a => a.State == IslandAgents.State.NeedsYou ? 0 : a.State == IslandAgents.State.Working ? 1 : 2).ThenByDescending(a => a.Since)
            .Select(a => new AgentInfo(a.Id, a.Tool == "Codex" ? AgentKind.Codex : AgentKind.Claude,
                a.State switch { IslandAgents.State.Working => AgentState.Working, IslandAgents.State.NeedsYou => AgentState.Waiting, _ => AgentState.Done },
                a.Note, new DateTimeOffset(a.Since), "", a.Project))
            .ToList();
        string key = string.Join("\n", list) + "|" + _hooks;
        return Set(ref _agKey, key, () => Feed.AgentsState = new AgentsSnap(list, _hooks.Item1, _hooks.Item2, _hooks.Item3));
    }

    bool BuildPhone(IslandPhone ph)
    {
        if (ph.Sharing && ph.Url != _qrFor)
        {
            _qrFor = ph.Url;
            try
            {
                using var gen = new QRCoder.QRCodeGenerator();
                using var data = gen.CreateQrCode(ph.Url, QRCoder.QRCodeGenerator.ECCLevel.M);
                var m = data.ModuleMatrix;
                int quiet = 4, n = m.Count - 2 * quiet;
                _qr = new bool[n][];
                for (int y = 0; y < n; y++) { _qr[y] = new bool[n]; for (int x = 0; x < n; x++) _qr[y][x] = m[y + quiet][x + quiet]; }
            }
            catch { _qr = null; }
        }
        int files = ph.Sharing ? ph._files().Count(File.Exists) : 0;
        var phones = ph.ConnectedPhones();
        string key = $"{ph.Sharing}|{ph.Url}|{ph._problem}|{files}|{ph._received}|{ph.RemoteAllowed}|{ph._remotes}|{string.Join(",", phones)}";
        return Set(ref _phKey, key, () => Feed.PhoneState = new PhoneSnap(ph.Sharing, ph.Url, ph.Sharing ? _qr : null, ph._problem, files, ph._received, ph.RemoteAllowed, ph._remotes, phones));
    }

    bool BuildCall(IslandCall call)
    {
        bool muted = false;
        try { muted = call.Mic?.Muted ?? false; } catch { }
        var apps = call._micApps.ToList();
        var cams = call._camApps.ToList();
        string? meeting = call.InCall ? call.MeetingLine() : null;
        string key = $"{call._since}|{string.Join(",", apps)}|{string.Join(",", cams)}|{muted}|{meeting}|{call._lastLength}";
        return Set(ref _callKey, key, () => Feed.CallState = new CallSnap(call.InCall, call._since, apps, cams, muted, meeting, call._lastLength));
    }
}
