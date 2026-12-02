# Site revamp: fast, steady, one standard (design)

Date: 2026-12-03. Audited against `main` at `2c36be5`.

## 1. Intent and why

The owner wants the whole site brought to one standard: every page on the Kingdom Command look, every page answering
in time, nothing able to hang or take the site down, and the code organised so a new feature is added in one place.
The owner's words: "enhance everything and redesign everything … while keeping the theming", "optimized and follow
latest standards and scalable whenever adding a new feature", "make sure the website respond in time and nothing
crashes it or timeout", "feel free to change how things work but make sure to test properly".

The site runs on one small free server (2 cores, 12 GB) shared by the app, about 18 background jobs and MySQL. It has
gone down before when one page loaded too much.

## 2. What the owner decided

- **Rebuild in place, stage by stage** (chosen 2026-12-03), not a rewrite from an empty project.
- The theme stays: dark and gold Kingdom Command, `DESIGN.md` and the `--ks-*` tokens.
- How things work may change where it serves speed and steadiness.
- Standing rules that still apply: one PR per feature and Claude never merges (a merge deploys); every limit and rule
  is set in admin, never hardcoded; sources are never paused automatically; every list is paged in SQL and secondary
  sections fold (rebrand spec 6.7).

Everything else in this document is Claude's call, open to correction.

## 3. Goals, non-goals, anti-goals

**Goals**

1. No visitor request waits on an outside service longer than a short, admin-set budget. Today a page can wait
   2–6 minutes on the game-data API; Cloudflare gives up at 100 seconds.
2. Every request has a deadline. Every database query has a time limit that fits its caller.
3. No single page, job or admin action can exhaust memory, the database connection pool or the thread pool.
4. A background job failing never stops the site. A hung app is restarted by the server on its own.
5. When the database is down or slow, visitors get the branded error page quickly, not a raw 500 or a hang.
6. Every page is built from one shared set of Kingdom Command components. Bootstrap is gone.
7. Each page ships under a set weight (section 6.3) and scripts load only where used.
8. A feature lives in one folder and registers itself in one line. `Program.cs` reads as a table of contents.
9. The revamp is guarded by tests that would catch a broken page, a slow page and a broken journey in both languages.

**Non-goals**

- New features, and the Advisor roadmap. Advisor is restyled and made safe, not extended.
- Changing the stack: it stays ASP.NET Core MVC, server-rendered Razor, Dapper, MySQL, one server.
- Changing URLs, the theme, the navigation (five tabs) or the admin categories.
- A second server, Redis or a queue product. The design must not block adding them later.

**Anti-goals**

- A function that exists today and is missing afterwards.
- A big-bang switch-over. Every PR must be safe to deploy alone.
- A new hardcoded limit. Every number in section 6 is an admin setting with the stated default.
- A redesign that works in English at desktop width only. Arabic, RTL and 390px are part of "done".

## 4. Constraints

- A merge to `main` deploys to the live site. CI runs the full suite on MySQL 8.0 and the deploy waits for `/healthz`.
- Migrations only move forward and run at start-up. Take the next free number at merge time.
- Tests run locally with `--artifacts-path .testbuild` and `xUnit.MaxParallelThreads=2`, against `kingshot_test`
  through the tunnel on port 3307. Never the live schema, never local MySQL.
- Worktrees live in `.claude/worktrees/`. Sub-agents: at most three at once, started gradually.
- Arabic and English resource files stay in parity. No game data or provider names are added to visitor pages.
- Codex review comments are read, fixed and resolved before a PR is called ready.

## 5. Approaches considered

- **A. Rebuild in place, in stages (chosen).** Each stage is a small stack of PRs on the live code. Keeps the
  ~1,900 tests, the data layer and the stored-first game data. Value arrives early: the crash risks go first.
- **B. Rewrite from an empty project.** Cleanest result on paper. Discards the tests and months of settled behaviour,
  nothing reaches the live site until one risky switch, and the server has no room to run two copies. Rejected.
- **C. Fix the risks only, leave the look and layout.** Fastest. Leaves 32 admin pages and Advisor on the old markup,
  Bootstrap on every page and the mixed code layout, which is what the owner asked to end. Rejected.

## 6. The design

Five stages. Stages 1 and 2 touch different files and run side by side. Stage 3 follows 2. Stage 4 follows 3 and
fans out. Stage 5 comes last because it moves files every other stage edits.

### 6.1 Stage 1: nothing hangs, nothing takes the site down (server)

One PR per numbered item unless noted.

1. **Request deadlines.** ASP.NET request timeouts on every route, with named policies: public page 10 s, admin page
   30 s, long admin action 120 s, `/healthz` 5 s. A request past its deadline gets the branded "taking too long" page
   (503 with Retry-After), or a small JSON body for fetch calls. Kestrel limits set explicitly (request body size,
   header timeout, keep-alive). All values are admin settings. The long policy covers backup download, data reset,
   imports and test-connection. Work that moved off the request (items 2, 3, 9) does not use the request's
   cancellation, so a deadline never cuts it short.
2. **Outside calls never hold a page.** A visitor request may wait at most `LiveWaitSeconds` (default 6) in total for
   game data, across every resource the page needs. This bounds outside calls only; database reads are bounded by
   items 1 and 4.
   - **Who fetches.** A live fetch is never run by the request itself. The request hands the resource to the refresh
     queue and waits for that fetch to finish, up to the budget. The fetch carries on after the visitor stops
     waiting and its result is saved, so the wait is never wasted and two visitors share one fetch.
   - **A visitor lane.** The queue gains a visitor lane ahead of the background lane, with its own small number of
     workers (default 2, admin-set) so the resources of one page are fetched side by side. It is charged to the
     visitor allowance, not the daily background budget. Today's single background consumer stays as it is.
   - **The budget inside one fetch.** The site-source wait and the API attempts read one deadline from an ambient
     value, the same way `ApiCallSource` is carried today; `IMightPulseClient` signatures do not change. The 75 s
     and `wait=60` limits remain as the ceiling for background work only.
   - **When the budget runs out.** Stored data exists: show it with its real age. A stored "not found" answer counts
     as an answer and shows the not-found page. Nothing stored: show the page shell with a "fetching" state.
   - **Filling the fetching state.** New, small: `GET /refresh/status` for a resource returns pending, ready, not
     found, or unavailable. A new script module polls it (interval and cap admin-set) and, on ready, swaps `main`
     the way refresh-in-place already does. Not found and unavailable are final: the page says so and offers
     "try again". Without scripts the existing `retry-after` reload (capped at 12, then a button) does the same job.
   - **No fetching state when a fetch cannot happen** (cached-only mode, allowance used up, visitor judged a bot,
     queue full): the page says the data is not available right now, at once.
   - The Refresh button and Advisor's prefill and "refresh my profile" use the same queue-and-poll. An Advisor page
     load never calls out.
3. **Claim-all and redeem off the request.** `POST` writes a claim run (new table, one migration: owner, codes,
   per-code result, stop reason, started, finished) and returns at once. A dedicated in-process worker starts the
   run immediately, using the same `RedeemNowAsync` path as today, so the first result is as quick as now; it does
   not wait for the 15-second redeem job tick. The Home card and the gift page poll a status endpoint that only the
   run's owner may read, and show per-code results and the same stop reasons as today (paused, postponed, cap
   reached, busy) with the same `HomeClaimMaxCodes` cap. One run per user at a time is enforced by the table, so it
   survives a restart; a run left unfinished by a restart is marked interrupted and can be started again. The
   single-code "redeem now" on the gift page uses the same run with one code.
4. **Database limits by caller.** Two pools built from the one configured connection string: web (pool 40) and
   background (pool 30, command timeout 120 s). The read-only string, where set, follows the web limits. Together
   they stay under MySQL's connection limit, which the PR checks and states. `IMySqlDb` stays one injected service;
   it picks the pool per call from an ambient "kind of work" value that the job-loop base (item 5) sets to
   background and that defaults to web, so the 69 classes that inject it do not change. Crawler parallelism is
   capped at what the background pool can serve. The web command timeout ships at 30 s and is lowered to 10 s by
   setting once the stage 2 latency numbers show no page query needs longer. Long admin reports keep an explicit
   `MAX_EXECUTION_TIME`. Tests that build `MySqlDb` directly are updated in the same PR.
5. **Jobs cannot stop the site.** `BackgroundServiceExceptionBehavior.Ignore`, plus one shared job-loop base that
   catches everything except shutdown, logs, records job status and backs off. `SnapshotJob` and `HomeRefreshJob`
   move onto it; the other jobs move as they are touched and keep their own handling and `JobStatus` reporting.
6. **Backup streams.** `/admin/backup` writes to a temp file on disk and streams it to the browser, with a
   one-at-a-time lock. No whole-database buffer in memory.
7. **Outage behaviour.** The exception handler moves ahead of the IP block middleware. The layout's feature-access
   and settings reads fail safe to defaults. Settings and feature-access failures are cached for a few seconds so an
   outage is not a query per request. The rate limiter stops blocking a thread: it reads already-cached values only.
8. **Small leaks and open doors.** `/img/{hash}` gets a per-IP limit and a bounded queue; the image channel is
   bounded; per-user claim locks and retired redeem exits are pruned; proxy checks share handlers; a global per-IP
   limiter (generous default, admin-set) sits under the existing opt-in ones; data reset sets a lock wait limit.
9. **Admin pages stop calling out on load.** Usage, key checks and status read the last stored result and offer a
   "check now" button that runs in the background.
10. **Server guard rails (deploy).** The app container gets a healthcheck on `/healthz` and is restarted when
    unhealthy; containers get memory limits (app 3 GB, MySQL 5 GB) so one cannot starve the other. A rehearsal on
    the owner's side is needed before this merges; the PR says so.

### 6.2 Stage 2: the safety net for the redesign (tests)

1. **Browser journey tests** with Playwright for .NET, in their own test project, run in CI after the main suite.
   Journeys at 390px and at desktop width, in English and Arabic: home; find a player; find an alliance and reach an
   event sign-up; KvK; gift codes; sign-in with the test sign-in filter; admin overview and one page from each admin
   category. Each journey also asserts no console errors and no horizontal scroll.
2. **Page checks for every route.** One data-driven test walks every GET route (public and admin) and asserts: 200,
   one `h1`, one `main`, no Bootstrap class once stage 3 lands, both languages render, `dir` is right.
3. **Speed checks.** A test that fails when a page's query count or server time on the seeded test database passes a
   ceiling (the first measured value plus half again, kept in one file in the test project); and a small load script (k6 or a .NET equivalent) the owner can point at a test address, with the
   baseline numbers recorded in `docs/ops/`.
4. **JS tests must run.** The Node harness tests fail, not pass, when Node is missing in CI.
5. **Route latency in admin.** Per-route p95 with sample counts in Admin → Traffic (system-improvements spec §5), so
   every later stage has a before and after.

### 6.3 Stage 3: one front-end foundation

1. **Source layout.** `site.css` (6,568 lines) is split into ordered source files under `wwwroot/css/src/`: tokens,
   base, layout shell, one file per component, one file per page area. They are declared in CSS cascade layers
   (`tokens, base, components, pages, overrides`) and built into one minified `site.min.css` at build time. The
   appended batch blocks are folded into the right files; the pre-rebrand alias tokens (`--ks-indigo*`, `--ks-linen*`,
   `--ks-stitch*`, `--ks-wool-*`, `--ks-card`, `--ks-ink`, `--ks-mute`, `--ks-hairline`) are renamed to the current
   names and deleted; one reduced-motion block replaces ten.
2. **Bootstrap removed.** A small Kingdom Command layer replaces what the views use from it: buttons, form fields,
   checks and selects, the responsive table wrapper, `visually-hidden`, a simple grid for Advisor, and the two header
   dropdowns (native `details` or the Popover API, no library). `wwwroot/lib/bootstrap` is deleted.
3. **Components as partials or tag helpers**, each with one markup shape and its styles: button, field (label, input,
   hint, error), table, fold, pager, notice/flash, empty state, panel, page header, stat, chip, confirm. The admin
   style guide page shows every one, in both languages, and is the reference the page checks compare against.
4. **Scripts.** `site.js` becomes ES modules: a small core on every page (clock ticking once a minute, local times,
   autosubmit, copy) and feature modules loaded with `type="module"` only by the pages that use them (sortable
   tables, live search, countdowns, reCAPTCHA, refresh-in-place, admin tools). Built and minified with the CSS.
5. **Budgets**, checked by a test: one stylesheet of at most 70 KB raw; at most 15 KB of script on a page that uses no
   feature module; three font files preloaded at most; no render-blocking script.
6. **Standards fixes**: distinct labels for the two main navs and two admin navs; chronicle heading after the page
   `h1` in reading order; `:lang(ar)` resets wherever letter-spacing is set; a 13px floor for Arabic text; input
   borders and faint text raised to pass contrast; a canonical link on every page.

The build step must not need Node on the live server. Which tool builds the CSS and JS is left to the builder.

### 6.4 Stage 4: every page on the components

One PR per group, in parallel once stage 3 is merged. Each keeps every function, pages every list with `_Pager`,
folds secondary sections, and passes the stage 2 checks in both languages.

- **Admin · Community and gift codes** (rebrand batch 9): events, event types, Bear Hunt, gift codes, gift redeem.
  Waiting and Paused stay separate counts.
- **Admin · Members and access** (batch 10): users, claims, plans, access, providers, removals.
- **Admin · Data sources** (batch 11): API accounts, keys, usage, crawler, data, history.
- **Admin · Site and security** (batch 12): settings, controls, password, traffic, blocking, audit, diagnostics,
  site log, status, data reset.
- **Advisor**: off the Bootstrap grid and onto the components; the 962-line view split into partials.
- **Public leftovers**: history embeds, Home partials still on `section-head`, Profile, Compare, Account.
- **Clean-up**: delete the legacy admin and page CSS that no view uses any more.

### 6.5 Stage 5: one folder per feature

0. **First, one PR that makes the moves safe:** a view-location rule so Razor finds `Features/<Name>/Views/`, one
   `_ViewImports` and `_ViewStart` serving both locations, and a single path helper for the 26 test files that read
   source files by path, so a later move changes one line.
1. Each feature folder (`Features/<Name>/`) holds its controller, services, stores, view models and views, and one
   `Add<Name>()` method that registers it. Namespaces follow the folders. Shared building blocks stay in `Shared/`
   (data access, paging, settings, components, view components). The Scout view shared by Players, Alliances and
   Kingdoms belongs to `Features/Scout`. Features now spread over top-level folders (gift codes, events, access,
   accounts, Bear Hunt, history) are gathered the same way.
2. `Program.cs` shrinks to: options, one `Add…()` per feature, the middleware pipeline.
3. SQL leaves the controllers (Advisor, admin blocking). View models leave the controller files.
4. Log-style lists (traffic, errors, app log, site requests, audit, redeem claims) move from OFFSET to keyset paging
   behind the same `_Pager`. Watchlist loads in two queries, not two per row. History counts are cached.
5. Moves carry no behaviour change and are grouped into about twelve PRs: one per public area and one per admin
   category.
6. A short `docs/adding-a-feature.md` shows the folder, the registration line, the feature gate, the settings, the
   resource keys and the tests a new feature needs.

### 6.6 What visitors will notice

- A page whose data is not stored yet opens at once with a "fetching" state and fills itself in, instead of hanging.
- Refresh and Claim-all return at once and show progress.
- Admin pages for usage and keys show the last result with a "check now" button.
- Every admin page and Advisor look like Home and Scout do today.
- Pages load lighter (about 390 KB of CSS and 115 KB of script per page today).

## 7. Quality bar for every PR

Full suite green at two threads; journey tests green; both languages checked at 390px; no new hardcoded limit; no
function lost (the PR lists the functions it touched and how each was checked); Codex comments resolved; the PR says
what the owner should look at after it deploys.

## 8. Left to the builder

- The build tool for CSS and JS, and whether components are partials or tag helpers.
- Exact setting names, and where they sit in Admin → Settings.
- The polling interval and wording of the "fetching" state (both languages).
- Which queries get keyset paging first, from the stage 2 latency numbers.
- The order of PRs inside a stage where they do not depend on each other.
