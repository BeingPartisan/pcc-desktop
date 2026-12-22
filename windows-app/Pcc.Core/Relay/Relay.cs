// The public relay (ntfy.sh) that messages, sync and feedback all travel through.
// No account: whoever knows a channel's name can post to it and listen to it, so the names
// (and, for sync and feedback, the encryption) are what keep things private.
//
// One streaming connection listens to every channel at once. The relay sends one JSON event
// per line, plus a keep-alive every 45 s. A dropped connection is retried after 5 s, doubling up
// to 60 s; one that goes quiet for 100 s (dead after sleep or a Wi-Fi change, without Windows
// noticing) is dropped and reopened. Each connection resumes from the last event seen, which is
// kept on disk, so a restart catches up on what the relay still holds (about 12 hours).
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Core.Relay;

/// <summary>One message event from the relay. Time is in seconds.</summary>
public sealed record RelayEvent(string Id, string Topic, string Message, long Time);

/// <summary>A part of PCC that owns some channels on the shared connection.</summary>
public interface IRelayListener
{
    IEnumerable<string> Topics();
    bool Handles(string topic);
    void Handle(RelayEvent e);
}

public interface IRelay
{
    Task<JsonElement> Publish(string topic, object payload);
    Task<List<RelayEvent>> Poll(string topic, string since);
    void Refresh();
    /// <summary>A message with a file attached (ntfy keeps it about 3 hours; 2 MB at most without an account).</summary>
    Task PublishFile(string topic, byte[] file, string fileName, string message) => throw new NotSupportedException();
}

public sealed class NtfyRelay : IRelay, IDisposable
{
    public const string DefaultUrl = "https://ntfy.sh";
    const int CatchUpSeconds = 10 * 60;            // first start: the last 10 minutes
    const int RelayKeepsSeconds = 12 * 60 * 60 - 120;  // the relay keeps messages about 12 hours
    static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(100), ConnectLimit = TimeSpan.FromSeconds(30);
    static readonly TimeSpan[] RateLimitRetries = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(24)];

    readonly HttpClient _http;
    readonly string _url;
    readonly Log _log;
    readonly List<IRelayListener> _listeners = new();
    readonly HashSet<string> _seen = new();
    readonly Queue<string> _seenOrder = new();
    readonly object _gate = new();
    CancellationTokenSource? _cts;
    long _lastTime;
    long _savedTime;
    bool _configured;
    DateTime _quotaUntil;

    /// <summary>Where the last event's time is kept between runs (null = not kept).</summary>
    public string? SinceFile
    {
        get => _sinceFile;
        set
        {
            _sinceFile = value;
            try { if (value != null && File.Exists(value) && long.TryParse(File.ReadAllText(value).Trim(), out var t)) _lastTime = _savedTime = t; } catch { }
        }
    }
    string? _sinceFile;

    public NtfyRelay(Log log, string url = DefaultUrl, HttpMessageHandler? handler = null)
    {
        _log = log; _url = url.TrimEnd('/');
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PCC", "3"));
    }

    public void Add(IRelayListener l) { lock (_gate) _listeners.Add(l); }

    /// <summary>The dashboard has said which channels to use; from now on, Refresh connects.</summary>
    public void MarkConfigured() => _configured = true;

    /// <summary>Reconnect, because the set of channels changed.</summary>
    public void Refresh() { if (_configured) Restart(); }

    public void Restart()
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts = cts = new CancellationTokenSource();
        }
        _ = Task.Run(() => ListenLoop(cts.Token));
    }

    public void Stop() { lock (_gate) { _cts?.Cancel(); _cts = null; } }

    public bool Listening { get { lock (_gate) return _cts != null && !_cts.IsCancellationRequested; } }

    async Task ListenLoop(CancellationToken ct)
    {
        int delay = 5000;
        while (!ct.IsCancellationRequested)
        {
            string[] topics;
            lock (_gate) topics = _listeners.SelectMany(l => l.Topics()).Distinct().ToArray();
            if (topics.Length == 0) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long since = _lastTime > 0 ? Math.Max(_lastTime, now - RelayKeepsSeconds) : now - CatchUpSeconds;
            // This connection's own clock: it gives up when the relay goes quiet for too long.
            using var conn = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bool quiet = false;
            try
            {
                conn.CancelAfter(ConnectLimit);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{_url}/{string.Join(',', topics)}/json?since={since}");
                using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, conn.Token);
                if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Relay answered {(int)res.StatusCode}");
                delay = 5000;
                using var stream = await res.Content.ReadAsStreamAsync(conn.Token);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (!ct.IsCancellationRequested)
                {
                    conn.CancelAfter(SilenceLimit);   // every line, keep-alives included, resets it
                    var line = await reader.ReadLineAsync(conn.Token);
                    if (line == null) break;
                    if (line.Trim().Length == 0) continue;
                    if (Parse(line) is { } e) Dispatch(e);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { quiet = true; _log.Info("relay", "the relay went quiet, reconnecting"); }
            catch (Exception ex) { _log.Warn("relay", "connection to the relay dropped: " + ex.Message); }
            SaveSince();
            if (quiet) { delay = 5000; try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { return; } continue; }
            try { await Task.Delay(delay, ct); } catch (OperationCanceledException) { return; }
            delay = Math.Min(delay * 2, 60000);
        }
    }

    /// <summary>A line from the relay, if it's a message event.</summary>
    public static RelayEvent? Parse(string line)
    {
        try
        {
            using var d = JsonDocument.Parse(line);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("event", out var ev) || ev.GetString() != "message") return null;
            string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            long t = r.TryGetProperty("time", out var tv) && tv.ValueKind == JsonValueKind.Number ? tv.GetInt64() : 0;
            return new RelayEvent(S("id"), S("topic"), S("message"), t);
        }
        catch { return null; }
    }

    /// <summary>Hands an event from the live connection to whoever owns its channel (once per event id).</summary>
    public void Dispatch(RelayEvent e)
    {
        IRelayListener? owner;
        lock (_gate)
        {
            if (!_seen.Add(e.Id)) return;
            _seenOrder.Enqueue(e.Id);
            if (_seenOrder.Count > 500) _seen.Remove(_seenOrder.Dequeue());
            _lastTime = Math.Max(_lastTime, e.Time);
            owner = _listeners.FirstOrDefault(l => l.Handles(e.Topic));
        }
        try { owner?.Handle(e); }
        catch (Exception ex) { _log.Warn("relay", "an incoming message could not be handled: " + ex.Message); }
        SaveSince();
    }

    /// <summary>Keeps the last event's time on disk (at most once a minute while things arrive).</summary>
    void SaveSince()
    {
        long t; lock (_gate) t = _lastTime;
        if (_sinceFile == null || t <= _savedTime || (t - _savedTime < 60 && _savedTime > 0 && DateTime.UtcNow < _nextSave)) return;
        _savedTime = t; _nextSave = DateTime.UtcNow.AddMinutes(1);
        try { File.WriteAllText(_sinceFile, t.ToString()); } catch { }
    }
    DateTime _nextSave;

    public async Task<JsonElement> Publish(string topic, object payload)
    {
        var message = payload is string s ? s : JsonSerializer.Serialize(payload, Json.Options);
        var body = JsonSerializer.Serialize(new { topic, message }, Json.Options);
        // "Too many requests" (429): the relay lets a burst through, then about one every few seconds.
        // Wait and try again rather than lose the message (a lost piece loses a whole sync message).
        // The relay takes 250 messages a day per internet connection (all your devices on it share
        // that). Once it says the day's are used up, don't knock again for half an hour: each try fails.
        if (DateTime.UtcNow < _quotaUntil) throw new HttpRequestException("Relay answered 429 (daily limit used up)");
        for (int attempt = 0; ; attempt++)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var res = await _http.PostAsync(_url, new StringContent(body, Encoding.UTF8, "application/json"), cts.Token);
            if ((int)res.StatusCode == 429)
            {
                string why = "";
                try { why = await res.Content.ReadAsStringAsync(cts.Token); } catch { }
                if (why.Contains("42908") || why.Contains("daily", StringComparison.OrdinalIgnoreCase))
                {
                    _quotaUntil = DateTime.UtcNow.AddMinutes(30);
                    _log.Warn("relay", "the relay's daily limit (250 messages per internet connection) is used up; PCC tries again in 30 min, nothing is lost");
                    throw new HttpRequestException("Relay answered 429 (daily limit used up)");
                }
            }
            if ((int)res.StatusCode == 429 && attempt < RateLimitRetries.Length)
            {
                var wait = res.Headers.RetryAfter?.Delta is { } ra && ra > TimeSpan.Zero && ra < TimeSpan.FromSeconds(60) ? ra : RateLimitRetries[attempt];
                _log.Info("relay", $"the relay asked to slow down; trying again in {wait.TotalSeconds:0} s");
                await Task.Delay(wait);
                continue;
            }
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Relay answered {(int)res.StatusCode}");
            try { using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token)); return d.RootElement.Clone(); }
            catch { return JsonDocument.Parse("{}").RootElement.Clone(); }
        }
    }

    public async Task PublishFile(string topic, byte[] file, string fileName, string message)
    {
        if (DateTime.UtcNow < _quotaUntil) throw new HttpRequestException("Relay answered 429 (daily limit used up)");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var req = new HttpRequestMessage(HttpMethod.Put, $"{_url}/{topic}") { Content = new ByteArrayContent(file) };
        req.Headers.TryAddWithoutValidation("X-Filename", fileName);
        req.Headers.TryAddWithoutValidation("X-Message", message);
        using var res = await _http.SendAsync(req, cts.Token);
        if ((int)res.StatusCode == 429)
        {
            string why = "";
            try { why = await res.Content.ReadAsStringAsync(cts.Token); } catch { }
            if (why.Contains("42908") || why.Contains("daily", StringComparison.OrdinalIgnoreCase)) _quotaUntil = DateTime.UtcNow.AddMinutes(30);
        }
        if ((int)res.StatusCode == 413) throw new HttpRequestException("Relay answered 413 (file too big)");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Relay answered {(int)res.StatusCode}");
    }

    /// <summary>What a channel still holds (the relay keeps about 12 hours), without staying connected.</summary>
    public async Task<List<RelayEvent>> Poll(string topic, string since)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var text = await _http.GetStringAsync($"{_url}/{topic}/json?poll=1&since={since}", cts.Token);
        return text.Split('\n').Select(l => l.Trim()).Where(l => l != "").Select(Parse).OfType<RelayEvent>().ToList();
    }

    public void Dispose() { Stop(); _savedTime = 0; _nextSave = DateTime.MinValue; SaveSince(); _http.Dispose(); }
}

/// <summary>JSON settings shared by the relay parts: names as written, no escaping of non-English letters.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
    public static string Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : "";
    /// <summary>A JSON number as a double, however the node was made (parsed or built).</summary>
    public static bool Num(JsonNode? n, out double d)
    {
        d = 0;
        return n is JsonValue v && v.GetValueKind() == JsonValueKind.Number
            && double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d);
    }
    /// <summary>A JSON number as a double, or null.</summary>
    public static double? Num(JsonNode? n) => Num(n, out var d) ? d : null;
}
