namespace Kingshot_Utils.Paging;

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)
{
    /// <summary>Total page count; an empty result still counts as one page.</summary>
    public int Pages => (int)Math.Max(1L, (Total + Size - 1) / Size);

    public bool HasPrev => Page > 1;

    public bool HasNext => Page < Pages;

    public bool IsEmpty => Items.Count == 0;

    /// <summary>1-based row number of the first item on this page, or 0 when empty.</summary>
    public int FirstRow => IsEmpty ? 0 : (Page - 1) * Size + 1;

    /// <summary>1-based row number of the last item on this page, or 0 when empty.</summary>
    public int LastRow => IsEmpty ? 0 : FirstRow + Items.Count - 1;

    public static Paged<T> Of(IReadOnlyList<T> items, long total, PageRequest request) =>
        new(items, request.Page, request.Size, total);
}
