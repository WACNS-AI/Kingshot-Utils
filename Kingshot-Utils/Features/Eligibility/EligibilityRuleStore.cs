using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Eligibility;

public enum RuleSaveResult
{
    Saved,
    Invalid,
    Missing,
}

/// <summary>
/// <c>eligibility_rules</c>: the rule rows, a short memory copy of them (<c>eligibility.cache_seconds</c>, dropped when a row is saved or
/// a site setting changes), and the one-time seed. The seed is idempotent (<c>INSERT IGNORE</c> per action key, so a row the owner
/// saved is never overwritten) and runs on first use, after the migrations. The two rows that replace the old
/// who-may gates (<c>giftcodes.register</c>, <c>signups.join</c>) start as <see cref="EligibilityRule.LegacyScope"/> rows: until the owner saves
/// them on /admin/eligibility, their scope and alliance list follow the old site settings, so those settings keep working for one release.
/// </summary>
public sealed class EligibilityRuleStore(
    IMySqlDb db,
    SafeSiteSettings siteSettings,
    ISettings settings,
    IDomainEventPublisher events,
    TimeProvider time
) : IDomainEventHandler<EligibilityRuleChanged>, IDomainEventHandler<SiteSettingsChanged>
{
    private sealed record Cached(IReadOnlyDictionary<string, EligibilityRule> Rules, DateTimeOffset Expires);

    private const string Columns =
        "action_key AS ActionKey, enabled AS Enabled, min_level AS MinLevel, own_only AS OwnOnly, other_min_level AS OtherMinLevel, scope AS Scope, "
        + "min_role AS MinRole, on_unknown AS OnUnknown, scope_alliances AS ScopeAlliances, legacy_scope AS LegacyScope, updated_utc AS UpdatedUtc";

    private sealed class Row
    {
        public string ActionKey { get; set; } = "";
        public bool Enabled { get; set; }
        public string MinLevel { get; set; } = "none";
        public bool OwnOnly { get; set; }
        public string OtherMinLevel { get; set; } = "none";
        public string Scope { get; set; } = EligibilityRule.Anyone;
        public int? MinRole { get; set; }
        public string OnUnknown { get; set; } = EligibilityRule.Deny;
        public string? ScopeAlliances { get; set; }
        public bool LegacyScope { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public EligibilityRule ToRule() =>
            new(ActionKey, Enabled, MinLevel, OwnOnly, OtherMinLevel, Scope, MinRole, OnUnknown, ScopeAlliances, LegacyScope, UpdatedUtc);
    }

    private readonly SemaphoreSlim _seedGate = new(1, 1);
    private volatile bool _seeded;
    private volatile Cached? _cache;
    private long _version;

    /// <summary>Every rule, with the old settings applied to a legacy-scope row, in the display order of <see cref="EligibilityActions.Seeded"/> (others by key).</summary>
    public async Task<IReadOnlyList<EligibilityRule>> ListAsync(CancellationToken ct = default) =>
        (await LoadAsync(ct)).Values.OrderBy(r => OrderOf(r.ActionKey)).ThenBy(r => r.ActionKey, StringComparer.Ordinal).ToList();

    /// <summary>The rule for an action, or null when there is no row (callers fail closed).</summary>
    public async Task<EligibilityRule?> GetAsync(string actionKey, CancellationToken ct = default) =>
        (await LoadAsync(ct)).GetValueOrDefault(actionKey);

    private static int OrderOf(string key)
    {
        var i = EligibilityActions.Seeded.ToList().IndexOf(key);
        return i < 0 ? int.MaxValue : i;
    }

    private async Task<IReadOnlyDictionary<string, EligibilityRule>> LoadAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (_cache is { } hit && hit.Expires > now)
            return hit.Rules;

        await EnsureSeededAsync(ct);
        var seen = Interlocked.Read(ref _version);
        var rows = (await db.QueryAsync<Row>($"SELECT {Columns} FROM eligibility_rules", readOnly: false, ct: ct)).Select(r => r.ToRule()).ToList();
        var site = rows.Any(r => r.LegacyScope) ? await siteSettings.GetAsync(ct) : null;
        var rules = rows.Select(r => r.LegacyScope && site is not null ? WithLegacyScope(r, site) : r).ToDictionary(r => r.ActionKey, StringComparer.Ordinal);

        var seconds = Math.Clamp(settings.Current(EligibilitySettings.CacheSeconds), 0, 600);
        if (seconds > 0 && seen == Interlocked.Read(ref _version))
            _cache = new Cached(rules, now + TimeSpan.FromSeconds(seconds));
        return rules;
    }

    /// <summary>The scope and alliance list of a legacy row, read from the old gate settings (the code defaults when a key was never saved).</summary>
    internal static EligibilityRule WithLegacyScope(EligibilityRule row, SiteSettings s)
    {
        var (audience, tags) = row.ActionKey switch
        {
            EligibilityActions.GiftCodesRegister => (s.GiftRedeemWhoMayRegister, s.GiftRedeemAllianceTags),
            EligibilityActions.SignupsJoin => (s.EventSignupWhoMay, s.EventAllianceTags),
            _ => (GiftRedeemAudience.Anyone, []),
        };
        return row with { Scope = ScopeOf(audience), ScopeAlliances = JoinTags(tags) };
    }

    internal static string ScopeOf(GiftRedeemAudience audience) =>
        audience switch
        {
            GiftRedeemAudience.HomeKingdom => EligibilityRule.HomeKingdom,
            GiftRedeemAudience.HomeAlliance => EligibilityRule.HomeAlliances,
            _ => EligibilityRule.Anyone,
        };

    private static string? JoinTags(IReadOnlyList<string> tags)
    {
        var text = string.Join(",", tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()));
        return text.Length == 0 ? null : text.Length > EligibilityRule.AlliancesMaxLength ? text[..EligibilityRule.AlliancesMaxLength] : text;
    }

    /// <summary>Inserts the seed rows that are missing. Safe to call any number of times, from any number of nodes.</summary>
    public async Task EnsureSeededAsync(CancellationToken ct = default)
    {
        if (_seeded)
            return;
        await _seedGate.WaitAsync(ct);
        try
        {
            if (_seeded)
                return;
            var site = await siteSettings.GetAsync(ct);
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var row in SeedRows(site, now))
            {
                await db.ExecuteAsync(
                    """
                    INSERT IGNORE INTO eligibility_rules
                        (action_key, enabled, min_level, own_only, other_min_level, scope, min_role, on_unknown, scope_alliances, legacy_scope, updated_utc)
                    VALUES (@ActionKey, @Enabled, @MinLevel, @OwnOnly, @OtherMinLevel, @Scope, @MinRole, @OnUnknown, @ScopeAlliances, @LegacyScope, @UpdatedUtc)
                    """,
                    row,
                    ct
                );
            }
            _seeded = true;
        }
        finally
        {
            _seedGate.Release();
        }
    }

    /// <summary>The defaults that reproduce today's behaviour (spec 5.4), the two gate rows taking their scope from the old settings.</summary>
    internal static IReadOnlyList<EligibilityRule> SeedRows(SiteSettings s, DateTime now) =>
        [
            Seed(EligibilityActions.GiftCodesRegister, "none", false, "none", ScopeOf(s.GiftRedeemWhoMayRegister), null, EligibilityRule.Allow, JoinTags(s.GiftRedeemAllianceTags), true, now),
            Seed(EligibilityActions.GiftCodesRedeemNow, "linked", true, "verified", EligibilityRule.Anyone, null, EligibilityRule.Allow, null, false, now),
            Seed(EligibilityActions.GiftCodesClaimAll, "verified", true, "verified", EligibilityRule.Anyone, null, EligibilityRule.Deny, null, false, now),
            Seed(EligibilityActions.GiftCodesAutoRedeem, "verified", true, "verified", EligibilityRule.Anyone, null, EligibilityRule.Deny, null, false, now),
            Seed(EligibilityActions.GiftCodesAllianceRedeem, "verified", false, "verified", EligibilityRule.MyAlliance, 4, EligibilityRule.Deny, null, false, now),
            Seed(EligibilityActions.SignupsJoin, "none", false, "none", ScopeOf(s.EventSignupWhoMay), null, EligibilityRule.Allow, JoinTags(s.EventAllianceTags), true, now),
            Seed(EligibilityActions.SignupsManage, "verified", false, "verified", EligibilityRule.MyAlliance, 4, EligibilityRule.Deny, null, false, now),
        ];

    private static EligibilityRule Seed(string key, string min, bool ownOnly, string other, string scope, int? role, string onUnknown, string? alliances, bool legacy, DateTime now) =>
        new(key, true, min, ownOnly, other, scope, role, onUnknown, alliances, legacy, now);

    /// <summary>Saves the owner's edit of one row (clearing its legacy-scope flag) and drops the caches.</summary>
    public async Task<(RuleSaveResult Result, string? Error)> SaveAsync(EligibilityRule rule, CancellationToken ct = default)
    {
        var problem = rule.Problem();
        if (problem is not null)
            return (RuleSaveResult.Invalid, problem);
        await EnsureSeededAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var alliances = string.IsNullOrWhiteSpace(rule.ScopeAlliances) ? null : rule.ScopeAlliances.Trim();
        var changed = await db.ExecuteAsync(
            """
            UPDATE eligibility_rules
            SET enabled = @Enabled, min_level = @MinLevel, own_only = @OwnOnly, other_min_level = @OtherMinLevel, scope = @Scope,
                min_role = @MinRole, on_unknown = @OnUnknown, scope_alliances = @alliances, legacy_scope = 0, updated_utc = @now
            WHERE action_key = @ActionKey
            """,
            new
            {
                rule.ActionKey,
                rule.Enabled,
                rule.MinLevel,
                rule.OwnOnly,
                rule.OtherMinLevel,
                rule.Scope,
                rule.MinRole,
                rule.OnUnknown,
                alliances,
                now,
            },
            ct
        );
        if (changed == 0)
        {
            // MySQL reports 0 for "matched, nothing differed" only with a flag we do not set; a miss means the key is unknown.
            if (await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM eligibility_rules WHERE action_key = @key", new { key = rule.ActionKey }, ct) == 0)
                return (RuleSaveResult.Missing, null);
        }
        Drop();
        await events.PublishAsync(new EligibilityRuleChanged(rule.ActionKey, now), ct);
        return (RuleSaveResult.Saved, null);
    }

    /// <summary>Action keys that have no row (the admin page shows them red; callers fail closed).</summary>
    public async Task<IReadOnlyList<string>> MissingSeedKeysAsync(CancellationToken ct = default)
    {
        var have = await LoadAsync(ct);
        return EligibilityActions.Seeded.Where(k => !have.ContainsKey(k)).ToList();
    }

    private void Drop()
    {
        Interlocked.Increment(ref _version);
        _cache = null;
    }

    public Task HandleAsync(EligibilityRuleChanged e, CancellationToken ct)
    {
        Drop();
        return Task.CompletedTask;
    }

    public Task HandleAsync(SiteSettingsChanged e, CancellationToken ct)
    {
        Drop();
        return Task.CompletedTask;
    }
}
