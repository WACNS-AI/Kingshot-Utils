# Transfers Feed Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show who moved between kingdoms in every transfer, from the MightPulse transfer calls, off until the owner switches it on.

**Architecture:** A leader-only job reads the list of transfers and one answer per transfer group into own tables. Pages read those tables; a kingdom no stored group covers is read once through the visitor lane when its page is opened. The page loader, the admin page and the test read are shared parts (`Features/Feeds`) that the appointments and maps PRs reuse.

**Tech Stack:** .NET 10, ASP.NET Core MVC, Dapper through `IMySqlDb`, MySQL 8.4, xUnit.

**Spec:** `docs/superpowers/specs/2027-01-01-kingdom-feeds-design.md` (sections 3, 4, 7, 8). Read it and `docs/adding-a-feature.md` first.

## Global Constraints

- Every rule, source and limit is a catalog setting (`SettingDef`), never a constant in the feature. Defaults are the spec's tables, verbatim.
- `transfers.enabled` is `false` by default. Off: no job request, no page (404), no section on the kingdom page, no page load.
- No source pauses itself. A failure is logged, shown in admin, and tried again at the next interval.
- Visitor-facing text never names MightPulse. Admin text may.
- Every new resource key is in `SharedResource.resx` and `SharedResource.ar.resx`. Arabic is real Arabic, not English.
- CSS: logical properties only, existing tokens. No new script unless a task says so.
- SQL only in stores. Times are UTC `DATETIME(6)`; dates are passed as `DateTime` with `Kind = Utc`.
- Removed players are filtered before saving and again when reading (`IPlayerPrivacy`). A class that lists players carries `[ListsPlayers(...)]`.
- The feed writes no `change_events` and sends no alert.
- Never commit a key or a real player's data: fixtures use the docs' made-up values.
- Never start a browser on this PC. Journeys run on CI only.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<classes>" -- xUnit.MaxParallelThreads=2`, run from the worktree root. Small filters only; the disk is nearly full.
- Commit messages: `feat:`/`test:`/`docs:` style, no attribution lines. Do not push.

## Review Focus

1. A bot or a crawler opens `/kingdoms/1..2600/transfers`: not one request goes out (Task 4).
2. A visitor leaves before a slow page load ends: the answer is still saved, and the next visitor sees it with no second request (Task 4).
3. A player returns home during the transfer: the next read drops the row, and an unchanged answer writes nothing (Task 2).
4. An answer lacks a field, has a string where a number was, or a row without a governor ID: the read succeeds, the row is skipped or the value is "not available" (Tasks 1, 2).
5. A removed player is in a stored month: gone from both pages, from the kingdom page's arrivals, and from the table after an opt-out (Tasks 2, 5).

---

### Task 1: API calls, settings, planner lines

**Files:**
- Create: `Kingshot-Utils/MightPulse/Dtos/TransferDtos.cs`, `Kingshot-Utils/Features/Transfers/TransferSettings.cs`, `Kingshot-Utils/Features/Transfers/TransferQuotaConsumers.cs`
- Modify: `MightPulse/IMightPulseClient.cs`, `MightPulseHttpClient.cs`, `ResilientMightPulseClient.cs`, `MightPulseServiceCollectionExtensions.cs`, `ApiCallLog.cs` (`ApiCallSource`), `Storage/MightPulseResource.cs`, `Features/Quota/QuotaSettings.cs` (`QuotaKinds`), `Features/Quota/QuotaModel.cs` + `QuotaFactsService.cs`, both resx files
- Test: `Kingshot-Utils.Tests/MightPulse/TransferCallsTests.cs`, `Kingshot-Utils.Tests/Transfers/TransferQuotaTests.cs`, fixtures `Fixtures/transfers_index.json`, `transfers_group.json`, `transfers_kingdom.json`; `Infrastructure/FakeMightPulseClient.cs`; `Quota/QuotaArchitectureTests.cs` (`Exempt`)

**Interfaces — Produces:**

```csharp
// Dtos/TransferDtos.cs. Every record has: [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }  (used by the test read)
public record TransferIndexDto { bool? Ok; int? Count; IReadOnlyList<TransferMonthDto>? Transfers; }
public record TransferMonthDto { string? Month; string? Name; double? StartsAt; double? EndsAt; bool? Live; IReadOnlyList<TransferGroupRefDto>? Groups; double? UpdatedAt; }
public record TransferGroupRefDto { int? Group; int? FirstKingdom; int? LastKingdom; }
public record TransferGroupDto { bool? Ok; string? Month; string? Name; double? StartsAt; double? EndsAt; bool? Live; TransferGroupRefDto? Group; double? UpdatedAt; int? Count; long? Power; IReadOnlyList<TransferMoveDto>? Transfers; }
public record KingdomTransfersDto { bool? Ok; long? Kid; string? Month; string? Name; double? StartsAt; double? EndsAt; bool? Live; TransferGroupRefDto? Group; double? UpdatedAt; TransferTotalsDto? Totals; IReadOnlyList<TransferMoveDto>? In; IReadOnlyList<TransferMoveDto>? Out; }
public record TransferTotalsDto { int? In; int? Out; int? Net; long? PowerIn; long? PowerOut; }
public record TransferMoveDto { long? Uid; long? GovernorId; string? NickName; string? AllianceAbbr; long? Power; int? TownCenterLevel; int? FromKingdom; int? ToKingdom; double? SeenAt; string? AvatarUrl; }

// IMightPulseClient
Task<MightPulseResult<TransferIndexDto>> GetTransfersAsync(CallPriority priority = CallPriority.Interactive, CancellationToken ct = default);          // GET /transfers
Task<MightPulseResult<TransferGroupDto>> GetTransferGroupAsync(string month, int group, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default); // GET /transfers/{month}/groups/{n}
Task<MightPulseResult<KingdomTransfersDto>> GetKingdomTransfersAsync(int kid, string month, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default); // GET /kingdoms/{kid}/transfers/{month}

// Storage/MightPulseResource.cs: all three Transient, all three parse back (TryParse), month is exactly yyyy-MM with month 01-12, group 1-9999
public sealed record TransfersResource : MightPulseResource;                          // "transfers"
public sealed record TransferGroupResource(string Month, int Group) : MightPulseResource; // "transfergroup:2026-11:6"
public sealed record KingdomTransfersResource(int Kid, string Month) : MightPulseResource; // "kingdomtransfers:1501:2026-11"

// ApiCallSource
public const string Transfers = "transfers";           // job; also added to Background
public const string TransfersPage = "transfers-page";  // page loads, interactive

public static class TransferSettings { Group = "transfers"; SettingKey<bool> Enabled, PageLoad; SettingKey<string> Groups;
  SettingKey<int> IndexHours, LiveMinutes, SettleDays, BackfillMonths, KeepMonths, PageLoadMaxPerDay, PageLoadMaxPerVisitor, PageReloadMinutes, PageRetryMinutes, TopShown;
  const string GroupsAll = "all", GroupsTracked = "tracked", GroupsHome = "home"; }
```

Setting keys, defaults and meanings: spec section 4's table. Ranges: `index_hours` 1–168, `live_minutes` 10–1440, `settle_days` 0–30, `backfill_months` 0–24, `keep_months` 0–120, `page_load_max_per_day` 0–5000, `page_load_max_per_visitor` 0–5000, `page_reload_minutes` 10–10080, `page_retry_minutes` 1–1440, `top_shown` 0–20. Text keys `Settings.Transfers.<Name>.Label` / `.Help`.

- [ ] **Step 1: Write failing client tests** in `TransferCallsTests` (use `FakeHttpHandler`, as `MightPulseHttpClientTests` does)
  - `The_three_calls_ask_the_documented_addresses`: paths end with `/transfers`, `/transfers/2026-11/groups/6`, `/kingdoms/1501/transfers/2026-11`; none carries `wait` or `max_age`, also when the client was built with both.
  - `The_answers_are_read`: from the three fixtures (copy the docs' shortened examples: `Example`, uid 85116989, governor 123456789, PHX, 512000000, 30). Group: `Group.Group == 6`, `Transfers.Single().FromKingdom == 1605`, `ToKingdom == 1601`, `UpdatedAt == 1798603217.2`. Kingdom: `Totals.In == 30`, `In.Single().SeenAt == 1794401217.0`, `Out` empty. Index: `Groups.Single().FirstKingdom == 1427`.
  - `A_number_sent_as_text_and_an_unknown_field_do_not_break_the_answer`: `"power": "512000000"` reads as 512000000; `"new_field": 1` on a row is in that row's `Extra`.
  - `A_month_without_that_group_is_not_found`: 404 `{"ok":false,"error":"group_not_found"}` gives `MightPulseStatus.NotFound` and that code.
  - `Resource_keys_round_trip`: the three keys above parse to equal records; `transfergroup:2026-13:6`, `transfergroup:2026-11:0`, `kingdomtransfers:1501:latest` do not parse.
  - `An_answer_is_neither_cached_nor_stored`: `ResilientMightPulseClient.RefreshAsync(new TransferGroupResource("2026-11", 6), Background, ...)` is Ok and `stored_resources` has no `transfergroup%` row (follow the existing `AllianceMembersResource` test).
  - `Compressed_answers_are_asked_for`: the primary handler the named client `mightpulse` is built with has `AutomaticDecompression == DecompressionMethods.All` (read it from `HttpClientFactoryOptions`/the handler builder of a service provider made with `AddMightPulse`).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~TransferCallsTests"`. Expected: does not compile.
- [ ] **Step 3: Implement** the DTOs, calls, resources, both switches in `ResilientMightPulseClient` (`RefreshAsync`, `FetchMissAsync`), the decompression, and `FakeMightPulseClient` stubs `TransferIndex`, `TransferGroup`, `KingdomTransfers` (record requests: `TransferGroupRequests: List<(string Month, int Group)>`, `KingdomTransfersRequests: List<(int Kid, string Month)>`).
- [ ] **Step 4: Write failing planner tests** in `TransferQuotaTests`
  - Job consumer `TransfersQuotaConsumer`: `FeatureKey "transfers.feed"`, switch `transfers.enabled`, tag `transfers`, both scenarios equal. With defaults and `QuotaFacts.TransferGroups = 0`: lines `transfers` 4 a day and `transfergroup` 240 a day (10 groups assumed). With `TransferGroups = 12`: 288. With `transfers.groups = home`: 24.
  - Page consumer `TransfersPageQuotaConsumer`: `FeatureKey "transfers.page"`, switch `transfers.page_load`, tag `transfers-page`, one line `kingdomtransfers`, 100 a day; 0 lines' calls when `transfers.enabled` is off.
- [ ] **Step 5: Implement** the settings, consumers, `QuotaFacts.TransferGroups` (`int`, init property; the number of groups of the newest stored transfer, 0 when none or the table does not exist yet; `QuotaFactsService` reads it with one query added in Task 2), the three `QuotaKinds` rows (`PerCall`) with `Endpoint`, and all texts. Add `ApiCallSource.TransfersPage` to the architecture test's `Exempt`.
- [ ] **Step 6: Run** `--filter "FullyQualifiedName~TransferCallsTests|FullyQualifiedName~TransferQuotaTests|FullyQualifiedName~QuotaArchitectureTests|FullyQualifiedName~MightPulseHttpClientTests|FullyQualifiedName~SettingsCatalog"`. Expected: PASS.
- [ ] **Step 7: Commit** `feat: read the transfer calls, with their settings and planner lines`

### Task 2: Tables, store, privacy, clean-up

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0112_transfer_feed.sql`, `Features/Transfers/TransferStore.cs`, `Features/Transfers/TransferRows.cs` (DTO to row mapping), `Features/Transfers/TransferOptOutHandler.cs`, `Features/Transfers/TransfersServiceCollectionExtensions.cs` (`AddTransfers()`, called in `Program.cs` right after `AddProfile()`)
- Modify: `Features/Privacy/PrivacyCatalog.cs`, `Features/Quota/QuotaFactsService.cs`, both resx, `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs`, `Fixtures/service-registrations.txt` (run `ServiceRegistrationOrderTests` once with `KS_WRITE_SNAPSHOT=1`)
- Test: `Kingshot-Utils.Tests/Transfers/TransferStoreTests.cs`, `TransferRowsTests.cs`

**Tables:**

```sql
transfer_windows (month CHAR(7) PK, name VARCHAR(60) NULL, starts_utc DATETIME(6) NULL, ends_utc DATETIME(6) NULL, live TINYINT(1) NOT NULL, seen_utc DATETIME(6) NOT NULL)
transfer_groups  (month CHAR(7), group_no INT, first_kid INT NOT NULL, last_kid INT NOT NULL, read_utc DATETIME(6) NULL, source_updated_utc DATETIME(6) NULL, moves INT NOT NULL DEFAULT 0, PRIMARY KEY (month, group_no))
transfer_moves   (month CHAR(7), uid BIGINT, governor_id BIGINT NOT NULL, nick_name VARCHAR(100) NULL, alliance_tag VARCHAR(20) NULL, power BIGINT NULL, town_center SMALLINT NULL, from_kid INT NOT NULL, to_kid INT NOT NULL, seen_utc DATETIME(6) NULL,
                  PRIMARY KEY (month, uid), INDEX (month, to_kid, power, governor_id), INDEX (month, from_kid, power, governor_id), INDEX (governor_id), INDEX (uid))
transfer_loads   (month CHAR(7), kid INT, read_utc DATETIME(6) NOT NULL, outcome VARCHAR(12) NOT NULL, source_updated_utc DATETIME(6) NULL, PRIMARY KEY (month, kid))
```

**Interfaces — Produces:**

```csharp
public sealed record TransferGroupRow(int Group, int FirstKid, int LastKid, DateTime? ReadUtc);
public sealed record TransferWindow(string Month, string? Name, DateTime? StartsUtc, DateTime? EndsUtc, bool Live, IReadOnlyList<TransferGroupRow> Groups);
public sealed record TransferMove(long Uid, long GovernorId, string? Name, string? Tag, long? Power, int? TownCenter, int FromKid, int ToKid, DateTime? SeenUtc);
public static class TransferLoadOutcome { public const string Ok = "ok", NotFound = "not_found", Failed = "failed"; }
/// ReadUtc: when the answer that covers this kingdom was read (its group's, else its own load); null = never. FromGroup: the job covers it.
public sealed record TransferCoverage(DateTime? ReadUtc, bool FromGroup, string? Outcome);
public sealed record KingdomTransferTotals(int Kid, int In, int Out, long PowerIn, long PowerOut) { int Net; long NetPower; }

public static class TransferRows {
  static IReadOnlyList<TransferMove> From(IEnumerable<TransferMoveDto>? rows);  // skips rows without uid, governor_id, from or to, or with from == to; last row wins per uid
  static DateTime? Utc(double? unixSeconds);                                    // null for null, NaN, <= 0 or beyond year 9999
}
public sealed class TransferStore(IMySqlDb db) {
  Task SaveIndexAsync(IReadOnlyList<TransferWindow> windows, DateTime now, CancellationToken ct);      // upsert; keeps ReadUtc of a group that is already there with the same range; removes groups the answer no longer lists for a month that lists any
  Task<IReadOnlyList<TransferWindow>> WindowsAsync(CancellationToken ct);                              // newest month first, groups by number
  Task<int> SaveGroupAsync(string month, TransferGroupRow group, IReadOnlyList<TransferMove> moves, DateTime? sourceUpdated, DateTime now, CancellationToken ct); // returns rows written or deleted
  Task SaveKingdomAsync(string month, int kid, IReadOnlyList<TransferMove> moves, DateTime? sourceUpdated, DateTime now, CancellationToken ct);
  Task SaveLoadResultAsync(string month, int kid, string outcome, DateTime now, CancellationToken ct); // not_found or failed; a failure keeps the moves already stored
  Task<TransferCoverage> CoverageAsync(string month, int kid, CancellationToken ct);
  Task<IReadOnlyList<TransferMove>> MovesOfAsync(string month, int kid, CancellationToken ct);         // from or to the kingdom, strongest first
  Task<IReadOnlyList<KingdomTransferTotals>> RankingAsync(string month, int? group, CancellationToken ct); // net power, highest first
  Task DeleteForPlayerAsync(long? governorId, long? uid, CancellationToken ct);
  Task<int> PurgeAsync(string beforeMonth, CancellationToken ct);                                      // all four tables, in batches of 5000 for moves
  Task<TransferStoreCounts> CountsAsync(CancellationToken ct);                                         // (int Months, int Groups, long Moves, DateTime? LastReadUtc)
}
```

- [ ] **Step 1: Write failing tests**
  - `TransferRowsTests`: the skips and the last-row-wins rule above; `Utc(1794355200.0) == 2026-11-11T00:00:00Z`; `Utc(double.NaN)` and `Utc(-1)` are null.
  - `TransferStoreTests` (`IClassFixture<SiteFactory>`, tables emptied in the constructor like `TroopStoreTests`):
    - `A_group_answer_replaces_the_moves_of_its_kingdoms`: save moves A (1605→1601) and B (1500→1427) for group 6 (1427–1689); save again with only A: B is gone; a move 100→101 of group 1 in the same month and a move in another month stay.
    - `Saving_the_same_answer_twice_writes_nothing`: the second `SaveGroupAsync` returns 0, also with a later `sourceUpdated`; `ReadUtc` moves on.
    - `Only_the_changed_row_is_written`: 3 moves, change one tag, returns 1.
    - `A_kingdom_answer_replaces_only_that_kingdoms_moves`.
    - `Coverage_says_who_covers_the_kingdom`: never read → `(null, false, null)`; listed in a group that has not been read → `(null, true, null)`; group read → its time and `FromGroup`; own load → its time and outcome.
    - `Kingdom_1427_and_1689_are_inside_group_6_and_1690_is_not`.
    - `The_ranking_adds_up_both_directions`: one move 1605→1601 of 512000000 gives 1601 `(In 1, Out 0, NetPower 512000000)` first and 1605 `(In 0, Out 1, NetPower -512000000)` last; with `group: 6` a move of another group is left out.
    - `A_failed_load_keeps_the_stored_moves`.
    - `An_opt_out_deletes_by_governor_id_and_by_uid`: through the published `PlayerOptedOut`, with and without a uid.
    - `Purge_removes_older_months_only`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~Tests.Transfers"`. Expected: does not compile.
- [ ] **Step 3: Implement.** `SaveGroupAsync` and `SaveKingdomAsync` read the stored rows of the kingdoms they cover, compare with the answer, delete the gone and upsert the changed in batches of 500, in one transaction. Seen time and power are compared too.
- [ ] **Step 4: Privacy.** `PrivacyCatalog`: `transfer_moves` (Tracked, Players, `StoreDescriptor.CatalogKey` cannot express months: add the text rule `text:TransferMonths`, "for the number of months the owner sets, 12 by default"); its `Privacy.Store.transfer_moves.{Name,What,Why,Remove}` and `Privacy.Retention.Text.TransferMonths` in both languages. `NotPersonal`: `transfer_windows`, `transfer_groups`, `transfer_loads` with reasons.
- [ ] **Step 5: Run** `--filter "FullyQualifiedName~Tests.Transfers|FullyQualifiedName~MigrationRunnerTests|FullyQualifiedName~PrivacyCatalog|FullyQualifiedName~PrivacySchema|FullyQualifiedName~ServiceRegistrationOrder"`. Expected: PASS.
- [ ] **Step 6: Commit** `feat: store transfers per player and month`

### Task 3: The job

**Files:**
- Create: `Features/Transfers/TransferSchedule.cs`, `Features/Transfers/TransferFeedJob.cs`, `Features/Transfers/TransferFeedReader.cs`
- Modify: `Jobs/JobStatus.cs` (`JobNames.Transfers = "transfers"`, in `All`), the overview texts a job name needs, `TransfersServiceCollectionExtensions.cs`, `service-registrations.txt`
- Test: `Kingshot-Utils.Tests/Transfers/TransferScheduleTests.cs`, `TransferFeedJobTests.cs`

**Interfaces — Produces:**

```csharp
public sealed record TransferOptions(bool Enabled, string Groups, int IndexHours, int LiveMinutes, int SettleDays, int BackfillMonths, int KeepMonths) { static TransferOptions From(ISettings s); }
public static class TransferSchedule {
  /// A read made at or after the end plus the settle days is final.
  static bool IsFinal(TransferWindow w, DateTime readUtc, int settleDays);
  /// The groups to read now, live ones first, then by month (newest first) and number.
  static IReadOnlyList<(string Month, TransferGroupRow Group)> Due(IReadOnlyList<TransferWindow> windows, DateTime now, TransferOptions o, IReadOnlySet<int>? kingdoms); // kingdoms null = all groups
}
/// Reads one group or the index and saves it; shared by the job and the test read's checks. Filters removed players before saving.
[ListsPlayers(PrivacySurface.Feed)]
public sealed class TransferFeedReader(IMightPulseRefresher refresher, TransferStore store, IPlayerPrivacy privacy, TimeProvider time, ILogger<TransferFeedReader>? logger = null) {
  Task<MightPulseResult<object>> ReadIndexAsync(CancellationToken ct);
  Task<MightPulseResult<object>> ReadGroupAsync(string month, TransferGroupRow group, CancellationToken ct);
}
```

Rules of `Due`: live (now between start and end, or `Live`) → due when never read or read `live_minutes` ago or longer. Ended and not final → due when never read or read 24 h ago or longer, and once more as soon as the settle days are over. Ended before the settle days and never read → due only for the newest `backfill_months` transfers. Final → never. Not started → never.

The job: tick 1 minute, `IJobLeadership`, off → `JobState.Off` and nothing else. Index first when due (`index_hours`, from `transfer_windows.seen_utc`, so a restart does not ask again), then the due groups one after another under `ApiCallSource.Use(ApiCallSource.Transfers)` and `CallPriority.Background`. Before each call: background daily budget check exactly as `HomeRefreshJob` does. `CanRetrySoon` → stop this tick, try next tick. Any other failure → that group waits until its next interval (in-memory attempt time), the others go on; the job reports Failed with "month, group, error code". `tracked` = groups of the home kingdom, the KvK opponent (`IKvkOpponent`, scoped: use `IServiceScopeFactory`) and every kingdom in `TargetStore.TrackedAsync(TargetKind.Kingdom)`. Once a day: purge months older than `keep_months` (0: never).

- [ ] **Step 1: Write failing tests**
  - `TransferScheduleTests`, a theory over the rules above with the November 2026 window (2026-11-11 to 2026-11-15, settle 3): read at 11-12 10:00, now 10:59 → not due; 11:00 → due; read 11-15 01:00, now 11-16 00:59 → not due, 01:00 → due; read 11-17 23:00, now 11-18 00:00 → due (final read); read 11-18 00:00 → never due again; never read on 2027-01-01 → due when within the newest 3, not due as the 4th.
  - `TransferFeedJobTests` (SiteFactory + `FakeMightPulseClient` + `FakeTimeProvider`):
    - `Off_means_no_request` (default settings): `TotalCalls == 0`, job state Off.
    - `All_groups_are_read_and_saved`: index with groups 6 and 7 → requests `("2026-11", 6)`, `("2026-11", 7)`; moves stored; the next tick makes no call.
    - `Home_reads_only_the_home_kingdoms_group`.
    - `A_removed_player_is_not_saved`.
    - `A_failed_group_does_not_stop_the_others_and_is_asked_again_after_its_interval`.
    - `The_background_budget_stops_the_reads` (`BackgroundMaxCallsPerDay = 0`).
    - `The_calls_are_logged_under_transfers` in `api_calls`.
    - `No_change_event_is_written`.
- [ ] **Step 2: Run** the two classes. Expected: does not compile. **Step 3: Implement. Step 4: Run** them plus `ServiceRegistrationOrder` and `AdminOverview`: PASS.
- [ ] **Step 5: Commit** `feat: read every transfer group on a schedule`

### Task 4: Loading on page view

**Files:**
- Create: `Features/Feeds/FeedPageLoader.cs`, `Features/Feeds/FeedsServiceCollectionExtensions.cs` (`AddFeeds()`, in `Program.cs` right after `AddRefresh()`), `Features/Transfers/TransferService.cs`, `Features/Transfers/TransferVms.cs`
- Modify: `MightPulse/ResilientMightPulseClient.cs` (extract the hand-over into `public void HandOver<T>(string key, MightPulseResult<T> result)`), `Features/Refresh/Controllers/RefreshController.cs` (`MayViewAsync`), `Features/Access/FeatureCatalog.cs` (`kingdom.transfers` everyone Intel, `kingdom.feed-load` everyone Intel, with their texts), snapshot file
- Test: `Kingshot-Utils.Tests/Feeds/FeedPageLoaderTests.cs`, `Kingshot-Utils.Tests/Transfers/TransferServiceTests.cs`, `MightPulse/RefreshStatusTests.cs`

**Interfaces — Produces:**

```csharp
public sealed record FeedLoadRules(string Source, bool Allowed, int MaxPerDay, int MaxPerVisitor);
public enum FeedLoadState { Loaded, Failed, Loading, Refused }
/// Reason (Refused only): off, bot, stored_only, cached_only, not_allowed, site_cap, visitor_cap, no_key, busy.
public sealed record FeedLoad(FeedLoadState State, string? Reason = null, string? FetchingKey = null, int RetryAfterSeconds = 0);
/// Singleton. The only way a page asks a feed's source. Runs the read in the visitor lane; save runs inside the lane's work, before waiters continue.
public sealed class FeedPageLoader {
  Task<FeedLoad> LoadAsync(MightPulseResource resource, FeedLoadRules rules, Func<MightPulseResult<object>, CancellationToken, Task> save, bool wait, CancellationToken ct);
}
public sealed class TransferService {   // scoped
  Task<KingdomTransfersVm?> KingdomAsync(int kid, string? month, bool wait, CancellationToken ct);  // null: feed off, or no such month
  Task<TransferRankingVm?> RankingAsync(string? month, int? group, CancellationToken ct);           // stored data only
}
public sealed record TransferMoveVm(string GovernorId, string? Name, string? Tag, long? Power, int? TownCenter, int OtherKid, DateTime? SeenUtc);
public sealed record KingdomTransfersVm(int Kid, TransferWindow Window, IReadOnlyList<TransferWindow> Months, IReadOnlyList<TransferMoveVm> In, IReadOnlyList<TransferMoveVm> Out,
    int NetPlayers, long NetPower, DateTime? ReadUtc, bool Final, string? Outcome, FeedLoad? Load);
public sealed record TransferRankingVm(TransferWindow Window, IReadOnlyList<TransferWindow> Months, int? Group, IReadOnlyList<KingdomTransferTotals> Rows, DateTime? OldestReadUtc, bool Final);
```

Rules of `LoadAsync`, in this order: joining a read already in flight for the key costs nothing and skips every check below it except bots; `StoredOnly.Now`; bot user agent and `!BotsMayFetchLive`; `CachedOnlyMode`; `!MightPulseApiEnabled`; `!rules.Allowed` or the visitor lacks `kingdom.feed-load`; the site cap (`ApiCallLog.CallsTodayAsync([rules.Source])` plus this loader's running reads of that source, under one lock with the start); the per-visitor cap (in memory, per UTC day, by `VisitorKey.For`; the owner has none); no key (`pool.AnyAvailable`); lane full. The work is `refresher.FetchMissAsync(resource)`, then `save(result)` with singletons only, then `HandOver` for Ok **and** NotFound, so the poller reloads the page. `save` also runs for a failure. A save that throws is logged and gives `Failed`. `wait: true` waits `PageWaitBudget.Remaining`; `wait: false` returns `Loading` at once.

`TransferService.KingdomAsync` asks the loader only when: the transfer has started; `CoverageAsync(...).FromGroup` is false; and it was never read, or is not final and older than `page_reload_minutes`, or failed `page_retry_minutes` ago or longer. `save`: Ok → `SaveKingdomAsync` with removed players filtered out; NotFound → `not_found`; anything else → `failed`. After `Loaded` it reads the store again. The default month is the newest that has started. Rows are filtered with `IPlayerPrivacy` (`PrivacySurface.Feed`).

- [ ] **Step 1: Write failing tests**
  - `FeedPageLoaderTests`: one test per refusal reason, each with `TotalCalls == 0`; `Two_views_at_once_make_one_call_and_both_get_loaded`; `A_visitor_who_leaves_does_not_lose_the_read` (cancel the request token while the fake's `Gate` is held, open it, then `save` ran once); `Past_the_wait_the_answer_is_loading_with_the_key`; `The_site_cap_counts_the_ledger_and_the_running_reads`; `The_visitor_cap_starts_again_at_midnight_utc`; `A_throwing_save_is_a_failure`.
  - `TransferServiceTests`: `Off_is_null_and_makes_no_call`; `A_kingdom_in_a_stored_group_makes_no_call`; `A_month_without_groups_is_loaded_once` (second call: no request); `Not_found_is_remembered_and_final_after_the_settle_days`; `A_failure_is_tried_again_after_ten_minutes`; `An_old_copy_is_shown_while_the_new_one_loads` (`In` not empty and `Load.State == Loading`); `A_removed_player_is_not_listed`.
  - `RefreshStatusTests`: `/refresh/status?resourceKey=kingdomtransfers:1501:2026-11` is 404 with the feed off, 404 when `kingdom.browse-other` blocks the kingdom, 200 otherwise; `transfergroup:*` and `transfers` are always 404; after a finished read the state is `ready`, also for a NotFound.
- [ ] **Step 2: Run** the classes. Expected: does not compile. **Step 3: Implement. Step 4: Run** them plus `ResilientMightPulseClientTests`, `VisitorFetchLaneTests`, `FeatureCatalog`, `ServiceRegistrationOrder`, `PrivacyCoverageTests`: PASS.
- [ ] **Step 5: Commit** `feat: load a kingdom's transfers when its page is opened`

### Task 5: Pages

**Files:**
- Create: `Features/Transfers/Controllers/TransfersController.cs`, `Features/Transfers/Views/Transfers/{Kingdom,Ranking}.cshtml`, `ViewComponents/KingdomTransfersViewComponent.cs`, `Views/Shared/Components/KingdomTransfers/Default.cshtml`, `wwwroot/css/v2/app/60-transfers.css`
- Modify: `Features/Kingdoms/Views/Kingdoms/Details.cshtml` (after the `tops` block), `Features/Kingdoms/Views/Kingdoms/Index.cshtml` (a link to `/transfers` while the feed is on), `Features/Search/PageCatalog.cs`, both resx
- Test: `Kingshot-Utils.Tests/Transfers/TransferPagesTests.cs`, `Pages/RouteCatalog.cs`, `Speed/ceilings.json`, `Infrastructure/SeededSite.cs` (feed on, index and group saved through `TransferStore`)

**Interfaces — Consumes:** `TransferService`, `FeedLoad` (Task 4), `KPageHeaderVm`, `KStatVm`, `KEmptyVm`, `_Pager`, `K/_ApiProblem` with `FetchingViewData`, `Html.CompactNumber`.

Routes: `GET /kingdoms/{kid:int}/transfers?month=&page=` (`BrowseOtherGate` as in `KingdomsController.Details`), `GET /transfers` (302 to the newest month that has started; without one, the empty page), `GET /transfers/{month}?group=&page=`. Both `[RequireFeature("kingdom.transfers")]`, `[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]`; feed off or unknown month → 404. Lists use `ListPageSize`.

What the kingdom page shows: header "Transfers" with the month's name and dates; players in, out, net power; two lists (in, out), each row name, tag, power, Town Center, the other kingdom as a link, and a link to the player when `player.lookup` allows; month picker (links, no script); "as of {time}"; while not final "This list may be incomplete: moves are noticed up to {n} days after the transfer". States, each with its own text: loading (`_ApiProblem` Pending with the key), nobody moved, no transfer recorded, not loaded yet (cap or no key; no provider name, no reason), failed. The kingdom page's section calls `KingdomAsync(kid, null, wait: false)` and shows in, out, net power and the strongest `top_shown` arrivals.

- [ ] **Step 1: Write failing tests** in `TransferPagesTests`
  - `With_the_feed_off_there_is_no_page_and_no_section`: both routes 404, `/kingdoms/1241` has no `data-block="transfers"`, `/kingdoms` has no link, no transfer call.
  - `The_kingdom_page_lists_who_came_and_who_left`; `The_ranking_puts_the_highest_net_power_first`; `The_section_shows_the_strongest_arrivals`.
  - `Each_state_has_its_own_text` (theory over the five states, English and Arabic; none contains `MightPulse`).
  - `A_removed_player_is_on_none_of_the_three`.
  - `Another_kingdom_follows_the_browse_rule`; `A_bot_causes_no_call`; `An_unknown_month_is_404` (`2026-13`, `x`, `1999-01`).
- [ ] **Step 2: Run** it. Expected: FAIL. **Step 3: Implement** (view text through `L[...]`, numbers `dir="ltr"`, tables that stack at 390 px like the roster).
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~TransferPagesTests|FullyQualifiedName~EveryRouteTests|FullyQualifiedName~PageCatalogTests|FullyQualifiedName~Localization|FullyQualifiedName~FeatureViewLocation"`: PASS.
- [ ] **Step 5: Commit** `feat: transfer pages and the section on the kingdom page`

### Task 6: Admin page and test read

**Files:**
- Create: `Features/Feeds/IFeedPanel.cs`, `Features/Feeds/FeedProbe.cs`, `Features/Feeds/Controllers/AdminKingdomFeedsController.cs`, `Features/Feeds/Views/AdminKingdomFeeds/{Index,_ViewStart}.cshtml`, `Features/Transfers/TransferFeedPanel.cs`
- Modify: `Admin/AdminNavigation.cs` (`new("kingdomfeeds", "/admin/kingdom-feeds", "Admin.Tab.KingdomFeeds", true)` after `quota`), both resx
- Test: `Kingshot-Utils.Tests/Feeds/AdminKingdomFeedsTests.cs`, `FeedProbeTests.cs`, `RouteCatalog.cs`, `ceilings.json`, `AdminNavigationTests` if it lists sections

**Interfaces — Produces:**

```csharp
public sealed record FeedFact(string LabelKey, string Value);
public interface IFeedPanel {             // one per feed, registered as IFeedPanel; PR 2 and 3 add theirs
  string Key { get; }                     // "transfers": also the settings group and the panel's anchor
  string TitleKey { get; }
  string JobName { get; }
  IReadOnlyList<string> SourceTags { get; }
  Task<IReadOnlyList<FeedFact>> FactsAsync(CancellationToken ct);
  Task<IReadOnlyList<MightPulseResource>> ProbeResourcesAsync(CancellationToken ct); // what "Test read" asks, in order; transfers: the index, then the home kingdom's group of the newest ended transfer
}
public sealed record FeedProbeStep(string Call, MightPulseStatus Status, string? ErrorCode, int? Billed, IReadOnlyList<string> UnknownFields, IReadOnlyList<string> MissingFields, int? Rows);
public sealed class FeedProbe {           // owner only; saves nothing; works while the feed is off
  Task<IReadOnlyList<FeedProbeStep>> RunAsync(IFeedPanel panel, CancellationToken ct);
}
```

`FeedProbe` sends each call through `IMightPulseRefresher.RefreshAsync` under `ApiCallSource.Admin`, interactive. `Billed` is the difference of `Daily.Used` between two `/usage` reads (free) of the same account around the call, null when either fails; the page says "about", because other calls may run at the same time. `UnknownFields` are the `Extra` keys with their path (`transfers[].new_field`), each once; `MissingFields` are properties null on every row. A transfer index answer also reports the number of groups per month. The transfers panel resolves its second call from the first one's answer when nothing is stored yet.

- [ ] **Step 1: Write failing tests**
  - `The_page_shows_the_feed_its_settings_and_its_state`; `Staff_see_it_and_only_the_owner_gets_the_test_button`; `Switching_on_shows_the_added_requests_first` (existing quota check panel, 244 with the defaults and no stored groups).
  - `The_test_read_works_while_off_and_saves_nothing` (four tables empty after it); `It_names_unknown_and_missing_fields`; `It_shows_what_was_billed`; `A_refused_call_is_shown_with_its_code`; `The_post_needs_the_owner_and_the_token`.
- [ ] **Step 2: Run** them. Expected: does not compile. **Step 3: Implement. Step 4: Run** them plus `Admin`-navigation, `EveryRouteTests`, `QuotaGateTests`: PASS.
- [ ] **Step 5: Commit** `feat: admin page for the kingdom feeds, with a test read`

### Task 7: Journeys, notes, full check

**Files:**
- Create: `Kingshot-Utils.Journeys/Journeys/TransfersJourney.cs`
- Modify: `docs/roadmap` entry for A12 if the roadmap lists status, `Kingshot-Utils.Journeys/Screens/screens.txt` if pages are listed there

- [ ] **Step 1: Write** `TransfersJourney` on the seeded site, following `ScoutPagesJourney`: `/kingdoms/1241/transfers` and `/transfers/2026-11` in Arabic at 390 px: `dir="rtl"`, no sideways scroll, the month picker reachable by keyboard; and the kingdom page's section links to the full list. **Do not run it here**; build only (`dotnet build Kingshot-Utils.Journeys --artifacts-path .testbuild`).
- [ ] **Step 2: Run** every test class this branch touched, in filters of a few classes, then `--filter "FullyQualifiedName~Tests.Transfers|FullyQualifiedName~Tests.Feeds|FullyQualifiedName~Tests.Quota|FullyQualifiedName~Tests.Privacy|FullyQualifiedName~Tests.MightPulse"`. Expected: PASS.
- [ ] **Step 3: Commit** `test: transfer pages in Arabic at phone width`
