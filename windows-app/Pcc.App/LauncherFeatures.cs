// Quick launcher, games library, uni documents (Word), quotes and system info: the same answers
// as Electron PCC's main.js.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Pcc.Core;
using Pcc.Core.Documents;
using Pcc.Core.Games;

namespace Pcc.App;

public sealed class LauncherFeatures
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    public GameLibrary Games { get; }

    public LauncherFeatures(AppPaths paths, SettingsStore config, Log log, Bridge bridge, Func<Window?> owner)
    {
        Games = new GameLibrary(paths, log);
        string Documents() => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        // --- Quick launcher ---
        bridge.Handle("pickAppFile", _ =>
        {
            var dlg = new OpenFileDialog { Title = "Choose an application", Filter = "Executables|*.exe|All Files|*.*" };
            return dlg.ShowDialog(owner()) == true ? dlg.FileName : null;
        });
        bridge.Handle("launchItem", a =>
        {
            var o = Bridge.Obj(a, 0);
            string type = o is { } e && e.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            string target = o is { } e2 && e2.TryGetProperty("target", out var g) ? g.GetString() ?? "" : "";
            try
            {
                if (type == "url")
                {
                    if (!Uri.TryCreate(target, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) throw new InvalidOperationException("Only http(s) links can be opened");
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                }
                else Start(target, out _);
                log.Info("launcher", $"launched {type}: {target}");
                return new { ok = true };
            }
            catch (Exception ex) { log.Error("launcher", $"failed to launch {type}: {target}: {ex.Message}"); return (object)new { ok = false, error = ex.Message }; }
        });

        // --- Games ---
        bridge.Handle("getGamesConfig", _ => config.Snapshot());
        bridge.Handle("pickGamesFolder", _ =>
        {
            var dlg = new OpenFolderDialog { Title = "Choose your Games folder" };
            if (dlg.ShowDialog(owner()) != true) return null;
            config.Set("gamesDir", dlg.FolderName);
            log.Info("games", "games folder set to " + dlg.FolderName);
            return dlg.FolderName;
        });
        bridge.Handle("scanGames", async a =>
        {
            var dir = config.Get<string?>("gamesDir", null);
            var games = await Games.Scan(dir, Bridge.Bool(a, 0), IconDataUrl);
            return games.Select(g => new { name = g.Name, exePath = g.ExePath, sizeBytes = g.SizeBytes, playtimeSeconds = g.PlaytimeSeconds, icon = g.Icon }).ToArray();
        });
        bridge.Handle("launchGame", a =>
        {
            var exe = Bridge.Str(a, 0);
            try
            {
                log.Info("games", "launching game: " + exe);
                var started = DateTime.UtcNow;
                var p = Start(exe, out bool watched);
                if (watched && p != null)
                    _ = Task.Run(async () =>
                    {
                        try { await p.WaitForExitAsync(); } catch { }
                        double secs = Math.Round((DateTime.UtcNow - started).TotalSeconds);
                        double total = Games.AddPlaytime(exe, secs);
                        log.Info("games", $"game session ended: {Path.GetFileName(exe)} ({secs} s, {total} s in all)");
                        bridge.Emit("onGameSessionEnded", new { exePath = exe, durationSeconds = secs, totalSeconds = total });
                    });
                return new { ok = true };
            }
            catch (Exception ex) { log.Error("games", $"failed to launch game: {exe}: {ex.Message}"); return (object)new { ok = false, error = ex.Message }; }
        });

        // --- Uni documents ---
        bridge.Handle("exportEvaluationDocx", async a =>
        {
            var dlg = new SaveFileDialog
            {
                Title = "Export evaluation pattern", InitialDirectory = Documents(),
                FileName = $"Evaluation pattern {DateTime.Now:yyyy-MM-dd}.docx", Filter = "Word document|*.docx",
            };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            try
            {
                await File.WriteAllBytesAsync(dlg.FileName, EvaluationDocx.Build(Bridge.Obj(a, 0) ?? default));
                log.Info("documents", "evaluation pattern exported to " + dlg.FileName);
                return (object)new { ok = true, filePath = dlg.FileName };
            }
            catch (Exception ex) { log.Error("documents", "evaluation export failed: " + ex.Message); return new { ok = false, error = ex.Message }; }
        });
        bridge.Handle("importWordTables", _ =>
        {
            var dlg = new OpenFileDialog { Title = "Import from a Word document", InitialDirectory = Documents(), Filter = "Word document|*.docx" };
            if (dlg.ShowDialog(owner()) != true) return new { ok = false, canceled = true };
            try
            {
                using var f = File.OpenRead(dlg.FileName);
                var tables = WordTables.Read(f).Select(t => new { heading = t.Heading, rows = t.Rows }).ToArray();
                return (object)new { ok = true, name = Path.GetFileName(dlg.FileName), tables };
            }
            catch (Exception ex) { log.Warn("documents", "Word import failed: " + ex.Message); return new { ok = false, error = ex.Message }; }
        });
        bridge.Handle("openExportedFile", a =>
        {
            // Only files PCC just wrote: a .docx.
            var file = Bridge.Str(a, 0);
            if (!file.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return false;
            try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); return true; } catch { return false; }
        });

        // --- Quotes: a free public source; nothing about the user is sent ---
        bridge.Handle("fetchQuotes", async _ =>
        {
            try
            {
                using var res = await Http.GetAsync("https://dummyjson.com/quotes/random/10");
                if (!res.IsSuccessStatusCode) return new { ok = false, error = $"Quote service answered {(int)res.StatusCode}" };
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var quotes = d.RootElement.ValueKind != JsonValueKind.Array ? [] : d.RootElement.EnumerateArray()
                    .Select(q => new
                    {
                        text = System.Text.RegularExpressions.Regex.Replace(q.TryGetProperty("quote", out var t) ? t.ToString() : "", @"\s+", " ").Trim(),
                        author = (q.TryGetProperty("author", out var au) ? au.ToString() : "").Trim(),
                    })
                    .Where(q => q.text != "").ToArray();
                return (object)new { ok = true, quotes };
            }
            catch (Exception ex) { return new { ok = false, error = ex.Message }; }
        });

        bridge.Handle("getSystemInfo", async _ => await Platform.SystemInfo.Get());
    }

    /// <summary>
    /// Starts a program directly (like Electron's spawn), so PCC can tell when it closes. Some can't be
    /// started that way (they need admin rights); Windows then opens them like a double-click.
    /// </summary>
    static Process? Start(string exe, out bool watched)
    {
        try
        {
            watched = true;
            return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
        }
        catch (Exception first)
        {
            watched = false;
            try { return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" }); }
            catch (Exception second) { throw new InvalidOperationException($"{first.Message} / {second.Message}"); }
        }
    }

    /// <summary>The program's icon as a PNG data URL (32 px, like Electron's "large").</summary>
    static string? IconDataUrl(string exe)
    {
        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
        if (icon == null) return null;
        using var bmp = icon.ToBitmap();
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }
}
