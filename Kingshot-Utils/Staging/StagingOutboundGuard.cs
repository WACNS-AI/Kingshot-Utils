namespace Kingshot_Utils.Staging;

/// <summary>
/// Sits in front of every outgoing HTTP request. On the staging site it refuses any request that would leave the server
/// (see <see cref="StagingMode.AllowsRequestTo"/>) with an <see cref="HttpRequestException"/>, which every caller already
/// treats as "the other side did not answer". On live it passes everything through untouched.
/// </summary>
public sealed class StagingOutboundGuard(StagingMode staging, ILogger<StagingOutboundGuard>? logger = null) : DelegatingHandler
{
    /// <summary>The guard around a handler a caller builds itself (proxied clients), so those cannot slip past it.</summary>
    public static HttpMessageHandler Wrap(HttpMessageHandler inner, StagingMode? staging) =>
        staging is { Enabled: true } ? new StagingOutboundGuard(staging) { InnerHandler = inner } : inner;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (staging.AllowsRequestTo(request.RequestUri))
            return base.SendAsync(request, cancellationToken);
        var host = request.RequestUri is { IsAbsoluteUri: true } u ? u.Host : "(no address)";
        logger?.LogInformation("Staging site: an outward request to {Host} was blocked (Staging:Enabled)", host);
        throw new HttpRequestException($"Staging site: outward requests are switched off (request to {host} blocked).");
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (staging.AllowsRequestTo(request.RequestUri))
            return base.Send(request, cancellationToken);
        var host = request.RequestUri is { IsAbsoluteUri: true } u ? u.Host : "(no address)";
        logger?.LogInformation("Staging site: an outward request to {Host} was blocked (Staging:Enabled)", host);
        throw new HttpRequestException($"Staging site: outward requests are switched off (request to {host} blocked).");
    }
}
