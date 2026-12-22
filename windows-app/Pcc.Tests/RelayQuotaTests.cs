using System.Net;
using System.Text;
using Pcc.Core;
using Pcc.Core.Relay;

namespace Pcc.Tests;

sealed class QuotaRelay : HttpMessageHandler
{
    public int Posts;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
    {
        Posts++;
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)429)
        { Content = new StringContent("{\"code\":42908,\"http\":429,\"error\":\"limit reached: daily message quota reached\"}", Encoding.UTF8, "application/json") });
    }
}

public class RelayQuotaTests
{
    [Fact]
    public async Task DailyLimitStopsRetrying()
    {
        using var t = new TempFolder();
        var h = new QuotaRelay();
        using var relay = new NtfyRelay(new Log(new AppPaths(t.Path)), "https://relay.test", h);
        await Assert.ThrowsAsync<HttpRequestException>(() => relay.Publish("x", "a"));
        await Assert.ThrowsAsync<HttpRequestException>(() => relay.Publish("x", "b"));
        Assert.Equal(1, h.Posts);   // no 3/6/12/24 s retries, and the second one doesn't knock at all
    }
}
