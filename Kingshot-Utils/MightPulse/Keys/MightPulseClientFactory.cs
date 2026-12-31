using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>Builds the raw client for one leased key.</summary>
public interface IMightPulseClientFactory
{
    /// <param name="maxAgeSeconds">For player and alliance data: the oldest MightPulse-side copy accepted (sent as <c>max_age</c>, at least 60). Null sends none.</param>
    /// <param name="waitSeconds">For player and alliance data: how long MightPulse may hold the call to finish an update (sent as <c>wait</c>, at most 60). Null sends none.</param>
    IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds, int? waitSeconds = null);
}

public sealed class MightPulseClientFactory(IHttpClientFactory httpFactory, IOptions<MightPulseOptions> options) : IMightPulseClientFactory
{
    /// <summary>Named HttpClient: timeout from the options, Authorization redacted from logs.</summary>
    public const string HttpClientName = "mightpulse";

    public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds, int? waitSeconds = null)
    {
        var client = new MightPulseHttpClient(httpFactory.CreateClient(HttpClientName), options, lease.Secret, maxAgeSeconds, waitSeconds);
        client.RateLimitObserved += s => lease.Governor.Observe(s, lease.ReservationId);
        return client;
    }
}
