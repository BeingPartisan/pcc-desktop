// Quick launcher, games library, uni documents (Word), quotes and system info: the same answers
// as Electron PCC's main.js.
using System;
using System.Collections.Generic;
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

        // --- Quotes: free public sources, picked by the kinds chosen in Settings (fetchQuotes({ kinds, anime })).
        //     motivation: dummyjson; wisdom: ZenQuotes; anime: Animechan (any anime, or the ones named, e.g. "Naruto").
        //     Nothing about the user is sent, only the anime names typed in Settings.
        bridge.Handle("fetchQuotes", async a =>
        {
            var o = Bridge.Obj(a, 0);
            var kinds = new HashSet<string>(o is JsonElement ko && ko.TryGetProperty("kinds", out var kk) && kk.ValueKind == JsonValueKind.Array
                ? kk.EnumerateArray().Select(x => x.GetString() ?? "") : ["motivation"]);
            string animeNames = o is JsonElement ao && ao.TryGetProperty("anime", out var an) ? an.GetString() ?? "" : "";
            var list = new List<object>();
            string clean(string t) => System.Text.RegularExpressions.Regex.Replace(t ?? "", @"\s+", " ").Trim();
            async Task Try(Func<Task> f) { try { await f(); } catch { } }   // one source being down never stops the others
            if (kinds.Contains("motivation")) await Try(async () =>
            {
                using var res = await Http.GetAsync("https://dummyjson.com/quotes/random/10");
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                foreach (var q in d.RootElement.EnumerateArray())
                    list.Add(new { text = clean(q.GetProperty("quote").GetString()!), author = clean(q.TryGetProperty("author", out var au) ? au.GetString()! : ""), kind = "motivation" });
            });
            if (kinds.Contains("wisdom")) await Try(async () =>
            {
                using var res = await Http.GetAsync("https://zenquotes.io/api/quotes");
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                foreach (var q in d.RootElement.EnumerateArray().Take(20))
                    list.Add(new { text = clean(q.GetProperty("q").GetString()!), author = clean(q.GetProperty("a").GetString()!), kind = "wisdom" });
            });
            // Topics (Quotable, one random quote per call): a few per topic, at most 14 calls per refill.
            var topics = new (string kind, string tags)[] { ("tech", "Technology"), ("tech", "Science"), ("faith", "Faith"), ("faith", "Spirituality"), ("faith", "Religion"),
                ("life", "Life"), ("love", "Love"), ("success", "Success"), ("friendship", "Friendship"), ("sports", "Sports"), ("science", "Science"),
                ("philosophy", "Philosophy"), ("history", "History"), ("happiness", "Happiness"), ("humour", "Humorous") };
            var wanted = topics.Where(t => kinds.Contains(t.kind)).ToList();
            int per = wanted.Count == 0 ? 0 : Math.Max(1, 14 / wanted.Count);
            foreach (var (kind, tags) in wanted) for (int i = 0; i < Math.Min(per, 3); i++) await Try(async () =>
            {
                using var res = await Http.GetAsync("https://api.quotable.kurokeita.dev/api/quotes/random?tags=" + Uri.EscapeDataString(tags));
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var q = d.RootElement.GetProperty("quote");
                list.Add(new { text = clean(q.GetProperty("content").GetString()!), author = clean(q.GetProperty("author").GetProperty("name").GetString()!), kind });
            });
            // Bhagavad Gita: a random verse (vedicscriptures.github.io), in the shortest of its English translations.
            if (kinds.Contains("gita"))
            {
                int[] verses = [47, 72, 43, 42, 29, 47, 30, 28, 34, 42, 55, 20, 35, 27, 20, 24, 28, 78];
                for (int i = 0; i < 6; i++) await Try(async () =>
                {
                    int ch = Random.Shared.Next(1, 19), v = Random.Shared.Next(1, verses[ch - 1] + 1);
                    using var res = await Http.GetAsync($"https://vedicscriptures.github.io/slok/{ch}/{v}/");
                    using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                    string best = "";
                    foreach (var key in new[] { "siva", "purohit", "gambir", "adi", "san", "prabhu" })
                        if (d.RootElement.TryGetProperty(key, out var t) && t.TryGetProperty("et", out var et))
                        {
                            var txt = System.Text.RegularExpressions.Regex.Replace(clean(et.GetString()!), @"^\d+\.\d+\.?\s*", "");
                            if (txt.Length > 0 && (best == "" || txt.Length < best.Length)) best = txt;
                        }
                    if (best != "") list.Add(new { text = best, author = $"Bhagavad Gita {ch}.{v}", kind = "gita" });
                });
            }
            // Bible verses (World English Bible, public domain).
            if (kinds.Contains("bible")) for (int i = 0; i < 3; i++) await Try(async () =>
            {
                using var res = await Http.GetAsync("https://bible-api.com/?random=verse");
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                list.Add(new { text = clean(d.RootElement.GetProperty("text").GetString()!), author = clean(d.RootElement.GetProperty("reference").GetString()!), kind = "bible" });
            });
            // Animechan allows only a few calls an hour without a key: a handful per refill, spread over the names.
            var names = kinds.Contains("animeOwn") ? animeNames.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Take(4).ToList() : [];
            var calls = new List<string>();
            foreach (var nm in names) { calls.Add(nm); calls.Add(nm); }
            if (kinds.Contains("anime")) { calls.Add(""); calls.Add(""); }
            foreach (var nm in calls.Take(5)) await Try(async () =>
            {
                using var res = await Http.GetAsync("https://api.animechan.io/v1/quotes/random" + (nm == "" ? "" : "?anime=" + Uri.EscapeDataString(nm)));
                if (!res.IsSuccessStatusCode) return;
                using var d = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var q = d.RootElement.GetProperty("data");
                string who = clean(q.GetProperty("character").GetProperty("name").GetString()!), show = clean(q.GetProperty("anime").GetProperty("name").GetString()!);
                list.Add(new { text = clean(q.GetProperty("content").GetString()!), author = who + (show != "" ? ", " + show : ""), kind = nm == "" ? "anime" : "animeOwn" });
            });
            return list.Count > 0 ? new { ok = true, quotes = list } : (object)new { ok = false, error = "No quote source answered" };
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
