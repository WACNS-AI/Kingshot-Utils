using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Search;

/// <summary>One result: its title, an optional line under it (kingdom, tag, power) and where it goes.</summary>
public sealed record SpotlightHit(string Title, string? Meta, string Href, string? Tag = null);

/// <summary>One group of results. <paramref name="Kind"/> is players, alliances, kingdoms or pages; <paramref name="MoreHref"/> opens all results of the group.</summary>
public sealed record SpotlightGroup(string Kind, IReadOnlyList<SpotlightHit> Hits, string? MoreHref);

/// <summary>What the spotlight and the search page show for one query. A too-short query has no groups.</summary>
public sealed record SpotlightVm(string Query, bool TooShort, IReadOnlyList<SpotlightGroup> Groups, int MinChars = 0)
{
    public int Count => Groups.Sum(g => g.Hits.Count);
}

/// <summary>Markup for a search line: the text encoded, with each [TAG] set in its own left-to-right isolate so the brackets do not mirror in right-to-left text.</summary>
public static class SpotlightText
{
    private static readonly System.Text.RegularExpressions.Regex Tag = new(@"\[[^\]]*\]", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    public static Microsoft.AspNetCore.Html.IHtmlContent Isolate(string? text) =>
        new Microsoft.AspNetCore.Html.HtmlString(Tag.Replace(System.Net.WebUtility.HtmlEncode(text ?? ""), m => "<bdi dir=\"ltr\">" + m.Value + "</bdi>"));

    /// <summary>"[TAG]" in its own isolate, for a title that carries an alliance tag.</summary>
    public static Microsoft.AspNetCore.Html.IHtmlContent TagOf(string tag) => Isolate("[" + tag + "]");
}

/// <summary>
/// Site-wide search over what the site already holds: stored players and alliances (the search index), a kingdom by number and the
/// menu's pages by their label. Never calls the game's API. A group whose feature the owner switched off is left out, the same
/// way the menu leaves out its link (<see cref="ShellModelFactory.HiddenSectionsAsync"/>).
/// </summary>
public sealed class SiteSearch(
    SearchIndex index,
    ISiteSettingsService settings,
    IAccessService access,
    CurrentVisitor visitor,
    IServiceProvider services,
    BrowseOtherGate browse,
    ILogger<SiteSearch> log,
    IStringLocalizer<SharedResource> L
)
{
    public const string Players = "players";
    public const string Alliances = "alliances";
    public const string Kingdoms = "kingdoms";
    public const string Pages = "pages";

    // Settings are read once per request (the service is scoped).
    private Task<SiteSettings>? _settings;

    private Task<SiteSettings> SettingsAsync(CancellationToken ct) => _settings ??= settings.GetAsync(ct);

    /// <summary>The settings' suggestion count per group, for the fragment the spotlight fetches while typing.</summary>
    public async Task<int> SuggestSizeAsync(CancellationToken ct) => Math.Max(1, (await SettingsAsync(ct)).SearchSuggestResults);

    /// <summary>The settings' result cap per group, for the search page.</summary>
    public async Task<int> PageSizeAsync(CancellationToken ct) => Math.Max(1, (await SettingsAsync(ct)).SearchMaxResults);

    /// <summary>
    /// True when the current visitor may use a lookup: the gate is Allowed, as <c>[RequireFeature]</c> decides it on the lookup's own
    /// pages. A gate that asks for a sign-in or a plan is not open to this visitor, so its results are not offered. An unreadable
    /// gate is closed.
    /// </summary>
    private async Task<bool> MayAsync(string feature, CancellationToken ct)
    {
        try
        {
            return await access.CanAsync(feature, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Feature access unavailable for {Feature}; leaving its results out", feature);
            return false;
        }
    }

    public async Task<SpotlightVm> SuggestAsync(string q, int perGroup, CancellationToken ct)
    {
        var text = SearchSuggestVm.Clean(q);
        var min = (await SettingsAsync(ct)).SearchMinChars;
        var inv = CultureInfo.InvariantCulture;
        // Digits only is a kingdom number: tested before the length check, so kingdoms 1-9 are found whatever the minimum is.
        var kingdom = 0;
        var isKingdom = text.Length > 0 && text.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.None, inv, out kingdom) && kingdom > 0;
        if (text.Length == 0 || (text.Length < min && !isKingdom))
            return new SpotlightVm(text, true, [], min);
        var tooShortForNames = text.Length < min;

        var hidden = await ShellModelFactory.HiddenSectionsAsync(services, log, ct);
        var groups = new List<SpotlightGroup>();
        var more = Uri.EscapeDataString(text);

        if (!tooShortForNames && await MayAsync("player.lookup", ct))
        {
            var hits = new List<SpotlightHit>();
            // A governor id is an exact address: offered first, whether or not the player is stored yet.
            if (IdParsing.TryParseGovernorId(text, out var gid))
                hits.Add(new SpotlightHit(string.Format(CultureInfo.CurrentCulture, L["Search.Suggest.OpenPlayer"].Value, gid), null, "/players/" + gid));
            foreach (var h in await index.SearchPlayersAsync(text, perGroup, ct))
            {
                var gidText = h.GovernorId.ToString(inv);
                if (hits.Any(x => x.Href == "/players/" + gidText))
                    continue;
                hits.Add(new SpotlightHit(h.NickName, Meta(h.Kid, h.AllianceTag is { Length: > 0 } t ? "[" + t + "]" : null, h.Power), "/players/" + gidText));
            }
            Add(groups, new SpotlightGroup(Players, Take(hits, perGroup), "/players/search?q=" + more));
        }

        if (!tooShortForNames && await MayAsync("alliance.lookup", ct))
        {
            var hits = (await index.SearchAlliancesAsync(text, perGroup, ct))
                .Select(a => new SpotlightHit(
                    a.Name,
                    Meta(a.Kid, null, a.Power),
                    "/alliances/" + a.Kid.ToString(inv) + "/" + Uri.EscapeDataString(a.Tag),
                    a.Tag
                ))
                .ToList();
            Add(groups, new SpotlightGroup(Alliances, Take(hits, perGroup), "/alliances/search?q=" + more));
        }

        // A kingdom the visitor may not open (kingdom.browse-other) is left out: its link would lead to a gate page.
        if (isKingdom && await browse.BlockedAsync(kingdom, ct) is null)
        {
            var number = kingdom.ToString(inv);
            Add(groups, new SpotlightGroup(Kingdoms, [new SpotlightHit(string.Format(CultureInfo.CurrentCulture, L["Search.Suggest.Kingdom"].Value, number), null, "/kingdoms/" + number)], null));
        }

        var pages = new List<SpotlightHit>();
        if (!tooShortForNames)
        {
            var pageLinks = SiteNavigation
                .Build(hidden, visitor.IsOwner, visitor.IsSignedIn)
                .SelectMany(tab => tab.Links.Select(link => (link.Href, link.LabelKey)))
                .Concat(SiteNavigation.MeMenu(visitor.IsSignedIn, visitor.IsOwner).Select(me => (me.Href, me.LabelKey)));
            foreach (var (href, labelKey) in pageLinks)
            {
                var label = L[labelKey].Value;
                if (label.Contains(text, StringComparison.CurrentCultureIgnoreCase) && pages.All(p => p.Href != href))
                    pages.Add(new SpotlightHit(label, null, href));
            }
        }
        Add(groups, new SpotlightGroup(Pages, Take(pages, perGroup), null));

        return new SpotlightVm(text, false, groups);
    }

    private static void Add(List<SpotlightGroup> groups, SpotlightGroup group)
    {
        if (group.Hits.Count > 0)
            groups.Add(group);
    }

    private static List<SpotlightHit> Take(List<SpotlightHit> hits, int perGroup) => hits.Count <= perGroup ? hits : hits.GetRange(0, perGroup);

    /// <summary>"K1241 · [NAM] · 1.2M": the facts that tell two matches apart. Plain text, so it fits one line of a row.</summary>
    private string? Meta(int? kingdom, string? tag, long? power)
    {
        var parts = new List<string>();
        if (kingdom is { } k)
            parts.Add(string.Format(CultureInfo.CurrentCulture, L["Search.Suggest.Kingdom"].Value, k.ToString(CultureInfo.InvariantCulture)));
        if (tag is not null)
            parts.Add(tag);
        if (power is { } p)
            parts.Add(NumberHtmlExtensions.CompactText(p, (key, number) => L[key, number].Value) ?? p.ToString("N0", CultureInfo.InvariantCulture));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}
