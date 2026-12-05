using System.Collections.Concurrent;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>Draws a card. The renderer is the real one; tests wrap it to count drawings.</summary>
public interface IShareCardPainter
{
    byte[] Render(ShareCardFields fields);
}

/// <summary>
/// Gets a card: from the disk cache, else drawn once. Visitors asking for the same missing card at the same moment share
/// one drawing, and the number of drawings at the same time is capped (a site setting), so a burst of cold links never
/// piles up work.
/// </summary>
public sealed class ShareCardProducer(IShareCardPainter painter, ShareCardCache cache)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _flights = new(StringComparer.Ordinal);
    private readonly object _slotsGate = new();
    private (int Size, SemaphoreSlim Gate) _slots = (0, new SemaphoreSlim(1, 1));

    public async Task<byte[]> GetAsync(ShareCardFields fields, TimeSpan maxAge, long maxBytes, int slots, CancellationToken ct, TimeSpan? wait = null)
    {
        var key = ShareCardCache.Key(fields);
        if (cache.TryGet(key, maxAge) is { } hit)
            return hit;
        var flight = _flights.GetOrAdd(key, k => new Lazy<Task<byte[]>>(() => Task.Run(() => ProduceAsync(k, fields, maxAge, maxBytes, slots), CancellationToken.None)));
        // A visitor who gives up stops waiting; the drawing goes on for the others and for the cache.
        // With a wait, a card that gets no drawing slot in time throws TimeoutException (the drawing carries on for the cache).
        return wait is { } limit ? await flight.Value.WaitAsync(limit, ct) : await flight.Value.WaitAsync(ct);
    }

    private async Task<byte[]> ProduceAsync(string key, ShareCardFields fields, TimeSpan maxAge, long maxBytes, int slots)
    {
        try
        {
            // A drawing that finished just before this flight started has already cached it.
            if (cache.TryGet(key, maxAge) is { } hit)
                return hit;
            var gate = SlotGate(slots);
            await gate.WaitAsync();
            try
            {
                var png = painter.Render(fields);
                cache.Put(key, png, maxBytes);
                return png;
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            _flights.TryRemove(key, out _);
        }
    }

    private SemaphoreSlim SlotGate(int slots)
    {
        slots = Math.Max(1, slots);
        lock (_slotsGate)
        {
            // A changed setting starts a new gate; drawings already running finish under the old one.
            if (_slots.Size != slots)
                _slots = (slots, new SemaphoreSlim(slots, slots));
            return _slots.Gate;
        }
    }
}
