// The island's Agents tab: Claude Code sessions at work, and a pop-up when one finishes its turn
// or needs you. Claude Code (2.1.63 or newer) calls a small listener on this PC (127.0.0.1 only)
// through "http" hooks in ~/.claude/settings.json. PCC only adds those hooks when you press
// Connect on this tab (and keeps a backup of the file first); Disconnect takes just PCC's out again.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandAgents : IIslandTab
{
    public enum State { Working, Done, NeedsYou }
    public sealed class Agent { public string Id = "", Project = "", Note = ""; public State State; public DateTime Since = DateTime.Now; }

    static readonly string[] Events = ["SessionStart", "UserPromptSubmit", "Stop", "Notification", "SessionEnd"];
    readonly Log _log;
    readonly int _port;
    readonly Dictionary<string, Agent> _agents = new();
    TcpListener? _listener;
    int _version;

    public string[] Tabs => ["agents"];
    public event Action? Changed;
    /// <summary>An agent finished its turn or needs you (project, what happened).</summary>
    public event Action<string, string>? Alert;

    string Url => $"http://127.0.0.1:{_port}/pcc-agents";
    static string Settings => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    public IslandAgents(Log log, int port) { _log = log; _port = port; }

    void Bump() { _version++; Changed?.Invoke(); }

    // ===== The listener =====

    public void SetOn(bool on)
    {
        if (on && _listener == null)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, _port);
                _listener.Start();
                _ = Accept(_listener);
            }
            catch (Exception ex) { _log.Warn("agents", $"couldn't listen on port {_port}: {ex.Message}"); _listener = null; }
        }
        else if (!on && _listener != null) { try { _listener.Stop(); } catch { } _listener = null; _agents.Clear(); Bump(); }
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
            try
            {
                c.ReceiveTimeout = 3000;
                var s = c.GetStream();
                var buf = new byte[64 * 1024];
                int got = 0, headEnd = -1, length = 0;
                while (got < buf.Length)
                {
                    int n = await s.ReadAsync(buf.AsMemory(got));
                    if (n == 0) break;
                    got += n;
                    if (headEnd < 0)
                    {
                        headEnd = IndexOf(buf, got, "\r\n\r\n"u8);
                        if (headEnd >= 0)
                        {
                            var head = Encoding.ASCII.GetString(buf, 0, headEnd);
                            if (!head.StartsWith("POST /pcc-agents")) break;
                            var cl = head.Split("\r\n").FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                            length = cl != null && int.TryParse(cl[15..].Trim(), out var len) ? len : 0;
                        }
                    }
                    if (headEnd >= 0 && got >= headEnd + 4 + length) break;
                }
                var reply = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"u8.ToArray();
                await s.WriteAsync(reply);
                if (headEnd >= 0 && length > 0 && got >= headEnd + 4 + length)
                {
                    var body = Encoding.UTF8.GetString(buf, headEnd + 4, length);
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => Hook(body)));
                }
            }
            catch { }
        }
    }

    static int IndexOf(byte[] b, int len, ReadOnlySpan<byte> what) => b.AsSpan(0, len).IndexOf(what);

    /// <summary>One hook call from Claude Code.</summary>
    public void Hook(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            string ev = r.TryGetProperty("hook_event_name", out var e) ? e.GetString() ?? "" : "";
            string id = r.TryGetProperty("session_id", out var si) ? si.GetString() ?? "" : "";
            string cwd = r.TryGetProperty("cwd", out var cw) ? cw.GetString() ?? "" : "";
            if (id == "") return;
            if (ev == "SessionEnd") { _agents.Remove(id); Bump(); return; }
            if (!_agents.TryGetValue(id, out var a)) _agents[id] = a = new Agent { Id = id };
            if (cwd != "") a.Project = Path.GetFileName(cwd.TrimEnd('\\', '/'));
            if (a.Project == "") a.Project = "Claude Code";
            var was = a.State;
            switch (ev)
            {
                case "UserPromptSubmit": a.State = State.Working; a.Note = ""; break;
                case "Stop": a.State = State.Done; a.Note = ""; Alert?.Invoke(a.Project, "Claude finished"); break;
                case "Notification":
                    a.State = State.NeedsYou;
                    a.Note = r.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                    Alert?.Invoke(a.Project, a.Note != "" ? a.Note : "Claude needs you");
                    break;
                case "SessionStart": a.State = State.Done; break;
            }
            if (a.State != was || ev == "SessionStart") a.Since = DateTime.Now;
            Bump();
        }
        catch (Exception ex) { _log.Warn("agents", "odd hook call: " + ex.Message); }
    }

    // ===== Claude Code's settings =====

    /// <summary>Whether PCC's hooks are in Claude Code's settings.</summary>
    public bool Connected
    {
        get
        {
            try { return File.Exists(Settings) && File.ReadAllText(Settings).Contains("/pcc-agents"); } catch { return false; }
        }
    }

    void Connect(bool on)
    {
        try
        {
            JsonObject root = File.Exists(Settings) ? JsonNode.Parse(File.ReadAllText(Settings), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new() : new();
            if (File.Exists(Settings)) File.Copy(Settings, Settings + ".pcc-backup", true);
            var hooks = root["hooks"] as JsonObject;
            if (hooks == null) { if (!on) return; root["hooks"] = hooks = new JsonObject(); }
            foreach (var ev in Events)
            {
                // Take PCC's entries out (so Connect twice doesn't add twice) …
                if (hooks[ev] is JsonArray list)
                {
                    for (int i = list.Count - 1; i >= 0; i--)
                        if (list[i]?.ToJsonString().Contains("/pcc-agents") == true) list.RemoveAt(i);
                    if (list.Count == 0) hooks.Remove(ev);
                }
                // … and put them back when connecting.
                if (on)
                {
                    if (hooks[ev] is not JsonArray l2) hooks[ev] = l2 = new JsonArray();
                    l2.Add(new JsonObject { ["hooks"] = new JsonArray(new JsonObject { ["type"] = "http", ["url"] = Url, ["timeout"] = 5 }) });
                }
            }
            if (hooks.Count == 0) root.Remove("hooks");
            Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
            File.WriteAllText(Settings, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            _log.Info("agents", on ? "connected Claude Code (backup: settings.json.pcc-backup)" : "disconnected Claude Code");
        }
        catch (Exception ex) { _log.Warn("agents", "couldn't change Claude Code's settings: " + ex.Message); }
        Bump();
    }

    // ===== The page =====

    public string Key(string tab) => $"agents{_version}|{DateTime.Now:HHmm}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        bool connected = Connected;
        if (_agents.Count == 0)
        {
            w.Empty("Terminal", "No agents running", connected
                ? "Start Claude Code and its sessions show up here."
                : "Connect Claude Code to see its sessions here and get a heads-up when one finishes.");
        }
        else
        {
            foreach (var a in _agents.Values.OrderBy(a => a.State == State.NeedsYou ? 0 : a.State == State.Working ? 1 : 2).ThenByDescending(a => a.Since))
                body.Add(Row(w, a));
        }
        var b = new Button { Content = connected ? "Disconnect Claude Code" : "Connect Claude Code", Style = (Style)w.FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0),
            ToolTip = connected ? "Takes PCC's hooks out of Claude Code's settings" : "Adds hooks to Claude Code's settings.json (a backup is kept). Needs Claude Code 2.1.63 or newer." };
        b.Click += (_, e) => { e.Handled = true; Connect(!connected); };
        body.Add(b);
    }

    UIElement Row(IslandWindow w, Agent a)
    {
        var card = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Tones.Tile), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6) };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var color = a.State switch { State.Working => Color.FromRgb(255, 159, 10), State.NeedsYou => Color.FromRgb(255, 69, 58), _ => Color.FromRgb(48, 209, 88) };
        g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = a.Project, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        string what = a.State switch { State.Working => "Working…", State.NeedsYou => a.Note != "" ? a.Note : "Needs you", _ => "Done, your turn" };
        s.Children.Add(new TextBlock { Text = what, FontSize = 11.5, Foreground = (Brush)w.FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(s, 1); g.Children.Add(s);
        var d = DateTime.Now - a.Since;
        var t = new TextBlock { Text = d.TotalMinutes < 1 ? "now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m" : $"{(int)d.TotalHours}h", FontSize = 11, Foreground = (Brush)w.FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(t, 2); g.Children.Add(t);
        card.Child = g;
        return card;
    }
}
