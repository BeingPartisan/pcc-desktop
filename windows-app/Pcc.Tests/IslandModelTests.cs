// The island says what Electron PCC's island says: the same voice picks (checked against
// JavaScript's own hash for 9 Dec 2026) and the same order of what takes the pill.
using System.Text.Json;
using Pcc.Core.Island;

namespace Pcc.Tests;

public class IslandModelTests
{
    static readonly DateTime Day = new(2026, 12, 9, 14, 0, 0, DateTimeKind.Local);
    static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
    static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Voice_picks_the_same_line_as_JavaScript()
    {
        Assert.Equal("Grinding", IslandModel.Say(false, Day, "Focus", "Locked in", "Grinding"));
        Assert.Equal("Nothing’s up. Enjoy it", IslandModel.Say(false, Day, "All quiet", "All quiet. Suspicious.", "Nothing’s up. Enjoy it"));
        Assert.Equal("Blocking your view, bro?", IslandModel.Say(false, Day, "In the way?", "Blocking your view, bro?", "Too much island?", "Need some space? Rude, but okay"));
        Assert.Equal("Go touch some grass (or at least some water)", IslandModel.Say(false, Day, "Stretch, look away, get some water", "Stretch, blink, hydrate. You’re not a robot, bro", "Go touch some grass (or at least some water)", "Stand up yaar, your spine is filing a complaint"));
        Assert.Equal("Focus", IslandModel.Say(true, Day, "Focus", "Locked in", "Grinding"));
    }

    [Fact]
    public void The_pill_shows_the_most_relevant_thing_first()
    {
        string state(string extra) => "{\"keepSimple\":true,\"timer\":{\"running\":false,\"remaining\":1500},\"mail\":{\"count\":0},\"quote\":\"\"" + extra + "}";
        var none = IslandMedia.None;
        var playing = new IslandMedia("playing", "Champ Anthem", "Godfather");

        // Nothing at all: the clock.
        var v = IslandModel.Build(J(state("")), none, null, null, Day, "note");
        Assert.Equal("All quiet", v.Pill.Text);
        Assert.Equal("2:00 PM", v.Pill.Side);

        // Music beats mail; mail beats the clock.
        Assert.Equal("Champ Anthem", IslandModel.Build(J(state(",\"mail\":{\"count\":2}")), playing, null, null, Day, "note").Pill.Text);
        Assert.Equal("2 important emails", IslandModel.Build(J(state(",\"mail\":{\"count\":2}")), none, null, null, Day, "note").Pill.Text);

        // A class in 20 minutes beats music; one on now says how long is left.
        var soon = $",\"classes\":[{{\"subject\":\"Torts\",\"room\":\"R4\",\"start\":{Ms(Day.AddMinutes(20))},\"end\":{Ms(Day.AddMinutes(80))}}}]";
        var p = IslandModel.Build(J(state(soon)), playing, null, null, Day, "note").Pill;
        Assert.Equal(("Torts", "in 20m"), (p.Text, p.Side));
        p = IslandModel.Build(J(state(soon)), none, null, null, Day.AddMinutes(30), "note").Pill;
        Assert.Equal(("Torts", "50m left", true), (p.Text, p.Side, p.Pulse));

        // A running timer beats the class; a fresh message beats everything.
        var timer = soon + $",\"timer\":{{\"running\":true,\"mode\":\"focus\",\"endsAt\":{Ms(Day.AddSeconds(125))}}}";
        Assert.Equal(("Focus", "02:05"), (IslandModel.Build(J(state(timer)), none, null, null, Day, "note").Pill is var t ? (t.Text, t.Side) : default));
        var msg = timer + $",\"unreadCount\":3,\"messages\":[{{\"id\":\"m1\",\"from\":\"Andy\",\"text\":\"gg\",\"channel\":\"Andy\",\"channelId\":\"c1\",\"ts\":{Ms(Day)},\"at\":{Ms(Day.AddSeconds(-5))},\"nudge\":true}}]";
        p = IslandModel.Build(J(state(msg)), none, null, null, Day, "note").Pill;
        Assert.Equal(("Andy: gg", "+2", true), (p.Text, p.Side, p.Beat));
        // ...but only for 12 seconds; then it waits its turn (after the class and the timer).
        Assert.Equal("Focus", IslandModel.Build(J(state(msg)), none, null, null, Day.AddSeconds(10), "note").Pill.Text);

        // 11:11 and the break nudge.
        Assert.Equal("Make a wish", IslandModel.Build(J(state("")), none, null, null, new DateTime(2026, 12, 9, 23, 11, 5), "note").Pill.Text);
        Assert.Equal("Time for a short break", IslandModel.Build(J(state("")), none, null, new IslandNudge(95), Day, "note").Pill.Text);
    }

    [Fact]
    public void Rows_and_the_text_box()
    {
        var s = J($$$"""
            {"keepSimple":true,"capture":true,"clock24":true,"timer":{"running":false,"remaining":600},"mail":{"count":1,"latest":{"subject":"Moot court","from":"Dean"}},
             "quote":"Stay hungry","quoteAuthor":"Someone","unreadCount":1,
             "messages":[{"id":"m1","from":"Andy","text":"hi","channel":"Squad","channelId":"c1","ts":{{{Ms(Day)}}},"at":0}],
             "channels":[{"id":"c1","name":"Squad"}],"threads":{"c1":[{"from":"Andy","text":"hi","mine":false},{"from":"Champ","text":"yo","mine":true}]},
             "nudges":["On my way"],"presence":[{"channelId":"c1","from":"Daddy Dom","state":"focus","until":{{{Ms(Day.AddMinutes(25))}}}}],
             "countdowns":[{"title":"Exams","text":"5 days","shared":true}],"workspaces":[{"id":"w1","name":"Study"}]}
            """);
        var v = IslandModel.Build(s, IslandMedia.None, new IslandUpdate("downloading", "3.0.1", 41.6), new IslandNudge(65), Day, "c1");
        Assert.Equal(("Downloading update", "Version 3.0.1 · 42%", (string?)null), (v.Update!.Value.Label, v.Update.Value.Title, v.Update.Value.Button));
        Assert.Equal("You've been at it for about 1h 5m", v.Nudge!.Value.Label);
        Assert.Equal("1 new message", v.MessagesLabel);
        Assert.Equal(" · Squad · 14:00", v.Messages[0].Head);
        Assert.Equal("focusing · 25m left", v.Presence[0].Right);
        Assert.True(v.Countdowns[0].Shared);
        Assert.Equal(("Focus timer", "10:00", "Start"), (v.TimerLabel, v.TimerTime, v.TimerButton));
        Assert.Equal(("1 important email", "Moot court", "Dean"), v.Mail!.Value);
        Assert.Equal(new[] { "note", "task", "c1" }, v.Modes.Select(m => m.Id));
        Assert.Equal("Message Squad…", v.Modes[2].Placeholder);
        Assert.Equal(2, v.Thread.Count);
        Assert.Equal("On my way", Assert.Single(v.NudgeChips));
        Assert.Equal("Sent", IslandModel.SentNote(true, Day, "c1"));
    }
}

public class LyricsTests
{
    [Fact]
    public void Reads_lrc_and_finds_the_current_line()
    {
        var lines = Lyrics.Parse("[ar:Godfather]\n[00:05.20] First line\n[00:09.80][01:02.00] Chorus\n[00:15.00]\n");
        Assert.Equal(4, lines.Count);
        Assert.Equal("", Lyrics.At(lines, TimeSpan.FromSeconds(3)));
        Assert.Equal("First line", Lyrics.At(lines, TimeSpan.FromSeconds(6)));
        Assert.Equal("Chorus", Lyrics.At(lines, TimeSpan.FromSeconds(10)));
        Assert.Equal("", Lyrics.At(lines, TimeSpan.FromSeconds(20)));
        Assert.Equal("Chorus", Lyrics.At(lines, TimeSpan.FromSeconds(63)));
        Assert.Equal("https://lrclib.net/api/get?track_name=Champ%20Anthem&artist_name=Andy&duration=184",
            Lyrics.Url("Champ Anthem", "Andy", "", TimeSpan.FromSeconds(183.6)));
    }
}
