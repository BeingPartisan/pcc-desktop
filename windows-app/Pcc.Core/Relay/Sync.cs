// Sync between your own devices: the transport, the same as Electron PCC's sync.js (the
// dashboard still decides what changed and how to merge what arrives).
//   channel  'pccsync' + 24 hex of SHA-256(code + '|topic')
//   key      HKDF-SHA256(code, 'pcc-sync-salt', 'pcc-sync-key'), 32 bytes
//   message  JSON -> raw deflate -> AES-256-GCM -> base64url, cut into 3000-character pieces,
//            each sent as { v: 1, s: <message id>, i: <piece>, n: <pieces>, d: <text> }
// The sync code is saved encrypted by Windows for this user (protect/unprotect are given).
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Core.Relay;

public sealed class SyncService : IRelayListener
{
    const int PieceChars = 3000;
    const long PiecesExpireMs = 2 * 60 * 1000;
    /// <summary>A "hello" older than this is history from the catch-up, not a device starting now.</summary>
    const long HelloFreshSeconds = 120;
    /// <summary>One message at a time: several snapshots sent at once burst past the relay's rate limit.</summary>
    readonly SemaphoreSlim _sending = new(1, 1);

    readonly IRelay _relay;
    readonly Log _log;
    readonly Action<string, object?> _emit;
    readonly string _file;
    readonly Func<string, string> _protect;
    readonly Func<string, string?> _unprotect;
    readonly Func<bool> _isDev;
    readonly object _gate = new();
    readonly Dictionary<string, (int n, string?[] got, long at)> _pieces = new();
    readonly HashSet<string> _done = new();
    readonly Queue<string> _doneOrder = new();

    string _code = "", _deviceId = "", _deviceName = "";
    Dictionary<string, (string name, long seen)> _devices = new();
    byte[]? _key;
    string? _topic;
    string _profileId = "", _readTopic = "";
    bool _started;

    public SyncService(IRelay relay, Log log, Action<string, object?> emit, string file,
        Func<string, string> protect, Func<string, string?> unprotect, Func<bool> isDev)
    {
        _relay = relay; _log = log; _emit = emit; _file = file; _protect = protect; _unprotect = unprotect; _isDev = isDev;
        Load();
        UseCode(_code);
    }

    public string Code { get { lock (_gate) return _code; } }
    /// <summary>This PC's id in the sync group (a phone's Deck names which PC it's driving).</summary>
    public string DeviceId { get { lock (_gate) return _deviceId; } }
    /// <summary>The name this PC shows to the other devices.</summary>
    public string DeviceName { get { lock (_gate) return _deviceName; } }

    /// <summary>
    /// A phone's Deck: { type: "deck", act, ... }. Handled natively and never passed to the page.
    /// Only fresh ones arrive here: catching up replays hours of messages, and an old "shut down" must not run.
    /// </summary>
    public event Action<JsonObject>? Deck;
    const long DeckFreshSeconds = 45;

    void Load()
    {
        JsonObject? d = null;
        try { d = JsonNode.Parse(File.ReadAllText(_file)) as JsonObject; } catch { }
        d ??= new JsonObject();
        if (Json.Str(d["codeProtected"]) is { Length: > 0 } secret)
        {
            _code = _unprotect(secret) ?? "";
            if (_code == "") _log.Warn("sync", "the saved sync code could not be read");
        }
        _deviceId = Json.Str(d["deviceId"]) is { Length: > 0 } id ? id : Guid.NewGuid().ToString();
        _deviceName = Json.Str(d["deviceName"]) is { Length: > 0 } nm ? nm : Environment.MachineName;
        if (d["devices"] is JsonObject devs)
            foreach (var (k, v) in devs)
                if (v is JsonObject o) _devices[k] = (Json.Str(o["name"]), Json.Num(o["seen"], out var s) ? (long)s : 0);
    }

    void Save()
    {
        var devs = new JsonObject();
        foreach (var (k, v) in _devices) devs[k] = new JsonObject { ["name"] = v.name, ["seen"] = v.seen };
        var o = new JsonObject { ["deviceId"] = _deviceId, ["deviceName"] = _deviceName, ["devices"] = devs };
        if (_code != "") o["codeProtected"] = _protect(_code);
        try
        {
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _file, true);
        }
        catch (Exception ex) { _log.Warn("sync", "could not save its settings: " + ex.Message); }
    }

    void UseCode(string code)
    {
        _key = code != "" ? SyncCrypto.Key(code) : null;
        _topic = code != "" ? SyncCrypto.Topic(code) : null;
        _profileId = code != "" ? SyncCrypto.ProfileId(code) : "";
        _readTopic = code != "" ? SyncCrypto.ReadTopic(code) : "";
    }

    object[] DeviceList() => _devices.Select(kv => new { id = kv.Key, name = kv.Value.name, seen = kv.Value.seen })
        .OrderByDescending(d => d.seen).Cast<object>().ToArray();

    public object Status()
    {
        lock (_gate) return new { paired = _code != "", deviceId = _deviceId, deviceName = _deviceName, devices = DeviceList(), profileId = _profileId, readTopic = _readTopic };
    }

    // --- relay channel ---

    public IEnumerable<string> Topics() { var t = _topic; return t != null ? [t] : []; }
    public bool Handles(string topic) => _topic != null && topic == _topic;

    public void Handle(RelayEvent e)
    {
        string? whole;
        byte[]? key;
        lock (_gate)
        {
            key = _key;
            if (key == null || e.Topic != _topic) return;
            JsonElement p;
            try { p = JsonDocument.Parse(e.Message).RootElement; } catch { return; }
            if (p.ValueKind != JsonValueKind.Object) return;
            if (!(p.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() == 1)) return;
            if (!(p.TryGetProperty("s", out var sEl) && sEl.ValueKind == JsonValueKind.String)) return;
            if (!(p.TryGetProperty("d", out var dEl) && dEl.ValueKind == JsonValueKind.String)) return;
            if (!(p.TryGetProperty("n", out var nEl) && nEl.ValueKind == JsonValueKind.Number)) return;
            int i = p.TryGetProperty("i", out var iEl) && iEl.ValueKind == JsonValueKind.Number ? iEl.GetInt32() : -1;
            int n = (int)nEl.GetDouble();
            string s = sEl.GetString()!;
            if (n < 1 || n > 200 || _done.Contains(s)) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var old in _pieces.Where(kv => now - kv.Value.at > PiecesExpireMs).Select(kv => kv.Key).ToList()) _pieces.Remove(old);
            if (!_pieces.TryGetValue(s, out var entry)) entry = (n, new string?[n], now);
            if (i < 0 || i >= entry.n) return;
            entry.got[i] = dEl.GetString();
            _pieces[s] = entry;
            if (entry.got.Any(x => x == null)) return;
            _pieces.Remove(s);
            _done.Add(s); _doneOrder.Enqueue(s);
            if (_doneOrder.Count > 2000) _done.Remove(_doneOrder.Dequeue());
            whole = string.Concat(entry.got);
        }
        JsonObject? msg;
        try { msg = JsonNode.Parse(SyncCrypto.Open(key, whole)) as JsonObject; }
        catch { _log.Warn("sync", "a message could not be opened (a different sync code?)"); return; }
        if (msg == null) return;
        object[] list;
        lock (_gate)
        {
            if (Json.Str(msg["from"]) == _deviceId) return;   // our own, coming back
            var name = Json.Str(msg["name"]) is { Length: > 0 } nm ? nm : "Another device";
            _devices[Json.Str(msg["from"])] = (name.Length > 60 ? name[..60] : name, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Save();
            list = DeviceList();
        }
        _emit("onSyncDevices", list);
        // A "hello" is a device that has just started and wants everything. Catching up on the last
        // 12 hours replays old ones too; answering each with a full snapshot hit the relay's rate limit.
        if (Json.Str(msg["type"]) == "deck")
        {
            if (e.Time > 0 && Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - e.Time) <= DeckFreshSeconds) Deck?.Invoke(msg);
            return;
        }
        if (Json.Str(msg["type"]) == "hello" && e.Time > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - e.Time > HelloFreshSeconds) return;
        _emit("onSyncReceived", msg);
    }

    // --- sending ---

    public async Task<object> Send(JsonElement? obj)
    {
        byte[]? key; string? topic; string json;
        lock (_gate)
        {
            key = _key; topic = _topic;
            if (key == null || topic == null) return new { ok = false, error = "Not syncing" };
            var o = obj is { ValueKind: JsonValueKind.Object } el ? (JsonObject)JsonNode.Parse(el.GetRawText())! : new JsonObject();
            o["from"] = _deviceId; o["name"] = _deviceName;
            if (_isDev()) o["dev"] = true; else o.Remove("dev");
            json = o.ToJsonString(Json.Options);
        }
        var sealedText = SyncCrypto.Seal(key, json);
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        int n = (sealedText.Length + PieceChars - 1) / PieceChars;
        await _sending.WaitAsync();
        try
        {
            for (int i = 0; i < n; i++)
            {
                var d = sealedText.Substring(i * PieceChars, Math.Min(PieceChars, sealedText.Length - i * PieceChars));
                await _relay.Publish(topic, new JsonObject { ["v"] = 1, ["s"] = id, ["i"] = i, ["n"] = n, ["d"] = d }.ToJsonString(Json.Options));
            }
            return new { ok = true };
        }
        catch (Exception ex)
        {
            _log.Warn("sync", "could not reach the relay: " + ex.Message);
            return new { ok = false, error = "Could not reach the relay" };
        }
        finally { _sending.Release(); }
    }

    /// <summary>Once per run: catch up on the last 12 hours, then say hello.</summary>
    public async Task<object> Start(long since = 0)
    {
        string? topic;
        lock (_gate) { topic = _topic; if (topic == null || _started) return Status(); _started = true; }
        _relay.Refresh();
        try { foreach (var e in await _relay.Poll(topic, "12h")) Handle(e); }
        catch (Exception ex) { _log.Warn("sync", "could not catch up: " + ex.Message); }
        await Send(JsonDocument.Parse(since > 0 ? $"{{\"type\":\"hello\",\"since\":{since}}}" : "{\"type\":\"hello\"}").RootElement);
        _log.Info("sync", "connected");
        return Status();
    }

    public async Task<object> Create()
    {
        string code;
        lock (_gate) { _code = code = SyncCrypto.NewCode(); _devices.Clear(); UseCode(code); Save(); _started = false; }
        _log.Info("sync", "started a new sync group");
        await Start();
        return Merge(Status(), new { code });
    }

    public async Task<object> Join(string typed)
    {
        var clean = SyncCrypto.Normalize(typed);
        if (clean == null) return new { ok = false, error = "That doesn't look like a sync code. It starts with SYNC- and has six groups of four." };
        lock (_gate) { _code = clean; _devices.Clear(); UseCode(clean); Save(); _started = false; }
        _log.Info("sync", "joined a sync group");
        await Start();
        return Merge(new { ok = true }, Status());
    }

    public object Leave()
    {
        lock (_gate) { _code = ""; _devices.Clear(); UseCode(""); Save(); _started = false; }
        _relay.Refresh();
        _log.Info("sync", "stopped on this device");
        return Status();
    }

    public object Rename(string name)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length > 40) clean = clean[..40];
        lock (_gate) if (clean != "") { _deviceName = clean; Save(); }
        return Status();
    }

    /// <summary>Send to phone: the most a file may be to travel through the relay (ntfy's anonymous limit is 2 MB).</summary>
    public const long RelayFileLimit = 2_000_000;

    /// <summary>
    /// Send to phone: tells your linked phones about a file. Up to 2 MB it travels with the note, encrypted,
    /// as a relay attachment (kept about 3 hours); bigger ones need <paramref name="lanUrl"/>, a one-off
    /// address on this PC's own little server that the phone downloads from over the same Wi-Fi.
    /// The note itself is sealed with the sync key on the files channel, which phones listen to.
    /// </summary>
    public async Task SendFile(string path, string? lanUrl)
    {
        byte[]? key; string code, from;
        lock (_gate) { key = _key; code = _code; from = _deviceName; }
        if (key == null || code == "") throw new InvalidOperationException("Link your phone first (Settings > Sync devices).");
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("That file isn't there any more.");
        bool attach = info.Length <= RelayFileLimit;
        if (!attach && lanUrl == null) throw new InvalidOperationException("Over 2 MB needs your phone on the same Wi-Fi.");
        var note = new JsonObject
        {
            ["v"] = 1, ["kind"] = "file", ["id"] = Guid.NewGuid().ToString("N")[..16],
            ["name"] = info.Name, ["size"] = info.Length, ["from"] = from, ["att"] = attach,
        };
        if (lanUrl != null) note["lan"] = lanUrl;
        string topic = SyncCrypto.FilesTopic(code), sealedNote = SyncCrypto.Seal(key, note.ToJsonString(Json.Options));
        if (attach) await _relay.PublishFile(topic, SyncCrypto.SealBytes(key, await File.ReadAllBytesAsync(path)), "pcc-file.bin", sealedNote);
        else await _relay.Publish(topic, sealedNote);
        _log.Info("sync", attach ? "sent a file to your phone through the relay" : "told your phone about a file to fetch over Wi-Fi");
    }

    /// <summary>"Link a phone": the code as a QR picture (SVG); a stand-in pattern for the blurred preview.</summary>
    public string Qr(bool real)
    {
        var code = Code;
        if (real && code == "") return "";
        try { return QrSvg.Make(real ? code : "SYNC-PCC0-PCC0-PCC0-PCC0-PCC0-PCC0"); } catch { return ""; }
    }

    static JsonObject Merge(object a, object b)
    {
        var o = JsonSerializer.SerializeToNode(a)!.AsObject();
        foreach (var (k, v) in JsonSerializer.SerializeToNode(b)!.AsObject()) o[k] = v?.DeepClone();
        return o;
    }
}

/// <summary>A QR code as an SVG, black on white with a one-square margin (like Electron PCC's).</summary>
public static class QrSvg
{
    public static string Make(string text)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;           // includes a 4-square quiet zone
        int full = m.Count, trim = 3, size = full - 2 * trim;
        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" shape-rendering=\"crispEdges\">");
        sb.Append($"<path fill=\"#ffffff\" d=\"M0 0h{size}v{size}H0z\"/><path stroke=\"#000000\" d=\"");
        for (int y = trim; y < full - trim; y++)
            for (int x = trim; x < full - trim; x++)
            {
                if (!m[y][x]) continue;
                int run = 1;
                while (x + run < full - trim && m[y][x + run]) run++;
                sb.Append($"M{x - trim} {y - trim + 0.5}h{run}");
                x += run - 1;
            }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }
}
