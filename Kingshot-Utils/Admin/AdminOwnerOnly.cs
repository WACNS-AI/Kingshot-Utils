namespace Kingshot_Utils.Admin;

/// <summary>
/// Which admin addresses only the owner may open. Derived from <see cref="AdminNavigation"/> (every page that is not a staff page)
/// plus the owner-only actions that sit inside staff pages, so a link to one is hidden from a manager instead of leading to a 403.
/// </summary>
public static class AdminOwnerOnly
{
    private static readonly string[] OwnerActionPaths = ["/admin/backup", "/admin/home-feed"];

    private static readonly (string Href, bool Staff)[] Pages =
        AdminNavigation.Categories.SelectMany(c => c.Sections).Select(s => (s.Href, s.Staff)).OrderByDescending(p => p.Href.Length).ToArray();

    /// <summary>True when the address (an app-relative <c>/admin/...</c> link) is a page or file only the owner may open.</summary>
    public static bool IsOwnerOnlyHref(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
            return false;
        var path = href.Split('?', '#')[0].TrimEnd('/');
        if (!path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase))
            return false;
        if (path.EndsWith("/signups.csv", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var a in OwnerActionPaths)
            if (Matches(path, a))
                return true;
        // The longest page address that contains the path decides: /admin/data/reset is owner-only although /admin/data is staff.
        foreach (var (pageHref, staff) in Pages)
            if (Matches(path, pageHref))
                return !staff;
        return false;
    }

    private static bool Matches(string path, string prefix) =>
        path.Equals(prefix, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
}
