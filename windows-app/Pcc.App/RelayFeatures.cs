// Sync, Messages and Feedback: the parts that talk through the public relay (ntfy.sh).
// The work is done in Pcc.Core.Relay; this connects it to the dashboard's window.pcc calls.
using System;
using System.Text.Json;
using Pcc.App.Platform;
using Pcc.Core;
using Pcc.Core.Relay;

namespace Pcc.App;

public sealed class RelayFeatures : IDisposable
{
    public NtfyRelay Relay { get; }
    public MessagingService Messaging { get; }
    public SyncService Sync { get; }
    public FeedbackService Feedback { get; }

    // The sync code is the key to everything synced, so Windows encrypts it for this user only.
    static string Protect(string code) => Secrets.Protect(code, "PCC sync code");
    static string? Unprotect(string secret) => Secrets.Unprotect(secret, "PCC sync code");

    readonly Log _log;

    public RelayFeatures(AppPaths paths, Log log, Bridge bridge, bool testCopy)
    {
        _log = log;
        Relay = new NtfyRelay(log) { SinceFile = paths.File("relay-since.txt") };
        // A connection that slept through a sleep or a network change is usually dead without anyone noticing:
        // open a fresh one straight away (it catches up on what arrived meanwhile).
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnNetwork;
        string? BroadcastKey() => paths.KeyFile("pcc-broadcast-key.pem");
        Messaging = new MessagingService(Relay, log, bridge.Emit, BroadcastKey, Relay.Restart);
        Sync = new SyncService(Relay, log, bridge.Emit, paths.File("sync.json"), Protect, Unprotect, () => BroadcastKey() != null);
        Feedback = new FeedbackService(Relay, log, bridge.Emit, paths, Host.Version, testCopy ? "nativetest" : "");
        Relay.Add(Messaging);
        Relay.Add(Sync);
        Relay.Add(Feedback);
        Feedback.Start();

        bridge.Handle("messagesConfigure", a =>
        {
            var r = Messaging.Configure(Bridge.Obj(a, 0));
            Relay.MarkConfigured();
            return r;
        });
        bridge.Handle("messagesSend", async a => await Messaging.Send(Bridge.Obj(a, 0)));
        bridge.Handle("messagesRead", async a => await Messaging.Read(Bridge.Obj(a, 0)));
        bridge.Handle("messagesBroadcast", async a => await Messaging.Broadcast(Bridge.Str(a, 0)));

        bridge.Handle("syncStatus", _ => Sync.Status());
        bridge.Handle("syncStart", async a => await Sync.Start(Bridge.Obj(a, 0) is JsonElement o && o.TryGetProperty("since", out var sn) && sn.TryGetInt64(out var since) ? since : 0));
        bridge.Handle("syncSend", async a => await Sync.Send(Bridge.Obj(a, 0)));
        bridge.Handle("syncShowCode", _ => Sync.Code);
        bridge.Handle("syncQr", a => Sync.Qr(Bridge.Bool(a, 0)));
        bridge.Handle("syncCreate", async _ => await Sync.Create());
        bridge.Handle("syncJoin", async a => await Sync.Join(Bridge.Str(a, 0)));
        bridge.Handle("syncLeave", _ => Sync.Leave());
        bridge.Handle("syncRename", a => Sync.Rename(Bridge.Str(a, 0)));

        // The dashboard sends feedbackMark(id, done); Electron's preload wrapped them as { id, done }.
        bridge.Handle("feedbackSend", async a => await Feedback.Send(Bridge.Obj(a, 0)));
        bridge.Handle("feedbackStatus", _ => Feedback.Status());
        bridge.Handle("feedbackList", _ => Feedback.List());
        bridge.Handle("feedbackMark", a => Feedback.Mark(JsonSerializer.SerializeToElement(new
        {
            id = a.Length > 0 ? (a[0].ValueKind == JsonValueKind.String ? a[0].GetString() : a[0].GetRawText()) : null,
            done = Bridge.Bool(a, 1),
        })));
    }

    DateTime _lastKick;
    void Kick(string why)
    {
        if (!Relay.Listening || DateTime.UtcNow - _lastKick < TimeSpan.FromSeconds(5)) return;
        _lastKick = DateTime.UtcNow;
        _log.Info("relay", "reconnecting after " + why);
        Relay.Restart();
    }
    void OnPower(object? s, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Kick("sleep"); }
    void OnNetwork(object? s, EventArgs e) => Kick("a network change");

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnNetwork;
        Feedback.Dispose(); Relay.Dispose();
    }
}
