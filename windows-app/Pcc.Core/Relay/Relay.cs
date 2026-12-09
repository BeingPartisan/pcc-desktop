// The public relay (ntfy.sh) that messages, sync and feedback all travel through.
// No account: whoever knows a channel's name can post to it and listen to it, so the names
// (and, for sync and feedback, the encryption) are what keep things private.
//
// One streaming connection listens to every channel at once. The relay sends one JSON event
// per line; a dropped connection is retried after 5 s, doubling up to 60 s, and resumes from the
// last event it saw. Same behaviour as Electron PCC's messaging.js.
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
}

public sealed class NtfyRelay : IRelay, IDisposable
{
    public const string DefaultUrl = "https://ntfy.sh";
    const int CatchUpSeconds = 10 * 60;

    readonly HttpClient _http;
    readonly string _url;
    readonly Log _log;
    readonly List<IRelayListener> _listeners = new();
    readonly HashSet<string> _seen = new();
    readonly Queue<string> _seenOrder = new();
    readonly object _gate = new();
    CancellationTokenSource? _cts;
    long _lastTime;
    bool _configured;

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
            long since = _lastTime > 0 ? _lastTime : DateTimeOffset.UtcNow.ToUnixTimeSeconds() - CatchUpSeconds;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{_url}/{string.Join(',', topics)}/json?since={since}");
                using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Relay answered {(int)res.StatusCode}");
                delay = 5000;
                using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line == null) break;
                    if (line.Trim().Length == 0) continue;
                    if (Parse(line) is { } e) Dispatch(e);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.Warn("relay", "connection to the relay dropped: " + ex.Message); }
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
    }

    public async Task<JsonElement> Publish(string topic, object payload)
    {
        var message = payload is string s ? s : JsonSerializer.Serialize(payload, Json.Options);
        var body = JsonSerializer.Serialize(new { topic, message }, Json.Options);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var res = await _http.PostAsync(_url, new StringContent(body, Encoding.UTF8, "application/json"), cts.Token);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Relay answered {(int)res.StatusCode}");
        try { using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token)); return d.RootElement.Clone(); }
        catch { return JsonDocument.Parse("{}").RootElement.Clone(); }
    }

    /// <summary>What a channel still holds (the relay keeps about 12 hours), without staying connected.</summary>
    public async Task<List<RelayEvent>> Poll(string topic, string since)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var text = await _http.GetStringAsync($"{_url}/{topic}/json?poll=1&since={since}", cts.Token);
        return text.Split('\n').Select(l => l.Trim()).Where(l => l != "").Select(Parse).OfType<RelayEvent>().ToList();
    }

    public void Dispose() { Stop(); _http.Dispose(); }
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
