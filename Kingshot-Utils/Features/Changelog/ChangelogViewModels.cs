using System.Globalization;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>The public list: one keyset page of published entries, narrowed by <see cref="Kind"/> (null: every kind).</summary>
public sealed record ChangelogPageVm(KeysetPage<ChangelogEntry> Page, string? Kind, IReadOnlyList<string> Kinds)
{
    public PagerVm Pager => PagerVm.ForKeyset(Page);
}

/// <summary>The admin list, narrowed by status (null: every entry). <see cref="MissingLanguages"/> are the codes of the "no text" warning after a save.</summary>
public sealed record AdminChangelogVm(
    KeysetPage<ChangelogEntry> Page,
    ChangelogStatus? Status,
    IReadOnlyList<CultureInfo> Cultures,
    DateTime NowUtc,
    string? Done,
    string? Error,
    IReadOnlyList<CultureInfo> MissingLanguages
)
{
    public PagerVm Pager => PagerVm.ForKeyset(Page);
}

public sealed record AdminChangelogEditVm(
    long? Id,
    ChangelogForm Form,
    IReadOnlyList<CultureInfo> Cultures,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<string> Errors
);
