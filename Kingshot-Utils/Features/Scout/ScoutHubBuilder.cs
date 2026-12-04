using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Players;

namespace Kingshot_Utils.Features.Scout;

/// <summary>
/// Builds the hub for a request. Players and alliances are listed only while their lookup is on (a hidden lookup
/// drops its switch); kingdoms is always listed. Makes no game-data call.
/// </summary>
public sealed class ScoutHubBuilder(IAccessService access, HomeKingdomResolver homes)
{
    public async Task<ScoutHubVm> BuildAsync(
        string? type,
        PlayersIndexVm? players = null,
        AlliancesIndexVm? alliances = null,
        string? goValue = null,
        bool goInvalid = false,
        bool openCompare = false,
        CancellationToken ct = default
    )
    {
        var visible = new List<string>(3);
        if (await access.GateAsync("player.lookup", ct) is not FeatureGate.Hidden)
            visible.Add("players");
        if (await access.GateAsync("alliance.lookup", ct) is not FeatureGate.Hidden)
            visible.Add("alliances");
        visible.Add("kingdoms");

        // A compare is offered only while its lookup is visible and its compare gate is not Hidden.
        var comparePlayers = visible.Contains("players") && await access.GateAsync("player.compare", ct) is not FeatureGate.Hidden;
        var compareAlliances = visible.Contains("alliances") && await access.GateAsync("alliance.compare", ct) is not FeatureGate.Hidden;

        return new ScoutHubVm(
            ScoutHub.ResolveType(type, visible),
            visible,
            players ?? new PlayersIndexVm(),
            alliances ?? new AlliancesIndexVm(),
            goValue,
            goInvalid,
            await homes.ResolveAsync(ct),
            comparePlayers,
            compareAlliances,
            openCompare
        );
    }
}
