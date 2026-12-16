using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Core;
using Pcc.Core.Relay;

namespace Pcc.Tests;

/// <summary>Send to phone (the Shelf): what the PC puts on the files channel, which FileInbox.java reads.</summary>
public class SendToPhoneTests
{
    sealed class FileRelay : IRelay
    {
        public readonly List<(string topic, string message, byte[]? file)> Sent = new();
        public Task<JsonElement> Publish(string topic, object payload)
        {
            Sent.Add((topic, (string)payload, null));
            return Task.FromResult(JsonDocument.Parse("{}").RootElement.Clone());
        }
        public Task PublishFile(string topic, byte[] file, string fileName, string message) { Sent.Add((topic, message, file)); return Task.CompletedTask; }
        public Task<List<RelayEvent>> Poll(string topic, string since) => Task.FromResult(new List<RelayEvent>());
        public void Refresh() { }
    }

    const string Code = "SYNC-ANDY-CHMP-2345-ABCD-EFGH-JKLM";

    [Fact]
    public async Task A_small_file_travels_sealed_with_its_note_and_a_big_one_only_with_a_wifi_address()
    {
        using var t = new TempFolder();
        var relay = new FileRelay();
        var sync = new SyncService(relay, new Log(new AppPaths(t.Path)), (_, _) => { }, Path.Combine(t.Path, "s.json"), s => s, s => s, () => false);
        await sync.Join(Code);
        relay.Sent.Clear();
        var key = SyncCrypto.Key(Code);

        var small = Path.Combine(t.Path, "Champ's notes.pdf");
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(5000);
        File.WriteAllBytes(small, bytes);
        await sync.SendFile(small, null);
        var (topic, message, file) = relay.Sent.Single();
        Assert.Equal(SyncCrypto.FilesTopic(Code), topic);
        Assert.Matches("^pccfile[0-9a-f]{24}$", topic);
        var note = JsonNode.Parse(SyncCrypto.Open(key, message))!;
        Assert.Equal("file", (string)note["kind"]!);
        Assert.Equal("Champ's notes.pdf", (string)note["name"]!);
        Assert.True((bool)note["att"]!);
        Assert.Equal(bytes, SyncCrypto.OpenBytes(key, file!));
        Assert.NotEqual(bytes[..64], file![12..76]);   // not sent in the clear

        relay.Sent.Clear();
        var big = Path.Combine(t.Path, "video.mp4");
        using (var f = File.Create(big)) f.SetLength(SyncService.RelayFileLimit + 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SendFile(big, null));
        Assert.Empty(relay.Sent);
        await sync.SendFile(big, "http://192.168.1.5:47830/tok/send/abc");
        var (_, m2, f2) = relay.Sent.Single();
        Assert.Null(f2);
        var n2 = JsonNode.Parse(SyncCrypto.Open(key, m2))!;
        Assert.False((bool)n2["att"]!);
        Assert.Equal("http://192.168.1.5:47830/tok/send/abc", (string)n2["lan"]!);
    }

    [Fact]
    public async Task Nothing_goes_out_before_a_phone_is_linked()
    {
        using var t = new TempFolder();
        var relay = new FileRelay();
        var sync = new SyncService(relay, new Log(new AppPaths(t.Path)), (_, _) => { }, Path.Combine(t.Path, "s.json"), s => s, s => s, () => false);
        var f = Path.Combine(t.Path, "a.png"); File.WriteAllBytes(f, [1, 2, 3]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SendFile(f, null));
        Assert.Empty(relay.Sent);
    }
}
