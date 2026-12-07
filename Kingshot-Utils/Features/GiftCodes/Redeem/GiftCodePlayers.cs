using Kingshot_Utils.Features.Privacy;
using System.Globalization;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

public sealed record GiftCodePlayer(
    string GovernorId,
    int? Kid,
    string? Nickname,
    string? AllianceTag,
    string Source,
    bool Paused,
    string? PausedReason,
    int InvalidCount,
    DateTime CreatedUtc
);

public enum RegisterResult
{
    Registered,

    /// <summary>Already registered (a paused ID is resumed and gets the active codes again).</summary>
    AlreadyRegistered,

    /// <summary>Not 5–12 digits.</summary>
    InvalidId,

    /// <summary>MightPulse says there is no such player.</summary>
    NotFound,

    /// <summary>The owner limits registration to the home kingdom or alliance(s), and this player is not in it.</summary>
    NotAllowed,
}

/// <param name="Verified">False when MightPulse could not be asked (fail-open: registered, checked again before redeeming).</param>
public sealed record RegisterOutcome(RegisterResult Result, string? GovernorId, bool Verified);

/// <summary>Result of the owner adding players by governor ID.</summary>
/// <param name="Added">New IDs registered.</param>
/// <param name="Known">Already registered (a paused one is resumed).</param>
/// <param name="Skipped">Not a valid ID, or MightPulse says there is no such player.</param>
public sealed record OwnerRegistration(int Added, int Known, int Skipped);

/// <summary>Result of registering an alliance roster (the owner's bulk register, or the scheduled sync).</summary>
/// <param name="Left">Registered IDs tagged with the alliance that are no longer on its roster and were paused or removed.</param>
public sealed record RosterRegistration(MightPulseStatus Status, int Added, int Known, int SkippedRemoved, int Left = 0);
internal sealed record SyncedRoster(int Kid, string Tag, HashSet<string> Members);

/// <summary>
/// The governor IDs that get codes redeemed. Players register themselves (validated through MightPulse, fail-open when
/// it is down, limited by the owner's "who may register" setting); the owner registers whole alliance rosters. A player
/// on the removal list may still register themselves, but their name and alliance are not stored, and roster
/// registration skips them.
/// </summary>
[ListsPlayers(PrivacySurface.Code)]
public sealed class GiftCodePlayers(
    IMySqlDb db,
    IMightPulseClient mightPulse,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    GiftRedeemService queue,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodePlayers>? logger = null
)
{
    public const string SourceSelf = "self";
    public const string SourceOwner = "owner";
    public const string SourceSync = "sync";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public string GovernorId { get; set; } = "";
        public int? Kid { get; set; }
        public string? Nickname { get; set; }
        public string? AllianceTag { get; set; }
        public string Source { get; set; } = "";
        public bool Paused { get; set; }
        public string? PausedReason { get; set; }
        public int InvalidCount { get; set; }
        public DateTime CreatedUtc { get; set; }

        public GiftCodePlayer ToPlayer() =>
            new(
                GovernorId,
                Kid,
                Nickname,
                AllianceTag,
                Source,
                Paused,
                PausedReason,
                InvalidCount,
                DateTime.SpecifyKind(CreatedUtc, DateTimeKind.Utc)
            );
    }

    private const string Columns =
        "governor_id AS GovernorId, kid AS Kid, nickname AS Nickname, alliance_tag AS AllianceTag, source AS Source, "
        + "paused AS Paused, paused_reason AS PausedReason, invalid_count AS InvalidCount, created_utc AS CreatedUtc";

    public async Task<GiftCodePlayer?> GetAsync(string governorId, CancellationToken ct = default) =>
        (
            await db.QuerySingleOrDefaultAsync<Row>(
                $"SELECT {Columns} FROM gift_code_players WHERE governor_id = @governorId",
                new { governorId },
                ct: ct
            )
        )?.ToPlayer();

    /// <summary>The most recently registered players first.</summary>
    public async Task<IReadOnlyList<GiftCodePlayer>> ListAsync(int limit, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM gift_code_players ORDER BY created_utc DESC, governor_id LIMIT @limit",
                new { limit },
                ct: ct
            )
        )
            .Select(r => r.ToPlayer())
            .ToList();

    /// <summary>
    /// One page of registered players, newest first, narrowed by the admin filters: <paramref name="q"/> matches part of
    /// the ID, the name or the alliance tag; <paramref name="paused"/> and <paramref name="source"/> when given. The page
    /// carries how many players match in all (Total). Ties on the sign-up time break by governor ID, newest ID first.
    /// </summary>
    public async Task<KeysetPage<GiftCodePlayer>> SearchAsync(
        string? q,
        bool? paused,
        string? source,
        KeysetRequest request,
        CancellationToken ct = default
    )
    {
        var where = new List<string>();
        if (!string.IsNullOrWhiteSpace(q))
            where.Add(
                $"(governor_id LIKE CONCAT('%', @q, '%') {SqlLike.EscapeClause} OR nickname LIKE CONCAT('%', @q, '%') {SqlLike.EscapeClause} "
                    + $"OR alliance_tag LIKE CONCAT('%', @q, '%') {SqlLike.EscapeClause})"
            );
        if (paused is not null)
            where.Add("paused = @paused");
        if (source is not null)
            where.Add("source = @source");
        var args = new DynamicParameters();
        args.Add("q", q is null ? null : SqlLike.Escape(q.Trim()));
        args.Add("paused", paused);
        args.Add("source", source);
        var matches = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM gift_code_players{KeysetRequest.WhereClause(where, null)}", args, ct).ConfigureAwait(false);
        var (seek, order) = request.Seek("created_utc", "governor_id", args);
        args.Add("limit", request.Take);
        var rows = await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM gift_code_players{KeysetRequest.WhereClause(where, seek)} ORDER BY {order} LIMIT @limit",
                args,
                ct: ct
            )
            .ConfigureAwait(false);
        return request.Finish(rows.Select(r => r.ToPlayer()).ToList(), p => KeysetCursor.Format(p.CreatedUtc, p.GovernorId)).WithTotal(matches);
    }

    public async Task<(long Total, long Paused)> CountsAsync(CancellationToken ct = default)
    {
        var total = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_code_players", ct: ct);
        var paused = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_code_players WHERE paused = TRUE", ct: ct);
        return (total, paused);
    }

    /// <summary>The public form: a player registers their own ID.</summary>
    public async Task<RegisterOutcome> RegisterSelfAsync(string? input, CancellationToken ct = default)
    {
        if (!IdParsing.TryParseGovernorId(input, out var governorId))
            return new RegisterOutcome(RegisterResult.InvalidId, null, false);

        if (await GetAsync(governorId, ct) is { } existing)
        {
            if (existing.Paused)
            {
                await SetPausedAsync(governorId, false, ct);
                await queue.EnqueuePlayerAsync(governorId, ct);
            }

            return new RegisterOutcome(RegisterResult.AlreadyRegistered, governorId, true);
        }

        MightPulseResult<PlayerDto>? found;
        try
        {
            found = await mightPulse.GetPlayerAsync(governorId, PlayerIncludes.Base, PlayerIdType.GovernorId, CallPriority.Interactive, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogInformation(ex, "MightPulse lookup for a gift-code registration failed; registering unverified");
            found = null;
        }

        if (found?.Status == MightPulseStatus.NotFound)
            return new RegisterOutcome(RegisterResult.NotFound, governorId, true);

        var player = found is { IsOk: true } ? found.Value : null;
        if (player is not null && !MayRegister(player, await settings.GetAsync(ct)))
            return new RegisterOutcome(RegisterResult.NotAllowed, governorId, true);

        var removed = await privacy.IsOptedOutAsync(governorId, player?.Uid?.ToString(CultureInfo.InvariantCulture), ct);
        await InsertAsync(
            governorId,
            player?.Kid is { } kid ? (int)kid : null,
            removed ? null : player?.NickName,
            removed ? null : player?.Alliance?.Abbr,
            SourceSelf,
            ct
        );
        await queue.EnqueuePlayerAsync(governorId, ct);
        return new RegisterOutcome(RegisterResult.Registered, governorId, player is not null);
    }

    /// <summary>The most IDs the owner may add in one go.</summary>
    public const int MaxOwnerIds = 50;

    /// <summary>
    /// The owner adds players by governor ID, whoever they are: in any kingdom or alliance, or none, and whatever the
    /// "who may register" setting says. Each ID is checked through MightPulse (an ID it does not know is skipped; when it
    /// cannot be asked, the ID is registered anyway and checked again before redeeming). A player on the removal list is
    /// registered without a name or alliance.
    /// </summary>
    public async Task<OwnerRegistration> RegisterByOwnerAsync(IEnumerable<string> inputs, CancellationToken ct = default)
    {
        int added = 0,
            known = 0,
            skipped = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs.Take(MaxOwnerIds))
        {
            if (!IdParsing.TryParseGovernorId(input?.Trim(), out var governorId))
            {
                skipped++;
                continue;
            }

            if (!seen.Add(governorId))
                continue;

            if (await GetAsync(governorId, ct) is { } existing)
            {
                if (existing.Paused)
                {
                    await SetPausedAsync(governorId, false, ct);
                    await queue.EnqueuePlayerAsync(governorId, ct);
                }

                known++;
                continue;
            }

            MightPulseResult<PlayerDto>? found;
            try
            {
                found = await mightPulse.GetPlayerAsync(
                    governorId,
                    PlayerIncludes.Base,
                    PlayerIdType.GovernorId,
                    CallPriority.Interactive,
                    ct
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger?.LogInformation(ex, "MightPulse lookup for an owner-added gift-code player failed; registering unverified");
                found = null;
            }

            if (found?.Status == MightPulseStatus.NotFound)
            {
                skipped++;
                continue;
            }

            var player = found is { IsOk: true } ? found.Value : null;
            var removed = await privacy.IsOptedOutAsync(governorId, player?.Uid?.ToString(CultureInfo.InvariantCulture), ct);
            if (
                await InsertAsync(
                    governorId,
                    player?.Kid is { } kid ? (int)kid : null,
                    removed ? null : player?.NickName,
                    removed ? null : player?.Alliance?.Abbr,
                    SourceOwner,
                    ct
                )
            )
            {
                added++;
                await queue.EnqueuePlayerAsync(governorId, ct);
            }
            else
            {
                known++; // registered meanwhile
            }
        }

        return new OwnerRegistration(added, known, skipped);
    }

    /// <summary>Whether the owner's "who may register" setting lets this player in. No home set: everyone.</summary>
    internal static bool MayRegister(PlayerDto player, SiteSettings s)
    {
        if (s.GiftRedeemWhoMayRegister == GiftRedeemAudience.Anyone || s.HomeKingdomId is not { } home)
            return true;
        if (player.Kid != home)
            return false;
        if (s.GiftRedeemWhoMayRegister == GiftRedeemAudience.HomeKingdom)
            return true;
        var tags = HomeAllianceTags(s);
        return tags.Count == 0 || player.Alliance?.Abbr is { } tag && tags.Contains(tag.Trim());
    }

    /// <summary>The home alliance tag and the owner's extra tags.</summary>
    public static IReadOnlySet<string> HomeAllianceTags(SiteSettings s)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(s.HomeAllianceTag))
            tags.Add(s.HomeAllianceTag.Trim());
        foreach (var t in s.GiftRedeemAllianceTags)
            if (!string.IsNullOrWhiteSpace(t))
                tags.Add(t.Trim());
        return tags;
    }

    /// <summary>
    /// Registers every member of an alliance (one MightPulse call). Members already registered get their name, kingdom
    /// and alliance refreshed, and are resumed if they had been paused for leaving; players on the removal list are
    /// skipped. With <paramref name="leavers"/> other than Keep, registered IDs that the sync or the owner added, tagged
    /// with this alliance, that are not on the roster any more are paused or removed. An empty roster changes nothing:
    /// it is more likely a bad answer than an alliance everyone left.
    /// </summary>
    public async Task<RosterRegistration> RegisterRosterAsync(
        int kid,
        string tag,
        string source,
        CallPriority priority,
        GiftRedeemLeaverAction leavers = GiftRedeemLeaverAction.Keep,
        CancellationToken ct = default
    )
    {
        var (result, roster) = await RefreshRosterAsync(kid, tag, source, priority, ct);
        if (roster is null || leavers == GiftRedeemLeaverAction.Keep)
            return result;
        return result with { Left = await ApplyLeaversAsync(roster, leavers, ct) };
    }

    internal async Task<(RosterRegistration Result, SyncedRoster? Roster)> RefreshRosterAsync(
        int kid, string tag, string source, CallPriority priority, CancellationToken ct
    )
    {
        MightPulseResult<AllianceDto> result;
        try
        {
            result = await mightPulse.GetAllianceAsync(kid, tag, AllianceIncludes.Info | AllianceIncludes.Roster, priority, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Reading alliance {Kid}/{Tag} for gift-code registration failed", kid, tag);
            return (new RosterRegistration(MightPulseStatus.Unavailable, 0, 0, 0), null);
        }

        if (!result.IsOk || result.Value!.Roster is not { } roster)
            return (new RosterRegistration(result.Status == MightPulseStatus.Ok ? MightPulseStatus.NotFound : result.Status, 0, 0, 0), null);

        int added = 0,
            known = 0,
            skipped = 0;
        var allianceTag = result.Value.Tag ?? result.Value.Info?.Abbr ?? tag;
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in roster)
        {
            if (member.GovernorId is not { } gidValue)
                continue;
            var governorId = gidValue.ToString(CultureInfo.InvariantCulture);
            members.Add(governorId);
            if (await privacy.IsOptedOutAsync(gidValue, member.Uid, ct))
            {
                skipped++;
                continue;
            }

            if (await InsertAsync(governorId, kid, member.NickName, allianceTag, source, ct))
            {
                added++;
                await queue.EnqueuePlayerAsync(governorId, ct);
            }
            else
            {
                known++;
                if (await RefreshMemberAsync(governorId, kid, member.NickName, allianceTag, ct))
                    await queue.EnqueuePlayerAsync(governorId, ct);
            }
        }

        return (new RosterRegistration(MightPulseStatus.Ok, added, known, skipped),
            members.Count == 0 ? null : new SyncedRoster(kid, allianceTag, members));
    }

    /// <summary>Stores a known member's current name, kingdom and alliance. True when it resumed an ID paused for leaving.</summary>
    private async Task<bool> RefreshMemberAsync(string governorId, int kid, string? nickname, string tag, CancellationToken ct)
    {
        var wasLeft =
            await db.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM gift_code_players WHERE governor_id = @governorId AND paused = TRUE AND paused_reason = @left",
                new { governorId, left = GiftRedeemService.PlayerPausedLeft },
                ct
            ) > 0;
        // MySQL applies SET assignments left to right: paused and invalid_count read the old paused_reason before it is cleared.
        await db.ExecuteAsync(
            """
            UPDATE gift_code_players SET
                kid = @kid,
                nickname = @nickname,
                alliance_tag = @tag,
                paused = IF(paused_reason <=> @left, FALSE, paused),
                invalid_count = IF(paused_reason <=> @left, 0, invalid_count),
                paused_reason = IF(paused_reason <=> @left, NULL, paused_reason),
                updated_utc = @now
            WHERE governor_id = @governorId
            """,
            new
            {
                governorId,
                kid,
                nickname = nickname is { Length: > 64 } ? nickname[..64] : nickname,
                tag = tag.Length > 16 ? tag[..16] : tag,
                left = GiftRedeemService.PlayerPausedLeft,
                now = Now,
            },
            ct
        );
        return wasLeft;
    }

    /// <summary>
    /// Pauses or removes the IDs the sync or the owner added that are tagged with this alliance but are not among
    /// <paramref name="members"/>. An ID already paused (by the owner, or for invalid answers) keeps its reason.
    /// </summary>
    internal async Task<int> ApplyLeaversAsync(
        SyncedRoster roster,
        GiftRedeemLeaverAction action,
        CancellationToken ct
    )
    {
        var (kid, tag, members) = roster;
        var tagged = await db.QueryAsync<string>(
            "SELECT governor_id FROM gift_code_players WHERE kid = @kid AND alliance_tag = @tag AND source IN (@sync, @owner)",
            new
            {
                kid,
                tag,
                sync = SourceSync,
                owner = SourceOwner,
            },
            ct: ct
        );
        var gone = tagged.Where(g => !members.Contains(g)).ToList();
        if (gone.Count == 0)
            return 0;

        if (action == GiftRedeemLeaverAction.Remove)
        {
            var removed = 0;
            foreach (var governorId in gone)
                if (await RemoveAsync(governorId, roster, ct))
                    removed++;
            logger?.LogInformation("Roster sync of {Kid}/{Tag} removed {Count} IDs no longer in the alliance", kid, tag, removed);
            return removed;
        }

        var paused = await db.ExecuteAsync(
            "UPDATE gift_code_players SET paused = TRUE, paused_reason = @left, updated_utc = @now WHERE governor_id IN @gone AND paused = FALSE",
            new
            {
                gone,
                left = GiftRedeemService.PlayerPausedLeft,
                now = Now,
            },
            ct
        );
        logger?.LogInformation("Roster sync of {Kid}/{Tag} paused {Count} IDs no longer in the alliance", kid, tag, paused);
        return paused;
    }

    /// <summary>True when a new row was written.</summary>
    private async Task<bool> InsertAsync(string governorId, int? kid, string? nickname, string? tag, string source, CancellationToken ct)
    {
        var now = Now;
        return await db.ExecuteAsync(
                """
                INSERT IGNORE INTO gift_code_players (governor_id, kid, nickname, alliance_tag, source, created_utc, updated_utc)
                VALUES (@governorId, @kid, @nickname, @tag, @source, @now, @now)
                """,
                new
                {
                    governorId,
                    kid,
                    nickname = nickname is { Length: > 64 } ? nickname[..64] : nickname,
                    tag = tag is { Length: > 16 } ? tag[..16] : tag,
                    source,
                    now,
                },
                ct
            ) > 0;
    }

    /// <summary>Pauses or resumes an ID; resuming clears its invalid count.</summary>
    public async Task<bool> SetPausedAsync(string governorId, bool paused, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE gift_code_players SET paused = @paused, paused_reason = IF(@paused, @reason, NULL), "
                + "invalid_count = IF(@paused, invalid_count, 0), updated_utc = @now WHERE governor_id = @governorId",
            new
            {
                paused,
                reason = GiftRedeemService.PlayerPausedOwner,
                now = Now,
                governorId,
            },
            ct
        ) > 0;

    /// <summary>Removes an ID and its results.</summary>
    public Task<bool> RemoveAsync(string governorId, CancellationToken ct = default) =>
        RemoveAsync(governorId, null, ct);

    private async Task<bool> RemoveAsync(string governorId, SyncedRoster? roster, CancellationToken ct)
    {
        var removed = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                if (roster is not null)
                {
                    var eligible = await Dapper.SqlMapper.ExecuteScalarAsync<int?>(
                        conn,
                        new Dapper.CommandDefinition(
                            """
                            SELECT 1 FROM gift_code_players
                            WHERE governor_id = @governorId AND kid = @Kid AND alliance_tag = @Tag
                                AND source IN (@sync, @owner) AND NOT (paused_reason <=> @ownerPause)
                            FOR UPDATE
                            """,
                            new { governorId, roster.Kid, roster.Tag, sync = SourceSync, owner = SourceOwner,
                                ownerPause = GiftRedeemService.PlayerPausedOwner },
                            tx,
                            cancellationToken: ct
                        )
                    );
                    if (eligible != 1)
                        return;
                }

                await Dapper.SqlMapper.ExecuteAsync(
                    conn,
                    new Dapper.CommandDefinition(
                        "DELETE FROM gift_code_redemptions WHERE governor_id = @governorId",
                        new { governorId },
                        tx,
                        cancellationToken: ct
                    )
                );
                removed =
                    await Dapper.SqlMapper.ExecuteAsync(
                        conn,
                        new Dapper.CommandDefinition(
                            "DELETE FROM gift_code_players WHERE governor_id = @governorId",
                            new { governorId },
                            tx,
                            cancellationToken: ct
                        )
                    ) > 0;
            },
            ct
        );
        return removed;
    }
}
