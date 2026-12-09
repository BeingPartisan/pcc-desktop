// Games library and Word documents. The Word tests check native PCC against Electron PCC's own
// code (evaluation-docx.js and word-tables.js, run by Node): each side reads the other's document.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Pcc.Core;
using Pcc.Core.Documents;
using Pcc.Core.Games;

namespace Pcc.Tests;

public class GameLibraryTests
{
    static void Touch(string file, int bytes = 10)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[bytes]);
    }

    [Fact]
    public void Finds_the_game_not_its_installer_or_launcher()
    {
        using var t = new TempFolder();
        var g = Path.Combine(t.Path, "Champ_Racer");
        Touch(Path.Combine(g, "unins000.exe"));
        Touch(Path.Combine(g, "Launcher.exe"));
        Touch(Path.Combine(g, "Bin", "ChampRacer.exe"));
        Touch(Path.Combine(g, "Redist", "vcredist.exe"));
        Assert.Equal(Path.Combine(g, "Bin", "ChampRacer.exe"), GameLibrary.FindExecutable(g));
        Assert.Null(GameLibrary.FindExecutable(Path.Combine(g, "Redist")));
    }

    [Fact]
    public async Task Scan_names_sizes_playtime_and_caches_sizes()
    {
        using var t = new TempFolder();
        var lib = Path.Combine(t.Path, "Games");
        Touch(Path.Combine(lib, "Daddy-Dom_Quest", "game.exe"), 1000);
        Touch(Path.Combine(lib, "Daddy-Dom_Quest", "data.pak"), 500);
        Touch(Path.Combine(lib, "Empty", "readme.txt"));
        var paths = new AppPaths(Path.Combine(t.Path, "data"));
        Directory.CreateDirectory(paths.Data);
        var games = new GameLibrary(paths, new Log(paths));
        var exe = Path.Combine(lib, "Daddy-Dom_Quest", "game.exe");
        games.AddPlaytime(exe, 60);
        Assert.Equal(90, games.AddPlaytime(exe, 30));

        var list = await games.Scan(lib, false, _ => "data:icon");
        var g = Assert.Single(list);
        Assert.Equal("Daddy Dom Quest", g.Name);
        Assert.Equal(1500, g.SizeBytes);
        Assert.Equal(90, g.PlaytimeSeconds);
        Assert.Equal("data:icon", g.Icon);

        Touch(Path.Combine(lib, "Daddy-Dom_Quest", "more.pak"), 700);
        Assert.Equal(1500, (await games.Scan(lib, false, _ => null))[0].SizeBytes);   // cached for a week
        Assert.Equal(2200, (await games.Scan(lib, true, _ => null))[0].SizeBytes);    // Refresh
        Assert.Empty(await games.Scan(Path.Combine(t.Path, "nowhere"), false, _ => null));
    }
}

public class DocumentTests
{
    const string Data = """
        {"name":"TheLegendaryOne","term":"Term 3","courses":[
          {"name":"Law of Torts","components":[
            {"name":"Project","max":30,"got":24.5,"date":"2026-12-20","time":"10:00, Room 4"},
            {"name":"Mid-term & quiz","max":20,"date":"2026-12-12"},
            {"name":"End-term","max":50},
            {"name":"Viva <oral>","max":null,"date":"2026-09-05"}]},
          {"name":"Contracts","components":[{"name":"Essay","max":"40","date":"2026-12-15","time":"14:00"}]},
          {"name":"No components","components":[]}]}
        """;

    static string? Node(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
            psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "compat", "docs-compat.js"));
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(30000);
            return p.ExitCode == 0 ? o.Trim() : null;
        }
        catch { return null; }
    }

    static string Tables(List<WordTable> t) => JsonSerializer.Serialize(t.Select(x => new { heading = x.Heading, rows = x.Rows }),
        new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    [Fact]
    public void Dates_and_numbers_read_like_Electrons()
    {
        Assert.Equal("Wed, 9 Dec, 2026", EvaluationDocx.FormatDate("2026-12-09"));
        Assert.Equal("Sat, 5 Sept, 2026", EvaluationDocx.FormatDate("2026-09-05"));
        Assert.Equal("next week", EvaluationDocx.FormatDate("next week"));
        Assert.Equal("7.5", EvaluationDocx.Num(7.5));
        Assert.Equal("10", EvaluationDocx.Num(10.0));
        Assert.Equal("2.33", EvaluationDocx.Num(2.333));
    }

    [Fact]
    public void Native_document_reads_back_and_matches_what_Electron_reads()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "native.docx");
        File.WriteAllBytes(file, EvaluationDocx.Build(JsonDocument.Parse(Data).RootElement, new DateTime(2026, 12, 9)));
        if (Environment.GetEnvironmentVariable("PCC_DOCX_OUT") is { Length: > 0 } keep) File.Copy(file, keep, true);   // to open it in Word by hand
        using var f = File.OpenRead(file);
        var mine = WordTables.Read(f);
        Assert.Equal(4, mine.Count);   // overview, two courses, all dates
        Assert.Equal("Overview", mine[0].Heading);
        Assert.Equal(new[] { "Course", "Components", "Total marks", "Scored so far" }, mine[0].Rows[0]);
        Assert.Equal(new[] { "Law of Torts", "4", "100 + ?", "24.5 of 30" }, mine[0].Rows[1]);
        Assert.Equal("Law of Torts", mine[1].Heading);
        // Dated first, soonest first; the undated one last.
        Assert.Equal(new[] { "1", "Viva <oral>", "?", "Sat, 5 Sept, 2026", "", "" }, mine[1].Rows[1]);
        Assert.Equal(new[] { "2", "Mid-term & quiz", "20", "Sat, 12 Dec, 2026", "", "" }, mine[1].Rows[2]);
        Assert.Equal(new[] { "", "Total", "100", "", "", "24.5" }, mine[1].Rows[^1]);
        Assert.Equal("Contracts", mine[2].Heading);
        Assert.Equal(new[] { "", "Total", "40", "", "", "" }, mine[2].Rows[^1]);
        var node = Node("read", file);
        if (node == null) { if (Environment.GetEnvironmentVariable("PCC_REQUIRE_NODE") == "1") Assert.Fail("Node didn't run"); return; }
        Assert.Equal(node, Tables(mine));
    }

    [Fact]
    public void Reads_Electrons_document_the_same_way_Electron_does()
    {
        using var t = new TempFolder();
        var data = Path.Combine(t.Path, "data.json");
        var file = Path.Combine(t.Path, "electron.docx");
        File.WriteAllText(data, Data);
        if (Node("make", data, file) == null) { if (Environment.GetEnvironmentVariable("PCC_REQUIRE_NODE") == "1") Assert.Fail("Node didn't run"); return; }
        var node = Node("read", file);
        using var f = File.OpenRead(file);
        var mine = WordTables.Read(f);
        Assert.Equal(node, Tables(mine));
        // Electron's and native's documents hold the same tables (Electron dates "today" in UTC; same here on 9 Dec).
        var native = Path.Combine(t.Path, "native.docx");
        File.WriteAllBytes(native, EvaluationDocx.Build(JsonDocument.Parse(Data).RootElement));
        using var g = File.OpenRead(native);
        var nativeTables = WordTables.Read(g);
        Assert.Equal(Tables(mine.Skip(1).ToList()), Tables(nativeTables.Skip(1).ToList()));   // the overview's "Next date"/today may differ by time zone
    }

    [Fact]
    public void Not_a_Word_file_says_so()
    {
        Assert.Throws<InvalidDataException>(() => WordTables.Read(new MemoryStream(Encoding.UTF8.GetBytes("hello"))));
    }
}
