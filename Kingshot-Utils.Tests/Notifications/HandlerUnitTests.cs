using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Notifications.Handlers;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Notifications;

/// <summary>A notifier that remembers what it was asked to publish.</summary>
internal sealed class CapturingNotifier : INotifier
{
    public List<NotificationIntent> Published { get; } = [];

    public Task<NotifyResult> PublishAsync(NotificationIntent intent, CancellationToken ct = default)
    {
        Published.Add(intent);
        return Task.FromResult(new NotifyResult(NotifyOutcome.Created, Published.Count));
    }

    public Task<int> CancelBySubjectAsync(string governorId, CancellationToken ct = default) => Task.FromResult(0);

    public Task<int> CancelForUserAsync(long userId, string typeKey, string? governorId, CancellationToken ct = default) => Task.FromResult(0);

    public Task<int> CancelByDedupeAsync(string typeKey, string dedupeKey, CancellationToken ct = default) => Task.FromResult(0);

    public Task<NotifyResult> PublishToUserAsync(NotificationIntent intent, long userId, IReadOnlyDictionary<string, object?> recipientArgs, CancellationToken ct = default) =>
        Task.FromResult(new NotifyResult(NotifyOutcome.Created, 1));
}

/// <summary>Settings that answer with the catalog default unless a value was set: no database.</summary>
internal sealed class DefaultSettings : ISettings
{
    public Dictionary<string, object> Overrides { get; } = [];

    public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

    public T Current<T>(SettingKey<T> key) => (T)(Overrides.TryGetValue(key.Key, out var v) ? v : SettingsCatalog.Find(key.Key).Default!);

    public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

    public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
}

/// <summary>A database that holds nothing: every read is empty and every write changes no row.</summary>
internal sealed class EmptyDb : IMySqlDb
{
    public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => Task.FromResult(0);

    public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => Task.FromResult<T?>(default);

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<T>>([]);

    public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) => Task.FromResult<T?>(default);

    public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => Task.CompletedTask;

    public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
}

/// <summary>The handlers and what they build, the template preview and the per-channel arguments: nothing here needs a database.</summary>
public sealed partial class HandlerUnitTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static EventType TypeOf(long id = 3, bool teams = true) =>
        new(
            id,
            "swordland",
            new Dictionary<string, string> { ["en"] = "Swordland Showdown", ["ar"] = "معركة السيوف" },
            new Dictionary<string, string>(),
            true,
            0,
            teams,
            2,
            3,
            5,
            0,
            60,
            60,
            false,
            false,
            false,
            10,
            false,
            10,
            true,
            null
        );

    private static EventTypeStore Types() => new(new EmptyDb(), TimeProvider.System);

    // ---- builders ----

    [Fact]
    public void A_new_event_is_one_message_that_ends_when_the_event_starts_and_names_the_type_in_each_language()
    {
        var starts = Now.AddDays(1);
        var intent = EventNotifications.NewEvent(new EventScheduled(7, "abc23456yz", 3, "swordland", starts, Now), TypeOf());
        Assert.Equal(NotifyTypes.EventNew, intent.TypeKey);
        Assert.Equal("evt-new:7", intent.DedupeKey);
        Assert.Equal(NotifyScope.Users, intent.Scope);
        Assert.Equal("7", intent.ScopeRef);
        Assert.Equal("/sign-ups/abc23456yz", intent.Url);
        Assert.Equal(starts, intent.EventUtc);
        Assert.Equal(starts, intent.ExpiresUtc);
        Assert.Equal("Swordland Showdown", intent.Args["name"]);
        Assert.Equal("معركة السيوف", intent.Args["name.ar"]);
        Assert.Null(intent.SubjectGovernorId);
    }

    [Fact]
    public void A_starting_soon_message_says_the_minutes_left_and_is_keyed_by_event_and_lead()
    {
        var intent = EventNotifications.StartingSoon(new EventStartingSoon(7, "abc23456yz", 3, "swordland", Now.AddMinutes(30), Now), TypeOf());
        Assert.Equal(NotifyTypes.ScheduleStarting, intent.TypeKey);
        Assert.Equal("starting:7:30", intent.DedupeKey);
        Assert.Equal("event:7", intent.ScopeRef);
        Assert.Equal(30, intent.Args["n"]);
        Assert.Equal(Now.AddMinutes(30), intent.ExpiresUtc);

        // Less than a minute left still says one.
        Assert.Equal(1, EventNotifications.StartingSoon(new EventStartingSoon(8, "c", 3, "s", Now.AddSeconds(20), Now), null).Args["n"]);
        Assert.Equal(1, EventNotifications.LeadMinutes(Now.AddMinutes(-5), Now));
    }

    [Fact]
    public void A_type_that_was_deleted_still_gets_a_message_named_by_its_slug()
    {
        var intent = EventNotifications.StartingSoon(new EventStartingSoon(7, "c", 99, "gone-type", Now.AddMinutes(10), Now), null);
        Assert.Equal("gone-type", intent.Args["name"]);
    }

    [Fact]
    public void A_lineup_message_names_the_event_links_to_the_lineup_and_holds_no_player()
    {
        var intent = EventNotifications.Lineup(new LineupPublished(7, "abc23456yz", 3, Now), TypeOf());
        Assert.Equal("lineup:7", intent.DedupeKey);
        Assert.Equal("7", intent.ScopeRef);
        Assert.Equal("/sign-ups/abc23456yz/lineup", intent.Url);
        Assert.Null(intent.SubjectGovernorId);
        Assert.DoesNotContain(intent.Args.Keys, k => k is "team" or "row" or "variant");
    }

    [Fact]
    public void A_bear_message_is_keyed_by_the_hunt_and_links_to_it()
    {
        var intent = EventNotifications.BearResults(new BearHuntResultsSaved(12, Now.AddHours(-1), 5_000_000, 20, Now));
        Assert.Equal("bear:12", intent.DedupeKey);
        Assert.Equal("12", intent.ScopeRef);
        Assert.Equal("/bear-hunt/12", intent.Url);
        Assert.Equal(Now.AddHours(-1), intent.EventUtc);
    }

    [Fact]
    public void A_removal_notice_goes_to_the_owners_and_holds_no_governor_id()
    {
        var intent = AccountNotifications.RemovalRequested(new RemovalRequested(5, "183828662", Now));
        Assert.Equal(NotifyScope.Owner, intent.Scope);
        Assert.Equal("removal:5", intent.DedupeKey);
        Assert.Null(intent.SubjectGovernorId);
        var everything = intent.DedupeKey + intent.Url + intent.ScopeRef + string.Join(",", intent.Args.Select(a => a.Key + "=" + a.Value));
        Assert.DoesNotContain("183828662", everything);
    }

    [Fact]
    public void An_expiring_code_says_the_hours_left_rounded_up_and_ends_with_the_code()
    {
        var intent = AccountNotifications.CodeExpiring(new GiftCodeExpiringSoon(9, "WINTER", Now.AddMinutes(330), 6, Now));
        Assert.Equal("code-exp:9:6", intent.DedupeKey);
        Assert.Equal("9", intent.ScopeRef);
        Assert.Equal(6, intent.Args["n"]);
        Assert.Equal("WINTER", intent.Args["code"]);
        Assert.Equal(Now.AddMinutes(330), intent.ExpiresUtc);
        Assert.Equal(1, AccountNotifications.CodeExpiring(new GiftCodeExpiringSoon(9, "W", Now.AddMinutes(10), 6, Now)).Args["n"]);
    }

    [Fact]
    public void A_claim_answer_keeps_the_owners_note_in_the_inbox_only()
    {
        var approved = AccountNotifications.ClaimDecided(new ClaimDecided(4, 21, "183828662", true, Now), "ignored");
        Assert.Equal("claim:4", approved.DedupeKey);
        Assert.Equal(NotifyScope.User, approved.Scope);
        Assert.Equal("21", approved.ScopeRef);
        Assert.Equal("approved", approved.Args[NotifyArgs.Variant]);
        Assert.DoesNotContain(approved.Args.Keys, k => k.StartsWith(NotifyArgs.InboxOnlyPrefix, StringComparison.Ordinal));

        var rejected = AccountNotifications.ClaimDecided(new ClaimDecided(5, 21, "183828662", false, Now), " The screenshot is blurry. ");
        Assert.Equal("rejected", rejected.Args[NotifyArgs.Variant]);
        Assert.Equal("The screenshot is blurry", rejected.Args["inbox_note"]);
        Assert.Equal("rejected_nonote", AccountNotifications.ClaimDecided(new ClaimDecided(6, 21, "1", false, Now), "  ").Args[NotifyArgs.Variant]);

        var stored = NotificationJson.Read(NotificationJson.Serialize(rejected.Args));
        var inbox = NotifyArgs.ForChannel(ChannelKeys.InApp, stored);
        Assert.Equal("rejected", inbox["variant"]);
        Assert.Equal("The screenshot is blurry", inbox["inbox_note"]);
        Assert.DoesNotContain(NotifyArgs.PushVariant, inbox.Keys);

        var push = NotifyArgs.ForChannel(ChannelKeys.Push, stored);
        Assert.DoesNotContain("inbox_note", push.Keys);
        Assert.DoesNotContain("variant", push.Keys);
        Assert.DoesNotContain(NotifyArgs.PushVariant, push.Keys);
    }

    [Fact]
    public void A_push_variant_with_text_replaces_the_variant_for_other_channels()
    {
        var args = new Dictionary<string, string> { ["variant"] = "full", ["push_variant"] = "short", ["inbox_secret"] = "x", ["name"] = "n" };
        var push = NotifyArgs.ForChannel(ChannelKeys.DiscordWebhook, args);
        Assert.Equal("short", push["variant"]);
        Assert.Equal("n", push["name"]);
        Assert.Equal(2, push.Count);
        Assert.Equal(3, NotifyArgs.ForChannel(ChannelKeys.InApp, args).Count);
        Assert.Equal(4, args.Count); // the stored arguments are not changed
    }

    // ---- handlers ----

    [Fact]
    public async Task The_handlers_publish_exactly_one_intent_each()
    {
        var n = new CapturingNotifier();
        var settings = new DefaultSettings();
        settings.Overrides[NotifySettings.EventNewIncludeRuleCreated.Key] = true;
        await new NotifyOnEventScheduled(n, Types(), settings).HandleAsync(new EventScheduled(1, "c", 3, "s", Now.AddHours(2), Now, FromRule: true), default);
        await new NotifyOnEventStartingSoon(n, Types()).HandleAsync(new EventStartingSoon(1, "c", 3, "s", Now.AddMinutes(30), Now), default);
        await new NotifyOnLineupPublished(n, Types()).HandleAsync(new LineupPublished(1, "c", 3, Now), default);
        await new NotifyOnBearHuntResults(n).HandleAsync(new BearHuntResultsSaved(1, Now, null, 0, Now), default);
        await new NotifyOnRemovalRequested(n).HandleAsync(new RemovalRequested(1, "1", Now), default);
        await new NotifyOnGiftCodeExpiring(n).HandleAsync(new GiftCodeExpiringSoon(1, "C", Now.AddHours(3), 6, Now), default);
        Assert.Equal(
            [NotifyTypes.EventNew, NotifyTypes.ScheduleStarting, NotifyTypes.LineupPublished, NotifyTypes.BearResults, NotifyTypes.AdminRemoval, NotifyTypes.GiftCodeExpiring],
            n.Published.Select(p => p.TypeKey).ToList()
        );
        Assert.All(n.Published, p => Assert.InRange(p.DedupeKey.Length, 1, Notifier.MaxKeyLength));
    }

    [Fact]
    public async Task An_event_made_by_a_repeat_rule_is_quiet_unless_the_owner_asks_for_it()
    {
        var n = new CapturingNotifier();
        var settings = new DefaultSettings();
        var handler = new NotifyOnEventScheduled(n, Types(), settings);
        await handler.HandleAsync(new EventScheduled(1, "c", 3, "s", Now.AddHours(2), Now, FromRule: true), default);
        Assert.Empty(n.Published);
        await handler.HandleAsync(new EventScheduled(2, "c", 3, "s", Now.AddHours(2), Now, FromRule: false), default);
        Assert.Single(n.Published);

        settings.Overrides[NotifySettings.EventNewIncludeRuleCreated.Key] = true;
        await handler.HandleAsync(new EventScheduled(3, "c", 3, "s", Now.AddHours(2), Now, FromRule: true), default);
        Assert.Equal(2, n.Published.Count);
    }

    // ---- the new events and settings ----

    [Fact]
    public void Every_handled_event_has_a_handler_registered_by_this_feature()
    {
        var services = new ServiceCollection().AddNotifications();
        foreach (var e in NotificationCatalog.HandledEvents)
        {
            var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(e);
            Assert.Contains(services, d => d.ServiceType == handlerType && d.ImplementationType?.Namespace == "Kingshot_Utils.Features.Notifications.Handlers");
        }

        Assert.Contains(typeof(ClaimDecided), NotificationCatalog.HandledEvents);
        Assert.Contains(typeof(GiftCodeExpiringSoon), NotificationCatalog.HandledEvents);
        Assert.DoesNotContain(typeof(EventStartingSoon), NotificationCatalog.IgnoredEvents.Keys);
        Assert.DoesNotContain(NotificationCatalog.IgnoredEvents.Values, v => v.Contains("S6-1b", StringComparison.Ordinal));
    }

    [Fact]
    public void The_new_settings_are_in_the_catalog_with_the_spec_defaults()
    {
        Assert.Equal(false, SettingsCatalog.Find("notify.event_new.include_rule_created").Default);
        Assert.Equal(true, SettingsCatalog.Find("notify.jobs.code_expiring.enabled").Default);
        Assert.Equal(10, SettingsCatalog.Find("notify.code_expiring.tick_minutes").Default);
        Assert.Equal<int[]>([6], ((IReadOnlyList<int>)SettingsCatalog.Find("notify.code_expiring.lead_hours").Default!).ToArray());
        Assert.Equal(NotifySettings.AlertsGroup, SettingsCatalog.Find("notify.code_expiring.lead_hours").Group);
        Assert.Equal(50, SettingsCatalog.Find("notify.log.page_size").Default);
        Assert.Equal(10000, SettingsCatalog.Find("notify.log.export_max_rows").Default);
    }

    [Fact]
    public void The_expiry_windows_give_each_code_the_smallest_lead_that_covers_it()
    {
        Assert.Equal<(int, int)[]>([(6, 0), (24, 6)], GiftCodeExpiryReminderJob.Windows([24, 6, 6, 0, -3]).ToArray());
        Assert.Equal<(int, int)[]>([(6, 0)], GiftCodeExpiryReminderJob.Windows([6]).ToArray());
        Assert.Empty(GiftCodeExpiryReminderJob.Windows([]));
    }

    // ---- who gets what ----

    [Fact]
    public void A_signed_up_player_is_told_their_place_the_captain_theirs_and_everyone_else_that_they_are_not_in()
    {
        var type = TypeOf(teams: true); // 2 teams, 3 rows each
        var placed = LineupAudience.SlotArgs(new SignedUpUser { Team = 2, RowNo = 3 }, type);
        Assert.Equal("placed", placed["variant"]);
        Assert.Equal(2, placed["team"]);
        Assert.Equal(3, placed["row"]);

        var captain = LineupAudience.SlotArgs(new SignedUpUser { Team = 1, RowNo = 0, Captain = true }, type);
        Assert.Equal("captain", captain["variant"]);
        Assert.Equal(1, captain["team"]);
        Assert.DoesNotContain("row", captain.Keys);

        foreach (var s in new[]
        {
            new SignedUpUser { Team = null, RowNo = null }, // no slot
            new SignedUpUser { Team = 0, RowNo = 0 }, // bench
            new SignedUpUser { Team = 3, RowNo = 1 }, // team outside the type
            new SignedUpUser { Team = 1, RowNo = 4 }, // row outside the type
        })
            Assert.Equal("bench", LineupAudience.SlotArgs(s, type)["variant"]);
        Assert.Equal("bench", LineupAudience.SlotArgs(new SignedUpUser { Team = 1, RowNo = 1 }, TypeOf(teams: false))["variant"]);
        Assert.Equal("bench", LineupAudience.SlotArgs(new SignedUpUser { Team = 1, RowNo = 1 }, null)["variant"]);
    }

    [Fact]
    public void The_message_source_is_read_back_from_the_reference()
    {
        Assert.Equal(7, NotifyRefs.EventId(NotifyRefs.Event(7)));
        Assert.Null(NotifyRefs.EventId("7"));
        Assert.Null(NotifyRefs.EventId("event:x"));
        Assert.Null(NotifyRefs.EventId(null));
        Assert.Equal(12, NotifyRefs.PlainId("12"));
        Assert.Null(NotifyRefs.PlainId("-1"));
        Assert.Null(NotifyRefs.PlainId("event:7"));
    }

    // ---- text ----

    [Fact]
    public async Task The_renderer_reads_the_name_in_the_recipients_language_and_the_variant_body()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var renderer = new NotificationRenderer(new NotificationCatalog(), new NotificationStore(new EmptyDb()), new DefaultSettings(), cache);
        IReadOnlyDictionary<string, string> args = new Dictionary<string, string>
        {
            ["name"] = "Swordland Showdown",
            ["name.ar"] = "معركة السيوف",
            ["variant"] = "placed",
            ["team"] = "2",
            ["row"] = "3",
        };

        RenderRequest Request(string culture) =>
            new(NotifyTypes.LineupPublished, "lineup:7", args, [], 1, "/sign-ups/x/lineup", null, culture, "UTC", new ChannelLimits(0, 0), false, "Kingshot Utils");

        var en = await renderer.RenderAsync(Request("en"), default);
        Assert.Equal("Lineup posted for Swordland Showdown. You're in Team 2, row 3.", en.Body);
        var ar = await renderer.RenderAsync(Request("ar"), default);
        Assert.Contains("معركة السيوف", ar.Body);
        Assert.DoesNotContain("Swordland", ar.Body);
        Assert.True(ar.IsRtl);
    }

    [Fact]
    public async Task A_claim_answer_reads_differently_in_the_inbox_and_on_a_lock_screen()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var renderer = new NotificationRenderer(new NotificationCatalog(), new NotificationStore(new EmptyDb()), new DefaultSettings(), cache);
        var stored = NotificationJson.Read(NotificationJson.Serialize(AccountNotifications.ClaimDecided(new ClaimDecided(1, 2, "3", false, Now), "Send a clearer image").Args));

        async Task<RenderedMessage> RenderAsync(string channel) =>
            await renderer.RenderAsync(
                new RenderRequest(NotifyTypes.ClaimDecided, "claim:1", NotifyArgs.ForChannel(channel, stored), [], 1, "/account", null, "en", "UTC", new ChannelLimits(0, 0), false, "Kingshot Utils"),
                default
            );

        Assert.Equal("Your claim was not approved: Send a clearer image.", (await RenderAsync(ChannelKeys.InApp)).Body);
        var push = await RenderAsync(ChannelKeys.Push);
        Assert.Equal("Your claim has an answer.", push.Body);
        Assert.DoesNotContain("clearer", push.Title + push.Body);
    }

    // ---- templates ----

    [Fact]
    public void A_template_preview_uses_the_override_else_the_built_in_text_and_leaves_out_unknown_names()
    {
        var type = NotificationCatalog.All.Single(t => t.Key == NotifyTypes.ScheduleStarting);
        var (title, body) = NotifyTemplatePreview.Render(type, "en", "", "");
        Assert.Equal("Starting soon", title);
        Assert.Equal("Swordland Showdown starts in 30 min.", body);

        var custom = NotifyTemplatePreview.Render(type, "en", "Get ready", "{name} in {n} minutes, {nonsense}!");
        Assert.Equal("Get ready", custom.Title);
        Assert.Equal("Swordland Showdown in 30 minutes, !", custom.Body);
        Assert.Equal(["nonsense"], NotifyTemplatePreview.UnknownPlaceholders("{name} {nonsense} {nonsense} {n}"));
        Assert.Empty(NotifyTemplatePreview.UnknownPlaceholders(null));

        var ar = NotifyTemplatePreview.Render(type, "ar", "", "");
        Assert.NotEqual(body, ar.Body);
        Assert.DoesNotContain("{", ar.Body);
    }

    [Fact]
    public void A_merged_preview_shows_the_merged_body_and_a_type_without_one_shows_its_own()
    {
        var codes = NotificationCatalog.All.Single(t => t.Key == NotifyTypes.GiftCodeNew);
        Assert.Equal("3 new gift codes: KS2027, KS2028, KS2029", NotifyTemplatePreview.Render(codes, "en", "", "", merged: true).Body);
        var claim = NotificationCatalog.All.Single(t => t.Key == NotifyTypes.ClaimDecided);
        Assert.Equal("Your claim has an answer.", NotifyTemplatePreview.Render(claim, "en", "", "", merged: true).Body);
    }

    [Fact]
    public void A_template_is_refused_past_the_column_sizes_and_a_gap_is_one_language_filled_and_another_not()
    {
        Assert.Null(NotifyTemplatePreview.Problem(new string('a', 120), new string('b', 300)));
        Assert.Equal("title", NotifyTemplatePreview.Problem(new string('a', 121), ""));
        Assert.Equal("body", NotifyTemplatePreview.Problem("", new string('b', 301)));
        Assert.True(NotifyTemplatePreview.HasGap([("Hello", ""), ("", "")]));
        Assert.True(NotifyTemplatePreview.HasGap([("", "Hello"), ("x", "y")]) == false);
        Assert.False(NotifyTemplatePreview.HasGap([("", ""), ("", "")]));
        Assert.False(NotifyTemplatePreview.HasGap([("a", "b")]));
    }

    // ---- send log export ----

    [Fact]
    public void The_log_export_has_the_pages_columns_only_and_cannot_run_as_a_formula()
    {
        var csv = NotifyLogCsv.Build(
            [
                new LogRow { Id = 1, CreatedUtc = Now, TypeKey = NotifyTypes.GiftCodeNew, Channel = ChannelKeys.Push, UserId = 42, Status = "sent", Attempts = 1 },
                new LogRow { Id = 2, CreatedUtc = Now, TypeKey = NotifyTypes.AdminRemoval, Channel = ChannelKeys.DiscordWebhook, TargetId = 9, Status = "skipped", SkipReason = "=cmd|' /c calc'!A0", Attempts = 0 },
            ]
        );
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("time_utc,type,channel,recipient,status,reason,attempts", lines[0]);
        Assert.Equal("2026-12-07 12:00:00,gift.code.new,push,42,sent,,1", lines[1]);
        Assert.StartsWith("2026-12-07 12:00:00,admin.removal,discord_webhook,target 9,skipped,'=cmd", lines[2]);
        Assert.Equal("\"a,b\"", NotifyLogCsv.Cell("a,b"));
        Assert.Equal("'+1", NotifyLogCsv.Cell("+1"));
    }

    // ---- text exists in both languages ----

    private static Dictionary<string, string> Resx(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        return XDocument
            .Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholders();

    [GeneratedRegex(@"L\[""([A-Za-z0-9_.]+)""\]")]
    private static partial Regex LiteralKeys();

    [Theory]
    [InlineData("Notify.Type.lineup.published.Body.placed")]
    [InlineData("Notify.Type.lineup.published.Body.captain")]
    [InlineData("Notify.Type.lineup.published.Body.bench")]
    [InlineData("Notify.Type.bear.results.Body.rank")]
    [InlineData("Notify.Type.claim.decided.Body.approved")]
    [InlineData("Notify.Type.claim.decided.Body.rejected")]
    [InlineData("Notify.Type.claim.decided.Body.rejected_nonote")]
    public void Each_body_variant_has_text_in_both_languages_with_the_same_placeholders(string key)
    {
        var en = Resx("SharedResource.resx");
        var ar = Resx("SharedResource.ar.resx");
        Assert.True(en.TryGetValue(key, out var e) && e.Length > 0, key + " (en)");
        Assert.True(ar.TryGetValue(key, out var a) && a.Length > 0, key + " (ar)");
        Assert.Equal(Placeholders().Matches(e!).Select(m => m.Value).Order(), Placeholders().Matches(a!).Select(m => m.Value).Order());
    }

    [Fact]
    public void Every_variant_the_audiences_and_handlers_can_name_has_body_text()
    {
        var en = Resx("SharedResource.resx");
        foreach (var variant in new[] { LineupAudience.Placed, LineupAudience.Captain, LineupAudience.Bench })
            Assert.Contains($"Notify.Type.lineup.published.Body.{variant}", en.Keys);
        Assert.Contains($"Notify.Type.bear.results.Body.{BearResultsAudience.WithRank}", en.Keys);
        foreach (var variant in new[] { AccountNotifications.Approved, AccountNotifications.Rejected, AccountNotifications.RejectedNoNote })
            Assert.Contains($"Notify.Type.claim.decided.Body.{variant}", en.Keys);
    }

    [Theory]
    [InlineData("Templates.cshtml")]
    [InlineData("Log.cshtml")]
    public void Every_literal_text_key_of_the_new_admin_pages_exists_in_both_languages(string view)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Features", "Notifications")))
            dir = dir.Parent;
        var html = File.ReadAllText(Path.Combine(dir!.FullName, "Kingshot-Utils", "Features", "Notifications", "Views", "AdminNotifications", view));
        var en = Resx("SharedResource.resx");
        var ar = Resx("SharedResource.ar.resx");
        var keys = LiteralKeys().Matches(html).Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            Assert.Contains(key, en.Keys);
            Assert.Contains(key, ar.Keys);
        }

        // Keys built from a type, channel, status or error name.
        foreach (var status in new[] { "queued", "deferred", "sent", "failed", "skipped" })
        {
            Assert.Contains("Admin.Notify.Log.Status." + status, en.Keys);
            Assert.Contains("Admin.Notify.Log.Status." + status, ar.Keys);
        }

        foreach (var error in new[] { "title", "body" })
        {
            Assert.Contains("Admin.Notify.Templates.Error." + error, ar.Keys);
            Assert.Contains("Admin.Notify.Templates.Error." + error, en.Keys);
        }
    }

    [Fact]
    public void The_new_admin_pages_are_in_the_menu_and_the_page_search_in_both_languages()
    {
        var nav = Kingshot_Utils.Admin.AdminNavigation.Categories.Single(c => c.Id == "notifications").Sections;
        Assert.Contains(nav, s => s is { Id: "notifytemplates", Href: "/admin/notifications/templates" });
        Assert.Contains(nav, s => s is { Id: "notifylog", Href: "/admin/notifications/log" });
        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var res = Resx(file);
            foreach (var id in new[] { "notifytemplates", "notifylog" })
            {
                Assert.True(res.ContainsKey($"Page.admin-{id}.Words"), id);
                Assert.All(nav.Where(s => s.Id == id), s => Assert.True(res.ContainsKey(s.LabelKey), s.LabelKey));
            }
        }
    }
}
