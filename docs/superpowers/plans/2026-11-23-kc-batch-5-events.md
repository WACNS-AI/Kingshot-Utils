# Kingdom Command, Batch 5: Events — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Redesign the Events tab: a new hub at `/events` that ties the game calendar, sign-ups, Bear Hunt and
kingdom events together, and redesigned `/events/{kid}`, `/sign-ups`, `/sign-ups/{code}`, `/sign-ups/{code}/lineup`,
`/bear-hunt`, `/bear-hunt/{id}`. Past events, past hunts, hunt result rows, bench players and the Bear Hunt tables are
paged in SQL; upcoming and open items come first. Every current function, gate and local-time rule stays.

**Architecture:** New SQL-paged store methods (`EventStore`, `BearHuntStore`, `LineupService`) return `Paged<T>`;
controllers read `SiteSettings.ListPageSize`; views use `kc-` components, `kc-fold` and `_Pager` from batches 1 and 1b.
The `GameCalendar` view component is redesigned once and used by the hub (and by Home until batch 2 removes its calls).
One CSS block and one resx block, both delimited.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper on MySQL, Bootstrap 5.3.3 dark, vanilla JS, xUnit with
`SiteFactory` and `EventsEnv`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 6.3, 6.4 note on what moves,
6.5, 6.7, 8; Appendix A "5").

## Global Constraints

- Worktree `.claude/worktrees/kc-events`, branch `feature/kc-events`. **Stacked on batch 1b** (`feature/kc-paging`,
  which is stacked on `feature/kc-foundation`): batch 1b supplies `Kingshot_Utils.Paging.PageRequest`, `Paged<T>`,
  `PagerVm`, `Views/Shared/_Pager.cshtml`, `SiteSettings.ListPageSize` and the `kc-fold` CSS. **This batch only consumes
  them; never redefine or edit them.** One PR, never merged by us (merging deploys).
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`
  while iterating; full suite once at the end, in the background. Never run `dotnet test` without those flags.
- Paging happens in SQL (`LIMIT @Size OFFSET @Offset` plus `SELECT COUNT(*)`). Every new paged query has a test that
  inserts more rows than one page and asserts `Items.Count <= Size`, `Total == rows`, and that page 2 holds the rest.
- A heavy section that starts closed must not run its query until opened: link `?open=<section>`, no JS.
- Page sizes are never hard-coded: controllers use `(await settings.GetAsync(ct)).ListPageSize` through
  `PageRequest.From(page, size)`. Nothing new is hard-coded; the only fixed numbers are existing ones
  (`GameCalendarService.MaxItems = 30` stays as a safety ceiling under the owner's `EventCalendarDays` window).
- CSS: only inside `/* ==== kc batch 5: events ==== */ … /* ==== end kc batch 5 ==== */` at the END of `site.css`.
  Resx: only inside `<!-- kc batch 5 -->` … `<!-- end kc batch 5 -->` just before `</root>` of both
  `Resources/SharedResource.resx` and `SharedResource.ar.resx`. No new JS libraries, no jQuery, no new JS at all
  (everything here works with `<details>`, links and the existing `site.js`).
- **Local times survive (Nov 15 audit fix).** Every start, deadline and hunt time keeps `@Html.LocalTime(UtcTime.Iso(x))`
  (a `<time data-local datetime="...Z">`); the hour grid on the sign-up form keeps `data-utc-hour` and
  `.hour-local`; UTC text stays beside the start time on the sign-up and lineup pages. Pinned in Task 9.
- Hooks existing tests and later batches rely on, all kept: `data-game-calendar`, `data-calendar-item`,
  `data-calendar-code`, `data-calendar-empty`, `data-calendar-reset`, `data-countdown`; `data-signup-event`,
  `data-signup-next`, `data-signup-empty`, `data-signups-notice`, `data-signups-intro`, `data-signup-form`,
  `data-signup-submit`, `data-signup-withdraw`, `data-signup-edit-link`, `data-signup-mine`, `data-signup-note`,
  `data-signup-deadline`, `data-signup-description`, `data-signup-lineup-link`, `data-signup-closed`,
  `data-signup-notice`, `data-signup-qr`, `data-signup-hours`; `data-lineup-team`, `data-lineup-member`;
  `data-category`, `data-event`; `data-bearhunt-*` (`intro`, `empty`, `window`, `trend`, `top`, `unreliable`,
  `promotion`, `attendance`, `manage`), `data-top`, `data-unreliable`, `data-promotion`, `data-attendance`,
  `data-hunt-table`, `data-hunt`, `data-hunt-results`, `data-hunt-entry`, `data-hunt-total`, `data-entries-empty`.
- Never auto-pause sources; the hub and kingdom-events page keep the existing live-API rate limit
  (`[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]` on `EventsController`).
- Quality bar (spec 8): 390px and desktop, English and Arabic (RTL), AA contrast, 44px targets, visible focus,
  reduced motion (all `kc-` motion is already off under it). Numbers, codes and timers stay LTR (`dir="ltr"`).

## Review Focus

1. **Visitor on `/sign-ups/{code}` in a UTC+3 browser**: the start and deadline render as `<time data-local>`, the
   hour grid keeps `data-utc-hour` labels. Pinned in Task 9 (markup test).
2. **Site with 120 past events / 300 hunts / 200 bench players**: no page renders them all; `/sign-ups?open=past`,
   `/bear-hunt?hunts=2`, `/sign-ups/{code}/lineup?bench=2` page them. Pinned in Tasks 1, 5, 6, 7.
3. **Closed "Past events" fold**: opening `/sign-ups` without `?open=past` runs no past-events query. Pinned in Task 5
   (the closed page has no `data-past-row` and only the load link; the `?open=past` page has the rows).
4. **Owner hid sign-ups or Bear Hunt**: the hub drops that tile and its numbers; hidden calendar hides the hero.
   Pinned in Task 3.
5. **Admin pages share CSS** (`hour-grid`, `hour-chip`, `signup-hours`, `signup-qr`, `lineup-*`): they are used by
   `Views/AdminEvents/*`, so Task 8 must not delete them.

## Where everything on the old pages goes (checklist; tick each when its task is done)

| Old page / function | New home | Task |
|---|---|---|
| Home: `GameCalendar` component (reset countdown, coming events, "today", "running", "open" chips, link to all sign-ups) | Events hub hero and calendar feed; the same component (with `hero: true`) | 2, 3 |
| Home "Next events" block (kingdom events list) | not moved here: batch 2 drops it; the hub links to `/events/{kid}` | 3 |
| `/events` redirect to the home kingdom's events; kingdom form when no home | `/events` is the hub (no redirect); home kingdom is a tile linking `/events/{kid}`; the kingdom form is a fold "Another kingdom's events" posting to `/events/go` | 3 |
| `/events/go` redirect or form with error | unchanged route; invalid input re-shows the hub with the form fold open and the error | 3 |
| `/events/{kid}`: kingdom events by category, local Starts/Ends, data-age label, API problem notice, retry-after meta, 404, browse-other gate | same route and gates; categories become `kc-fold`s | 4 |
| `/sign-ups`: intro (owner text or default), notices, open/closed list, count, per-event link, "next <type>" links | hub-style page: open and upcoming first (paged), "next" links as tiles, past events in a lazy fold | 5 |
| `/sign-ups/next/{slug}` redirect | unchanged | none |
| `/sign-ups/{code}`: title, local start + UTC, deadline, count and cap, description, organiser note, lineup link, notices, closed notice, "you are in" panel with copy-edit-link, form (governor ID, hours with local labels, troop type, tier, truegold, note, reCAPTCHA), save/withdraw, share link + copy + QR, next link | same functions, `kc-` layout, deadline countdown | 6 |
| `/sign-ups/{code}` POST, withdraw, `qr.svg`, `lineup/qr.svg` | unchanged | none |
| `/sign-ups/{code}/lineup`: teams, captain, rows, totals, reasons, bench, share + QR | same; bench paged in SQL | 6 |
| `/bear-hunt`: intro, manage link, window note, trend, top contributors, unreliable, promotion, attendance table, hunts table | same sections; attendance, unreliable and promotion folds paged; hunts table paged over all hunts in SQL | 7 |
| `/bear-hunt/{id}`: back link, time, trap, note, manage link, three stat tiles, sortable results table with "not expected" tag | same; results paged in SQL with server-side sort (damage, rank, row) replacing the client sort | 7 |

---

### Task 0: Worktree and base

- [ ] **Step 1:** In `.claude/worktrees/kc-events` (branch `feature/kc-events`): `git fetch origin`, then
  `git rebase feature/kc-paging` (or `origin/main` once batch 1b is merged). Check these exist:
  `Kingshot-Utils/Paging/PageRequest.cs`, `Paged.cs`, `PagerVm.cs`, `Views/Shared/_Pager.cshtml`,
  `SiteSettings.ListPageSize`, `.kc-fold` in `site.css`. If any is missing, STOP and report; do not write them.
- [ ] **Step 2:** `dotnet build Kingshot-Utils --artifacts-path .testbuild` passes before any change.

### Task 1: SQL-paged queries (stores)

**Files:**
- Modify: `Kingshot-Utils/Events/EventStore.cs`, `Kingshot-Utils/Events/LineupService.cs`,
  `Kingshot-Utils/BearHunt/BearHuntStore.cs`, `Kingshot-Utils/BearHunt/BearHuntService.cs`
- Test: `Kingshot-Utils.Tests/Events/EventPagingTests.cs` (new), `Kingshot-Utils.Tests/BearHunt/BearHuntPagingTests.cs` (new)

**Interfaces:**
- Consumes (batch 1b): `PageRequest(int Page, int Size)` with `Offset`; `Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)`.
- Produces, exact signatures (all add `using Kingshot_Utils.Paging;`):
  - `EventStore`:
    `Task<Paged<EventInstance>> UpcomingPageAsync(DateTime fromUtc, DateTime toUtc, PageRequest page, CancellationToken ct = default)`
    (same WHERE as `UpcomingAsync`, `ORDER BY starts_utc, id LIMIT @Size OFFSET @Offset`, plus `SELECT COUNT(*)` with the same WHERE);
    `Task<Paged<EventInstance>> PastPageAsync(DateTime nowUtc, PageRequest page, CancellationToken ct = default)`
    (`WHERE cancelled = FALSE AND ends_utc <= @nowUtc ORDER BY starts_utc DESC, id DESC LIMIT/OFFSET` + COUNT);
    `Task<IReadOnlyList<EventInstance>> UpcomingAsync(DateTime fromUtc, DateTime toUtc, int limit, CancellationToken ct = default)`
    (overload, adds `LIMIT @limit`; the 2-argument one stays for existing callers);
    `Task<long> CountOpenAsync(DateTime nowUtc, CancellationToken ct = default)`:
    `SELECT COUNT(*) FROM events e JOIN event_types t ON t.id = e.type_id WHERE e.cancelled = FALSE AND e.closed = FALSE AND e.deadline_utc > @nowUtc AND t.enabled = TRUE`.
  - `LineupService`:
    `Task<IReadOnlyList<LineupSlot>> PlacedAsync(long eventId, EventType type, CancellationToken ct = default)`:
    slots with `team BETWEEN 1 AND @teams AND (captain = TRUE OR row_no BETWEEN 1 AND @rows)`;
    `Task<Paged<LineupMember>> BenchPageAsync(long eventId, EventType type, PageRequest page, CancellationToken ct = default)`:
    the complement of that condition, joined to `event_signups` on `event_id` and `governor_id`, ordered
    `s.power IS NULL, s.power DESC, s.created_utc, s.id`, `LIMIT/OFFSET` plus a COUNT. Needs a private row type that
    carries the slot columns and the signup columns; reuse `SignupService`'s `Columns` list by making it
    `internal const string Columns` and mapping with `SignupService.Row.ToSignup()` (make `Row` `internal`).
  - `BearHuntStore`:
    `Task<Paged<Hunt>> HuntsPageAsync(PageRequest page, CancellationToken ct = default)` (`ORDER BY hunt_utc DESC, id DESC LIMIT/OFFSET` + `SELECT COUNT(*) FROM bear_hunts`);
    `Task<long> CountAsync(CancellationToken ct = default)`;
    `Task<Paged<HuntEntry>> EntriesPageAsync(long huntId, string sort, PageRequest page, CancellationToken ct = default)`
    with `sort` one of `"damage"` (default: `damage IS NULL, damage DESC, rank_no IS NULL, rank_no, name, id`),
    `"rank"` (`rank_no IS NULL, rank_no, damage IS NULL, damage DESC, name, id`),
    `"row"` (`row_no IS NULL, row_no, damage IS NULL, damage DESC, name, id`); anything else behaves as `"damage"`;
    the ORDER BY text comes from a `switch`, never from the input;
    `Task<HuntSummary> SummaryAsync(Hunt hunt, CancellationToken ct = default)`: one aggregate query
    `SELECT COALESCE(SUM(expected),0), COALESCE(SUM(joined = TRUE),0), COUNT(joined), COUNT(damage), SUM(damage) FROM bear_hunt_entries WHERE hunt_id = @id`
    → `new HuntSummary(hunt, expected, joined, marked, damageCount == 0 ? null : sum)`.
  - `BearHuntService`:
    `Task<(Hunt Hunt, HuntSummary Summary, Paged<HuntEntry> Entries)?> HuntPageAsync(long id, string sort, PageRequest page, CancellationToken ct = default)`
    (old `HuntAsync` stays; Admin does not call it).
    `Task<Paged<HuntSummary>> HuntsPageAsync(PageRequest page, CancellationToken ct = default)`: page of hunts, then
    `EntriesForAsync(thoseIds)` (so the entry load is bounded by one page) and `BearHuntStats.Summarize` per hunt.

- [ ] **Step 1: Failing tests.**
  `EventPagingTests` (use `EventsEnv`; it has `env.Events`, `env.Types`, a clock at `EventsEnv.T0`; create events with
  `env.Events.CreateAsync(...)` the way `EventsEnv.EventAsync(inHours:)` does, in a loop):
  ```csharp
  [Fact] public async Task Upcoming_page_is_bounded_and_counts_all()
  {
      using var env = new EventsEnv();
      for (var i = 0; i < 12; i++) await env.EventAsync(inHours: 24 + i * 24);
      var p1 = await env.Events.UpcomingPageAsync(env.Now, env.Now.AddDays(400), new PageRequest(1, 5));
      var p3 = await env.Events.UpcomingPageAsync(env.Now, env.Now.AddDays(400), new PageRequest(3, 5));
      Assert.Equal(5, p1.Items.Count); Assert.Equal(12, p1.Total); Assert.Equal(2, p3.Items.Count);
      Assert.True(p1.Items.Zip(p1.Items.Skip(1)).All(x => x.First.StartsUtc <= x.Second.StartsUtc));
  }
  [Fact] public async Task Past_page_is_newest_first_bounded_and_skips_cancelled()
  { /* 8 events inHours: -(24*i)-10 (ended), 1 cancelled; assert Total == 8, first item newest, Items.Count == 3 for size 3 */ }
  [Fact] public async Task Limited_upcoming_never_returns_more_than_the_limit()
  { /* 10 events; UpcomingAsync(from, to, 4).Count == 4 */ }
  [Fact] public async Task CountOpen_counts_only_open_events_of_enabled_types()
  { /* one open, one past deadline, one closed (SetClosedAsync), one of a disabled type => 1 */ }
  [Fact] public async Task Bench_page_is_bounded_and_placed_slots_exclude_the_bench()
  { /* team event type (HasTeams, Teams=2, RowsPerTeam=2, RowSize=2: look at EventsEnv/LineupTests.cs for how
       a team type and signups are created); 14 signups, SuggestAsync => capacity 2*(1+4)=10 placed, 4 bench.
       PlacedAsync(...).Count == 10; BenchPageAsync(size 3) => Items 3, Total 4; page 2 => 1 */ }
  ```
  `BearHuntPagingTests` (see `BearHuntPagesTests.Store(env)` for the store and `AddAsync`/`SaveEntriesAsync`):
  - `Hunts_page_is_bounded_and_newest_first`: 12 hunts at `env.Now.AddDays(-i)`; page size 5 → 5 items, Total 12, `Items[0].HuntUtc` is the newest; page 3 → 2.
  - `Entries_page_sorts_by_whitelist_and_ignores_unknown`: 6 entries with damages/ranks/rows; `"rank"` order ascending by rank; `"row"` by row; `"'; DROP TABLE x"` behaves like damage (assert the same ids as `"damage"`); size 4 → 4 items, Total 6.
  - `Summary_matches_Summarize`: for a hunt with mixed expected/joined/null damage, `await store.SummaryAsync(hunt)` equals `BearHuntStats.Summarize(hunt, await store.EntriesAsync(hunt.Id))` (record equality on the numbers: compare `Expected, Joined, Marked, TotalDamage`), and for a hunt with no damage `TotalDamage` is null.
  - `Hunts_service_page_loads_entries_for_one_page_only`: 12 hunts, size 5: `Items.Count == 5`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~EventPagingTests|FullyQualifiedName~BearHuntPagingTests"`; expect FAIL (does not compile).
- [ ] **Step 3:** Implement exactly the signatures above. Use the existing `Columns`/`HuntColumns`/`EntryColumns`
  constants. COUNT queries use `db.ExecuteScalarAsync<long>`. Pass `new { Size = page.Size, Offset = page.Offset, ... }`.
- [ ] **Step 4:** Re-run the filter plus `FullyQualifiedName~EventServiceTests|FullyQualifiedName~LineupTests|FullyQualifiedName~BearHuntStatsTests`; expect PASS.
- [ ] **Step 5:** Commit `Events and Bear Hunt: SQL-paged queries`.

### Task 2: Calendar service ceiling, view component, and the batch CSS and strings

**Files:**
- Modify: `Kingshot-Utils/Events/GameCalendarService.cs`, `Kingshot-Utils/ViewComponents/GameCalendarViewComponent.cs`,
  `Kingshot-Utils/Views/Shared/Components/GameCalendar/Default.cshtml`, `Kingshot-Utils/wwwroot/css/site.css`
  (the batch block, appended), both resx files (the batch block, appended)
- Test: `Kingshot-Utils.Tests/Events/EventServiceTests.cs` (add), `Kingshot-Utils.Tests/Events/EventPagesTests.cs` (edit one test),
  `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (the batch-1 test that every `var(--ks-…)` is defined must still pass)

**Interfaces:**
- `GameCalendarService.GetAsync` now asks `events.UpcomingAsync(now, until, MaxItems, ct)` (the new limit overload), so the
  window query is capped in SQL. Output unchanged. `Take(MaxItems)` after the merge with repeat rules stays.
- `GameCalendarViewComponent.InvokeAsync(bool hero = false)`; sets `ViewData["Hero"] = hero`. Home's existing
  `Component.InvokeAsync("GameCalendar")` keeps working (compact rendering).
- **Markup contract** of `Default.cshtml` (all old hooks kept):
  - `hero == true`: `<section class="kc-hero kc-rise" data-game-calendar aria-labelledby="game-calendar-title">` with
    `<span class="kc-sheen" aria-hidden="true"></span>`, `<span class="kc-live">@L["KcEv.NextUp"]</span>`,
    `<h2 id="game-calendar-title" class="kc-section-title">` holding the first item's name (or `@L["KcEv.NextUpNone"]`
    with `data-calendar-empty` when none), then `<div class="kc-ev-counts">` with two `kc-count` tiles: "Daily reset"
    (`data-calendar-reset`, `<time class="num" dir="ltr" datetime=… data-countdown>`) and either "Starts in"
    (`KcEv.StartsIn`, countdown to the first item) or `KcEv.Running` chip when it has started; then the first item's
    start as `@Html.LocalTime(...)` and, when sign-ups are allowed and the first item is open, a
    `<a class="kc-btn" href="/sign-ups/{code}">@L["KcEv.SignUp"] <span class="kc-glint" aria-hidden="true"></span></a>`
    (item without `Code` but with a type: `/sign-ups/next/{slug}`); then the remaining items.
  - `hero == false`: `<section class="kc-panel" data-game-calendar …>` with `kc-section-title` `@L["Calendar.Title"]`,
    the reset line (`data-calendar-reset`) and the items.
  - Items (both modes): `<div class="kc-feed" aria-label="@L["Calendar.ListLabel"]">`, each item
    `<a|div class="kc-feed-row" data-calendar-item="@slug" data-calendar-code="@code">` (an `<a href="/sign-ups/{code}">`
    when sign-ups are allowed and the item has a code, else a `<div>`); inside: `<span class="kc-feed-icon kc-feed-icon--ember" aria-hidden="true">` with the calendar icon
    `<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2"><rect x="4" y="5" width="16" height="15" rx="2"/><path d="M4 10h16"/></svg>`,
    then `<span><span class="kc-feed-title" dir="auto">{name}</span><span class="kc-feed-meta">{LocalTime} · chips</span></span>`,
    then the countdown `<time class="num kc-ev-left" dir="ltr" data-countdown>` when it has not started.
    Chips: `Calendar.Today` → `kc-chip kc-chip--info`; `Calendar.Running` → `kc-chip kc-chip--win`; `Signups.Open` → `kc-chip kc-chip--win`.
    Bottom link `Calendar.AllSignups` (only when sign-ups allowed) as `<a class="kc-btn kc-btn--ghost" href="/sign-ups">`.
  - The first item is skipped in the list when `hero == true` (it is the hero). Keep `Left()` helper as is.

- **The batch CSS block** (append to the end of `site.css`; exact text):
  ```css
  /* ==== kc batch 5: events ==== */
  .kc-ev-counts { display: grid; gap: 10px; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); margin-block: 12px; }
  .kc-ev-left { margin-inline-start: auto; font-family: var(--ks-font-mono); font-variant-numeric: tabular-nums; color: var(--ks-gold-bright); white-space: nowrap; }
  .kc-feed-row.kc-ev-row--plain { cursor: default; }
  .kc-chip--win { color: var(--ks-win); border-color: color-mix(in srgb, var(--ks-win) 45%, transparent); background: color-mix(in srgb, var(--ks-win) 14%, transparent); }
  .kc-chip--info { color: var(--ks-info); border-color: color-mix(in srgb, var(--ks-info) 45%, transparent); background: color-mix(in srgb, var(--ks-info) 14%, transparent); }
  .kc-ev-meta { display: flex; flex-wrap: wrap; gap: 6px 10px; align-items: center; color: var(--ks-text-mute); font-size: var(--ks-text-sm); }
  .kc-ev-teams { display: grid; gap: 12px; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); }
  .kc-ev-stats { display: grid; gap: 10px; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); margin-block: 12px; }
  .kc-ev-sortbar { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin-block: 8px; }
  .kc-ev-sortbar a { min-block-size: 44px; display: inline-flex; align-items: center; padding-inline: 12px; border: 1px solid var(--ks-line); border-radius: 999px; color: var(--ks-text); text-decoration: none; }
  .kc-ev-sortbar a[aria-current="true"] { border-color: var(--ks-line-gold); color: var(--ks-gold-bright); }
  .kc-ev-sortbar a:focus-visible { outline: 2px solid var(--ks-gold); outline-offset: 2px; }
  .kc-ev-form { display: grid; gap: 14px; }
  .kc-ev-form .form-control, .kc-ev-form .form-select { min-block-size: 44px; }
  .kc-ev-note { border-inline-start: 3px solid var(--ks-info); padding-inline-start: 12px; }
  /* ==== end kc batch 5 ==== */
  ```
  If a `.kc-chip--win/.kc-chip--info` rule already exists (batch 1b or another batch), delete the duplicates from this
  block rather than the other batch's rule. Every custom property above exists in batch 1; `SiteCssTests` proves it.

- **Resource strings** (add to `SharedResource.resx` and `SharedResource.ar.resx` inside the batch comment block, each as
  `<data name="…" xml:space="preserve"><value>…</value></data>`; these are every new string in the batch):

  | Key | English | Arabic |
  |---|---|---|
  | `KcEv.NextUp` | Next up | التالي |
  | `KcEv.NextUpNone` | No event is scheduled. Check back soon. | لا توجد فعالية مجدولة. عد قريبًا. |
  | `KcEv.StartsIn` | Starts in | تبدأ بعد |
  | `KcEv.SignUp` | Sign up | سجّل الآن |
  | `KcEv.Later` | Later in the next {0} days | لاحقًا خلال الأيام الـ {0} القادمة |
  | `KcEv.OpenCount` | {0} open now | {0} مفتوحة الآن |
  | `KcEv.NoneOpen` | None open right now | لا شيء مفتوح الآن |
  | `KcEv.HuntCount` | {0} hunts recorded | {0} مطاردات مسجلة |
  | `KcEv.HuntNone` | No hunts recorded yet | لا توجد مطاردات مسجلة بعد |
  | `KcEv.TileKingdom` | Kingdom events | فعاليات المملكة |
  | `KcEv.KingdomN` | Kingdom {0} | المملكة {0} |
  | `KcEv.PickKingdom` | Pick a kingdom | اختر مملكة |
  | `KcEv.OtherKingdom` | Another kingdom's events | فعاليات مملكة أخرى |
  | `KcEv.Upcoming` | Upcoming and open | القادمة والمفتوحة |
  | `KcEv.Past` | Past events | الفعاليات السابقة |
  | `KcEv.LoadPast` | Show past events | عرض الفعاليات السابقة |
  | `KcEv.PastNone` | No past events yet. | لا توجد فعاليات سابقة بعد. |
  | `KcEv.CloseIn` | Sign-ups close in | يُغلق التسجيل بعد |
  | `KcEv.SortBy` | Sort by | الترتيب حسب |
  | `KcEv.BenchTitle` | Bench | الاحتياط |
  | `KcEv.Players` | Players | اللاعبون |

  (`KcEv.Players` heads the three Bear Hunt list folds' count chips for screen readers; `KcEv.BenchTitle` is used instead of
  `Lineup.Bench` only if that key's text is not already "Bench"; otherwise reuse `Lineup.Bench` and drop this row.)

- [ ] **Step 1: Failing tests.**
  - `EventServiceTests`: `Calendar_is_capped_in_sql` — create 40 events within the window (EventCalendarDays default 7: use
    `inHours: 1 + i` for i<40 → all within 7 days), call `GetAsync`, assert `Items.Count == GameCalendarService.MaxItems`.
  - `EventPagesTests.Home_and_events_show_the_calendar` is rewritten to assert only the hub: `GET /events` contains
    `data-game-calendar`, `data-countdown`, and `data-calendar-code="{ev.Code}"` when the event is not the first item
    (create two events: `inHours: 30` and `inHours: 50`; assert the second code appears and the first appears as the
    hero text) — do NOT assert on `/` (batch 2 removes Home's calendar).
    `Calendar_and_signups_hidden_when_feature_off` drops its Home assertion and asserts `DoesNotContain("data-game-calendar")`
    on `/events` instead.
  - New `Hero_links_to_signup_when_open`: `/events` contains `href="/sign-ups/{code}"` with class `kc-btn`, and
    `Signups` switched off → no `/sign-ups/` link.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~EventServiceTests|FullyQualifiedName~EventPagesTests|FullyQualifiedName~SiteCssTests"`; expect FAIL.
- [ ] **Step 3:** Implement the service change, the component parameter, the view and the CSS and resx blocks.
- [ ] **Step 4:** Re-run; expect PASS (the hero test passes once Task 3 lands; run it after Task 3 if `/events` is still the
  old page, and note it).
- [ ] **Step 5:** Commit `Game calendar component redesigned; batch 5 CSS and strings`.

### Task 3: The Events hub (`/events`)

**Files:**
- Create: `Kingshot-Utils/Features/Events/EventsHubVm.cs`, `Kingshot-Utils/Views/Events/Hub.cshtml`
- Modify: `Kingshot-Utils/Controllers/EventsController.cs`, delete the kingdom-form branch from `Views/Events/Index.cshtml`
  (Task 4 rewrites that view; here only remove nothing yet)
- Test: `Kingshot-Utils.Tests/Features/KvkEventsPagesTests.cs` (update one test), `Kingshot-Utils.Tests/Events/EventHubTests.cs` (new)

**Interfaces:**
- `public sealed record EventsHubVm(int? HomeKid, bool SignupsAllowed, bool BearHuntAllowed, long OpenSignups, long HuntCount, string? GoValue, bool GoInvalid);`
  (`namespace Kingshot_Utils.Features.Events`).
- `EventsController` primary constructor gains `IAccessService access, Kingshot_Utils.Events.EventStore eventStore, Kingshot_Utils.BearHunt.BearHuntStore hunts, TimeProvider time`.
  - `Index` (`GET /events`): no redirect. Builds the hub vm: `HomeKid = (await homes.ResolveAsync(ct))?.Kid` (null or ≤ 0 → null);
    `SignupsAllowed = await access.CanAsync(EventFeatures.Signups, ct)`; `BearHuntAllowed = await access.CanAsync(BearHuntFeatures.View, ct)`;
    `OpenSignups = SignupsAllowed ? await eventStore.CountOpenAsync(now, ct) : 0`;
    `HuntCount = BearHuntAllowed ? await hunts.CountAsync(ct) : 0`; returns `View("Hub", vm)`.
  - `Go` (`GET /events/go?kid=`): valid → redirect as today; invalid → `View("Hub", vm with GoValue = kid, GoInvalid = true)` with status 200 (as today).
  - `Details` is untouched here (Task 4).
- `Hub.cshtml` structure, top task first (use `_FeatureGate`-style checks only through the vm flags):
  1. `<h1 class="visually-hidden">@L["Events.Title"]</h1>` is NOT used; use `<h1 class="page-title">@L["Events.Title"]</h1>`.
  2. `@await Component.InvokeAsync("GameCalendar", new { hero = true })` (it renders nothing when the Calendar feature is off).
  3. `<div class="kc-tiles">` with up to three `<a class="kc-tile kc-rise" style="--kc-delay: Nms">` tiles, in this order and with these icon colours
     (icons: copy the inline SVGs of Sign-ups, Bear Hunt from `Views/AdminStyleGuide/Index.cshtml` lines 77–80; kingdom uses the globe `<circle cx="12" cy="12" r="8"/><path d="M4 12h16M12 4c3 3 3 13 0 16M12 4c-3 3-3 13 0 16"/>`):
     - Sign-ups (only when `SignupsAllowed`): `href="/sign-ups"`, `kc-tile-icon--sage`, label `@L["Nav.Signups"]`, second line
       `kc-feed-meta`: `@L["KcEv.OpenCount", N]` when `OpenSignups > 0` else `@L["KcEv.NoneOpen"]`; `data-hub-tile="signups"`.
     - Bear Hunt (only when `BearHuntAllowed`): `href="/bear-hunt"`, `kc-tile-icon--ember`, label `@L["Nav.BearHunt"]`, meta
       `@L["KcEv.HuntCount", N]` or `@L["KcEv.HuntNone"]`; `data-hub-tile="bear-hunt"`.
     - Kingdom events (always; `events` is the section the hub itself belongs to): `HomeKid` set → `href="/events/{kid}"`, meta
       `@L["KcEv.KingdomN", kid]`; else `href="#other-kingdom"` and meta `@L["KcEv.PickKingdom"]`; `kc-tile-icon--teal`; `data-hub-tile="kingdom"`.
  4. `<details class="kc-panel kc-fold" id="other-kingdom" @(Model.GoInvalid || Model.HomeKid is null ? "open" : "")>`
     (summary text `@L["KcEv.OtherKingdom"]`) with the existing partial
     `<partial name="_KingdomGoForm" model='new KingdomGoFormVm("/events/go", "Events.GoTitle", Model.GoValue, Model.GoInvalid)' />`
     and the `Events.Lede` paragraph. Use the exact `kc-fold` markup from spec 6.7 (`kc-fold-head`, `kc-fold-body`).
  Lists on this page: calendar (time window `EventCalendarDays` plus ceiling 30, existing), tiles (fixed 3). No pager needed.
- Hub-level gating: a visitor with every tile hidden still sees the calendar hero and the kingdom tile.

- [ ] **Step 1: Failing tests.** `EventHubTests` (use `EventsEnv`, `UserSession`):
  - `Hub_renders_without_redirect_and_lists_tiles`: `GET /events` is 200 (client does not follow redirects, mirror `KvkEventsPagesTests.Client`), contains `data-hub-tile="signups"`, `data-hub-tile="bear-hunt"`, `data-hub-tile="kingdom"`, and `id="other-kingdom"` with ` open` (no home set).
  - `Home_kingdom_makes_the_kingdom_tile_a_link`: after setting the home kingdom 1241 (see `EventsEnv`/`SetHome` pattern in `KvkEventsPagesTests`), body contains `href="/events/1241"` and the fold is closed (`<details class="kc-panel kc-fold" id="other-kingdom">` without ` open`).
  - `Open_signup_count_shows`: one open event → `KcEv.OpenCount` text "1 open now"; none → "None open right now".
  - `Hunt_count_shows`: after creating two hunts → "2 hunts recorded"; none → "No hunts recorded yet".
  - `Hidden_features_drop_their_tiles`: `FeatureAccessStore.SaveAsync(EventFeatures.Signups, Audiences.Off)` → no `data-hub-tile="signups"`; `BearHuntFeatures.View` off → no `data-hub-tile="bear-hunt"`; the kingdom tile remains.
  - `Go_with_a_bad_id_reopens_the_form_with_the_error`: `/events/go?kid=abc` → 200, contains `id="other-kingdom"` with ` open` and the invalid marker the form partial already renders (copy the assertion `KvkEventsPagesTests` uses for `/kvk/go`).
  - `Arabic_hub_is_rtl_with_arabic_labels`: culture cookie `ar` → `dir="rtl"` and `التالي` or `الفعاليات`.
  - Update `KvkEventsPagesTests.Events_redirects_to_home_kingdom_or_shows_form` → rename `Events_hub_has_the_kingdom_form_and_go_redirects`: `/events` contains `action="/events/go"`; after `SetHome(1241)` it is `200` (not a redirect) and links `/events/1241`; the `/events/go?kid=7` redirect assertion stays.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~EventHubTests|FullyQualifiedName~KvkEventsPagesTests|FullyQualifiedName~EventPagesTests"`; expect FAIL.
- [ ] **Step 3:** Implement. Register nothing new (all stores are already in DI). `EventsController` already has the rate limiter attribute.
- [ ] **Step 4:** Re-run; expect PASS (including Task 2's hero tests).
- [ ] **Step 5:** Commit `Events hub: calendar, sign-ups, Bear Hunt and kingdom events in one place`.

### Task 4: Kingdom events page (`/events/{kid}`)

**Files:**
- Modify: `Kingshot-Utils/Views/Events/Index.cshtml` (it now serves only `/events/{kid}`; rename the class usage), `Kingshot-Utils/Controllers/EventsController.cs` (`Details` view call)
- Test: `Kingshot-Utils.Tests/Features/KvkEventsPagesTests.cs` (existing tests that read `/events/{kid}` must stay green)

**Interfaces:**
- `Details` keeps its gate order (`BrowseOtherGate`, validity, 404) and keeps `EventsPageVm(kid, page, null, false)`.
  `EventsPageVm` is unchanged; `Views/Events/Index.cshtml` no longer handles `data is null` (the hub does): delete that branch and the `GameCalendar` call.
- Layout: `<p class="kc-ev-meta"><a href="/events">← @L["Nav.Events"]</a></p>`, `<h1 class="page-title">@L["Events.ForKingdom", kid]</h1>`,
  `@L["Events.LocalTimes"]` as `kc-feed-meta`, `<partial name="_DataStatus" …/>` kept, the `_ApiProblem` branch kept, the `meta retry-after` head section kept.
  Each category is `<details class="kc-panel kc-fold" data-category @(i == 0 ? "open" : "")>` with
  `<summary class="kc-fold-head"><span>name</span><span class="kc-chip">count</span></summary>` and a `kc-fold-body` holding
  `<div class="kc-feed">` of `<div class="kc-feed-row kc-ev-row--plain" data-event>` rows: icon span (ember calendar icon as in Task 2),
  `<span><span class="kc-feed-title" dir="auto">{EventNames.Display}</span><span class="kc-feed-meta">` with the Starts and Ends `@Html.LocalTime(...)`
  lines exactly as today (`Events.Starts`, `Events.Ends`; when both ISO are null, the `ev.When` string in `<span class="num" dir="ltr">` or `Html.NotAvailable()`), `</span></span>`.
  Only the first category starts open; the others are closed. All categories are in the one page response (they come from one
  API payload the visitor already caused; nothing extra is queried by a closed fold).
- Lists and bounds: categories and events come from one MightPulse payload (the API caps it); no pager; folds keep the page light.

- [ ] **Step 1: Failing tests** (add to `KvkEventsPagesTests`): `Kingdom_events_are_folds_with_the_first_open` using the existing events fixture: body has `data-category` once per category, the first `<details … data-category … open`, the rest without ` open`, still contains `data-event` rows and `<time` with `data-local`. Existing `Event_times_render_as_utc_iso_time_elements` and the Arabic and 404/forbidden/pending tests must pass unchanged (they assert on `<time`, retry-after, messages; if one asserts the old `event-list` class, update that assertion to `kc-feed` and say so in the commit).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~KvkEventsPagesTests`; expect the new test FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Kingdom events page: category folds`.

### Task 5: Sign-ups list (`/sign-ups`)

**Files:**
- Modify: `Kingshot-Utils/Controllers/SignupsController.cs` (`Index`, `SignupsIndexVm`), `Kingshot-Utils/Views/Signups/Index.cshtml`
- Test: `Kingshot-Utils.Tests/Events/SignupsListPagingTests.cs` (new); `EventPagesTests` must stay green

**Interfaces:**
- `SignupsIndexVm` becomes
  `public sealed record SignupsIndexVm(Paged<SignupListItem> Events, IReadOnlyList<SignupNextLink> Next, string? Intro, string? Notice, bool PastOpen, Paged<SignupListItem>? Past);`
  (`Events` is the upcoming and open list, `Past` is null unless `PastOpen`).
- `Index(string? done, int? page, int? past, string? open, CancellationToken ct)`:
  `size = s.ListPageSize`; upcoming = `events.UpcomingPageAsync(now, now.AddDays(60), PageRequest.From(page, size), ct)`
  (the 60-day look-ahead stays; it is existing); filter out events whose type is missing exactly as today, but in SQL terms the
  `Total` is the page query's total (an orphaned event with no type is a data error; keep the in-C# `ContainsKey` guard on the page's items only).
  `CountsAsync` runs on the page's ids only. `PastOpen = open == "past"`; only then
  `events.PastPageAsync(now, PageRequest.From(past, size), ct)` and a second `CountsAsync` for those ids. When not open, **no past query runs**.
  Pager params: `page` for upcoming, `past` for past.
- Layout (top task first): title + intro (`data-signups-intro` kept; default `Signups.Lede`), notice (`data-signups-notice`),
  then **Upcoming and open** `<h2 class="kc-section-title">@L["KcEv.Upcoming"]</h2>`; empty → the existing info notice with `data-signup-empty`;
  else `<div class="kc-feed">` of `<a class="kc-feed-row" href="/sign-ups/{code}" data-signup-event="{code}">` rows: sage calendar icon,
  title (type name, `dir="auto"`), meta = `Events.Starts` + `@Html.LocalTime`, the count (`Signups.Count`), chip `Signups.Open` (`kc-chip kc-chip--win`) or `Signups.Closed` (`kc-chip kc-chip--info`);
  then `<partial name="_Pager" model="PagerVm.For(Model.Events, "page")" />`.
  Then the "next" links: `Signups.NextTitle` heading, `Signups.NextHelp` meta, and a `kc-tiles` grid of
  `<a class="kc-tile" data-signup-next="{slug}" href="/sign-ups/next/{slug}">` (sage tile icon, label `Signups.NextLink`).
  Then the past fold, always last:
  `<details class="kc-panel kc-fold" id="past" data-past-fold @(Model.PastOpen ? "open" : "")>` summary `KcEv.Past`;
  body when `PastOpen`: the same row markup with `data-past-row="{code}"` (rows link to `/sign-ups/{code}`, and a second link
  `Signups.SeeLineup` to `/sign-ups/{code}/lineup` when `LineupPublishedUtc is not null`), `KcEv.PastNone` when empty, then `_Pager` with param `past`
  (the pager keeps `open=past` because it keeps the query string); body when not open: only
  `<a class="kc-btn kc-btn--ghost" href="?open=past#past" data-past-load>@L["KcEv.LoadPast"]</a>` (keep other query params off this link: build it from `done` only).
- Lists and bounds: upcoming events (SQL page, `ListPageSize`), past events (SQL page, only when opened), next links (one per enabled type; the owner's event types, a short fixed set).

- [ ] **Step 1: Failing tests** (`SignupsListPagingTests`, `EventsEnv`; set `ListPageSize` through `ISiteSettingsService`/`SiteSettings` save like `EventPagesTests.Owner_saves_event_settings` does for other settings; use 5):
  - `Upcoming_list_is_paged`: 7 upcoming events → `/sign-ups` has 5 `data-signup-event=`, a pager link to `page=2`; `/sign-ups?page=2` has 2.
  - `Past_fold_is_closed_and_does_not_load_rows`: 3 ended events (`inHours: -30` style; check `EventsEnv.EventAsync` for a past helper, else create with `env.Events.CreateAsync` and an old `startsUtc`) → `/sign-ups` has `data-past-fold`, `data-past-load`, no `data-past-row`, and the `<details … data-past-fold` has no ` open`.
  - `Past_fold_opens_and_pages`: 7 past events, size 5 → `/sign-ups?open=past` has ` open`, 5 `data-past-row`, a pager `past=2`; `/sign-ups?open=past&past=2` has 2.
  - `Past_row_links_the_lineup_only_when_published`.
  - `Next_links_and_notice_survive`: existing `data-signup-next` and `data-signups-notice="no-next"` (`/sign-ups?done=no-next`).
  - Open events sort first: an open event 5 days away appears before a closed one 1 day away? No: order is by start; assert the order is by start ascending and that the open chip class is `kc-chip--win`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SignupsListPagingTests|FullyQualifiedName~EventPagesTests"`; expect new tests FAIL.
- [ ] **Step 3:** Implement. Build `SignupListItem` as today.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Sign-ups list: paged upcoming events, lazy past-events fold`.

### Task 6: Sign-up page and lineup page

**Files:**
- Modify: `Kingshot-Utils/Views/Signups/Event.cshtml`, `Kingshot-Utils/Views/Signups/Lineup.cshtml`,
  `Kingshot-Utils/Controllers/SignupsController.cs` (`Lineup` action, `LineupPageVm`)
- Test: `Kingshot-Utils.Tests/Events/SignupPageMarkupTests.cs` (new), `Kingshot-Utils.Tests/Events/LineupTests.cs` (one new test); existing tests stay green

**Interfaces:**
- `LineupPageVm` becomes `(EventInstance Event, EventType Type, LineupVm Lineup, Paged<LineupMember> Bench, string PageUrl)`.
  `Lineup(string code, int? bench, CancellationToken ct)`: after the existing 404 rules,
  `placed = await lineups.PlacedAsync(ev.Id, type, ct)`; the signups for them: `signups.ListByGovernorsAsync(ev.Id, placed.Select(p => p.GovernorId), ct)`
  (**new** `SignupService` method: `SELECT {Columns} FROM event_signups WHERE event_id = @eventId AND governor_id IN @ids ORDER BY power IS NULL, power DESC, created_utc, id`; empty ids → empty list without a query);
  `Lineup = LineupVm.Arrange(type, thoseSignups, placed)`; `Bench = await lineups.BenchPageAsync(ev.Id, type, PageRequest.From(bench, size), ct)`.
  The old `ListAsync` call is removed from this action.
- **Sign-up page** layout (all functions kept; only structure and classes change):
  `<section class="kc-hero kc-rise" aria-labelledby="su-title">` (sheen span) holding: `<span class="kc-live">` (when open: `Signups.Open`; else `Signups.Closed`), the `<h1 class="kc-section-title" id="su-title" dir="auto">` name,
  the start line (`Events.Starts` + `@Html.LocalTime(UtcTime.Iso(ev.StartsUtc))` + `<span class="meta">(yyyy-MM-dd HH:mm UTC)</span>`, **unchanged text**),
  the deadline line with `data-signup-deadline` (`Signups.Deadline` + `LocalTime` + count + cap, unchanged), and when `Model.Open` a `kc-count` tile
  `KcEv.CloseIn` with `<time class="num" dir="ltr" datetime="{UtcTime.Iso(ev.DeadlineUtc)}" data-countdown>` (initial text `--:--:--`; `site.js` fills it).
  Below, in this order: description (`data-signup-description`), organiser note (`<div class="kc-panel kc-ev-note" data-signup-note>` replaces the `notice--info signup-note` box; same text, `dir="auto"`),
  lineup link (`data-signup-lineup-link`) as `kc-btn kc-btn--ghost`, notices (keep `notice notice--error|info`, `role`, `data-signup-notice`), closed notice (`data-signup-closed`),
  "you are in" panel (`<section class="kc-panel kc-panel--gold" data-signup-mine="{id}">`, identical content, copy button `data-signup-edit-link`),
  the form in `<section class="kc-panel">`: `<form class="kc-ev-form" method="post" action="/sign-ups/{code}" novalidate data-signup-form>`: **every field, name, id, `data-` hook and
  the `data-utc-hour` hour grid exactly as the current file** (`hour-grid`, `hour-chip`, `hour-local` classes stay: admin shares them); submit button `<button type="submit" class="kc-btn" data-signup-submit>`; withdraw
  `<button type="submit" class="kc-btn kc-btn--danger" data-signup-withdraw>`. Share panel: link + `_CopyButton` + QR img (`data-signup-qr`, same src, width/height 180) + next link, inside a `<details class="kc-panel kc-fold">` titled `Signups.ShareTitle` (closed on a phone is fine: closed by default).
- **Lineup page**: title, start line (LocalTime + UTC text, unchanged), `Lineup.HowMade`, back link, teams in `<div class="kc-ev-teams">` of
  `<section class="kc-panel" data-lineup-team="{n}">` (keep inner markup and the `Member` helper with `lineup-member`, `lineup-name`, `lineup-reason`, `lineup-list` classes unchanged),
  then the bench: `<details class="kc-panel kc-fold" open>` summary `@L["Lineup.Bench"]` + count chip `Model.Bench.Total`, body `lineup-list` of the page's members, then
  `<partial name="_Pager" model="PagerVm.For(Model.Bench, "bench")" />`; the fold is rendered only when `Model.Bench.Total > 0`. Share panel as a closed `kc-fold`.
- Lists and bounds: teams (bounded by the type's `Teams` x `RowsPerTeam` x `RowSize`, the owner's setting on the event type), bench (SQL page).

- [ ] **Step 1: Failing tests.**
  - `SignupPageMarkupTests.Start_and_deadline_are_local_time_elements` (**Review Focus 1**): create an open event; GET `/sign-ups/{code}`; assert `Regex.Matches(html, "<time[^>]*data-local[^>]*datetime=\"[^\"]+Z\"")` count ≥ 2 (start and deadline), and the text `UTC)` appears, and with `AskAvailability` on the type the page contains 24 `data-utc-hour="` attributes and `class="hour-local"`.
  - `Form_keeps_every_field_and_hook`: for a type with all asks on, the body contains `name="governorId"`, `name="hours"`, `name="troopType"`, `name="troopTier"`, `name="truegold"`, `name="note"`, `data-signup-form`, `data-signup-submit`; after a sign-up with the cookie: `data-signup-mine`, `data-signup-edit-link`, `data-signup-withdraw`.
  - `Open_page_has_a_deadline_countdown_closed_page_does_not`: open → contains `data-countdown`; closed (`SetClosedAsync`) → contains `data-signup-closed`, no `data-signup-form`, no `data-countdown`.
  - `Organiser_note_keeps_its_hook`: update the existing `The_organisers_note_is_drawn_as_the_sites_info_notice` to assert `data-signup-note` inside a `kc-panel kc-ev-note` (and fix whichever class it asserted on, naming it in the commit).
  - `LineupTests.Public_lineup_pages_the_bench`: team type as in Task 1's bench test, 14 signups, `ListPageSize = 3`: published `/sign-ups/{code}/lineup` has `data-lineup-team="1"`, exactly 3 bench `data-lineup-member` rows outside the team sections (assert by counting rows inside the bench fold), a pager link `bench=2`, and `?bench=2` shows the 4th.
  - `Unpublished_lineup_is_404` stays.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SignupPageMarkupTests|FullyQualifiedName~LineupTests|FullyQualifiedName~EventPagesTests"`; expect new tests FAIL.
- [ ] **Step 3:** Implement. Do not rename any form field, cookie, route or anti-forgery call.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Sign-up and lineup pages redesigned; lineup bench paged`.

### Task 7: Bear Hunt report and hunt pages

**Files:**
- Modify: `Kingshot-Utils/Controllers/BearHuntController.cs`, `Kingshot-Utils/Views/BearHunt/Index.cshtml`, `Kingshot-Utils/Views/BearHunt/Hunt.cshtml`,
  `Kingshot-Utils/Views/Shared/_HuntTable.cshtml` (still used by `Views/AdminBearHunt/Index.cshtml`: keep its model and markup working; only restyle classes, see below)
- Create: `Kingshot-Utils/BearHunt/ListSlice.cs` (`internal static class ListSlice { public static Paged<T> Of<T>(IReadOnlyList<T> all, PageRequest page) }`: `new Paged<T>(all.Skip(page.Offset).Take(page.Size).ToList(), page.Page, page.Size, all.Count)`)
- Test: `Kingshot-Utils.Tests/BearHunt/BearHuntPublicPagingTests.cs` (new); existing `BearHuntPagesTests` stay green

**Interfaces:**
- `BearHuntPageVm` becomes
  `(BearHuntReport Report, BearHuntRules Rules, int Window, string? Intro, bool CanManage, Paged<HuntSummary> Hunts, Paged<PlayerAttendance> Attendance, Paged<UnreliablePlayer> Unreliable, Paged<PromotionCandidate> Promotion)`.
  `Index(int? hunts, int? attendance, int? unreliable, int? promotion, CancellationToken ct)`: report from `ReportAsync` (unchanged; its input is bounded by the
  owner's `BearHuntRecentHunts` window, 1–100 in Admin); `size = s.ListPageSize`;
  `Hunts = await bearHunt.HuntsPageAsync(PageRequest.From(hunts, size), ct)` (SQL, all hunts ever, newest first);
  `Attendance/Unreliable/Promotion = ListSlice.Of(report.X, PageRequest.From(param, size))` (*Planner's call*: these three are per-player aggregates over the window's entries,
  so they are cut after the window query; the window is the bound, set by the owner; documented in the PR list table).
  `Top` stays as is (already limited by `BearHuntTopCount`). The trend chart stays (one point per day inside the window).
- `BearHuntHuntVm` becomes `(Hunt Hunt, HuntSummary Summary, Paged<HuntEntry> Entries, string Sort, bool CanManage)`.
  `Hunt(long id, string? sort, int? page, CancellationToken ct)`: `sort` normalised to `damage|rank|row` (anything else → `damage`),
  `HuntPageAsync(id, sort, PageRequest.From(page, size), ct)`; 404 as today.
- **Index layout**: title, intro (`data-bearhunt-intro`), manage link (`data-bearhunt-manage`), empty notice (`data-bearhunt-empty`) when `Report.Hunts.Count == 0 && Hunts.Total == 0`;
  window note (`data-bearhunt-window`); trend in `<section class="kc-panel" data-bearhunt-trend>` (the `_Trend` partial unchanged);
  **Top contributors** `<section class="kc-panel" data-bearhunt-top>` open `<ol>` as today (hooks `data-top`);
  **Unreliable**, **Promotion**, **Attendance** each `<details class="kc-panel kc-fold" data-bearhunt-unreliable|promotion|attendance>` (Unreliable and Promotion open, Attendance closed) with
  the count chip `Paged.Total`, the help text (`BearHunt.UnreliableHelp`, `BearHunt.PromotionHelp`, `BearHunt.AttendanceHelp`) and rows exactly as today (hooks `data-unreliable`, `data-promotion`, `data-attendance` on the rows; the attendance table keeps its `<table class="data-table log-table" data-bearhunt-attendance>`), then `<partial name="_Pager" model="PagerVm.For(Model.X, "unreliable")" />` with params `unreliable`, `promotion`, `attendance`;
  note that a closed fold's body is still in the HTML, which is acceptable here because its rows are one page of an already-computed list;
  **Hunts** `<section id="hunts">` with `<partial name="_HuntTable" model="(Model.Hunts.Items, false)" />` and `_Pager` param `hunts`.
  `_HuntTable` keeps its `(IReadOnlyList<HuntSummary> Hunts, bool Admin)` model so the admin view compiles; `Index` passes `Model.Hunts.Items`. Restyle `_HuntTable` rows only by class: wrap with `kc-panel` instead of `panel panel--flush`.
- **Hunt layout**: back link, h1, local time + trap + note + manage link (`data-bearhunt-manage`) as today; `<div class="kc-ev-stats">` with three `kc-count`
  tiles (Expected, Joined of marked, Total damage with `data-hunt-total`; values as today); a sort bar
  `<nav class="kc-ev-sortbar" aria-label="@L["KcEv.SortBy"]">` with three links `?sort=damage|rank|row` (labels `BearHunt.Damage`, `BearHunt.Rank`, `BearHunt.Row`; `aria-current="true"` on the active one; they drop `page`);
  the results table without `data-sortable` and without the header `<button>`s (columns keep their labels, hooks `data-hunt-results`, `data-hunt-entry`, `data-entries-empty`; cells keep `data-value`); `_Pager` param `page` (it keeps `sort`).
- Lists and bounds: hunts table (SQL page of all hunts), results (SQL page), attendance/unreliable/promotion (window-bounded, sliced), top (`BearHuntTopCount`).

- [ ] **Step 1: Failing tests** (`BearHuntPublicPagingTests`, `EventsEnv`, `ListPageSize = 5`):
  - `Hunts_table_is_paged_over_all_hunts_not_just_the_window`: 12 hunts with window setting 3 → the report window note says 3, the hunts table shows 5 `data-hunt="` rows, pager `hunts=2`; `?hunts=3` shows 2.
  - `Hunt_results_are_paged_and_sorted_on_the_server`: 8 entries; `/bear-hunt/{id}` has 5 `data-hunt-entry=`; `?sort=rank` first row is the lowest rank; `?sort=bogus` equals the default; `?page=2` has 3; the page has no `data-sortable`; `data-hunt-total` equals the sum over **all** entries (not just the page).
  - `Attendance_unreliable_and_promotion_are_sliced`: seed so attendance has 7 players → 5 `data-attendance=` rows, pager `attendance=2`.
  - `Public_page_keeps_every_hook`: the assertions of `BearHuntPagesTests.Public_page_shows_report_sections_and_dash_for_missing` still hold (run it unchanged).
  - `Empty_report_still_shows_the_notice`.
  - `Local_time_on_the_hunt_page`: `/bear-hunt/{id}` contains `<time` with `data-local`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~BearHuntPublicPagingTests|FullyQualifiedName~BearHuntPagesTests"`; expect new tests FAIL.
- [ ] **Step 3:** Implement. Ensure `Views/AdminBearHunt/*` still builds and `BearHuntPagesTests.Admin_pages_are_owner_only` and the other Admin tests pass untouched.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Bear Hunt: paged hunts and results, folded report lists`.

### Task 8: Delete the old CSS and tidy

**Files:**
- Modify: `Kingshot-Utils/wwwroot/css/site.css`
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (existing tests), `Kingshot-Utils.Tests/Events/EventCssCleanupTests.cs` (new)

- [ ] **Step 1: Find what is dead.** For each selector below, grep `Kingshot-Utils/Views`, `Kingshot-Utils/wwwroot/js/site.js` and
  `Kingshot-Utils/ViewComponents` for the class name; delete the CSS rule only when **no file** uses it:
  `.game-calendar`, `.calendar-reset`, `.calendar-countdown`, `.event-list`, `.event-item`, `.event-name`, `.event-when`, `.event-time`,
  `.event-time-label`, `.signup-next-list`, `.signup-note`, `.signup-mine`, `.signup-share`, `.signup-withdraw`, `.signup-form`, `.removal-field` (check: other batches' pages still use it, so likely KEEP),
  `.lineup-teams`, `.lineup-team`. **Keep** (used by `Views/AdminEvents/*`): `.hour-grid`, `.hour-chip`, `.hour-local`, `.signup-hours`, `.signup-qr`, `.lineup-list`, `.lineup-member`, `.lineup-name`, `.lineup-reason`, `.lineup-move`.
  Record the deleted selector list in the commit message.
- [ ] **Step 2: Failing test** `EventCssCleanupTests.No_unused_event_classes_remain`: read `site.css` (same `RepoRoot` helper `SiteCssTests` uses), for each deleted selector name assert it is absent, and that the batch block exists once with both markers and is the last block (`css.LastIndexOf("/* ==== end kc batch 5 ====")` is after every other `/* ==== kc batch` marker or no other batch markers follow it unless they were merged later; assert only that both markers exist exactly once and the start precedes the end). Run; expect FAIL before deletion.
- [ ] **Step 3:** Delete; run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~EventCssCleanupTests|FullyQualifiedName~EventPagesTests|FullyQualifiedName~LineupTests"`; expect PASS.
- [ ] **Step 4:** Commit `Remove event CSS no page uses`.

### Task 9: Cross-page pins, screenshots and PR

**Files:**
- Test: `Kingshot-Utils.Tests/Events/EventsTabTests.cs` (new)
- Output: `.superpowers/shots/batch-5/` (git-ignored)

- [ ] **Step 1: Failing tests** `EventsTabTests`:
  - `Every_events_page_marks_the_events_tab`: `/events`, `/sign-ups`, `/bear-hunt` each contain `data-tab="events"` with `aria-current="page"` (batch 1's `TabFor` already maps them; this pins it).
  - `No_events_page_lists_without_a_bound`: with `ListPageSize = 5` and 12 upcoming events, 12 past events, 12 hunts each (Total 12, rows ≤ 5 on the first page) for `/sign-ups`, `/sign-ups?open=past`, `/bear-hunt`: count of row hooks (`data-signup-event=`, `data-past-row=`, `data-hunt=`) is ≤ 5 on each.
  - `Arabic_pages_are_rtl`: `/events`, `/sign-ups`, `/sign-ups/{code}`, `/bear-hunt` with the `ar` culture cookie contain `dir="rtl"`.
  - `Local_times_everywhere`: `/sign-ups`, `/sign-ups/{code}`, `/sign-ups/{code}/lineup`, `/bear-hunt/{id}`, `/events/1241` (fake MightPulse events) each contain `data-local`.
  - `Gates_hold`: sign-ups off → `/sign-ups` 404; Bear Hunt off → `/bear-hunt` 404 and the hub drops its tile (existing tests assert the first two; add the tile case only if not already in `EventHubTests`).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~EventsTabTests`; fix anything the pins reveal; expect PASS.
- [ ] **Step 3: Screenshots.** Create `.superpowers/shots/batch-5/`. Run the app:
  `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`
  and with Playwright capture, at 390x844 and 1280x900, for English and Arabic (language switch posts `/language`; or set the
  culture cookie the way `LanguageController` does), these pages: `/events`, `/sign-ups`, `/sign-ups?open=past`, `/bear-hunt`.
  File names `<page>-<w>-<lang>.png`. Pages needing an event, hunt or kingdom data the dev database does not have
  (`/sign-ups/{code}`, `/sign-ups/{code}/lineup`, `/bear-hunt/{id}`, `/events/{kid}`, which calls the live API) are **listed for the
  owner to check** in the PR body, with the rows that need creating (an open event, a team event with a published lineup and
  more bench players than one page, a hunt with results). Look at every screenshot: fix clipped Arabic, low contrast, targets under 44px, missing focus ring.
- [ ] **Step 4:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 5:** Push and open the PR against the batch 1b branch (do not merge). Body: what changed, screenshots, the old-to-new function
  table above (ticked), **"Lists and how each is bounded"** (calendar: `EventCalendarDays` window + SQL cap 30; sign-ups upcoming: SQL page
  `ListPageSize`; past events: SQL page, loaded only when opened; lineup teams: bounded by the event type's teams x rows x row size; bench: SQL page;
  kingdom events: one API payload, folded; Bear Hunt hunts: SQL page over all hunts; hunt results: SQL page; attendance / unreliable / promotion:
  window-bounded (`BearHuntRecentHunts` 1–100), sliced; top: `BearHuntTopCount`), the pages left for the owner to check, and "Home still renders the calendar
  until batch 2 removes its call; Home/Index.cshtml is untouched here".

---

## Planner's calls (recorded, change on owner request)

- *Planner's call*: `/events` becomes the hub (no redirect to the home kingdom); the kingdom's in-game events stay at
  `/events/{kid}` and are one tap from the hub. The hub makes no API call, so opening the Events tab costs no MightPulse quota.
- *Planner's call*: Bear Hunt per-player lists (attendance, unreliable, promotion) are paged after the window query, not in SQL,
  because they are aggregates over the owner's window (max 100 hunts); the hunts table and hunt results, which grow forever, are SQL-paged.
- *Planner's call*: the Bear Hunt results table sorts on the server (damage, rank, row) instead of client-side, since a client sort of one page of many would mislead.
- *Planner's call*: Home/Index.cshtml is not edited here (batch 2 owns it); the redesigned component works there until its call is removed.
- *Planner's call*: the lineup page's team grid is bounded by the event type's own configuration; only the bench can grow, so only the bench is paged.

## Owner questions

None blocking.
