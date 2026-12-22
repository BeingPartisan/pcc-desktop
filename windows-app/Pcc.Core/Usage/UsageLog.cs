// Screen time and play time for Desktop mode's cards: how long each app was in front, per day.
// Kept on this PC only (usage.json in PCC's data folder), 14 days at most. Nothing leaves the PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Core.Usage;

public sealed class UsageLog
{
    public const int KeepDays = 14;

    // day ("yyyy-MM-dd") -> app name -> seconds. Games are counted in both.
    readonly Dictionary<string, Dictionary<string, double>> _apps = new();
    readonly Dictionary<string, Dictionary<string, double>> _games = new();
    readonly object _lock = new();
    readonly string? _file;

    public UsageLog(string? file = null)
    {
        _file = file;
        if (file != null && File.Exists(file))
        {
            try { Read(JsonNode.Parse(File.ReadAllText(file)) as JsonObject); }
            catch { /* a broken file: start again */ }
        }
    }

    static string Day(DateTime t) => t.ToString("yyyy-MM-dd");

    /// <summary>Counts seconds of an app being in front at this local time.</summary>
    public void Add(DateTime at, string app, double seconds, bool game)
    {
        if (string.IsNullOrWhiteSpace(app) || seconds <= 0) return;
        app = app.Trim();
        if (app.Length > 60) app = app[..60];
        lock (_lock)
        {
            Bump(_apps, Day(at), app, seconds);
            if (game) Bump(_games, Day(at), app, seconds);
            Trim(at);
        }
    }

    static void Bump(Dictionary<string, Dictionary<string, double>> table, string day, string app, double s)
    {
        if (!table.TryGetValue(day, out var d)) table[day] = d = new();
        d[app] = d.GetValueOrDefault(app) + s;
    }

    void Trim(DateTime now)
    {
        string oldest = Day(now.AddDays(-(KeepDays - 1)));
        foreach (var t in new[] { _apps, _games })
            foreach (var k in t.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) t.Remove(k);
    }

    /// <summary>What the cards show: today's apps (most first), yesterday's total, and the last 7 days of games.</summary>
    public object Snapshot(DateTime now, int topApps = 8, int topGames = 6)
    {
        lock (_lock)
        {
            var today = _apps.GetValueOrDefault(Day(now)) ?? new();
            var yesterday = _apps.GetValueOrDefault(Day(now.AddDays(-1))) ?? new();
            var week = new Dictionary<string, double>();
            for (int i = 0; i < 7; i++)
                foreach (var (g, s) in _games.GetValueOrDefault(Day(now.AddDays(-i))) ?? new()) week[g] = week.GetValueOrDefault(g) + s;
            static long Ms(double s) => (long)Math.Round(s * 1000);
            return new
            {
                today = new
                {
                    total = Ms(today.Values.Sum()),
                    yesterday = Ms(yesterday.Values.Sum()),
                    apps = today.OrderByDescending(kv => kv.Value).Take(topApps).Select(kv => new { name = kv.Key, ms = Ms(kv.Value) }).ToArray(),
                },
                week = new
                {
                    total = Ms(week.Values.Sum()),
                    games = week.OrderByDescending(kv => kv.Value).Take(topGames).Select(kv => new { name = kv.Key, ms = Ms(kv.Value) }).ToArray(),
                },
            };
        }
    }

    public void Save()
    {
        if (_file == null) return;
        string json;
        lock (_lock) json = new JsonObject { ["apps"] = Write(_apps), ["games"] = Write(_games) }.ToJsonString();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", json);
            File.Move(_file + ".tmp", _file, true);
        }
        catch { /* the next save tries again */ }
    }

    static JsonObject Write(Dictionary<string, Dictionary<string, double>> t)
    {
        var o = new JsonObject();
        foreach (var (day, apps) in t)
        {
            var d = new JsonObject();
            foreach (var (a, s) in apps) d[a] = Math.Round(s, 1);
            o[day] = d;
        }
        return o;
    }

    void Read(JsonObject? root)
    {
        if (root == null) return;
        void Load(string key, Dictionary<string, Dictionary<string, double>> t)
        {
            if (root[key] is not JsonObject days) return;
            foreach (var (day, apps) in days)
            {
                if (apps is not JsonObject a) continue;
                var d = t[day] = new();
                foreach (var (name, v) in a) if (v is JsonValue jv && jv.TryGetValue<double>(out var s)) d[name] = s;
            }
        }
        Load("apps", _apps);
        Load("games", _games);
    }
}
