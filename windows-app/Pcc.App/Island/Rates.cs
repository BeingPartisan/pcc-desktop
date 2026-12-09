// Today's exchange rates for the island's Sum box ("100 usd to inr"), from Frankfurter
// (free, no account, European Central Bank rates). Only the two currency codes are sent.
// Kept for an hour so typing doesn't ask again on every key.
using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pcc.App.Island;

static class Rates
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    static readonly ConcurrentDictionary<string, (double Rate, DateTime At)> Cache = new();

    public static double? Cached(string from, string to)
    {
        if (from == to) return 1;
        return Cache.TryGetValue(from + to, out var c) && DateTime.Now - c.At < TimeSpan.FromHours(1) ? c.Rate : null;
    }

    public static async Task<double?> Get(string from, string to)
    {
        if (Cached(from, to) is double hit) return hit;
        try
        {
            var json = await Http.GetStringAsync($"https://api.frankfurter.app/latest?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("rates", out var rates) && rates.TryGetProperty(to, out var r) && r.TryGetDouble(out var rate))
            {
                Cache[from + to] = (rate, DateTime.Now);
                return rate;
            }
        }
        catch { /* offline or an unknown currency */ }
        return null;
    }
}
