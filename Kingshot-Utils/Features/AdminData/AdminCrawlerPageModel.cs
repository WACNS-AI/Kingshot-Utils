using Kingshot_Utils.Crawler;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminCrawlerPageModel(
    CrawlerForm Form,
    SiteSettings Settings,
    CrawlerStats Stats,
    long IndexedPlayers,
    long IndexedAlliances,
    IReadOnlyList<string> Errors,
    string? Done,
    SearchRebuildStatus Rebuild,
    CrawlerCapacity? Capacity = null
);
