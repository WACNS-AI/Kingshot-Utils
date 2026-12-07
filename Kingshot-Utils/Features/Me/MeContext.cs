namespace Kingshot_Utils.Features.Me;

public enum VerificationLevel
{
    None = 0,
    Linked = 1,
    Verified = 2,
}

public enum AllianceRole
{
    Unknown = 0,
    R1 = 1,
    R2 = 2,
    R3 = 3,
    R4 = 4,
    R5 = 5,
}

public enum MeVisitor
{
    Anonymous,
    User,
    Owner,
}

/// <summary>The linked player as the site knows it. Name, kingdom and the rest come from the stored copy only; an opted-out player has none of them.</summary>
public sealed record MeGovernor(
    string GovernorId,
    long? Uid,
    string? Nickname,
    string? AvatarUrl,
    int? Kid,
    long? Power,
    int? TownCenterLevel,
    bool OptedOut,
    DateTimeOffset? DataTime
);

public sealed record MeAlliance(long? Aid, int Kid, string? Tag, string? Name);

/// <param name="Kid">The kingdom pages treat as home.</param>
/// <param name="OwnKid">From the linked player's stored copy.</param>
/// <param name="Personal">The user chose it (<c>UserHomeStore</c>).</param>
/// <param name="MovedSinceChosen">The player's own kingdom differs from the personal choice.</param>
public sealed record MeKingdom(int Kid, int? OwnKid, bool Personal, bool MovedSinceChosen);

/// <summary>Who this request is, in one value. Built by <see cref="IMeAccessor"/>; views and controllers never query the stores themselves.</summary>
public sealed record MeContext(
    MeVisitor Visitor,
    long? UserId,
    string? DisplayName,
    string? AvatarUrl,
    VerificationLevel Level,
    string? VerificationMethod,
    MeGovernor? Governor,
    IReadOnlyList<MeGovernor> Governors,
    MeKingdom? Kingdom,
    MeAlliance? Alliance,
    AllianceRole Role,
    string Culture,
    string TimeZoneId,
    bool DataStale
)
{
    /// <summary>For jobs and tests: anonymous, nothing linked, English, the default time zone (UTC).</summary>
    public static MeContext Anonymous { get; } = AnonymousFor("en", "UTC");

    public static MeContext AnonymousFor(string culture, string timeZoneId, MeKingdom? kingdom = null) =>
        new(
            MeVisitor.Anonymous,
            null,
            null,
            null,
            VerificationLevel.None,
            null,
            null,
            [],
            kingdom,
            null,
            AllianceRole.Unknown,
            culture,
            timeZoneId,
            false
        );

    public bool IsSignedIn => Visitor != MeVisitor.Anonymous;
}

public interface IMeAccessor
{
    /// <summary>The context of this request. Memoized per request; makes no MightPulse call.</summary>
    Task<MeContext> GetAsync(CancellationToken ct = default);

    /// <summary>The context of a given account (not the request's visitor), from the same stores and the same builder; for services that are handed a user ID. Not memoized.</summary>
    Task<MeContext> ForUserAsync(long userId, CancellationToken ct = default);

    /// <summary>Verified, and by a method listed in <c>me.officer_methods</c> (a screenshot alone is not strong).</summary>
    bool IsStrong(MeContext me);

    /// <summary>Strong, and the role is at least <c>me.officer_min_rank</c>.</summary>
    bool IsOfficer(MeContext me);

    /// <summary>Officer, and a member of alliance <paramref name="aid"/>.</summary>
    bool IsOfficerOf(MeContext me, long aid);
}

/// <summary>What sign-up forms, Bear Hunt "my results", Advisor and compare "add me" prefill from.</summary>
public sealed record MePrefill(string? GovernorId, string? Nickname, int? Kid, string? AllianceTag)
{
    public static MePrefill Empty { get; } = new(null, null, null, null);

    public static MePrefill For(MeContext me) =>
        me.Governor is not { } g
            ? Empty
            : new MePrefill(g.GovernorId, g.OptedOut ? null : g.Nickname, g.OptedOut ? null : g.Kid, g.OptedOut ? null : me.Alliance?.Tag);
}

/// <summary>The slim form of Me the shell shows in the header and nav (name, avatar, level, alliance tag).</summary>
public sealed record MeChip(string? DisplayName, string? AvatarUrl, VerificationLevel Level, string? Tag, bool SignedIn)
{
    public static MeChip For(MeContext me) =>
        new(me.DisplayName, me.AvatarUrl, me.Level, me.Governor?.OptedOut == true ? null : me.Alliance?.Tag, me.IsSignedIn);
}
