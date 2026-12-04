# Revamp stage 1b: outside calls never hold a page — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A visitor page waits at most `LiveWaitSeconds` (default 6) in total for game data; the fetch itself runs off the request, finishes on its own and is shared by everyone waiting for the same thing.

**Architecture:** `ResilientMightPulseClient.Run` is split into "look up what we have" and "fetch live". A visitor request that misses hands the resource to a new visitor lane (a small in-process worker pool with one shared task per resource key) and waits for it within a per-request budget. When the budget runs out the page renders its shell with a "fetching" state; a small script polls `GET /refresh/status` and swaps `main` when the data is there. The Refresh button and Advisor use the same lane. Background work (crawler, jobs, admin) keeps today's direct path and today's ceilings.

**Tech Stack:** ASP.NET Core 10 MVC, Dapper + MySqlConnector, xUnit with `SiteFactory` and the existing MightPulse fakes, plain script in `wwwroot/js/site.js`.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md`, section 6.1 item 2. Depends on stage 1a Task 2 (request deadlines) being on the base branch: the 10 s page deadline must stay above the 6 s wait.

## Global Constraints

- Everything in the stage 1a plan's Global Constraints applies (`docs/superpowers/plans/2026-12-03-revamp-stage-1a-guard-rails.md`): one PR per task, never merge, build and test commands, test database, the `ListPageSize` pattern for every new setting, English/Arabic key parity, Codex comments resolved.
- PRs are stacked in task order: Task 1 branches from the stage 1a Task 2 branch (or `origin/main` once that is merged); each later task branches from the one before.
- `IMightPulseClient` method signatures do not change.
- New settings go in the fold `Admin.Settings.LimitsTitle` created by stage 1a Task 2:

  | Setting | Default | Range | Meaning |
  |---|---|---|---|
  | `LiveWaitSeconds` | 6 | 1–30 | longest a page waits for game data, all resources together |
  | `VisitorFetchSeconds` | 20 | 5–75 | longest one visitor-lane fetch may run |
  | `VisitorLaneWorkers` | 2 | 1–8 | visitor fetches running side by side |
  | `VisitorLaneCapacity` | 100 | 10–1000 | visitor fetches waiting or running |
  | `LivePollSeconds` | 2 | 1–30 | seconds between status polls |
  | `LivePollMaxTries` | 30 | 1–120 | polls before the page offers "try again" |

- Sources are never paused automatically. No provider names on visitor pages.
- Background callers (`ApiCallSource.Now` other than `Visitor` and `RefreshButton`) behave exactly as today: 75 s HTTP timeout, `wait=60`, site-source waits.
- My call, not in the spec: `VisitorFetchSeconds` exists because the spec bounds the visitor's wait but leaves the length of the fetch that "carries on" open; without a ceiling a visitor fetch could hold a worker for 75 s.

## Review Focus

1. Two visitors open the same never-seen player at once: one outside call is made, both pages get the answer. (Task 2)
2. The fetch finishes one second after the visitor's budget ran out: it is saved, and the next poll says `ready`. (Tasks 2, 3)
3. The lane is full, the allowance is used up, the site is in cached-only mode, or the visitor is judged a bot: the page says "not available right now" at once and shows no fetching state. (Task 2)
4. A page needs three resources and each is slow: the page still answers within `LiveWaitSeconds` plus database time, not three times that. (Task 2)
5. Scripts are off: the fetching page reloads by `retry-after` as today, at most 12 times, then shows the button. (Task 3)

---

### Task 1: One deadline inside a fetch

**Files:**
- Create: `Kingshot-Utils/MightPulse/LiveDeadline.cs`
- Modify: `Kingshot-Utils/MightPulse/ResilientMightPulseClient.cs` (`Run`, `FromSiteAsync`), `Kingshot-Utils/MightPulse/Site/MightPulseSiteSource.cs` (`TakeTurnAsync`, the timeout block), `Settings/SiteSettings.cs` and the settings pattern files for `VisitorFetchSeconds`
- Test: `Kingshot-Utils.Tests/MightPulse/LiveDeadlineTests.cs`

**Interfaces:**
- Produces: `public static class LiveDeadline { public static DateTimeOffset? Now { get; } public static IDisposable Use(DateTimeOffset until); public static TimeSpan? Remaining(TimeProvider time); }` — an `AsyncLocal`, written like `ApiCallSource` in `MightPulse/ApiCallLog.cs:13-42`. `Remaining` returns null when no deadline is set and `TimeSpan.Zero` when it has passed.

- [ ] **Step 1: Failing tests** (fakes: the existing fake site source and fake client factory; `FakeTimeProvider`):
  - `No_deadline_keeps_todays_limits`: with no `LiveDeadline`, a refresh from `ApiCallSource.RefreshButton` still passes `wait = 60` to `factory.ForLease`.
  - `A_deadline_drops_the_wait_parameter`: inside `LiveDeadline.Use(now + 20 s)`, `ForLease` receives `waitSeconds == null`.
  - `An_api_call_past_the_deadline_ends_as_timeout`: the fake call never completes; advance the clock 20 s; result is `Unavailable` with `ErrorCode == "timeout"`, the lease was aborted (`pool.Abort`), and nothing was saved.
  - `A_passed_deadline_makes_no_call`: `LiveDeadline.Use(now - 1 s)`; no site read, no lease acquired, result `Unavailable` / `"timeout"`.
  - `The_site_source_wait_is_capped_by_the_deadline`: site pace wait would be 30 s, deadline in 5 s → outcome `SiteOutcome.Busy` without delay.
  - `The_site_source_timeout_is_capped_by_the_deadline`: `SiteSourceTimeoutSeconds = 60`, deadline in 5 s, the fake page never answers → `SiteOutcome.Timeout` after 5 s.
  - Settings tests for `VisitorFetchSeconds` copied from `Settings/SiteSettingsPagingTests.cs`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~LiveDeadlineTests"`. Expected: does not compile.
- [ ] **Step 3: Implement.** In `Run`: when `LiveDeadline.Remaining(time)` is not null, set `wait = null`, return the timeout result when it is zero, and run both `FromSiteAsync` and each `call(...)` under a token linked to `ct` that cancels at the deadline; a cancellation caused by the deadline (not by `ct`) takes the existing abort path and returns `Unavailable` / `"timeout"`. In the site source: the busy threshold is `min(SiteSourceMaxWaitSeconds, remaining)` and the request timeout is `min(SiteSourceTimeoutSeconds, remaining)`.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~Resilient|FullyQualifiedName~SiteSource`. Expected: pass.
- [ ] **Step 5: Commit** `Live data: one deadline bounds a whole fetch`.

### Task 2: Visitor lane and the page budget

**Files:**
- Create: `Kingshot-Utils/MightPulse/Storage/VisitorFetchLane.cs`, `Kingshot-Utils/MightPulse/PageWaitBudget.cs`
- Modify: `Kingshot-Utils/MightPulse/ResilientMightPulseClient.cs`, `Kingshot-Utils/MightPulse/MightPulseServiceCollectionExtensions.cs`, the settings pattern files for `LiveWaitSeconds`, `VisitorLaneWorkers`, `VisitorLaneCapacity`, `LivePollSeconds`
- Test: `Kingshot-Utils.Tests/MightPulse/VisitorFetchLaneTests.cs`, `Kingshot-Utils.Tests/MightPulse/PageWaitTests.cs`

**Interfaces:**
- Consumes: `LiveDeadline.Use` (Task 1).
- Produces:
  - `IMightPulseRefresher` gains `Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct)`: the live half of `Run` with `refresh: false` (site source, API attempts, save, memory cache, negative cache), with no look-up and no bot check.
  - `public sealed class VisitorFetchLane : IHostedService` (singleton), constructor `(Func<IMightPulseRefresher> refresher, ISiteSettingsService settings, TimeProvider time, ILogger<VisitorFetchLane>? logger = null)`:
    - `Task<MightPulseStatus>? TryStart(MightPulseResource r, Func<IMightPulseRefresher, CancellationToken, Task<MightPulseResult<object>>>? work = null, string source = ApiCallSource.Visitor)` — returns the shared task for `r.Key` if one is in flight, else queues one; null when `VisitorLaneCapacity` keys are already waiting or running. `work` defaults to `FetchMissAsync`. The task never faults: an exception becomes `Unavailable`.
    - `bool InFlight(string resourceKey)`; `int PendingCount`.
    - Workers: one dispatcher reads the channel and starts a fetch whenever fewer than `VisitorLaneWorkers` (read from settings each time) are running. Each fetch runs under `ApiCallSource.Use(source)`, `LiveDeadline.Use(now + VisitorFetchSeconds)`, `CallPriority.Interactive`, and the host's stopping token only — never a request token.
  - `public static class PageWaitBudget { public static TimeSpan Remaining(HttpContext? http, int liveWaitSeconds, TimeProvider time); }` — the first call in a request stores `now + liveWaitSeconds` in `http.Items`; later calls return what is left (never negative). With no `HttpContext` it returns `TimeSpan.Zero`.
  - New result shape for "still fetching": `MightPulseStatus.Pending` with `ErrorCode = "fetching"`, `RetryAfter = LivePollSeconds`, `ResourceKey` set. New error code `"busy"` (`Unavailable`) for a full lane.

- [ ] **Step 1: Failing lane tests** (`VisitorFetchLaneTests`, fake refresher with controllable completion):
  - `Two_starts_for_one_key_share_one_fetch` (refresher called once, both tasks complete with `Ok`).
  - `No_more_than_the_set_number_run_side_by_side` (workers 2, start 5 keys, assert 2 running; complete one, a third starts).
  - `A_full_lane_refuses` (capacity 10, the 11th distinct key returns null; `InFlight` false for it).
  - `A_fetch_runs_under_the_visitor_source_with_a_deadline` (inside the fake: `ApiCallSource.Now == "visitor"`, `LiveDeadline.Remaining(time) == 20 s`).
  - `A_throwing_fetch_completes_as_unavailable_and_frees_the_key`.
  - `Changing_the_worker_setting_applies_without_a_restart`.
- [ ] **Step 2: Failing page tests** (`PageWaitTests`, `SiteFactory` with the fake API whose answer is held by a `TaskCompletionSource`; `LiveWaitSeconds = 1`):
  - `A_fast_answer_renders_the_page_as_today`: `GET /players/{id}` → 200 with the profile.
  - `A_slow_answer_renders_the_fetching_state_within_the_budget`: answer held → response within 3 s, body has `data-problem="Pending"`; then release the answer and assert a second `GET` shows the profile (the fetch carried on and was saved).
  - `Two_visitors_cause_one_outside_call`.
  - `Three_slow_resources_share_one_budget`: `GET /kvk/{kid}` with all calls held → response within 3 s.
  - `Stored_data_is_served_without_waiting`: a stored copy exists and the API is held → 200 with the stored copy at once.
  - `No_fetching_state_when_a_fetch_cannot_happen` (theory): cached-only mode → `data-problem="QuotaExhausted"`; bot user agent with `BotsMayFetchLive = false` → `Unavailable`; no key available → `QuotaExhausted`; lane full (capacity filled by held fetches) → `Unavailable`. In none of them is the outside API called for this request.
  - `Background_callers_do_not_use_the_lane`: a call under `ApiCallSource.Use(ApiCallSource.Crawler)` reaches the API directly and `lane.PendingCount == 0`.
  - Settings tests for the four settings.
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~VisitorFetchLaneTests|FullyQualifiedName~PageWaitTests"`. Expected: does not compile.
- [ ] **Step 4: Implement `VisitorFetchLane`, `PageWaitBudget`, `FetchMissAsync`.** Register the lane as singleton and hosted service next to `BackgroundRefreshQueue` (`MightPulseServiceCollectionExtensions.cs:39-50`); pass it to the client as an optional constructor parameter `VisitorFetchLane? lane = null`.
- [ ] **Step 5: Route visitor misses through the lane.** In `Run`, after the look-up misses and the cached-only and bot checks pass, when `!refresh && ApiCallSource.Now == ApiCallSource.Visitor && lane is not null && http?.HttpContext is not null`:
  1. if `!s.MightPulseApiEnabled` and the site source cannot read this kind, or `!pool.AnyAvailable(...)` and the site source cannot read this kind → return today's `api_off` / `no_key` results;
  2. `var fetch = lane.TryStart(resource)`; null → `Unavailable` / `"busy"`;
  3. `await fetch.WaitAsync(PageWaitBudget.Remaining(...), time, ct)`; on `TimeoutException` → the `"fetching"` result above;
  4. when it completed: return `cache.Get<T>(key)` as a served result if present; the negative-cache entry if present; otherwise `new(status, ResourceKey: key)` from the lane's status (`Transient` resources are not saved: for those the lane's `work` returns the value and the request reads it from a short-lived memory entry keyed `"lane|" + key`, removed on read).
  Every other caller keeps the existing code path unchanged.
- [ ] **Step 6: Run** the two filters plus `FullyQualifiedName~Resilient|FullyQualifiedName~Players|FullyQualifiedName~Kvk|FullyQualifiedName~Kingdom`. Expected: pass.
- [ ] **Step 7: Commit** `Live data: pages wait within a budget, the fetch runs off the request`.

### Task 3: Fetching state and the status endpoint

**Files:**
- Modify: `Kingshot-Utils/Controllers/RefreshController.cs`, `Kingshot-Utils/Access/LiveApiRateLimiting.cs`, `Kingshot-Utils/Views/Shared/_ApiProblem.cshtml`, every view that renders `_ApiProblem` (find with a search for `name="_ApiProblem"`), `Kingshot-Utils/wwwroot/js/site.js` (first IIFE), both resx files, `wwwroot/css/site.css` (only if an existing `notice` style does not fit), the settings pattern files for `LivePollMaxTries`
- Test: `Kingshot-Utils.Tests/MightPulse/RefreshStatusTests.cs`; browser check with the project's existing Playwright setup if present, otherwise the manual check in Step 6

**Interfaces:**
- Consumes: `VisitorFetchLane.InFlight`, the `"fetching"` result (Task 2).
- Produces:
  - `GET /refresh/status?resourceKey=<key>` → `200 {"state":"pending"|"ready"|"notfound"|"unavailable"}`, `Cache-Control: no-store`. Order: `lane.InFlight(key)` → `pending`; memory cache or stored copy → `ready`; negative cache → `notfound`; otherwise `unavailable`. An unparsable key → 400. It never starts a fetch and never calls out. Rate limit: new policy `LiveApiRateLimiting.StatusPolicyName = "refresh-status"`, fixed window per IP, 120 per minute (the same shape as `SuggestionsPolicyName`).
  - `_ApiProblem` takes its model unchanged and reads `ViewData["FetchingKey"]` (string?). When the status is `Pending` and a key is given, the notice element carries `data-fetching-key`, `data-poll-seconds`, `data-poll-max`, `data-unavailable-text`, `data-notfound-text`, and a hidden "try again" button (`data-reload`, existing). Text keys: `Problem.Fetching` ("Fetching the latest data…" / "جارٍ جلب أحدث البيانات…"), `Problem.FetchUnavailable` ("This data is not available right now." / "هذه البيانات غير متاحة الآن."), `Problem.FetchNotFound` ("Nothing was found." / "لم يُعثر على شيء.").

- [ ] **Step 1: Failing tests** (`RefreshStatusTests`): one test per state in the order above; `An_unparsable_key_is_a_bad_request`; `Status_never_calls_out` (fake API call count stays 0); `A_fetching_page_carries_the_key_and_poll_settings` (`GET` a held player page → the notice has `data-fetching-key` equal to the resource key, `data-poll-seconds="2"`, `data-poll-max="30"`, and the `retry-after` meta is still present); settings tests for `LivePollMaxTries`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RefreshStatusTests"`. Expected: fail.
- [ ] **Step 3: Implement the endpoint, the policy and the partial;** pass `view-data-FetchingKey="@data.ResourceKey"` from each view that renders `_ApiProblem` for a page result.
- [ ] **Step 4: Script.** In the first IIFE of `site.js`: move the swap code of the refresh submit handler (`site.js:474-492`) into `function swapMain(html, url)` and call it from the handler. Add the poller: when a `[data-fetching-key]` element exists and `fetch` and `DOMParser` are available, skip the `retry-after` reload timer; every `data-poll-seconds` call `/refresh/status`; on `ready` fetch `window.location.href` with `Accept: text/html` and `swapMain`; on `notfound` / `unavailable` put the matching text in `.notice-text`, set `data-problem` to `NotFound` / `Unavailable` and show the button; after `data-poll-max` tries, or on a network error three times in a row, call the existing `showStalled`. If the swapped page still has a `[data-fetching-key]`, the poller starts again for it with a fresh count.
- [ ] **Step 5: Run** the filter plus `FullyQualifiedName~PageWaitTests`. Expected: pass.
- [ ] **Step 6: Browser check** on a local run against `kingshot_test`: with the test hook that holds the fake answer (or `LiveWaitSeconds = 1` and a never-seen governor id), the page shows the fetching notice, fills in without a full reload, keeps the scroll position, and local times and sortable tables work after the swap; with scripts disabled it reloads by `retry-after`. Screenshot at 360 px and 1280 px, English and Arabic.
- [ ] **Step 7: Commit** `Live data: fetching state that fills in by itself`.

### Task 4: Refresh button through the lane

**Files:**
- Modify: `Kingshot-Utils/MightPulse/Storage/RefreshService.cs:100-184`, `Kingshot-Utils/Views/Shared/_DataStatus.cshtml:101-104`, `site.js` (poller selector)
- Test: `Kingshot-Utils.Tests/MightPulse/RefreshThroughLaneTests.cs`

**Interfaces:**
- Consumes: `VisitorFetchLane.TryStart(r, work, source)`, `PageWaitBudget`, the poller (Task 3).

- [ ] **Step 1: Failing tests:**
  - `A_fast_refresh_behaves_as_today` (flag `1`, `refresh_log` outcome `ok`).
  - `A_slow_refresh_returns_within_the_budget_as_pending`: held answer, `LiveWaitSeconds = 1` → 303 within 3 s with `refreshed=pending`; `refresh_log` row is `inflight`.
  - `The_log_row_is_finished_when_the_fetch_ends`: release the answer → the row becomes `ok` (or `failed` / `notfound` by the same mapping as `RefreshService.cs:153-159`).
  - `A_full_lane_reports_busy` (flag `nokey`, no row left `inflight`).
  - `The_pending_flash_carries_the_fetching_key` (the `data-refresh-result="pending"` element has `data-fetching-key`, `data-poll-seconds`, `data-poll-max`).
  - `Allowance_checks_are_unchanged` (too soon, cap, denied: same flags as today, lane untouched).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RefreshThroughLaneTests"`. Expected: fail.
- [ ] **Step 3: Implement.** After the existing evaluation and `inflight` insert, replace the direct `refresher.RefreshAsync` call with `lane.TryStart(r, (rf, c) => rf.RefreshAsync(r, CallPriority.Interactive, userId, c), adminOverride ? ApiCallSource.Admin : ApiCallSource.RefreshButton)` and wait within `PageWaitBudget`. The update of the `refresh_log` row moves into a continuation the lane runs when the fetch ends, using the singleton database service and `CancellationToken.None`; it captures only the row id, never the scoped service. Budget ran out → outcome `ApiPending`.
- [ ] **Step 4:** `_DataStatus` adds the fetching attributes to the result element when the flash is `pending`; the poller's selector covers it and, on `ready`, swaps `main` from the current URL without the `refreshed` flag.
- [ ] **Step 5: Run** the filter plus `FullyQualifiedName~Refresh`. Expected: pass.
- [ ] **Step 6: Commit** `Refresh: the button no longer holds the page`.

### Task 5: Advisor never calls out on load

**Files:**
- Create: `Kingshot-Utils/MightPulse/StoredOnly.cs`
- Modify: `Kingshot-Utils/MightPulse/ResilientMightPulseClient.cs` (`Run`), `Kingshot-Utils/Controllers/AdvisorController.cs:30-44,110-125,194-213`
- Test: `Kingshot-Utils.Tests/Advisor/AdvisorNoCallOutTests.cs`

**Interfaces:**
- Produces: `public static class StoredOnly { public static bool Now { get; } public static IDisposable Use(); }` (`AsyncLocal`). Inside it, a look-up miss in `Run` returns `Unavailable` with `ErrorCode = "stored_only"` and nothing is queued (no lane, no refresh-on-view).

- [ ] **Step 1: Failing tests:** `Opening_advisor_makes_no_outside_call` (linked governor with no stored profile, kingdom with no stored events; fake API count 0, lane `PendingCount == 0`, page is 200); `Opening_advisor_uses_stored_data_when_present` (prefill fields filled from a stored profile); `Refresh_my_profile_returns_within_the_budget` (held answer → the POST answers within 3 s with the "still updating" message).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AdvisorNoCallOutTests"`. Expected: fail.
- [ ] **Step 3: Implement `StoredOnly`;** wrap the `GetPlayerAsync` in `Prefill` and the `GetEventsAsync` in `Render` in `using var _ = StoredOnly.Use();`. `Save` with `refreshProfile` needs no change beyond Task 4.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~Advisor`. Expected: pass.
- [ ] **Step 5: Commit** `Advisor: opening the page never calls out`.

### Task 6: Pages ask for their resources side by side

**Files:**
- Modify: `Kingshot-Utils/Features/Kvk/KvkService.cs:45-50`, `Kingshot-Utils/Features/Kingdoms/KingdomService.cs:58-68`
- Test: `Kingshot-Utils.Tests/MightPulse/PageWaitTests.cs` (add)

- [ ] **Step 1: Failing test** `Kvk_asks_for_scores_and_both_kingdoms_together`: each fake answer takes 400 ms real time, `LiveWaitSeconds = 5` → the page is complete (no fetching state) in under 1.5 s after the matchup answer.
- [ ] **Step 2: Implement:** start the three calls of `KvkService.GetAsync` (`GetKvkScoresAsync`, both `GetKingdomAsync`) before awaiting any, then `await Task.WhenAll`. `KingdomService` stays sequential: its second call depends on the first answer.
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~PageWaitTests|FullyQualifiedName~Kvk"`. Expected: pass.
- [ ] **Step 4: Commit** `KvK: the page asks for its data side by side`.

---

## Order

Task 1 → 2 → 3 → 4 → 5; Task 6 any time after Task 2. One builder at a time on this stack; Tasks 5 and 6 may run together once Task 4 is done.
