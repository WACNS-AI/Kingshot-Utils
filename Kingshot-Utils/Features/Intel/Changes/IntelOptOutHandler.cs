using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// When a player opts out, every change event about them goes: the ones about the player and the alliance events that name them as the member.
/// Troops and every user's target on the player go too (by governor id, so a player with no uid on record is still removed from the lists).
/// (Later S4 PRs add their own stores here: board captures.) An opt-out with no uid on record cannot be matched to events,
/// which hold uids only; the feed's privacy check and the detector's removal-list check still cover the new ones.
/// </summary>
public sealed class IntelOptOutHandler(ChangeStore changes, Troops.TroopStore? troops = null, TargetStore? targets = null) : IDomainEventHandler<PlayerOptedOut>
{
    public async Task HandleAsync(PlayerOptedOut e, CancellationToken ct)
    {
        long? known = null;
        if (long.TryParse(e.Uid, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var uid) && uid > 0)
        {
            known = uid;
            await changes.DeleteForPlayerAsync(uid, ct).ConfigureAwait(false);
            if (troops is not null)
                await troops.DeleteForPlayerAsync(uid, ct).ConfigureAwait(false);
        }

        if (targets is not null)
            await targets.DeleteForPlayerAsync(e.GovernorId, known, ct).ConfigureAwait(false);
    }
}
