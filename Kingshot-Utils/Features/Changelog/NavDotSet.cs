namespace Kingshot_Utils.Features.Changelog;

/// <summary>
/// Which menu items carry a "new" dot for this visitor, and whether the What's new link does. A tab has a dot when any of its items has one.
/// </summary>
public sealed class NavDotSet(IReadOnlySet<string> items, bool changelog)
{
    public static NavDotSet Empty { get; } = new(new HashSet<string>(), false);

    public IReadOnlySet<string> Items { get; } = items;

    /// <summary>The What's new link has an entry the visitor has not seen.</summary>
    public bool Changelog { get; } = changelog;

    public bool Has(string itemKey) => Items.Contains(itemKey);

    public bool HasTab(NavTab tab) => tab.Links.Any(l => Items.Contains(l.Key));

    public bool Any => Changelog || Items.Count > 0;
}

/// <summary>The dot rules (spec 7.3) with no I/O, so they can be tested directly.</summary>
public static class DotRules
{
    /// <summary>
    /// An item <c>K</c> has a dot when an entry names it, is visible (<c>published &lt;= now</c>), is inside the window
    /// (<c>published &gt;= now - dotDays</c>) and is newer than the visitor's <c>seen(K)</c>. The changelog link works the same over every entry
    /// and <c>seen("changelog")</c>. Only items in <paramref name="visibleItems"/> get a dot.
    /// </summary>
    public static NavDotSet Compute(
        IEnumerable<DotEntry> window,
        DateTime nowUtc,
        int dotDays,
        Func<string, DateTime?> seen,
        IReadOnlySet<string> visibleItems,
        bool changelogVisible
    )
    {
        if (dotDays <= 0)
            return NavDotSet.Empty;
        var from = nowUtc.AddDays(-dotDays);
        var items = new HashSet<string>(StringComparer.Ordinal);
        var changelog = false;
        var changelogSeen = seen(NavDots.ChangelogKey);
        foreach (var e in window)
        {
            if (e.PublishedUtc > nowUtc || e.PublishedUtc < from)
                continue;
            if (changelogVisible && (changelogSeen is null || e.PublishedUtc > changelogSeen))
                changelog = true;
            if (e.NavItem is { } key && visibleItems.Contains(key) && (seen(key) is not { } at || e.PublishedUtc > at))
                items.Add(key);
        }

        return new NavDotSet(items, changelog);
    }
}
