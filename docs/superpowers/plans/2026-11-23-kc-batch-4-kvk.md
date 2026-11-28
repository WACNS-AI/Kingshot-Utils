# Kingdom Command, Batch 4: KvK pages — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Redesign `/kvk` (kingdom form), `/kvk/{kid}` (the matchup board and its empty state) and `/kvk/matchups`
(the season's pairings) in the Kingdom Command look, keep every current function, and make the pairings list a
database-paged list that obeys spec 6.7.

**Architecture:** The three views are rebuilt from `kc-` components (hero, split bar, countdown, feed row, fold, pager).
Page logic stays in `KvkService` / `KvkController`. The one structural change is the pairings list: the season's
pairings arrive from MightPulse as one JSON document (up to ~1,300 rows, stored in `stored_resources` under the key
`kvkmatchups`). Today every page view slices that whole list in C# with a hard-coded 50. A new projection table
`kvk_matchups` holds one row per kingdom; it is refreshed from the document whenever the document's data time changes,
and the page reads it with `LIMIT @Size OFFSET @Offset` plus `COUNT(*)`. The page size is `SiteSettings.ListPageSize`.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper over MySQL, vanilla CSS, xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 6.2, 6.5, 6.7, 8; Appendix A "4").

## Global Constraints

- Worktree: `.claude/worktrees/kc-kvk`, branch `feature/kc-kvk`. It stacks on batch 1b (`feature/kc-paging`).
  **Batch 1b builds `Kingshot_Utils.Paging.PageRequest`, `Paged<T>`, `PagerVm`, `Views/Shared/_Pager.cshtml`,
  `SiteSettings.ListPageSize` and the `kc-fold` CSS. This batch only consumes them** (it never edits them). Before
  Task 1, check `Kingshot-Utils/Paging/PageRequest.cs` exists; if not, rebase on batch 1b's branch first (Task 0).
- One PR for this batch; **never merge** (merging deploys). One new migration (Task 1); say so in the PR, because a
  migration chains with batch 1b's if that adds one.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`
  while iterating; the full suite once at the end, in the background.
- Everything configurable: no hard-coded page size (the old `KvkMatchupsVm.PageSize = 50` is deleted).
- CSS goes in `Kingshot-Utils/wwwroot/css/site.css` inside ONE block at the very end of the file:
  `/* ==== kc batch 4: kvk ==== */ ... /* ==== end kc batch 4 ==== */`. Use tokens only (no raw colours; a test
  enforces it). Delete the old KvK CSS (Task 6). No new JS at all.
- Strings go in `Resources/SharedResource.resx` and `SharedResource.ar.resx`, each inside one block placed just before
  `</root>`: `<!-- kc batch 4 -->` ... `<!-- end kc batch 4 -->`. Arabic is real Arabic, not placeholders.
- Quality bar (spec 8): 390px and desktop, English and Arabic (RTL), AA contrast, targets at least 44px, visible focus,
  reduced motion (only `kc-rise` is used; it is already covered by the global reduced-motion rule).
- Honesty: every number and countdown shown is real data; the empty state says only what is known. Data-age lines
  (`_DataStatus`) stay on every data block. "Unofficial fan tool" footer is the layout's job; do not touch it.
- Never auto-pause a source; never merge.
- Markup hooks existing tests rely on stay exactly (listed per task): `data-block="scores"`, `data-block="head-to-head"`,
  `data-prep-day="N"` (5 on a full page; no other attribute may start with `data-prep-day="`), `data-outcome`,
  `data-status`, `data-h2h="<key>"` (6 on a full page), `data-kvk-verdict`, `kvk-verdict-lead--ahead|behind|level`,
  `data-kvk-none`, `data-state="scores-not-published"`, `data-problem`, `<meta name="retry-after">`,
  `action="/kvk/go"`, `data-validation="KingdomGo"`, `<li class="..." data-prep-day="N" ...>` attribute order
  (class first, then `data-prep-day`), `prep-day--live`, `prep-day--win`.

## Review Focus

1. **Visitor on a kingdom with no KvK** (live today for kingdom 2585): a designed, honest empty state, HTTP 404 kept,
   no data-problem box, no "Check the ID" text. Pinned in Task 4.
2. **Big season list**: `/kvk/matchups` never reads or enumerates more than one page of rows; page size comes from the
   setting; a page number past the end shows the last page, not an empty one. Pinned in Tasks 1 and 5.
3. **Owner hid `kvk.matchups`**: no link to the pairings page appears anywhere on the KvK pages. Pinned in Task 4/5.
4. **Arabic**: names, mono scores and the split bar stay LTR where numbers are, everything else mirrors; page title and
   hero read right. Pinned in Task 4 (markup) and Task 7 (screenshots).
5. **A prep day in progress**: tinted gold not won/lost, no result word, 5-minute refresh meta kept. Pinned by the
   existing tests that stay green.
6. **First view after deploy** (table empty, stored document present): the first `/kvk/matchups` view fills the table
   and shows rows. Pinned in Task 1.

---

### Task 0: Base check

- [ ] **Step 1:** In the worktree, run `git log --oneline -3` and `ls Kingshot-Utils/Paging`. If `PageRequest.cs`,
  `Paged.cs`, `PagerVm.cs` are missing, run `git fetch origin && git rebase origin/feature/kc-paging` (batch 1b's
  branch; if it is not pushed yet, stop and report: this batch cannot compile without it).
- [ ] **Step 2:** Confirm `SiteSettings.ListPageSize` exists (`grep -n ListPageSize Kingshot-Utils/Settings/SiteSettings.cs`)
  and that `Views/Shared/_Pager.cshtml` exists. Open `Views/AdminStyleGuide/Index.cshtml` and find the `kc-fold` and
  `_Pager` samples: **copy their exact inner markup** in Tasks 4 and 5 (the plan shows the outer structure only).
- [ ] **Step 3:** No commit.

### Task 1: The pairings table and its store

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0039_kvk_matchups.sql` (use the next free number; the latest on `main` is
  `0038`; if batch 1b added one, take the one after it)
- Create: `Kingshot-Utils/Features/Kvk/KvkMatchupIndex.cs`
- Modify: `Kingshot-Utils/Program.cs` (one line, next to `AddScoped<...KvkService>()`)
- Test: `Kingshot-Utils.Tests/Features/KvkMatchupIndexTests.cs` (new)

**Interfaces:**
- Consumes (batch 1b): `Kingshot_Utils.Paging.PageRequest(int Page, int Size)` with `Offset`;
  `Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)` with `Pages`; `IMySqlDb`
  (`ExecuteScalarAsync<T>`, `QueryAsync<T>`, `InTransactionAsync`); `KvkMatchupsDto` / `KvkMatchupDto`
  (`Kingdom`, `KingdomName`, `Opponent`, `OpponentName`, `Season`, `Stage`).
- Produces (exact):
  ```csharp
  public sealed record KvkSeasonFacts(int? Season, string? Stage, long Pairings);

  public sealed class KvkMatchupIndex(IMySqlDb db)   // registered as a singleton
  {
      public const string PageSql =
          "SELECT kid AS Kid, name AS Name, opponent_kid AS OpponentKid, opponent_name AS OpponentName "
          + "FROM kvk_matchups ORDER BY kid LIMIT @Size OFFSET @Offset";
      public const string PageForKingdomSql =
          "SELECT kid AS Kid, name AS Name, opponent_kid AS OpponentKid, opponent_name AS OpponentName "
          + "FROM kvk_matchups WHERE kid = @Kid OR opponent_kid = @Kid ORDER BY kid LIMIT @Size OFFSET @Offset";
      public const string CountSql = "SELECT COUNT(*) FROM kvk_matchups";
      public const string CountForKingdomSql = "SELECT COUNT(*) FROM kvk_matchups WHERE kid = @Kid OR opponent_kid = @Kid";

      /// <summary>Replaces the table with the document's rows when <paramref name="dataTime"/> differs from what the table holds. True when it did.</summary>
      public Task<bool> SyncAsync(KvkMatchupsDto dto, DateTimeOffset dataTime, CancellationToken ct);
      /// <summary>One page, SQL-bounded. A page past the end returns the last page. Total is the row count (of the filter when given).</summary>
      public Task<Paged<KvkMatchupRowVm>> PageAsync(PageRequest request, int? kingdom, CancellationToken ct);
      /// <summary>The pairing a kingdom is in (either side), or null.</summary>
      public Task<KvkMatchupRowVm?> FindAsync(int kingdom, CancellationToken ct);
      /// <summary>Season, stage and row count; null when the table is empty.</summary>
      public Task<KvkSeasonFacts?> FactsAsync(CancellationToken ct);
  }
  ```
  `KvkMatchupRowVm(int Kid, string? Name, int? OpponentKid, string? OpponentName)` already exists in
  `KvkViewModels.cs` and is reused unchanged.

Migration (exact):
```sql
CREATE TABLE kvk_matchups (
    kid INT NOT NULL PRIMARY KEY,
    name VARCHAR(120) NULL,
    opponent_kid INT NULL,
    opponent_name VARCHAR(120) NULL,
    season INT NULL,
    stage VARCHAR(40) NULL,
    data_time DATETIME(6) NOT NULL,
    KEY ix_kvk_matchups_opponent (opponent_kid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Behaviour notes for `SyncAsync`:
- Keep a `SemaphoreSlim(1,1)` and a private `DateTimeOffset? _syncedFor`. If `_syncedFor == dataTime` return false
  without touching the database. Otherwise read `SELECT MAX(data_time) FROM kvk_matchups` (UTC); if it equals
  `dataTime` (compare to the microsecond via `DateTime` ticks rounded to 10 ticks) set `_syncedFor` and return false.
  Otherwise replace inside `db.InTransactionAsync`: `DELETE FROM kvk_matchups`, then insert the rows with Dapper
  (`conn.ExecuteAsync(new CommandDefinition(insertSql, rows, tx, cancellationToken: ct))`, parameters
  `@Kid,@Name,@OpponentKid,@OpponentName,@Season,@Stage,@DataTime`). Rows: `dto.Matchups` where `Kingdom is > 0`,
  one per kingdom (`GroupBy` kid, first wins), names cut to 120 characters, opponent null unless `Opponent is > 0`,
  season/stage from the document. Set `_syncedFor` and return true.
- `PageAsync` runs the count first, clamps the page to `1..max(1, ceil(total/size))`, then runs one bounded page query.
  `kingdom == null` uses the unfiltered pair of constants; otherwise the filtered pair with `new { Kid, Size, Offset }`.

- [ ] **Step 1: Failing tests** (`KvkMatchupIndexTests`, `IClassFixture<SiteFactory>`; get the index with
  `f.Services.GetRequiredService<KvkMatchupIndex>()`; build a dto of 120 pairings with `Enumerable.Range`):
  - `Sync_fills_the_table_and_page_returns_only_one_page`: `SyncAsync(dto120, t)` is true; `PageAsync(PageRequest.From(2, 25), null)`
    gives `Items.Count == 25`, `Total == 120`, `Items[0].Kid == 26`, `Pages == 5`.
  - `Query_text_is_bounded`: `Assert.Contains("LIMIT @Size OFFSET @Offset", KvkMatchupIndex.PageSql)` and the same for
    `PageForKingdomSql`; `Assert.DoesNotContain("SELECT *", ...)`.
  - `A_page_past_the_end_returns_the_last_page`: `PageRequest.From(999, 25)` → `Page == 5`, 20 items.
  - `Size_is_respected_for_a_tiny_page`: `PageRequest.From(1, 5)` → 5 items.
  - `Filter_matches_either_side`: pairing (1,118): `PageAsync(.., 118)` contains kid 1; `Total` counts only matches.
  - `Same_data_time_does_not_resync_and_a_new_one_replaces`: second `SyncAsync` same time → false; with a dto of 10 rows
    and a later time → true and `FactsAsync().Pairings == 10`.
  - `Facts_are_null_when_empty_and_carry_season_and_stage`: fresh DB → null; after sync → `Season == 23`, `Stage == "resurrection"` (fixture `kvk_matchups.json`).
  - `Find_returns_the_pairing_of_either_side_or_null`.
  - `A_bye_row_has_a_null_opponent` (fixture row kid 10).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~KvkMatchupIndexTests`; expect FAIL (does not compile).
- [ ] **Step 3:** Add the migration, the class, and `builder.Services.AddSingleton<Kingshot_Utils.Features.Kvk.KvkMatchupIndex>();`.
- [ ] **Step 4:** Re-run the filter, plus `FullyQualifiedName~MigrationRunnerTests`; expect PASS.
- [ ] **Step 5:** Commit `KvK pairings table with a SQL-paged store`.

### Task 2: View models and service

**Files:**
- Modify: `Kingshot-Utils/Features/Kvk/KvkViewModels.cs`, `Kingshot-Utils/Features/Kvk/KvkService.cs`
- Test: `Kingshot-Utils.Tests/Features/KvkServiceTests.cs` (replace the old matchups test; add the new ones)

**Interfaces:**
- Produces (exact), in `KvkViewModels.cs`:
  ```csharp
  /// <summary>The prep day a countdown points at: the live day's end, else the next day's start.</summary>
  public sealed record KvkCountdownVm(int Day, string Numeral, bool Live, string Iso);

  public sealed record KvkSeasonVm(int? Season, string? Stage);
  public sealed record KvkMatchupsPageResult(PageResult<KvkSeasonVm> Season, Paged<KvkMatchupRowVm> Rows);
  /// <summary>What the empty state may say: the season's size and whether the kingdom is in the draw.</summary>
  public sealed record KvkEmptyFacts(int? Season, string? Stage, long Pairings, bool KingdomInDraw);

  public sealed record KvkPageVm(int? Kid, PageResult<KvkVm>? Page, string? GoValue, bool GoInvalid, KvkEmptyFacts? Empty = null);
  public sealed record KvkMatchupsViewVm(KvkMatchupsPageResult Data, string? FilterValue, bool FilterInvalid, int? FilterKid, int? HomeKid);
  ```
  `KvkVm` gains `public KvkCountdownVm? Countdown { get; }` computed from `Days` (days are already sorted by day):
  the first day with `Status == InProgress` and a non-null `EndIso` → `new(day.Day, day.Numeral, true, day.EndIso)`;
  else the first day with `Status == Soon` and a non-null `BeginIso` → `(…, false, BeginIso)`; else null.
  **Delete** `KvkMatchupsPageVm`, the old `KvkMatchupsVm` (with `PageSize` and `Slice`) and the old `KvkMatchupsViewVm`.
- Produces in `KvkService`: constructor becomes
  `KvkService(IMightPulseClient client, KvkMatchupIndex? index = null, ILogger<KvkService>? log = null)`;
  ```csharp
  public async Task<KvkMatchupsPageResult> GetMatchupsPageAsync(PageRequest request, int? filterKid, CancellationToken ct)
  public async Task<KvkEmptyFacts?> EmptyFactsAsync(int kid, CancellationToken ct)
  ```
  `GetMatchupsPageAsync`: `var r = await client.GetKvkMatchupsAsync(ct: ct);` → `PageResult.From(r, d => new KvkSeasonVm(d.Season, d.Stage))`
  for the freshness; when `r.Status == Ok && r.Value is not null` call `index.SyncAsync(r.Value, r.DataTime ?? DateTimeOffset.UtcNow, ct)`
  then `index.PageAsync(request, filterKid, ct)`; otherwise rows are `new Paged<KvkMatchupRowVm>([], 1, request.Size, 0)`.
  Throws `InvalidOperationException` when `index` is null. `GetAsync` is unchanged. Old `GetMatchupsAsync` is deleted.
  `EmptyFactsAsync`: `facts = await index.FactsAsync(ct)`; null → null; else
  `new KvkEmptyFacts(facts.Season, facts.Stage, facts.Pairings, await index.FindAsync(kid, ct) is not null)`.
  It reads the table only, never the API (the empty state must not spend a call). A database exception (not
  cancellation) is logged at warning with `log` and returns null: the empty state then shows without season facts.

- [ ] **Step 1: Failing tests** in `KvkServiceTests`:
  - `Countdown_points_at_the_live_days_end` (days: 1 Ended, 2 In Progress with `EndTs`, 3 Upcoming with `BeginTs`) →
    `Live == true`, `Day == 2`, `Iso` equals `UtcTime.Iso(endTs)`.
  - `Countdown_points_at_the_next_days_start_when_none_is_live` → `Live == false`, first Soon day.
  - `Countdown_is_null_when_every_day_ended` and `..._when_days_have_no_times`.
  - `Matchups_page_is_bounded_and_filtered` (needs DB: `using var f = new SiteFactory()`; build
    `new KvkService(fake, f.Services.GetRequiredService<KvkMatchupIndex>())`; fixture `kvk_matchups.json`):
    `PageRequest.From(1, 10)` → `Rows.Items.Count == 10`, `Rows.Total > 10`, `Season.Model!.Season == 23`;
    filter 118 → every item has `Kid == 118 || OpponentKid == 118`.
  - `Matchups_page_with_a_failing_call_has_no_rows_and_keeps_the_status` (`fake.KvkMatchups.Returns(MightPulseStatus.Unavailable)`).
  - `Empty_facts_know_whether_the_kingdom_is_in_the_draw`: after a matchups page call, `EmptyFactsAsync(1)` →
    `KingdomInDraw == true`; for a kid absent from the fixture → false; before any sync → null.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~KvkServiceTests`; expect FAIL.
- [ ] **Step 3:** Implement. Remove the old `Matchups_are_mapped_sorted_and_paged_with_a_kingdom_filter` test (replaced above).
- [ ] **Step 4:** Re-run the filter; expect PASS.
- [ ] **Step 5:** Commit `KvK service: SQL-paged matchups, empty-state facts, countdown target`.

### Task 3: Strings (en and ar)

**Files:** Modify `Kingshot-Utils/Resources/SharedResource.resx`, `SharedResource.ar.resx`.
Test: `Kingshot-Utils.Tests/Localization/` existing key-parity test (find with `grep -rln "ar.resx\|SharedResource.ar" Kingshot-Utils.Tests`) must pass.

- [ ] **Step 1:** Add this block before `</root>` in both files (English in `.resx`, Arabic in `.ar.resx`), keeping the
  `<data name="…" xml:space="preserve"><value>…</value></data>` form used by the file:

| Key | English | Arabic |
|---|---|---|
| `Kvk.Pick.Title` | Which kingdom's KvK? | حرب الممالك لأي مملكة؟ |
| `Kvk.Live` | Live now | مباشر الآن |
| `Kvk.HomeChip` | Your kingdom | مملكتك |
| `Kvk.Countdown.EndsIn` | Day {0} ends in | ينتهي اليوم {0} بعد |
| `Kvk.Countdown.StartsIn` | Day {0} starts in | يبدأ اليوم {0} بعد |
| `Kvk.Result.win` | Won | فوز |
| `Kvk.Result.loss` | Lost | خسارة |
| `Kvk.Result.tie` | Tied | تعادل |
| `Kvk.H2h.Count` | {0} stats | {0} إحصاءات |
| `Kvk.Empty.Title` | No KvK on record for Kingdom {0} this season | لا توجد حرب ممالك مسجلة للمملكة {0} هذا الموسم |
| `Kvk.Empty.Body` | It may not be in a KvK yet, or the kingdom number may be wrong. Try another kingdom, or look through this season's pairings. | ربما لم تدخل المملكة حرب ممالك بعد، أو أن رقمها غير صحيح. جرّب مملكة أخرى أو تصفّح مواجهات هذا الموسم. |
| `Kvk.Empty.NotDrawn` | Season {0} has {1} pairings, and Kingdom {2} is not in any of them. | في الموسم {0} توجد {1} مواجهة، والمملكة {2} ليست في أي منها. |
| `Kvk.Empty.TileKingdom` | Open Kingdom {0} | افتح المملكة {0} |
| `Kvk.Empty.TileAll` | All matchups | كل المواجهات |
| `Kvk.FilterClear` | Show all pairings | عرض كل المواجهات |
| `Kvk.NoMatchupsFor` | Kingdom {0} is not in any pairing this season. | المملكة {0} ليست في أي مواجهة هذا الموسم. |
| `Kvk.Pair.Open` | Open the KvK of Kingdom {0} | افتح حرب الممالك للمملكة {0} |

  Existing keys reused unchanged: `Kvk.Title`, `Kvk.Lede`, `Kvk.GoTitle`, `Kvk.AllMatchups`, `Kvk.TryAnother`,
  `Kvk.Season`, `Kvk.Stage.*`, `Kvk.Matchup`, `Kvk.Versus`, `Kvk.Bye`, `Kvk.ByeNote`, `Kvk.SplitLabel`,
  `Kvk.ScoresUpdated`, `Kvk.PrepDays`, `Kvk.DayN`, `Kvk.Day.*`, `Kvk.ScoresNotPublished`, `Kvk.HeadToHead`,
  `Kvk.HeadToHeadHelp`, `Kvk.H2h.*`, `Kvk.MatchupsTitle`, `Kvk.MatchupsLede`, `Kvk.FilterLabel`, `Kvk.FilterSubmit`,
  `Kvk.NoMatchups`, `Kvk.PairingCount`, `Kvk.Tally`, `Kvk.Ahead`, `Kvk.Behind`, `Kvk.Level`, `Kvk.NoMatchup`,
  `Players.KingdomLink`, `Nav.Events`, `Kingdoms.GoLabel`, `Kingdoms.GoSubmit`, `Validation.KingdomGo`.
  `Kvk.Opponent` and `Kvk.Outcome.*` become unused by views; leave them (harmless).
- [ ] **Step 2:** Run the localization parity test and `--filter FullyQualifiedName~Localization`; expect PASS.
- [ ] **Step 3:** Commit `KvK strings, en and ar`.

### Task 4: The kingdom board, its empty state and the kingdom form

**Files:**
- Modify: `Kingshot-Utils/Controllers/KvkController.cs` (Index/Go/Details), `Kingshot-Utils/Views/Kvk/Index.cshtml`,
  `Views/Kvk/_Matchup.cshtml`, `Views/Kvk/_HeadToHead.cshtml`
- Create: `Kingshot-Utils/Views/Kvk/_KvkGo.cshtml`
- Test: `Kingshot-Utils.Tests/Features/KvkRedesignTests.cs` (new); `KvkEventsPagesTests`, `UxPassTests` must stay green unchanged.

**Interfaces:**
- Consumes: `KvkPageVm`, `KvkVm.Countdown`, `KvkEmptyFacts` (Task 2); `IAccessService.GateAsync("kvk.matchups", ct)` →
  `FeatureGate.Hidden` hides the pairings links (inject with `@inject Kingshot_Utils.Access.IAccessService Access` at
  the top of `Index.cshtml`, as `Views/Home/Index.cshtml` does); the kc- classes from `site.css` and Task 6's block.
- Controller change: `Details` keeps its 404 on `NotFound`, and when `page.Status == MightPulseStatus.NotFound`
  also does `var empty = await kvk.EmptyFactsAsync(kid, ct);` and returns
  `View(nameof(Index), new KvkPageVm(kid, page, null, false, empty))`. `Index` and `Go` are unchanged.
- `_KvkGo.cshtml`: `@model KingdomGoFormVm` (existing record `(Action, TitleKey, Value, Invalid)`), renders
  ```razor
  <form class="kvk-go" method="get" action="@Model.Action" role="search" novalidate>
      <label class="form-label" for="kvk-go-kid">@L["Kingdoms.GoLabel"]</label>
      <div class="kvk-go-row">
          <input class="form-control num@(Model.Invalid ? " is-invalid" : "")" id="kvk-go-kid" name="kid" type="text"
                 inputmode="numeric" autocomplete="off" spellcheck="false" dir="ltr" maxlength="12"
                 value="@Model.Value" aria-describedby="@(Model.Invalid ? "kvk-go-error" : null)"
                 aria-invalid="@(Model.Invalid ? "true" : null)" />
          <button type="submit" class="kc-btn">@L["Kingdoms.GoSubmit"]</button>
      </div>
      @if (Model.Invalid)
      {
          <p class="field-error" id="kvk-go-error" data-validation="KingdomGo">@L["Validation.KingdomGo"]</p>
      }
  </form>
  ```

**Layouts** (the implementer writes the Razor from these; every hook in Global Constraints stays):

*Form page (`data is null`)*: `<h1 class="page-title">@L["Kvk.Title"]</h1>`, then
`<section class="kc-hero kvk-hero kc-rise" aria-labelledby="kvk-pick-title">` with `<span class="kc-sheen" aria-hidden="true">`,
`<span class="kc-chip">@L["Kvk.Title"]</span>`, `<h2 id="kvk-pick-title" class="kvk-hero-title">@L["Kvk.Pick.Title"]</h2>`,
`<p class="kc-feed-meta">@L["Kvk.Lede"]</p>` and `<partial name="_KvkGo" model='new KingdomGoFormVm("/kvk/go", "Kvk.GoTitle", Model.GoValue, Model.GoInvalid)' />`.
Below it, only when the pairings gate is not Hidden, one `kc-feed-row` link `/kvk/matchups` (icon `kc-feed-icon--info`,
title `Kvk.AllMatchups`).

*Empty state (`k is null && NotFound && Kid is set`)* — replaces the old `notice`:
```razor
<h1 class="page-title">@L["Kvk.Title"]</h1>
<section class="kc-panel kvk-empty kc-rise" data-kvk-none role="status" aria-labelledby="kvk-empty-title">
    <span class="kc-feed-icon kc-feed-icon--info kvk-empty-icon" aria-hidden="true"> (crossed-swords stroke SVG, 24px) </span>
    <h2 id="kvk-empty-title" class="kvk-empty-title">@L["Kvk.Empty.Title", kid]</h2>
    <p class="kvk-empty-body">@L["Kvk.Empty.Body"]</p>
    @if (Model.Empty is { } e && e.Season is { } s && !e.KingdomInDraw)
    {
        <p class="kvk-empty-fact" data-kvk-draw>@L["Kvk.Empty.NotDrawn", s, e.Pairings.ToString("N0", NumberHtmlExtensions.DisplayFormat()), kid]</p>
    }
    <partial name="_KvkGo" model='new KingdomGoFormVm("/kvk/go", "Kvk.GoTitle", null, false)' />
</section>
<div class="kc-tiles kvk-empty-tiles">  @* up to three kc-tile links, each with a kc-tile-icon *@
    /kingdoms/{kid}  label Kvk.Empty.TileKingdom  (icon --gold)
    /kvk/matchups    label Kvk.Empty.TileAll      (icon --crimson; omitted when the gate is Hidden)
    /events          label Nav.Events             (icon --sage)
</div>
```
The season fact is shown only when the table knows the season and the kingdom is not in it; when the table is empty
(`Model.Empty is null`) the panel still stands without it. No countdown, no invented text. Other non-Ok statuses keep
`<partial name="_ApiProblem" model="data.Status" />` plus the two links, as today.

*Board (`k` set)*, order: `<h1 class="page-title">`, `<partial name="_DataStatus" model="data.DataStatus" />`,
`_Matchup`, prep days, `_HeadToHead`, the pairings link (a `kc-feed-row` to `/kvk/matchups`, hidden with the gate).
Remove the old season `<p class="kvk-season">`; season and stage become chips in the hero.

`_Matchup.cshtml` (hero): `<section class="kc-hero kvk-hero kc-rise" data-block="scores" aria-labelledby="matchup-title">` containing
1. `<span class="kc-sheen" aria-hidden="true"></span>`
2. `<div class="kvk-hero-top">`: `<span class="kc-chip">` season (`Kvk.Season`), `<span class="kc-chip">` stage (the existing `StageLabel` logic; move it into a `@functions` in this partial), and `<span class="kc-live">@L["Kvk.Live"]</span>` when `Model.HasInProgressDay`.
3. `<h2 id="matchup-title" class="visually-hidden">@L["Kvk.Matchup"]</h2>` and the same `kvk-sides` / `kvk-side` / `kvk-side-name` / `kvk-side-score` / `kvk-vs` structure as today (home side data-side="home", opponent `data-side="opponent"` or the bye side `data-side="bye"`), scores printed with `Html.CompactNumber`, mono and LTR via CSS.
4. Bye: `<p class="kvk-note">@L["Kvk.ByeNote"]</p>`. Scores available: the verdict line (`<p class="kvk-verdict" data-kvk-verdict>` with the same tally and lead spans and `kvk-verdict-lead--ahead|behind|level`), then
   `<div class="kc-split" style="--kc-split: @(W(share))%" role="img" aria-label="@L["Kvk.SplitLabel", ...]"><span class="kc-split-us"></span><span class="kc-split-them"></span></div>`, then when `Model.Countdown is { } c`:
   `<div class="kc-count kvk-countdown"><span class="kc-count-label">@L[c.Live ? "Kvk.Countdown.EndsIn" : "Kvk.Countdown.StartsIn", c.Numeral]</span><span class="kc-count-value"><time data-countdown datetime="@c.Iso">--:--:--</time></span></div>`, then the "Scores updated" local-time line (unchanged logic).
5. Scores not published: unchanged `<p class="kvk-note" data-state="scores-not-published">`; other statuses: `_ApiProblem`.

Prep days (inside `_Matchup`, after the hero's closing tag, only when `ScoresAvailable && Days.Count > 0`): a
`<section class="kvk-prep" aria-labelledby="prep-title">` with `<h3 id="prep-title" class="kc-section-title">@L["Kvk.PrepDays"]</h3>`
and `<ol class="kvk-days">`. Each `<li class="prep-day prep-day--@outcome@(live ? " prep-day--live" : "") kc-rise" data-prep-day="@d.Day" data-outcome="@outcome" data-status="@status" style="--kc-delay: @((i % 5) * 60)ms">` holds:
`<span class="prep-badge" role="img" aria-label="@L["Kvk.DayN", d.Day]">@d.Numeral</span>` and
`<div class="prep-body">` with `<div class="prep-head"><span class="prep-status">@L[StatusKey]</span>` +
(`<span class="prep-result prep-result--@outcome">@L["Kvk.Result." + outcome]</span>` only when `Outcome != None`) +
(`<span class="kc-live" aria-hidden="true"></span>` when live) `</div>`,
`<div class="prep-scores">` the two `prep-score` spans exactly as today (home first, `prep-score--lead` on the winner),
the mini bar `<div class="kc-split kvk-day-split" style="--kc-split: @(W(dayShare))%" aria-hidden="true">…</div>` when a share exists, and the
`prep-when meta` local-time range as today. Only an Ended day with a result shows the result word (a live day never does).

`_HeadToHead.cshtml`: wrap in the 1b fold, **open**:
```razor
<details class="kc-panel kc-fold" data-block="head-to-head" open>
    <summary class="kc-fold-head"> title "@L["Kvk.HeadToHead"]" + count chip "@L["Kvk.H2h.Count", Model.HeadToHead.Count]" + chevron </summary>
    <div class="kc-fold-body"> help line, names row, the six h2h rows exactly as today </div>
</details>
```
(copy the inner summary markup from the style guide's fold sample). *Planner's call:* it starts open because the two
kingdom reads behind it are single-key reads of stored copies, not a heavy query; the spec's "must not run its query
until opened" applies to heavy sections only. Keep `h2h-*` class names; their styling is rewritten in Task 6.

- [ ] **Step 1: Failing tests** (`KvkRedesignTests`, same `FactoryWith`/`GetAsync` helpers as `KvkEventsPagesTests`; copy them):
  - `Board_is_a_hero_with_a_countdown_and_chips`: GET `/kvk/1241` with `KvkFake()`-style data (fixture scores have 5 Ended days →
    no countdown); contains `kc-hero`, `kc-split`, `Season 23`; `DoesNotContain("data-countdown")`. A second test with one
    `In Progress` day (EndTs in the future) contains `<time data-countdown datetime="`, `kc-live`, "Day II ends in".
  - `Ended_day_shows_its_result_word_and_the_live_day_does_not`: regexes on `data-prep-day="1"` (`prep-result--win`) and the live day (no `prep-result`).
  - `Head_to_head_is_an_open_fold`: contains `<details class="kc-panel kc-fold" data-block="head-to-head" open`.
  - `Empty_state_for_a_kingdom_with_no_kvk`: `fake.Kvk.Returns(MightPulseStatus.NotFound)`; first GET `/kvk/matchups` (seeds
    the table from `kvk_matchups.json`), then GET `/kvk/<absent kid>` (pick it with
    `Enumerable.Range(1, 9999).First(k => !dto.Matchups!.Any(m => m.Kingdom == k || m.Opponent == k))`): status 404;
    contains `data-kvk-none`, `kvk-empty`, `data-kvk-draw`, `href="/kingdoms/<kid>"`, `href="/kvk/matchups"`, `action="/kvk/go"`;
    `DoesNotContain("data-problem")`, `DoesNotContain("Check the ID")`.
  - `Empty_state_without_season_facts_still_stands`: fresh factory (table empty), same NotFound → 404, `data-kvk-none`, no `data-kvk-draw`.
  - `Pairings_links_vanish_when_the_gate_is_hidden`: set `kvk.matchups` hidden the way `Access/FeatureGatingTests` does
    (copy its helper), GET the board, the empty state and `/kvk`: none contains `href="/kvk/matchups"`.
  - `Form_page_is_a_hero_with_the_go_form`: `/kvk` (no home) contains `kc-hero`, `action="/kvk/go"`, `kvk-go-kid`; `/kvk/go?kid=abc` contains `data-validation="KingdomGo"`.
  - `Arabic_board_is_rtl_and_uses_arabic_copy`: `/kvk/1241` with `ar` contains `dir="rtl"` and `حرب الممالك`; empty state in Arabic contains `لا توجد حرب ممالك مسجلة`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~KvkRedesignTests|FullyQualifiedName~KvkEventsPagesTests|FullyQualifiedName~UxPassTests"`; expect the new tests FAIL.
- [ ] **Step 3:** Implement the controller change, `_KvkGo`, `Index`, `_Matchup`, `_HeadToHead`.
- [ ] **Step 4:** Re-run the filter; expect PASS (old tests unchanged and green).
- [ ] **Step 5:** Commit `KvK board redesigned: war-room hero, countdown, prep-day cells, designed empty state`.

### Task 5: The pairings page, paged in SQL

**Files:**
- Modify: `Kingshot-Utils/Controllers/KvkController.cs` (`Matchups`, constructor), `Kingshot-Utils/Views/Kvk/Matchups.cshtml`
- Test: `Kingshot-Utils.Tests/Features/KvkRedesignTests.cs` (add), `Features/KvkEventsPagesTests.cs` (one assertion updated)

**Interfaces:**
- Consumes: `KvkService.GetMatchupsPageAsync` (Task 2); `Kingshot_Utils.Paging.PageRequest.From(int? page, int size)`;
  `PagerVm.For(paged, "page")` and `<partial name="_Pager" model="..." />`; `ISiteSettingsService.GetAsync(ct)` →
  `SiteSettings.ListPageSize`; `HomeKingdomResolver.ResolveAsync(ct)` → `HomeChoice?` (`Kid`).
- Controller: constructor becomes
  `KvkController(KvkService kvk, HomeKingdomResolver homes, BrowseOtherGate browse, Kingshot_Utils.Settings.ISiteSettingsService settings)`.
  ```csharp
  [HttpGet("matchups"), RequireFeature("kvk.matchups")]
  public async Task<IActionResult> Matchups(int? page, string? kid, CancellationToken ct)
  {
      int? filter = null; var invalid = false;           // same kid parsing as today
      var size = (await settings.GetAsync(ct)).ListPageSize;
      var data = await kvk.GetMatchupsPageAsync(PageRequest.From(page, size), filter, ct);
      var home = (await homes.ResolveAsync(ct))?.Kid;
      return View(new KvkMatchupsViewVm(data, kid, invalid, filter, home));
  }
  ```
  An invalid filter text runs no filter (shows the whole list plus the field error), as today.

**Layout of `Matchups.cshtml`:**
1. `<h1 class="page-title">`, then a slim hero `<section class="kc-hero kvk-hero kvk-hero--slim kc-rise">`: sheen span, chips
   (`Kvk.Season` when `Data.Season.Model?.Season` has a value; the stage via the same label logic), the count
   `<span class="kc-chip" id="matchups-count">@L["Kvk.PairingCount", total]</span>`, and `<p class="kc-feed-meta">@L["Kvk.MatchupsLede", season]</p>`.
2. `<partial name="_DataStatus" model="Model.Data.Season.DataStatus" />` and `<partial name="_ApiProblem" model="Model.Data.Season.Status" />`,
   plus the `retry-after` meta when `Status == Pending` (as today).
3. When `Status == Ok`: the filter form in a `kc-panel` (same field, `name="kid"`, `id="matchup-kid"`, `dir="ltr"`, error
   `data-validation="KingdomGo"`, submit `class="kc-btn"` labelled `Kvk.FilterSubmit`), and when `FilterKid` is set a ghost link
   `<a class="kc-btn kc-btn--ghost" href="/kvk/matchups">@L["Kvk.FilterClear"]</a>`.
4. The list. Empty with a filter → `<p class="meta" data-kvk-nopair>@L["Kvk.NoMatchupsFor", filterKid]</p>`; empty without → `Kvk.NoMatchups`. Otherwise
   ```razor
   <ul class="kvk-pairs" aria-describedby="matchups-count">
   @foreach (var r in Model.Data.Rows.Items)
   {
       var isHome = Model.HomeKid is { } h && (r.Kid == h || r.OpponentKid == h);
       <li class="kvk-pair@(isHome ? " kvk-pair--home" : "")" data-pair="@r.Kid">
           <a class="kvk-pair-side" href="/kvk/@r.Kid" aria-label="@L["Kvk.Pair.Open", r.Kid]">
               <span class="kvk-pair-kid">@L["Players.KingdomLink", r.Kid]</span>
               @if name: <span class="cell-sub">@Html.GameName(r.Name)</span>
           </a>
           <span class="kvk-vs" aria-hidden="true">@L["Kvk.Versus"]</span>
           @if (r.OpponentKid is { } opp) { same anchor for the opponent } else { <span class="kvk-pair-side kvk-pair-bye">@L["Kvk.Bye"]</span> }
           @if (isHome) { <span class="kc-chip kvk-pair-home">@L["Kvk.HomeChip"]</span> }
       </li>
   }
   </ul>
   <partial name="_Pager" model="PagerVm.For(Model.Data.Rows, "page")" />
   ```
   (kingdom numbers formatted with `ToString(CultureInfo.InvariantCulture)` in hrefs).

- [ ] **Step 1: Failing tests** (add to `KvkRedesignTests`):
  - `Pairings_page_shows_only_one_page_of_the_setting_size`: save `new SiteSettings { ListPageSize = 10 }` (merge with
    existing settings the way other tests do), GET `/kvk/matchups`: `Regex.Matches(html, "data-pair=\"").Count == 10`;
    the page contains `kvk-pairs` and the pager (the `_Pager` root class from 1b, `nav` with `aria-label`), and
    `?page=2` is linked.
  - `Pairings_page_two_continues_and_page_past_the_end_shows_the_last`: `/kvk/matchups?page=2` first `data-pair` is the
    11th kingdom of the fixture order; `?page=99999` still returns 200 with rows (last page).
  - `Pairings_filter_keeps_only_that_kingdom_and_offers_to_clear_it`: `?kid=118` has `data-pair="1"`, not `data-pair="2"`, and `href="/kvk/matchups"` clear link.
  - `Unknown_kingdom_filter_says_so`: a kid absent from the fixture → `data-kvk-nopair`.
  - `Home_kingdom_pairing_is_highlighted`: `SetHome(f, 1)` → the row for kingdom 1 has `kvk-pair--home` and `Your kingdom`.
  - `Pairings_page_makes_one_matchups_call_and_stays_bounded`: after two GETs, `fake` matchup-call count unchanged by the
    second (cache), and `html.Length < 60_000` with `ListPageSize = 25` against 1,227 fixture-sized rows (guards against listing everything).
  - `Pairings_page_in_arabic`: `dir="rtl"`, contains `مواجهات` or the Arabic `Kvk.MatchupsTitle` value.
- [ ] **Step 2:** In `KvkEventsPagesTests.Matchups_page_lists_pairs_with_links_and_pages` replace
  `Assert.Contains("href=\"/kvk/matchups?page=2\"", html);` with
  `Assert.Matches("href=\"[^\"]*[?&]page=2\"", html);` (the 1b pager decides the exact href shape). Run
  `--filter "FullyQualifiedName~KvkRedesignTests|FullyQualifiedName~KvkEventsPagesTests"`; expect new tests FAIL.
- [ ] **Step 3:** Implement controller and view.
- [ ] **Step 4:** Re-run the filter; expect PASS.
- [ ] **Step 5:** Commit `KvK pairings: database-paged list at the configured page size`.

### Task 6: CSS block and old CSS removed

**Files:** Modify `Kingshot-Utils/wwwroot/css/site.css`.
Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (existing; must pass: no raw colours, every var defined, reduced motion).

- [ ] **Step 1:** Delete the old KvK rules (they sit in the `KvK and events` section, near lines 2799–3040 and 3077–3101,
  and `.kvk-verdict*` near 4405): `.kvk-season`, `.kvk-board`, `.kvk-sides`, `.kvk-side*`, `.kvk-vs`, `.kvk-note`,
  `.kvk-updated`, `.kvk-split--day`, `.prep-*`, `.h2h*`, `.kvk-more`, `.kvk-verdict*`, their lines inside the
  `@media (min-width: 768px)` block, and the `.kvk-split-home/.kvk-split-opp` reduced-motion rule. **Keep** `.kvk-split`,
  `.kvk-split-home`, `.kvk-split-opp` (Home still uses `kvk-split`; batch 2 deletes them) and the events rules in the same
  section (`.event-*`; batch 5). Keep `.pager*` and `.board-picker` (Kingdoms pages use them).
- [ ] **Step 2:** Append at the very end of the file (tokens only, logical properties, no new keyframes):

```css
/* ==== kc batch 4: kvk ==== */
.kvk-hero { padding: 18px 16px 16px; }
.kvk-hero--slim { padding-block: 14px; }
.kvk-hero-top { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin-block-end: 12px; }
.kvk-hero-title { margin: 10px 0 4px; font-family: var(--ks-font-display); font-size: 1.35rem; color: var(--ks-gold-bright); }

.kvk-sides { display: grid; grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr); align-items: start; gap: 8px 10px; }
.kvk-side { display: grid; gap: 6px; min-inline-size: 0; }
.kvk-side--opp { text-align: end; }
.kvk-side-name { display: grid; align-content: start; gap: 2px; min-block-size: 44px; font-weight: 700; overflow-wrap: anywhere; text-decoration: none; }
.kvk-side--home .kvk-side-name { color: var(--ks-gold-bright); }
.kvk-side--opp .kvk-side-name { color: var(--ks-enemy-text); }
.kvk-side-name:focus-visible { outline: 2px solid var(--ks-focus); outline-offset: 2px; }
.kvk-side-name .cell-sub { color: var(--ks-text-mute); font-weight: 400; }
.kvk-side-score { direction: ltr; unicode-bidi: isolate; font-family: var(--ks-font-mono); font-size: 1.35rem; font-weight: 700; font-variant-numeric: tabular-nums; line-height: 1.15; }
.kvk-side--home .kvk-side-score { color: var(--ks-gold-bright); }
.kvk-side--opp .kvk-side-score { color: var(--ks-enemy-text); }
.kvk-vs { align-self: center; font-family: var(--ks-font-display); font-size: var(--ks-text-sm); letter-spacing: 0.12em; text-transform: uppercase; color: var(--ks-text-mute); }

.kvk-verdict { display: flex; flex-wrap: wrap; gap: 2px 14px; margin: 14px 0 0; font-weight: 600; }
.kvk-verdict-lead--ahead { color: var(--ks-win); }
.kvk-verdict-lead--behind { color: var(--ks-enemy-text); }
.kvk-hero .kc-split { margin-block: 12px 6px; }
.kvk-countdown { margin-block-start: 12px; max-inline-size: 16rem; }
.kvk-note, .kvk-updated { margin: 12px 0 0; color: var(--ks-text-mute); font-size: var(--ks-text-sm); }

.kvk-prep { margin-block-start: 6px; }
.kvk-days { display: grid; grid-template-columns: 1fr; gap: 8px; margin: 0; padding: 0; list-style: none; }
.prep-day { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 10px 12px; padding: 12px; border: 1px solid var(--ks-line); border-radius: var(--ks-radius); background: var(--ks-panel); }
.prep-day--win { border-color: color-mix(in srgb, var(--ks-win) 45%, transparent); background: color-mix(in srgb, var(--ks-win) 9%, var(--ks-panel)); }
.prep-day--loss { border-color: color-mix(in srgb, var(--ks-enemy) 45%, transparent); background: color-mix(in srgb, var(--ks-enemy) 9%, var(--ks-panel)); }
.prep-day--live { border-color: var(--ks-gold); box-shadow: 0 0 0 1px var(--ks-gold); }
.prep-badge { display: grid; place-items: center; inline-size: 40px; block-size: 40px; border-radius: 12px; font-family: var(--ks-font-display); font-weight: 800; background: var(--ks-line); color: var(--ks-text-mute); }
.prep-day--live .prep-badge { background: linear-gradient(180deg, var(--ks-cat-gold-top), var(--ks-cat-gold-bottom)); box-shadow: inset 0 -3px 0 var(--ks-cat-gold-edge); color: var(--ks-on-gold); }
.prep-day--win .prep-badge { background: linear-gradient(180deg, var(--ks-cat-sage-top), var(--ks-cat-sage-bottom)); box-shadow: inset 0 -3px 0 var(--ks-cat-sage-edge); color: var(--ks-on-gold); }
.prep-day--loss .prep-badge { background: linear-gradient(180deg, var(--ks-cat-crimson-top), var(--ks-cat-crimson-bottom)); box-shadow: inset 0 -3px 0 var(--ks-cat-crimson-edge); color: var(--ks-on-gold); }
.prep-body { display: grid; gap: 6px; min-inline-size: 0; }
.prep-head { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; font-size: var(--ks-text-sm); color: var(--ks-text-mute); }
.prep-day--live .prep-status { color: var(--ks-gold-bright); }
.prep-result { font-weight: 700; }
.prep-result--win { color: var(--ks-win); }
.prep-result--loss { color: var(--ks-enemy-text); }
.prep-result--tie { color: var(--ks-text); }
.prep-scores { display: flex; justify-content: space-between; gap: 8px; direction: ltr; font-family: var(--ks-font-mono); font-variant-numeric: tabular-nums; }
.prep-score--lead { font-weight: 700; color: var(--ks-gold-bright); }
.kvk-day-split { block-size: 6px; }
.prep-when { margin: 0; }

.h2h { display: grid; gap: 10px; }
.h2h-help { margin: 0 0 8px; }
.h2h-names { display: flex; justify-content: space-between; gap: 8px; }
.h2h-name { font-weight: 700; text-decoration: none; min-block-size: 44px; display: inline-flex; align-items: center; }
.h2h-name--home { color: var(--ks-gold-bright); }
.h2h-name--opp { color: var(--ks-enemy-text); }
.h2h-row { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); grid-template-areas: "label label" "hval oval" "hbar obar"; gap: 2px 6px; }
.h2h-label { grid-area: label; font-size: var(--ks-text-sm); color: var(--ks-text-mute); }
.h2h-value { font-family: var(--ks-font-mono); font-variant-numeric: tabular-nums; direction: ltr; }
.h2h-value--home { grid-area: hval; text-align: start; }
.h2h-value--opp { grid-area: oval; text-align: end; }
.h2h-track { display: flex; block-size: 8px; background: var(--ks-line); direction: ltr; }
.h2h-track--home { grid-area: hbar; justify-content: flex-end; border-start-start-radius: 4px; border-end-start-radius: 4px; }
.h2h-track--opp { grid-area: obar; justify-content: flex-start; border-start-end-radius: 4px; border-end-end-radius: 4px; }
.h2h-bar { display: block; block-size: 100%; }
.h2h-track--home .h2h-bar { background: linear-gradient(90deg, var(--ks-gold-deep), var(--ks-gold-bright)); border-start-start-radius: 4px; border-end-start-radius: 4px; }
.h2h-track--opp .h2h-bar { background: linear-gradient(90deg, var(--ks-enemy), var(--ks-cat-crimson-bottom)); border-start-end-radius: 4px; border-end-end-radius: 4px; }

.kvk-go-row { display: flex; flex-wrap: wrap; gap: 8px; }
.kvk-go .form-control { min-block-size: 44px; max-inline-size: 12rem; }
.kvk-empty { display: grid; gap: 10px; padding: 18px 16px; }
.kvk-empty-icon { inline-size: 48px; block-size: 48px; }
.kvk-empty-title { margin: 0; font-family: var(--ks-font-display); font-size: 1.2rem; color: var(--ks-gold-bright); }
.kvk-empty-body, .kvk-empty-fact { margin: 0; color: var(--ks-text-mute); }
.kvk-empty-fact { color: var(--ks-text); }
.kvk-empty-tiles { margin-block-start: 12px; }

.kvk-pairs { display: grid; gap: 8px; margin: 12px 0; padding: 0; list-style: none; }
.kvk-pair { display: grid; grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr); align-items: center; gap: 8px; padding: 6px 10px; border: 1px solid var(--ks-line); border-radius: var(--ks-radius); background: var(--ks-panel); }
.kvk-pair--home { border-color: var(--ks-line-gold); background: color-mix(in srgb, var(--ks-gold) 8%, var(--ks-panel)); }
.kvk-pair-side { display: grid; align-content: center; min-block-size: 44px; min-inline-size: 0; padding-inline: 6px; border-radius: 8px; color: var(--ks-text); text-decoration: none; }
.kvk-pair-side:nth-child(3) { text-align: end; }
.kvk-pair-side:hover { color: var(--ks-gold-bright); }
.kvk-pair-side:focus-visible { outline: 2px solid var(--ks-focus); outline-offset: 2px; }
.kvk-pair-kid { font-weight: 700; }
.kvk-pair-bye { color: var(--ks-text-mute); text-align: end; }
.kvk-pair-home { grid-column: 1 / -1; justify-self: start; }

@media (min-width: 768px) {
  .kvk-side-score { font-size: 1.75rem; }
  .kvk-days { grid-template-columns: repeat(auto-fit, minmax(10.5rem, 1fr)); }
  .prep-day { grid-template-columns: 1fr; }
  .h2h-row { grid-template-columns: 6rem 5.5rem minmax(0, 1fr) minmax(0, 1fr) 5.5rem; grid-template-areas: "label hval hbar obar oval"; align-items: center; }
  .kvk-pairs { grid-template-columns: repeat(2, minmax(0, 1fr)); }
}
/* ==== end kc batch 4 ==== */
```
- [ ] **Step 3:** Run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~KvkRedesignTests|FullyQualifiedName~KvkEventsPagesTests"`; expect PASS.
  If a text pair fails AA in `SiteCssTests` (they test token pairs, not rules) nothing here changes; if the raw-colour test
  fails, a hex or `rgb(` slipped in: replace it with a token.
- [ ] **Step 4:** Commit `KvK CSS block; old KvK rules removed`.

### Task 7: Screenshots, docs, full suite, PR

**Files:** none to edit unless the screenshots show a defect; screenshots go to `.superpowers/shots/batch-4/` (git-ignored).

- [ ] **Step 1:** Run the app from the worktree:
  `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`.
  Without a MightPulse key the board has no data. If a local MySQL is configured, seed the stored copies so the full board renders
  (fixtures are the stored JSON shape): insert rows into `stored_resources` with `status='Ok'`, `fetched_utc=UTC_TIMESTAMP(6)`,
  `data_age_seconds=0`, `kind` = the key's first segment, for keys `kvk:1241` ← `Kingshot-Utils.Tests/Fixtures/kvk.json`,
  `kvkscores:1241` ← `kvk_scores.json`, `kvkmatchups` ← `kvk_matchups.json`, and `kingdom:1241`, `kingdom:1305` ← a minimal
  `{"kingdom":{"kid":1241,"active_players":10,"gov_power":4000000,"kills":900,"troop_power":300,"migrant_score":5,"mystic_trial":7}}`
  (change `kid` for 1305, vary the numbers). If seeding is not possible, list the full board for the owner instead of faking it.
- [ ] **Step 2:** With Playwright, capture each of these at 390x844 and 1280x800, in English and in Arabic (cookie
  `.AspNetCore.Culture=c=ar|uic=ar`, i.e. `c%3Dar%7Cuic%3Dar`): `/kvk` (no home set), `/kvk/1241` (full board, needs seeds),
  `/kvk/2585` (empty state; when the pairings table is empty it shows without the season line, after visiting `/kvk/matchups` once
  it shows the "not in any of them" line), `/kvk/matchups`, `/kvk/matchups?kid=118`, `/kvk/matchups?page=2`. Save as
  `.superpowers/shots/batch-4/<page>-<390|1280>-<en|ar>.png`.
- [ ] **Step 3:** Check each shot: no horizontal scroll at 390, the split bar and scores stay LTR in Arabic, targets look at least 44px,
  focus ring visible when tabbing (take one focused shot of a pair link), the head-to-head desktop row aligns (fix the grid
  from Task 6 if not). Fix defects in `site.css` inside the batch 4 block only; re-run the Task 6 filter.
- [ ] **Step 4:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 5:** Push and open the PR against batch 1b's branch (do not merge). Body: what changed, screenshots, the checklist
  below, the lists table below, "adds migration 0039 (`kvk_matchups`); the table fills itself the first time someone opens
  the pairings page after deploy", and the owner-only items (full board not capturable without data).

---

## Every function on the old pages, and where it lives now

| Old page / function | Now |
|---|---|
| `/kvk` redirects to the home kingdom's KvK when one resolves (`HomeKingdomResolver`) | Unchanged, controller `Index` |
| `/kvk` without a home: kingdom form + link to all matchups | Hero panel with `_KvkGo` form + a feed row to the pairings (hidden when gate hidden) |
| `/kvk/go?kid=` redirect and invalid-input message (`data-validation="KingdomGo"`) | Unchanged route; message shown in `_KvkGo` |
| `/kvk/{kid}` invalid kingdom → `InvalidRequest` problem, no API call | Unchanged (controller `ValidKid`) |
| Browse-other-kingdoms gate (`BrowseOtherGate`) | Unchanged in `Details` |
| 404 when MightPulse says not found | Kept, with the designed empty state (`data-kvk-none`) |
| "No matchup on record" message | Empty-state panel title/body (`Kvk.Empty.*`), `Kvk.NoMatchup` string kept |
| Other statuses (Forbidden, Pending, Unavailable...) → `_ApiProblem` | Unchanged |
| "Try another kingdom" / "All matchups" links under the problem | Go form in the empty panel + tiles |
| Season and stage line | Chips in the hero |
| `_DataStatus` data-age line and refresh control | Kept above the hero |
| `retry-after` meta (pending, or 5 minutes while a day is live) | Unchanged (`KvkRefresh`) |
| Both kingdoms, names (linked to `/kingdoms/{kid}`), totals | Hero sides |
| Bye side and "no opponent" note | Hero bye side and `Kvk.ByeNote` |
| Standing line (days won, ahead/behind/level) | `data-kvk-verdict` line in the hero |
| Total split bar with aria label | `kc-split` in the hero, same aria label |
| "Scores updated" local time | Hero footer line |
| "Scores not published yet" note | Hero note, `data-state="scores-not-published"` |
| Five prep days: numeral, status, scores, winner emphasis, mini bar, local begin/end times, live and result states | `prep-day` cells; the visually-hidden "won/lost" becomes a visible result word on ended days only |
| Head to head: six mirrored bars, "measured against the larger value" help, kingdom links | Open `kc-fold`, same rows and help |
| "All matchups this season" link | Feed row below the board (gate-aware) |
| `/kvk/matchups`: season lede, data age, problem box, retry meta | Slim hero + `_DataStatus` + `_ApiProblem` |
| Filter by kingdom number, invalid message | Filter panel, `?kid=`, same validation; plus a "show all" link |
| Pairings table with names, links, bye cell | `kvk-pairs` list (same links, names, bye) |
| Pairings count line | Count chip in the hero |
| Pager, 50 a page (hard-coded) | `_Pager`, `SiteSettings.ListPageSize` |
| Feature gate `kvk.matchups` on the page | Unchanged attribute; links also hidden |

## Lists on these pages and how each is bounded (spec 6.7)

| List | Bound |
|---|---|
| Season pairings (`/kvk/matchups`) | Paged in SQL: `LIMIT @Size OFFSET @Offset` + `COUNT(*)` on `kvk_matchups`; size = `ListPageSize`; tested (Tasks 1, 5). The stored JSON document is no longer enumerated per view (it is read once per data-time change to refill the table; the client still serves its cached copy for the data-age line). |
| Prep days | Fixed: one stored row's `days` array (five in the game); no pager |
| Head-to-head rows | Fixed: six metrics |
| Empty-state tiles | Fixed: three |
| Page weight | Board: 5 stored reads as today (kvk, scores, two kingdoms; matchups index not touched). Pairings page: 1 count + 1 page query + 1 cached document read. Empty state: 2 single-row SQL reads, no API call. |

## Planner's calls

- *Planner's call:* a projection table instead of paging the JSON in memory, because spec 6.7 forbids loading whole and cutting in C#, and MySQL JSON-table paging over a LONGTEXT document would parse it on every view.
- *Planner's call:* `kvk_matchups` is refilled by the page that reads it (when the data time changed), not by a save hook in `StoredResourceStore`, so no shared storage code is touched and old deployments backfill themselves.
- *Planner's call:* the empty state reads the table only. It never calls the API, so a visitor typing wrong kingdom numbers spends no quota; the season line appears once the pairings page has been opened once.
- *Planner's call:* the head-to-head fold starts open (cheap reads).
- *Planner's call:* "Your kingdom" highlights the pair of the resolved home kingdom on the pairings page; it adds no query.
