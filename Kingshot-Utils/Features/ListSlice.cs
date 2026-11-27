using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features;

/// <summary>Pages a list that is already in memory (a list the API returned whole). SQL paging uses <see cref="PageRequest"/> directly.</summary>
public static class ListSlice
{
    public static Paged<T> Page<T>(IReadOnlyList<T> all, PageRequest request) =>
        Paged<T>.Of(all.Skip(request.Offset).Take(request.Size).ToList(), all.Count, request);
}
