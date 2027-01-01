using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Data;

public class MigrationRunnerTests
{
    [Fact]
    public async Task Applies_migrations_in_order_once_and_is_idempotent()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();

        // The app already migrated at startup; start from a clean database to observe the runner itself.
        foreach (
            var table in new[]
            {
                "user_feedback",
                "transfer_windows",
                "transfer_groups",
                "transfer_moves",
                "transfer_loads",
                "user_home_visit",
                "target_alerts",
                "user_targets",
                "user_target_groups",
                "verification_checks",
                "verification_images",
                "verification_attempts",
                "eligibility_rules",
                "push_subscription",
                "notification_delivery",
                "notification_message",
                "notification_pref",
                "notification_user_settings",
                "notification_template",
                "admin_queue_snoozes",
                "user_locale",
                "quota_plan_days",
                "game_row_history",
                "game_rows",
                "game_tables",
                "user_recent_search",
                "gift_receipt_seen",
                "app_settings",
                "change_events",
                "player_troops",
                "insight_baselines",
                "governor_verifications",
                "manager_switches",
                "view_as_sessions",
                "user_passwords",
                "password_links",
                "advisor_accounts",
                "site_requests",
                "governor_claims",
                "governor_links",
                "bear_hunt_entries",
                "bear_hunts",
                "images",
                "watchlist",
                "kingdom_snapshots",
                "alliance_roster_complete",
                "alliance_roster_days",
                "alliance_snapshots",
                "player_snapshots",
                "event_lineup_slots",
                "event_signups",
                "events",
                "schedule_reminders_sent",
                "schedule_unmapped",
                "schedule_mappings",
                "event_types",
                "gift_redeem_state",
                "gift_code_redemptions",
                "gift_code_players",
                "gift_code_runs",
                "gift_codes",
                "gift_code_sources",
                "player_removals",
                "player_removal_requests",
                "login_failures",
                "error_log",
                "app_log",
                "resource_views",
                "api_calls",
                "crawl_state",
                "crawl_calls",
                "crawl_queue",
                "search_rebuild_state",
                "search_alliances",
                "search_players",
                "ip_blocks",
                "request_log",
                "audit_log",
                "kvk_matchups",
                "data_reset_state",
                "job_status",
                "claim_run_codes",
                "claim_runs",
                "user_preference",
                "user_nav_seen",
                "changelog_entries",
                "alliance_accent",
                "verdict_feedback_daily",
                "feature_use",
            }
        )
            await db.ExecuteAsync($"DROP TABLE {table}");
        await db.ExecuteAsync("DROP TABLE site_settings");
        await db.ExecuteAsync("DROP TABLE admin_credentials");
        await db.ExecuteAsync("DROP TABLE data_protection_keys");
        await db.ExecuteAsync("DROP TABLE api_keys");
        await db.ExecuteAsync("DROP TABLE api_key_accounts");
        await db.ExecuteAsync("DROP TABLE auth_providers");
        await db.ExecuteAsync("DROP TABLE stored_resources");
        await db.ExecuteAsync("DROP TABLE refresh_log");
        await db.ExecuteAsync("DROP TABLE feature_acceptance");
        await db.ExecuteAsync("DROP TABLE feature_access");
        await db.ExecuteAsync("DROP TABLE app_flags");
        await db.ExecuteAsync("DROP TABLE user_plans");
        await db.ExecuteAsync("DROP TABLE plans");
        await db.ExecuteAsync("DROP TABLE user_roles");
        await db.ExecuteAsync("DROP TABLE roles");
        await db.ExecuteAsync("DROP TABLE user_logins");
        await db.ExecuteAsync("DROP TABLE users");
        await db.ExecuteAsync("DROP TABLE schema_migrations");

        var runner = new MigrationRunner(db, NullLogger<MigrationRunner>.Instance);

        Assert.Equal(
            [
                "0001_initial",
                "0002_data_protection_keys",
                "0003_reset_key_ring",
                "0004_api_keys",
                "0005_accounts",
                "0006_auth_providers",
                "0007_plans",
                "0008_stored_data",
                "0009_refresh_log",
                "0010_feature_access",
                "0011_app_flags",
                "0012_audit_log",
                "0013_request_log",
                "0014_ip_blocks",
                "0015_search_index",
                "0016_crawler",
                "0017_api_calls",
                "0018_resource_views",
                "0019_diagnostics",
                "0020_login_throttle",
                "0021_player_removals",
                "0022_gift_codes",
                "0023_gift_code_redeem",
                "0024_event_signups",
                "0025_history",
                "0026_bear_hunt",
                "0027_images",
                "0028_api_key_tier",
                "0029_user_home",
                "0030_governor_links",
                "0031_governor_claims",
                "0032_gift_redeem_reregister",
                "0033_site_requests",
                "0034_crawl_priority",
                "0035_api_key_account_groups",
                "0036_api_key_accounts",
                "0037_gift_source_kingshot_optimizer",
                "0038_gift_code_expiry_check",
                "0039_request_log_static_utc_index",
                "0040_advisor_accounts",
                "0041_gift_redemption_processing",
                "0042_search_rebuild_state",
                "0043_crawler_followup_window",
                "0044_kvk_matchups",
                "0045_data_reset",
                "0046_job_status",
                "0047_claim_runs",
                "0048_request_log_route",
                "0049_keyset_paging_indexes",
                "0050_user_preference",
                "0051_alliance_accent",
                "0052_view_as_user",
                "0053_password_signin",
                "0054_manager_role",
                "0055_governor_verifications",
                "0056_app_settings",
                "0057_user_locale",
                "0058_player_removals_self_service",
                "0059_insight_baselines",
                "0060_schedule_recurrence",
                "0061_quota_plan_days",
                "0062_game_data",
                "0063_admin_queue_snoozes",
                "0064_feature_access_grammar",
                "0065_eligibility_rules",
                "0066_schedule_mapping",
                "0067_notifications_core",
                "0068_verification_attempts",
                "0069_plans_rate_multiplier",
                "0070_changelog",
                "0071_intel_snapshot_columns",
                "0072_change_events",
                "0074_search_filters",
                "0075_user_recent_search",
                "0076_player_troops",
                "0079_signup_accounts",
                "0084_signup_waitlist",
                "0085_gift_receipts",
                "0086_verification_checks",
                "0087_gift_source_kingshot_net_api",
                "0088_removal_receipts",
                "0089_user_targets",
                "0090_push_subscription",
                "0092_user_pref_chat_format",
                "0094_schedule_view_audience",
                "0102_user_home_visit",
                "0104_feature_acceptance",
                "0105_feature_use",
                "0107_rebuild_search_fulltext",
                "0108_verdict_feedback",
                "0109_user_feedback",
                "0110_removal_hidden_name",
                "0120_transfer_feed",
            ],
            await runner.ApplyPendingAsync(CancellationToken.None)
        );
        Assert.Empty(await runner.ApplyPendingAsync(CancellationToken.None));

        var requestLogIndexes = await db.QueryAsync<string>(
            "SELECT index_name FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 'request_log'"
        );
        Assert.Contains("ix_request_log_static_utc", requestLogIndexes, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("ix_request_log_utc", requestLogIndexes, StringComparer.OrdinalIgnoreCase);

        var tables = await db.QueryAsync<string>("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE()");
        Assert.Contains("site_settings", tables, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("advisor_accounts", tables, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM schema_migrations WHERE version = 1"));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM api_key_accounts WHERE group_key = 'default'"));

        // A production run may finish ALTER TABLE before a long backfill loses its connection.
        // Re-running the migration must skip the existing columns and complete the data step.
        var attempted = new DateTime(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc);
        await db.ExecuteAsync(
            "INSERT INTO crawl_queue (resource_key, kind, due_utc, discovered_utc, last_attempt_utc, last_outcome) "
                + "VALUES ('kingdom:1', 'kingdom', @at, @at, @at, 'ok')",
            new { at = attempted }
        );
        await db.ExecuteAsync("DELETE FROM schema_migrations WHERE version = 34");
        Assert.Equal(["0034_crawl_priority"], await runner.ApplyPendingAsync(CancellationToken.None));
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>("SELECT queue_class FROM crawl_queue WHERE resource_key = 'kingdom:1'")
        );
        Assert.Equal(
            attempted,
            await db.QuerySingleOrDefaultAsync<DateTime>("SELECT last_fetched_utc FROM crawl_queue WHERE resource_key = 'kingdom:1'")
        );
    }
}
