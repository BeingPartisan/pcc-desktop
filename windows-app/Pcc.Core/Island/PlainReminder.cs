// Reminders in plain words, for the island's Remind box.
//   "remind me to call Andy in 20 min"   "stretch in 1h"   "drink water in 1 hour 30 minutes"
//   "submit the assignment at 6pm"        "at 18:30 call home"   "tomorrow at 9 gym"   "tomorrow standup"
// Gives back what to remind about and when; null when no time could be found.
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pcc.Core.Island;

public sealed record Reminder(string Text, DateTime At);

public static class PlainReminder
{
    public static Reminder? Parse(string input, DateTime now)
    {
        string s = " " + input.Trim() + " ";
        DateTime? at = null;

        // "in 20 min", "in 1h 30m", "in 2 hours", "in 3 days"
        var m = Regex.Match(s, @"\s(?:in|after)\s+((?:\d+(?:\.\d+)?\s*(?:seconds?|secs?|s|minutes?|mins?|m|hours?|hrs?|h|days?|d)\s*(?:and\s+)?)+)(?=\s|$)", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var span = TimeSpan.Zero;
            foreach (Match part in Regex.Matches(m.Groups[1].Value, @"(\d+(?:\.\d+)?)\s*([a-z]+)", RegexOptions.IgnoreCase))
            {
                double n = double.Parse(part.Groups[1].Value, CultureInfo.InvariantCulture);
                span += part.Groups[2].Value.ToLowerInvariant() switch
                {
                    var u when u.StartsWith('s') => TimeSpan.FromSeconds(n),
                    var u when u.StartsWith('h') => TimeSpan.FromHours(n),
                    var u when u.StartsWith('d') => TimeSpan.FromDays(n),
                    _ => TimeSpan.FromMinutes(n),
                };
            }
            if (span > TimeSpan.Zero) { at = now + span; s = s.Remove(m.Index, m.Length).Insert(m.Index, " "); }
        }

        bool tomorrow = false;
        var t = Regex.Match(s, @"\s(tomorrow|tmrw|tmr)(?=\s)", RegexOptions.IgnoreCase);
        if (t.Success) { tomorrow = true; s = s.Remove(t.Index, t.Length).Insert(t.Index, " "); }
        var today = Regex.Match(s, @"\s(today|tonight)(?=\s)", RegexOptions.IgnoreCase);
        bool tonight = today.Success && today.Groups[1].Value.Equals("tonight", StringComparison.OrdinalIgnoreCase);
        if (today.Success) s = s.Remove(today.Index, today.Length).Insert(today.Index, " ");

        if (at == null)
        {
            // "at 6pm", "at 6:30 pm", "at 18:30", "6pm"
            var c = Regex.Match(s, @"\s(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)(?=\s)|\sat\s+(\d{1,2})(?::(\d{2}))?(?=\s)", RegexOptions.IgnoreCase);
            if (c.Success)
            {
                int h = int.Parse(c.Groups[1].Success ? c.Groups[1].Value : c.Groups[4].Value);
                int min = c.Groups[2].Success ? int.Parse(c.Groups[2].Value) : c.Groups[5].Success ? int.Parse(c.Groups[5].Value) : 0;
                string ampm = c.Groups[3].Value.ToLowerInvariant();
                if (ampm == "pm" && h < 12) h += 12;
                if (ampm == "am" && h == 12) h = 0;
                if (ampm == "" && tonight && h < 12) h += 12;
                if (h > 23 || min > 59) return null;
                var day = now.Date.AddDays(tomorrow ? 1 : 0);
                var when = day.AddHours(h).AddMinutes(min);
                // "at 5" said at 3pm means 5pm; any time already gone today means tomorrow.
                if (!tomorrow && when <= now && ampm == "" && h < 12 && day.AddHours(h + 12).AddMinutes(min) > now) when = when.AddHours(12);
                else if (!tomorrow && when <= now) when = when.AddDays(1);
                at = when;
                s = s.Remove(c.Index, c.Length).Insert(c.Index, " ");
            }
            else if (tomorrow) at = now.Date.AddDays(1).AddHours(9);   // "tomorrow" alone: 9 in the morning
        }
        if (at == null) return null;

        string text = Regex.Replace(s, @"^\s*(?:please\s+)?(?:remind\s+me\s+)?(?:(?:to|about|that)\s+)?", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\s+", " ").Trim().TrimEnd('.', ',');
        text = Regex.Replace(text, @"\s+(?:to|at|on|by)$", "", RegexOptions.IgnoreCase).Trim();
        if (text == "") text = "Your reminder";
        return new Reminder(char.ToUpper(text[0]) + text[1..], at.Value);
    }

    /// <summary>"in 20 min", "at 6:00 pm", "tomorrow at 9:00 am" for confirmations.</summary>
    public static string When(DateTime at, DateTime now)
    {
        var d = at - now;
        if (d.TotalMinutes < 1) return "in a moment";
        if (d.TotalMinutes < 60) return $"in {(int)Math.Round(d.TotalMinutes)} min";
        string time = at.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();
        if (at.Date == now.Date) return "at " + time;
        if (at.Date == now.Date.AddDays(1)) return "tomorrow at " + time;
        return at.ToString("ddd d MMM", CultureInfo.InvariantCulture) + " at " + time;
    }
}
