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
    public sealed class Agent { public string Id = "", Project = "", Note = "", Tool = "Claude Code"; public State State; public DateTime Since = DateTime.Now, Seen = DateTime.Now; }

    readonly Log _log;
    readonly int _port;
    internal readonly Dictionary<string, Agent> _agents = new();
    TcpListener? _listener;
    int _version;

    public string[] Tabs => ["agents"];
    public event Action? Changed;
    /// <summary>An agent finished its turn or needs you (project, what happened).</summary>
    public event Action<string, string>? Alert;

    string Url => $"http://127.0.0.1:{_port}/pcc-agents";

    readonly HashSet<string> _logged = [];
    public IslandAgents(Log log, int port) { _log = log; _port = port; }

    internal void Bump() { _version++; Changed?.Invoke(); }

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
                string source = "claude";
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
                            source = head.Split("\r\n")[0].Contains("source=codex") ? "codex" : "claude";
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
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() => Hook(body, source)));
                }
            }
            catch { }
        }
    }

    static int IndexOf(byte[] b, int len, ReadOnlySpan<byte> what) => b.AsSpan(0, len).IndexOf(what);

    /// <summary>One hook call from Claude Code or Codex.</summary>
    public void Hook(string json, string source = "claude")
    {
        try
        {
            using var d = JsonDocument.Parse(json.TrimStart('﻿'));
            var r = d.RootElement;
            string Str(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            string ev = Str("hook_event_name"), id = Str("session_id"), cwd = Str("cwd");
            if (_logged.Add(source + ev)) _log.Info("agents", $"first {ev} from {source}");
            if (id == "") return;
            string who = source == "codex" ? "Codex" : "Claude";
            if (ev == "SessionEnd") { _agents.Remove(id); Bump(); return; }
            if (!_agents.TryGetValue(id, out var a)) _agents[id] = a = new Agent { Id = id };
            a.Tool = source == "codex" ? "Codex" : "Claude Code";
            if (cwd != "") a.Project = Path.GetFileName(cwd.TrimEnd('\\', '/'));
            // Codex's desktop app gives chats without a project a scratch folder (Documents\Codex\<date>\<word>).
            if (source == "codex" && cwd.Replace('/', '\\').Contains(@"\Documents\Codex\", StringComparison.OrdinalIgnoreCase)) a.Project = "Codex chat";
            if (a.Project == "") a.Project = a.Tool;
            a.Seen = DateTime.Now;
            var was = a.State;
            switch (ev)
            {
                case "UserPromptSubmit": a.State = State.Working; a.Note = ""; break;
                case "Stop": a.State = State.Done; a.Note = ""; Alert?.Invoke(a.Project, who + " finished"); break;
                case "Notification":   // Claude Code: it's waiting on you
                    a.State = State.NeedsYou;
                    a.Note = Str("message");
                    Alert?.Invoke(a.Project, a.Note != "" ? a.Note : who + " needs you");
                    break;
                case "PermissionRequest":   // Codex: about to ask before running something
                    a.State = State.NeedsYou;
                    a.Note = r.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object && ti.TryGetProperty("description", out var de) && de.ValueKind == JsonValueKind.String
                        ? de.GetString() ?? "" : "";
                    a.Note = a.Note != "" ? "Asks: " + a.Note : "Waiting for your OK";
                    Alert?.Invoke(a.Project, who + " needs your OK");
                    break;
                case "SessionStart": a.State = State.Done; break;
            }
            if (a.State != was || ev == "SessionStart") a.Since = DateTime.Now;
            // Sessions that went quiet hours ago (closed without saying so) leave the list.
            foreach (var old in _agents.Values.Where(x => x.State != State.Working && DateTime.Now - x.Seen > TimeSpan.FromHours(3)).ToList()) _agents.Remove(old.Id);
            Bump();
        }
        catch (Exception ex) { _log.Warn("agents", "odd hook call: " + ex.Message); }
    }

    /// <summary>PCC.exe --agent-hook codex PORT: Codex runs this for each hook; it passes the hook on to the island, quietly.</summary>
    /// <summary>The relay's last few results, for working out why the island isn't hearing an agent.</summary>
    static void Trace(string what)
    {
        try
        {
            var f = Path.Combine(Path.GetTempPath(), "pcc-agent-hook.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 20_000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss} {what}{Environment.NewLine}");
        }
        catch { }
    }

    public static int Relay(string source, string port)
    {
        try
        {
            using var stdin = Console.OpenStandardInput();
            using var ms = new MemoryStream();
            stdin.CopyTo(ms);
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var content = new System.Net.Http.ByteArrayContent(ms.ToArray());
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            var res = http.PostAsync($"http://127.0.0.1:{int.Parse(port)}/pcc-agents?source={Uri.EscapeDataString(source)}", content);
            Trace(res.Wait(2500) ? $"sent {ms.Length} bytes: {(int)res.Result.StatusCode}" : $"no answer from port {port} ({ms.Length} bytes)");
        }
        catch (Exception ex) { Trace("failed: " + (ex.InnerException ?? ex).Message); }
        return 0;   // never in Codex's way, even when PCC is closed
    }

    // ===== Claude Code's and Codex's settings =====

    static readonly string[] ClaudeEvents = ["SessionStart", "UserPromptSubmit", "Stop", "Notification", "SessionEnd"];
    static readonly string[] CodexEvents = ["SessionStart", "UserPromptSubmit", "Stop", "PermissionRequest", "SessionEnd"];

    static string ClaudeFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
    static string CodexHome => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } h ? h : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    static string CodexFile => Path.Combine(CodexHome, "hooks.json");
    internal static bool CodexInstalled => Directory.Exists(CodexHome);

    static bool Has(string file, string mark) { try { return File.Exists(file) && File.ReadAllText(file).Contains(mark); } catch { return false; } }

    /// <summary>Whether PCC's hooks are in Claude Code's settings.</summary>
    public bool Connected => Has(ClaudeFile, "/pcc-agents");
    public bool CodexConnected => Has(CodexFile, "--agent-hook");

    internal void Connect(bool on) => Edit(ClaudeFile, ClaudeEvents, "/pcc-agents", on,
        () => new JsonObject { ["type"] = "http", ["url"] = Url, ["timeout"] = 5 }, "Claude Code");

    internal void ConnectCodex(bool on)
    {
        string exe = Environment.ProcessPath ?? "PCC.exe";
        // Codex runs hooks through PowerShell on Windows, where a quoted path on its own doesn't run;
        // "cmd /c" works the same from PowerShell and from cmd.
        string cmd = $"cmd /c \"{exe}\" --agent-hook codex {_port}";
        Edit(CodexFile, CodexEvents, "--agent-hook", on,
            () => new JsonObject { ["type"] = "command", ["command"] = cmd, ["commandWindows"] = cmd, ["timeout"] = 3 }, "Codex");
        if (on) Alert?.Invoke("Codex", "Last step: quit Codex fully (tray too), reopen it, then trust PCC in Settings › Hooks");
    }

    /// <summary>Takes PCC's hooks out of a settings file (found by mark) and, when on, puts fresh ones in. Keeps a backup first.</summary>
    void Edit(string file, string[] events, string mark, bool on, Func<JsonObject> handler, string name)
    {
        try
        {
            JsonObject root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new() : new();
            if (File.Exists(file)) File.Copy(file, file + ".pcc-backup", true);
            var hooks = root["hooks"] as JsonObject;
            if (hooks == null) { if (!on) return; root["hooks"] = hooks = new JsonObject(); }
            foreach (var ev in events)
            {
                if (hooks[ev] is JsonArray list)
                {
                    for (int i = list.Count - 1; i >= 0; i--)
                        if (list[i]?.ToJsonString().Contains(mark) == true) list.RemoveAt(i);
                    if (list.Count == 0) hooks.Remove(ev);
                }
                if (on)
                {
                    if (hooks[ev] is not JsonArray l2) hooks[ev] = l2 = new JsonArray();
                    l2.Add(new JsonObject { ["hooks"] = new JsonArray(handler()) });
                }
            }
            if (hooks.Count == 0) root.Remove("hooks");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            _log.Info("agents", on ? $"connected {name} (backup: {Path.GetFileName(file)}.pcc-backup)" : $"disconnected {name}");
        }
        catch (Exception ex) { _log.Warn("agents", $"couldn't change {name}'s settings: " + ex.Message); }
        Bump();
    }

    // ===== The page =====

    public string Key(string tab) => $"agents{_version}|{DateTime.Now:HHmm}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        bool claude = Connected, codex = CodexConnected;
        if (_agents.Count == 0)
        {
            w.Empty("Terminal", "No agents running", claude || codex
                ? "Start " + (claude && codex ? "Claude Code or Codex" : claude ? "Claude Code" : "Codex") + " and its sessions show up here."
                : "Connect Claude Code or Codex to see their sessions here and get a heads-up when one finishes.");
        }
        else
        {
            foreach (var a in _agents.Values.OrderBy(a => a.State == State.NeedsYou ? 0 : a.State == State.Working ? 1 : 2).ThenByDescending(a => a.Since))
                body.Add(Row(w, a));
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        var b = new Button { Content = claude ? "Disconnect Claude Code" : "Connect Claude Code", Style = (Style)w.FindResource("Chip"), Margin = new Thickness(0, 0, 3, 0),
            ToolTip = claude ? "Takes PCC's hooks out of Claude Code's settings" : "Adds hooks to Claude Code's settings.json (a backup is kept). Needs Claude Code 2.1.63 or newer." };
        b.Click += (_, e) => { e.Handled = true; Connect(!claude); };
        row.Children.Add(b);
        if (CodexInstalled || codex)
        {
            var c = new Button { Content = codex ? "Disconnect Codex" : "Connect Codex", Style = (Style)w.FindResource("Chip"), Margin = new Thickness(3, 0, 0, 0),
                ToolTip = codex ? "Takes PCC's hooks out of Codex's hooks.json" : "Adds hooks to Codex's hooks.json (a backup is kept). Then restart Codex and trust PCC's once in Settings › Hooks (or /hooks in the Codex CLI)." };
            c.Click += (_, e) => { e.Handled = true; ConnectCodex(!codex); };
            row.Children.Add(c);
        }
        body.Add(row);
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
        string what = a.Tool + " · " + a.State switch { State.Working => "Working…", State.NeedsYou => a.Note != "" ? a.Note : "Needs you", _ => "Done, your turn" };
        s.Children.Add(new TextBlock { Text = what, FontSize = 11.5, Foreground = (Brush)w.FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(s, 1); g.Children.Add(s);
        var d = DateTime.Now - a.Since;
        var t = new TextBlock { Text = d.TotalMinutes < 1 ? "now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m" : $"{(int)d.TotalHours}h", FontSize = 11, Foreground = (Brush)w.FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(t, 2); g.Children.Add(t);
        card.Child = g;
        return card;
    }
}
