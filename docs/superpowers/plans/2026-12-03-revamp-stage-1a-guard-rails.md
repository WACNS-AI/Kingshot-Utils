# Revamp stage 1a: guard rails — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** No request, job or admin action can hang the site or take it down, and the server restarts a hung app by itself.

**Architecture:** Small, independent guards added around the existing code: a shared job loop, a per-request deadline, two database pools chosen by an ambient "kind of work", a streamed backup, safe behaviour while the database is down, a few limits, admin pages that read stored results, and container health and memory limits. Each task is one PR that is safe to deploy alone.

**Tech Stack:** ASP.NET Core 10 MVC, Dapper + MySqlConnector, MySQL 8.0, xUnit with `SiteFactory` (real MySQL), Docker Compose.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md`, section 6.1 items 1 and 4–10. Items 2 (outside calls never hold a page) and 3 (Claim-all off the request) get their own plans, `stage-1b` and `stage-1c`, because each is a subsystem of its own.

## Global Constraints

- One PR per task, branched from `origin/main` in a worktree under `.claude/worktrees/`. Never merge; a merge deploys.
- Build: `dotnet build Kingshot-Utils.slnx --artifacts-path .testbuild`
- Test: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<filter>" -- xUnit.MaxParallelThreads=2`. Before a PR is called ready, run the whole suite the same way without `--filter`.
- Tests run against the server in the test project's `ConnectionStrings:TestServer` user-secret, in throwaway `kingshot_test_*` databases the suite creates and cleans up. They do not use the tunnel. (The tunnel on port 3307 and the `kingshot_test` schema are for local *app* runs only; an app run never points at the live schema or at local MySQL.)
- No new hardcoded limit. A new limit is a `SiteSettings` property following the `ListPageSize` pattern end to end: `Min…`/`Max…` constants and the property in `Settings/SiteSettings.cs`; a nullable property and `From` mapping in `Models/AdminPageModel.cs` (`SettingsForm`); range check with `errors.Add("<Name>Range")` and `form.X ?? current.X` in `AdminController.SaveSettings`; a field in `Views/Admin/Settings.cshtml`; keys `Admin.Settings.<Name>`, `Admin.Settings.<Name>Help`, `Admin.Error.<Name>Range` in both `Resources/SharedResource.resx` and `SharedResource.ar.resx`; tests copied from `Settings/SiteSettingsPagingTests.cs` (defaults, round trip, valid persists, out of range rejected, omitted keeps stored, page has the field with bounds).
- Task 2 creates the settings fold `Admin.Settings.LimitsTitle` ("Limits and deadlines" / "الحدود والمهل"). Later tasks add their fields to that fold. When two PRs both append resx keys or settings, keep both blocks on rebase and rerun the full suite.
- Exception: values the process can only read at start-up (Kestrel limits, database pool sizes) come from configuration keys with the stated defaults, documented in `docs/deploy-oracle.md`. The PR description says so.
- English and Arabic resource files stay in key parity. No provider names on visitor pages.
- Sources are never paused automatically. Failures go to logs and job status.
- Codex review comments on the PR are read, fixed and resolved before it is called ready.

## Review Focus

1. A timeout-style cancellation that is not shutdown reaches a job loop: the job logs it and runs its next tick; the site stays up. (Task 1)
2. The database is down from the very first request after start: every page answers with the branded error page, quickly, and `/healthz` says `db: down`. (Task 5)
3. A request hits its deadline after the response has started (a streamed download): the connection ends; no second response is written and nothing throws into the log as an unhandled error. (Task 2)
4. Two owners press Backup at the same moment: one download starts, the other is told a backup is already running; no temp file is left behind when the browser cancels half-way. (Task 4)
5. The database refuses connections while the healthcheck runs: the app container is not restarted in a loop. (Task 8)

---

### Task 1: Jobs cannot stop the site

**Files:**
- Create: `Kingshot-Utils/Jobs/JobLoop.cs`
- Modify: `Kingshot-Utils/Program.cs` (services section), `Kingshot-Utils/History/SnapshotJob.cs:34-52`, `Kingshot-Utils/MightPulse/Storage/HomeRefreshJob.cs:47-65`
- Test: `Kingshot-Utils.Tests/Jobs/JobLoopTests.cs`

**Interfaces:**
- Produces: `public static class JobLoop { public static Task RunAsync(string name, TimeSpan tick, TimeProvider time, ILogger? logger, Func<CancellationToken, Task> work, CancellationToken stoppingToken); }` — waits `tick`, runs `work`, repeats. Catches every exception from `work` except cancellation caused by `stoppingToken`; logs a warning naming the job; returns normally on shutdown. Task 3 adds the background lane inside this method.

- [ ] **Step 1: Write the failing tests** in `JobLoopTests.cs`, using `FakeTimeProvider`:
  - `A_timeout_style_cancellation_does_not_end_the_loop`: `work` throws `new TaskCanceledException()` on call 1 and counts calls; advance the clock by two ticks; assert calls == 2 and the returned task is not completed.
  - `Any_other_exception_does_not_end_the_loop`: same with `InvalidOperationException`.
  - `Shutdown_ends_the_loop_without_throwing`: cancel `stoppingToken`; `await` the task; assert it completed successfully.
  - `Host_ignores_background_service_failures`: `using var f = new SiteFactory();` assert `f.Services.GetRequiredService<IOptions<HostOptions>>().Value.BackgroundServiceExceptionBehavior == BackgroundServiceExceptionBehavior.Ignore`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~JobLoopTests"`. Expected: fail to compile (`JobLoop` missing).
- [ ] **Step 3: Implement `JobLoop.RunAsync`** with `Task.Delay(tick, time, stoppingToken)` in a `while` loop, shaped like the loop in `GiftCodes/GiftCodeJob.cs:21-41`.
- [ ] **Step 4:** In `Program.cs` add `builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);`.
- [ ] **Step 5:** Replace the bodies of `SnapshotJob.ExecuteAsync` and `HomeRefreshJob.ExecuteAsync` with one call to `JobLoop.RunAsync("snapshot" | "home-refresh", Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken)`.
- [ ] **Step 6: Run** `--filter "FullyQualifiedName~JobLoopTests|FullyQualifiedName~Snapshot|FullyQualifiedName~HomeRefresh"`. Expected: pass.
- [ ] **Step 7: Commit** `Jobs: a failing job can no longer stop the site`.

### Task 2: Request deadlines

**Files:**
- Create: `Kingshot-Utils/Diagnostics/RequestDeadline.cs` (attribute, enum, middleware), `Kingshot-Utils/Views/Status/TakingTooLong.cshtml`
- Modify: `Kingshot-Utils/Program.cs` (after `UseRouting()` at L376; Kestrel limits), `Kingshot-Utils/Settings/SiteSettings.cs`, `Models/AdminPageModel.cs`, `Controllers/AdminController.cs`, `Views/Admin/Settings.cshtml`, both resx files, `docs/deploy-oracle.md`
- Modify (attribute only): `AdminController.Backup`, `AdminController.TestConnection`, the data-reset POST in `AdminResetController`, the import POSTs in `AdminBearHuntController` and `AdminGiftRedeemController`
- Test: `Kingshot-Utils.Tests/Diagnostics/RequestDeadlineTests.cs`, `Kingshot-Utils.Tests/Settings/SiteSettingsDeadlineTests.cs`

**Interfaces:**
- Produces: `public enum DeadlineKind { Public, Admin, Long, None }`; `[AttributeUsage(Class | Method)] public sealed class RequestDeadlineAttribute(DeadlineKind kind) : Attribute`; `public sealed class RequestDeadlineMiddleware(RequestDelegate next, SafeSiteSettings settings, TimeProvider time)`.
- Settings (name = default, min–max): `RequestDeadlinePublicSeconds = 10` (3–60), `RequestDeadlineAdminSeconds = 30` (5–120), `RequestDeadlineLongSeconds = 120` (30–600).
- Configuration keys (start-up only): `Kestrel:Limits:RequestHeadersTimeout` default 15 s, `Kestrel:Limits:KeepAliveTimeout` default 120 s. Request body size keeps the framework default.

**Behaviour the middleware must have:**
- Kind: the endpoint's `RequestDeadlineAttribute` if present; else `Admin` when the path starts with `/admin`; else `Public`. `None` and requests with no endpoint pass straight through.
- It replaces `HttpContext.RequestAborted` with a token linked to the original and to a deadline source created with `time`, and restores it afterwards.
- When the deadline fired, the client is still connected and the response has not started: clear the response, status 503, `Retry-After: 5`, `Cache-Control: no-store`. If the `Accept` header contains `text/html`, the status-code pages render `Views/Status/TakingTooLong.cshtml` (route `/status/503`; add the action to the existing `StatusController` in the style of `TooManyRequests`); otherwise write `{"error":"timeout"}`.
- When the response has already started: abort the connection (`context.Abort()`), log at Information, write nothing.
- An `OperationCanceledException` caused by the client going away is not a deadline and is left alone.

- [ ] **Step 1: Write the failing tests** in `RequestDeadlineTests.cs`. Add test endpoints through `ConfigureTestServices` with an `IStartupFilter` (pattern: `Infrastructure/TestSignInStartupFilter.cs`) mapping `/__test/slow` (awaits `Task.Delay(Timeout.Infinite, ctx.RequestAborted)`), `/admin/__test/slow` (same) and `/__test/slow-started` (writes one byte, flushes, then waits). Register a `FakeTimeProvider`; start the request, then `Advance`.
  - `Public_page_past_its_deadline_gets_the_branded_503`: advance 10 s; status 503, `Retry-After` header `5`, body contains `data-status="503"` and the text of `Status.TakingTooLong.Title`.
  - `Fetch_call_past_its_deadline_gets_json`: `Accept: application/json`; body equals `{"error":"timeout"}`.
  - `Admin_page_uses_the_admin_deadline`: `/admin/__test/slow` is still running after 10 s and is 503 after 30 s.
  - `A_started_response_is_cut_without_a_second_response`: `/__test/slow-started`; after 10 s reading the body ends or throws `HttpRequestException`/`IOException`; the error log table has no new row.
  - `Changing_the_setting_changes_the_deadline`: save `RequestDeadlinePublicSeconds = 3`; advance `SiteSettingsService.CacheLifetime`; a new request is 503 after 3 s.
  - `Healthz_has_no_deadline_middleware`: `/healthz` returns 200 (it is answered before routing).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RequestDeadlineTests"`. Expected: compile failure.
- [ ] **Step 3: Implement** `RequestDeadline.cs`, register `app.UseMiddleware<RequestDeadlineMiddleware>()` directly after `app.UseRouting()`, add the view, the `StatusController` action and the resx keys `Status.TakingTooLong.Title`, `Status.TakingTooLong.Body`, `Status.TakingTooLong.Retry` (en + ar).
- [ ] **Step 4:** Add the three settings and the `Admin.Settings.LimitsTitle` fold following the Global Constraints pattern; write `SiteSettingsDeadlineTests.cs` from the paging tests.
- [ ] **Step 5:** Put `[RequestDeadline(DeadlineKind.Long)]` on the actions listed under Files. Add `builder.WebHost.ConfigureKestrel` reading the two configuration keys.
- [ ] **Step 6: Run** `--filter "FullyQualifiedName~RequestDeadline|FullyQualifiedName~SiteSettings|FullyQualifiedName~AdminPageTests"`. Expected: pass.
- [ ] **Step 7: Commit** `Requests: every request has a deadline set in admin`.

### Task 3: Database limits by caller (after Task 1)

**Files:**
- Create: `Kingshot-Utils/Data/DbLane.cs`
- Modify: `Kingshot-Utils/Data/DbOptions.cs`, `Kingshot-Utils/Data/MySqlDb.cs:94-108`, `Kingshot-Utils/Jobs/JobLoop.cs`, `Kingshot-Utils/Crawler/CrawlerJob.cs` (parallelism at L46-47 and L538-541), every other `BackgroundService`/`IHostedService` loop (CrawlerJob, EventScheduleJob, GiftCodeJob, GiftCodeRedeemJob, GiftCodeRosterSync, GiftCodeExpiryJob, SearchBackfill, SearchRebuildJob, DbLogWriter, ApiCallLog, SiteRequestLog, ResourceViews, RequestLogWriter, ImageStore, BackgroundRefreshQueue, DataReset), `docs/deploy-oracle.md`
- Test: `Kingshot-Utils.Tests/Data/DbLaneTests.cs`, `Kingshot-Utils.Tests/Storage/CrawlerParallelismTests.cs`

**Interfaces:**
- Produces: `public enum DbLaneKind { Web, Background }`; `public static class DbLane { public static DbLaneKind Now { get; } public static IDisposable UseBackground(); }` — an `AsyncLocal`, written exactly like `ApiCallSource` in `MightPulse/ApiCallLog.cs:13-42`; default is `Web`.
- `DbOptions` gains `public string? BackgroundConnectionString { get; init; }` (not `required`; `MySqlDb` falls back to `ConnectionString` when null, so `new DbOptions { ConnectionString = … }` in `Keys/ApiKeyStoreTests.cs:24` still compiles) and `public int BackgroundPoolSize { get; init; } = 30`.
- `DbOptions.FromConfiguration` reads `Db:WebPoolSize` (40), `Db:BackgroundPoolSize` (30), `Db:WebCommandTimeoutSeconds` (30), `Db:BackgroundCommandTimeoutSeconds` (120). Web and read-only strings get the web pool size and timeout; the background string gets the background ones. `Normalize` takes the two numbers as parameters.
- `MySqlDb.OpenAsync`: when `DbLane.Now == Background` use the background string (read-only requests in the background lane also use it).
- `internal static int CrawlerJob.CapParallelism(int wanted, int backgroundPoolSize) => Math.Max(1, Math.Min(wanted, backgroundPoolSize - 6));`

- [ ] **Step 1: Write the failing tests.**
  - `DbLaneTests.Web_is_the_default_lane`: open a connection through `f.Services.GetRequiredService<IMySqlDb>().OpenAsync()`; `new MySqlConnectionStringBuilder(conn.ConnectionString)` has `MaximumPoolSize == 40` and `DefaultCommandTimeout == 30`.
  - `DbLaneTests.Background_lane_uses_the_background_pool`: inside `using (DbLane.UseBackground())` the same call gives `30` and `120`.
  - `DbLaneTests.The_lane_ends_with_its_scope`: after disposing, `DbLane.Now == DbLaneKind.Web`.
  - `DbLaneTests.Pool_sizes_come_from_configuration`: `new SiteFactory().WithConfig("Db:WebPoolSize", "7")` gives `MaximumPoolSize == 7`.
  - `DbLaneTests.JobLoop_runs_its_work_in_the_background_lane`: a `JobLoop.RunAsync` work delegate records `DbLane.Now`; assert `Background`.
  - `CrawlerParallelismTests`: `[InlineData(128, 30, 24)]`, `[InlineData(4, 30, 4)]`, `[InlineData(64, 5, 1)]` on `CapParallelism`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~DbLaneTests|FullyQualifiedName~CrawlerParallelismTests"`. Expected: compile failure.
- [ ] **Step 3: Implement** `DbLane`, the `DbOptions` and `MySqlDb` changes, and `using var lane = DbLane.UseBackground();` as the first line inside `JobLoop.RunAsync`'s call to `work` and at the top of each listed service's `ExecuteAsync` (or its `Task.Run` body).
- [ ] **Step 4:** Apply `CapParallelism` where `CrawlerJob` computes the degree of parallelism, passing `DbOptions.BackgroundPoolSize`.
- [ ] **Step 5:** In the PR description state MySQL's `max_connections` (default 151) against 40 + 30 + the leadership connection, and document the four `Db:` keys in `docs/deploy-oracle.md`.
- [ ] **Step 6: Run the whole suite.** Expected: pass. A page test that now fails with a command timeout names a query slower than 30 s on the test data: list it in the PR; do not raise the default.
- [ ] **Step 7: Commit** `Database: separate pools and time limits for pages and background work`.

### Task 4: Backup streams from disk (after Task 2)

**Files:**
- Modify: `Kingshot-Utils/Controllers/AdminController.cs:336-357`, `Views/Admin/Controls.cshtml` (flash), both resx files
- Test: `Kingshot-Utils.Tests/Admin/AdminBackupTests.cs`

**Interfaces:**
- Produces: `public sealed class BackupGate { public bool TryEnter(); public void Exit(); }` registered as a singleton (one `SemaphoreSlim(1,1)`, `Wait(0)`).
- The action writes with `MySqlBackup.ExportToStream` into `new FileStream(Path.Combine(Path.GetTempPath(), "kingshot-backup-" + Guid.NewGuid().ToString("N") + ".sql"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous)`, rewinds, and returns `File(stream, "application/sql", name)`. The gate is released when the export finishes or fails, and the stream is disposed on failure.
- When the gate is taken: `RedirectToTab(AdminTab.Controls, "backup-busy")`; resx key `Admin.Controls.BackupBusy` (en + ar).
- Carries `[RequestDeadline(DeadlineKind.Long)]` from Task 2.

- [ ] **Step 1: Write the failing tests.**
  - `Backup_leaves_no_temp_file_behind`: count `kingshot-backup-*.sql` in `Path.GetTempPath()`; GET `/admin/backup`, read the body to the end, dispose the response; the count is unchanged; the body contains `CREATE TABLE`.
  - `A_second_backup_while_one_runs_is_refused`: resolve `BackupGate` from `f.Services`, call `TryEnter()`; GET `/admin/backup` is a 302 whose `Location` contains `done=backup-busy`; after `Exit()` a GET is 200.
  - `A_failed_export_releases_the_gate_and_the_file`: replace `IMySqlDb` with `FaultyMySqlDb` whose `OpenAsync` throws (extend `FaultyMySqlDb` with `public bool FailOpen { get; set; }`); GET gives the error page; `BackupGate.TryEnter()` is true afterwards; temp count unchanged.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AdminBackupTests"`. Expected: fail.
- [ ] **Step 3: Implement.** Keep `Backup_returns_sql_dump` in `AdminPageTests.cs:419` passing unchanged.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~AdminBackupTests|FullyQualifiedName~AdminPageTests"`. Expected: pass.
- [ ] **Step 5: Commit** `Backup: stream from a temp file, one at a time`.

### Task 5: Outage behaviour

**Files:**
- Modify: `Kingshot-Utils/Program.cs:338-360` (order), `Kingshot-Utils/Access/IpBlockList.cs:199-218`, `Kingshot-Utils/Settings/ISiteSettingsService.cs`, `Kingshot-Utils/Settings/SiteSettingsService.cs`, `Kingshot-Utils/Access/FeatureAccessStore.cs:20-40`, `Kingshot-Utils/Access/LiveApiRateLimiting.cs`, `Kingshot-Utils/Views/Shared/_Layout.cshtml:37-42`
- Create: `Kingshot-Utils/Access/HomeLimitExemptionMiddleware.cs`
- Test: `Kingshot-Utils.Tests/Diagnostics/OutageTests.cs`, additions to `Settings/SiteSettingsServiceTests.cs`

**Interfaces:**
- `ISiteSettingsService` gains `SiteSettings? Peek() => null;` (default interface method). `SiteSettingsService.Peek()` returns the last loaded settings even when expired, or null if never loaded.
- `SiteSettingsService.FailureLifetime = TimeSpan.FromSeconds(5)`: after a failed load, `GetAsync` rethrows the stored exception without touching the database until the lifetime passes. A successful load clears it. `FeatureAccessStore` gets the same two things (`FailureLifetime`, fail-fast inside it).
- `HomeLimitExemptionMiddleware`: runs just before `UseRateLimiter()`; for the Home index route only, awaits `SafeSiteSettings.GetAsync` and `HomeKingdomResolver.PersonalAsync`, and sets `HttpContext.Items[HomeLimitExemptionMiddleware.Key] = true` when the old inline condition held; any exception leaves it unset. The `live-api` partitioner reads that item and `ISiteSettingsService.Peek() ?? new SiteSettings()`; it contains no `GetAwaiter().GetResult()`.
- Pipeline order becomes: forwarded headers → `/healthz` → exception handler (and HSTS) → request log → IP block → security headers → the rest unchanged.
- `IpBlockMiddleware`: if loading the list throws, log a warning once per `FailureLifetime` and let the request through.
- `_Layout.cshtml`: the feature-access calls at L37-42 are wrapped like the home resolver at L55-63; on failure every gated link is treated as hidden.

- [ ] **Step 1: Write the failing tests** in `OutageTests.cs`, with `FaultyMySqlDb(inner, _ => true)` installed through `ConfigureTestServices` and `WithEnvironment("Production")`:
  - `Database_down_from_the_first_request_gives_the_branded_error_page`: first request ever to `/`; status 500; body contains `id="main"` and the site's error heading; body is not empty.
  - `Database_down_does_not_block_healthz`: `/healthz` is 503 with `"db":"down"`.
  - `An_outage_is_not_a_query_per_request`: wrap with `RecordingMySqlDb` outside the faulty one; ten GETs to `/` inside the failure lifetime produce at most one `SELECT json FROM site_settings` statement.
  - `The_site_recovers_when_the_database_returns`: set `Broken = false`, advance the `FakeTimeProvider` by `FailureLifetime`; GET `/` is 200.
  - `A_blocked_list_that_cannot_load_lets_visitors_through`: only `ip_blocks` queries fail; GET `/privacy` is 200.
  - `Rate_limiter_source_has_no_blocking_wait`: read `Access/LiveApiRateLimiting.cs` from source (pattern: `Js/SiteJsReloadCapTests.cs`) and assert it does not contain `GetResult(`.
  - In `SiteSettingsServiceTests`: `A_failed_load_is_remembered_briefly` and `Peek_returns_the_last_loaded_settings_after_expiry`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~OutageTests|FullyQualifiedName~SiteSettingsServiceTests"`. Expected: fail.
- [ ] **Step 3: Implement** in this order: `Peek` and failure memory; `FeatureAccessStore`; layout guard; middleware order; IP block fail-open; `HomeLimitExemptionMiddleware` and the partitioner.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~Outage|FullyQualifiedName~SiteSettings|FullyQualifiedName~RateLimit|FullyQualifiedName~IpBlock|FullyQualifiedName~ShellResilience|FullyQualifiedName~HealthEndpoint"`. Expected: pass.
- [ ] **Step 5: Commit** `Outage: branded error page, no query per request, no blocked threads`.

### Task 6: Small leaks and open doors (after Task 2)

**Files:**
- Modify: `Kingshot-Utils/Access/LiveApiRateLimiting.cs`, `Kingshot-Utils/Controllers/ImagesController.cs`, `Kingshot-Utils/Images/ImageStore.cs:38`, `Kingshot-Utils/GiftCodes/Redeem/RedeemExits.cs:89,135,343`, `Kingshot-Utils/GiftCodes/Redeem/RedeemProxyList.cs:58-65,239-248`, `Kingshot-Utils/Data/Reset/DataReset.cs:292`, settings files per Global Constraints
- Test: `Kingshot-Utils.Tests/Access/GlobalRateLimitTests.cs`, `Kingshot-Utils.Tests/Features/ImageLimitTests.cs`, additions to the existing `RedeemExits`, proxy and data-reset test files

**Interfaces:**
- Settings: `GlobalPerIpPermitsPerMinute = 600` (60–6000), `ImagePerIpPermitsPerMinute = 240` (30–2000), `GiftRedeemProxyCheckParallel = 25` (1–100).
- `LiveApiRateLimiting.ImagesPolicyName = "images"`; `[EnableRateLimiting(ImagesPolicyName)]` on `ImagesController`.
- `o.GlobalLimiter`: fixed window per IP using `GlobalPerIpPermitsPerMinute` from `Peek()` (Task 5; until Task 5 merges use `new SiteSettings()` defaults and note it). Requests whose path has a file extension, and signed-in owners, get `RateLimitPartition.GetNoLimiter`.
- `ImageStore`: `Channel.CreateBounded<…>(new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropWrite })`; a dropped write also removes its key from the dedupe dictionary.
- `RedeemExits`: a retired invoker is disposed five minutes after retirement (checked whenever exits are rebuilt), not only in `Dispose`.
- `RedeemProxyList`: each check disposes its handler and client when it ends; parallelism comes from `GiftRedeemProxyCheckParallel`.
- `DataReset`: runs `SET SESSION lock_wait_timeout = 10` on its connection before the first `TRUNCATE`; a lock wait timeout is reported through the existing failure path with the table name.
- The per-user claim locks are removed in stage 1c; do not touch `HomeClaimRuns` here.

- [ ] **Step 1: Write the failing tests.**
  - `GlobalRateLimitTests.A_flood_from_one_address_is_refused_with_429`: save `GlobalPerIpPermitsPerMinute = 60`; 61 GETs to `/privacy`; the last is 429 with `Retry-After`.
  - `GlobalRateLimitTests.Static_files_are_not_counted`: 200 GETs to `/css/site.css` are all 200.
  - `ImageLimitTests.Image_requests_have_their_own_limit`: save `ImagePerIpPermitsPerMinute = 30`; the 31st GET to `/img/<any 64 hex>` is 429.
  - `ImageStore_drops_when_full_and_forgets_the_key`: enqueue 2001 distinct keys with the consumer not started; the 2001st key can be enqueued again later.
  - `Retired_exits_are_disposed_after_five_minutes`: with `FakeTimeProvider`, retire an exit, advance 5 min, rebuild; the retired invoker's handler reports disposed (use a handler subclass that records `Dispose`).
  - `Reset_reports_a_lock_wait_instead_of_hanging`: hold a metadata lock on one table from another connection (`LOCK TABLES … READ`); the reset fails within 15 s with that table's name in the reported error.
- [ ] **Step 2: Run** each new filter. Expected: fail.
- [ ] **Step 3: Implement**, one sub-item at a time, running its test after each.
- [ ] **Step 4: Run the whole suite.** Expected: pass. Tests that issue more than 600 requests from one address in a minute must lift the setting in their own set-up, not in product code.
- [ ] **Step 5: Commit** `Limits: global and image rate limits, bounded image queue, tidy redeem exits, reset lock wait`.

### Task 7: Admin pages stop calling out on load

**Files:**
- Modify: `Kingshot-Utils/MightPulse/Keys/ApiKeyUsageService.cs`, `Kingshot-Utils/Controllers/AdminKeysController.cs:27-39,113-121`, `Kingshot-Utils/Controllers/AdminUsageController.cs`, `Kingshot-Utils/Features/Admin/AdminStatusService.cs:19`, `Views/AdminKeys/Index.cshtml`, `Views/AdminUsage/Index.cshtml`, `Views/Admin/Status.cshtml`, `Program.cs` (make `ApiKeyUsageService` a singleton if it is not), both resx files
- Test: `Kingshot-Utils.Tests/Keys/ApiKeyUsageCheckTests.cs`, updates to the existing AdminKeys, AdminUsage and AdminStatus page tests

**Interfaces:**
- `ApiKeyUsageService` gains:
  - `public sealed record UsageCheck(ApiKeyUsageSummary Summary, DateTimeOffset CheckedUtc);`
  - `public UsageCheck? Last { get; }` — the last finished check, kept in memory.
  - `public bool Checking { get; }`
  - `public bool StartCheck()` — starts one background run if none is running (returns false if one is); the run uses its own 30-second deadline and the background lane, calls the existing `GetAsync`, also runs the tier check for keys with `TierCheckedUtc is null` (moved here from `AdminKeysController.PageAsync`), then sets `Last`. It never throws to the caller; failures are logged.
  - Constructor gains `TimeProvider time, ILogger<ApiKeyUsageService>? logger = null, ApiKeyStore? store = null, IApiKeyTester? tester = null`.
- GET `/admin/keys`, `/admin/usage` and the admin Status tab render from `Last` only. When `Last` is null they call `StartCheck()` and show `Admin.Usage.NeverChecked`. They show `Admin.Usage.CheckedAt` with a `<time data-local>` and, while `Checking`, `Admin.Usage.Checking`.
- `[HttpPost("check")] [ValidateAntiForgeryToken]` on both controllers: calls `StartCheck()` and redirects back with `done=checking`. The Status tab gets the same button posting to `/admin/usage/check` with a `returnUrl`.
- `AdminStatus.Usage` is filled from `Last` (first key), no live call.

- [ ] **Step 1: Write the failing tests** with `FakeMightPulseClient` and `FakeMightPulseClientFactory`:
  - `Opening_the_keys_page_makes_no_usage_call_in_the_request`: set `fake.Usage` to block on a gate; GET `/admin/keys` returns 200 while the gate is still closed.
  - `Opening_the_usage_page_makes_no_usage_call_in_the_request`: same for `/admin/usage`.
  - `Status_tab_makes_no_usage_call_in_the_request`: same for the Status tab.
  - `Check_now_fills_the_last_result`: POST `/admin/usage/check` → 302 with `done=checking`; open the gate; poll `ApiKeyUsageService.Checking` until false (max 5 s); GET `/admin/usage` shows the fake's daily numbers and `data-usage-checked`.
  - `A_second_check_while_one_runs_does_not_start_another`: `StartCheck()` twice with the gate closed → `true`, `false`; `fake.Usage.Calls` equals the number of keys.
  - `A_failed_check_keeps_the_previous_result`: fill once; make the fake throw; check again; `Last` still holds the first numbers.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~ApiKeyUsageCheckTests"`. Expected: fail.
- [ ] **Step 3: Implement** the service changes, then the three pages and two POST actions, then the resx keys `Admin.Usage.NeverChecked`, `Admin.Usage.CheckedAt`, `Admin.Usage.Checking`, `Admin.Usage.CheckNow` (en + ar).
- [ ] **Step 4:** Update existing page tests that expected usage numbers on first GET to run a check first (helper `await CheckedAsync(f)` that calls `StartCheck()` and waits).
- [ ] **Step 5: Run** `--filter "FullyQualifiedName~ApiKeyUsage|FullyQualifiedName~AdminKeys|FullyQualifiedName~AdminUsage|FullyQualifiedName~AdminStatus|FullyQualifiedName~AdminPageTests"`. Expected: pass.
- [ ] **Step 6: Commit** `Admin: usage and key pages read the last check instead of calling out`.

### Task 8: Server guard rails

**Files:**
- Create: `Kingshot-Utils/Diagnostics/SelfCheck.cs`
- Modify: `Kingshot-Utils/Program.cs` (first lines), `deploy/oracle/compose.yml`, `deploy/oracle/setup.sh`, `docker-compose.yml` (same healthcheck, no limits), `docs/deploy-oracle.md`, `docs/ops/recovery-drills.md` (rehearsal template)
- Test: `Kingshot-Utils.Tests/Diagnostics/SelfCheckTests.cs`, `Kingshot-Utils.Tests/Deploy/ComposeFileTests.cs`

**Interfaces:**
- `public static class SelfCheck { public const string Flag = "--healthcheck"; public static Task<int> RunAsync(HttpMessageHandler? handler = null, string url = "http://127.0.0.1:8080/healthz", TimeSpan? timeout = null); }` — one GET with a 4-second timeout. Returns 0 for **any** HTTP response (200 and 503 alike: the app is alive even when the database is down), 1 when there is no response in time or the connection is refused. `Program.cs` starts with `if (args.Contains(SelfCheck.Flag)) return await SelfCheck.RunAsync();` before the builder is created.
- `compose.yml`, service `app`: `healthcheck: { test: ["CMD", "dotnet", "Kingshot-Utils.dll", "--healthcheck"], interval: 30s, timeout: 10s, retries: 3, start_period: 180s }`, `mem_limit: 3g`, `stop_grace_period: 30s`. Service `db`: `mem_limit: 5g`. Service `cloudflared`: `mem_limit: 256m`.
- `setup.sh`: installs `/etc/cron.d/kingshot-heal` containing `* * * * * root docker ps -q --filter health=unhealthy --filter label=com.docker.compose.service=app | xargs -r docker restart >> /var/log/kingshot-heal.log 2>&1` (Compose does not restart an unhealthy container by itself).

- [ ] **Step 1: Write the failing tests.**
  - `SelfCheckTests.A_healthy_answer_is_alive`: `FakeHttpHandler` enqueues 200 → `RunAsync` returns 0.
  - `SelfCheckTests.A_database_down_answer_is_still_alive`: 503 → 0.
  - `SelfCheckTests.No_answer_is_not_alive`: `EnqueueThrow(new HttpRequestException())` → 1; and a handler that never completes with `timeout: 50 ms` → 1.
  - `ComposeFileTests.The_app_has_a_healthcheck_and_every_service_a_memory_limit`: read `deploy/oracle/compose.yml` as text; assert it contains `--healthcheck`, and that each of the three service blocks contains `mem_limit:`.
  - `ComposeFileTests.Setup_installs_the_heal_job`: `deploy/oracle/setup.sh` contains `kingshot-heal` and `health=unhealthy`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SelfCheckTests|FullyQualifiedName~ComposeFileTests"`. Expected: fail.
- [ ] **Step 3: Implement** `SelfCheck`, the `Program.cs` line, the compose and script changes.
- [ ] **Step 4:** Verify by hand that the flag works in the built image: `docker build -t ks-selfcheck .` then `docker run --rm --entrypoint dotnet ks-selfcheck Kingshot-Utils.dll --healthcheck; echo $?` prints `1` (nothing is listening), within about 5 seconds and without starting the site.
- [ ] **Step 5:** Write the owner's rehearsal into `docs/deploy-oracle.md` and the PR description: after the deploy, on the server run `docker inspect --format '{{.State.Health.Status}}' kingshot-app-1` (expect `healthy`), `docker stats --no-stream` (limits shown), then `docker kill --signal=STOP kingshot-app-1` (freezes the app without ending it) and confirm `/var/log/kingshot-heal.log` shows a restart within three minutes. The PR is not called ready to merge until the description carries this rehearsal and a note that it must be done at a quiet hour.
- [ ] **Step 6: Run** the two filters. Expected: pass.
- [ ] **Step 7: Commit** `Deploy: app healthcheck, self-heal and memory limits`.

---

## Order and parallelism

- Start: Task 1, Task 2 and Task 5 (different files apart from `Program.cs` lines; rebase keeps both).
- After Task 1: Task 3. After Task 2: Tasks 4 and 6. Any time: Tasks 7 and 8.
- At most three builders at once, started one after another.
