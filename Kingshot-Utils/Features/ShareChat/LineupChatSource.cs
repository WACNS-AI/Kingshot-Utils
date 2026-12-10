using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Privacy;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>
/// A published lineup, by its event code: the placed players of each team, in row order with the captain first. Opted-out players
/// are left out. An unpublished lineup has nothing to copy. The message links to the lineup page.
/// </summary>
[ListsPlayers(PrivacySurface.Roster)]
public sealed class LineupChatSource(
    EventStore events,
    EventTypeStore types,
    LineupService lineup,
    SignupService signups,
    IPlayerPrivacy privacy,
    IStringLocalizer<SharedResource> l
) : IChatShareSource
{
    public string Kind => "lineup";

    public string FeatureKey => EventFeatures.Signups;

    public async Task<ChatDoc?> BuildAsync(string key, ChatContext context, CancellationToken ct)
    {
        var ev = await events.GetByCodeAsync(key, ct);
        // The same rule as the lineup page: a cancelled event, an unpublished lineup or a type without teams has nothing to copy.
        if (ev is null || ev.Cancelled || ev.LineupPublishedUtc is null)
            return null;
        var type = await types.GetAsync(ev.TypeId, ct);
        if (type is null || !type.HasTeams)
            return null;

        var visible = new List<LineupSlot>();
        foreach (var slot in await lineup.PlacedAsync(ev.Id, type, ct))
        {
            if (!await privacy.IsOptedOutAsync(PlayerRef.OfGovernor(slot.GovernorId), ct))
                visible.Add(slot);
        }

        var names = (await signups.ListAllAsync(ev.Id, ct))
            .GroupBy(signup => signup.GovernorId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => string.IsNullOrWhiteSpace(group.First().Nickname) ? group.Key : group.First().Nickname!,
                StringComparer.Ordinal
            );

        var blocks = new List<ChatBlock> { new(ChatBlockKind.TimeLine, null, []) { AtUtc = ev.StartsUtc } };
        foreach (var team in visible.GroupBy(slot => slot.Team).OrderBy(group => group.Key))
        {
            var lines = team.OrderByDescending(slot => slot.Captain)
                .ThenBy(slot => slot.Row)
                .Select(slot =>
                    (names.GetValueOrDefault(slot.GovernorId) ?? slot.GovernorId)
                    + (slot.Captain ? " " + l["ChatShare.Lineup.Captain"].Value : string.Empty)
                )
                .ToList();
            blocks.Add(new ChatBlock(ChatBlockKind.List, l["ChatShare.Lineup.Team", team.Key].Value, lines));
        }

        if (visible.Count == 0)
            blocks.Add(new ChatBlock(ChatBlockKind.Text, null, [l["ChatShare.Lineup.Empty"].Value]));

        var url = $"{context.BaseUrl.TrimEnd('/')}/sign-ups/{Uri.EscapeDataString(ev.Code)}/lineup";
        return new ChatDoc(TypeName(type, context.CultureName), blocks, url);
    }

    /// <summary>The event type's name in the reader's language, else its slug.</summary>
    private static string TypeName(EventType type, string cultureName)
    {
        var language = cultureName.Split('-')[0];
        return type.Names.TryGetValue(language, out var name) && !string.IsNullOrWhiteSpace(name) ? name : type.Slug;
    }
}
