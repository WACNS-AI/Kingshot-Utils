using System.Text.Json;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Eligibility;

/// <summary>
/// What the site already knows about a governor, from the stored copy only (no MightPulse call): kingdom, alliance ID and tag, and
/// whether the player opted out. Null means "not known" (no usable copy), which the rule's <c>on_unknown</c> then decides.
/// </summary>
public sealed class GovernorFactsReader(StoredResourceStore stored, PlayerRemovals removals, ILogger<GovernorFactsReader>? logger = null)
{
    public static GovernorFacts From(PlayerDto player) =>
        new(
            true,
            player.Kid is > 0 and <= int.MaxValue ? (int)player.Kid : null,
            player.Alliance?.Aid,
            string.IsNullOrWhiteSpace(player.Alliance?.Abbr) ? null : player.Alliance.Abbr.Trim(),
            false
        );

    public static GovernorFacts OptedOutFacts { get; } = new(true, null, null, null, true);

    /// <summary>The stored copy of the player as a <see cref="PlayerDto"/>, or null when there is none (or the player opted out).</summary>
    public async Task<PlayerDto?> ReadPlayerAsync(string governorId, CancellationToken ct = default)
    {
        var copy = await stored.GetAsync(MeAccessor.PlayerKeyPrefix + governorId, ct);
        if (copy is null || copy.Status != MightPulseStatus.Ok)
            return null;
        try
        {
            return JsonSerializer.Deserialize<PlayerDto>(copy.Json, MightPulseJson.Options);
        }
        catch (JsonException ex)
        {
            logger?.LogWarning(ex, "Stored player copy {Key} could not be read for eligibility", copy.Key);
            return null;
        }
    }

    public async Task<GovernorFacts?> ReadAsync(string governorId, CancellationToken ct = default)
    {
        if (await removals.IsRemovedAsync(governorId, null, ct))
            return OptedOutFacts;
        return await ReadPlayerAsync(governorId, ct) is { } dto ? From(dto) : null;
    }
}
