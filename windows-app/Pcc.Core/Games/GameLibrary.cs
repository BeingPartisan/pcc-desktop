// The games library, the same as Electron PCC (main.js): every folder in the games folder is a
// game, its program is the first .exe found (same walk order, so playtime stays attached to the
// same exe), sizes are cached for a week, playtime is kept per exe in pcc-playtime.json.
using System.Text.Json.Nodes;

namespace Pcc.Core.Games;

public sealed record Game(string Name, string ExePath, long SizeBytes, double PlaytimeSeconds, string? Icon);

public sealed class GameLibrary
{
    static readonly string[] Ignore = { "unins", "redist", "setup", "crash", "report", "launcher" };
    static readonly TimeSpan SizeTtl = TimeSpan.FromDays(7);
    static readonly object Lock = new();

    readonly string _playtimeFile, _sizeFile;
    readonly Log _log;

    public GameLibrary(AppPaths paths, Log log)
    {
        _playtimeFile = paths.File("pcc-playtime.json");
        _sizeFile = paths.File("pcc-game-sizes.json");
        _log = log;
    }

    static JsonObject Read(string file)
    {
        try { return JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject(); } catch { return new JsonObject(); }
    }
    static void Write(string file, JsonObject o)
    {
        try { var tmp = file + ".tmp"; File.WriteAllText(tmp, o.ToJsonString(new() { WriteIndented = true })); File.Move(tmp, file, true); } catch { }
    }

    public double Playtime(string exe) { lock (Lock) return Relay.Json.Num(Read(_playtimeFile)[exe]) ?? 0; }

    public double AddPlaytime(string exe, double seconds)
    {
        lock (Lock)
        {
            var map = Read(_playtimeFile);
            var total = (Relay.Json.Num(map[exe]) ?? 0) + seconds;
            map[exe] = total;
            Write(_playtimeFile, map);
            return total;
        }
    }

    /// <summary>The first .exe that isn't an installer, uninstaller, launcher...: Electron's walk exactly.</summary>
    public static string? FindExecutable(string folder)
    {
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos().Select(e => e.FullName + (e is DirectoryInfo ? "\\" : "")).ToList(); }
            catch { continue; }
            foreach (var e in entries)
            {
                if (e.EndsWith('\\')) { stack.Push(e.TrimEnd('\\')); continue; }
                var lower = Path.GetFileName(e).ToLowerInvariant();
                if (lower.EndsWith(".exe") && !Ignore.Any(lower.Contains)) return e;
            }
        }
        return null;
    }

    public static long FolderSize(string folder)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if (e is DirectoryInfo) stack.Push(e.FullName);
                    else try { total += ((FileInfo)e).Length; } catch { }
                }
            }
            catch { }
        }
        return total;
    }

    /// <param name="icon">The program's icon as a data URL (Windows only, so it comes from the app).</param>
    public async Task<List<Game>> Scan(string? gamesDir, bool force, Func<string, string?> icon, DateTimeOffset? now = null)
    {
        if (string.IsNullOrEmpty(gamesDir) || !Directory.Exists(gamesDir))
        {
            _log.Warn("games", "scan skipped: no valid folder configured");
            return [];
        }
        _log.Info("games", $"scanning games library: {gamesDir}{(force ? " (full rescan)" : "")}");
        var started = DateTime.UtcNow;
        long nowMs = (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds();
        JsonObject playtime, sizes;
        lock (Lock) { playtime = Read(_playtimeFile); sizes = Read(_sizeFile); }
        string[] folders;
        try { folders = Directory.GetDirectories(gamesDir); }
        catch (Exception ex) { _log.Error("games", "scan failed: could not read games folder: " + ex.Message); return []; }

        var found = await Task.WhenAll(folders.Select(f => Task.Run(() =>
        {
            var exe = FindExecutable(f);
            if (exe == null) return null;
            long size;
            lock (sizes)
            {
                var hit = sizes[f] as JsonObject;
                size = !force && hit != null && nowMs - (Relay.Json.Num(hit["at"]) ?? 0) < SizeTtl.TotalMilliseconds ? (long)(Relay.Json.Num(hit["sizeBytes"]) ?? 0) : -1;
            }
            if (size < 0)
            {
                size = FolderSize(f);
                lock (sizes) sizes[f] = new JsonObject { ["sizeBytes"] = size, ["at"] = nowMs };
            }
            string? ic = null;
            try { ic = icon(exe); } catch { }
            return new Game(Path.GetFileName(f).Replace('_', ' ').Replace('-', ' '), exe, size, Relay.Json.Num(playtime[exe]) ?? 0, ic);
        })));

        var live = new HashSet<string>(folders, StringComparer.Ordinal);
        foreach (var key in sizes.Select(kv => kv.Key).ToList())
            if (key.StartsWith(gamesDir, StringComparison.Ordinal) && !live.Contains(key)) sizes.Remove(key);
        lock (Lock) Write(_sizeFile, sizes);

        var games = found.Where(g => g != null).Select(g => g!).ToList();
        _log.Info("games", $"scan complete: {games.Count} title(s) found in {(int)(DateTime.UtcNow - started).TotalMilliseconds} ms");
        return games;
    }
}
