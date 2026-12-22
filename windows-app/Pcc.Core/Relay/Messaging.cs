// Messages between copies of PCC (Settings > Messages), the same as Electron PCC's messaging.js:
//   chat:      { v: 1, d: <device id>, f: <name>, p?: <profile id>, t?: <text>, k?: <kind>, x?: <data> }
//   broadcast: { v: 1, b: 1, t: <text>, ts: <ms>, sig: <Ed25519 signature of "ts|text"> } (developer only)
//   read marks on your own read channel: { v: 1, d: <device id>, r: { <hashed channel>: <relay time> } }
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pcc.Core.Relay;

public sealed partial class MessagingService : IRelayListener
{
    public const string BroadcastTopic = "pcc-announce-7f3k9q2m8x4w";
    public const string BroadcastPublicKey = "MCowBQYDK2VwAyEAtwAu9rPlfsh8uPJ8nkcCBFNDLX6wqFjoOizf/wn6t4g=";
    const long BroadcastMaxAgeMs = 24L * 60 * 60 * 1000;
    const int MaxText = 500, MaxData = 3000;
    static readonly string[] Kinds = ["nudge", "status", "countdowns"];
    [GeneratedRegex("^pcc[a-z2-7]{16}$")] private static partial Regex TopicPattern();
    [GeneratedRegex("^[0-9a-f]{20}$")] private static partial Regex ProfilePattern();
    [GeneratedRegex("^pccread[0-9a-f]{24}$")] private static partial Regex ReadPattern();
    [GeneratedRegex("^[0-9a-f]{16}$")] private static partial Regex MarkPattern();

    readonly IRelay _relay;
    readonly Log _log;
    readonly Action<string, object?> _emit;
    readonly Func<string?> _broadcastKey;
    readonly Action _restart;
    volatile string[] _topics = [];
    volatile string _deviceId = "", _profileId = "", _readTopic = "";
    bool _configured;

    public MessagingService(IRelay relay, Log log, Action<string, object?> emit, Func<string?> broadcastKeyFile, Action restartListening)
    {
        _relay = relay; _log = log; _emit = emit; _broadcastKey = broadcastKeyFile; _restart = restartListening;
    }

    public bool CanBroadcast => _broadcastKey() != null;

    public IEnumerable<string> Topics()
    {
        yield return BroadcastTopic;
        foreach (var t in _topics) yield return t;
        if (_readTopic != "") yield return _readTopic;
    }

    public bool Handles(string topic) => topic == BroadcastTopic || topic == _readTopic && _readTopic != "" || _topics.Contains(topic);

    public void Handle(RelayEvent e)
    {
        JsonObject? p;
        try { p = JsonNode.Parse(e.Message) as JsonObject; } catch { return; }
        if (p == null || p["v"]?.GetValueKind() != JsonValueKind.Number || (double)p["v"]! != 1) return;
        string kind = Json.Str(p["k"]); if (!Kinds.Contains(kind)) kind = "";
        bool hasText = p["t"]?.GetValueKind() == JsonValueKind.String;
        if (!hasText && kind == "") return;
        string text = hasText ? Cut((string)p["t"]!, MaxText) : "";

        if (e.Topic == BroadcastTopic)
        {
            if (text == "" || !VerifyBroadcast(p)) { _log.Warn("messages", "Ignored a broadcast with a missing or wrong signature"); return; }
            _emit("onMessage", new { id = e.Id, topic = e.Topic, broadcast = true, from = "PCC", text, ts = (long)(double)p["ts"]! });
        }
        else if (_readTopic != "" && e.Topic == _readTopic)
        {
            if (Json.Str(p["d"]) == _deviceId || p["r"] is not JsonObject r) return;
            _emit("onMessage", new { readMarks = r.DeepClone() });
        }
        else if (_topics.Contains(e.Topic))
        {
            var d = Json.Str(p["d"]);
            if (d != "" && d == _deviceId) return;   // our own message coming back
            bool mine = _profileId != "" && Json.Str(p["p"]) == _profileId;
            JsonNode? data = kind != "" && p["x"] is JsonObject x ? x.DeepClone() : null;
            string from = Json.Str(p["f"]) is { Length: > 0 } fs ? fs : "Someone";
            _emit("onMessage", new { id = e.Id, topic = e.Topic, broadcast = false, from = Cut(from, 40), text, ts = e.Time * 1000, kind, data, device = Cut(d, 40), mine });
        }
    }

    static string Cut(string s, int n) => s.Length > n ? s[..n] : s;

    static bool VerifyBroadcast(JsonObject p)
    {
        if (p["t"]?.GetValueKind() != JsonValueKind.String || p["ts"]?.GetValueKind() != JsonValueKind.Number || p["sig"]?.GetValueKind() != JsonValueKind.String) return false;
        double ts = (double)p["ts"]!;
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ts) > BroadcastMaxAgeMs) return false;
        return Keys.Verify(BroadcastPublicKey, Encoding.UTF8.GetBytes($"{JsNumber(ts)}|{(string)p["t"]!}"), (string)p["sig"]!);
    }

    // How JavaScript writes a whole number (the signature covers "ts|text" as JS made it).
    static string JsNumber(double d) => d == Math.Floor(d) && Math.Abs(d) < 1e21 ? ((long)d).ToString() : d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>From the dashboard: which channels to listen on, and this device's id.</summary>
    public object Configure(JsonElement? config)
    {
        var c = config ?? default;
        string S(string n) => c.ValueKind == JsonValueKind.Object && c.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var next = c.ValueKind == JsonValueKind.Object && c.TryGetProperty("topics", out var t) && t.ValueKind == JsonValueKind.Array
            ? t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => TopicPattern().IsMatch(x)).ToArray()
            : [];
        var nextRead = ReadPattern().IsMatch(S("readTopic")) ? S("readTopic") : "";
        bool changed = string.Join(',', next) != string.Join(',', _topics) || nextRead != _readTopic || !_configured;
        _topics = next;
        _deviceId = S("deviceId");
        _profileId = ProfilePattern().IsMatch(S("profileId")) ? S("profileId") : "";
        _readTopic = nextRead;
        _configured = true;
        if (changed) _restart();
        return new { ok = true, canBroadcast = CanBroadcast };
    }

    public async Task<object> Send(JsonElement? message)
    {
        var m = message ?? default;
        string S(string n) => m.ValueKind == JsonValueKind.Object && m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        string topic = S("topic"), body = Cut(S("text").Trim(), MaxText), kind = Kinds.Contains(S("kind")) ? S("kind") : "";
        if (!TopicPattern().IsMatch(topic) || (body == "" && kind == "")) return new { ok = false, error = "Nothing to send" };
        var payload = new JsonObject { ["v"] = 1, ["d"] = _deviceId, ["f"] = Cut(S("from"), 40) };
        if (_profileId != "") payload["p"] = _profileId;
        if (body != "") payload["t"] = body;
        if (kind != "")
        {
            payload["k"] = kind;
            if (m.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                var raw = data.GetRawText();
                if (JsonNode.Parse(raw)!.ToJsonString(Json.Options).Length > MaxData) return new { ok = false, error = "Too much to send in one message" };
                payload["x"] = JsonNode.Parse(raw);
            }
        }
        try
        {
            var sent = await _relay.Publish(topic, payload.ToJsonString(Json.Options));
            string id = sent.ValueKind == JsonValueKind.Object && sent.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString()! : "";
            long ts = sent.ValueKind == JsonValueKind.Object && sent.TryGetProperty("time", out var tm) && tm.ValueKind == JsonValueKind.Number && tm.GetInt64() > 0
                ? tm.GetInt64() * 1000 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return new { ok = true, id, ts };
        }
        catch (Exception ex)
        {
            _log.Warn("messages", "could not send: " + ex.Message);
            return new { ok = false, error = "Could not reach the relay. Check your connection." };
        }
    }

    /// <summary>How far you've read each chat, for your other devices.</summary>
    public async Task<object> Read(JsonElement? marks)
    {
        if (_readTopic == "" || marks is not { ValueKind: JsonValueKind.Object } mk) return new { ok = false };
        var r = new JsonObject();
        foreach (var prop in mk.EnumerateObject().Take(60))
            if (MarkPattern().IsMatch(prop.Name) && prop.Value.ValueKind == JsonValueKind.Number && double.IsFinite(prop.Value.GetDouble()))
                r[prop.Name] = (long)Math.Floor(prop.Value.GetDouble());
        try { await _relay.Publish(_readTopic, new JsonObject { ["v"] = 1, ["d"] = _deviceId, ["r"] = r }.ToJsonString(Json.Options)); return new { ok = true }; }
        catch { return new { ok = false }; }
    }

    /// <summary>Developer only: works when the broadcast key file is on this PC.</summary>
    public async Task<object> Broadcast(string text)
    {
        var body = Cut((text ?? "").Trim(), MaxText);
        if (body == "") return new { ok = false, error = "Nothing to send" };
        var keyFile = _broadcastKey();
        if (keyFile == null) return new { ok = false, error = "This computer does not hold the broadcast key." };
        try
        {
            long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var sig = Keys.Sign(await File.ReadAllTextAsync(keyFile), Encoding.UTF8.GetBytes($"{ts}|{body}"));
            await _relay.Publish(BroadcastTopic, new JsonObject { ["v"] = 1, ["b"] = 1, ["t"] = body, ["ts"] = ts, ["sig"] = sig }.ToJsonString(Json.Options));
            _log.Info("messages", "Broadcast sent");
            return new { ok = true };
        }
        catch (Exception ex)
        {
            _log.Error("messages", "Broadcast failed: " + ex.Message);
            return new { ok = false, error = ex.Message };
        }
    }
}
