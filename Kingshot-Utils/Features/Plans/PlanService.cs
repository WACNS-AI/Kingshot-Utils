using Dapper;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Plans;

public sealed record Plan(
    int Id,
    string Key,
    string Name,
    string? DisplayPrice,
    int RefreshMinAgeMinutes,
    int RefreshesPerHour,
    int Rank,
    bool IsDefault,
    bool Enabled,
    int RateMultiplierPercent = 100
);

public sealed record PlanAssignment(int PlanId, DateTime StartsUtc, DateTime? EndsUtc, string? Note);

/// <summary>A plan failed validation; <see cref="Code"/> is a short key the admin page maps to a message.</summary>
public sealed class PlanValidationException(string code) : ArgumentException(code)
{
    public string Code { get; } = code;
}

/// <summary>Plans and per-user plan assignments. Placeholder tiers for now; refresh limits are enforced later.</summary>
public sealed class PlanService(IMySqlDb db, TimeProvider time, PlanRateSnapshot? rates = null)
{
    public const int NameMaxLength = 60;
    public const int PriceMaxLength = 40;
    public const int KeyMaxLength = 30;
    public const int NoteMaxLength = 200;
    public const int MinAgeMax = 1440;
    public const int PerHourMax = 10_000;
    public const int RateMultiplierMin = 50;
    public const int RateMultiplierMax = 1000;

    private const string Columns =
        "id AS Id, plan_key AS `Key`, name AS Name, display_price AS DisplayPrice, refresh_min_age_minutes AS RefreshMinAgeMinutes, "
        + "refreshes_per_hour AS RefreshesPerHour, plan_rank AS `Rank`, is_default AS IsDefault, enabled AS Enabled, rate_multiplier_percent AS RateMultiplierPercent";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<Plan>> ListAsync(CancellationToken ct = default) =>
        await db.QueryAsync<Plan>($"SELECT {Columns} FROM plans ORDER BY plan_rank, id", null, ct: ct);

    public async Task<Plan?> GetAsync(int planId, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<Plan>($"SELECT {Columns} FROM plans WHERE id = @planId", new { planId }, ct: ct);

    public async Task<Plan> DefaultAsync(CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<Plan>($"SELECT {Columns} FROM plans WHERE is_default = 1 ORDER BY id LIMIT 1", null, ct: ct)
        ?? throw new InvalidOperationException("No default plan is configured.");

    /// <summary>The plan in force for the user right now: an unexpired assignment, else the default. A hidden (disabled) plan still applies to whoever was given it.</summary>
    public async Task<Plan> EffectiveFor(long? userId, CancellationToken ct = default)
    {
        if (userId is { } id)
        {
            var assigned = await db.QuerySingleOrDefaultAsync<Plan>(
                $"SELECT {Columns} FROM plans WHERE id = (SELECT plan_id FROM user_plans WHERE user_id = @id AND starts_utc <= @now AND (ends_utc IS NULL OR ends_utc > @now))",
                new { id, now = Now },
                ct: ct
            );
            if (assigned is not null)
            {
                return assigned;
            }
        }

        return await DefaultAsync(ct);
    }

    /// <summary>The user's current (unexpired) assignment, for display; null when they are on the default plan.</summary>
    public async Task<PlanAssignment?> AssignmentFor(long userId, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<PlanAssignment>(
            "SELECT plan_id AS PlanId, starts_utc AS StartsUtc, ends_utc AS EndsUtc, note AS Note FROM user_plans "
                + "WHERE user_id = @userId AND starts_utc <= @now AND (ends_utc IS NULL OR ends_utc > @now)",
            new { userId, now = Now },
            ct: ct
        );

    public async Task AssignAsync(
        long userId,
        int planId,
        DateTime? endsUtc,
        long? assignedBy,
        string? note,
        CancellationToken ct = default
    )
    {
        var now = Now;
        if (endsUtc is { } end && end <= now)
        {
            throw new PlanValidationException("EndInPast");
        }

        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > NoteMaxLength })
        {
            throw new PlanValidationException("NoteLength");
        }

        if (await GetAsync(planId, ct) is null)
        {
            throw new PlanValidationException("PlanMissing");
        }

        await db.ExecuteAsync(
            "INSERT INTO user_plans (user_id, plan_id, starts_utc, ends_utc, assigned_by, note) VALUES (@userId, @planId, @now, @endsUtc, @assignedBy, @note) "
                + "ON DUPLICATE KEY UPDATE plan_id = VALUES(plan_id), starts_utc = VALUES(starts_utc), ends_utc = VALUES(ends_utc), assigned_by = VALUES(assigned_by), note = VALUES(note)",
            new
            {
                userId,
                planId,
                now,
                endsUtc,
                assignedBy,
                note,
            },
            ct
        );
        rates?.Invalidate();
    }

    public async Task EndAsync(long userId, CancellationToken ct = default)
    {
        await db.ExecuteAsync("DELETE FROM user_plans WHERE user_id = @userId", new { userId }, ct);
        rates?.Invalidate();
    }

    /// <summary>
    /// Inserts (Id 0) or updates a plan. Validates the limits; keeps exactly one default (making a plan the default demotes the old one,
    /// and the default plan can neither be un-defaulted directly nor disabled).
    /// </summary>
    public async Task SaveAsync(Plan plan, CancellationToken ct = default)
    {
        var key = plan.Key?.Trim().ToLowerInvariant() ?? "";
        var name = plan.Name?.Trim() ?? "";
        var price = string.IsNullOrWhiteSpace(plan.DisplayPrice) ? null : plan.DisplayPrice.Trim();
        if (key.Length is < 2 or > KeyMaxLength || !key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_'))
            throw new PlanValidationException("Key");
        if (name.Length is < 1 or > NameMaxLength)
            throw new PlanValidationException("Name");
        if (price is { Length: > PriceMaxLength })
            throw new PlanValidationException("Price");
        if (plan.RefreshMinAgeMinutes is < 0 or > MinAgeMax)
            throw new PlanValidationException("MinAge");
        if (plan.RefreshesPerHour is < 1 or > PerHourMax)
            throw new PlanValidationException("PerHour");
        if (plan.RateMultiplierPercent is < RateMultiplierMin or > RateMultiplierMax)
            throw new PlanValidationException("RateMultiplier");

        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                Task<int> Exec(string sql, object? p) => conn.ExecuteAsync(new CommandDefinition(sql, p, tx, cancellationToken: ct));

                // Serialise default changes: lock every plan row.
                var current = (
                    await conn.QueryAsync<Plan>(
                        new CommandDefinition($"SELECT {Columns} FROM plans FOR UPDATE", transaction: tx, cancellationToken: ct)
                    )
                ).ToList();
                var existing =
                    plan.Id == 0 ? null : current.FirstOrDefault(p => p.Id == plan.Id) ?? throw new PlanValidationException("PlanMissing");
                if (current.Any(p => p.Key == key && p.Id != plan.Id))
                    throw new PlanValidationException("KeyTaken");

                var isDefault = plan.IsDefault || existing?.IsDefault == true;
                var enabled = plan.Enabled || isDefault;
                var args = new
                {
                    id = plan.Id,
                    key,
                    name,
                    price,
                    minAge = plan.RefreshMinAgeMinutes,
                    perHour = plan.RefreshesPerHour,
                    rank = plan.Rank,
                    rate = plan.RateMultiplierPercent,
                    isDefault,
                    enabled,
                };

                if (isDefault)
                {
                    await Exec("UPDATE plans SET is_default = 0 WHERE id <> @id", args);
                }

                if (existing is null)
                {
                    await Exec(
                        "INSERT INTO plans (plan_key, name, display_price, refresh_min_age_minutes, refreshes_per_hour, plan_rank, is_default, enabled, rate_multiplier_percent) "
                            + "VALUES (@key, @name, @price, @minAge, @perHour, @rank, @isDefault, @enabled, @rate)",
                        args
                    );
                }
                else
                {
                    await Exec(
                        "UPDATE plans SET plan_key = @key, name = @name, display_price = @price, refresh_min_age_minutes = @minAge, refreshes_per_hour = @perHour, "
                            + "plan_rank = @rank, is_default = @isDefault, enabled = @enabled, rate_multiplier_percent = @rate WHERE id = @id",
                        args
                    );
                }
            },
            ct
        );
        rates?.Invalidate();
    }

    /// <summary>Deletes a plan. Refused (false) for the default plan or one that still has an active assignment; expired assignments are cleared with it.</summary>
    public async Task<bool> DeleteAsync(int planId, CancellationToken ct = default)
    {
        var deleted = false;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                deleted = false;
                var plan = await conn.QuerySingleOrDefaultAsync<Plan>(
                    new CommandDefinition(
                        $"SELECT {Columns} FROM plans WHERE id = @planId FOR UPDATE",
                        new { planId },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (plan is null || plan.IsDefault)
                {
                    return;
                }

                var active = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition(
                        "SELECT COUNT(*) FROM user_plans WHERE plan_id = @planId AND (ends_utc IS NULL OR ends_utc > @now)",
                        new { planId, now = Now },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (active > 0)
                {
                    return;
                }

                await conn.ExecuteAsync(
                    new CommandDefinition("DELETE FROM user_plans WHERE plan_id = @planId", new { planId }, tx, cancellationToken: ct)
                );
                await conn.ExecuteAsync(
                    new CommandDefinition("DELETE FROM plans WHERE id = @planId", new { planId }, tx, cancellationToken: ct)
                );
                deleted = true;
            },
            ct
        );
        if (deleted)
            rates?.Invalidate();
        return deleted;
    }
}
