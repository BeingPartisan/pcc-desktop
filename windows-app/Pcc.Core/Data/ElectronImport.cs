// Moving across from Electron PCC, once, on the first start of native PCC. Electron's folder
// (%APPDATA%\personal-command-center) is only ever read, never changed, so Electron PCC keeps
// working and nothing is lost if anything here goes wrong.
//   - The dashboard's data (localStorage), read straight from Electron's LevelDB, so it is
//     up to date to the moment Electron PCC closed. If that fails, the newest backup is used.
//   - Settings, playtime, the Digiicampus cache, game sizes, the feedback outbox, custom logo and
//     wallpaper, custom sounds and old backups: copied as files.
//   - Sync devices, and the sync code and mail app password, which Electron kept encrypted with
//     its safeStorage. They are decrypted here and handed straight to native PCC's own
//     encryption: they are never written down in plain text or logged.
// The developer key files are not copied: AppPaths.KeyFile finds them in Electron's folder.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Pcc.Core.Data;

public sealed record ImportResult(
    bool Ran, Dictionary<string, string>? Storage, string StorageFrom, List<string> Copied,
    string? Hotkey, string? SyncCode, string? MailPassword, List<string> Missed);

public static class ElectronImport
{
    public const string MarkerFile = "electron-import.json";
    const string Origin = "file://";   // Electron PCC's pages are files
    static readonly string[] Files = { "pcc-playtime.json", "pcc-campus.json", "pcc-game-sizes.json", "pcc-feedback-outbox.json" };
    static readonly string[] Folders = { "sounds", "backups", "feedback" };

    /// <summary>Whether to move across: Electron's folder exists and native PCC hasn't been used yet.</summary>
    public static bool Due(AppPaths paths, string? from) =>
        from != null && Directory.Exists(from) && !File.Exists(paths.File(MarkerFile)) && !File.Exists(paths.File("pcc-config.json"));

    /// <param name="unprotect">Windows DPAPI for the current user (no extra entropy), as Chromium uses it.</param>
    public static ImportResult Run(string from, AppPaths paths, Log log, Func<byte[], byte[]?> unprotect)
    {
        var copied = new List<string>();
        var missed = new List<string>();
        Directory.CreateDirectory(paths.Data);

        // Settings. The shortcut moves to native PCC's own settings (the caller does that).
        string? hotkey = null;
        try
        {
            var src = Path.Combine(from, "pcc-config.json");
            if (File.Exists(src) && JsonNode.Parse(File.ReadAllText(src)) is JsonObject cfg)
            {
                hotkey = Relay.Json.Str(cfg["hotkey"]) is { Length: > 0 } h ? h : null;
                cfg.Remove("hotkey");
                File.WriteAllText(paths.File("pcc-config.json"), cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                copied.Add("pcc-config.json");
            }
        }
        catch (Exception ex) { missed.Add("settings"); log.Warn("import", "settings: " + ex.Message); }

        foreach (var name in Files) Copy(Path.Combine(from, name), paths.File(name), name);
        foreach (var f in SafeFiles(from, "custom-*")) Copy(f, paths.File(Path.GetFileName(f)), Path.GetFileName(f));
        foreach (var dir in Folders)
            foreach (var f in SafeFiles(Path.Combine(from, dir), "*"))
                Copy(f, Path.Combine(paths.Data, dir, Path.GetFileName(f)), dir + "\\" + Path.GetFileName(f));

        void Copy(string src, string dest, string label)
        {
            try
            {
                if (!File.Exists(src) || File.Exists(dest)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest);
                copied.Add(label);
            }
            catch (Exception ex) { missed.Add(label); log.Warn("import", $"{label}: {ex.Message}"); }
        }

        // safeStorage: the key in "Local State", itself protected by Windows.
        byte[]? key = null;
        try { key = SafeStorageKey(Path.Combine(from, "Local State"), unprotect); }
        catch (Exception ex) { log.Warn("import", "could not open Electron's saved secrets: " + ex.Message); }

        // Sync: this PC's id and name, the other devices, and the code.
        string? syncCode = null;
        try
        {
            var src = Path.Combine(from, "sync.json");
            if (File.Exists(src) && JsonNode.Parse(File.ReadAllText(src)) is JsonObject s)
            {
                if (Relay.Json.Str(s["codeSecret"]) is { Length: > 0 } secret)
                {
                    syncCode = key == null ? null : Decrypt(key, Convert.FromBase64String(secret));
                    if (syncCode == null) missed.Add("sync code");
                }
                else if (Relay.Json.Str(s["code"]) is { Length: > 0 } plain) syncCode = plain;
                var o = new JsonObject();
                foreach (var k in new[] { "deviceId", "deviceName", "devices" })
                    if (s[k] != null) o[k] = s[k]!.DeepClone();
                File.WriteAllText(paths.File("sync.json"), o.ToJsonString());
                copied.Add("sync.json");
            }
        }
        catch (Exception ex) { missed.Add("sync"); log.Warn("import", "sync: " + ex.Message); }

        string? mailPassword = null;
        var mailFile = Path.Combine(from, "pcc-mail-secret.bin");
        if (File.Exists(mailFile))
        {
            try { mailPassword = key == null ? null : Decrypt(key, File.ReadAllBytes(mailFile)); } catch { }
            if (mailPassword == null) missed.Add("mail password");
        }

        // The dashboard's data.
        Dictionary<string, string>? storage = null;
        string storageFrom = "";
        try
        {
            var ldb = Path.Combine(from, "Local Storage", "leveldb");
            if (Directory.Exists(ldb))
            {
                storage = LocalStorageFile.Read(ldb, Origin);
                storageFrom = "Electron PCC";
                if (storage.Count == 0) storage = null;
            }
        }
        catch (Exception ex) { log.Warn("import", "could not read Electron PCC's dashboard data: " + ex.Message); }
        storage ??= FromNewestBackup(Path.Combine(from, "backups"), log, out storageFrom);
        if (storage == null) missed.Add("dashboard data");

        log.Info("import", $"moved across from Electron PCC: {copied.Count} files, dashboard data {(storage == null ? "not found" : $"{storage.Count} items from {storageFrom}")}"
            + (missed.Count > 0 ? "; could not bring: " + string.Join(", ", missed) : ""));
        return new ImportResult(true, storage, storageFrom, copied, hotkey, syncCode, mailPassword, missed);
    }

    static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : []; } catch { return []; }
    }

    static Dictionary<string, string>? FromNewestBackup(string dir, Log log, out string from)
    {
        from = "";
        foreach (var f in SafeFiles(dir, "pcc-backup-*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject b || Relay.Json.Str(b["app"]) != BackupService.AppId || b["data"] is not JsonObject data) continue;
                from = Path.GetFileName(f);
                // localStorage keeps text: the dashboard stored each value as JSON.
                return data.ToDictionary(kv => kv.Key, kv => kv.Value?.ToJsonString() ?? "null");
            }
            catch (Exception ex) { log.Warn("import", $"{Path.GetFileName(f)}: {ex.Message}"); }
        }
        return null;
    }

    /// <summary>Chromium's os_crypt key: Local State -> os_crypt.encrypted_key -> "DPAPI" + protected bytes.</summary>
    public static byte[]? SafeStorageKey(string localState, Func<byte[], byte[]?> unprotect)
    {
        if (!File.Exists(localState)) return null;
        var enc = Relay.Json.Str(JsonNode.Parse(File.ReadAllText(localState))?["os_crypt"]?["encrypted_key"]);
        if (string.IsNullOrEmpty(enc)) return null;
        var raw = Convert.FromBase64String(enc);
        if (raw.Length < 6 || Encoding.ASCII.GetString(raw, 0, 5) != "DPAPI") return null;
        var key = unprotect(raw[5..]);
        return key is { Length: 32 } ? key : null;
    }

    /// <summary>One safeStorage value: "v10" + 12-byte nonce + AES-256-GCM text + 16-byte tag. Null if it won't open.</summary>
    public static string? Decrypt(byte[] key, byte[] blob)
    {
        if (blob.Length < 3 + 12 + 16 || Encoding.ASCII.GetString(blob, 0, 3) != "v10") return null;
        try
        {
            var nonce = blob.AsSpan(3, 12);
            var cipher = blob.AsSpan(15, blob.Length - 15 - 16);
            var tag = blob.AsSpan(blob.Length - 16);
            var plain = new byte[cipher.Length];
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException) { return null; }
    }

    /// <summary>The note that says this has been done (so it runs once).</summary>
    public static void Mark(AppPaths paths, string from, ImportResult r) =>
        File.WriteAllText(paths.File(MarkerFile), new JsonObject
        {
            ["from"] = from, ["at"] = DateTimeOffset.UtcNow.ToString("o"),
            ["dashboardItems"] = r.Storage?.Count ?? 0, ["dashboardFrom"] = r.StorageFrom,
            ["files"] = new JsonArray(r.Copied.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["missed"] = new JsonArray(r.Missed.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
}
