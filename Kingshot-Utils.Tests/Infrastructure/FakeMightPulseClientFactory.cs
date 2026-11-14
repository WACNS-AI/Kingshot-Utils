using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Hands every lease the same <see cref="FakeMightPulseClient"/> and records what was asked for.</summary>
public sealed class FakeMightPulseClientFactory(FakeMightPulseClient client) : IMightPulseClientFactory
{
    public List<(int KeyId, int? MaxAgeSeconds)> Requests { get; } = [];

    public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds)
    {
        lock (Requests)
            Requests.Add((lease.KeyId, maxAgeSeconds));
        return client;
    }
}
