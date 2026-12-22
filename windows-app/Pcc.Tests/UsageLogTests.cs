using System.Text.Json;
using Pcc.Core.Usage;

namespace Pcc.Tests;

/// <summary>Screen time and play time for Desktop mode (UsageLog): per-day totals, the week of games, saving.</summary>
public class UsageLogTests
{
    static JsonElement Snap(UsageLog log, DateTime now) => JsonSerializer.SerializeToElement(log.Snapshot(now));

    [Fact]
    public void Today_apps_sorted_and_yesterday_total()
    {
        var log = new UsageLog();
        var now = new DateTime(2026, 12, 21, 22, 0, 0);
        log.Add(now.AddDays(-1), "Chrome", 600, false);
        log.Add(now, "VS Code", 90, false);
        log.Add(now, "Chrome", 30, false);
        log.Add(now, "VS Code", 60, false);
        var s = Snap(log, now);
        Assert.Equal(180_000, s.GetProperty("today").GetProperty("total").GetInt64());
        Assert.Equal(600_000, s.GetProperty("today").GetProperty("yesterday").GetInt64());
        var apps = s.GetProperty("today").GetProperty("apps");
        Assert.Equal("VS Code", apps[0].GetProperty("name").GetString());
        Assert.Equal(150_000, apps[0].GetProperty("ms").GetInt64());
    }

    [Fact]
    public void Games_add_up_over_seven_days_only()
    {
        var log = new UsageLog();
        var now = new DateTime(2026, 12, 21, 12, 0, 0);
        log.Add(now, "Minecraft", 3600, true);
        log.Add(now.AddDays(-6), "Minecraft", 1800, true);
        log.Add(now.AddDays(-7), "Minecraft", 9999, true);   // eight days ago: not this week
        log.Add(now, "Chrome", 500, false);                   // not a game
        var week = Snap(log, now).GetProperty("week");
        Assert.Equal(5_400_000, week.GetProperty("total").GetInt64());
        Assert.Single(week.GetProperty("games").EnumerateArray());
    }

    [Fact]
    public void Keeps_fourteen_days_and_survives_a_save()
    {
        string file = Path.Combine(Path.GetTempPath(), "pcc-usage-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var now = new DateTime(2026, 12, 21, 12, 0, 0);
            var log = new UsageLog(file);
            log.Add(now.AddDays(-20), "Old app", 100, false);
            log.Add(now, "Champ's game", 120, true);
            log.Save();
            var again = new UsageLog(file);
            var s = Snap(again, now);
            Assert.Equal(120_000, s.GetProperty("week").GetProperty("total").GetInt64());
            Assert.DoesNotContain("Old app", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }
}
