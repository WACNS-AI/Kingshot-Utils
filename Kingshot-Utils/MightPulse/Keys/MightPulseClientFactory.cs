using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>Builds the raw client for one leased key.</summary>
public interface IMightPulseClientFactory
{
    /// <param name="maxAgeSeconds">For player data: the oldest MightPulse-side copy accepted (sent as <c>max_age</c>, at least 60). Null sends none.</param>
    IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds);
}

public sealed class MightPulseClientFactory(IHttpClientFactory httpFactory, IOptions<MightPulseOptions> options) : IMightPulseClientFactory
{
    /// <summary>Named HttpClient: timeout from the options, Authorization redacted from logs.</summary>
    public const string HttpClientName = "mightpulse";

    public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds)
    {
        var client = new MightPulseHttpClient(httpFactory.CreateClient(HttpClientName), options, lease.Secret, maxAgeSeconds);
        client.RateLimitObserved += lease.Governor.Observe;
        return client;
    }
}
