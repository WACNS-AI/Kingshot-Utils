using System.Text;
using Dapper;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Audit;

public sealed record AuditEntry(
    long Id,
    DateTime Utc,
    long? ActorUserId,
    string? ActorName,
    bool ActorAdminCookie,
    string? Ip,
    string Action,
    string? Target,
    string? Details,
    string? Outcome,
    string? TraceId = null
);

/// <summary>Filters for the audit page. Every field is optional; <see cref="Action"/> matches a prefix ("admin.users").</summary>
public sealed record AuditQuery(
    string? Action = null,
    string? Actor = null,
    string? Ip = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null
);

/// <summary>
/// Writes and reads <c>audit_log</c>. Writing never fails the request it describes: a database error is logged and swallowed.
/// Rows past <see cref="SiteSettings.AuditLogRetentionDays"/> (0 keeps them forever) are pruned at most once an hour.
/// </summary>
public sealed class AuditLog(IMySqlDb db, ISiteSettingsService settings, TimeProvider time, ILogger<AuditLog>? logger = null)
{
    /// <summary>HttpContext.Items keys an action can set to shape its own audit row (see <see cref="Annotate"/>).</summary>
    internal const string OutcomeItem = "audit.outcome";
    internal const string ActorIdItem = "audit.actor.id";
    internal const string ActorNameItem = "audit.actor.name";
    internal const string TargetItem = "audit.target";
    internal const string DetailsItem = "audit.details";

    public const int MaxDetails = 4000;

    private long _lastPruneTicks;

    /// <summary>
    /// Lets an audited action describe its result better than its response can, e.g. a failed password ("wrong-password")
    /// or the account that just signed in (the request's own principal is still the anonymous one).
    /// </summary>
    public static void Annotate(
        HttpContext context,
        string? outcome = null,
        long? actorUserId = null,
        string? actorName = null,
        string? target = null,
        string? details = null
    )
    {
        if (outcome is not null)
            context.Items[OutcomeItem] = outcome;
        if (actorUserId is not null)
            context.Items[ActorIdItem] = actorUserId;
        if (actorName is not null)
            context.Items[ActorNameItem] = actorName;
        if (target is not null)
            context.Items[TargetItem] = target;
        if (details is not null)
            context.Items[DetailsItem] = details;
    }

    /// <summary>Records one action by the visitor of <paramref name="context"/> (or by nobody, for background work).</summary>
    public async Task WriteAsync(HttpContext? context, string action, string? target = null, string? details = null, string? outcome = null)
    {
        try
        {
            long? actorId = null;
            string? actorName = null;
            var adminCookie = false;
            if (context is not null)
            {
                if (Features.ViewAs.ViewAsState.Of(context) is { } viewing)
                {
                    // Viewing as a user: the principal is the user's, but the actor is the owner behind it, and the row says so.
                    actorId = viewing.Session.OwnerUserId;
                    actorName = Cap($"owner (viewing as {viewing.Target.DisplayName})", 100);
                    adminCookie = true;
                    details = context.Items[DetailsItem] as string ?? details;
                    details = $"as owner {viewing.Session.OwnerUserId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "(password)"} viewing {viewing.Target.Id}"
                        + (details is null ? "" : "; " + details);
                }
                else
                {
                    actorId = context.Items[ActorIdItem] as long?;
                    actorName = context.Items[ActorNameItem] as string;
                    if (actorId is null || actorName is null)
                    {
                        var visitor = context.RequestServices.GetService<CurrentVisitor>();
                        actorId ??= visitor?.UserId;
                        actorName ??= visitor?.DisplayName;
                    }

                    adminCookie = context.User.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == AdminAuth.Scheme);
                    if (actorName is null && adminCookie)
                        actorName = "owner (password)";
                    details = context.Items[DetailsItem] as string ?? details;
                }

                target = context.Items[TargetItem] as string ?? target;
                outcome = context.Items[OutcomeItem] as string ?? outcome;
            }

            await InsertAsync(context, actorId, actorName, adminCookie, action, target, details, outcome);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Writing the audit log for {Action} failed", action);
        }
    }

    /// <summary>
    /// Records an action of the owner (null id: the break-glass owner) without resolving the request's <see cref="CurrentVisitor"/>.
    /// The view-as middleware writes through this before it has swapped the user, so nothing may cache the owner as the visitor.
    /// </summary>
    public async Task WriteForOwnerAsync(
        HttpContext context,
        long? ownerUserId,
        string action,
        string? target = null,
        string? details = null,
        string? outcome = null
    )
    {
        try
        {
            await InsertAsync(context, ownerUserId, ownerUserId is null ? "owner (password)" : "owner", true, action, target, details, outcome);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Writing the audit log for {Action} failed", action);
        }
    }

    private async Task InsertAsync(
        HttpContext? context,
        long? actorId,
        string? actorName,
        bool adminCookie,
        string action,
        string? target,
        string? details,
        string? outcome
    )
    {
        var now = time.GetUtcNow().UtcDateTime;
        await db.ExecuteAsync(
            "INSERT INTO audit_log (utc, actor_user_id, actor_name, actor_admin_cookie, ip, action, target, details, outcome, trace_id) "
                + "VALUES (@now, @actorId, @actorName, @adminCookie, @ip, @action, @target, @details, @outcome, @traceId)",
            new
            {
                now,
                actorId,
                actorName = Cap(actorName, 100),
                adminCookie,
                ip = ClientIp.Of(context),
                action = Cap(action, 80)!,
                target = Cap(target, 200),
                details = Cap(details, MaxDetails),
                outcome = Cap(outcome, 80),
                traceId = context is null ? Diagnostics.TraceRef.Ambient() : Diagnostics.TraceRef.Current(context),
            },
            CancellationToken.None
        );
        await PruneAsync(now);
    }

    public async Task<KeysetPage<AuditEntry>> SearchAsync(AuditQuery q, KeysetRequest request, CancellationToken ct = default)
    {
        var where = new StringBuilder("WHERE 1=1");
        if (!string.IsNullOrWhiteSpace(q.Action))
            where.Append($" AND action LIKE CONCAT(@action, '%') {SqlLike.EscapeClause}");
        if (!string.IsNullOrWhiteSpace(q.Actor))
            where.Append(long.TryParse(q.Actor, out _) ? " AND actor_user_id = @actorId" : $" AND actor_name LIKE CONCAT('%', @actor, '%') {SqlLike.EscapeClause}");
        if (!string.IsNullOrWhiteSpace(q.Ip))
            where.Append(" AND ip = @ip");
        if (q.FromUtc is not null)
            where.Append(" AND utc >= @from");
        if (q.ToUtc is not null)
            where.Append(" AND utc < @to");

        var args = new DynamicParameters();
        var named = new
        {
            action = q.Action is null ? null : SqlLike.Escape(q.Action.Trim()),
            actor = q.Actor is null ? null : SqlLike.Escape(q.Actor.Trim()),
            actorId = long.TryParse(q.Actor, out var aid) ? aid : 0,
            ip = q.Ip?.Trim(),
            from = q.FromUtc,
            to = q.ToUtc,
        };
        args.AddDynamicParams(named);
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM audit_log {where}", args, ct);
        var (seek, order) = request.Seek("utc", "id", args);
        args.Add("take", request.Take);
        if (seek is not null)
            where.Append($" AND {seek}");
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, utc AS Utc, actor_user_id AS ActorUserId, actor_name AS ActorName, actor_admin_cookie AS ActorAdminCookie, "
                + $"ip AS Ip, action AS Action, target AS Target, details AS Details, outcome AS Outcome, trace_id AS TraceId FROM audit_log {where} "
                + $"ORDER BY {order} LIMIT @take",
            args,
            readOnly: true,
            ct: ct
        );
        return request.Finish(rows.Select(r => r.ToEntry()).ToList(), e => KeysetCursor.Format(e.Utc, e.Id)).WithTotal(total);
    }

    /// <summary>Every audit row written under <paramref name="traceId"/>, oldest first.</summary>
    public async Task<IReadOnlyList<AuditEntry>> ForTraceAsync(string traceId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                "SELECT id AS Id, utc AS Utc, actor_user_id AS ActorUserId, actor_name AS ActorName, actor_admin_cookie AS ActorAdminCookie, "
                    + "ip AS Ip, action AS Action, target AS Target, details AS Details, outcome AS Outcome, trace_id AS TraceId "
                    + "FROM audit_log WHERE trace_id = @traceId ORDER BY id",
                new { traceId },
                readOnly: true,
                ct: ct
            )
        )
            .Select(r => r.ToEntry())
            .ToList();

    /// <summary>The distinct actions recorded, for the filter's suggestions.</summary>
    public Task<IReadOnlyList<string>> ActionsAsync(CancellationToken ct = default) =>
        db.QueryAsync<string>("SELECT DISTINCT action FROM audit_log ORDER BY action", readOnly: true, ct: ct);

    private async Task PruneAsync(DateTime now)
    {
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - last < TimeSpan.FromHours(1).Ticks && now.Ticks >= last)
            return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, last) != last)
            return;
        var days = (await settings.GetAsync(CancellationToken.None)).AuditLogRetentionDays;
        if (days <= 0)
            return; // forever
        await db.ExecuteAsync(
            "DELETE FROM audit_log WHERE utc < @cutoff",
            new { cutoff = now - TimeSpan.FromDays(days) },
            CancellationToken.None
        );
    }

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public long? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public bool ActorAdminCookie { get; set; }
        public string? Ip { get; set; }
        public string Action { get; set; } = "";
        public string? Target { get; set; }
        public string? Details { get; set; }
        public string? Outcome { get; set; }
        public string? TraceId { get; set; }

        public AuditEntry ToEntry() =>
            new(
                Id,
                DateTime.SpecifyKind(Utc, DateTimeKind.Utc),
                ActorUserId,
                ActorName,
                ActorAdminCookie,
                Ip,
                Action,
                Target,
                Details,
                Outcome,
                TraceId
            );
    }
}
