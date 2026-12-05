namespace Kingshot_Utils.Admin;

/// <summary>Finds which owner page (<see cref="AdminNavigation"/>) a request path belongs to, so the owner shell can mark it.</summary>
public static class AdminSectionLocator
{
    /// <summary>
    /// The id of the section whose address is the path or its parent (the longest one wins, so <c>/admin/data/reset</c> is the reset
    /// page, not the data page); null for a path outside the map, such as the style guide.
    /// </summary>
    public static string? IdFor(string? path)
    {
        var p = (path ?? "").TrimEnd('/');
        if (p.Length == 0)
            return null;
        return AdminNavigation
            .Categories.SelectMany(c => c.Sections)
            .Where(s => p.Equals(s.Href, StringComparison.OrdinalIgnoreCase) || (s.Href != "/admin" && p.StartsWith(s.Href + "/", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.Href.Length)
            .Select(s => s.Id)
            .FirstOrDefault();
    }
}
