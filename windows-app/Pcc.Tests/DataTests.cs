// Backups, and moving across from Electron PCC. The Electron tests build a throwaway Electron
// profile with the same Electron as Electron PCC (test values only), then read it back.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Core;
using Pcc.Core.Data;

namespace Pcc.Tests;

public class BackupTests
{
    static BackupService Make(TempFolder t, out SettingsStore cfg, out string hotkey)
    {
        var paths = new AppPaths(t.Path);
        cfg = new SettingsStore(paths.File("pcc-config.json"));
        var hk = "Ctrl+Alt+P";
        hotkey = hk;
        var svc = new BackupService(paths, cfg, new Log(paths), "3.0.0", () => hk, v => hk = v);
        return svc;
    }

    [Fact]
    public async Task Backups_have_Electrons_shape_and_keep_the_newest_ten()
    {
        using var t = new TempFolder();
        var svc = Make(t, out var cfg, out _);
        cfg.Set("gamesFolder", "D:\\Games");
        var data = JsonDocument.Parse("""{"tasks":[{"title":"Andy's list"}],"n":3}""").RootElement;
        for (int i = 0; i < 12; i++) await svc.Backup(data, "daily", new DateTime(2026, 12, 1 + i, 9, 0, 0));
        var dir = Path.Combine(t.Path, "backups");
        var files = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(f => f).ToArray();
        Assert.Equal(10, files.Length);
        Assert.Equal("pcc-backup-2026-12-03_09-00-00.json", files[0]);
        var b = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, files[^1])))!;
        Assert.Equal("personal-command-center", (string?)b["app"]);
        Assert.Equal("Andy's list", (string?)b["data"]!["tasks"]![0]!["title"]);
        Assert.Equal("D:\\Games", (string?)b["main"]!["config"]!["gamesFolder"]);
        Assert.Equal("Ctrl+Alt+P", (string?)b["main"]!["config"]!["hotkey"]);
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", (string?)b["exportedAt"]);
    }

    [Fact]
    public void Import_checks_the_file_then_restores_settings_and_shortcut()
    {
        using var t = new TempFolder();
        var svc = Make(t, out var cfg, out _);
        var bad = Path.Combine(t.Path, "bad.json");
        File.WriteAllText(bad, """{"app":"something-else","data":{}}""");
        Assert.Contains("not a PCC backup", JsonSerializer.Serialize(svc.Pick(bad)));
        File.WriteAllText(bad, """{"app":"personal-command-center","data":[1,2]}""");
        Assert.Contains("not a PCC backup", JsonSerializer.Serialize(svc.Pick(bad)));
        Assert.Contains("No import in progress", JsonSerializer.Serialize(svc.Apply()));

        var good = Path.Combine(t.Path, "pcc-export-2026-12-09.json");
        File.WriteAllText(good, """{"app":"personal-command-center","exportedAt":"2026-12-09T10:00:00.000Z","data":{"notes":"Champ"},"main":{"config":{"hotkey":"Ctrl+Shift+Space","mail":{"email":"godfather@test.invalid"}},"playtime":{"Game":42}}}""");
        var picked = JsonSerializer.Serialize(svc.Pick(good));
        Assert.Contains("\"ok\":true", picked);
        Assert.Contains("\"notes\":\"Champ\"", picked);
        Assert.Contains("\"ok\":true", JsonSerializer.Serialize(svc.Apply()));
        Assert.Equal("godfather@test.invalid", cfg.Get<JsonElement>("mail", default).GetProperty("email").GetString());
        Assert.False(cfg.Snapshot().ContainsKey("hotkey"));
        Assert.Contains("42", File.ReadAllText(Path.Combine(t.Path, "pcc-playtime.json")));
    }
}

/// <summary>A throwaway Electron profile, made once for all the import tests.</summary>
public sealed class ElectronProfile : IDisposable
{
    public readonly TempFolder Dir = new();
    public bool Ok { get; }

    public ElectronProfile()
    {
        var root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "package.json"))) root = Path.GetDirectoryName(root);
        var electron = root == null ? null : Path.Combine(root, "node_modules", "electron", "dist", "electron.exe");
        if (electron == null || !File.Exists(electron))
        {
            Console.WriteLine("no electron at " + electron);
            if (Environment.GetEnvironmentVariable("PCC_REQUIRE_NODE") == "1") throw new InvalidOperationException("Electron PCC's Electron is needed for the import tests.");
            return;
        }
        var script = Path.Combine(AppContext.BaseDirectory, "compat", "electron-profile.js");
        for (int i = 0; i < 2; i++)   // twice: the second start turns the log into a table
        {
            var psi = new ProcessStartInfo(electron) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(Dir.Path);
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(60000)) { p.Kill(); return; }
        }
        Ok = File.Exists(Path.Combine(Dir.Path, "Local State"));
        if (!Ok && Environment.GetEnvironmentVariable("PCC_REQUIRE_NODE") == "1")
            throw new InvalidOperationException("Electron ran but made no profile in " + Dir.Path + ": " + string.Join(", ", Directory.GetFileSystemEntries(Dir.Path).Select(Path.GetFileName)));
    }

    public static byte[]? Unprotect(byte[] b)
    {
        try { return ProtectedData.Unprotect(b, null, DataProtectionScope.CurrentUser); } catch { return null; }
    }

    public void Dispose() => Dir.Dispose();
}

public class ElectronImportTests(ElectronProfile e) : IClassFixture<ElectronProfile>
{
    string Ldb => Path.Combine(e.Dir.Path, "Local Storage", "leveldb");

    [Fact]
    public void Reads_localStorage_from_the_log_and_the_compressed_table()
    {
        if (!e.Ok) return;
        Assert.Contains(Directory.GetFiles(Ldb), f => f.EndsWith(".ldb"));
        var s = LocalStorageFile.Read(Ldb, "file://");
        Assert.Equal("""[{"id":"t1","title":"Godfather test task — ✓ (edited)","done":true}]""", s["tasks"]);   // newest wins
        Assert.Contains("TheLegendaryOne", s["settings"]);
        Assert.False(s.ContainsKey("gone"));           // deleted
        Assert.False(s.ContainsKey("note5"));          // deleted after being written to the table
        Assert.Contains("Daddy Dom note number 299", s["note299"]);
        Assert.Equal(299 + 3, s.Count);                // 299 notes, tasks, settings, __lastAutoBackup
    }

    [Fact]
    public void Opens_Electrons_safeStorage_secrets()
    {
        if (!e.Ok) return;
        var key = ElectronImport.SafeStorageKey(Path.Combine(e.Dir.Path, "Local State"), ElectronProfile.Unprotect);
        Assert.NotNull(key);
        var sync = Convert.FromBase64String(File.ReadAllText(Path.Combine(e.Dir.Path, "sync-secret.b64")));
        Assert.Equal("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM", ElectronImport.Decrypt(key!, sync));
        Assert.Equal("abcdefghijklmnop", ElectronImport.Decrypt(key!, File.ReadAllBytes(Path.Combine(e.Dir.Path, "pcc-mail-secret.bin"))));
        var wrong = new byte[32];
        Assert.Null(ElectronImport.Decrypt(wrong, sync));
    }

    [Fact]
    public void Moves_everything_across_once_without_touching_Electrons_folder()
    {
        if (!e.Ok) return;
        // An Electron PCC folder: the throwaway profile plus PCC's own files (copied, so the shared one stays as it is).
        using var from = new TempFolder();
        CopyDir(e.Dir.Path, from.Path);
        File.WriteAllText(Path.Combine(from.Path, "pcc-config.json"), """{"hotkey":"Ctrl+Alt+Space","mail":{"email":"andy@test.invalid"}}""");
        File.WriteAllText(Path.Combine(from.Path, "pcc-playtime.json"), """{"Some Game":3600}""");
        var secret = File.ReadAllText(Path.Combine(from.Path, "sync-secret.b64"));
        File.WriteAllText(Path.Combine(from.Path, "sync.json"), $$$"""{"deviceId":"dev-1","deviceName":"Champ laptop","devices":{"p1":{"name":"Phone","seen":1}},"codeSecret":"{{{secret}}}"}""");
        File.WriteAllText(Path.Combine(from.Path, "custom-logo.png"), "png");
        Directory.CreateDirectory(Path.Combine(from.Path, "backups"));
        File.WriteAllText(Path.Combine(from.Path, "backups", "pcc-backup-2026-12-01_10-00-00.json"), """{"app":"personal-command-center","data":{"old":1}}""");
        var before = Snapshot(from.Path);

        using var to = new TempFolder();
        var paths = new AppPaths(to.Path);
        Assert.True(ElectronImport.Due(paths, from.Path));
        var r = ElectronImport.Run(from.Path, paths, new Log(paths), ElectronProfile.Unprotect);
        ElectronImport.Mark(paths, from.Path, r);

        Assert.Empty(r.Missed);
        Assert.Equal("Ctrl+Alt+Space", r.Hotkey);
        Assert.Equal("SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM", r.SyncCode);
        Assert.Equal("abcdefghijklmnop", r.MailPassword);
        Assert.Equal("Electron PCC", r.StorageFrom);
        Assert.Contains("TheLegendaryOne", r.Storage!["settings"]);
        var cfg = File.ReadAllText(paths.File("pcc-config.json"));
        Assert.Contains("andy@test.invalid", cfg);
        Assert.DoesNotContain("hotkey", cfg);
        var sync = File.ReadAllText(paths.File("sync.json"));
        Assert.Contains("Champ laptop", sync);
        Assert.DoesNotContain("codeSecret", sync);     // the Electron-encrypted code isn't carried over as it is
        Assert.True(File.Exists(paths.File("custom-logo.png")));
        Assert.True(File.Exists(Path.Combine(to.Path, "backups", "pcc-backup-2026-12-01_10-00-00.json")));
        Assert.False(ElectronImport.Due(paths, from.Path));   // once only
        Assert.Equal(before, Snapshot(from.Path));             // Electron's folder unchanged
    }

    [Fact]
    public void Falls_back_to_the_newest_backup_when_the_data_cannot_be_read()
    {
        using var from = new TempFolder();
        Directory.CreateDirectory(Path.Combine(from.Path, "backups"));
        File.WriteAllText(Path.Combine(from.Path, "backups", "pcc-backup-2026-12-01_10-00-00.json"), """{"app":"personal-command-center","data":{"tasks":"old"}}""");
        File.WriteAllText(Path.Combine(from.Path, "backups", "pcc-backup-2026-12-05_10-00-00.json"), """{"app":"personal-command-center","data":{"tasks":[1,2],"name":"Godfather"}}""");
        using var to = new TempFolder();
        var paths = new AppPaths(to.Path);
        var r = ElectronImport.Run(from.Path, paths, new Log(paths), _ => null);
        Assert.Equal("pcc-backup-2026-12-05_10-00-00.json", r.StorageFrom);
        Assert.Equal("[1,2]", r.Storage!["tasks"]);
        Assert.Equal("\"Godfather\"", r.Storage["name"]);
    }

    static void CopyDir(string src, string dest)
    {
        foreach (var d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(d.Replace(src, dest));
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            try { File.Copy(f, f.Replace(src, dest), true); } catch (IOException) { }
    }

    static string Snapshot(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f)
        .Select(f => { try { return f + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))); } catch { return f; } }));
}
