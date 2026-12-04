using Kingshot_Utils.Features;
using Microsoft.AspNetCore.Html;

namespace Kingshot_Utils.Components;

/// <summary>
/// What <c>Views/Shared/Kc/_PageHeader</c> shows at the top of a page: an optional eyebrow (where you are), the page's single
/// <c>h1</c>, an optional lede, optional actions on the end side, and the data-age line of a page that shows game data.
/// <see cref="LedeContent"/> replaces <see cref="Lede"/> when the lede carries links.
/// </summary>
public sealed record PageHeaderVm(string Title)
{
    public string? Eyebrow { get; init; }
    public string? Lede { get; init; }
    public IHtmlContent? LedeContent { get; init; }
    public IHtmlContent? Actions { get; init; }
    public DataStatusVm? Status { get; init; }

    /// <summary>The h1's id, for an <c>aria-labelledby</c> elsewhere on the page.</summary>
    public string TitleId { get; init; } = "page-title";
}

/// <summary>The quiet pictures an empty state can show; each is a 24px line icon.</summary>
public enum EmptyIcon
{
    List,
    Search,
    Calendar,
    Inbox,
}

/// <summary>
/// What <c>Views/Shared/Kc/_EmptyState</c> shows where a list or a result has nothing in it: an icon, one line, and at most
/// one action (a link, drawn as a secondary button).
/// </summary>
public sealed record EmptyStateVm(string Text)
{
    public EmptyIcon Icon { get; init; } = EmptyIcon.List;
    public string? ActionText { get; init; }
    public string? ActionHref { get; init; }
}

/// <summary>The four notice tones (DESIGN.md, Notices). Error notices are alerts; the rest are status messages.</summary>
public enum NoticeTone
{
    Info,
    Wait,
    Warn,
    Error,
}

/// <summary>What <c>Views/Shared/Kc/_Notice</c> shows: a tone, one message, and an optional link at its end.</summary>
public sealed record NoticeVm(NoticeTone Tone, string Text)
{
    public string? ActionText { get; init; }
    public string? ActionHref { get; init; }
}

/// <summary>Which way a stat's note points: up reads in the win colour, down in the enemy colour.</summary>
public enum StatTrend
{
    None,
    Up,
    Down,
}

/// <summary>
/// One stat for <c>Views/Shared/Kc/_Stat</c>, inside a <c>&lt;dl class="kc-stats"&gt;</c>. A null <see cref="Value"/> renders the
/// localized "Not available", never a zero (the Show The Age rule).
/// </summary>
public sealed record StatVm(string Label, string? Value)
{
    public string? Note { get; init; }
    public StatTrend Trend { get; init; }
}

/// <summary>One choice of a segmented control.</summary>
public sealed record SegmentedOption(string Value, string Text, bool Disabled = false);

/// <summary>
/// What <c>Views/Shared/Kc/_Segmented</c> draws: a radio group under a legend, shown as one row of options. It posts like any
/// radio group (<see cref="Name"/> = the chosen <see cref="SegmentedOption.Value"/>).
/// </summary>
public sealed record SegmentedVm(string Name, string Legend, IReadOnlyList<SegmentedOption> Options, string? Selected)
{
    /// <summary>Prefix of the radios' ids; defaults to the name.</summary>
    public string? IdPrefix { get; init; }

    /// <summary>Keeps the legend for screen readers only, where a visible heading already names the choice.</summary>
    public bool HideLegend { get; init; }
}
