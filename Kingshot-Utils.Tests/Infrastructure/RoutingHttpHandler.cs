using System.Net;
using System.Text;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Answers by URL (exact match); anything unrouted, robots.txt included, is a 404. Records every request.</summary>
public sealed class RoutingHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.Ordinal);
    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>Request bodies in send order ("" for none), read before the caller disposes the request.</summary>
    public List<string> Bodies { get; } = [];

    public RoutingHttpHandler On(string url, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        _routes[url] = answer;
        return this;
    }

    public RoutingHttpHandler On(string url, HttpStatusCode status, string body = "", string mediaType = "text/html") =>
        On(url, _ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });

    public RoutingHttpHandler Throws(string url, Exception ex) => On(url, _ => throw ex);

    public int CountFor(string url) => Requests.Count(r => r.RequestUri!.AbsoluteUri == url);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add(request);
            Bodies.Add(body);
        }
        var url = request.RequestUri!.AbsoluteUri;
        return _routes.TryGetValue(url, out var answer) ? answer(request) : new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    public static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
