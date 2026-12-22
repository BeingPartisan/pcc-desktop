// The Deck: the phone app's remote for this PC, linked by sync (no QR code).
// Two ways in:
//  - Through the sync relay, from anywhere: media keys and actions (lock, sleep, shut down...). Each is a
//    sealed sync message { type: "deck", act, to }. The relay is slow (a second or so) and counts messages,
//    so the trackpad never goes this way. Only fresh messages reach here (SyncService drops old ones).
//  - Straight over the same Wi-Fi: when the phone opens the Deck it says hello through the relay, and this
//    PC answers with a one-off address (ws://<ip>:<port>/<secret>/deck) for a live connection carrying the
//    trackpad, typing and keys. The secret is new each time the little server starts and only ever travels
//    sealed with the sync key. Not on Public networks (cafés, college Wi-Fi): the relay still works there.
// Off when Settings > Sync devices > "Deck on your phone" is off. The island says when a phone takes over.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Pcc.Core;
using Pcc.Core.Relay;

namespace Pcc.App.Island;

sealed class Deck : IDisposable
{
    readonly Log _log;
    readonly SyncService _sync;
    readonly MediaWatcher? _media;
    readonly Func<bool> _allowed;
    readonly Func<string[], Task<string>> _sendToPhone;
    readonly Action<string> _notice;
    readonly Action<object> _pageAction;
    readonly Func<string?> _shelf;
    readonly int _port;
    readonly object _gate = new();
    readonly List<(Stream s, SemaphoreSlim w)> _live = new();
    TcpListener? _listener;
    string _token = "";
    DateTime _lastUse = DateTime.MinValue, _typeLogged = DateTime.MinValue;
    readonly System.Threading.Timer _idle;

    public Deck(Log log, SyncService sync, MediaWatcher? media, int port, Func<bool> allowed, Func<string[], Task<string>> sendToPhone, Action<string> notice, Action<object> pageAction, Func<string?> shelf)
    {
        _log = log; _sync = sync; _media = media; _port = port; _allowed = allowed; _sendToPhone = sendToPhone; _notice = notice; _pageAction = pageAction; _shelf = shelf;
        _sync.Deck += OnRelay;
        if (_media != null) _media.Changed += info => { _ = PushNowPlaying(); };
        // The little server closes itself after 10 quiet minutes with nobody connected.
        _idle = new System.Threading.Timer(_ => { lock (_gate) if (_live.Count == 0 && DateTime.Now - _lastUse > TimeSpan.FromMinutes(10)) StopServer(); }, null, 60_000, 60_000);
    }

    public void Dispose() { _sync.Deck -= OnRelay; _idle.Dispose(); lock (_gate) StopServer(); }

    // ===== Through the relay =====

    void OnRelay(JsonObject m)
    {
        string to = Json.Str(m["to"]), act = Json.Str(m["act"]), phone = Json.Str(m["from"]);
        if (to != "" && to != _sync.DeviceId) return;          // meant for another PC in the group
        if (!_allowed())
        {
            if (act == "hello") _ = Reply(phone, new JsonObject { ["act"] = "off" });
            return;
        }
        _lastUse = DateTime.Now;
        switch (act)
        {
            case "hello":
                _ = Reply(phone, Here());
                break;
            case "media":
                Run(new JsonObject { ["t"] = "media", ["k"] = Json.Str(m["k"]) }.ToJsonString());
                break;
            case "do":
                Do(Json.Str(m["a"]), "relay");
                break;
        }
    }

    Task Reply(string phone, JsonObject body)
    {
        body["type"] = "deck"; body["to"] = phone;
        return _sync.Send(JsonSerializer.SerializeToElement(body));
    }

    /// <summary>"I'm here": this PC's name and id, what's playing, and the Wi-Fi address when there is one.</summary>
    JsonObject Here(bool anyNetwork = false)
    {
        var o = new JsonObject { ["act"] = "here", ["pc"] = _sync.DeviceName is { Length: > 0 } n ? n : Environment.MachineName, ["id"] = _sync.DeviceId, ["np"] = NowPlaying() };
        string? why = null, lan = null;
        if (!anyNetwork && IslandPhone.OnPublicNetwork()) why = "public";
        else if (IslandPhone.LanAddress() is not { } ip) why = "offline";
        else if (StartServer() is { } token) lan = $"ws://{ip}:{_port}/{token}/deck";
        else why = "busy";
        if (lan != null) o["lan"] = lan; else o["noLan"] = why;
        // the island's Shelf address (its sharing starts if needed), so the app's Deck > Shelf needs no QR
        if (lan != null) { try { if (_shelf() is { Length: > 0 } sh) o["shelf"] = sh; } catch { } }
        return o;
    }

    JsonNode? NowPlaying()
    {
        if (_media?.Current is not { } i || (i.Title == "" && i.Artist == "")) return null;
        return new JsonObject { ["title"] = i.Title, ["artist"] = i.Artist, ["app"] = i.App, ["playing"] = i.Playing };
    }

    /// <summary>Dev: the answer a phone's hello would get (starts the Wi-Fi link).</summary>
    internal string DevHere(bool anyNetwork) => Here(anyNetwork).ToJsonString();

    // ===== Straight over Wi-Fi =====

    string? StartServer()
    {
        lock (_gate)
        {
            if (_listener != null) return _token;
            try
            {
                var l = new TcpListener(IPAddress.Any, _port);
                l.Start();
                _listener = l;
                _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                _ = Accept(l);
                _log.Info("deck", "ready for your phone on the same Wi-Fi");
                return _token;
            }
            catch (Exception ex) { _log.Warn("deck", "couldn't start the Wi-Fi link: " + ex.Message); return null; }
        }
    }

    void StopServer()
    {
        if (_listener == null) return;
        try { _listener.Stop(); } catch { }
        _listener = null; _token = "";
        foreach (var (s, _) in _live) try { s.Close(); } catch { }
        _log.Info("deck", "Wi-Fi link closed");
    }

    async Task Accept(TcpListener l)
    {
        while (true)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(); } catch { return; }
            _ = Task.Run(() => Serve(c));
        }
    }

    async Task Serve(TcpClient c)
    {
        using (c)
        {
            (Stream, SemaphoreSlim)? me = null;
            try
            {
                c.ReceiveTimeout = c.SendTimeout = 15000;
                c.NoDelay = true;
                var s = c.GetStream();
                var (path, key, extra) = await ReadHead(s);
                string token; lock (_gate) token = _token;
                if (token == "" || key == "" || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(path), Encoding.ASCII.GetBytes("/" + token + "/deck")) || !_allowed())
                {
                    await s.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                    return;
                }
                await PhoneRemote.Handshake(s, key);
                c.ReceiveTimeout = 0;
                var w = new SemaphoreSlim(1, 1);
                me = (s, w);
                int count;
                lock (_gate) { _live.Add(me.Value); count = _live.Count; }
                _log.Info("deck", "your phone's Deck connected");
                if (count == 1) OnUi(() => _notice("Your phone's Deck is driving"));
                await Send(s, w, new JsonObject { ["hi"] = Environment.MachineName, ["np"] = NowPlaying() }.ToJsonString());
                await PhoneRemote.Run(s, extra, msg =>
                {
                    if (!_allowed()) throw new IOException("the Deck was turned off");
                    _lastUse = DateTime.Now;
                    if (msg.Contains("\"do\"") && JsonNode.Parse(msg) is JsonObject o && Json.Str(o["t"]) == "do") { Do(Json.Str(o["a"]), "wifi"); return; }
                    // Typing: say how much arrived and where it went (not what), so a "nothing typed" report can be traced.
                    if (msg.StartsWith("{\"t\":\"k\"") && DateTime.Now - _typeLogged > TimeSpan.FromSeconds(10))
                    {
                        _typeLogged = DateTime.Now;
                        _log.Info("deck", $"your phone is typing into '{ForegroundTitle()}'");
                    }
                    Run(msg);
                });
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or JsonException) { }
            catch (Exception ex) { _log.Warn("deck", ex.Message); }
            finally
            {
                if (me is { } m)
                {
                    int left; lock (_gate) { _live.Remove(m); left = _live.Count; }
                    _log.Info("deck", "your phone's Deck left");
                    if (left == 0) OnUi(() => _notice("Deck disconnected"));
                }
            }
        }
    }

    async Task PushNowPlaying()
    {
        (Stream, SemaphoreSlim)[] all; lock (_gate) all = _live.ToArray();
        if (all.Length == 0) return;
        var text = new JsonObject { ["np"] = NowPlaying() }.ToJsonString();
        foreach (var (s, w) in all) { try { await Send(s, w, text); } catch { } }
    }

    static async Task Send(Stream s, SemaphoreSlim w, string text)
    {
        await w.WaitAsync();
        try { await PhoneRemote.SendText(s, text); } finally { w.Release(); }
    }

    static async Task<(string path, string key, byte[] extra)> ReadHead(NetworkStream s)
    {
        var buf = new byte[8192]; int got = 0;
        while (got < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(got));
            if (n == 0) return ("", "", []);
            got += n;
            int end = IndexOf(buf, got);
            if (end < 0) continue;
            var lines = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
            var first = lines[0].Split(' ');
            string key = "";
            foreach (var line in lines)
            {
                int c = line.IndexOf(':');
                if (c > 0 && line[..c].Trim().Equals("sec-websocket-key", StringComparison.OrdinalIgnoreCase)) key = line[(c + 1)..].Trim();
            }
            return (first.Length > 1 && first[0] == "GET" ? first[1] : "", key, buf[(end + 4)..got]);
        }
        return ("", "", []);
    }

    static int IndexOf(byte[] b, int len)
    {
        for (int i = 3; i < len; i++) if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i - 3;
        return -1;
    }

    // ===== Doing things =====

    static void Run(string msg) { try { PhoneRemote.Handle(msg); } catch (JsonException) { } }

    void Do(string a, string how)
    {
        _log.Info("deck", $"action from your phone ({how}): {a}");
        switch (a)
        {
            case "lock": LockWorkStation(); break;
            case "desktop": Run("""{"t":"key","k":"d","mod":"win"}"""); break;
            case "mute": Run("""{"t":"media","k":"mute"}"""); break;
            case "focus": OnUi(() => _pageAction(new { type = "pomo-toggle" })); break;
            case "screenshot": _ = Screenshot(); break;
            case "sleep": OnUi(() => _notice("Sleeping, as your phone asked")); Task.Delay(1500).ContinueWith(_ => SetSuspendState(false, false, false)); break;
            case "shutdown": OnUi(() => _notice("Shutting down in 10 seconds (your phone asked)")); Start("shutdown", "/s /t 10"); break;
            case "cancel-shutdown": Start("shutdown", "/a"); OnUi(() => _notice("Shut down cancelled")); break;
        }
    }

    async Task Screenshot()
    {
        try
        {
            var r = System.Windows.Forms.SystemInformation.VirtualScreen;
            string file = Path.Combine(Path.GetTempPath(), $"PCC screenshot {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            using (var bmp = new System.Drawing.Bitmap(r.Width, r.Height))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, System.Drawing.Point.Empty, r.Size);
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            _log.Info("deck", "screenshot: " + await _sendToPhone([file]));
        }
        catch (Exception ex) { _log.Warn("deck", "screenshot failed: " + ex.Message); }
    }

    static void Start(string exe, string args)
    {
        try { Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); } catch { }
    }

    static void OnUi(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    static string ForegroundTitle()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return "nothing";
        var sb = new StringBuilder(256); GetWindowTextW(h, sb, sb.Capacity);
        GetWindowThreadProcessId(h, out uint pid);
        string exe = ""; try { exe = Process.GetProcessById((int)pid).ProcessName; } catch { }
        var t = sb.ToString(); if (t.Length > 40) t = t[..40];
        return exe + (t != "" ? ": " + t : "");
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
}
