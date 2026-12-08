using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Search;

/// <summary>One recent search, as shown. <paramref name="Kind"/> is player, alliance or kingdom; <paramref name="RefKey"/> a governor id, "kid/TAG" or a kingdom number.</summary>
public sealed record RecentSearch(string Kind, string RefKey, string Label)
{
    public string Href =>
        Kind switch
        {
            SearchKinds.RecentPlayer => "/players/" + RefKey,
            SearchKinds.RecentAlliance => "/alliances/" + string.Join('/', RefKey.Split('/', 2).Select(Uri.EscapeDataString)),
            _ => "/kingdoms/" + RefKey,
        };

    /// <summary>The alliance tag of an alliance recent (set in a [TAG] isolate), else null.</summary>
    public string? Tag => Kind == SearchKinds.RecentAlliance && RefKey.Split('/', 2) is [_, var tag] ? tag : null;
}

/// <summary>
/// What a signed-in visitor opened from the search (<c>user_recent_search</c>, S3 §6.2). The label is re-read from the index when written, never taken from the client.
/// A player that was removed since is dropped, and deleted, when the list is read (the opt-out check). Signed-out visitors keep the same list in the browser
/// (<c>kc.recents.v1</c>); <see cref="ResolveAsync"/> turns those references into rows with the same checks.
/// </summary>
[ListsPlayers(PrivacySurface.Search)]
public sealed class RecentSearches(IMySqlDb db, SearchIndex index, IPlayerPrivacy privacy, ISettings settings, TimeProvider time)
{
    private long _lastPrune;

    /// <summary>The reference as it is stored (digits; "kid/TAG"; a number), or null when it is not valid for the kind.</summary>
    public static string? Normalise(string? kind, string? refKey)
    {
        var text = (refKey ?? "").Trim();
        switch (kind)
        {
            case SearchKinds.RecentPlayer:
                return IdParsing.TryParseGovernorId(text, out var gid) ? gid : null;
            case SearchKinds.RecentKingdom:
                return IdParsing.TryParseKingdomId(text, out var kid) ? kid.ToString(CultureInfo.InvariantCulture) : null;
            case SearchKinds.RecentAlliance:
                var parts = text.Split('/', 2);
                return parts.Length == 2 && IdParsing.TryParseKingdomId(parts[0], out var ak) && IdParsing.TryParseAllianceTag(parts[1], out var tag)
                    ? ak.ToString(CultureInfo.InvariantCulture) + "/" + tag
                    : null;
            default:
                return null;
        }
    }

    public async Task<IReadOnlyList<RecentSearch>> ListAsync(long userId, CancellationToken ct)
    {
        var max = await settings.GetAsync(SearchSettings.RecentsMax, ct);
        if (max <= 0)
            return [];
        var rows = await db.QueryAsync<RecentRow>(
            "SELECT kind AS Kind, ref_key AS RefKey, label AS Label FROM user_recent_search WHERE user_id = @userId ORDER BY used_utc DESC LIMIT @max",
            new { userId, max },
            readOnly: true,
            ct: ct
        );
        var kept = new List<RecentSearch>();
        foreach (var r in rows)
        {
            if (r.Kind == SearchKinds.RecentPlayer && long.TryParse(r.RefKey, NumberStyles.None, CultureInfo.InvariantCulture, out var gid) && await privacy.IsOptedOutAsync(gid, (long?)null, ct))
            {
                await db.ExecuteAsync("DELETE FROM user_recent_search WHERE user_id = @userId AND kind = @Kind AND ref_key = @RefKey", new { userId, r.Kind, r.RefKey }, ct);
                continue;
            }

            kept.Add(new RecentSearch(r.Kind, r.RefKey, r.Label));
        }

        return kept;
    }

    /// <summary>
    /// The rows for references a signed-out visitor's browser sent (<c>kind:ref</c> each). Invalid references and removed players are left out; labels come from the index.
    /// </summary>
    public async Task<IReadOnlyList<RecentSearch>> ResolveAsync(IEnumerable<string> pairs, CancellationToken ct)
    {
        var max = await settings.GetAsync(SearchSettings.RecentsMax, ct);
        var rows = new List<RecentSearch>();
        foreach (var pair in pairs)
        {
            if (rows.Count >= max)
                break;
            var parts = pair.Split(':', 2);
            if (parts.Length != 2 || Normalise(parts[0], parts[1]) is not { } key || rows.Any(r => r.Kind == parts[0] && r.RefKey == key))
                continue;
            if (await LabelAsync(parts[0], key, ct) is { } label)
                rows.Add(new RecentSearch(parts[0], key, label));
        }

        return rows;
    }

    /// <summary>Stores that the visitor opened something. The label is read from the index. False when recents are off or the reference is not valid / not allowed.</summary>
    public async Task<bool> AddAsync(long userId, string? kind, string? refKey, CancellationToken ct)
    {
        var max = await settings.GetAsync(SearchSettings.RecentsMax, ct);
        if (max <= 0 || Normalise(kind, refKey) is not { } key || await LabelAsync(kind!, key, ct) is not { } label)
            return false;
        var now = time.GetUtcNow().UtcDateTime;
        await db.ExecuteAsync(
            """
            INSERT INTO user_recent_search (user_id, kind, ref_key, label, used_utc) VALUES (@userId, @kind, @key, @label, @now)
            ON DUPLICATE KEY UPDATE label = VALUES(label), used_utc = VALUES(used_utc)
            """,
            new
            {
                userId,
                kind,
                key,
                label,
                now,
            },
            ct
        );
        // Keep the newest `max`; the key is (user, kind, ref), so older rows beyond the limit are listed and removed.
        var extra = await db.QueryAsync<RecentRow>(
            "SELECT kind AS Kind, ref_key AS RefKey, label AS Label FROM user_recent_search WHERE user_id = @userId ORDER BY used_utc DESC LIMIT 1000 OFFSET @max",
            new { userId, max },
            ct: ct
        );
        foreach (var r in extra)
            await db.ExecuteAsync("DELETE FROM user_recent_search WHERE user_id = @userId AND kind = @Kind AND ref_key = @RefKey", new { userId, r.Kind, r.RefKey }, ct);
        await PruneAsync(ct);
        return true;
    }

    public Task RemoveAsync(long userId, string? kind, string? refKey, CancellationToken ct) =>
        Normalise(kind, refKey) is { } key
            ? db.ExecuteAsync("DELETE FROM user_recent_search WHERE user_id = @userId AND kind = @kind AND ref_key = @key", new { userId, kind, key }, ct)
            : Task.CompletedTask;

    public Task ClearAsync(long userId, CancellationToken ct) => db.ExecuteAsync("DELETE FROM user_recent_search WHERE user_id = @userId", new { userId }, ct);

    /// <summary>Rows older than <c>search.recents_retention_days</c> (0 keeps them) go, at most once an hour.</summary>
    private async Task PruneAsync(CancellationToken ct)
    {
        var days = await settings.GetAsync(SearchSettings.RecentsRetentionDays, ct);
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastPrune);
        if (days <= 0 || (last != 0 && now - last < 3_600_000) || Interlocked.CompareExchange(ref _lastPrune, now, last) != last)
            return;
        await db.ExecuteAsync("DELETE FROM user_recent_search WHERE used_utc < @cutoff", new { cutoff = time.GetUtcNow().UtcDateTime.AddDays(-days) }, ct);
    }

    /// <summary>The display name read from the index (a player or alliance not stored yet gets its reference), or null for a player who asked to be removed.</summary>
    private async Task<string?> LabelAsync(string kind, string key, CancellationToken ct)
    {
        switch (kind)
        {
            case SearchKinds.RecentPlayer:
                var gid = long.Parse(key, NumberStyles.None, CultureInfo.InvariantCulture);
                if (await privacy.IsOptedOutAsync(gid, (long?)null, ct))
                    return null;
                return (await index.GetPlayerAsync(gid, ct))?.NickName ?? key;
            case SearchKinds.RecentAlliance:
                var parts = key.Split('/', 2);
                var a = await index.GetAllianceAsync(int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture), parts[1], ct);
                return string.IsNullOrWhiteSpace(a?.Name) ? parts[1] : a!.Name;
            default:
                return key;
        }
    }

    private sealed class RecentRow
    {
        public string Kind { get; set; } = "";
        public string RefKey { get; set; } = "";
        public string Label { get; set; } = "";
    }
}
