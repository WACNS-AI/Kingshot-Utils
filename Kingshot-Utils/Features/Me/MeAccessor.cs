using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Me;

/// <summary>
/// Builds <see cref="MeContext"/> in one pass from stores only (never MightPulse): the link, its verification, the personal home,
/// the saved locale and the stored copy <c>player:governor:{id}</c>. Memoized per request; a per-user memory copy
/// (<see cref="MeSnapshotCache"/>) sits behind it.
/// </summary>
public sealed class MeAccessor(
    CurrentVisitor visitor,
    SafeSiteSettings settings,
    SettingsSnapshot settingsNow,
    GovernorLinkStore links,
    IGovernorVerification verifications,
    UserHomeStore homes,
    UserLocaleStore locales,
    StoredResourceStore stored,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    MeSnapshotCache cache,
    TimeProvider time,
    ILogger<MeAccessor>? logger = null
) : IMeAccessor
{
    public const string PlayerKeyPrefix = "player:governor:";

    private Task<MeContext>? _memo;

    public Task<MeContext> GetAsync(CancellationToken ct = default) => _memo ??= BuildAsync(ct);

    public bool IsStrong(MeContext me) =>
        me.Level == VerificationLevel.Verified
        && me.VerificationMethod is { } method
        && MeRoles.ParseMethods(settingsNow.Current.MeOfficerMethods).Contains(method);

    public bool IsOfficer(MeContext me) =>
        IsStrong(me) && me.Role != AllianceRole.Unknown && (int)me.Role >= Math.Clamp(settingsNow.Current.MeOfficerMinRank, SiteSettings.MinMeOfficerRank, SiteSettings.MaxMeOfficerRank);

    public bool IsOfficerOf(MeContext me, long aid) => IsOfficer(me) && me.Alliance?.Aid is { } mine && mine == aid;

    private async Task<MeContext> BuildAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var defaultZone = UserLocaleStore.IsValidTimeZone(s.MeDefaultTimeZone) ? s.MeDefaultTimeZone : "UTC";
        var siteKid = s.HomeKingdomId is > 0 ? s.HomeKingdomId : null;
        var kind = visitor.IsOwner ? MeVisitor.Owner : MeVisitor.User;

        if (visitor.UserId is not { } userId)
        {
            var anon = MeContext.AnonymousFor(RequestCulture(null), defaultZone, siteKid is { } k ? new MeKingdom(k, null, false, false) : null);
            return visitor.IsSignedIn ? anon with { Visitor = kind, DisplayName = visitor.DisplayName, AvatarUrl = visitor.AvatarUrl } : anon;
        }

        return await BuildForAsync(userId, kind, visitor.DisplayName, visitor.AvatarUrl, s, defaultZone, siteKid, ct);
    }

    public async Task<MeContext> ForUserAsync(long userId, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var defaultZone = UserLocaleStore.IsValidTimeZone(s.MeDefaultTimeZone) ? s.MeDefaultTimeZone : "UTC";
        var siteKid = s.HomeKingdomId is > 0 ? s.HomeKingdomId : null;
        return await BuildForAsync(userId, MeVisitor.User, null, null, s, defaultZone, siteKid, ct);
    }

    private async Task<MeContext> BuildForAsync(
        long userId,
        MeVisitor kind,
        string? displayName,
        string? avatarUrl,
        SiteSettings s,
        string defaultZone,
        int? siteKid,
        CancellationToken ct
    )
    {
        MeSnapshot snap;
        if (s.MeCacheSeconds > 0 && cache.TryGet(userId, out var cached))
            snap = cached;
        else
        {
            var epoch = cache.Epoch;
            snap = await LoadAsync(userId, s, ct);
            cache.Set(userId, snap, TimeSpan.FromSeconds(Math.Clamp(s.MeCacheSeconds, SiteSettings.MinMeCacheSeconds, SiteSettings.MaxMeCacheSeconds)), epoch);
        }

        var governor = snap.Governor;
        var ownKid = governor?.Kid;
        var personal = snap.PersonalHome?.Kid;
        var homeKid = personal ?? ownKid ?? siteKid;
        var kingdom = homeKid is { } hk
            ? new MeKingdom(hk, ownKid, personal is not null, personal is { } p && ownKid is { } o && o != p)
            : null;
        var staleCutoff = time.GetUtcNow() - TimeSpan.FromHours(Math.Clamp(s.MeStaleHours, SiteSettings.MinMeStaleHours, SiteSettings.MaxMeStaleHours));
        var stale = governor is { OptedOut: false } && (governor.DataTime is not { } at || at < staleCutoff);

        return new MeContext(
            kind,
            userId,
            displayName,
            avatarUrl,
            snap.Level,
            snap.Level == VerificationLevel.Verified ? snap.Method : null,
            governor,
            governor is null ? [] : [governor],
            kingdom,
            snap.Alliance,
            snap.Role,
            RequestCulture(snap.SavedCulture),
            snap.SavedTimeZone is { } tz && UserLocaleStore.IsValidTimeZone(tz) ? tz : defaultZone,
            stale
        );
    }

    private static string RequestCulture(string? saved)
    {
        var name = CultureInfo.CurrentUICulture.Name;
        return !string.IsNullOrEmpty(name) ? name : saved ?? "en";
    }

    private async Task<MeSnapshot> LoadAsync(long userId, SiteSettings s, CancellationToken ct)
    {
        var linkTask = links.GetAsync(userId, ct);
        var verifiedTask = verifications.GetAsync(userId, ct);
        var homeTask = homes.GetAsync(userId, ct);
        var localeTask = locales.GetAsync(userId, ct);
        await Task.WhenAll(linkTask, verifiedTask, homeTask, localeTask);

        var link = linkTask.Result;
        var locale = localeTask.Result;
        var personal = homeTask.Result;
        if (link is null)
            return new MeSnapshot(VerificationLevel.None, null, null, null, AllianceRole.Unknown, personal, locale?.Culture, locale?.TimeZoneId);

        var governorId = link.GovernorId;
        var verified = verifiedTask.Result is { } v && v.GovernorId == governorId ? v : null;
        var level = verified is null ? VerificationLevel.Linked : VerificationLevel.Verified;

        if (await privacy.IsOptedOutAsync(Kingshot_Utils.Features.Privacy.PlayerRef.OfGovernor(governorId), ct))
        {
            var opted = new MeGovernor(governorId, null, null, null, null, null, null, OptedOut: true, null);
            return new MeSnapshot(level, verified?.Method, opted, null, AllianceRole.Unknown, personal, locale?.Culture, locale?.TimeZoneId);
        }

        var (dto, dataTime) = await ReadStoredPlayerAsync(governorId, ct);
        if (dto is null)
        {
            var bare = new MeGovernor(governorId, null, null, null, null, null, null, OptedOut: false, null);
            return new MeSnapshot(level, verified?.Method, bare, null, AllianceRole.Unknown, personal, locale?.Culture, locale?.TimeZoneId);
        }

        int? ownKid = dto.Kid is { } kid and > 0 and <= int.MaxValue ? (int)kid : null;
        var governor = new MeGovernor(
            governorId,
            dto.Uid ?? dto.Player?.Uid,
            string.IsNullOrWhiteSpace(dto.NickName) ? null : dto.NickName,
            dto.AvatarUrl,
            ownKid,
            dto.Power,
            dto.TownCenterLevel,
            OptedOut: false,
            dataTime
        );
        MeAlliance? alliance = null;
        var role = AllianceRole.Unknown;
        if (dto.Alliance is { } a && !string.IsNullOrWhiteSpace(a.Abbr))
        {
            alliance = new MeAlliance(a.Aid, ownKid ?? 0, a.Abbr.Trim(), a.Name);
            role = MeRoles.Parse(a.RankLabel, a.Rank, MeRoles.ParseRankMap(s.MeRankMap));
        }
        return new MeSnapshot(level, verified?.Method, governor, alliance, role, personal, locale?.Culture, locale?.TimeZoneId);
    }

    private async Task<(PlayerDto? Dto, DateTimeOffset? DataTime)> ReadStoredPlayerAsync(string governorId, CancellationToken ct)
    {
        var copy = await stored.GetAsync(PlayerKeyPrefix + governorId, ct);
        if (copy is null || copy.Status != MightPulseStatus.Ok)
            return (null, null);
        try
        {
            return (JsonSerializer.Deserialize<PlayerDto>(copy.Json, MightPulseJson.Options), copy.DataTime);
        }
        catch (JsonException ex)
        {
            logger?.LogWarning(ex, "Stored player copy {Key} could not be read for Me", copy.Key);
            return (null, null);
        }
    }
}
