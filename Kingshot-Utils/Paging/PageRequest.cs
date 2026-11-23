namespace Kingshot_Utils.Paging;

/// <summary>
/// A 1-based page request. Paging is done in SQL by consumers; this type only carries the numbers.
/// Usage rule for every consumer: read the size from settings, run <c>COUNT(*)</c>,
/// <c>request = request.ClampTo(total)</c>, then <c>SELECT ... LIMIT @take OFFSET @skip</c>
/// with <c>take = request.Size</c> and <c>skip = request.Offset</c>, and return
/// <c>Paged&lt;T&gt;.Of(rows, total, request)</c>.
/// </summary>
public sealed record PageRequest(int Page, int Size)
{
    public const int MaxSize = 100;
    public const int MaxPage = 1_000_000; // keeps Offset inside int

    public int Offset => (Page - 1) * Size;

    /// <summary>Page clamps to 1…MaxPage, Size clamps to 1…MaxSize. A null page means page 1.</summary>
    public static PageRequest From(int? page, int size) =>
        new(Math.Clamp(page ?? 1, 1, MaxPage), Math.Clamp(size, 1, MaxSize));

    /// <summary>After COUNT(*), pulls a stale page number back to the last page (never below 1).</summary>
    public PageRequest ClampTo(long total)
    {
        var pages = Math.Max(1L, (total + Size - 1) / Size);
        return this with { Page = (int)Math.Min(Page, pages) };
    }
}
