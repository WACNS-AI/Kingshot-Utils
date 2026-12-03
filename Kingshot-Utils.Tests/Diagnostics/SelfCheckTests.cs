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
    public async Task A_hung_answer_is_not_alive_after_the_timeout()
    {
        Assert.Equal(1, await SelfCheck.RunAsync(new HangingHandler(), timeout: TimeSpan.FromMilliseconds(50)));
    }
}
