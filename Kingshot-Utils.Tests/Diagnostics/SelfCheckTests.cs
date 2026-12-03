using System.Net;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Diagnostics;

public class SelfCheckTests
{
    /// <summary>Never answers and ignores cancellation, like a connection that hangs.</summary>
    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            new TaskCompletionSource<HttpResponseMessage>().Task;
    }

    [Fact]
    public async Task A_healthy_answer_is_alive()
    {
        var handler = new FakeHttpHandler().Enqueue(HttpStatusCode.OK);

        var code = await SelfCheck.RunAsync(handler);

        Assert.Equal(0, code);
        Assert.Equal("http://127.0.0.1:8080/healthz", handler.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task A_database_down_answer_is_still_alive()
    {
        var handler = new FakeHttpHandler().Enqueue(HttpStatusCode.ServiceUnavailable, "{\"db\":\"down\"}");

        Assert.Equal(0, await SelfCheck.RunAsync(handler));
    }

    [Fact]
    public async Task No_answer_is_not_alive()
    {
        var handler = new FakeHttpHandler().EnqueueThrow(new HttpRequestException());

        Assert.Equal(1, await SelfCheck.RunAsync(handler));
    }

    [Fact]
    public void Default_timeout_outlasts_the_database_limit_and_fits_the_health_check()
    {
        // Above the 6 s bound the suite allows a hung database to answer in (healthz gives the query 3 s, then cancels it),
        // and below the Dockerfile's HEALTHCHECK --timeout=10s, so a slow answer is not mistaken for a hang.
        Assert.True(SelfCheck.DefaultTimeout > TimeSpan.FromSeconds(6));
        Assert.True(SelfCheck.DefaultTimeout < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_hung_answer_is_not_alive_after_the_timeout()
    {
        Assert.Equal(1, await SelfCheck.RunAsync(new HangingHandler(), timeout: TimeSpan.FromMilliseconds(50)));
    }
}
