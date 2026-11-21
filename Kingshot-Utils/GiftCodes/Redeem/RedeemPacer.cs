namespace Kingshot_Utils.GiftCodes.Redeem;

/// <summary>Spaces calls to the game's gift-code service so each exit (direct connection or proxy) stays under the owner's per-minute limit.</summary>
public interface IRedeemPacer
{
    Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct);
}

/// <summary>One call every 60/<c>perMinute</c> seconds per exit, shared by the background run and the "redeem now" button.</summary>
public sealed class RedeemPacer(TimeProvider time) : IRedeemPacer
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _next = new(StringComparer.Ordinal);

    public async Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct)
    {
        var spacing = TimeSpan.FromSeconds(60.0 / Math.Clamp(perMinute, 1, 60));
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = (_next.TryGetValue(exitKey, out var next) ? next : DateTimeOffset.MinValue) - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, ct).ConfigureAwait(false);
            _next[exitKey] = time.GetUtcNow() + spacing;
        }
        finally
        {
            _gate.Release();
        }
    }
}
