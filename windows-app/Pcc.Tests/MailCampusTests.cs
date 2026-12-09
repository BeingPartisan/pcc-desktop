using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Core;
using Pcc.Core.Campus;
using Pcc.Core.Mail;

namespace Pcc.Tests;

sealed class FakeMailbox : IMailbox
{
    public readonly List<MailStart> Mail = new();
    public List<uint> Downloaded = new();
    public uint UidValidity => 77;
    public Task<IList<uint>> SearchSince(DateTime since) => Task.FromResult<IList<uint>>(Mail.Where(m => m.Date >= since).Select(m => m.Uid).ToList());
    public Task<IList<MailHead>> Heads(IList<uint> uids) => Task.FromResult<IList<MailHead>>(Mail.Where(m => uids.Contains(m.Uid)).Select(m => m.Head).ToList());
    public Task<IList<MailStart>> Starts(IList<uint> uids, int maxBytes) { Downloaded.AddRange(uids); return Task.FromResult<IList<MailStart>>(Mail.Where(m => uids.Contains(m.Uid)).ToList()); }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public class MailTests
{
    static MailStart M(uint uid, string from, string[] to, string[]? cc = null, string headers = "", int daysAgo = 1, string text = "Moot court on 12 Dec") =>
        new(uid, new MailHead(uid, from.Split('@')[0], from, to, cc ?? [], headers), $"<m{uid}@test>", $"Subject {uid}", DateTimeOffset.Now.AddDays(-daysAgo), uid % 2 == 0, text);

    [Fact]
    public async Task Scan_finds_new_mail_from_allowed_senders_and_skips_known_ones()
    {
        var box = new FakeMailbox();
        box.Mail.Add(M(1, "registrar@nls.ac.in", ["andy@nls.ac.in"]));
        box.Mail.Add(M(2, "spam@shop.com", ["andy@nls.ac.in"]));
        box.Mail.Add(M(3, "prof@nls.ac.in", ["all-students@nls.ac.in"], headers: "List-Id: <students.nls.ac.in>"));
        box.Mail.Add(M(4, "prof@nls.ac.in", ["Andy@NLS.ac.in"], daysAgo: 40));
        var r = await MailService.ScanBox(box, new HashSet<string> { "77:3" }, ["@nls.ac.in"], "andy@nls.ac.in", 14, DateTime.Now);
        Assert.Equal(new[] { "77:1", "77:3" }, r.present);
        Assert.Equal(new uint[] { 1 }, box.Downloaded);
        Assert.Equal("list", r.audiences["77:3"]);
        var m = JsonSerializer.SerializeToNode(r.messages.Single())!;
        Assert.Equal("direct", (string)m["audience"]!);
        Assert.Equal("<m1@test>", (string)m["messageId"]!);
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", (string)m["date"]!);
        Assert.False(r.more);
    }

    [Theory]
    [InlineData("a.n.d.y+pcc@googlemail.com", "andy@gmail.com")]
    [InlineData("Godfather@NLS.ac.in", "godfather@nls.ac.in")]
    [InlineData("nobody", "")]
    public void Same_inbox_like_gmail(string a, string b) => Assert.Equal(b, MailService.SameInbox(a));

    [Fact]
    public void Audience_rules()
    {
        MailHead H(string[] to, string[] cc, string h = "") => new(1, "", "x@y.z", to, cc, h);
        Assert.Equal("direct", MailService.Audience(H(["champ@gmail.com"], []), "c.h.a.m.p@gmail.com"));
        Assert.Equal("group", MailService.Audience(H(["champ@gmail.com", "a@b.c", "d@e.f", "g@h.i", "j@k.l", "m@n.o"], []), "champ@gmail.com"));
        Assert.Equal("cc", MailService.Audience(H(["x@y.z"], ["champ@gmail.com"]), "champ@gmail.com"));
        Assert.Equal("list", MailService.Audience(H(["champ@gmail.com"], [], "Precedence: bulk"), "champ@gmail.com"));
    }

    [Fact]
    public void App_password_spaces_are_removed_only_from_googles_format()
    {
        Assert.Equal("abcdefghijklmnop", MailService.TidyPassword(" abcd efgh ijkl mnop "));
        Assert.Equal("my pass word", MailService.TidyPassword("my pass word"));
    }

    [Fact]
    public void Html_mail_becomes_text() =>
        Assert.Equal("Hi Daddy Dom & co Class at 10", System.Text.RegularExpressions.Regex.Replace(
            MailService.HtmlToText("<style>p{}</style><p>Hi Daddy Dom &amp; co</p><div>Class at 10</div>"), @"\s+", " ").Trim());

    [Fact]
    public async Task Not_set_up_gives_electrons_answer_and_settings_round_trip()
    {
        using var t = new TempFolder();
        string? pw = null;
        var cfg = new SettingsStore(Path.Combine(t.Path, "pcc-config.json"));
        var mail = new MailService(cfg, new Log(new AppPaths(t.Path)), () => pw, p => pw = p, (_, _, _) => throw new InvalidOperationException("should not connect"));
        var r = JsonSerializer.Serialize(await mail.Scan(null));
        Assert.Contains("\"notConfigured\":true", r);
        mail.SetConfig(JsonDocument.Parse("{\"email\":\" andy@nls.ac.in \",\"imapHost\":\"imap.gmail.com\",\"allowedSenders\":[\"@nls.ac.in\"],\"daysBack\":21,\"appPassword\":\"abcd efgh ijkl mnop\"}").RootElement);
        Assert.Equal("abcdefghijklmnop", pw);
        var c = JsonSerializer.SerializeToNode(mail.GetConfig())!;
        Assert.Equal("andy@nls.ac.in", (string)c["email"]!);
        Assert.Equal(21, (int)c["daysBack"]!);
        Assert.True((bool)c["hasPassword"]!);
        Assert.DoesNotContain("abcd", File.ReadAllText(Path.Combine(t.Path, "pcc-config.json")));
    }

    [Fact]
    public void Error_messages_match_electron()
    {
        Assert.StartsWith("Sign-in refused by Gmail.", MailService.Explain(new MailFailure("auth", "", "x"), "imap.gmail.com"));
        Assert.Equal("Could not find the mail server \"imap.nowhere.test\". Check the IMAP server name and your internet connection.",
            MailService.Explain(new MailFailure("notfound", "", "x"), "imap.nowhere.test"));
    }

    [Fact]
    public async Task A_missing_server_gives_a_clear_error()
    {
        var ex = await Assert.ThrowsAsync<MailFailure>(() => ImapMailbox.Open("imap.nowhere.invalid", "andy@test.invalid", "x"));
        Assert.Equal("notfound", ex.Kind);
    }
}

/// <summary>A pretend Digiicampus: answers by path, remembers what was asked.</summary>
sealed class FakeCampus : HttpMessageHandler
{
    public readonly Dictionary<string, string> Answers = new();
    public readonly List<string> Asked = new();
    public HttpStatusCode Status = HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var pq = req.RequestUri!.PathAndQuery;
        Asked.Add(pq + " token=" + req.Headers.GetValues("Auth-Token").Single());
        var key = Answers.Keys.FirstOrDefault(k => pq.StartsWith(k)) ;
        if (Status != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(Status));
        return Task.FromResult(key == null ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers[key], Encoding.UTF8, "application/json") });
    }
}

public class CampusTests
{
    static string Jwt(object claims) => "eyJhbGciOiJIUzI1NiJ9." + System.Buffers.Text.Base64Url.EncodeToString(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(claims))) + ".c2ln";

    [Fact]
    public async Task Sync_maps_the_feed_like_electron()
    {
        using var t = new TempFolder();
        var fake = new FakeCampus();
        var now = new DateTime(2026, 12, 9, 10, 0, 0);   // a Wednesday
        fake.Answers["/rest/classes/v2/lessons"] = """
            [{"id":11,"start":"2026-12-10 11:10:00","end":"2026-12-10 12:10:00","termId":5,"classList":[{"classId":101,"courseName":"  Law of   Torts ","courseCode":"LT1","batch":"A"}],
              "venueDetails":{"name":"Room 4"},"facultyList":[{"facultyName":"Prof. Godfather"},{"facultyName":""}],"sessionTitle":"Negligence","isCancelled":false},
             {"id":10,"start":"2026-12-09 09:00:00","end":"2026-12-09 10:00:00","classIds":[102],"termId":5,"isCancelled":1},
             {"id":12,"start":"bad"}]
            """;
        fake.Answers["/rest/classes/v2/"] = """[{"classId":101,"courseName":"Torts"},{"classId":102,"className":"Contracts"},{"classId":"x"}]""";
        fake.Answers["/rest/institutionalCalendar/events"] = """[{"name":"Winter break","type":"HOLIDAY","starts":"2026-12-20"},{"name":"Old","starts":"2025-01-01","ends":"2025-01-02"}]""";
        fake.Answers["/api/attendance/student/u9/term/5"] = """
            {"termId":5,"totalPresent":10,"totalAbsent":2,"totalClasses":12,"percentage":83.3,
            "courseAttendance":[{"courseName":"Torts","courseCredits":4,"totalPresent":5,"totalAbsent":1,"totalClasses":6,"percentage":83.3,
              "components":[{"courseCode":"LT1","attendance":[{"status":"ABSENT","lessonStartTime":"2026-12-02 11:10:00"},{"status":"PRESENT"},{"status":"ABSENT","doNotConsiderForAttendance":true,"lessonStartTime":"2026-12-03 11:10:00"}]}]}]}
            """;
        fake.Answers["/api/v2/resultDeclaration/student/terms/u9"] = """{"overallCgpa":6.5,"totalCredits":40,"terms":[{"examId":7,"termId":4,"termName":"Term 4","isRegularDeclared":true},{"examId":8,"isRegularDeclared":false}]}""";
        fake.Answers["/api/v2/resultDeclaration/student/term/7/u9"] = """{"sgpa":6.8,"courses":[{"courseName":"Contracts","courseCode":"C1","courseCredits":4,"marks":71,"grade":"B+","gradePoint":7,"considerForSgpaCalculation":false}]}""";
        string? token = Jwt(new { exp = DateTimeOffset.UtcNow.AddDays(5).ToUnixTimeSeconds(), ukid = "u9" });
        var campus = new CampusService(new Log(new AppPaths(t.Path)), Path.Combine(t.Path, "pcc-campus.json"), () => token, v => token = v, fake);

        var r = JsonSerializer.SerializeToNode(await campus.Sync(null, now))!;
        Assert.True((bool)r["ok"]!);
        var d = r["data"]!;
        Assert.Equal("2026-12-07", (string)d["from"]!);
        Assert.Equal("2027-01-11", (string)d["to"]!);
        Assert.Contains("classIds=101&classIds=102&from=2026-12-07+00:00:00&to=2027-01-11+00:00:00", string.Join("\n", fake.Asked));
        var s = d["sessions"]!.AsArray();
        Assert.Equal(2, s.Count);
        Assert.Equal("Contracts", (string)s[0]!["subject"]!);     // sorted by date+time; name from the class list
        Assert.True((bool)s[0]!["cancelled"]!);
        Assert.Equal("Law of Torts", (string)s[1]!["subject"]!);
        Assert.Equal("Prof. Godfather", (string)s[1]!["teacher"]!);
        Assert.Equal("Room 4", (string)s[1]!["room"]!);
        Assert.Equal("11:10", (string)s[1]!["start"]!);
        Assert.Single(d["events"]!.AsArray());
        Assert.Equal("holiday", (string)d["events"]![0]!["type"]!);
        Assert.Equal("2026-12-20", (string)d["events"]![0]!["ends"]!);
        var att = d["attendance"]!["courses"]![0]!;
        Assert.Equal(new[] { "2026-12-02" }, att["missed"]!.AsArray().Select(x => (string)x!));
        Assert.Equal(3, (int)att["scheduled"]!);
        Assert.Equal("LT1", (string)att["code"]!);
        var term = d["results"]!["terms"]!.AsArray().Single()!;
        Assert.Equal(6.8, (double)term["sgpa"]!);
        Assert.False((bool)term["courses"]![0]!["counts"]!);

        // Declared results aren't fetched again on the next sync.
        fake.Asked.Clear();
        await campus.Sync(null, now);
        Assert.DoesNotContain(fake.Asked, a => a.Contains("/term/7/"));
        Assert.True(File.Exists(Path.Combine(t.Path, "pcc-campus.json")));
    }

    [Fact]
    public async Task Expired_or_refused_sign_in_asks_for_a_new_one()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        string? token = Jwt(new { exp = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds() });
        var campus = new CampusService(log, Path.Combine(t.Path, "c.json"), () => token, v => token = v, new FakeCampus());
        Assert.Equal("{\"ok\":false,\"needsSignIn\":true}", JsonSerializer.Serialize(await campus.Sync(null)));
        Assert.Contains("\"connected\":false", JsonSerializer.Serialize(campus.Status()));

        var refused = new FakeCampus { Status = HttpStatusCode.Unauthorized };
        token = Jwt(new { exp = DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeSeconds() });
        var c2 = new CampusService(log, Path.Combine(t.Path, "c.json"), () => token, v => token = v, refused);
        Assert.Equal("{\"ok\":false,\"needsSignIn\":true}", JsonSerializer.Serialize(await c2.Sync(null)));
    }

    [Fact]
    public void The_sign_in_cookie_is_accepted_only_when_it_is_a_live_token()
    {
        using var t = new TempFolder();
        string? token = null;
        var campus = new CampusService(new Log(new AppPaths(t.Path)), Path.Combine(t.Path, "c.json"), () => token, v => token = v, new FakeCampus());
        Assert.False(campus.AcceptCookie("not-a-token"));
        Assert.False(campus.AcceptCookie(Uri.EscapeDataString(Jwt(new { exp = 1 }))));
        Assert.Null(token);
        Assert.True(campus.AcceptCookie(Uri.EscapeDataString(Jwt(new { exp = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeSeconds() }))));
        Assert.Contains("\"connected\":true", JsonSerializer.Serialize(campus.Status()));
        campus.Disconnect();
        Assert.Null(token);
    }
}
