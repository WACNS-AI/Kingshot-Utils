using System.Net;
using System.Text;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Records requests and returns queued responses (or throws a queued exception). No network.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _queue = new();
    public List<HttpRequestMessage> Requests { get; } = new();

    public FakeHttpHandler Enqueue(HttpResponseMessage response)
    {
        _queue.Enqueue(_ => response);
        return this;
    }

    public FakeHttpHandler Enqueue(HttpStatusCode status, string body = "{}", Action<HttpResponseMessage>? configure = null)
    {
        var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        configure?.Invoke(r);
        return Enqueue(r);
    }

    public FakeHttpHandler EnqueueThrow(Exception ex)
    {
        _queue.Enqueue(_ => throw ex);
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        if (_queue.Count == 0)
            throw new InvalidOperationException("No queued response for " + request.RequestUri);
        return Task.FromResult(_queue.Dequeue()(request));
    }
}
