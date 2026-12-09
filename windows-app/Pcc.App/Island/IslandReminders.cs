// Reminders set from the island's Remind box ("call Andy in 20 min", "gym tomorrow at 7").
// Kept across restarts, encrypted for this Windows user; one that came due while PCC was closed
// fires as soon as PCC starts again.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows.Threading;
using Pcc.Core;
using Pcc.Core.Island;

namespace Pcc.App.Island;

public sealed class IslandReminders
{
    const int Max = 50;
    readonly Pcc.App.Platform.Secrets.FileSecret _file;
    readonly Log _log;
    readonly List<Reminder> _list = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>A reminder is due now.</summary>
    public event Action<Reminder>? Due;
    public event Action? Changed;
    public int Version { get; private set; }

    public IslandReminders(string file, Log log)
    {
        _file = new Pcc.App.Platform.Secrets.FileSecret(file, "pcc-island-reminders");
        _log = log;
        try { if (_file.Load() is string j) _list.AddRange(JsonSerializer.Deserialize<List<Reminder>>(j) ?? []); }
        catch (Exception ex) { _log.Warn("reminders", "couldn't read reminders: " + ex.Message); }
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    /// <summary>Coming up, soonest first.</summary>
    public IReadOnlyList<Reminder> Upcoming => _list.OrderBy(r => r.At).ToList();

    /// <summary>Sets one from plain words; null when no time was found in them.</summary>
    public Reminder? Add(string words)
    {
        var r = PlainReminder.Parse(words, DateTime.Now);
        if (r == null) return null;
        _list.Add(r);
        while (_list.Count > Max) _list.Remove(_list.OrderBy(x => x.At).Last());
        Save();
        _log.Info("reminders", "reminder set " + PlainReminder.When(r.At, DateTime.Now));
        return r;
    }

    public void Cancel(Reminder r) { if (_list.Remove(r)) Save(); }

    void Check()
    {
        var now = DateTime.Now;
        var due = _list.Where(r => r.At <= now).OrderBy(r => r.At).ToList();
        if (due.Count == 0) return;
        foreach (var r in due) _list.Remove(r);
        Save();
        foreach (var r in due) Due?.Invoke(r);
    }

    void Save()
    {
        try { _file.Save(_list.Count == 0 ? null : JsonSerializer.Serialize(_list)); }
        catch (Exception ex) { _log.Warn("reminders", "couldn't save reminders: " + ex.Message); }
        Version++;
        Changed?.Invoke();
    }
}
