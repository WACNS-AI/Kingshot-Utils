using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>When a player opts out, their stored moves go: by governor id and, when one is on record, by uid.</summary>
public sealed class TransferOptOutHandler(TransferStore transfers) : IDomainEventHandler<PlayerOptedOut>
{
    public Task HandleAsync(PlayerOptedOut e, CancellationToken ct) => transfers.DeleteForPlayerAsync(Id(e.GovernorId), Id(e.Uid), ct);

    private static long? Id(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
}
