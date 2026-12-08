using Kingshot_Utils.Features.Privacy;
using Dapper;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>One member's entry. <see cref="Availability"/>: bit h set = available in UTC hour h (null: not asked).</summary>
public sealed record Signup(
    long Id,
    long EventId,
    string GovernorId,
    string? Nickname,
    int? Kid,
    string? AllianceTag,
    long? Power,
    bool Verified,
    uint? Availability,
    string? TroopType,
    int? TroopTier,
    int? Truegold,
    string? Note,
    string Source,
    string? Attendance,
    DateTime CreatedUtc,
    DateTime UpdatedUtc,
    long? UserId = null
)
{
    public bool AvailableAt(int hour) => Availability is { } a && hour is >= 0 and < 24 && (a & (1u << hour)) != 0;

    public IReadOnlyList<int> Hours => Enumerable.Range(0, 24).Where(AvailableAt).ToList();
}

/// <summary>What a member typed. Answers to questions the type does not ask are ignored.</summary>
public sealed record SignupInput(
    string? GovernorId,
    IReadOnlyCollection<int>? Hours,
    string? TroopType,
    int? TroopTier,
    int? Truegold,
    string? Note
);

public enum SignupResult
{
    Saved,
    Updated,
    InvalidId,
    NotFound,
    NotAllowed,
    Closed,
    Full,
    AlreadySignedUp,
    InvalidAnswer,
    NotFoundEntry,
}

/// <summary>
/// The signed-in member who signs up with their linked player (quick join). Built from <see cref="MeContext"/>; the service
/// then makes no MightPulse call: name, kingdom, tag and power come from the stored copy.
/// </summary>
public sealed record SignupActor(long UserId, MeGovernor Governor, string? AllianceTag)
{
    /// <summary>Null when the visitor is not signed in or has no linked player.</summary>
    public static SignupActor? From(MeContext me) =>
        me is { UserId: { } uid, Governor: { } g } ? new SignupActor(uid, g, me.Alliance?.Tag) : null;
}

/// <summary>The state of an entry. Only <see cref="In"/> exists until the waitlist (S7-e) lands.</summary>
public enum SignupState
{
    In,
    Waitlist,
}

/// <param name="Token">The edit token, given only when a new entry was saved (the browser keeps it; the database keeps its hash).</param>
/// <param name="Verified">False when MightPulse could not be asked: kept unverified, eligibility not enforced (fail-open).</param>
public sealed record SignupOutcome(SignupResult Result, string? GovernorId = null, string? Token = null, bool Verified = true);

/// <summary>Attendance counts of one member over all events where the owner marked it.</summary>
public sealed record Reliability(int Joined, int NoShow)
{
    public int Marked => Joined + NoShow;
}

/// <summary>
/// Event sign-ups. A member signs up with a governor ID (looked up through MightPulse for name, alliance and power,
/// limited by the owner's "who may take part", fail-open when MightPulse is down) and gets an edit token; with it they
/// change or withdraw their entry until the deadline. The owner adds, edits and removes entries at any time.
/// </summary>
[ListsPlayers(PrivacySurface.Signup)]
public sealed class SignupService(
    IMySqlDb db,
    IMightPulseClient mightPulse,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    IEligibility eligibility,
    ISiteSettingsService settings,
    ISettings catalog,
    TimeProvider time,
    ILogger<SignupService>? logger = null
)
{
    public const int MaxNote = 200;
    public const string SourceSelf = "self";
    public const string SourceOwner = "owner";
    public const string Joined = "joined";
    public const string NoShow = "no_show";

    /// <summary>The troop types in order (the <c>game.troop_types</c> setting; their names are resources <c>Signups.Troop.{value}</c>).</summary>
    public IReadOnlyList<string> TroopTypes => catalog.ValueOf(EventSettings.TroopTypes);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    internal class Row
    {
        public long Id { get; set; }
        public long EventId { get; set; }
        public string GovernorId { get; set; } = "";
        public string? Nickname { get; set; }
        public int? Kid { get; set; }
        public string? AllianceTag { get; set; }
        public long? Power { get; set; }
        public bool Verified { get; set; }
        public long? Availability { get; set; }
        public string? TroopType { get; set; }
        public int? TroopTier { get; set; }
        public int? Truegold { get; set; }
        public string? Note { get; set; }
        public string Source { get; set; } = "";
        public string? Attendance { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public long? UserId { get; set; }

        public Signup ToSignup() =>
            new(
                Id,
                EventId,
                GovernorId,
                Nickname,
                Kid,
                AllianceTag,
                Power,
                Verified,
                Availability is { } a ? (uint)a : null,
                TroopType,
                TroopTier,
                Truegold,
                Note,
                Source,
                Attendance,
                DateTime.SpecifyKind(CreatedUtc, DateTimeKind.Utc),
                DateTime.SpecifyKind(UpdatedUtc, DateTimeKind.Utc),
                UserId
            );
    }

    internal const string Columns =
        "id AS Id, event_id AS EventId, governor_id AS GovernorId, nickname AS Nickname, kid AS Kid, alliance_tag AS AllianceTag, "
        + "power AS Power, verified AS Verified, availability AS Availability, troop_type AS TroopType, troop_tier AS TroopTier, "
        + "truegold AS Truegold, note AS Note, source AS Source, attendance AS Attendance, created_utc AS CreatedUtc, updated_utc AS UpdatedUtc, user_id AS UserId";

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>Sign-ups of an event, strongest first (unknown power last), then oldest first.</summary>
    public async Task<IReadOnlyList<Signup>> ListAsync(long eventId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM event_signups WHERE event_id = @eventId ORDER BY power IS NULL, power DESC, created_utc, id",
                new { eventId },
                ct: ct
            )
        )
            .Select(r => r.ToSignup())
            .ToList();

    /// <summary>The sign-ups of the given governor IDs in one event, in the order of <see cref="ListAsync"/>. No query for no IDs.</summary>
    public async Task<IReadOnlyList<Signup>> ListByGovernorsAsync(
        long eventId,
        IEnumerable<string> governorIds,
        CancellationToken ct = default
    )
    {
        var ids = governorIds.Distinct().ToArray();
        if (ids.Length == 0)
            return [];
        return (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM event_signups WHERE event_id = @eventId AND governor_id IN @ids ORDER BY power IS NULL, power DESC, created_utc, id",
                new { eventId, ids },
                ct: ct
            )
        )
            .Select(r => r.ToSignup())
            .ToList();
    }

    public async Task<long> CountAsync(long eventId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM event_signups WHERE event_id = @eventId", new { eventId }, ct);

    public async Task<IReadOnlyDictionary<long, long>> CountsAsync(IEnumerable<long> eventIds, CancellationToken ct = default)
    {
        var ids = eventIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, long>();
        var rows = await db.QueryAsync<(long EventId, long N)>(
            "SELECT event_id AS EventId, COUNT(*) AS N FROM event_signups WHERE event_id IN @ids GROUP BY event_id",
            new { ids },
            ct: ct
        );
        return rows.ToDictionary(r => r.EventId, r => r.N);
    }

    /// <summary>Which of these events the governor has signed up for (ids are strings, as in governor_links).</summary>
    public async Task<IReadOnlySet<long>> EventIdsOfGovernorAsync(string governorId, IReadOnlyCollection<long> eventIds, CancellationToken ct = default)
    {
        if (eventIds.Count == 0 || string.IsNullOrWhiteSpace(governorId))
            return new HashSet<long>();
        var rows = await db.QueryAsync<long>(
            "SELECT event_id FROM event_signups WHERE governor_id = @governorId AND event_id IN @eventIds",
            new { governorId = governorId.Trim(), eventIds },
            ct: ct
        );
        return rows.ToHashSet();
    }

    public async Task<Signup?> GetAsync(long id, CancellationToken ct = default) =>
        (await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM event_signups WHERE id = @id", new { id }, ct: ct))?.ToSignup();

    public async Task<Signup?> FindByTokenAsync(long eventId, string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64)
            return null;
        return (
            await db.QuerySingleOrDefaultAsync<Row>(
                $"SELECT {Columns} FROM event_signups WHERE event_id = @eventId AND edit_token_hash = @hash",
                new { eventId, hash = HashToken(token) },
                ct: ct
            )
        )?.ToSignup();
    }

    /// <summary>
    /// Checks the answers against the questions the type asks; null when one is out of range. <paramref name="currentTroop"/> is the troop
    /// type the entry already holds: an unchanged answer is kept even after the owner removed that type from the list, while a new
    /// choice must still be one of the configured types.
    /// </summary>
    internal static Answers? Validate(EventType type, SignupInput input, IReadOnlyList<string>? troopTypes = null, string? currentTroop = null)
    {
        uint? mask = null;
        if (type.AskAvailability)
        {
            uint m = 0;
            foreach (var h in input.Hours ?? [])
            {
                if (h is < 0 or > 23)
                    return null;
                m |= 1u << h;
            }

            mask = m;
        }

        string? troop = null;
        if (type.AskTroopType && !string.IsNullOrWhiteSpace(input.TroopType))
        {
            var wanted = input.TroopType.Trim();
            troop = (troopTypes ?? EventSettings.TroopTypes.DefaultOf()).FirstOrDefault(t => t == wanted) ?? (wanted == currentTroop ? currentTroop : null);
            if (troop is null)
                return null;
        }

        int? tier = null;
        if (type.AskTroopTier && input.TroopTier is { } ti)
        {
            if (ti < 1 || ti > type.TroopTierMax)
                return null;
            tier = ti;
        }

        int? truegold = null;
        if (type.AskTruegold && input.Truegold is { } tg)
        {
            if (tg < 0 || tg > type.TruegoldMax)
                return null;
            truegold = tg;
        }

        string? note = null;
        if (type.AskNote && !string.IsNullOrWhiteSpace(input.Note))
        {
            note = input.Note.Trim();
            if (note.Length > MaxNote)
                return null;
        }

        return new Answers(mask, troop, tier, truegold, note);
    }

    /// <summary>What an entry stores about the player: from a MightPulse lookup, or from the stored copy for a signed-in member.</summary>
    private sealed record Who(string? Name, int? Kid, string? Tag, long? Power, bool Verified, long? Uid)
    {
        public static Who From(PlayerDto? p) =>
            new(p?.NickName, p?.Kid is { } k ? (int?)k : null, p?.Alliance?.Abbr, p?.Power, p is not null, p?.Uid);

        public static Who From(SignupActor a) =>
            new(a.Governor.Nickname, a.Governor.Kid, a.AllianceTag, a.Governor.Power, true, a.Governor.Uid);
    }

    internal sealed record Answers(uint? Availability, string? TroopType, int? TroopTier, int? Truegold, string? Note);

    /// <summary>
    /// A member's sign-up or change. With <paramref name="editToken"/> of an entry of this event, or when the signed-in account
    /// already owns an entry of it, that entry's answers are changed; otherwise a new entry is made. With an
    /// <paramref name="actor"/> (a signed-in member with a linked player) the entry is for that player, its identity comes from
    /// the stored copy and MightPulse is not asked; the typed <see cref="SignupInput.GovernorId"/> is ignored.
    /// </summary>
    public async Task<SignupOutcome> SubmitAsync(
        EventInstance ev,
        EventType type,
        SignupInput input,
        string? editToken,
        MeContext? me = null,
        SignupActor? actor = null,
        CancellationToken ct = default
    )
    {
        if (!type.Enabled || !ev.IsOpen(Now))
            return new SignupOutcome(SignupResult.Closed);
        var answers = Validate(type, input, TroopTypes);
        var userId = actor?.UserId ?? me?.UserId;

        if (await FindMineAsync(ev.Id, editToken, userId, ct) is { } mine)
        {
            answers = Validate(type, input, TroopTypes, mine.TroopType);
            if (answers is null)
                return new SignupOutcome(SignupResult.InvalidAnswer, mine.GovernorId);
            await SaveAnswersAsync(mine.Id, answers, ct);
            return new SignupOutcome(SignupResult.Updated, mine.GovernorId);
        }

        string governorId;
        if (actor is not null)
            governorId = actor.Governor.GovernorId;
        else if (!IdParsing.TryParseGovernorId(input.GovernorId, out governorId!))
            return new SignupOutcome(SignupResult.InvalidId);
        if (answers is null)
            return new SignupOutcome(SignupResult.InvalidAnswer, governorId);
        if (await ExistsAsync(ev.Id, governorId, ct))
            return new SignupOutcome(SignupResult.AlreadySignedUp, governorId);
        if (type.MaxSignups > 0 && await CountAsync(ev.Id, ct) >= type.MaxSignups)
            return new SignupOutcome(SignupResult.Full, governorId);

        Who who;
        var context = me ?? MeContext.Anonymous;
        if (actor is { Governor.Nickname: not null })
        {
            // Quick join: the stored copy is the identity. No lookup, so the page makes no MightPulse call.
            if (!await MayTakePartAsync(governorId, null, context, ct))
                return new SignupOutcome(SignupResult.NotAllowed, governorId);
            who = Who.From(actor);
        }
        else
        {
            var (lookup, player) = await LookUpAsync(governorId, ct);
            if (lookup == MightPulseStatus.NotFound)
                return new SignupOutcome(SignupResult.NotFound, governorId);
            if (!await MayTakePartAsync(governorId, player, context, ct))
                return new SignupOutcome(SignupResult.NotAllowed, governorId);
            who = Who.From(player);
        }

        // An account owns the entry only when the entry is for the player linked to it (a typed ID of someone else stays cookie-only).
        long? owner = actor?.UserId ?? (me is { UserId: { } uid, Governor: { } linked } && linked.GovernorId == governorId ? uid : null);
        var token = NewToken();
        var inserted = await InsertAsync(ev.Id, governorId, who, answers, SourceSelf, HashToken(token), type.MaxSignups, owner, ct);
        if (inserted != SignupResult.Saved)
            return new SignupOutcome(inserted, governorId);
        return new SignupOutcome(SignupResult.Saved, governorId, token, who.Verified);
    }

    /// <summary>
    /// The member's own entry of an event: the one the edit token opens, else the one bound to their account. Null for neither.
    /// </summary>
    public async Task<Signup?> FindMineAsync(long eventId, string? token, long? userId, CancellationToken ct = default)
    {
        if (await FindByTokenAsync(eventId, token, ct) is { } byToken)
            return byToken;
        if (userId is not { } uid)
            return null;
        return (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM event_signups WHERE event_id = @eventId AND user_id = @uid ORDER BY id LIMIT 1",
                new { eventId, uid },
                ct: ct
            )
        )
            .FirstOrDefault()
            ?.ToSignup();
    }

    /// <summary>
    /// Binds a cookie-only entry to the account: the entry the edit token opens, when nothing is bound to it yet, it belongs to
    /// <paramref name="governorId"/> (the player linked to the account, so a second person on a shared phone cannot take it over)
    /// and the account has no other entry in that event. True when the entry was bound.
    /// </summary>
    public async Task<bool> AdoptAsync(long eventId, string? token, long userId, string governorId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64)
            return false;
        var has = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM event_signups WHERE event_id = @eventId AND user_id = @userId", new { eventId, userId }, ct);
        if (has > 0)
            return false;
        var rows = await db.ExecuteAsync(
            "UPDATE event_signups SET user_id = @userId WHERE event_id = @eventId AND edit_token_hash = @hash AND user_id IS NULL AND governor_id = @governorId",
            new
            {
                eventId,
                userId,
                governorId,
                hash = HashToken(token),
            },
            ct
        );
        return rows > 0;
    }

    /// <summary>
    /// The answers this governor gave last time, for the one-tap prefill: the newest entry (any event) changed within
    /// <paramref name="maxAge"/>, keeping only what <paramref name="type"/> asks and what is still in its range. The note is never reused.
    /// Null when there is no usable entry.
    /// </summary>
    public async Task<SignupInput?> LastAnswersAsync(string governorId, EventType type, TimeSpan maxAge, CancellationToken ct = default)
    {
        var since = Now - maxAge;
        var row = (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM event_signups WHERE governor_id = @governorId AND updated_utc >= @since ORDER BY updated_utc DESC, id DESC LIMIT 1",
                new { governorId, since },
                ct: ct
            )
        ).FirstOrDefault();
        if (row is null)
            return null;
        var last = row.ToSignup();
        IReadOnlyCollection<int>? hours = type.AskAvailability && last.Availability is not null ? last.Hours : null;
        var troop = type.AskTroopType && TroopTypes.Contains(last.TroopType ?? "") ? last.TroopType : null;
        var tier = type.AskTroopTier && last.TroopTier is { } ti && ti >= 1 && ti <= type.TroopTierMax ? ti : (int?)null;
        var gold = type.AskTruegold && last.Truegold is { } tg && tg >= 0 && tg <= type.TruegoldMax ? tg : (int?)null;
        return new SignupInput(null, hours, troop, tier, gold, null);
    }

    /// <summary>
    /// Takes a player's name and tag off their sign-ups: they asked the site to forget them. Lineups and lists then show
    /// "A player who opted out". Returns the number of entries changed.
    /// </summary>
    public Task<int> ClearOptedOutAsync(string governorId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE event_signups SET nickname = NULL, alliance_tag = NULL WHERE governor_id = @governorId AND (nickname IS NOT NULL OR alliance_tag IS NOT NULL)",
            new { governorId },
            ct
        );

    /// <summary>The member withdraws their own entry with its token (or from their account), until the deadline.</summary>
    public async Task<SignupResult> WithdrawAsync(EventInstance ev, string? editToken, long? userId = null, CancellationToken ct = default)
    {
        if (!ev.IsOpen(Now))
            return SignupResult.Closed;
        if (await FindMineAsync(ev.Id, editToken, userId, ct) is not { } mine)
            return SignupResult.NotFoundEntry;
        await RemoveAsync(mine.Id, ct);
        return SignupResult.Updated;
    }

    /// <summary>The owner adds a player: no deadline, cap or "who may take part" check, and no edit token.</summary>
    public async Task<SignupOutcome> AddByOwnerAsync(EventInstance ev, EventType type, SignupInput input, CancellationToken ct = default)
    {
        if (!IdParsing.TryParseGovernorId(input.GovernorId, out var governorId))
            return new SignupOutcome(SignupResult.InvalidId);
        if (Validate(type, input, TroopTypes) is not { } answers)
            return new SignupOutcome(SignupResult.InvalidAnswer, governorId);
        if (await ExistsAsync(ev.Id, governorId, ct))
            return new SignupOutcome(SignupResult.AlreadySignedUp, governorId);
        var (lookup, player) = await LookUpAsync(governorId, ct);
        if (lookup == MightPulseStatus.NotFound)
            return new SignupOutcome(SignupResult.NotFound, governorId);
        var inserted = await InsertAsync(ev.Id, governorId, Who.From(player), answers, SourceOwner, null, 0, null, ct);
        if (inserted != SignupResult.Saved)
            return new SignupOutcome(inserted, governorId);
        return new SignupOutcome(SignupResult.Saved, governorId, null, player is not null);
    }

    /// <summary>The owner changes an entry's answers.</summary>
    public async Task<SignupResult> UpdateByOwnerAsync(Signup signup, EventType type, SignupInput input, CancellationToken ct = default)
    {
        if (Validate(type, input, TroopTypes, signup.TroopType) is not { } answers)
            return SignupResult.InvalidAnswer;
        await SaveAnswersAsync(signup.Id, answers, ct);
        return SignupResult.Updated;
    }

    public async Task<bool> RemoveAsync(long signupId, CancellationToken ct = default)
    {
        var removed = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                await Dapper.SqlMapper.ExecuteAsync(
                    conn,
                    new Dapper.CommandDefinition(
                        "DELETE l FROM event_lineup_slots l JOIN event_signups s ON s.event_id = l.event_id AND s.governor_id = l.governor_id WHERE s.id = @signupId",
                        new { signupId },
                        tx,
                        cancellationToken: ct
                    )
                );
                removed =
                    await Dapper.SqlMapper.ExecuteAsync(
                        conn,
                        new Dapper.CommandDefinition(
                            "DELETE FROM event_signups WHERE id = @signupId",
                            new { signupId },
                            tx,
                            cancellationToken: ct
                        )
                    ) > 0;
            },
            ct
        );
        return removed;
    }

    /// <summary>Marks a member as joined or no-show (null clears it).</summary>
    public async Task<bool> SetAttendanceAsync(long signupId, string? attendance, CancellationToken ct = default)
    {
        if (attendance is not (null or Joined or NoShow))
            return false;
        return await db.ExecuteAsync(
                "UPDATE event_signups SET attendance = @attendance WHERE id = @signupId",
                new { signupId, attendance },
                ct
            ) > 0;
    }

    /// <summary>Joined / no-show counts per governor ID over every event, for the IDs given.</summary>
    public async Task<IReadOnlyDictionary<string, Reliability>> ReliabilityAsync(
        IEnumerable<string> governorIds,
        CancellationToken ct = default
    )
    {
        var ids = governorIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, Reliability>();
        var rows = await db.QueryAsync<(string GovernorId, long Joined, long NoShow)>(
            """
            SELECT governor_id AS GovernorId, CAST(SUM(attendance = 'joined') AS SIGNED) AS Joined, CAST(SUM(attendance = 'no_show') AS SIGNED) AS NoShow
            FROM event_signups WHERE governor_id IN @ids AND attendance IS NOT NULL GROUP BY governor_id
            """,
            new { ids },
            ct: ct
        );
        return rows.ToDictionary(r => r.GovernorId, r => new Reliability((int)r.Joined, (int)r.NoShow));
    }

    private async Task<bool> ExistsAsync(long eventId, string governorId, CancellationToken ct) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM event_signups WHERE event_id = @eventId AND governor_id = @governorId",
            new { eventId, governorId },
            ct
        ) > 0;

    private Task<int> SaveAnswersAsync(long id, Answers a, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            UPDATE event_signups SET availability = @Availability, troop_type = @TroopType, troop_tier = @TroopTier,
              truegold = @Truegold, note = @Note, updated_utc = @now WHERE id = @id
            """,
            new
            {
                id,
                a.Availability,
                a.TroopType,
                a.TroopTier,
                a.Truegold,
                a.Note,
                now = Now,
            },
            ct
        );

    private async Task<SignupResult> InsertAsync(
        long eventId,
        string governorId,
        Who who,
        Answers a,
        string source,
        string? tokenHash,
        int maxSignups,
        long? userId,
        CancellationToken ct
    )
    {
        var removed = await privacy.IsOptedOutAsync(governorId, who.Uid?.ToString(CultureInfo.InvariantCulture), ct);
        var name = removed ? null : who.Name;
        var tag = removed ? null : who.Tag;
        var now = Now;
        var outcome = SignupResult.AlreadySignedUp;
        await db.InTransactionAsync(async (conn, tx) =>
        {
            var args = new { eventId };
            if (await conn.ExecuteScalarAsync<long?>(new CommandDefinition(
                "SELECT id FROM events WHERE id = @eventId FOR UPDATE", args, tx, cancellationToken: ct)) is null)
            {
                outcome = SignupResult.Closed;
                return;
            }

            if (maxSignups > 0 && await conn.ExecuteScalarAsync<long>(new CommandDefinition(
                "SELECT COUNT(*) FROM event_signups WHERE event_id = @eventId", args, tx, cancellationToken: ct)) >= maxSignups)
            {
                outcome = SignupResult.Full;
                return;
            }

            var inserted = await conn.ExecuteAsync(new CommandDefinition(
                """
                INSERT IGNORE INTO event_signups (event_id, governor_id, user_id, nickname, kid, alliance_tag, power, verified, availability,
                  troop_type, troop_tier, truegold, note, edit_token_hash, source, created_utc, updated_utc)
                VALUES (@eventId, @governorId, @userId, @name, @kid, @tag, @power, @verified, @Availability, @TroopType, @TroopTier,
                  @Truegold, @Note, @tokenHash, @source, @now, @now)
                """,
                new
                {
                    eventId,
                    governorId,
                    userId,
                    name = name is { Length: > 64 } ? name[..64] : name,
                    kid = who.Kid,
                    tag = tag is { Length: > 16 } ? tag[..16] : tag,
                    power = who.Power,
                    verified = who.Verified,
                    a.Availability,
                    a.TroopType,
                    a.TroopTier,
                    a.Truegold,
                    a.Note,
                    tokenHash,
                    source,
                    now,
                },
                tx,
                cancellationToken: ct
            ));
            outcome = inserted > 0 ? SignupResult.Saved : SignupResult.AlreadySignedUp;
        }, ct);
        return outcome;
    }

    private async Task<(MightPulseStatus Status, PlayerDto? Player)> LookUpAsync(string governorId, CancellationToken ct)
    {
        try
        {
            var found = await mightPulse.GetPlayerAsync(
                governorId,
                PlayerIncludes.Base,
                PlayerIdType.GovernorId,
                CallPriority.Interactive,
                ct
            );
            return (found.Status, found.IsOk ? found.Value : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogInformation(ex, "MightPulse lookup for an event sign-up failed; keeping it unverified");
            return (MightPulseStatus.Unavailable, null);
        }
    }

    /// <summary>
    /// Whether the rule <c>signups.join</c> lets this player in (the owner's "who may take part", as the Eligibility page edits it).
    /// A lookup that failed leaves <paramref name="player"/> null: the rule's unknown-data policy decides, fail-open by default.
    /// </summary>
    private async Task<bool> MayTakePartAsync(string governorId, PlayerDto? player, MeContext me, CancellationToken ct) =>
        (
            await eligibility.EvaluateForAsync(
                new EligibilityRequest(EligibilityActions.SignupsJoin, governorId, player is null ? null : GovernorFactsReader.From(player)),
                me,
                ct
            )
        ).Allowed;

    public static IReadOnlySet<string> HomeAllianceTags(SiteSettings s)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(s.HomeAllianceTag))
            tags.Add(s.HomeAllianceTag.Trim());
        foreach (var t in s.EventAllianceTags)
            if (!string.IsNullOrWhiteSpace(t))
                tags.Add(t.Trim());
        return tags;
    }
}
