using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.BearHunt;

/// <summary>Pages a list that is already in memory (the per-player aggregates over the report window).</summary>
internal static class BearHuntSlice
{
    public static Paged<T> Of<T>(IReadOnlyList<T> all, PageRequest page)
    {
        page = page.ClampTo(all.Count);
        return new Paged<T>(all.Skip(page.Offset).Take(page.Size).ToList(), page.Page, page.Size, all.Count);
    }
}
