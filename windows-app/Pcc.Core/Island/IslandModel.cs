// What the island shows, worked out from the dashboard's snapshot, what's playing, an update and a
// break nudge: a straight port of Electron PCC's renderer/island/island.js (render()), so the
// native island says exactly the same things in the same order, in PCC's voice. No drawing here;
// IslandWindow draws it. Kept free of WPF so it can be tested.
using System.Globalization;
using System.Text.Json;

namespace Pcc.Core.Island;

public sealed record IslandMedia(string Status, string Title, string Artist)   // status: playing | paused | none
{
    public static readonly IslandMedia None = new("none", "", "");
    public bool Playing => Status == "playing";
    public bool Has => Status != "none" && (Title != "" || Artist != "");
}
public sealed record IslandUpdate(string State, string Version, double Percent);   // available | downloading | downloaded
public sealed record IslandNudge(int Minutes);

public sealed record Line(string Text, string Side, bool Pulse, bool Beat, bool ShowsTrack);
public sealed record MessageCard(string Id, string From, string Head, string Text, string ChannelId, string Channel);
public sealed record Pair(string Left, string Right, bool Shared = false);
public sealed record ComposeMode(string Id, string Label, string Placeholder, string Button);

public sealed class IslandView
{
    public Line Pill = new("", "", false, false, false);
    public (string Label, string Title, string? Button, string? Action)? Update;
    public (string Title, string Label)? Nudge;
    public string MessagesLabel = "";
    public List<MessageCard> Messages = [];
    public string MessagesMore = "";
    public string PresenceLabel = "";
    public List<Pair> Presence = [];
    public string CountdownsLabel = "";
    public List<Pair> Countdowns = [];
    public string TimerLabel = "", TimerTime = "", TimerButton = "";
    public bool TimerRunning;
    public (string Label, string Title, string Sub)? Class;
    public (string Label, string Title, string Artist)? Media;
    public (string Label, string Title, string From)? Mail;
    public int MailCount;
    public string WorkspacesLabel = "";
    public List<(string Id, string Name)> Workspaces = [];
    public string Quote = "", QuoteAuthor = "";
    public string FootLabel = "", Hide30 = "", Hide120 = "";
    public List<ComposeMode> Modes = [];
    public List<(string From, string Text, bool Mine)> Thread = [];
    public List<string> NudgeChips = [];
    public bool Wish;
    /// <summary>A message that just came in (or the break nudge) holds the pill: worth showing even on a shy island.</summary>
    public bool Alert;
    /// <summary>Nothing's happening (the pill would only show a quote and the clock).</summary>
    public bool Idle;
    public string Accent = "", AccentInk = "";
    public string MusicLook = "off", MusicColors = "album", Visualizer = "off", VisualizerLayer = "wallpaper";
    public bool MusicBars, Capture;
}

public static class IslandModel
{
    const int SoonMinutes = 30;          // a class this close takes over the pill
    const long FreshMs = 12000;          // a new message holds the pill this long

    /// <summary>PCC's voice: the plain line with "Keep it simple", otherwise a cheeky one, steady for the day.</summary>
    public static string Say(bool simple, DateTime now, string plain, params string[] funny)
    {
        if (simple || funny.Length == 0) return plain;
        // FNV-1a over the same text Electron hashes (its Date.toDateString(), e.g. "Wed Dec 09 2026").
        var key = plain + "|" + funny[0] + "|" + now.ToString("ddd MMM dd yyyy", CultureInfo.InvariantCulture);
        uint h = 2166136261;
        foreach (char c in key) { h ^= c; h = unchecked(h * 16777619); }
        return funny[h % (uint)funny.Length];
    }

    static string Pad(long n) => n.ToString("00", CultureInfo.InvariantCulture);
    public static string MmSs(long seconds) => $"{Pad(seconds / 60)}:{Pad(seconds % 60)}";
    public static string Away(long minutes) => minutes >= 60 ? $"{minutes / 60}h {minutes % 60}m" : $"{minutes}m";

    public static string Clock(long ms, bool h24)
    {
        var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        if (h24) return $"{Pad(d.Hour)}:{Pad(d.Minute)}";
        return $"{(d.Hour % 12 == 0 ? 12 : d.Hour % 12)}:{Pad(d.Minute)} {(d.Hour < 12 ? "AM" : "PM")}";
    }

    // --- reading the snapshot gently (missing fields are fine) ---
    static JsonElement P(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) ? v : default;
    static string S(JsonElement o, string name) => P(o, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";
    static double N(JsonElement o, string name) => P(o, name) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : 0;
    static bool B(JsonElement o, string name) => P(o, name).ValueKind == JsonValueKind.True;
    static IEnumerable<JsonElement> A(JsonElement o, string name) => P(o, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];

    public static IslandView Build(JsonElement state, IslandMedia media, IslandUpdate? update, IslandNudge? nudge, DateTime now, string composeMode, string sentNote = "")
    {
        var v = new IslandView();
        bool simple = B(state, "keepSimple") || state.ValueKind != JsonValueKind.Object;
        string Say(string plain, params string[] funny) => IslandModel.Say(simple, now, plain, funny);
        long nowMs = new DateTimeOffset(now).ToUnixTimeMilliseconds();
        bool h24 = B(state, "clock24");
        string clock(long ms) => Clock(ms, h24);

        v.Accent = S(state, "accent"); v.AccentInk = S(state, "accentInk");
        v.MusicLook = S(state, "musicLook") is { Length: > 0 } ml ? ml : "off";
        v.MusicColors = S(state, "musicColors") is { Length: > 0 } mc ? mc : "album";
        v.Visualizer = S(state, "visualizer") is { Length: > 0 } vz ? vz : "off";
        v.VisualizerLayer = S(state, "visualizerLayer") is { Length: > 0 } vl ? vl : "wallpaper";
        v.MusicBars = B(state, "musicBars");
        v.Capture = B(state, "capture");

        // The class to feature: on now, otherwise the next one today.
        var classes = A(state, "classes").Where(c => N(c, "end") > nowMs).ToList();
        (JsonElement c, bool on, long minutes)? cls = null;
        var current = classes.FirstOrDefault(c => N(c, "start") <= nowMs);
        if (current.ValueKind == JsonValueKind.Object) cls = (current, true, (long)Math.Ceiling((N(current, "end") - nowMs) / 60000));
        else if (classes.Count > 0) cls = (classes[0], false, (long)Math.Ceiling((N(classes[0], "start") - nowMs) / 60000));

        var timer = P(state, "timer");
        bool running = B(timer, "running");
        long seconds = running ? Math.Max(0, (long)Math.Ceiling((N(timer, "endsAt") - nowMs) / 1000)) : (long)N(timer, "remaining");
        var messages = A(state, "messages").ToList();
        var message = messages.FirstOrDefault();
        bool hasMessage = message.ValueKind == JsonValueKind.Object;
        bool fresh = hasMessage && nowMs - N(message, "at") < FreshMs;
        int unread = (int)N(state, "unreadCount");
        string more = unread > 1 ? $"+{unread - 1}" : "";
        bool updateReady = update?.State == "downloaded";
        var presence = A(state, "presence").Where(p => N(p, "until") > nowMs).ToList();
        var countdowns = A(state, "countdowns").ToList();
        var soon = countdowns.FirstOrDefault(c => B(c, "soon"));
        var mail = P(state, "mail");
        int mailCount = (int)N(mail, "count");
        v.MailCount = mailCount;
        v.Wish = now.Hour % 12 == 11 && now.Minute == 11;

        // --- the pill: the first of these that applies ---
        string text, side = "";
        bool pulse = false, track = false;
        if (fresh) { text = $"{S(message, "from")}: {S(message, "text")}"; side = more; pulse = true; }
        else if (running)
        {
            text = S(timer, "mode") == "break" ? Say("Break", "Chill break", "Break, yaar") : Say("Focus", "Locked in", "Grinding");
            side = MmSs(seconds); pulse = true;
        }
        else if (v.Wish) { text = "Make a wish"; side = "11:11"; pulse = true; }
        else if (nudge != null) text = Say("Time for a short break", "Touch grass, bro", "Break time, legend", "Go stretch, yaar");
        else if (cls is { on: true } on) { text = S(on.c, "subject"); side = $"{Away(on.minutes)} left"; pulse = true; }
        else if (cls is { } next && next.minutes <= SoonMinutes) { text = S(next.c, "subject"); side = $"in {Away(next.minutes)}"; }
        else if (hasMessage) { text = $"{S(message, "from")}: {S(message, "text")}"; side = more; }
        else if (media.Playing && media.Has) { text = media.Title != "" ? media.Title : media.Artist; side = v.MusicBars ? "" : "♪"; track = true; }
        else if (updateReady) text = Say($"Update {update!.Version} is ready", $"{update.Version} ready, restart pls", $"Update {update.Version} ready, bro");
        else if (update?.State == "available") text = Say($"Update {update.Version} available", $"Update {update.Version} just dropped", $"New drip: {update.Version}");
        else if (soon.ValueKind == JsonValueKind.Object) { text = S(soon, "title"); side = S(soon, "text"); }
        else if (mailCount > 0) text = mailCount == 1 ? S(P(mail, "latest"), "subject") : Say($"{mailCount} important emails", $"{mailCount} important emails, ugh", $"{mailCount} emails want you");
        else { text = S(state, "quote") is { Length: > 0 } q ? q : Say("All quiet", "All quiet. Suspicious.", "Nothing’s up. Enjoy it"); side = clock(nowMs); v.Idle = true; }
        v.Pill = new Line(text, side, pulse, fresh && B(message, "nudge"), track);
        v.Alert = fresh || v.Wish || (nudge != null && !running);

        // --- rows ---
        if (update != null)
        {
            v.Update = update.State switch
            {
                "available" => (Say("Update available", "Fresh update dropped", "New update, who dis"), $"Version {update.Version}", "Download", "update-download"),
                "downloading" => (Say("Downloading update", "Downloading the goods", "Downloading, hold up"), $"Version {update.Version} · {Math.Round(update.Percent)}%", null, null),
                _ => (Say("Update ready", "Update ready, restart pls", "Cooked and ready to install"), $"Version {update.Version}", "Restart", "update-install"),
            };
        }
        if (nudge != null)
            v.Nudge = (Say("Stretch, look away, get some water", "Stretch, blink, hydrate. You’re not a robot, bro", "Go touch some grass (or at least some water)", "Stand up yaar, your spine is filing a complaint"),
                Say($"You've been at it for about {Away(nudge.Minutes)}", $"Grinding for {Away(nudge.Minutes)} straight, damn bro", $"{Away(nudge.Minutes)} non-stop? Okay, topper", $"{Away(nudge.Minutes)} in. Your chair needs a break from you"));

        if (hasMessage)
        {
            v.MessagesLabel = unread == 1 ? Say("1 new message", "1 new message, someone remembered you", "1 new message, popular much?")
                : Say($"{unread} new messages", $"{unread} new messages, Mr. Popular", $"{unread} new messages, people need you bro");
            foreach (var m in messages.Take(4))
            {
                string from = S(m, "from"), channel = S(m, "channel");
                v.Messages.Add(new MessageCard(S(m, "id"), from, (channel != from ? " · " + channel : "") + " · " + clock((long)N(m, "ts")), S(m, "text"), S(m, "channelId"), channel));
            }
            int left = unread - v.Messages.Count;
            if (left > 0) v.MessagesMore = Say($"and {left} more on the Messages page", $"and {left} more on the Messages page, you’re famous");
        }

        v.PresenceLabel = Say("Right now", "Who’s grinding", "The squad right now");
        foreach (var p in presence)
        {
            long minutes = Math.Max(1, (long)Math.Ceiling((N(p, "until") - nowMs) / 60000));
            v.Presence.Add(new Pair(S(p, "from"), (S(p, "state") == "break" ? Say("on a break", "chilling", "on a break, lucky") : Say("focusing", "locked in", "grinding")) + $" · {Away(minutes)} left"));
        }
        v.CountdownsLabel = Say("Countdowns", "Countdowns (no pressure)", "Days till the drama");
        foreach (var c in countdowns) v.Countdowns.Add(new Pair(S(c, "title"), S(c, "text"), B(c, "shared")));

        v.TimerRunning = running;
        v.TimerLabel = running ? (S(timer, "mode") == "break" ? Say("Break", "Break, you earned it", "Chill break") : Say("Focus session", "Locked in, don’t disturb", "Grind mode on"))
            : Say("Focus timer", "Focus timer (go on, press it)", "Focus timer, if you dare");
        v.TimerTime = MmSs(seconds);
        v.TimerButton = running ? "Pause" : "Start";

        if (cls is { } k)
        {
            long start = (long)N(k.c, "start"), end = (long)N(k.c, "end");
            v.Class = (k.on ? Say($"On now · ends {clock(end)}", $"On now · freedom at {clock(end)}", $"On now · ends {clock(end)}, stay awake")
                    : Say($"Next class · {clock(start)} (in {Away(k.minutes)})", $"Next class · {clock(start)} (in {Away(k.minutes)}, don’t bunk)", $"Next class · {clock(start)} (in {Away(k.minutes)}, chalo)"),
                S(k.c, "subject"), S(k.c, "room"));
        }

        if (media.Has)
            v.Media = (media.Playing ? Say("Playing", "Vibing to", "Now bumping") : Say("Paused", "Paused (vibe on hold)", "Paused, bro"),
                media.Title != "" ? media.Title : Say("Unknown track", "Mystery banger", "Some track, no name"), media.Artist);

        if (mailCount > 0)
            v.Mail = (mailCount == 1 ? Say("1 important email", "1 important email, adulting calls", "1 important email, ugh")
                    : Say($"{mailCount} important emails", $"{mailCount} important emails, adulting calls", $"{mailCount} important emails, ugh"),
                S(P(mail, "latest"), "subject"), S(P(mail, "latest"), "from"));

        v.WorkspacesLabel = Say("Workspaces", "Workspaces (pick your poison)", "Your setups");
        foreach (var w in A(state, "workspaces")) v.Workspaces.Add((S(w, "id"), S(w, "name")));
        v.Quote = S(state, "quote"); v.QuoteAuthor = S(state, "quoteAuthor");
        v.FootLabel = Say("In the way?", "Blocking your view, bro?", "Too much island?", "Need some space? Rude, but okay");
        v.Hide30 = Say("Hide 30 min", "Ghost me 30 min");
        v.Hide120 = Say("Hide 2 hours", "Ghost me 2 hours");

        // --- the text box: notes and tasks (if quick capture is on), then one entry per channel ---
        if (v.Capture)
        {
            v.Modes.Add(new ComposeMode("note", "Note", Say("Jot a quick note…", "Dump that big-brain thought…", "Write it before you forget, bro…", "Quick, before it’s gone…"), "Add"));
            v.Modes.Add(new ComposeMode("task", "Task", Say("Add a task…", "What are we procrastinating next…", "Add a task (you’ll do it, trust)…", "Another thing to do, yaar…"), "Add"));
        }
        foreach (var ch in A(state, "channels"))
        {
            string name = S(ch, "name");
            v.Modes.Add(new ComposeMode(S(ch, "id"), name, Say($"Message {name}…", $"Say something to {name}…", $"Slide into {name}…", $"Bug {name}…"), "Send"));
        }
        var mode = v.Modes.FirstOrDefault(m => m.Id == composeMode) ?? v.Modes.FirstOrDefault();
        if (mode != null)
        {
            bool isChannel = mode.Id is not ("note" or "task");
            if (isChannel)
            {
                foreach (var t in A(P(state, "threads"), mode.Id)) v.Thread.Add((S(t, "from"), S(t, "text"), B(t, "mine")));
                foreach (var n in A(state, "nudges")) if (n.ValueKind == JsonValueKind.String) v.NudgeChips.Add(n.GetString()!);
            }
            if (sentNote != "") v.Modes[v.Modes.IndexOf(mode)] = mode with { Placeholder = sentNote };
        }
        return v;
    }

    /// <summary>The confirmation shown in the text box after sending.</summary>
    public static string SentNote(bool simple, DateTime now, string mode) => mode switch
    {
        "note" => Say(simple, now, "Saved to Notes", "Saved to Notes. Big brain move", "Saved to Notes, noted (lol)"),
        "task" => Say(simple, now, "Added to Tasks", "Added to Tasks. Future you says thanks", "Added to Tasks, now actually do it"),
        _ => Say(simple, now, "Sent", "Sent, bro", "Sent. Yeeted"),
    };
}
