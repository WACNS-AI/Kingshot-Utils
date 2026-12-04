using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.History;

/// <summary>One row of the watchlist page.</summary>
public sealed record WatchRowVm(WatchEntry Entry, string? Name, long? Power, long? Change7d);

/// <summary>The two paged lists: each kind has its own page and its own <c>ap</c> / <c>pp</c> parameter.</summary>
public sealed record WatchlistPageVm(Paged<WatchRowVm> Alliances, Paged<WatchRowVm> Players, bool CanManage);
