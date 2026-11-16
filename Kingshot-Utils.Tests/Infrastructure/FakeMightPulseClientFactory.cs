using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Hands every lease the same <see cref="FakeMightPulseClient"/> and records what was asked for.</summary>
public sealed class FakeMightPulseClientFactory(FakeMightPulseClient client) : IMightPulseClientFactory
{
    public List<(int KeyId, int? MaxAgeSeconds)> Requests { get; } = [];

    /// <summary>The <c>wait</c> asked for with each lease, in the same order as <see cref="Requests"/>.</summary>
    public List<int?> Waits { get; } = [];

    public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds, int? waitSeconds = null)
    {
        lock (Requests)
        {
            Requests.Add((lease.KeyId, maxAgeSeconds));
            Waits.Add(waitSeconds);
        }
        return client;
    }
}
