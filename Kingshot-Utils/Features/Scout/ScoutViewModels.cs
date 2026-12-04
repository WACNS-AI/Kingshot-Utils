using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Players;

namespace Kingshot_Utils.Features.Scout;

/// <summary>
/// The /scout hub: one page that finds players, alliances or kingdoms. <see cref="Type"/> is the chosen one;
/// <see cref="Types"/> are the ones the visitor may use, in menu order.
/// </summary>
public sealed record ScoutHubVm(
    string Type,
    IReadOnlyList<string> Types,
    PlayersIndexVm Players,
    AlliancesIndexVm Alliances,
    string? GoValue,
    bool GoInvalid,
    HomeChoice? Home,
    bool ComparePlayers = false,
    bool CompareAlliances = false,
    bool OpenCompare = false
);

public static class ScoutHub
{
    /// <summary>The requested type when it is visible, otherwise the first visible one.</summary>
    public static string ResolveType(string? requested, IReadOnlyList<string> visible) =>
        requested is not null && visible.Contains(requested) ? requested : visible[0];
}
