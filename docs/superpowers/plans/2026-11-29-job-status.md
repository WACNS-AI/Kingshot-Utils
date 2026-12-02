# Background job status on the admin overview Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An operator can see on Admin → Overview, for every main background job, whether it is running, idle,
paused, off or failed. They also see when it last succeeded, when it runs next, its backlog where that means
something, and its last actionable error. A stalled job stands out.

**Spec:** `docs/superpowers/specs/2026-11-28-system-improvements.md` section 3 ("Background jobs and admin
visibility"). The owner approved starting it on 2026-11-29 ("yes start it").

**Architecture:**
- Each job reports to a small `JobStatus` recorder that upserts one row per job into a new shared `job_status` table
  (migration 0046).
- Several app nodes may exist, and the overview may be served by a node that is not the job leader, so in-memory
  fields like `CrawlerJob.LastTickUtc` are not enough.
- The overview reads all the rows and shows a "Background jobs" panel.
- Writes are cheap: one upsert per run, not per item, and they never throw into the job. A recorder failure is
  logged and swallowed.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Dapper `IMySqlDb`, MySQL 8, xUnit + `SiteFactory`.

## Global Constraints

- Migration `Kingshot-Utils/Data/Migrations/0046_job_status.sql` creates `job_status`:
  - `job VARCHAR(40) PRIMARY KEY`
  - `state VARCHAR(16) NOT NULL`
  - `started_utc DATETIME(6) NULL`, `last_success_utc DATETIME(6) NULL`
  - `last_error VARCHAR(500) NULL`, `last_error_utc DATETIME(6) NULL`
  - `next_run_utc DATETIME(6) NULL`, `backlog BIGINT NULL`
  - `node VARCHAR(100) NULL`, `updated_utc DATETIME(6) NOT NULL`
- Data reset: add `job_status` to the **Logs** group in `DataGroups` (the `Every_table_is_classified` test enforces
  this).
- States shown: `Running`, `Idle`, `Paused`, `Off`, `Failed`, `Stalled`.
  - `Stalled` is derived, never stored. It means the state is Running or Idle but the row has not been updated for
    longer than `JobStallMinutes`.
  - `JobStallMinutes` is a new admin setting: default 30, range 5–1440, on the overview settings form, in EN and AR.
- "Next run" shows a time, "on demand" (search rebuild), or "unknown" when the job cannot say.
- Jobs covered, in this order:
  - `crawler` (CrawlerJob)
  - `roster-sync` (the history/roster snapshot job, `History/SnapshotJob.cs`; find what syncs alliance rosters)
  - `gift-redeem` (GiftCodeRedeemJobs; backlog = queued redemptions)
  - `gift-codes` (GiftCodeJob source fetch)
  - `search-rebuild` (SearchRebuildJob: on demand; Running, Stopped as Idle with a note, Failed)
- A paused job is `Paused`: for example auto-redeem paused by the owner or a captcha, or a source switched off.
- A disabled job is `Off`.
- Never auto-pause anything (project rule): this feature only reports.
- Last error text is capped at 500 characters and has secrets removed. Use the existing error-text helpers if any;
  never include connection strings or API keys. It is cleared on the next success.
- All UI strings go in `SharedResource.resx` and `SharedResource.ar.resx`. Keep the current admin overview look
  (batch 8 `kc-` components).
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter ... -- xUnit.MaxParallelThreads=2`;
  never the full suite locally (CI runs it). Timing-sensitive tests go in the `TimingSensitive` collection.

## Review Focus

1. A job crashes in the middle of a run: the row must not stay `Running` forever. It shows `Stalled` after
   `JobStallMinutes`, and the next start overwrites it. Task 1 test.
2. The overview is served by a node that never ran the job: it still shows the leader's status, because the data is
   in the DB. Task 1 test, using a recorder from one site and the overview from another on the same database.
3. The recorder's DB write fails (DB down): the job keeps working and the overview shows the existing "Unknown"
   treatment. Task 1 test.
4. A restart or retry of gift redemption never processes the same queued redemption twice at once. That relies on the
   existing processing claims from migration 0041. Find the existing test; if there is none, add
   `Two_workers_never_process_the_same_queued_redemption`. Task 3.
5. A long error message, or one containing a URL with a key in its query, is stored capped and redacted. Task 1 test.

---

### Task 1: `JobStatus` recorder, migration, overview read

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0046_job_status.sql`, `Kingshot-Utils/Jobs/JobStatus.cs`
- Modify: `Kingshot-Utils/Data/Reset/DataGroups` (wherever `DataGroups` lives: add `job_status` to Logs), `Program.cs` (singleton), `SiteSettings` (`JobStallMinutes`) and its admin form
- Test: `Kingshot-Utils.Tests/Jobs/JobStatusTests.cs`

**Interfaces:**
- Produces:
  - `public enum JobState { Running, Idle, Paused, Off, Failed }`
  - `public sealed record JobStatusRow(string Job, JobState State, DateTimeOffset? StartedUtc, DateTimeOffset? LastSuccessUtc, string? LastError, DateTimeOffset? LastErrorUtc, DateTimeOffset? NextRunUtc, long? Backlog, DateTimeOffset UpdatedUtc) { bool IsStalled(DateTimeOffset now, TimeSpan stall); }`
  - `JobStatus.StartedAsync(job, ct)`
  - `JobStatus.SucceededAsync(job, next, backlog, ct)`
  - `JobStatus.FailedAsync(job, Exception or string, next, ct)`
  - `JobStatus.SetStateAsync(job, JobState, next, backlog, ct)`, for Paused, Off and Idle
  - `JobStatus.AllAsync(ct) -> IReadOnlyList<JobStatusRow>`
  - All writes take `TimeProvider` time, catch and log their own exceptions, and never throw.
- [ ] **Steps:**
  - TDD the recorder: start, then success, then fail, then success (the error is cleared).
  - Stalled: no update for longer than `JobStallMinutes`.
  - Cross-site read (Review Focus 2).
  - A failing DB never throws (Review Focus 3).
  - Long and secret-bearing errors (Review Focus 5).
  - Then the migration, the reset group and the setting (validated 5–1440 with the form's usual error convention).
  - Commit `Job status: shared recorder and table`.

### Task 2: Jobs report their status

**Files:** `Crawler/CrawlerJob.cs`, `History/SnapshotJob.cs` (or the roster-sync job), `GiftCodes/Redeem/GiftCodeRedeemJobs.cs`, `GiftCodes/GiftCodeJob.cs`, `Search/SearchRebuildJob.cs`; tests next to each job's existing tests.

- [ ] **Steps:** for each job, in the Global Constraints order:
  - Call the recorder at the start, success and failure of each run.
  - Set Paused or Off from the job's own switches.
  - Give the next run time from its schedule or delay; give the backlog where it means something: crawl queue length,
    queued redemptions, and for the rebuild processed/total.
  - Add one test per job showing the row after a normal run and after a failing run. Use the job's existing test
    seams, and never sleep for a real schedule.
  - Commit per job or all together: `Jobs report status: crawler, roster sync, redemption, gift codes, search rebuild`.

### Task 3: Overview panel and redemption retry check

**Files:** `Features/Admin/AdminOverviewService.cs` (and its view model), `Views/AdminOverview/*`, resx EN/AR; tests in `Kingshot-Utils.Tests/Admin/` (overview tests) and gift redeem tests.

- [ ] **Steps:**
  - The overview gets a "Background jobs" panel. Each job gets one row: name, state badge (Stalled and Failed in the
    danger tone, Paused in warn, Off muted), last success (relative time plus an absolute `data-local` time), next run,
    backlog, the last error folded (`kc-fold`), and a link to that job's admin page.
  - A stalled or failed job also adds an attention item, reusing `AttentionRules` and keeping the existing crawler
    rule behaviour.
  - Tests: the panel lists all five jobs with the right states from seeded rows; Stalled and Failed raise attention
    items; it renders in Arabic.
  - Review Focus 4: find or add the redemption claim test.
  - Commit `Admin overview: background jobs panel`.

### Task 4: Owner pause and resume (added by the owner on 2026-11-29)

**Files:** the overview controller and view, `SiteSettings` (new pause flags only where a job has no switch), each affected job, resx EN/AR; tests next to the overview tests.

- [ ] **Steps:**
  - **The button.** Each job row gets an owner-only **Pause** / **Resume** button.
    - It is a POST with antiforgery, under the owner policy.
    - Every click writes an audit-log line naming the job and the action.
    - A small confirm step stops a stray click from pausing the crawler.
  - **Manual only.** Owner control only; nothing ever pauses itself (project rule).
  - **Jobs that already have an on/off switch** (crawler `CrawlerEnabled`, auto-redeem `GiftRedeemEnabled`, gift-code
    fetching): the button flips that same setting, with no second flag, so the settings pages and the panel always
    agree.
  - **Jobs without a switch** (roster sync, and any other covered job that lacks one): add a `SiteSettings` bool
    (e.g. `RosterSyncPaused`, default false). The job checks it before each run, and the job's own admin settings form
    shows it too.
  - **Search rebuild:** no pause. Show the existing Stop button while it is Running.
  - **The row afterwards:** shows "Paused (owner)" until the owner resumes. The recorder state follows: `Paused` while
    the switch is off.
  - **Tests:**
    - pause, then resume, for one job with a switch and for roster sync: the setting is saved, the job skips its run
      while paused, and an audit row is written;
    - a non-owner gets the owner-only response;
    - a request without antiforgery is rejected.
  - Commit `Admin overview: pause and resume jobs`.

## Progress

All four tasks are built and the final whole-branch review is done; the review fixes are in the last commit. The branch
`feature/job-status` is ready for the PR.

- [x] Plan (commit cf5ed73)
- [x] Task 1: `JobStatus` recorder, migration 0046, setting (commit 67afa34)
- [x] Task 2: jobs report their status: crawler, roster sync, gift-code redemption, gift-code fetch, search rebuild (commit 0a5c2f9)
- [x] Task 3: overview panel and the redemption retry check (commit d9f2705)
- [x] Task 4: owner pause and resume (commits f6ab30d and 618c437)
- [x] Final whole-branch review on the most capable model (`.superpowers/sdd/2026-11-29-job-status/final-review.md`);
  its fixes are in `.superpowers/sdd/2026-11-29-job-status/final-fix-report.md`. The owner said "merge when all green".

### Decisions

- The roster-sync job is `GiftCodeRosterSync` (in `GiftCodes/Redeem/GiftCodeRedeemJobs.cs`), not `History/SnapshotJob.cs`.
- Off vs Paused: a job whose switch is off reads "Off", unless the owner paused it from the panel, which reads "Paused (owner)".
- The auto-redeem Pause and Resume buttons drive the existing owner pause on the auto-redeem page.
- "Sync now" still works while the roster sync is paused; the pause stops scheduled runs only.

## After this plan (the owner's order, 2026-11-29)

1. Platform spec (`docs/superpowers/specs/2026-11-28-system-improvements.md`):
   - Section 4: the mobile alliance-to-event-signup check, in English and Arabic.
   - Section 5: per-route p95 latency and table-growth measurements, then the optimization they point to.
   - Section 2's source labels were dropped on 2026-11-29. Stored copies already keep their original time, and
     "May be outdated" shows when a refresh is impossible.
   - Section 2's refresh measurements are still to do.
2. Advisor roadmap (`docs/advisor-roadmap.md`), phase 1 "Today" panel. One open decision: the Advisor stores one
   account per user today, and the roadmap wants several.
3. Kingdom Command admin redesign, batches 9–12 (inner admin pages). Batch 9 must keep the auto-redeem Waiting and
   Paused counts separate.
4. Optional, needs the owner's yes: a smoke-test key for post-deploy sign-in and Advisor checks. A hashed key in
   Admin signs in a no-rights smoke user only; it is off by default.
