namespace Kingshot_Utils.Localization;

/// <summary>
/// Which secondary lists start open. A list with more rows than the owner's "fold lists longer than N rows" setting
/// (<see cref="Settings.SiteSettings.ListFoldRows"/>) renders closed so it does not push the rest of the page down; a
/// shorter one, or one that needs attention (a filter or search is active, a form has an error, an item is waiting), is open.
/// </summary>
public sealed class ListFolds(SafeSiteSettings settings)
{
    /// <summary>The row count above which a list folds.</summary>
    public async Task<int> RowsAsync(CancellationToken ct = default) => (await settings.GetAsync(ct)).ListFoldRows;

    /// <summary>True when the list should render open: <paramref name="attention"/> is set, or it has no more than <paramref name="limit"/> rows.</summary>
    public static bool IsOpen(long rows, int limit, bool attention = false) => attention || rows <= limit;
}
