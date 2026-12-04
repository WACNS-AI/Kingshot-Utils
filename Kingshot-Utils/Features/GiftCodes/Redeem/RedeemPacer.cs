namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>Spaces calls to the game's gift-code service so each exit (direct connection or proxy) stays under the owner's per-minute limit.</summary>
public interface IRedeemPacer
{
    Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct);
}

/// <summary>One call every 60/<c>perMinute</c> seconds per exit, shared by the background run and the "redeem now" button.</summary>
public sealed class RedeemPacer(TimeProvider time) : IRedeemPacer
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _next = new(StringComparer.Ordinal);

    public async Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct)
    {
        var spacing = TimeSpan.FromSeconds(60.0 / Math.Clamp(perMinute, 1, 60));
        DateTimeOffset slot;
        lock (_lock)
        {
            // Book the slot under the lock, then wait outside it, so one exit's wait never holds up other exits.
            // A caller that is cancelled while waiting keeps its booked slot: later callers on that exit are not moved
            // earlier, so the spacing the game's limit needs still holds.
            var now = time.GetUtcNow();
            var booked = _next.TryGetValue(exitKey, out var next) ? next : now;
            slot = booked > now ? booked : now;
            _next[exitKey] = slot + spacing;
        }

        var wait = slot - time.GetUtcNow();
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, time, ct).ConfigureAwait(false);
    }
}
