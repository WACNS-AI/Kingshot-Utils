using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// What a call will cost, from the planner's cost settings (<c>quota.cost.&lt;kind&gt;</c>), so the key pool and the crawler count
/// requests the way MightPulse bills them: a list of players one per ID, an alliance with all its members one per member and the
/// rest of the minute, everything else one.
/// </summary>
public sealed record RequestCosts(bool PlayersPerId, bool MembersPerMember)
{
    /// <summary>Reserved for an alliance with all its members before the answer says how many there are (a full alliance).</summary>
    public const int AssumedMembers = 100;

    /// <summary>The billing the API documents, used until the settings are available.</summary>
    public static readonly RequestCosts Default = Read(kind => QuotaKinds.All.First(k => k.Kind == kind).DefaultMode);

    /// <summary>From the settings already in memory; never waits on the database.</summary>
    public static RequestCosts Current(ISettings? settings) =>
        settings is null ? Default : Read(kind => settings.Current(QuotaSettings.Cost(kind)));

    public static async Task<RequestCosts> GetAsync(ISettings? settings, CancellationToken ct) =>
        settings is null
            ? Default
            : new RequestCosts(
                await settings.GetAsync(QuotaSettings.Cost("players"), ct).ConfigureAwait(false) != CostMode.PerCall,
                await settings.GetAsync(QuotaSettings.Cost("alliancefull"), ct).ConfigureAwait(false) != CostMode.PerCall
            );

    public RequestCost Of(MightPulseResource resource) =>
        resource switch
        {
            PlayersBatchResource batch when PlayersPerId => new RequestCost(Math.Max(1, batch.Ids.Count)),
            AllianceMembersResource when MembersPerMember => new RequestCost(AssumedMembers, UsesUpMinute: true),
            _ => RequestCost.One,
        };

    private static RequestCosts Read(Func<string, string> mode) =>
        new(mode("players") != CostMode.PerCall, mode("alliancefull") != CostMode.PerCall);
}
