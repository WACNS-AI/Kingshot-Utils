using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// The boards grouped for the kingdom page. The groups come from the <c>kingdom.board_groups</c> setting; a board that is in
/// no group falls into an automatic "Other" group at the end, so every board shows.
/// </summary>
public static class BoardGroups
{
    /// <param name="TitleKey">Resource key of the group title.</param>
    /// <param name="Tile">Icon tile colour.</param>
    public sealed record Group(string Id, string TitleKey, string Tile, bool OpenByDefault, IReadOnlyList<string> Slugs);

    public const string OtherId = "other";
    public const string OtherTitleKey = "Scout.Kingdom.Group.OtherBoards";

    private sealed record Row(string? Id, string? TitleKey, string? Tile, bool Open, string[]? Slugs);

    /// <summary>The groups as the setting's default JSON gives them.</summary>
    public static IReadOnlyList<Group> All => Resolve(KingdomSettings.BoardGroups.DefaultOf());

    /// <summary>The configured groups in order, then "Other" when some board is in none of them. Unreadable JSON gives the default groups.</summary>
    public static IReadOnlyList<Group> Resolve(JsonElement json)
    {
        var groups = Parse(json) ?? Parse(KingdomSettings.BoardGroups.DefaultOf()) ?? [];
        var placed = groups.SelectMany(g => g.Slugs).ToHashSet(StringComparer.Ordinal);
        var rest = LeaderboardCatalog.All.Select(b => b.Slug).Where(s => !placed.Contains(s)).ToList();
        return rest.Count == 0 ? groups : [.. groups, new Group(OtherId, OtherTitleKey, "gold", false, rest)];
    }

    /// <summary>The first problem with a board-groups value (a resource key), or null. Slugs must be boards that exist; none may repeat.</summary>
    public static string? Check(JsonElement json)
    {
        var groups = Parse(json);
        if (groups is null || groups.Count == 0)
            return "Settings.Error.BoardGroups";
        var known = LeaderboardCatalog.All.Select(b => b.Slug).ToHashSet(StringComparer.Ordinal);
        var slugs = groups.SelectMany(g => g.Slugs).ToList();
        if (slugs.Any(s => !known.Contains(s)) || slugs.Distinct(StringComparer.Ordinal).Count() != slugs.Count)
            return "Settings.Error.BoardGroups";
        return groups.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count() == groups.Count && groups.All(g => g.Id != OtherId)
            ? null
            : "Settings.Error.BoardGroups";
    }

    private static List<Group>? Parse(JsonElement json)
    {
        try
        {
            var rows = json.Deserialize<Row[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (rows is null || rows.Any(r => r is null || string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.TitleKey) || r.Slugs is not { Length: > 0 } || r.Slugs.Any(string.IsNullOrWhiteSpace)))
                return null;
            return rows.Select(r => new Group(r.Id!, r.TitleKey!, string.IsNullOrWhiteSpace(r.Tile) ? "gold" : r.Tile, r.Open, r.Slugs!)).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
