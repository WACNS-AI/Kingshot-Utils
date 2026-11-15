namespace Kingshot_Utils.GiftCodes.Redeem;

/// <summary>Spaces calls to the game's gift-code service so the whole site stays under the owner's per-minute limit.</summary>
public interface IRedeemPacer
{
    Task WaitTurnAsync(int perMinute, CancellationToken ct);
}

/// <summary>One call every 60/<c>perMinute</c> seconds, shared by the background run and the "redeem now" button.</summary>
public sealed class RedeemPacer(TimeProvider time) : IRedeemPacer
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _next = DateTimeOffset.MinValue;

    public async Task WaitTurnAsync(int perMinute, CancellationToken ct)
    {
        var spacing = TimeSpan.FromSeconds(60.0 / Math.Clamp(perMinute, 1, 60));
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = _next - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, ct).ConfigureAwait(false);
            _next = time.GetUtcNow() + spacing;
        }
        finally
        {
            _gate.Release();
        }
    }
}
