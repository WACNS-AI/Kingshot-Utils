namespace Kingshot_Utils.MightPulse;

[Flags]
public enum PlayerIncludes
{
    Base = 1,
    Heroes = 2,
    Ranks = 4,
    GovGear = 8,
    Troops = 16,
    All = 15,

    /// <summary>Everything including the troop tiers. Used only while <c>api.include_troops</c> is on; <see cref="All"/> stays the wire form that is recorded.</summary>
    AllWithTroops = 31,
}

[Flags]
public enum AllianceIncludes
{
    Info = 1,
    Roster = 2,
    MembersBase = 4,
    MembersFull = 8,
}

public enum PlayerIdType
{
    GovernorId,
    Uid,
}

public static class IncludesExtensions
{
    public static string ToQueryValue(this PlayerIncludes value)
    {
        var parts = new List<string>();
        if (value.HasFlag(PlayerIncludes.Base))
            parts.Add("base");
        if (value.HasFlag(PlayerIncludes.Heroes))
            parts.Add("heroes");
        if (value.HasFlag(PlayerIncludes.Ranks))
            parts.Add("ranks");
        if (value.HasFlag(PlayerIncludes.GovGear))
            parts.Add("gov_gear");
        if (value.HasFlag(PlayerIncludes.Troops))
            parts.Add("troops");
        return string.Join(',', parts);
    }

    public static string ToQueryValue(this AllianceIncludes value)
    {
        var parts = new List<string>();
        if (value.HasFlag(AllianceIncludes.Info))
            parts.Add("info");
        if (value.HasFlag(AllianceIncludes.Roster))
            parts.Add("roster");
        if (value.HasFlag(AllianceIncludes.MembersBase))
            parts.Add("members_base");
        if (value.HasFlag(AllianceIncludes.MembersFull))
            parts.Add("members_full");
        return string.Join(',', parts);
    }

    public static string ToQueryValue(this PlayerIdType value) =>
        value switch
        {
            PlayerIdType.GovernorId => "governor_id",
            PlayerIdType.Uid => "uid",
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        };
}
