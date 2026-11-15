namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Fails every request as a network error, so a background job that runs during a test never leaves the machine.</summary>
public sealed class OfflineHttpHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new HttpRequestException("Tests are offline: " + request.RequestUri);
}
