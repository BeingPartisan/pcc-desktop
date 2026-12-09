// Settings that belong to this PC (hotkey, island and Desktop mode options, window size...),
// in one small JSON file. Written to a temporary file first and then swapped in, so a crash
// half-way through a save can't leave a broken file behind.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Core;

public sealed class SettingsStore
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly string _file;
    readonly object _lock = new();
    JsonObject _root;

    public SettingsStore(string file)
    {
        _file = file;
        _root = Load(file);
    }

    static JsonObject Load(string file)
    {
        try
        {
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o) return o;
        }
        catch { /* a damaged file: start fresh rather than refuse to start */ }
        return new JsonObject();
    }

    public T Get<T>(string key, T fallback)
    {
        lock (_lock)
        {
            if (!_root.TryGetPropertyValue(key, out var node) || node is null) return fallback;
            try { return node.Deserialize<T>() ?? fallback; } catch { return fallback; }
        }
    }

    public JsonNode? GetNode(string key) { lock (_lock) return _root.TryGetPropertyValue(key, out var n) ? n?.DeepClone() : null; }

    public void Set<T>(string key, T value)
    {
        lock (_lock)
        {
            _root[key] = value is JsonNode n ? n.DeepClone() : JsonSerializer.SerializeToNode(value);
            Save();
        }
    }

    /// <summary>Everything, as a copy (for backups).</summary>
    public JsonObject Snapshot() { lock (_lock) return (JsonObject)_root.DeepClone(); }

    /// <summary>Replace everything (restoring a backup).</summary>
    public void ReplaceAll(JsonObject all) { lock (_lock) { _root = (JsonObject)all.DeepClone(); Save(); } }

    public void Remove(string key) { lock (_lock) { if (_root.Remove(key)) Save(); } }

    void Save()
    {
        var tmp = _file + ".tmp";
        File.WriteAllText(tmp, _root.ToJsonString(Json));
        File.Move(tmp, _file, true);
    }
}
