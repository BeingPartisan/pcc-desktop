using System.Text.Json;
using Pcc.Core;

namespace Pcc.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcc-tests-" + Guid.NewGuid().ToString("N"));
    public TempFolder() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class BridgeTests
{
    static JsonElement[] Args(params object?[] a) => JsonSerializer.Deserialize<JsonElement[]>(JsonSerializer.Serialize(a))!;

    [Fact]
    public async Task Built_calls_answer_with_their_handler()
    {
        using var t = new TempFolder();
        var b = new Bridge(new Log(new AppPaths(t.Path)));
        b.Handle("double", a => (object?)(Bridge.Num(a, 0) * 2));
        Assert.Equal(42.0, await b.Call("double", Args(21)));
    }

    [Fact]
    public async Task Unbuilt_calls_answer_their_default_and_are_logged_once()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var b = new Bridge(log);
        b.Default("campusStatus", new { connected = false });
        var r1 = await b.Call("campusStatus", Args());
        await b.Call("campusStatus", Args());
        Assert.Equal("{\"connected\":false}", JsonSerializer.Serialize(r1));
        Assert.Single(log.History(), e => e.Message.Contains("not built yet: campusStatus"));
        Assert.Contains("campusStatus", b.NotBuilt);
    }

    [Fact]
    public async Task A_failing_handler_falls_back_to_the_default()
    {
        using var t = new TempFolder();
        var log = new Log(new AppPaths(t.Path));
        var b = new Bridge(log);
        b.Default("scanGames", Array.Empty<object>());
        b.Handle("scanGames", _ => throw new InvalidOperationException("disk gone"));
        var r = await b.Call("scanGames", Args());
        Assert.Equal("[]", JsonSerializer.Serialize(r));
        Assert.Contains(log.History(), e => e.Level == "error" && e.Message.Contains("disk gone"));
    }

    [Fact]
    public void Emit_reaches_listeners()
    {
        using var t = new TempFolder();
        var b = new Bridge(new Log(new AppPaths(t.Path)));
        string? got = null;
        b.Emitted += (name, _) => got = name;
        b.Emit("onSyncReceived", new { });
        Assert.Equal("onSyncReceived", got);
    }

    [Fact]
    public void Argument_helpers_tolerate_missing_and_wrong_types()
    {
        var a = Args("x", 3, true);
        Assert.Equal("x", Bridge.Str(a, 0));
        Assert.Equal("", Bridge.Str(a, 1));
        Assert.Equal(3, Bridge.Num(a, 1));
        Assert.True(Bridge.Bool(a, 2));
        Assert.False(Bridge.Bool(a, 9));
        Assert.Null(Bridge.Obj(a, 0));
    }
}

public class SettingsTests
{
    [Fact]
    public void Values_survive_a_restart()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "s.json");
        new SettingsStore(file).Set("hotkey", "CommandOrControl+Alt+Space");
        var again = new SettingsStore(file);
        Assert.Equal("CommandOrControl+Alt+Space", again.Get("hotkey", ""));
        Assert.Equal(5, again.Get("missing", 5));
    }

    [Fact]
    public void A_damaged_file_starts_fresh_instead_of_crashing()
    {
        using var t = new TempFolder();
        var file = Path.Combine(t.Path, "s.json");
        File.WriteAllText(file, "{ not json");
        var s = new SettingsStore(file);
        Assert.False(s.Get("islandNotch", false));
        s.Set("islandNotch", true);
        Assert.True(new SettingsStore(file).Get("islandNotch", false));
    }
}

public class LogTests
{
    [Fact]
    public void Keeps_the_last_500_lines_and_writes_a_file()
    {
        using var t = new TempFolder();
        var paths = new AppPaths(t.Path);
        var log = new Log(paths);
        for (int i = 0; i < 600; i++) log.Info("test", "line " + i);
        var h = log.History();
        Assert.Equal(500, h.Count);
        Assert.Equal("line 599", h[^1].Message);
        Assert.True(File.Exists(Path.Combine(paths.Logs, "pcc.log")));
    }

    [Fact]
    public void Test_copies_get_their_own_instance_key()
    {
        using var a = new TempFolder();
        using var b = new TempFolder();
        Assert.NotEqual(new AppPaths(a.Path).InstanceKey, new AppPaths(b.Path).InstanceKey);
    }
}
