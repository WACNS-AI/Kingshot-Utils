using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Me;

namespace Kingshot_Utils.Features.Eligibility;

/// <summary>Raised after an eligibility rule row was saved; the rule cache drops on it.</summary>
public sealed record EligibilityRuleChanged(string ActionKey, DateTime OccurredUtc) : IDomainEvent;

/// <summary>One row of <c>eligibility_rules</c>. <see cref="LegacyScope"/>: scope and alliances still follow the old site setting.</summary>
public sealed record EligibilityRule(
    string ActionKey,
    bool Enabled,
    string MinLevel,
    bool OwnOnly,
    string OtherMinLevel,
    string Scope,
    int? MinRole,
    string OnUnknown,
    string? ScopeAlliances,
    bool LegacyScope,
    DateTime UpdatedUtc
)
{
    public const string Anyone = "anyone", HomeKingdom = "home-kingdom", HomeAlliances = "home-alliances", MyKingdom = "my-kingdom", MyAlliance = "my-alliance";
    public const string Allow = "allow", Deny = "deny";
    public const int AlliancesMaxLength = 400;

    public static readonly IReadOnlyList<string> Levels = ["none", "linked", "verified"];
    public static readonly IReadOnlyList<string> Scopes = [Anyone, HomeKingdom, HomeAlliances, MyKingdom, MyAlliance];
    public static readonly IReadOnlyList<string> Unknowns = [Allow, Deny];

    public static VerificationLevel LevelOf(string? text) =>
        text switch
        {
            "verified" => VerificationLevel.Verified,
            "linked" => VerificationLevel.Linked,
            _ => VerificationLevel.None,
        };

    public VerificationLevel Min => LevelOf(MinLevel);

    public VerificationLevel OtherMin => LevelOf(OtherMinLevel);

    public bool DenyUnknown => string.Equals(OnUnknown, Deny, StringComparison.Ordinal);

    /// <summary>The extra alliance tags of a <c>home-alliances</c> scope (comma separated in storage).</summary>
    public IReadOnlyList<string> AllianceTags =>
        (ScopeAlliances ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>The first problem with this row as an admin-form error code, or null when it can be saved.</summary>
    public string? Problem() =>
        !Levels.Contains(MinLevel) ? "MinLevel"
        : !Levels.Contains(OtherMinLevel) ? "OtherMinLevel"
        : !Scopes.Contains(Scope) ? "Scope"
        : MinRole is < 1 or > 5 ? "MinRole"
        : !Unknowns.Contains(OnUnknown) ? "OnUnknown"
        : (ScopeAlliances?.Length ?? 0) > AlliancesMaxLength ? "Alliances"
        : null;
}
