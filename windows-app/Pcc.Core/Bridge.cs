// The dashboard's line to the rest of PCC. The dashboard calls window.pcc.name(...args);
// each call arrives here by name and gets an answer. The names and answers are the same as
// Electron PCC's preload.js, so the dashboard works unchanged.
//   - Handle(name, fn): a real answer.
//   - Default(name, value): what to say while a feature isn't built yet. Every name has one,
//     shaped like the real answer, so the dashboard never trips over "null". Calls to a
//     default are logged once each, as a to-do list.
//   - Emit(event, payload): push something to the dashboard's window.pcc.onX(callback) listeners.
using System.Text.Json;

namespace Pcc.Core;

public sealed class Bridge
{
    public delegate Task<object?> Handler(JsonElement[] args);

    readonly Dictionary<string, Handler> _handlers = new();
    readonly Dictionary<string, Func<object?>> _defaults = new();
    readonly HashSet<string> _reported = new();
    readonly Log _log;

    /// <summary>Raised to send an event to the dashboard: (listener name such as "onSyncReceived", payload).</summary>
    public event Action<string, object?>? Emitted;

    public Bridge(Log log) { _log = log; }

    public void Handle(string name, Handler fn) => _handlers[name] = fn;
    public void Handle(string name, Func<JsonElement[], object?> fn) => _handlers[name] = a => Task.FromResult(fn(a));
    public void Default(string name, object? value) => _defaults[name] = () => value;
    public void Default(string name, Func<object?> value) => _defaults[name] = value;

    public bool IsBuilt(string name) => _handlers.ContainsKey(name);
    public IEnumerable<string> Known => _handlers.Keys.Concat(_defaults.Keys).Distinct().OrderBy(n => n);
    public IEnumerable<string> NotBuilt => _defaults.Keys.Where(n => !_handlers.ContainsKey(n)).OrderBy(n => n);

    public async Task<object?> Call(string name, JsonElement[] args)
    {
        if (_handlers.TryGetValue(name, out var fn))
        {
            try { return await fn(args); }
            catch (Exception ex)
            {
                _log.Error("bridge", $"{name} failed: {ex.Message}");
                return _defaults.TryGetValue(name, out var d) ? d() : null;
            }
        }
        lock (_reported)
            if (_reported.Add(name)) _log.Info("bridge", $"not built yet: {name}" + (_defaults.ContainsKey(name) ? "" : " (no default either)"));
        return _defaults.TryGetValue(name, out var def) ? def() : null;
    }

    public void Emit(string listener, object? payload) => Emitted?.Invoke(listener, payload);

    // Small helpers for reading arguments.
    public static string Str(JsonElement[] a, int i, string fallback = "") =>
        a.Length > i && a[i].ValueKind == JsonValueKind.String ? a[i].GetString() ?? fallback : fallback;
    public static bool Bool(JsonElement[] a, int i, bool fallback = false) =>
        a.Length > i && (a[i].ValueKind == JsonValueKind.True || a[i].ValueKind == JsonValueKind.False) ? a[i].GetBoolean() : fallback;
    public static double Num(JsonElement[] a, int i, double fallback = 0) =>
        a.Length > i && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : fallback;
    public static JsonElement? Obj(JsonElement[] a, int i) =>
        a.Length > i && a[i].ValueKind == JsonValueKind.Object ? a[i] : null;
}
