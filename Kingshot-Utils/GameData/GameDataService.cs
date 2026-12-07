using System.Collections.Concurrent;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.GameData;

/// <summary>
/// <see cref="IGameData"/> with one cached copy per table. The cache has no timer: a save raises <see cref="GameTableChanged"/>,
/// which drops the slug. A failed load is not cached.
/// </summary>
public sealed class GameDataService(GameDataStore store) : IGameData, IDomainEventHandler<GameTableChanged>
{
    private readonly ConcurrentDictionary<string, Task<GameTable?>> _cache = new(StringComparer.Ordinal);

    public async Task<GameTable?> GetAsync(string slug, CancellationToken ct = default)
    {
        // The load is shared by concurrent callers, so it must not be tied to one caller's cancellation.
        var load = _cache.GetOrAdd(slug, s => store.LoadAsync(s, CancellationToken.None));
        try
        {
            return await load.WaitAsync(ct);
        }
        catch (Exception) when (load.IsFaulted)
        {
            _cache.TryRemove(new KeyValuePair<string, Task<GameTable?>>(slug, load));
            throw;
        }
    }

    public async Task<GameRow?> RowAsync(string slug, string rowKey, CancellationToken ct = default) =>
        (await GetAsync(slug, ct))?.Row(rowKey);

    public async Task<(string? Text, string? Url, DateOnly? CheckedOn)> SourceOfAsync(string slug, CancellationToken ct = default) =>
        await GetAsync(slug, ct) is { } table ? (table.SourceText, table.SourceUrl, table.CheckedOn) : (null, null, null);

    public void Invalidate(string slug) => _cache.TryRemove(slug, out _);

    public Task HandleAsync(GameTableChanged e, CancellationToken ct)
    {
        Invalidate(e.Slug);
        return Task.CompletedTask;
    }
}
