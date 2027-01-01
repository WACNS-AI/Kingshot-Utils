using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Search;

/// <summary>
/// The one search behind the spotlight, the Intel page and (later) the kingdom picker (S3 §5, §7.1): stored players and alliances (the search
/// index, narrowed by filters), kingdoms by number or name with a preview, the live ID row, and every page (<see cref="PageCatalog"/>, the "Pages" group).
/// Never calls the game's API. Replaces <c>SiteSearch</c>.
/// <para>Opted-out players never appear: every player read goes through the index's <c>VisiblePlayer</c> clause (the removal list is checked at read time), and the live
/// row asks <see cref="IPlayerPrivacy"/> first.</para>
/// </summary>
[ListsPlayers(PrivacySurface.Search)]
public sealed class UnifiedSearch(
    SearchIndex index,
    KingdomPreviews kingdoms,
    ISiteSettingsService siteSettings,
    ISettings settings,
    IAccessService access,
    CurrentVisitor visitor,
    IServiceProvider services,
    BrowseOtherGate browse,
    IPlayerPrivacy privacy,
    IMySqlDb db,
    TimeProvider time,
    ILogger<UnifiedSearch> log,
    IStringLocalizer<SharedResource> L,
    IAuthorizationService authorization,
    IHttpContextAccessor http
) : IUnifiedSearch
{
    private Task<SiteSettings>? _site;

    private Task<SiteSettings> SiteAsync(CancellationToken ct) => _site ??= siteSettings.GetAsync(ct);

    /// <summary>The site's per-group count for the spotlight and its page size, for the callers that build a request.</summary>
    public async Task<int> ListPageSizeAsync(CancellationToken ct) => Math.Clamp((await SiteAsync(ct)).ListPageSize, 1, PageRequest.MaxSize);

    public async Task<SearchResult> RunAsync(SearchRequest request, CancellationToken ct)
    {
        var site = await SiteAsync(ct);
        var min = Math.Max(1, site.SearchMinChars);
        var parsed = SearchQueryParser.Parse(request.Query);
        var suggest = request.Mode == SearchMode.Suggest;
        var filtersOn = await settings.GetAsync(SearchSettings.FiltersEnabled, ct);
        var filters = filtersOn ? await ClampAsync(request.Filters, ct) : SearchFilters.None;
        var filterOnly = parsed.Shape == QueryShape.Empty && !filters.IsEmpty;

        // Which kinds the visitor may search: a gate that is Allowed, a gate that asks for a sign-in (the page says so), or nothing.
        var gates = new Dictionary<string, FeatureGate?>
        {
            [SearchKinds.Players] = await GateAsync("player.lookup", ct),
            [SearchKinds.Alliances] = await GateAsync("alliance.lookup", ct),
            [SearchKinds.Kingdoms] = new FeatureGate.Allowed(),
        };
        var open = gates.Where(g => g.Value is FeatureGate.Allowed or FeatureGate.NeedsSignIn or FeatureGate.NeedsPlan).Select(g => g.Key).ToList();
        var catching = await CatchingUpAsync(ct);

        SearchResult Done(IReadOnlyList<SearchGroup> groups, IReadOnlyList<SignInPrompt> signIn, int hidden, bool needScope = false, bool tooShort = false, int page = 1, int size = 10) =>
            new(parsed.Text, tooShort, needScope, groups, signIn, hidden)
            {
                MinChars = min,
                Page = page,
                PageSize = size,
                CatchingUp = catching,
                OpenKinds = open,
                Counts = groups.ToDictionary(g => g.Kind, g => g.Total),
            };

        if (parsed.Shape == QueryShape.Empty && !filterOnly)
            return Done([], [], 0, tooShort: true);
        if (parsed.Shape == QueryShape.Text && parsed.Text.Length < min)
            return Done([], [], 0, tooShort: true);

        var needsScope = await settings.GetAsync(SearchSettings.FilterOnlyNeedsScope, ct);
        if (filterOnly && needsScope && !filters.HasScope)
            return Done([], [], 0, needScope: true);

        var perGroup = suggest
            ? Math.Max(1, site.SearchSuggestResults)
            : request.Type == SearchType.All
                ? Math.Max(1, await settings.GetAsync(SearchSettings.AllGroupSize, ct))
                : Math.Clamp(site.ListPageSize, 1, PageRequest.MaxSize);
        var cap = Math.Max(1, site.SearchMaxResults);
        var paging = PageRequest.From(request.Page, perGroup);
        var page = suggest || request.Type == SearchType.All ? PageRequest.From(1, perGroup) : paging;

        string[] wanted = request.Type switch
        {
            SearchType.Players => [SearchKinds.Players],
            SearchType.Alliances => [SearchKinds.Alliances],
            SearchType.Kingdoms => [SearchKinds.Kingdoms],
            _ => OrderFor(parsed),
        };

        var groups = new List<SearchGroup>();
        var signIn = new List<SignInPrompt>();
        var hiddenNoTc = 0;
        // A governor id is searched by its normalised digits (Arabic digits and inner spaces removed), as the parser read it.
        var text = parsed.Shape == QueryShape.GovernorId && parsed.GovernorId is { } normalised ? normalised : parsed.Text;
        var nameSearch = parsed.Shape != QueryShape.Empty && (text.Length >= min || parsed.Shape == QueryShape.GovernorId);

        foreach (var kind in wanted)
        {
            if (kind == SearchKinds.Kingdoms)
            {
                if (filterOnly)
                    continue;
                var hits = await KingdomHitsAsync(parsed, perGroup, min, ct);
                AddGroup(groups, new SearchGroup(kind, hits, hits.Count));
                continue;
            }

            var gate = gates[kind];
            if (gate is FeatureGate.NeedsSignIn)
            {
                signIn.Add(new SignInPrompt(kind, SignInHref(request)));
                continue;
            }

            if (gate is not FeatureGate.Allowed)
                continue;

            if (kind == SearchKinds.Players)
            {
                var filter = new PlayerFilter(filters.Kid, filters.AllianceTag, filters.PowerMin, filters.PowerMax, filters.TcMin, filters.TcMax);
                var hits = new List<SearchHit>();
                long total = 0;
                if (filterOnly)
                {
                    var found = await index.FilterPlayersPagedAsync(filter, page, cap, ct);
                    hits.AddRange(found.Items.Select(PlayerHitOf));
                    total = found.Total;
                }
                else if (nameSearch)
                {
                    if (suggest || request.Type == SearchType.All)
                    {
                        var found = await index.SearchPlayersAsync(text, perGroup, filter, ct);
                        hits.AddRange(found.Select(PlayerHitOf));
                        total = found.Count;
                        if (!suggest)
                            total = (await index.SearchPlayersPagedAsync(text, PageRequest.From(1, 1), cap, filter, ct)).Total;
                    }
                    else
                    {
                        var found = await index.SearchPlayersPagedAsync(text, page, cap, filter, ct);
                        found = found.IsEmpty && found.Total > 0 && found.Page > 1 ? await index.SearchPlayersPagedAsync(text, page with { Page = found.Pages }, cap, filter, ct) : found;
                        hits.AddRange(found.Items.Select(PlayerHitOf));
                        total = found.Total;
                    }
                }

                string? notice = null;
                if (filter.HasTc && (filterOnly || nameSearch))
                {
                    var hidden = await index.CountPlayersWithoutTcAsync(filterOnly ? "" : text, filter, ct);
                    if (hidden > 0)
                    {
                        hiddenNoTc = hidden;
                        notice = string.Format(CultureInfo.CurrentCulture, L["Search.NoTc"].Value, hidden.ToString("N0", CultureInfo.CurrentCulture));
                    }
                }

                // A governor id that is not stored: the live row (or the "asked to be removed" row), only on the first page.
                if (parsed.Shape == QueryShape.GovernorId && long.TryParse(parsed.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var gid) && page.Page == 1)
                    if (await LiveRowAsync(gid, hits, ct) is { } live)
                    {
                        hits.Insert(0, live);
                        total = Math.Max(total, 1);
                    }

                AddGroup(groups, new SearchGroup(kind, hits, total, notice));
                continue;
            }

            // Alliances
            {
                var hits = new List<SearchHit>();
                long total = 0;
                if (!filterOnly)
                {
                    var filter = new AllianceFilter(filters.Kid, filters.PowerMin, filters.PowerMax);
                    if (parsed.Shape == QueryShape.AllianceExact && page.Page == 1 && parsed is { Kid: { } akid, Tag: { } atag })
                    {
                        var stored = await index.GetAllianceAsync(akid, atag, ct);
                        hits.Add(
                            new SearchHit(
                                SearchKinds.Alliances,
                                string.Format(CultureInfo.CurrentCulture, L["Search.OpenAlliance"].Value, atag, akid.ToString(CultureInfo.InvariantCulture)),
                                null,
                                null,
                                "/alliances/" + akid.ToString(CultureInfo.InvariantCulture) + "/" + Uri.EscapeDataString(atag),
                                stored is null,
                                akid.ToString(CultureInfo.InvariantCulture) + "/" + atag
                            )
                        );
                        total = 1;
                    }

                    if (nameSearch && parsed.Shape != QueryShape.GovernorId)
                    {
                        if (suggest || request.Type == SearchType.All)
                        {
                            var found = await index.SearchAlliancesAsync(text, perGroup, filter, ct);
                            hits.AddRange(found.Select(AllianceHitOf).Where(h => hits.All(x => x.Href != h.Href)).ToList());
                            total += found.Count;
                            if (!suggest)
                                total = Math.Max(total, (await index.SearchAlliancesPagedAsync(text, PageRequest.From(1, 1), cap, filter, ct)).Total);
                        }
                        else
                        {
                            var found = await index.SearchAlliancesPagedAsync(text, page, cap, filter, ct);
                            found = found.IsEmpty && found.Total > 0 && found.Page > 1 ? await index.SearchAlliancesPagedAsync(text, page with { Page = found.Pages }, cap, filter, ct) : found;
                            hits.AddRange(found.Items.Select(AllianceHitOf).Where(h => hits.All(x => x.Href != h.Href)).ToList());
                            total += found.Total;
                        }
                    }
                }

                AddGroup(groups, new SearchGroup(kind, hits, total));
            }
        }

        // Pages (the menu and the admin sections): a quick jump, so the spotlight and the "All" view only.
        if ((suggest || request.Type == SearchType.All) && !filterOnly && text.Length >= min)
        {
            var pages = await PageHitsAsync(text, perGroup, ct);
            AddGroup(groups, new SearchGroup(SearchKinds.Pages, pages, pages.Count));
        }

        var shown = page.Page;
        return Done(groups, signIn, hiddenNoTc, page: shown, size: page.Size);
    }

    /// <summary>The order of the groups in "All" and in the spotlight (S3 §7.1).</summary>
    private static string[] OrderFor(ParsedQuery q) =>
        q.Shape switch
        {
            QueryShape.GovernorId => [SearchKinds.Players, SearchKinds.Alliances, SearchKinds.Kingdoms],
            QueryShape.KingdomNumber => [SearchKinds.Kingdoms, SearchKinds.Players, SearchKinds.Alliances],
            QueryShape.AllianceExact => [SearchKinds.Alliances, SearchKinds.Players, SearchKinds.Kingdoms],
            _ => [SearchKinds.Players, SearchKinds.Alliances, SearchKinds.Kingdoms],
        };

    private static void AddGroup(List<SearchGroup> groups, SearchGroup group)
    {
        if (group.Hits.Count > 0 || group.Notice is not null || group.Total > 0)
            groups.Add(group);
    }

    /// <summary>Filters inside what the settings allow: a TC above the ceiling is the ceiling, a negative number is dropped, a range given backwards is swapped.</summary>
    private async Task<SearchFilters> ClampAsync(SearchFilters f, CancellationToken ct)
    {
        var ceiling = Math.Max(1, await settings.GetAsync(SearchSettings.FilterTcCeiling, ct));
        int? Tc(int? v) => v is null ? null : Math.Clamp(v.Value, 0, ceiling);
        long? Pw(long? v) => v is null or < 0 ? null : v;
        var tmin = Tc(f.TcMin);
        var tmax = Tc(f.TcMax);
        if (tmin > tmax)
            (tmin, tmax) = (tmax, tmin);
        var pmin = Pw(f.PowerMin);
        var pmax = Pw(f.PowerMax);
        if (pmin > pmax)
            (pmin, pmax) = (pmax, pmin);
        var tag = string.IsNullOrWhiteSpace(f.AllianceTag) ? null : f.AllianceTag.Trim();
        if (tag is not null && !IdParsing.TryParseAllianceTag(tag, out tag))
            tag = null;
        var kid = f.Kid is { } k && IdParsing.IsValidKingdomId(k) ? k : (int?)null;
        return new SearchFilters(kid, tag, pmin, pmax, tmin, tmax);
    }

    // ---- gates ----

    /// <summary>The gate of a feature, or null when the access store cannot be read (closed, as the menu does).</summary>
    private async Task<FeatureGate?> GateAsync(string feature, CancellationToken ct)
    {
        try
        {
            return await access.GateAsync(feature, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Feature access unavailable for {Feature}; leaving its results out", feature);
            return null;
        }
    }

    private static string SignInHref(SearchRequest r)
    {
        var parts = new List<string>();
        if (r.Type != SearchType.All)
            parts.Add("type=" + r.Type.ToString().ToLowerInvariant());
        if (r.Query.Length > 0)
            parts.Add("q=" + Uri.EscapeDataString(SearchQueryParser.Clean(r.Query)));
        var back = parts.Count == 0 ? "/intel" : "/intel?" + string.Join('&', parts);
        return "/signin?returnUrl=" + Uri.EscapeDataString(back);
    }

    private async Task<bool> CatchingUpAsync(CancellationToken ct)
    {
        try
        {
            return await db.ExecuteScalarAsync<string>("SELECT state FROM search_rebuild_state WHERE id = 1", ct: ct) == "Running";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    // ---- players and alliances ----

    private SearchHit PlayerHitOf(PlayerHit h)
    {
        var gid = h.GovernorId.ToString(CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (h.Kid is { } k)
            parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Meta.Kd"].Value, k.ToString(CultureInfo.InvariantCulture)));
        if (h.TcLevel is { } tc)
            parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Meta.Tc"].Value, tc.ToString(CultureInfo.InvariantCulture)));
        if (Compact(h.Power) is { } power)
            parts.Add(power);
        return new SearchHit(SearchKinds.Players, h.NickName, h.AllianceTag is { Length: > 0 } t ? t : null, parts.Count == 0 ? null : string.Join(" · ", parts), "/players/" + gid, false, gid);
    }

    private SearchHit AllianceHitOf(AllianceHit a)
    {
        var inv = CultureInfo.InvariantCulture;
        var parts = new List<string> { string.Format(CultureInfo.CurrentCulture, L["Search.Meta.Kd"].Value, a.Kid.ToString(inv)) };
        if (a.MemberCount is { } m)
            parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Meta.Members"].Value, m.ToString("N0", CultureInfo.CurrentCulture)));
        if (Compact(a.Power) is { } power)
            parts.Add(power);
        return new SearchHit(
            SearchKinds.Alliances,
            string.IsNullOrWhiteSpace(a.Name) ? a.Tag : a.Name!,
            a.Tag,
            string.Join(" · ", parts),
            "/alliances/" + a.Kid.ToString(inv) + "/" + Uri.EscapeDataString(a.Tag),
            false,
            a.Kid.ToString(inv) + "/" + a.Tag
        );
    }

    private string? Compact(long? value) =>
        value is { } p ? NumberHtmlExtensions.CompactText(p, (key, number) => L[key, number].Value) ?? p.ToString("N0", CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// The row for a governor id that is not in the index (S3 §5.5): "Look up ID live", or "asked to be removed". Null when the player is stored (its own row
    /// is the answer) or when the live row is not on offer (setting off, or the feature is not open to this visitor).
    /// </summary>
    private async Task<SearchHit?> LiveRowAsync(long governorId, List<SearchHit> found, CancellationToken ct)
    {
        var gid = governorId.ToString(CultureInfo.InvariantCulture);
        if (found.Any(h => h.RefKey == gid))
            return null;
        if (!await settings.GetAsync(SearchSettings.LiveLookupEnabled, ct))
            return null;
        if (await GateAsync(SearchFeatures.LiveLookup, ct) is not FeatureGate.Allowed)
            return null;
        if (await privacy.IsOptedOutAsync(governorId, (long?)null, ct))
            return new SearchHit(SearchKinds.Players, L["Search.Live.Removed"].Value, null, null, "", false, "");
        return new SearchHit(SearchKinds.Players, string.Format(CultureInfo.CurrentCulture, L["Search.Live.Row"].Value, gid), null, null, "/players/" + gid, true, gid);
    }

    // ---- kingdoms ----

    private async Task<List<SearchHit>> KingdomHitsAsync(ParsedQuery q, int limit, int min, CancellationToken ct)
    {
        var candidates = new List<int>();
        if (q.Shape == QueryShape.KingdomNumber && q.Kid is { } exact)
        {
            candidates.Add(exact);
            foreach (var k in await kingdoms.StartingWithAsync(exact.ToString(CultureInfo.InvariantCulture), limit, ct))
                if (!candidates.Contains(k))
                    candidates.Add(k);
        }
        else if (q.Shape == QueryShape.Text && q.Text.Length >= min)
        {
            candidates.AddRange(await kingdoms.NamedAsync(q.Text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_"), limit, ct));
        }

        if (candidates.Count == 0)
            return [];
        candidates = candidates.Take(limit).ToList();

        // A kingdom the visitor may not open (kingdom.browse-other) is left out: its link would lead to a gate page.
        var allowed = new List<int>();
        foreach (var k in candidates)
            if (IdParsing.IsValidKingdomId(k) && await browse.BlockedAsync(k, ct) is null)
                allowed.Add(k);
        var previews = await kingdoms.PreviewAsync(allowed, ct);
        var maxAge = await settings.GetAsync(SearchSettings.KingdomPreviewMaxAgeDays, ct);
        var inv = CultureInfo.InvariantCulture;
        var hits = new List<SearchHit>();
        foreach (var k in allowed)
        {
            var number = k.ToString(inv);
            previews.TryGetValue(k, out var p);
            var parts = new List<string>();
            if (p?.Rank is { } rank)
                parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Kingdom.Rank"].Value, rank.ToString(inv)));
            if (Compact(p?.Power) is { } power)
                parts.Add(power);
            if (p?.Players is { } players)
                parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Kingdom.Players"].Value, players.ToString("N0", CultureInfo.CurrentCulture)));
            if (p?.Opponent is { } opp)
                parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Kingdom.Vs"].Value, opp.ToString(inv)));
            if (p?.Day is { } day && (time.GetUtcNow().UtcDateTime.Date - day.Date).TotalDays > maxAge)
                parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.AsOf"].Value, day.ToString("d MMM", CultureInfo.CurrentCulture)));
            var title = string.Format(CultureInfo.CurrentCulture, L["Search.Suggest.Kingdom"].Value, number);
            hits.Add(new SearchHit(SearchKinds.Kingdoms, title, null, parts.Count == 0 ? p?.Name : string.Join(" · ", parts), "/kingdoms/" + number, false, number));
        }

        return hits;
    }

    // ---- pages ----

    /// <summary>
    /// The pages that match the query (<see cref="PageCatalog"/>), left out when the visitor may not see them: a feature whose gate is
    /// Hidden, an account page for a signed-out visitor, admin pages for anyone but staff (owner-only ones for anyone but the owner).
    /// </summary>
    private async Task<List<SearchHit>> PageHitsAsync(string text, int perGroup, CancellationToken ct)
    {
        var staff = visitor.IsOwner || (visitor.HoldsManagerRole && await IsStaffAsync());
        var allowed = new List<PageRow>();
        foreach (var row in PageCatalog.Rows)
            if (PageCatalog.AudienceAllows(row.Audience, visitor.IsSignedIn, staff, visitor.IsOwner))
                allowed.Add(row);

        string? Read(string key, string lang) => PageCatalog.TextIn(L, key, lang);
        var matches = PageCatalog.Match(text, allowed, Read, allowed.Count);
        var hits = new List<SearchHit>();
        HashSet<string>? menuHidden = null;
        foreach (var row in matches)
        {
            if (hits.Count >= perGroup)
                break;
            if (row.Switch is { } feed && !settings.Current(feed))
                continue;
            // A menu page is hidden by the menu's own rule (one shared hidden-key set), so Compare needs the same gates as its menu link.
            if (row.ItemKey is not null)
            {
                menuHidden ??= await ShellModelFactory.HiddenSectionsAsync(services, log, ct);
                if (PageCatalog.HiddenByMenu(row, menuHidden))
                    continue;
            }
            else if (row.Gate is { } gate && !await GateOpenAsync(gate, ct) && !(row.OrGate is { } other && await GateOpenAsync(other, ct)))
                continue;
            var href = row.Href;
            if (href.Contains("{kid}", StringComparison.Ordinal))
            {
                var home = await HomeAsync(ct);
                if (home is null)
                    continue;
                // The home kingdom is always open; any other is subject to kingdom.browse-other, as on the page itself.
                if (await browse.BlockedAsync(home.Value, ct) is not null)
                    continue;
                href = href.Replace("{kid}", home.Value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            }

            if (hits.Any(h => h.Href == href))
                continue;
            hits.Add(new SearchHit(SearchKinds.Pages, L[row.LabelKey].Value, null, row.MetaKey is { } m ? L[m].Value : null, href, false, ""));
        }

        return hits;
    }

    private async Task<bool> IsStaffAsync()
    {
        var user = http.HttpContext?.User;
        return user is not null && (await authorization.AuthorizeAsync(user, AdminAuth.StaffPolicy)).Succeeded;
    }

    /// <summary>The visitor can open the feature's page (Allowed, or the preview of a previewable page), as the menu decides it (S1-3). An unreadable gate hides the row.</summary>
    private async Task<bool> GateOpenAsync(string feature, CancellationToken ct) => await GateAsync(feature, ct) is { } g && g is not FeatureGate.Hidden;

    private async Task<int?> HomeAsync(CancellationToken ct)
    {
        try
        {
            return (await services.GetRequiredService<HomeKingdomResolver>().ResolveAsync(ct))?.Kid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Home kingdom unavailable; leaving its pages out");
            return null;
        }
    }
}
