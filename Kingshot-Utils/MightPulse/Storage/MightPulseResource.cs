using System.Globalization;
using Kingshot_Utils.Features.Input;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// One stored MightPulse entity. <see cref="Key"/> is the only way a resource key is produced and
/// <see cref="TryParse"/> the only way one is read back: lowercase, colon-separated, canonical (a key that
/// parses to a resource with a different <see cref="Key"/> is rejected).
/// </summary>
public abstract record MightPulseResource
{
    /// <summary>The widest key the database column holds.</summary>
    public const int MaxKeyLength = 760;

    public abstract string Key { get; }

    /// <summary>
    /// A fetch whose answer the caller splits into other stored copies right away (it is neither kept in memory nor stored
    /// as itself, so a large answer never sits in the cache).
    /// </summary>
    public virtual bool Transient => false;

    /// <summary>
    /// Whether asking again for an update that was on its way is free (once, within 10 minutes). Only players and alliances are
    /// updated on request; an alliance with all its members is too, but that call is always charged in full.
    /// </summary>
    public virtual bool HasFreeFollowUp => false;

    /// <summary>The key prefix, stored in the <c>kind</c> column.</summary>
    public string Kind => Key.Split(':', 2)[0];

    public static bool TryParse(string? key, out MightPulseResource? resource)
    {
        resource = null;
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
            return false;

        var parsed = ParseCore(key);
        if (parsed is null || parsed.Key != key)
            return false;

        resource = parsed;
        return true;
    }

    private static MightPulseResource? ParseCore(string key)
    {
        var parts = key.Split(':');
        switch (parts[0])
        {
            case "player" when parts.Length == 3:
                return parts[1] switch
                {
                    "governor" when IdParsing.TryParseGovernorId(parts[2], out var gid) => new PlayerResource(gid, PlayerIdType.GovernorId),
                    "uid" when IsDigits(parts[2], 1, 20) => new PlayerResource(parts[2], PlayerIdType.Uid),
                    _ => null,
                };
            case "players" when parts.Length == 2:
                var ids = parts[1].Split(',');
                if (ids.Length is < 1 or > IdParsing.MaxCompareIds)
                    return null;
                foreach (var id in ids)
                {
                    if (!IdParsing.TryParseGovernorId(id, out _))
                        return null;
                }

                return new PlayersBatchResource(ids);
            case "alliance":
                // The tag is everything after the second colon, so a tag containing ':' still parses.
                var a = key.Split(':', 3);
                return a.Length == 3 && TryKid(a[1], out var akid) && IdParsing.TryParseAllianceTag(a[2], out var tag)
                    ? new AllianceResource(akid, tag)
                    : null;
            case "alliancefull":
                var f = key.Split(':', 3);
                return f.Length == 3 && TryKid(f[1], out var fkid) && IdParsing.TryParseAllianceTag(f[2], out var ftag)
                    ? new AllianceMembersResource(fkid, ftag)
                    : null;
            case "kingdom" when parts.Length == 2:
                return TryKid(parts[1], out var kid) ? new KingdomResource(kid) : null;
            case "ranks" when parts.Length == 3:
                return TryKid(parts[1], out var rkid) && LeaderboardCatalog.All.Any(b => b.Slug == parts[2])
                    ? new RanksResource(rkid, parts[2])
                    : null;
            case "events" when parts.Length == 2:
                return TryKid(parts[1], out var ekid) ? new EventsResource(ekid) : null;
            case "kvk" when parts.Length == 2:
                return TryKid(parts[1], out var vkid) ? new KvkResource(vkid) : null;
            case "kvkscores" when parts.Length == 2:
                return TryKid(parts[1], out var skid) ? new KvkScoresResource(skid) : null;
            case "kvkmatchups" when parts.Length == 1:
                return new KvkMatchupsResource();
            case "kingdoms" when parts.Length == 3:
                return
                    TryInt(parts[1], KingdomsPageResource.MaxPage, out var page)
                    && TryInt(parts[2], KingdomsPageResource.MaxSize, out var size)
                    ? new KingdomsPageResource(page, size)
                    : null;
            case "transfers" when parts.Length == 1:
                return new TransfersResource();
            case "transfergroup" when parts.Length == 3:
                return IsMonth(parts[1]) && TryInt(parts[2], TransferGroupResource.MaxGroup, out var group)
                    ? new TransferGroupResource(parts[1], group)
                    : null;
            case "kingdomtransfers" when parts.Length == 3:
                return TryKid(parts[1], out var tkid) && IsMonth(parts[2]) ? new KingdomTransfersResource(tkid, parts[2]) : null;
            default:
                return null;
        }
    }

    private static bool TryKid(string s, out int kid) => IdParsing.TryParseKingdomId(s, out kid);

    private static bool TryInt(string s, int max, out int value) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 1 && value <= max;

    /// <summary>Exactly <c>yyyy-MM</c>. The API also takes names and <c>latest</c>, which are no key of one month.</summary>
    private static bool IsMonth(string s) =>
        DateOnly.TryParseExact(s, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static bool IsDigits(string s, int min, int max) => s.Length >= min && s.Length <= max && s.All(char.IsAsciiDigit);
}

public sealed record PlayerResource(string Id, PlayerIdType IdType) : MightPulseResource
{
    public override string Key => $"player:{(IdType == PlayerIdType.Uid ? "uid" : "governor")}:{Id}";

    public override bool HasFreeFollowUp => true;
}

public sealed record PlayersBatchResource(IReadOnlyList<string> Ids) : MightPulseResource
{
    public override string Key => "players:" + string.Join(',', Ids.Order(StringComparer.Ordinal));

    public override bool HasFreeFollowUp => true;
}

public sealed record AllianceResource(int Kid, string Tag) : MightPulseResource
{
    public override string Key => $"alliance:{Kid.ToString(CultureInfo.InvariantCulture)}:{Tag}";

    public override bool HasFreeFollowUp => true;
}

/// <summary>
/// An alliance with every member's full details in one call (include=info,members_full). Transient: the crawler
/// stores it as the alliance's roster copy plus one copy per player (<see cref="AllianceMembers"/>). MightPulse charges one request
/// per member and the rest of the account's minute.
/// </summary>
public sealed record AllianceMembersResource(int Kid, string Tag) : MightPulseResource
{
    public override string Key => $"alliancefull:{Kid.ToString(CultureInfo.InvariantCulture)}:{Tag}";

    public override bool Transient => true;
}

/// <summary>A kingdom, always fetched with its boards.</summary>
public sealed record KingdomResource(int Kid) : MightPulseResource
{
    public override string Key => $"kingdom:{Kid.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record RanksResource(int Kid, string Board) : MightPulseResource
{
    public override string Key => $"ranks:{Kid.ToString(CultureInfo.InvariantCulture)}:{Board}";
}

public sealed record EventsResource(int Kid) : MightPulseResource
{
    public override string Key => $"events:{Kid.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record KvkResource(int Kid) : MightPulseResource
{
    public override string Key => $"kvk:{Kid.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record KvkScoresResource(int Kid) : MightPulseResource
{
    public override string Key => $"kvkscores:{Kid.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record KvkMatchupsResource : MightPulseResource
{
    public override string Key => "kvkmatchups";
}

public sealed record KingdomsPageResource(int Page, int Size) : MightPulseResource
{
    public const int MaxPage = 10_000;

    /// <summary>The largest page the API gives.</summary>
    public const int MaxSize = 96;

    public override string Key => $"kingdoms:{Page.ToString(CultureInfo.InvariantCulture)}:{Size.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>The recorded transfers and their groups. Transient: the transfers feature stores what it needs in its own tables.</summary>
public sealed record TransfersResource : MightPulseResource
{
    public override string Key => "transfers";

    public override bool Transient => true;
}

/// <summary>Everyone who moved in one group of one transfer. Transient: up to 3 MB, stored as rows by the transfers feature.</summary>
public sealed record TransferGroupResource(string Month, int Group) : MightPulseResource
{
    public const int MaxGroup = 9999;

    public override string Key => $"transfergroup:{Month}:{Group.ToString(CultureInfo.InvariantCulture)}";

    public override bool Transient => true;
}

/// <summary>Who moved into and out of one kingdom in one transfer. Transient, as the group read.</summary>
public sealed record KingdomTransfersResource(int Kid, string Month) : MightPulseResource
{
    public override string Key => $"kingdomtransfers:{Kid.ToString(CultureInfo.InvariantCulture)}:{Month}";

    public override bool Transient => true;
}
