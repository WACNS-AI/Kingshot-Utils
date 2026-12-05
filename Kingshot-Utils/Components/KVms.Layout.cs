using Microsoft.AspNetCore.Html;

namespace Kingshot_Utils.Components;

/// <summary>
/// The head of a page: its <paramref name="Title"/> (the h1), an optional one-line <paramref name="Lead"/>, an optional
/// <paramref name="Freshness"/> line (how old the data is) and optional <paramref name="Actions"/> (buttons) at the end.
/// </summary>
public sealed record KPageHeaderVm(string Title, string? Lead = null, string? Freshness = null, IHtmlContent? Actions = null);
