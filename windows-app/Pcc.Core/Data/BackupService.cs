// Export, import and automatic backups, the same files as Electron PCC (main.js), so backups
// move freely between the two:
//   { app: 'personal-command-center', appVersion, exportedAt, data: <the dashboard's storage>,
//     main: { config: <pcc-config.json>, playtime: <pcc-playtime.json> } }
// The mail password and other secrets are never included.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Core.Data;

public sealed class BackupService
{
    public const string AppId = "personal-command-center";
    const int Keep = 10;

    readonly AppPaths _paths;
    readonly SettingsStore _config;
    readonly Log _log;
    readonly string _version;
    readonly Func<string> _hotkey;
    readonly Action<string> _setHotkey;
    JsonObject? _pending;

    public BackupService(AppPaths paths, SettingsStore config, Log log, string version, Func<string> hotkey, Action<string> setHotkey)
    {
        _paths = paths; _config = config; _log = log; _version = version; _hotkey = hotkey; _setHotkey = setHotkey;
    }

    string PlaytimeFile => _paths.File("pcc-playtime.json");
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Stamp(DateTime now) => now.ToString("yyyy-MM-dd_HH-mm-ss");
    static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    public JsonObject Build(JsonElement? rendererData)
    {
        // Electron kept the shortcut in pcc-config.json; native keeps it with the other PC settings.
        var config = _config.Snapshot();
        config["hotkey"] = _hotkey();
        JsonNode playtime;
        try { playtime = JsonNode.Parse(File.ReadAllText(PlaytimeFile)) ?? new JsonObject(); } catch { playtime = new JsonObject(); }
        return new JsonObject
        {
            ["app"] = AppId, ["appVersion"] = _version, ["exportedAt"] = Iso(DateTimeOffset.UtcNow),
            ["data"] = rendererData is { ValueKind: JsonValueKind.Object } d ? JsonNode.Parse(d.GetRawText()) : new JsonObject(),
            ["main"] = new JsonObject { ["config"] = config, ["playtime"] = playtime },
        };
    }

    public async Task<object> Export(JsonElement? rendererData, string file)
    {
        try
        {
            await File.WriteAllTextAsync(file, Build(rendererData).ToJsonString(Pretty));
            _log.Info("data", "exported to " + file);
            return new { ok = true, filePath = file };
        }
        catch (Exception ex) { _log.Error("data", "export failed: " + ex.Message); return new { ok = false, error = ex.Message }; }
    }

    /// <summary>A safety copy in the backups folder; only the newest 10 are kept.</summary>
    public async Task<object> Backup(JsonElement? data, string reason, DateTime? now = null)
    {
        try
        {
            Directory.CreateDirectory(_paths.Backups);
            var file = Path.Combine(_paths.Backups, $"pcc-backup-{Stamp(now ?? DateTime.Now)}.json");
            await File.WriteAllTextAsync(file, Build(data).ToJsonString(Compact));
            foreach (var old in Directory.GetFiles(_paths.Backups, "pcc-backup-*.json").Select(Path.GetFileName)
                         .OrderByDescending(f => f, StringComparer.Ordinal).Skip(Keep))
                try { File.Delete(Path.Combine(_paths.Backups, old!)); } catch { }
            _log.Info("data", $"backup saved ({(reason == "" ? "manual" : reason)}): {Path.GetFileName(file)}");
            return new { ok = true, filePath = file };
        }
        catch (Exception ex) { _log.Error("data", "backup failed: " + ex.Message); return new { ok = false, error = ex.Message }; }
    }

    /// <summary>Step 1 of an import: read and check a file. Nothing changes yet.</summary>
    public object Pick(string file)
    {
        try
        {
            var parsed = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            if (parsed == null || Relay.Json.Str(parsed["app"]) != AppId || parsed["data"] is not JsonObject data)
                return new { ok = false, error = "That file is not a PCC backup." };
            _pending = parsed;
            return new { ok = true, fileName = Path.GetFileName(file), exportedAt = parsed["exportedAt"]?.DeepClone(), data = data.DeepClone() };
        }
        catch (Exception ex)
        {
            _log.Error("data", "could not read the import file: " + ex.Message);
            return new { ok = false, error = "Could not read that file: " + ex.Message };
        }
    }

    /// <summary>Step 2, once confirmed: settings and playtime. The dashboard restores its own data and reloads.</summary>
    public object Apply()
    {
        var backup = _pending;
        _pending = null;
        if (backup == null) return new { ok = false, error = "No import in progress" };
        if (backup["main"]?["config"] is JsonObject config) RestoreConfig(config);
        if (backup["main"]?["playtime"] is JsonObject playtime) File.WriteAllText(PlaytimeFile, playtime.ToJsonString(Pretty));
        _log.Info("data", "imported from a backup made " + Relay.Json.Str(backup["exportedAt"]));
        return new { ok = true };
    }

    /// <summary>pcc-config.json from a backup or from Electron PCC (its shortcut goes to the PC settings).</summary>
    public void RestoreConfig(JsonObject config)
    {
        var c = (JsonObject)config.DeepClone();
        if (Relay.Json.Str(c["hotkey"]) is { Length: > 0 } hk) _setHotkey(hk);
        c.Remove("hotkey");
        _config.ReplaceAll(c);
    }
}
