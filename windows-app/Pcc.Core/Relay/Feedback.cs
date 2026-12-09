// Feedback: bug reports and ideas from any copy of PCC to the developer, the same as Electron
// PCC's feedback.js. Each report is sealed to FeedbackPublicKey (only the developer's key file
// opens it), kept in an outbox and sent again daily until the developer's copy confirms it with a
// signed list of ids. Test copies use their own channels, so they never reach the real inbox.
//   report:        { v: 1, fb: 1, id, e: <one-time public key>, n: <nonce>, c: <sealed>, g: <tag> }
//   confirmation:  { v: 1, ack: [ids], ts, sig }  (signature over "ack|ts|id,id,...")
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pcc.Core.Relay;

public sealed class FeedbackService : IRelayListener, IDisposable
{
    public const string FeedbackPublicKey = "MCowBQYDK2VuAyEA5U14SeaW+qhYLeykKnSIkmDrbOe/HB01ymtksukMp0k=";
    static readonly string[] Types = ["bug", "idea", "other"];
    const int MaxText = 1200, MaxMessage = 3800, MaxReportsPerHour = 60;
    const long ResendAfterMs = 20L * 60 * 60 * 1000, GiveUpAfterMs = 14L * 24 * 60 * 60 * 1000, AckMaxAgeMs = 24L * 60 * 60 * 1000;

    readonly IRelay _relay;
    readonly Log _log;
    readonly Action<string, object?> _emit;
    readonly AppPaths _paths;
    readonly string _version;
    readonly object _gate = new();
    readonly HashSet<string> _known = new();
    readonly List<long> _recent = new();
    List<string> _toConfirm = new();
    Timer? _confirmTimer, _startTimer, _resendTimer;
    JsonArray _outbox;

    public string FeedbackTopic { get; }
    public string AckTopic { get; }
    string OutboxFile => _paths.File("pcc-feedback-outbox.json");
    string InboxDir => _paths.File("feedback");
    string ReportsFile => Path.Combine(InboxDir, "reports.jsonl");
    string DoneFile => Path.Combine(InboxDir, "done.json");
    string? KeyFile => _paths.KeyFile("pcc-feedback-key.pem");
    string? SignKeyFile => _paths.KeyFile("pcc-broadcast-key.pem");
    public bool IsDeveloper => KeyFile != null;

    /// <param name="testSuffix">"" for the real channels; anything else for a test copy's own channels.</param>
    public FeedbackService(IRelay relay, Log log, Action<string, object?> emit, AppPaths paths, string version, string testSuffix)
    {
        _relay = relay; _log = log; _emit = emit; _paths = paths; _version = version;
        var t = testSuffix == "" ? "" : "-" + Regex.Replace(testSuffix, "[^a-zA-Z0-9]", "");
        FeedbackTopic = "pcc-feedback-54a53c2824e13c25" + t;
        AckTopic = "pcc-feedback-ack-06c454cf4053cc1c" + t;
        _outbox = ReadJson(OutboxFile) as JsonArray ?? new JsonArray();
        if (IsDeveloper) foreach (var r in LoadReports()) if (Json.Str(r["id"]) is { Length: > 0 } id) _known.Add(id);
    }

    /// <summary>Checks 20 s after start, then sends unconfirmed reports again every 3 hours.</summary>
    public void Start()
    {
        _startTimer = new Timer(_ => { _ = CatchUp(); _ = ResendPending(); }, null, 20_000, Timeout.Infinite);
        _resendTimer = new Timer(_ => _ = ResendPending(), null, TimeSpan.FromHours(3), TimeSpan.FromHours(3));
    }

    static JsonNode? ReadJson(string file) { try { return JsonNode.Parse(File.ReadAllText(file)); } catch { return null; } }
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static long L(JsonNode? n) => Json.Num(n, out var d) ? (long)d : 0;

    void SaveOutbox()
    {
        try { File.WriteAllText(OutboxFile, _outbox.ToJsonString(Json.Options)); }
        catch (Exception ex) { _log.Warn("feedback", "could not save the outbox: " + ex.Message); }
    }

    // --- sending (every copy) ---

    string LogTail(int maxChars)
    {
        var lines = _log.History().TakeLast(40).Select(e =>
            $"{DateTimeOffset.FromUnixTimeMilliseconds(e.Time).UtcDateTime:HH:mm:ss} {e.Level} {e.Source}: {e.Message}");
        var s = Regex.Replace(string.Join('\n', lines), @"[\w.+-]+@[\w-]+(\.[\w-]+)+", "[email]");
        return s.Length > maxChars ? s[^maxChars..] : s;
    }

    async Task<bool> TrySend(JsonObject item)
    {
        try
        {
            await _relay.Publish(FeedbackTopic, item["payload"]!.ToJsonString(Json.Options));
            lock (_gate) { item["lastSent"] = Now; SaveOutbox(); }
            return true;
        }
        catch (Exception ex) { _log.Warn("feedback", "could not send yet, will retry: " + ex.Message); return false; }
    }

    public async Task ResendPending()
    {
        List<JsonObject> due;
        lock (_gate)
        {
            long now = Now;
            int before = _outbox.Count;
            foreach (var old in _outbox.OfType<JsonObject>().Where(i => now - L(i["createdAt"]) >= GiveUpAfterMs).ToList()) _outbox.Remove(old);
            if (_outbox.Count != before) SaveOutbox();
            due = _outbox.OfType<JsonObject>().Where(i => L(i["lastSent"]) == 0 || now - L(i["lastSent"]) > ResendAfterMs).ToList();
        }
        foreach (var item in due) await TrySend(item);
    }

    public async Task<object> Send(JsonElement? input)
    {
        var i = input ?? default;
        string S(string n) => i.ValueKind == JsonValueKind.Object && i.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        bool includeLog = i.ValueKind == JsonValueKind.Object && i.TryGetProperty("includeLog", out var il) && il.ValueKind == JsonValueKind.True;
        var text = S("text").Trim(); if (text.Length > MaxText) text = text[..MaxText];
        if (text == "") return new { ok = false, error = "Write something first" };
        var name = S("name").Trim(); if (name.Length > 40) name = name[..40];
        var v = Environment.OSVersion.Version;
        var report = new JsonObject
        {
            ["id"] = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(9)),
            ["type"] = Types.Contains(S("type")) ? S("type") : "other",
            ["text"] = text, ["name"] = name, ["version"] = _version,
            ["os"] = $"Windows_NT {v.Major}.{v.Minor}.{v.Build}", ["sentAt"] = Now,
        };
        // The log is optional and the first thing to shrink if the report is too big for one message.
        Dictionary<string, object> payload;
        for (int logChars = includeLog ? 4000 : 0; ; logChars /= 2)
        {
            if (logChars >= 200) report["log"] = LogTail(logChars); else report.Remove("log");
            payload = FeedbackCrypto.Seal(FeedbackPublicKey, (string)report["id"]!, report.ToJsonString(Json.Options));
            if (JsonSerializer.Serialize(payload).Length <= MaxMessage || report["log"] == null) break;
        }
        if (JsonSerializer.Serialize(payload).Length > MaxMessage) return new { ok = false, error = "That is too long to send. Try a shorter description." };

        var item = new JsonObject { ["id"] = (string)report["id"]!, ["payload"] = JsonSerializer.SerializeToNode(payload), ["createdAt"] = Now, ["lastSent"] = 0 };
        int pending;
        lock (_gate) { _outbox.Add(item); SaveOutbox(); pending = _outbox.Count; }
        _relay.Refresh();   // start listening for the confirmation
        bool sent = await TrySend(item);
        _log.Info("feedback", sent ? "Feedback sent" : "Feedback saved, will be sent when the relay is reachable");
        lock (_gate) pending = _outbox.Count;
        return new { ok = true, sent, pending };
    }

    public object Status() { lock (_gate) return new { pending = _outbox.Count, developer = IsDeveloper }; }

    void HandleAck(JsonObject p)
    {
        if (p["ack"] is not JsonArray ack || p["ts"]?.GetValueKind() != JsonValueKind.Number || p["sig"]?.GetValueKind() != JsonValueKind.String) return;
        double ts = (double)p["ts"]!;
        if (Math.Abs(Now - ts) > AckMaxAgeMs) return;
        var ids = ack.Take(50).Select(x => x?.GetValueKind() == JsonValueKind.String ? (string)x! : x?.ToJsonString() ?? "null").ToList();
        var signed = $"ack|{(long)ts}|{string.Join(',', ids)}";
        if (!Keys.Verify(MessagingService.BroadcastPublicKey, Encoding.UTF8.GetBytes(signed), (string)p["sig"]!)) return;
        int pending; bool changed, empty;
        lock (_gate)
        {
            int before = _outbox.Count;
            foreach (var done in _outbox.OfType<JsonObject>().Where(i => ids.Contains(Json.Str(i["id"]))).ToList()) _outbox.Remove(done);
            changed = _outbox.Count != before; pending = _outbox.Count; empty = pending == 0;
            if (changed) SaveOutbox();
        }
        if (!changed) return;
        _log.Info("feedback", "Feedback was received by the developer");
        _emit("onFeedbackDelivered", new { pending });
        if (empty) _relay.Refresh();   // nothing left to wait for
    }

    // --- receiving (the developer's copy only) ---

    List<JsonObject> LoadReports()
    {
        var list = new List<JsonObject>();
        try { foreach (var line in File.ReadAllLines(ReportsFile)) { try { if (JsonNode.Parse(line) is JsonObject o) list.Add(o); } catch { } } } catch { }
        return list;
    }

    void ConfirmSoon(string id)
    {
        lock (_gate)
        {
            _toConfirm.Add(id);
            _confirmTimer?.Dispose();
            _confirmTimer = new Timer(_ => _ = Confirm(), null, 2500, Timeout.Infinite);
        }
    }

    async Task Confirm()
    {
        List<string> ids;
        lock (_gate) { ids = _toConfirm.Distinct().Take(50).ToList(); _toConfirm = new(); }
        if (SignKeyFile is not { } keyFile) { _log.Warn("feedback", "no signing key here, so senders are not told their reports arrived"); return; }
        try
        {
            long ts = Now;
            var sig = Keys.Sign(await File.ReadAllTextAsync(keyFile), Encoding.UTF8.GetBytes($"ack|{ts}|{string.Join(',', ids)}"));
            await _relay.Publish(AckTopic, new JsonObject { ["v"] = 1, ["ack"] = new JsonArray(ids.Select(x => (JsonNode)x).ToArray()), ["ts"] = ts, ["sig"] = sig }.ToJsonString(Json.Options));
        }
        catch (Exception ex) { _log.Warn("feedback", "could not confirm receipt: " + ex.Message); }
    }

    void HandleReport(JsonObject payload)
    {
        if (KeyFile is not { } keyFile || L(payload["fb"]) != 1) return;
        JsonObject? report;
        try { report = JsonNode.Parse(FeedbackCrypto.Open(File.ReadAllText(keyFile), JsonDocument.Parse(payload.ToJsonString()).RootElement)) as JsonObject; }
        catch { return; }   // junk, or not sealed to our key
        if (report == null || report["text"]?.GetValueKind() != JsonValueKind.String || report["id"]?.GetValueKind() != JsonValueKind.String) return;
        var id = (string)report["id"]!; if (id.Length > 24) id = id[..24];
        long now = Now;
        lock (_gate)
        {
            if (_known.Contains(id)) { ConfirmSoon(id); return; }   // a resend: the sender missed our confirmation
            _recent.RemoveAll(t => now - t >= 3600_000);
            if (_recent.Count >= MaxReportsPerHour) return;
            _recent.Add(now);
        }
        string Cut(string? s, int n) { s ??= ""; return s.Length > n ? s[..n] : s; }
        string type = Json.Str(report["type"]);
        var clean = new JsonObject
        {
            ["id"] = id, ["type"] = Types.Contains(type) ? type : "other",
            ["text"] = Cut((string)report["text"]!, MaxText), ["name"] = Cut(Json.Str(report["name"]), 40),
            ["version"] = Cut(Json.Str(report["version"]), 20), ["os"] = Cut(Json.Str(report["os"]), 60),
            ["sentAt"] = L(report["sentAt"]) is > 0 and var s ? s : now, ["receivedAt"] = now,
            ["log"] = Cut(Json.Str(report["log"]), 5000),
        };
        try { Directory.CreateDirectory(InboxDir); File.AppendAllText(ReportsFile, clean.ToJsonString(Json.Options) + "\n"); }
        catch (Exception ex) { _log.Error("feedback", "could not save a report: " + ex.Message); return; }
        lock (_gate) _known.Add(id);
        _log.Info("feedback", $"Feedback received ({clean["type"]})");
        _emit("onFeedbackReceived", clean);
        ConfirmSoon(id);
    }

    public object List()
    {
        if (!IsDeveloper) return new { reports = Array.Empty<object>(), done = Array.Empty<string>(), folder = "" };
        var reports = LoadReports().TakeLast(300).Reverse().ToArray();
        return new { reports, done = ReadJson(DoneFile) as JsonArray ?? new JsonArray(), folder = InboxDir };
    }

    public object Mark(JsonElement? arg)
    {
        if (!IsDeveloper || arg is not { ValueKind: JsonValueKind.Object } a) return new { ok = false };
        var id = a.TryGetProperty("id", out var i) ? (i.ValueKind == JsonValueKind.String ? i.GetString()! : i.GetRawText()) : "undefined";
        bool done = a.TryGetProperty("done", out var d) && d.ValueKind == JsonValueKind.True;
        var list = (ReadJson(DoneFile) as JsonArray)?.Select(x => Json.Str(x)).Where(x => x != "").ToList() ?? new();
        if (done) { if (!list.Contains(id)) list.Add(id); } else list.Remove(id);
        try { Directory.CreateDirectory(InboxDir); File.WriteAllText(DoneFile, JsonSerializer.Serialize(list)); }
        catch { return new { ok = false }; }
        return new { ok = true };
    }

    /// <summary>Reports sent while this PC was off are still on the relay for about 12 hours.</summary>
    public async Task CatchUp()
    {
        if (!IsDeveloper) return;
        try { foreach (var e in await _relay.Poll(FeedbackTopic, "12h")) Handle(e); }
        catch (Exception ex) { _log.Warn("feedback", "could not check for reports: " + ex.Message); }
    }

    // --- relay channels ---

    public IEnumerable<string> Topics()
    {
        if (IsDeveloper) yield return FeedbackTopic;
        bool waiting; lock (_gate) waiting = _outbox.Count > 0;
        if (waiting) yield return AckTopic;
    }

    public bool Handles(string topic) => topic == FeedbackTopic || topic == AckTopic;

    public void Handle(RelayEvent e)
    {
        JsonObject? p;
        try { p = JsonNode.Parse(e.Message) as JsonObject; } catch { return; }
        if (p == null || L(p["v"]) != 1) return;
        if (e.Topic == AckTopic) HandleAck(p); else HandleReport(p);
    }

    public void Dispose() { _confirmTimer?.Dispose(); _startTimer?.Dispose(); _resendTimer?.Dispose(); }
}
