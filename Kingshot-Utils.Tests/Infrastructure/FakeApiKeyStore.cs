using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>In-memory <see cref="IApiKeyStore"/> for unit tests of the key pool.</summary>
public sealed class FakeApiKeyStore : IApiKeyStore
{
    private readonly List<(ApiKeyRecord Record, string Secret)> _keys = [];
    private readonly object _gate = new();

    public List<int> MarkedInvalid { get; } = [];
    public List<int> Touched { get; } = [];
    public event Action? Changed;

    public FakeApiKeyStore Add(int id, string secret = "secret", string accountGroup = "default")
    {
        lock (_gate)
            _keys.Add((new ApiKeyRecord(id, $"key{id}", "1234", true, false, DateTime.UtcNow, null, AccountGroup: accountGroup), secret + id));
        return this;
    }

    public void Raise() => Changed?.Invoke();

    public void MoveToGroup(int id, string accountGroup)
    {
        lock (_gate)
        {
            var index = _keys.FindIndex(k => k.Record.Id == id);
            _keys[index] = (_keys[index].Record with { AccountGroup = accountGroup }, _keys[index].Secret);
        }
        Changed?.Invoke();
    }

    public void SetEnabled(int id, bool enabled)
    {
        lock (_gate)
        {
            var index = _keys.FindIndex(k => k.Record.Id == id);
            _keys[index] = (_keys[index].Record with { Enabled = enabled }, _keys[index].Secret);
        }
        Changed?.Invoke();
    }

    public Task<IReadOnlyList<(ApiKeyRecord Record, string Secret)>> ListUsableAsync(CancellationToken ct = default)
    {
        lock (_gate)
            return Task.FromResult<IReadOnlyList<(ApiKeyRecord, string)>>(_keys.Where(k => k.Record.Enabled && !MarkedInvalid.Contains(k.Record.Id)).ToList());
    }

    public Task MarkInvalidAsync(int id, CancellationToken ct = default)
    {
        lock (_gate)
            MarkedInvalid.Add(id);
        return Task.CompletedTask;
    }

    public Task TouchAsync(int id, DateTime utc, CancellationToken ct = default)
    {
        lock (_gate)
            Touched.Add(id);
        return Task.CompletedTask;
    }

    public List<(int Id, bool? Mighty)> Tiers { get; } = [];

    public Task SetTierAsync(int id, bool? mighty, CancellationToken ct = default)
    {
        lock (_gate)
            Tiers.Add((id, mighty));
        return Task.CompletedTask;
    }
}
