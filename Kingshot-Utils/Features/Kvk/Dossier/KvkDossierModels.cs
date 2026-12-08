using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Sensitive;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>Who grows faster over the growth window, or <see cref="Unknown"/> when either side has too little stored history.</summary>
public enum GrowthCall
{
    Unknown,
    TheyFaster,
    WeFaster,
    Similar,
}

/// <summary>
/// The growth section: each side's change in percent over <see cref="Days"/> (the real window the stored points allow, which may be shorter than
/// the setting), the call, and the points the chart draws. <see cref="StoredDays"/> is the number of days both kingdoms have a stored value in that interval.
/// </summary>
public sealed record DossierGrowthVm(
    double? UsPct,
    double? ThemPct,
    int Days,
    GrowthCall Call,
    int StoredDays,
    IReadOnlyList<Point> Us,
    IReadOnlyList<Point> Them,
    DateOnly? AsOf
)
{
    public static DossierGrowthVm Empty { get; } = new(null, null, 0, GrowthCall.Unknown, 0, [], [], null);
}

/// <summary>One row of "Top alliances". <see cref="Share"/> is 0..1 of the kingdom's power; <see cref="GrowthPct"/> is over the growth window.</summary>
public sealed record DossierAllianceVm(
    int Rank,
    long? Aid,
    string Tag,
    string? Name,
    long Power,
    int? Members,
    double? Share,
    double? GrowthPct,
    int? KillsRank
);

/// <summary>What the shield column shows for one player. Only built when the visitor holds the shield grant.</summary>
public enum ShieldChip
{
    Unknown,
    Active,
    Maybe,
    Burning,
    None,
    NoneOld,
}

/// <summary>
/// One player of the opponent's power board as the dossier sees it. <see cref="Hidden"/> is an opted-out player on a surface that masks:
/// no name and no link, rank and power kept. <see cref="Shield"/> is null when the visitor has no shield grant (the field is never filled
/// then) or when no stored copy of the player exists; <see cref="CopyTime"/> is when that copy was current.
/// </summary>
public sealed record DossierPlayer(
    int Rank,
    long? Uid,
    string? GovernorId,
    string? Name,
    string? Tag,
    long Power,
    int? TcLevel,
    bool Hidden,
    ShieldState? Shield = null,
    DateTimeOffset? CopyTime = null
);

/// <summary>A player row with its shield chip worked out for the view (<see cref="Chip"/> null when the column is not shown).</summary>
public sealed record DossierPlayerVm(DossierPlayer Player, ShieldChip? Chip);

/// <summary>A top-N share of the kingdom's power (0..1).</summary>
public sealed record DossierShare(int Top, double Share);

/// <summary>One town-centre division: its label ("25–29"), how many stored players are in it.</summary>
public sealed record DossierDivision(string Label, int Count);

/// <summary>One town-centre level and how many stored players have it.</summary>
public sealed record DossierLevelCount(int Level, int Count);

/// <summary>
/// One kingdom's composition: power concentration (<see cref="Concentration"/>, one share per cut-off), alliance spread (the top
/// <see cref="SpreadTop"/> alliances' share), and the town-centre divisions and commonest levels among the players we track, with the coverage
/// line's two numbers (<see cref="Counted"/> of <see cref="Total"/>).
/// </summary>
public sealed record DossierCompositionVm(
    int Kid,
    IReadOnlyList<DossierShare> Concentration,
    int SpreadTop,
    double? Spread,
    IReadOnlyList<DossierDivision> Divisions,
    IReadOnlyList<DossierLevelCount> Levels,
    int Counted,
    long? Total
)
{
    public bool IsEmpty => Concentration.Count == 0 && Spread is null && Counted == 0;
}

/// <summary>The who-to-hit rules, all from settings (spec S5 4.3.1).</summary>
public sealed record TargetRules(int Pool, long MinPower, int MaxAgeMinutes, int Shown, bool ShowBurning);

/// <summary>Confirmed targets (ranked, at most the shown limit) and the unconfirmed ones (copy too old or missing, never ranked).</summary>
public sealed record KvkTargetsResult(IReadOnlyList<DossierPlayer> Confirmed, IReadOnlyList<DossierPlayer> Unconfirmed, int MaxAgeMinutes)
{
    public static KvkTargetsResult Empty(int maxAgeMinutes) => new([], [], maxAgeMinutes);
}

/// <summary>
/// The dossier page model. <see cref="Matchup"/> is the war room's model (it carries the head-to-head); null when the matchup call failed.
/// <see cref="ShieldShown"/> is the visitor's shield grant: when false, no shield field is in this model at all. <see cref="TargetsGate"/> is the
/// gate of <c>kvk.shield-status</c> for the locked panel (Allowed when the list is shown, Hidden when no panel is drawn).
/// </summary>
public sealed record KvkDossierVm
{
    public int Kid { get; init; }
    public string? Name { get; init; }
    public int? OpponentKid { get; init; }
    public string? OpponentName { get; init; }
    public int? Season { get; init; }
    public string? Stage { get; init; }
    public bool Bye { get; init; }
    public int? OpponentPowerRank { get; init; }

    /// <summary>When the opponent's kingdom copy was current; null when it is not loaded.</summary>
    public DateTimeOffset? OpponentAsOf { get; init; }

    /// <summary>The opponent's kingdom copy is loaded (its boards are what the alliance and player sections read).</summary>
    public bool OpponentLoaded { get; init; }

    public KvkVm? Matchup { get; init; }
    public DossierGrowthVm Growth { get; init; } = DossierGrowthVm.Empty;
    public IReadOnlyList<DossierAllianceVm> Alliances { get; init; } = [];
    public IReadOnlyList<DossierPlayerVm> Players { get; init; } = [];
    public bool ShieldShown { get; init; }
    public DossierCompositionVm? UsComposition { get; init; }
    public DossierCompositionVm? ThemComposition { get; init; }
    public KvkTargetsResult? Targets { get; init; }
    public FeatureGate TargetsGate { get; init; } = new FeatureGate.Hidden();

    /// <summary>The oldest stored player copy among the who-to-hit pool, for the "as of" note.</summary>
    public DateTimeOffset? TargetsAsOf { get; init; }
}

/// <summary>View model of <c>/kvk/{kid}/opponent</c>: the matchup's result and the dossier, plus the season facts for the empty state.</summary>
public sealed record KvkDossierPageVm(int Kid, KvkDossierResult Result, KvkEmptyFacts? Empty) : Kingshot_Utils.Features.Entry.IRememberVisit
{
    public int? RememberKid => Result.Dossier is null ? null : Kid;
    public (int Kid, string Tag)? RememberAlliance => null;
}
