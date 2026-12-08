using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>An entry as typed in admin. Titles and bodies arrive as <c>Title[culture]</c> / <c>Body[culture]</c>.</summary>
public sealed class ChangelogForm
{
    public string? Kind { get; set; }

    /// <summary>The publish time, UTC, as <c>yyyy-MM-ddTHH:mm</c> (datetime-local). Empty means now.</summary>
    public string? PublishAt { get; set; }

    public bool PublishNow { get; set; }
    public string? NavItem { get; set; }
    public string? LinkHref { get; set; }
    public Dictionary<string, string?> Title { get; set; } = new();
    public Dictionary<string, string?> Body { get; set; } = new();

    /// <summary><c>publish</c> or <c>draft</c> (the button pressed).</summary>
    public string? Action { get; set; }

    public static ChangelogForm New(string kind) => new() { Kind = kind, PublishNow = true };

    public static ChangelogForm From(ChangelogEntry e) =>
        new()
        {
            Kind = e.Kind,
            PublishAt = e.PublishedUtc.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
            NavItem = e.NavItem,
            LinkHref = e.LinkHref,
            Title = e.Titles.ToDictionary(kv => kv.Key, kv => (string?)kv.Value),
            Body = e.Bodies.ToDictionary(kv => kv.Key, kv => (string?)kv.Value),
        };
}

/// <summary>The outcome of checking a form: the entry to save, or error codes (<c>Admin.Changelog.Error.{code}</c>), plus languages with no text.</summary>
public sealed record ChangelogCheck(ChangelogEntry? Entry, IReadOnlyList<string> Errors, IReadOnlyList<CultureInfo> MissingLanguages);

public sealed record ChangelogSaved(long Id, IReadOnlyList<CultureInfo> MissingLanguages);

/// <summary>Entries: validation, admin CRUD, the public list, and announcing an entry once when it becomes visible.</summary>
public sealed class ChangelogService(
    ChangelogStore store,
    ChangelogWindow window,
    ISettings settings,
    IDomainEventPublisher publisher,
    TimeProvider time
)
{
    public const int MaxTitle = 120;
    public const int MaxBody = 4000;
    public const int MaxLink = 200;

    private static readonly string[] TimeFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Menu item keys an entry may name: every item of every tab, whatever the owner's gates say today.</summary>
    public static IReadOnlyList<NavLink> NavItems => SiteNavigation.All.SelectMany(t => t.Links).ToList();

    /// <summary>
    /// An internal path: starts with one <c>/</c> (not <c>//</c>), has no backslash, space, control character or scheme, at most
    /// <see cref="MaxLink"/> characters. Anything else would let an entry send visitors off the site.
    /// </summary>
    public static bool IsInternalPath(string? href) =>
        href is { Length: > 0 and <= MaxLink }
        && href[0] == '/'
        && (href.Length == 1 || (href[1] != '/' && href[1] != '\\'))
        && href.All(c => c > ' ' && c != '\\' && c != '\u007f');

    public async Task<ChangelogCheck> CheckAsync(ChangelogForm f, IReadOnlyList<CultureInfo> cultures, long? id, long? userId, CancellationToken ct)
    {
        var errors = new List<string>();
        var kinds = await settings.GetAsync(ChangelogSettings.Kinds, ct).ConfigureAwait(false);
        var kind = f.Kind?.Trim() ?? "";
        if (!kinds.Contains(kind, StringComparer.Ordinal))
            errors.Add("Kind");

        string? navItem = string.IsNullOrWhiteSpace(f.NavItem) ? null : f.NavItem.Trim();
        if (navItem is not null && !NavItems.Any(n => n.Key == navItem))
            errors.Add("NavItem");

        string? link = string.IsNullOrWhiteSpace(f.LinkHref) ? null : f.LinkHref.Trim();
        if (link is not null && !IsInternalPath(link))
            errors.Add("Link");

        var now = Now;
        var publishedUtc = now;
        if (!f.PublishNow && !string.IsNullOrWhiteSpace(f.PublishAt))
        {
            if (DateTime.TryParseExact(f.PublishAt.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
                publishedUtc = DateTime.SpecifyKind(at, DateTimeKind.Utc);
            else
                errors.Add("Date");
        }

        var titles = new Dictionary<string, string>();
        var bodies = new Dictionary<string, string>();
        foreach (var c in cultures)
        {
            if (f.Title.GetValueOrDefault(c.Name)?.Trim() is { Length: > 0 } t)
                titles[c.Name] = t;
            if (f.Body.GetValueOrDefault(c.Name)?.Trim() is { Length: > 0 } b)
                bodies[c.Name] = b;
        }

        if (titles.Count == 0)
            errors.Add("Title");
        if (titles.Values.Any(t => t.Length > MaxTitle))
            errors.Add("TitleLength");
        if (bodies.Values.Any(b => b.Length > MaxBody))
            errors.Add("BodyLength");

        var missing = titles.Count == 0 ? [] : cultures.Where(c => !titles.ContainsKey(c.Name)).ToList();
        if (errors.Count > 0)
            return new ChangelogCheck(null, errors, missing);

        var publish = string.Equals(f.Action, "publish", StringComparison.Ordinal);
        var entry = new ChangelogEntry(id ?? 0, publishedUtc, publish, kind, navItem, link, titles, bodies, null, userId, now, now);
        return new ChangelogCheck(entry, errors, missing);
    }

    /// <summary>Inserts or updates the checked entry. Saving it visible announces it at once (once per entry, ever).</summary>
    public async Task<ChangelogSaved?> SaveAsync(long? id, ChangelogCheck check, CancellationToken ct)
    {
        if (check.Entry is not { } entry)
            return null;
        long savedId;
        if (id is { } existing)
        {
            if (!await store.UpdateAsync(entry with { Id = existing }, ct).ConfigureAwait(false))
                return null;
            savedId = existing;
        }
        else
        {
            savedId = await store.InsertAsync(entry, ct).ConfigureAwait(false);
        }

        window.Invalidate();
        if (entry.IsPublished && entry.PublishedUtc <= Now)
            await AnnounceAsync(savedId, entry.Kind, entry.NavItem, ct).ConfigureAwait(false);
        return new ChangelogSaved(savedId, check.MissingLanguages);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct)
    {
        var deleted = await store.DeleteAsync(id, ct).ConfigureAwait(false);
        window.Invalidate();
        return deleted;
    }

    /// <summary>Claim, then raise: only the caller whose update changed the row raises the event, so two nodes never both do.</summary>
    private async Task<bool> AnnounceAsync(long id, string kind, string? navItem, CancellationToken ct)
    {
        var now = Now;
        if (!await store.ClaimAnnouncedAsync(id, now, ct).ConfigureAwait(false))
            return false;
        await publisher.PublishAsync(new ChangelogEntryPublished(id, kind, navItem, now), ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>The publish job's step: announces every visible entry that has not been announced. Returns how many were.</summary>
    public async Task<int> AnnounceDueAsync(CancellationToken ct)
    {
        var announced = 0;
        foreach (var (id, kind, navItem) in await store.DueForAnnounceAsync(Now, ct).ConfigureAwait(false))
        {
            if (await AnnounceAsync(id, kind, navItem, ct).ConfigureAwait(false))
                announced++;
        }

        if (announced > 0)
            window.Invalidate();
        return announced;
    }

    public async Task<KeysetPage<ChangelogEntry>> ListPublishedAsync(string? kind, string? before, string? after, CancellationToken ct)
    {
        var size = await settings.GetAsync(ChangelogSettings.PageSize, ct).ConfigureAwait(false);
        return await store.ListPublishedAsync(kind, KeysetRequest.From(before, after, size), Now, ct).ConfigureAwait(false);
    }
}
