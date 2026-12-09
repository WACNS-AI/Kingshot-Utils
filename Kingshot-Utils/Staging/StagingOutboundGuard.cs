namespace Kingshot_Utils.Staging;

/// <summary>
/// Sits in front of every outgoing HTTP request. On the staging site it refuses any request that would leave the server
/// (see <see cref="StagingMode.AllowsRequestTo"/>) with an <see cref="HttpRequestException"/>, which every caller already
/// treats as "the other side did not answer". On live it passes everything through untouched.
/// On staging the handlers behind it also stop following redirects (<see cref="StopRedirects"/>): a redirect is followed
/// inside the innermost handler, out of this guard's sight, so an allowed host could otherwise send the request on to
/// any other. The caller gets the 3xx answer instead.
/// </summary>
public sealed class StagingOutboundGuard(StagingMode staging, ILogger<StagingOutboundGuard>? logger = null) : DelegatingHandler
{
    /// <summary>The guard around a handler a caller builds itself (proxied clients, sign-in backchannels), so those cannot slip past it.</summary>
    public static HttpMessageHandler Wrap(HttpMessageHandler inner, StagingMode? staging)
    {
        if (staging is not { Enabled: true })
            return inner;
        StopRedirects(inner);
        return new StagingOutboundGuard(staging) { InnerHandler = inner };
    }

    /// <summary>Turns automatic redirects off on a handler that has not sent anything yet (the innermost one of a chain).</summary>
    public static void StopRedirects(HttpMessageHandler handler)
    {
        while (handler is DelegatingHandler { InnerHandler: { } next })
            handler = next;
        switch (handler)
        {
            case SocketsHttpHandler sockets:
                sockets.AllowAutoRedirect = false;
                break;
            case HttpClientHandler client:
                client.AllowAutoRedirect = false;
                break;
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Check(request);
        return base.SendAsync(request, cancellationToken);
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Check(request);
        return base.Send(request, cancellationToken);
    }

    private void Check(HttpRequestMessage request)
    {
        if (staging.AllowsRequestTo(request.RequestUri))
            return;
        var host = request.RequestUri is { IsAbsoluteUri: true } u ? u.Host : "(no address)";
        logger?.LogInformation("Staging site: an outward request to {Host} was blocked (Staging:Enabled)", host);
        throw new HttpRequestException($"Staging site: outward requests are switched off (request to {host} blocked).");
    }
}
