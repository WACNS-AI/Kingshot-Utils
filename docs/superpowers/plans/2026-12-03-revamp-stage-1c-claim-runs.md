# Revamp stage 1c: Claim-all and redeem off the request — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pressing "Claim all" or "Redeem now" answers at once; the redeeming happens in a background run whose per-code results appear on the page as they arrive, and a run survives being looked at from another tab or a restart of the site.

**Architecture:** A claim run is a row in a new table with one child row per code. The `POST` checks eligibility exactly as today, writes the run and hands its id to an in-process worker that starts immediately and calls the existing `GiftRedeemService.RedeemNowAsync` per code. The Home card and the gift page poll an owner-only status endpoint. One active run per user is enforced by a unique column, so it holds across restarts; a run left active by a restart is marked interrupted when the site starts.

**Tech Stack:** ASP.NET Core 10 MVC, Dapper + MySqlConnector, MySQL 8.0 migration, xUnit with `SiteFactory` and the existing fake redeemer, plain script in `wwwroot/js/site.js`.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md`, section 6.1 item 3. Independent of stage 1b. Uses `JobLoop` and `DbLane.UseBackground()` from stage 1a when they are on the base branch (Tasks 1 and 3 there); if they are not, the worker is written without them and a note goes in the PR.

## Global Constraints

- Everything in the stage 1a plan's Global Constraints applies (`docs/superpowers/plans/2026-12-03-revamp-stage-1a-guard-rails.md`).
- PRs are stacked in task order from `origin/main`.
- The migration takes the next free number at build time (`0047` if nothing else landed; check `Data/Migrations/` on `origin/main` first).
- Results, stop reasons and the cap are the same as today: `ClaimStop { None, Paused, Postponed, CapReached, NotEligible, Busy }`, `HomeClaimMaxCodes`, and the per-code outcomes of `RedeemOutcome`. The per-code 4-minute limit inside `RedeemNowAsync` stays.
- The redeem job and its 15-second tick are not touched. Sources are never paused automatically by this work.
- New settings, in the fold `Admin.Settings.LimitsTitle`:

  | Setting | Default | Range | Meaning |
  |---|---|---|---|
  | `ClaimRunWorkers` | 2 | 1–8 | claim runs processed side by side |
  | `ClaimPollSeconds` | 2 | 1–30 | seconds between status polls |
  | `ClaimRunKeepDays` | 7 | 1–90 | days a finished run is kept |

## Review Focus

1. The same user presses Claim all in two tabs at once: one run exists, both tabs show it. (Task 1, Task 2)
2. The site restarts in the middle of a run: after start the run reads "interrupted", the codes already redeemed stay redeemed, and the user can start a new run. (Task 1)
3. Another signed-in user asks for someone else's run id: 404, nothing about the run leaks. (Task 2)
4. Redeeming is paused by the owner while a run is half-way: the run stops with "paused" after the current code; nothing is un-paused. (Task 1)
5. Scripts are off: the card shows "in progress", reloads by itself a limited number of times and ends on the result. (Task 2)

---

### Task 1: Claim runs — table, store and worker

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0047_claim_runs.sql`, `Kingshot-Utils/GiftCodes/Runs/ClaimRunStore.cs`, `Kingshot-Utils/GiftCodes/Runs/ClaimRunWorker.cs`
- Modify: `Kingshot-Utils/Program.cs` (registration next to `HomeClaimService`, `Program.cs:287-288`), the settings pattern files for `ClaimRunWorkers` and `ClaimRunKeepDays`
- Test: `Kingshot-Utils.Tests/GiftCodes/ClaimRunStoreTests.cs`, `Kingshot-Utils.Tests/GiftCodes/ClaimRunWorkerTests.cs`

**Interfaces:**
- Produces:
  - Tables:
    ```sql
    CREATE TABLE claim_runs (
      id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
      user_id BIGINT NOT NULL,
      active_user_id BIGINT NULL,           -- = user_id while queued or running, NULL once finished
      governor_id VARCHAR(20) NOT NULL,
      status ENUM('queued','running','done','interrupted') NOT NULL DEFAULT 'queued',
      stop_reason VARCHAR(20) NOT NULL DEFAULT 'None',
      capped BOOLEAN NOT NULL DEFAULT FALSE, -- more codes were due than the cap allowed
      started_utc DATETIME(6) NOT NULL,
      finished_utc DATETIME(6) NULL,
      UNIQUE KEY ux_claim_runs_active (active_user_id),
      KEY ix_claim_runs_user (user_id, id),
      KEY ix_claim_runs_finished (finished_utc),
      CONSTRAINT fk_claim_runs_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    CREATE TABLE claim_run_codes (
      run_id BIGINT NOT NULL,
      position INT NOT NULL,
      code_id BIGINT NOT NULL,
      code VARCHAR(64) NOT NULL,
      result VARCHAR(20) NULL,              -- NULL = waiting; else a RedeemOutcome name, or 'Skipped'
      updated_utc DATETIME(6) NULL,
      PRIMARY KEY (run_id, position),
      CONSTRAINT fk_claim_run_codes_run FOREIGN KEY (run_id) REFERENCES claim_runs (id) ON DELETE CASCADE
    );
    ```
    (Match the column type of `code` and the name of the users key to the existing `gift_codes` and `users` tables.)
  - `public sealed record ClaimRunCode(int Position, long CodeId, string Code, string? Result);`
  - `public sealed record ClaimRun(long Id, long UserId, string GovernorId, string Status, ClaimStop Stop, bool Capped, DateTimeOffset StartedUtc, DateTimeOffset? FinishedUtc, IReadOnlyList<ClaimRunCode> Codes) { public bool Active => Status is "queued" or "running"; public ClaimAllResult Totals { get; } }` — `Totals` counts `Success` as redeemed, `AlreadyRedeemed` as already, every other non-null result except `Skipped` as attention, and reports `CapReached` when `Stop == None && Capped`.
  - `public sealed class ClaimRunStore(IMySqlDb db, TimeProvider time)` (singleton):
    - `Task<long?> TryStartAsync(long userId, string governorId, IReadOnlyList<(long Id, string Code)> codes, bool capped, CancellationToken ct)` — one transaction; returns null when the unique key refuses (a run is already active for the user).
    - `Task<ClaimRun?> GetAsync(long runId, CancellationToken ct)`; `Task<ClaimRun?> LatestAsync(long userId, CancellationToken ct)`.
    - `Task MarkRunningAsync(long runId, CancellationToken ct)`; `Task SetResultAsync(long runId, int position, string result, CancellationToken ct)`; `Task FinishAsync(long runId, ClaimStop stop, CancellationToken ct)` (sets `done`, `finished_utc`, clears `active_user_id`, marks still-waiting codes `Skipped`).
    - `Task<int> InterruptActiveAsync(CancellationToken ct)` (every active run → `interrupted`, `active_user_id = NULL`, `finished_utc = now`); `Task<int> PruneAsync(int keepDays, CancellationToken ct)` (deletes at most 500 finished runs older than the limit per call).
  - `public sealed class ClaimRunWorker : BackgroundService` (singleton, also resolvable by its type): `bool Enqueue(long runId)` (unbounded channel of ids; the table is the bound, one active run per user). On start it calls `InterruptActiveAsync`, then processes ids with at most `ClaimRunWorkers` runs side by side (setting read per run). Per run: `MarkRunningAsync`; for each code in order call `GiftRedeemService.RedeemNowAsync(governorId, codeId, stoppingToken)` from a fresh DI scope and map exactly as `HomeClaimService.cs:118-137` does (`Paused` → stop Paused; `Postponed` → stop Postponed; `NotRegistered` → stop NotEligible; `CodeNotActive` → result `Skipped`, continue; otherwise write the outcome name); then `FinishAsync`. An exception in one code writes result `Failed` and continues; an exception outside the loop finishes the run with what it has. Once an hour it calls `PruneAsync(ClaimRunKeepDays)`.

- [ ] **Step 1: Failing store tests:** `A_second_active_run_for_one_user_is_refused`; `Two_users_run_side_by_side`; `Finishing_frees_the_user_for_a_new_run`; `Totals_count_like_todays_result` (codes with `Success`, `AlreadyRedeemed`, `Rejected`, `Skipped`, waiting → `ClaimAllResult(1, 1, 1, None)`); `Capped_run_reports_cap_reached_only_when_nothing_else_stopped_it`; `Interrupt_marks_every_active_run_and_frees_its_user`; `Prune_removes_only_finished_runs_older_than_the_limit`; `Deleting_the_user_removes_their_runs`.
- [ ] **Step 2: Failing worker tests** (fake redeemer already used by the gift tests): `A_run_redeems_its_codes_in_order_and_finishes`; `Paused_stops_the_run_after_the_current_code` (later codes `Skipped`, stop `Paused`); `Postponed_stops_the_run`; `A_code_that_is_no_longer_active_is_skipped_and_the_run_goes_on`; `A_throwing_code_is_marked_failed_and_the_run_goes_on`; `Runs_left_active_by_a_restart_are_interrupted_on_start`; `The_first_code_starts_without_waiting_for_any_tick` (enqueue → the fake redeemer is called before the clock is advanced); settings tests for the two settings.
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~ClaimRun"`. Expected: does not compile.
- [ ] **Step 4: Implement** the migration, the store and the worker; register both.
- [ ] **Step 5: Run** the filter plus `FullyQualifiedName~Migration`. Expected: pass.
- [ ] **Step 6: Commit** `Gift codes: claim runs that work in the background`.

### Task 2: Claim all from Home uses a run

**Files:**
- Create: `Kingshot-Utils/Controllers/ClaimRunsController.cs`
- Modify: `Kingshot-Utils/Features/Home/HomeClaimService.cs`, `Kingshot-Utils/Controllers/HomeController.cs:26-38`, `Kingshot-Utils/Views/Home/_GiftCard.cshtml`, `Kingshot-Utils/Views/Home/Index.cshtml:134`, the Home view model that builds `GiftCardVm`, `wwwroot/js/site.js` (the "kc batch 2: home" block, `site.js:747-793`), both resx files, the settings pattern files for `ClaimPollSeconds`
- Delete: `Kingshot-Utils/Features/Home/HomeClaimText.cs`, the `HomeClaimRuns` class and its registration
- Test: `Kingshot-Utils.Tests/Home/HomeClaimRunTests.cs`

**Interfaces:**
- Consumes: `ClaimRunStore`, `ClaimRunWorker.Enqueue` (Task 1).
- Produces:
  - `HomeClaimService.StartAsync(long? userId, CancellationToken ct)` returning `public sealed record ClaimStart(long? RunId, ClaimStop Refused)`: the checks of today's `ClaimLockedAsync` (`HomeClaimService.cs:103-109`: eligibility, `access.CanAsync`, cap, `ActiveUnredeemedAsync(gid, cap + 1)`), then `TryStartAsync` with `due.Take(cap)` and `capped: due.Count > cap`, then `Enqueue`. Not eligible → `(null, NotEligible)`; a run already active → `(thatRunId, Busy)`; nothing due → `(null, None)`. `ClaimAllAsync` is removed.
  - `POST /home/claim` → `StartAsync`, then `Redirect("/#gift-card")`. No `TempData`.
  - `GET /claims/run/{id:long}` (signed-in, `[ResponseCache(NoStore = true)]`, rate limit policy `refresh-status` if stage 1b Task 3 is on the base branch, otherwise `LiveApiRateLimiting.SuggestionsPolicyName`): the run only when `run.UserId == visitor.UserId`, else 404. Body: `{"status":"queued|running|done|interrupted","stop":"None|…","redeemed":n,"already":n,"attention":n,"codes":[{"code":"…","result":null|"…"}]}`.
  - The Home card's model gains `ClaimRun? Run` (from `LatestAsync`, only when the run is active or finished within the last 10 minutes). The card's root element carries `data-claim-run="@run.Id"`, `data-claim-status`, `data-poll-seconds`; while active the button is replaced by a progress line "Claiming… {done} of {total}" (`Home.Claim.Progress` / «جارٍ الاستلام… {0} من {1}») with `role="status"`, and the page emits `<meta name="retry-after" content="@ClaimPollSeconds">`. When finished it renders today's result block (`_GiftCard.cshtml:51-77`) from `run.Totals`, plus `Home.Claim.Interrupted` ("The claim was interrupted. Start it again to finish." / «انقطع الاستلام. ابدأه من جديد لإكماله.») for an interrupted run.

- [ ] **Step 1: Failing tests:** `Claim_all_answers_at_once_and_starts_a_run` (fake redeemer held: the POST returns 302 within 2 s, a run exists with status queued or running); `The_card_shows_progress_while_the_run_is_active`; `The_card_shows_todays_result_when_the_run_is_done` (same texts as before for redeemed / already / attention / each stop reason — reuse the assertions of the existing Home claim tests); `A_second_press_while_running_starts_nothing` (one run, card shows progress); `Cap_reached_is_reported`; `Status_is_only_for_the_runs_owner` (other user → 404, signed out → sign-in redirect or 401 as the scheme does today); `Status_reports_per_code_results`; `An_interrupted_run_can_be_started_again`; `Not_eligible_cases_start_no_run` (theory over `ClaimCase` values other than `Ready`); settings tests for `ClaimPollSeconds`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~HomeClaimRunTests"`. Expected: fail.
- [ ] **Step 3: Implement** service, controller actions, card and view model; remove `HomeClaimText` and `HomeClaimRuns`; update or replace the existing Home claim tests that asserted the `TempData` flow.
- [ ] **Step 4: Script.** In the home block of `site.js`: when `[data-claim-run][data-claim-status="queued"|"running"]` exists and `fetch` is available, cancel the `retry-after` reload for this page, poll `/claims/run/{id}` every `data-poll-seconds`, update the progress line from `codes`, and when the status is `done` or `interrupted` fetch `/` and replace the card element (`#gift-card`) with the fresh one, then move focus to its `role="status"` result. Three network errors in a row → stop polling and leave the `retry-after` behaviour to a manual reload button (`Problem.Reload`, existing). The existing double-submit guard stays.
- [ ] **Step 5: Run** the filter plus `FullyQualifiedName~Home`. Expected: pass.
- [ ] **Step 6: Browser check** on a local run against `kingshot_test` at 360 px and 1280 px, English and Arabic: progress appears at once, counts move, the result replaces it without a reload; with scripts off the page reloads to the result.
- [ ] **Step 7: Commit** `Home: Claim all runs in the background and reports as it goes`.

### Task 3: "Redeem now" on the gift page uses a run

**Files:**
- Modify: `Kingshot-Utils/Controllers/GiftCodesController.cs:269-298`, the view behind `/gift-codes/me` and its view model, `wwwroot/js/site.js` (same poller, second selector), both resx files
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemNowRunTests.cs`

**Interfaces:**
- Consumes: `ClaimRunStore.TryStartAsync`, `ClaimRunWorker.Enqueue`, `GET /claims/run/{id}` and the poller (Tasks 1–2).

- [ ] **Step 1: Failing tests:** `Redeem_now_answers_at_once_and_starts_a_one_code_run`; `The_page_shows_the_outcome_when_the_run_is_done` (theory: each `RedeemOutcome` and each of `not-registered`, `code-not-active`, `paused`, `postponed` renders the same notice text as today's `done=` values in `GiftCodesController.cs:280-290`); `The_owner_acting_for_another_governor_gets_a_run_for_that_governor` (run `user_id` is the owner, `governor_id` the other player, redirect keeps `?id=`); `Pressing_while_a_run_is_active_starts_nothing_and_says_busy`; `Checks_before_the_run_are_unchanged` (signed out → sign-in; `ActOnAsync` null → redirect to `/gift-codes/me`).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RedeemNowRunTests"`. Expected: fail.
- [ ] **Step 3: Implement.** `RedeemNow` keeps its checks, reads the code (not active → today's `done=code-not-active` redirect, no run), calls `TryStartAsync(userId, gid, [(codeId, code)], capped: false)` and `Enqueue`, then redirects to the same URL as today with `run=<id>` instead of `done=`. The page reads `run`, loads it through the same owner check, and renders either a progress notice (`data-claim-run`, `retry-after` meta) or the notice for the finished result, mapped with the same table as today. The worker maps a one-code run's early stops to the notices: `Paused` → `paused`, `Postponed` → `postponed`, `NotEligible` → `not-registered`.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~GiftCode`. Expected: pass.
- [ ] **Step 5: Commit** `Gift codes: Redeem now runs in the background`.

---

## Order

Task 1 → 2 → 3, one builder at a time (each consumes the one before). This stack can be built alongside stage 1b: the two share only appended settings, resource keys and separate blocks of `site.js`.
