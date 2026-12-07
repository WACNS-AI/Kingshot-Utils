using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>Where an entry stands: not published, published for later, or visible now.</summary>
public enum ChangelogStatus
{
    Draft,
    Scheduled,
    Published,
}

/// <summary>One changelog entry. Titles and bodies are stored text per culture, picked with <see cref="LocalizedText.Pick"/>.</summary>
public sealed record ChangelogEntry(
    long Id,
    DateTime PublishedUtc,
    bool IsPublished,
    string Kind,
    string? NavItem,
    string? LinkHref,
    IReadOnlyDictionary<string, string> Titles,
    IReadOnlyDictionary<string, string> Bodies,
    DateTime? AnnouncedUtc,
    long? CreatedBy,
    DateTime CreatedUtc,
    DateTime UpdatedUtc
)
{
    public ChangelogStatus StatusAt(DateTime nowUtc) =>
        !IsPublished ? ChangelogStatus.Draft
        : PublishedUtc > nowUtc ? ChangelogStatus.Scheduled
        : ChangelogStatus.Published;

    public string? TitleFor(CultureInfo culture) => LocalizedText.Pick(Titles, culture);

    public string? BodyFor(CultureInfo culture) => LocalizedText.Pick(Bodies, culture);
}

/// <summary>What a dot needs to know about an entry in the window: not its text.</summary>
public sealed record DotEntry(long Id, string? NavItem, DateTime PublishedUtc);

/// <summary>An entry became visible (saved with a past date, or its scheduled time came). Raised once per entry.</summary>
public sealed record ChangelogEntryPublished(long Id, string Kind, string? NavItem, DateTime OccurredUtc) : IDomainEvent;
