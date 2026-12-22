// Native PCC must speak exactly the same language as Electron PCC and the phone. These tests
// run Electron's own crypto calls in Node (compat/compat.js, with throwaway test keys made fresh
// each run) and check both directions: Node -> native and native -> Node.
// Without Node on this PC they pass without checking (the installer build needs them to pass).
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Core;
using Pcc.Core.Relay;

namespace Pcc.Tests;

public sealed class NodeVectors : IDisposable
{
    public readonly TempFolder Dir = new();
    public JsonElement V { get; }
    public bool Ok { get; }
    public static string Script => Path.Combine(AppContext.BaseDirectory, "compat", "compat.js");

    public NodeVectors()
    {
        var file = Path.Combine(Dir.Path, "vectors.json");
        if (Node("make", file) == null || !File.Exists(file))
        {
            if (Environment.GetEnvironmentVariable("PCC_REQUIRE_NODE") == "1") throw new InvalidOperationException("Node is needed for the compatibility tests but didn't run.");
            return;
        }
        V = JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone();
        Ok = true;
    }

    public static string? Node(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            psi.ArgumentList.Add(Script);
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(20000);
            return p.ExitCode == 0 ? o.Trim() : null;
        }
        catch { return null; }
    }

    public void Dispose() => Dir.Dispose();
}

public class CompatTests : IClassFixture<NodeVectors>
{
    readonly NodeVectors _n;
    public CompatTests(NodeVectors n) { _n = n; }
    string S(string name) => _n.V.GetProperty(name).GetString()!;

    [Fact]
    public void Sync_channel_names_and_key_match()
    {
        if (!_n.Ok) return;
        var code = S("code");
        Assert.Equal(S("topic"), SyncCrypto.Topic(code));
        Assert.Equal(S("profileId"), SyncCrypto.ProfileId(code));
        Assert.Equal(S("readTopic"), SyncCrypto.ReadTopic(code));
        Assert.Equal(S("keyHex"), Convert.ToHexStringLower(SyncCrypto.Key(code)));
    }

    [Fact]
    public void Opens_what_Electron_sealed()
    {
        if (!_n.Ok) return;
        var opened = JsonNode.Parse(SyncCrypto.Open(SyncCrypto.Key(S("code")), S("sealed")));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(_n.V.GetProperty("message").GetRawText()), opened));
    }

    [Fact]
    public void Electron_opens_what_native_sealed()
    {
        if (!_n.Ok) return;
        var json = "{\"type\":\"snapshot\",\"items\":[{\"c\":\"notes\",\"id\":\"n1\",\"text\":\"Godfather's list — ✓ done\"}],\"from\":\"pc-1\",\"name\":\"Andy\"}";
        var back = NodeVectors.Node("open-sync", S("code"), SyncCrypto.Seal(SyncCrypto.Key(S("code")), json));
        Assert.NotNull(back);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(back!)));
    }

    [Fact]
    public void Signatures_work_both_ways()
    {
        if (!_n.Ok) return;
        var msg = Encoding.UTF8.GetBytes(S("signedText"));
        Assert.True(Keys.Verify(S("edPublic"), msg, S("signature")));
        Assert.False(Keys.Verify(S("edPublic"), Encoding.UTF8.GetBytes(S("signedText") + "!"), S("signature")));
        Assert.False(Keys.Verify(MessagingService.BroadcastPublicKey, msg, S("signature")));   // not the real key
        var mine = Keys.Sign(S("edPrivatePem"), Encoding.UTF8.GetBytes("ack|1765270000000|a,b"));
        Assert.Equal("true", NodeVectors.Node("verify", S("edPublic"), "ack|1765270000000|a,b", mine));
    }

    [Fact]
    public void Feedback_sealing_works_both_ways()
    {
        if (!_n.Ok) return;
        // Electron sealed -> native opens
        var report = JsonNode.Parse(FeedbackCrypto.Open(S("xPrivatePem"), _n.V.GetProperty("feedback")))!;
        Assert.Equal("Daddy Dom wants a darker island", (string)report["text"]!);
        // native sealed -> Electron opens
        var sealedPayload = FeedbackCrypto.Seal(S("xPublic"), "Zz9", "{\"id\":\"Zz9\",\"type\":\"bug\",\"text\":\"Island flickers — Champ\"}");
        var pem = Path.Combine(_n.Dir.Path, "x.pem"); File.WriteAllText(pem, S("xPrivatePem"));
        var pay = Path.Combine(_n.Dir.Path, "p.json"); File.WriteAllText(pay, JsonSerializer.Serialize(sealedPayload));
        var back = NodeVectors.Node("open-feedback", pem, pay);
        Assert.NotNull(back);
        Assert.Equal("Island flickers — Champ", (string)JsonNode.Parse(back!)!["text"]!);
    }
}

public class SyncCodeTests
{
    [Fact]
    public void New_codes_have_the_right_form()
    {
        for (int i = 0; i < 50; i++) Assert.NotNull(SyncCrypto.Normalize(SyncCrypto.NewCode()));
    }

    [Theory]
    [InlineData(" sync-andy-chmp-2345-abcd-efgh-jklm ", "SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM")]
    [InlineData("sync andy chmp 2345 abcd efgh jklm", null)]   // like Electron: spaces are removed, dashes are not added
    [InlineData("SYNCANDY-CHMP-2345-ABCD-EFGH-JKLM", "SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM")]
    [InlineData("SYNC-AND0-CHMP-2345-ABCD-EFGH-JKLM", null)]
    [InlineData("hello", null)]
    public void Typed_codes_are_tidied(string typed, string? expected) => Assert.Equal(expected, SyncCrypto.Normalize(typed));

    [Fact]
    public void Qr_is_an_svg() => Assert.StartsWith("<svg", QrSvg.Make("SYNC-PCC0-PCC0-PCC0-PCC0-PCC0-PCC0"));
}

/// <summary>A pretend relay: remembers what was published and can hand events back.</summary>
public sealed class FakeRelay : IRelay
{
    public readonly List<(string topic, string message)> Sent = new();
    long _n;
    public Task<JsonElement> Publish(string topic, object payload)
    {
        lock (Sent) Sent.Add((topic, payload as string ?? JsonSerializer.Serialize(payload)));
        return Task.FromResult(JsonDocument.Parse($"{{\"id\":\"ev{Interlocked.Increment(ref _n)}\",\"time\":1765270000}}").RootElement.Clone());
    }
    public Task<List<RelayEvent>> Poll(string topic, string since) => Task.FromResult(new List<RelayEvent>());
    public void Refresh() { }
    public IEnumerable<RelayEvent> AsEvents() { lock (Sent) return Sent.Select((s, i) => new RelayEvent("x" + i, s.topic, s.message, 1765270000)).ToList(); }
}

public class SyncServiceTests
{
    static JsonElement J(string s) => JsonDocument.Parse(s).RootElement.Clone();

    [Fact]
    public async Task Two_devices_on_one_code_hear_each_other_even_in_many_pieces()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var relay = new FakeRelay();
        var got = new List<(string, object?)>();
        var a = new SyncService(relay, log, (_, _) => { }, Path.Combine(t.Path, "a.json"), s => s, s => s, () => false);
        var b = new SyncService(relay, log, (n, p) => got.Add((n, p)), Path.Combine(t.Path, "b.json"), s => s, s => s, () => false);
        await a.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        await b.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        relay.Sent.Clear();
        // Random text doesn't compress, so this needs several 3000-character pieces.
        var big = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(9000));
        var r = await a.Send(J($"{{\"type\":\"snapshot\",\"items\":[{{\"c\":\"notes\",\"id\":\"n1\",\"text\":\"{big}\"}}]}}"));
        Assert.Contains("\"ok\":true", JsonSerializer.Serialize(r));
        Assert.True(relay.Sent.Count > 1);
        foreach (var e in relay.AsEvents().Reverse()) b.Handle(e);   // pieces can arrive in any order
        var received = got.Single(g => g.Item1 == "onSyncReceived").Item2 as JsonObject;
        Assert.Equal(big, (string)received!["items"]![0]!["text"]!);
        Assert.Contains(got, g => g.Item1 == "onSyncDevices");
        // a doesn't hear its own message coming back
        var echo = new List<string>();
        var a2 = new SyncService(relay, log, (n, _) => echo.Add(n), Path.Combine(t.Path, "a.json"), s => s, s => s, () => false);
        foreach (var e in relay.AsEvents()) a2.Handle(e);
        Assert.Empty(echo);
    }

    [Fact]
    public async Task An_old_hello_from_the_catch_up_is_not_answered()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var relay = new FakeRelay();
        var got = new List<string>();
        var a = new SyncService(relay, log, (_, _) => { }, Path.Combine(t.Path, "a.json"), s => s, s => s, () => false);
        var b = new SyncService(relay, log, (n, _) => got.Add(n), Path.Combine(t.Path, "b.json"), s => s, s => s, () => false);
        await a.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        await b.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        relay.Sent.Clear();
        await a.Send(J("{\"type\":\"hello\"}"));
        var (topic, message) = relay.Sent.Single();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // Godfather's phone said hello an hour ago: replayed by the catch-up, it must not ask for a snapshot.
        b.Handle(new RelayEvent("old", topic, message, now - 3600));
        Assert.DoesNotContain("onSyncReceived", got);
        Assert.Contains("onSyncDevices", got);   // still counts as seen
        // One saying hello just now does.
        relay.Sent.Clear();
        await a.Send(J("{\"type\":\"hello\"}"));
        b.Handle(new RelayEvent("new", relay.Sent.Single().topic, relay.Sent.Single().message, now - 5));
        Assert.Contains("onSyncReceived", got);
    }

    [Fact]
    public async Task Sends_go_one_at_a_time()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var relay = new SlowRelay();
        var a = new SyncService(relay, log, (_, _) => { }, Path.Combine(t.Path, "a.json"), s => s, s => s, () => false);
        await a.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        var big = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6000));
        var msg = J($"{{\"type\":\"snapshot\",\"items\":[{{\"c\":\"notes\",\"id\":\"n1\",\"text\":\"{big}\"}}]}}");
        await Task.WhenAll(a.Send(msg), a.Send(msg), a.Send(msg));
        Assert.Equal(1, relay.MostAtOnce);
    }

    /// <summary>A relay that takes a moment per message and notes how many were in flight together.</summary>
    sealed class SlowRelay : IRelay
    {
        int _now; public int MostAtOnce;
        public async Task<JsonElement> Publish(string topic, object payload)
        {
            int n = Interlocked.Increment(ref _now);
            lock (this) MostAtOnce = Math.Max(MostAtOnce, n);
            await Task.Delay(15);
            Interlocked.Decrement(ref _now);
            return JsonDocument.Parse("{}").RootElement.Clone();
        }
        public Task<List<RelayEvent>> Poll(string topic, string since) => Task.FromResult(new List<RelayEvent>());
        public void Refresh() { }
    }

    [Fact]
    public async Task The_code_is_saved_protected_and_comes_back()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var file = Path.Combine(t.Path, "sync.json");
        var s = new SyncService(new FakeRelay(), log, (_, _) => { }, file, c => "P:" + c, p => p.StartsWith("P:") ? p[2..] : null, () => false);
        await s.Join("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM");
        s.Rename("Champ laptop");
        Assert.DoesNotContain("\"code\"", File.ReadAllText(file));
        var again = new SyncService(new FakeRelay(), log, (_, _) => { }, file, c => "P:" + c, p => p.StartsWith("P:") ? p[2..] : null, () => false);
        Assert.Equal("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM", again.Code);
        Assert.Contains("Champ laptop", JsonSerializer.Serialize(again.Status()));
        again.Leave();
        Assert.Contains("\"paired\":false", JsonSerializer.Serialize(again.Status()));
    }
}

public class MessagingTests
{
    [Fact]
    public async Task Chat_goes_out_in_Electrons_format_and_own_messages_are_ignored()
    {
        using var t = new TempFolder();
        var relay = new FakeRelay();
        var got = new List<object?>();
        var m = new MessagingService(relay, new Log(new AppPaths(t.Path)), (_, p) => got.Add(p), () => null, () => { });
        var conf = m.Configure(JsonDocument.Parse("{\"topics\":[\"pccabcdefghijklmnop\",\"bad\"],\"deviceId\":\"dev-1\",\"profileId\":\"0123456789abcdef0123\",\"readTopic\":\"\"}").RootElement);
        Assert.Equal("{\"ok\":true,\"canBroadcast\":false}", JsonSerializer.Serialize(conf));
        Assert.Equal(new[] { MessagingService.BroadcastTopic, "pccabcdefghijklmnop" }, m.Topics());
        var r = await m.Send(JsonDocument.Parse("{\"topic\":\"pccabcdefghijklmnop\",\"text\":\" hi Andy \",\"from\":\"Champ\"}").RootElement);
        Assert.Equal("{\"ok\":true,\"id\":\"ev1\",\"ts\":1765270000000}", JsonSerializer.Serialize(r));
        Assert.Equal("{\"v\":1,\"d\":\"dev-1\",\"f\":\"Champ\",\"p\":\"0123456789abcdef0123\",\"t\":\"hi Andy\"}", relay.Sent[0].message);
        m.Handle(new RelayEvent("e1", "pccabcdefghijklmnop", relay.Sent[0].message, 1));
        Assert.Empty(got);   // our own, coming back
        m.Handle(new RelayEvent("e2", "pccabcdefghijklmnop", "{\"v\":1,\"d\":\"dev-2\",\"f\":\"Godfather\",\"p\":\"0123456789abcdef0123\",\"t\":\"yo\"}", 5));
        var json = JsonSerializer.Serialize(got.Single());
        Assert.Contains("\"from\":\"Godfather\"", json);
        Assert.Contains("\"mine\":true", json);
        Assert.Contains("\"ts\":5000", json);
        m.Handle(new RelayEvent("e3", MessagingService.BroadcastTopic, "{\"v\":1,\"b\":1,\"t\":\"fake\",\"ts\":1,\"sig\":\"AAAA\"}", 6));
        Assert.Single(got);   // an unsigned "announcement" is ignored
    }
}
