namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// The number on the Codes tab: listed gift codes published within the owner's window (<c>codes.badge_fresh_hours</c>). Read once a minute
/// for the whole site (one small query), so the header costs nothing per page. A failed read counts as none (the badge just is not drawn).
/// </summary>
public sealed class CodesBadge(GiftCodeStore store, TimeProvider time, ILogger<CodesBadge> log)
{
    private sealed record Entry(int Hours, int Count, DateTimeOffset Until);

    private volatile Entry? _entry;

    public async Task<int> CountAsync(int hours, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (_entry is { } e && e.Hours == hours && now < e.Until)
            return e.Count;
        try
        {
            var count = await store.FreshCountAsync(hours, ct);
            _entry = new Entry(hours, count, now.AddSeconds(60));
            return count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Fresh gift codes could not be counted; the Codes tab shows no badge");
            _entry = new Entry(hours, 0, now.AddSeconds(30));
            return 0;
        }
    }
}
