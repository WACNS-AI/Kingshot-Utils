# Data reset and stoppable parallel search rebuild Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The owner can clear chosen data groups (or All, keeping members, subscriptions and setup), or factory-reset,
from Admin; the search rebuild can be stopped and runs on several workers.

**Architecture:**
- `DataReset` owns the group to table map. It runs TRUNCATEs in the background on one connection and reseeds, and
  reports progress through a `data_reset_state` row.
- `FactoryReset` drops tables and stops the app so migrations rebuild everything on restart.
- `SearchRebuildJob` changes from one loop to one reader plus N workers over a bounded `Channel`, with a shared
  `stop_requested` flag.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Dapper `IMySqlDb`, MySQL 8, xUnit + `SiteFactory`,
`System.Threading.Channels`.

**Spec:** `docs/superpowers/specs/2026-11-29-data-reset-design.md`

## Global Constraints

- Group to table map exactly as in the spec table. The kept set is never truncated by any group or by "All".
- Confirmation words are case-sensitive: `DELETE` for groups and All, `FACTORY RESET` for option B. A wrong word means
  400 and nothing is touched.
- Owner only (`AdminAuth.OwnerPolicy`), antiforgery on every POST.
- A wipe and a search rebuild never run at the same time; each refuses to start while the other runs.
- The new migration is `Kingshot-Utils/Data/Migrations/0045_data_reset.sql`:
  - `data_reset_state` (id 1, with a seed row);
  - `search_rebuild_state.stop_requested` (TINYINT(1) NOT NULL DEFAULT 0).
- `data_reset_state` is in the kept set.
- New setting `SearchRebuildWorkers`: default 4, range 1–16, on the crawler settings form, EN and AR strings.
- New UI strings go in both `SharedResource.resx` and `SharedResource.ar.resx`.
- Existing look: admin pages use the current admin shell and `kc-` components (batch 8). Fold the factory reset in a
  `<details class="kc-panel kc-fold">`.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter ... -- xUnit.MaxParallelThreads=2`; never the full suite locally (CI runs it).
- `AdminDataController` already has `DeleteAllWord = "DELETE"` for deleting stored data. Reuse the constant, and keep
  that existing action working.

## Review Focus

1. A future migration adds a table that is in no group and not in the kept set. A test must fail, so nobody forgets
   to classify it. Task 1: `Every_table_is_classified`.
2. "All" while the crawler or auto-redeem is mid-write: the TRUNCATE waits for its metadata lock, then empties the
   table. Nothing must deadlock or leave seed rows missing. Task 1: the reseed and the TRUNCATE happen in the same
   per-table step, and the test checks the seeds after.
3. A stop requested in the middle of a batch: workers finish their in-flight copy, then end as `Stopped`. They must
   not end as `Failed`, and the lease must not be left `Running`. Task 4 test.
4. Workers > copies (4 workers, 2 copies) and an empty store: no hang, and the result is `Done` with the right counts.
   Task 4 test.
5. The owner double-clicks Start on the wipe: only one runs (the lease row), and the second gets a "running already"
   notice. Task 1 test.

---

### Task 1: `DataReset` service and migration

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0045_data_reset.sql`, `Kingshot-Utils/Data/Reset/DataReset.cs`
- Modify: `Kingshot-Utils/Program.cs` (register it as a singleton and a hosted service, the same pattern as `SearchRebuildJob`)
- Test: `Kingshot-Utils.Tests/Data/DataResetTests.cs`

**Interfaces:**
- Produces:
  - `public enum DataGroup { GameData, Logs, GiftCodes, Events }`
  - `public static class DataGroups { IReadOnlyDictionary<DataGroup, string[]> Tables; IReadOnlyList<string> Kept; }`
  - `public sealed record DataResetStatus(string State /*Idle|Running|Done|Failed*/, string[] Groups, int TablesDone, int TablesTotal, string? CurrentTable, DateTimeOffset? StartedUtc, DateTimeOffset? FinishedUtc, string? Error)`
  - `DataReset.StatusAsync(ct)`
  - `DataReset.TryStartAsync(IReadOnlyCollection<DataGroup> groups, string actor, CancellationToken ct) -> Task<bool>`
  - `DataReset.Completion` (a Task, for tests)
  - `DataReset.SizesAsync(ct) -> IReadOnlyDictionary<DataGroup,(long Rows,long Bytes)>`, from `information_schema.TABLES`
    (TABLE_ROWS and DATA_LENGTH+INDEX_LENGTH estimates)
  - `DataReset.IsRunningAsync(ct)`
- Consumes: `SearchRebuildJob.StatusAsync` (refuse while Running); `IAuditLog`, or whatever the existing audit writer
  is (find it with grep `audit_log`).

- [ ] **Step 1: Write failing tests.**
  - `Every_table_is_classified`: the tables in `information_schema.TABLES` for the test database, minus
    `schema_migrations`, must equal the union of all groups plus `Kept`. There must be no duplicates between groups
    and the kept set.
  - `All_clears_every_group_and_keeps_members_and_setup`: seed one row in `stored_resources`, `request_log`,
    `gift_codes`, `events`, and in kept `users`, `user_plans`, `gift_code_players`, `watchlist`, `player_removals`.
    After `TryStartAsync(all four)` and `Completion`: the group tables are empty, the kept rows are still there, the
    `search_rebuild_state` id 1 row exists with state `Idle`, the `gift_redeem_state` seed row exists, and
    `audit_log` has exactly one row naming the groups.
  - `One_group_leaves_the_others_alone` (Theory over each group): only that group's tables are emptied.
  - `Refuses_while_a_search_rebuild_runs`: set `search_rebuild_state` to Running with a future lease, and the call
    returns false.
  - `Second_start_while_running_is_refused`: hold the first run on a gate (inject a test hook or a slow table), and
    the second `TryStartAsync` returns false.
- [ ] **Step 2: Run** the tests with the `DataResetTests` filter. Expected: they fail (no type).
- [ ] **Step 3: Implement.**
  - The migration includes the `stop_requested` column for Task 4.
  - Group tables come from the spec.
  - Run: lease row, then for each table on one opened connection run `SET FOREIGN_KEY_CHECKS=0`, `TRUNCATE TABLE`
    and any seed `INSERT`. Copy the seed SQL verbatim from migrations 0023 and 0042, which are the only seeded
    tables in groups.
  - Update the progress row after each table, then restore `FOREIGN_KEY_CHECKS=1`, then write the audit line.
  - Catch errors into `Failed` with the message.
- [ ] **Step 4: Run** the `DataResetTests` filter. Expected: all pass.
- [ ] **Step 5: Commit** `Data reset: clear chosen groups, keep members, subscriptions and setup`.

### Task 2: Factory reset

**Files:**
- Create: `Kingshot-Utils/Data/Reset/FactoryReset.cs`
- Test: `Kingshot-Utils.Tests/Data/FactoryResetTests.cs`

**Interfaces:**
- Produces: `FactoryReset.RunAsync(string actor, CancellationToken ct)`. It drops every table in the schema except
  `player_removals`, `player_removal_requests` and `schema_migrations`, also drops views, and deletes every
  `schema_migrations` row except version 21. Then it calls `IHostApplicationLifetime.StopApplication()`.
- `MigrationRunner` already applies each missing version in order and skips recorded ones.

- [ ] **Step 1: Failing test** `Factory_reset_then_migrations_give_a_fresh_database_and_keep_removals`:
  - Seed users and a removal row, then run it with a fake lifetime.
  - Assert StopApplication was called.
  - Run `MigrationRunner` against the same database.
  - Assert: `users` is empty, the `plans`, `roles` and `event_types` seeds are back, the removal row is still there,
    and all migrations are recorded.
  - Use a fresh throwaway database from `TestDatabases`, never a shared one.
- [ ] **Step 2: Run** it and expect a fail.
- [ ] **Step 3: Implement** with `SET FOREIGN_KEY_CHECKS=0` on one connection, dropping views before tables.
- [ ] **Step 4: Run** it and expect a pass.
- [ ] **Step 5: Commit** `Factory reset: drop everything but player removals, rebuild on restart`.

### Task 3: Admin page

**Files:**
- Create: `Kingshot-Utils/Controllers/AdminResetController.cs` (route `admin/data/reset`), `Kingshot-Utils/Views/AdminReset/Index.cshtml`
- Modify: the admin navigation (find where `/admin/data` is linked in the admin shell and add "Start from zero" beside it), `SharedResource.resx`, `SharedResource.ar.resx`
- Test: `Kingshot-Utils.Tests/Admin/AdminResetPageTests.cs`

**Interfaces:**
- `GET /admin/data/reset` renders the page. It shows, per group, a tick box, its tables and its size, plus an "All"
  box (a small JS `data-` hook ticks the four; the server also accepts `all=on`). It lists what is kept, shows the
  live status while running (poll `GET /admin/data/reset/status` as JSON every 2 s, like the crawler rebuild status),
  and has the folded Danger section for the factory reset.
- `POST /admin/data/reset` takes `groups`, `all` and `confirm`.
- `POST /admin/data/reset/factory` takes `confirm`.
- Consumes: Task 1 `DataReset`, Task 2 `FactoryReset`.

- [ ] **Step 1: Failing tests.**
  - Anonymous and non-owner users get the usual owner-only answer.
  - The page lists all four groups and the kept list.
  - A wrong word gives 400 and the rows are untouched.
  - `DELETE` with groups starts the wipe, which then empties the tables.
  - `all=on` equals all four groups.
  - No groups gives 400.
  - The factory POST with a wrong word gives 400. With `FACTORY RESET` it calls `FactoryReset`; replace it in DI with
    a recording fake so the test database survives.
  - The page renders in Arabic.
- [ ] **Step 2: Run** them and expect a fail. **Step 3: Implement.** **Step 4: Run** them and expect a pass.
- [ ] **Step 5: Commit** `Admin: start from zero page`.

### Task 4: Stoppable, parallel search rebuild

**Files:**
- Modify: `Kingshot-Utils/Search/SearchRebuildJob.cs`, `Kingshot-Utils/Search/SearchIndex.cs` (an overload
  `RebuildAsync(store, batchSize, workers, progress, stop, ct)`), `Kingshot-Utils/Settings/SiteSettings.cs`
  (`SearchRebuildWorkers`), the crawler settings form and its controller save, `AdminCrawlerController` (`POST
  rebuild-search/stop`, plus `rate`/`etaUtc` in `rebuild-status`), the crawler view (Stop button shown while
  running; rate and ETA), resx EN and AR
- Test: `Kingshot-Utils.Tests/Features/SearchRebuildJobTests.cs` (extend)

**Interfaces:**
- `SearchRebuildState` gains `Stopped`.
- `SearchRebuildJob.RequestStopAsync(ct) -> Task<bool>` sets `stop_requested = 1` where it is Running.
  `TryStartAsync` clears it.
- Workers check the flag through a shared check every batch, or every second at most.
- Reader: `store.PageAsync` writes into `Channel.CreateBounded<StoredCopy>(batchSize * 2)`.
- `workers` consumers call `index.IndexAsync`; processed counts use `Interlocked`; progress is written every batch.
- The ETA comes from `processed`, `total` and the elapsed time since `StartedUtc`: null until processed > 0.
- Rate is per minute.
- `DataReset.IsRunningAsync`: `TryStartAsync` refuses while a wipe runs.
- Check `IndexAsync` for shared mutable state before running it concurrently, and report what you found.

- [ ] **Step 1: Failing tests.**
  - `Parallel_rebuild_indexes_the_same_as_one_worker`: seed about 50 copies; workers 1 and workers 4 give the same
    `CountsAsync()`.
  - `Stop_ends_a_running_rebuild_as_stopped`: a store that is slow per page (a test double), request stop after the
    first progress, then state `Stopped`, processed < total, and the lease is released so a new Start is accepted.
  - `More_workers_than_copies_and_an_empty_store_finish`: both end `Done` within 10 s.
  - `Refuses_while_a_data_reset_runs`.
  - `Workers_setting_is_saved_and_validated`: 0 and 17 give 400; 8 is saved.
  - `Status_reports_rate_and_eta_while_running`.
- [ ] **Step 2: Run** them and expect a fail. **Step 3: Implement.** **Step 4: Run** them and expect a pass; also run
  the `Search` filter.
- [ ] **Step 5: Commit** `Search rebuild: Stop button, parallel workers, rate and ETA`.
