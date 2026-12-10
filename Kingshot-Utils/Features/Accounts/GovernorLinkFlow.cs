using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Accounts;

public enum LinkOutcome
{
    /// <summary>The ID is now the account's player and the game knows it (or a stored copy already did).</summary>
    Linked,

    /// <summary>The game could not be asked right now, so the ID was linked unchecked and tonight's refresh reads it.</summary>
    LinkedUnchecked,

    /// <summary>The game does not know this ID.</summary>
    NotFound,

    /// <summary>Another account holds this ID.</summary>
    HeldByOther,

    /// <summary>Not a governor ID.</summary>
    Invalid,
}

/// <summary>
/// The one way an account links its governor ID, used by Account and by Home's first run so the two cannot drift (S9 section 6.9). A stored copy of the player
/// proves the ID exists, so then no call is made; otherwise one interactive read of the base profile asks the game. Anything but "not found" links the ID
/// (the link proves nothing either way, and the nightly refresh reads it).
/// </summary>
public sealed class GovernorLinkFlow(GovernorLinkStore links, StoredResourceStore stored, IMightPulseClient api)
{
    public async Task<LinkOutcome> LinkAsync(long userId, string? governorId, CancellationToken ct = default)
    {
        if (!IdParsing.TryParseGovernorId(governorId, out var gid))
            return LinkOutcome.Invalid;

        if (await links.HolderOfAsync(gid, ct).ConfigureAwait(false) is { } holder && holder != userId)
            return LinkOutcome.HeldByOther;

        var unverified = false;
        if (!await stored.HasOkCopyAsync(MeAccessor.PlayerKeyPrefix + gid, ct).ConfigureAwait(false))
        {
            var result = await api.GetPlayerAsync(gid, PlayerIncludes.Base, ct: ct).ConfigureAwait(false);
            if (result.Status == MightPulseStatus.NotFound)
                return LinkOutcome.NotFound;
            unverified = result.Status is not (MightPulseStatus.Ok or MightPulseStatus.Pending);
        }

        return await links.LinkAsync(userId, gid, ct).ConfigureAwait(false) == GovernorLinkResult.Linked
            ? unverified ? LinkOutcome.LinkedUnchecked : LinkOutcome.Linked
            : LinkOutcome.HeldByOther;
    }
}
