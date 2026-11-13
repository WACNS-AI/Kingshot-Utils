using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>Builds the raw client for one leased key.</summary>
public interface IMightPulseClientFactory
{
    /// <param name="forceFresh">Ask MightPulse for a live copy of player data (<c>max_age=60</c>, the API minimum).</param>
    IMightPulseClient ForLease(ApiKeyLease lease, bool forceFresh);
}

public sealed class MightPulseClientFactory(IHttpClientFactory httpFactory, IOptions<MightPulseOptions> options) : IMightPulseClientFactory
{
    /// <summary>Named HttpClient: timeout from the options, Authorization redacted from logs.</summary>
    public const string HttpClientName = "mightpulse";

    public IMightPulseClient ForLease(ApiKeyLease lease, bool forceFresh)
    {
        var client = new MightPulseHttpClient(httpFactory.CreateClient(HttpClientName), options, lease.Secret, forceFresh);
        client.RateLimitObserved += lease.Governor.Observe;
        return client;
    }
}
