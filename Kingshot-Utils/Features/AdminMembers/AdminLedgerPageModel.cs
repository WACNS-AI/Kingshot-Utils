using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>One feature in the switch-on ledger. <see cref="Accepted"/> holds the date the owner last accepted it, per language (a missing language is not accepted).</summary>
/// <param name="Parsed">Null when the stored audience cannot be read; the feature then behaves as owner only.</param>
public sealed record AdminLedgerRow(string Key, string Group, string Audience, FeatureAudience? Parsed, IReadOnlyDictionary<string, DateTime> Accepted)
{
    /// <summary>On means anyone at all may use it. Off is the one level that closes it for everybody, the owner included; an unreadable audience is owner only, which is on.</summary>
    public bool IsOn => Parsed is null || Parsed.Level != AudienceLevel.Off;

    public bool AcceptedInAll => FeatureAcceptanceStore.Languages.All(Accepted.ContainsKey);

    /// <summary>The Q1 index's "Live and accepted": switched on and accepted in every language.</summary>
    public bool LiveAndAccepted => IsOn && AcceptedInAll;
}

/// <param name="Filter">all, live (live and accepted), waiting (on but not accepted in every language) or off.</param>
public sealed record AdminLedgerPageModel(IReadOnlyList<AdminLedgerRow> Rows, string Filter, string? Done, string? Error)
{
    public static readonly string[] Filters = ["all", "live", "waiting", "off"];

    public int OnCount => Rows.Count(r => r.IsOn);
    public int LiveAndAcceptedCount => Rows.Count(r => r.LiveAndAccepted);
    public int WaitingCount => Rows.Count(r => r.IsOn && !r.AcceptedInAll);
    public int OffCount => Rows.Count(r => !r.IsOn);

    public IEnumerable<AdminLedgerRow> Shown =>
        Filter switch
        {
            "live" => Rows.Where(r => r.LiveAndAccepted),
            "waiting" => Rows.Where(r => r.IsOn && !r.AcceptedInAll),
            "off" => Rows.Where(r => !r.IsOn),
            _ => Rows,
        };
}
