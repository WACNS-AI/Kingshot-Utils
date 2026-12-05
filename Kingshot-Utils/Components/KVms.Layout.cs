using Microsoft.AspNetCore.Html;

namespace Kingshot_Utils.Components;

/// <summary>
/// The head of a page: its <paramref name="Title"/> (the h1), an optional one-line <paramref name="Lead"/>, an optional
/// <paramref name="Freshness"/> line (how old the data is) and optional <paramref name="Actions"/> (buttons) at the end. <paramref name="TitleId"/> becomes the h1's id, so a page can name its region with aria-labelledby. <paramref name="LeadContent"/> (rich markup, e.g. an LTR id span) is rendered in place of <paramref name="Lead"/> when set.
/// </summary>
public sealed record KPageHeaderVm(string Title, string? Lead = null, string? Freshness = null, IHtmlContent? Actions = null, string? TitleId = null, IHtmlContent? LeadContent = null);
