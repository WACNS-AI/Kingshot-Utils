# Kingdom Command, Batch 1b: Lists and page weight — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give every later batch one pager, one collapsible card and one page-size setting, and make Admin → Traffic (and the
other heavy summaries) cheap enough that opening them cannot take the small Oracle server down.

**Architecture:** A tiny `Kingshot_Utils.Paging` namespace (`PageRequest`, `Paged<T>`, `PagerVm`) plus one shared partial
(`_Pager`) and one CSS component (`kc-fold`). Page sizes and the heavy-summary limits are `SiteSettings` fields edited on
Admin → Settings. Admin → Traffic becomes: windowed (clamped), cached, time-limited, lazy (top-N lists load only when their
fold is opened) and paged in SQL. A repo-wide query audit (below) fixes the dangerous reads here and hands the rest to the
batch that owns the page.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper + MySQL 8, Bootstrap 5.3.3 dark, vanilla CSS, xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (section 6.7, row "1b" of section 7, section 8).

## Global Constraints

- Worktree `.claude/worktrees/kc-paging`, branch `feature/kc-paging` (stacked on batch 1, already merged). One PR; **never merge**
  (merge deploys). PR body: batches 2–8 stack on this branch and consume the pager; batches 9–12 migrate the admin lists listed
  in the audit.
- Tests while iterating: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<...>" -- xUnit.MaxParallelThreads=2`.
  Full suite once at the end, in the background. Never run without those flags.
- Everything configurable in admin: no new hard-coded limits. Constants allowed only as setting defaults/ranges and the
  pager's number window (UI layout, 5 numbers).
- Paging is done in SQL (`LIMIT @take OFFSET @skip` and a `COUNT(*)`); nothing loads a whole table and cuts it in C#.
- Legacy stored settings rows (JSON without the new keys) must load with the defaults.
- CSS goes in ONE block at the end of `site.css`: `/* ==== kc batch 1b: lists and page weight ==== */` … `/* ==== end kc batch 1b ==== */`.
  Strings go in ONE block at the end of both `.resx` files: `<!-- kc batch 1b -->` … `<!-- end kc batch 1b -->`.
- No new JS, no new libraries. 44px targets, visible focus, AA contrast, reduced motion, RTL mirrored, numbers LTR.
- Never auto-pause data sources; never merge anything.
- This batch does **not** redesign other pages and does **not** convert the existing per-page pagers
  (`admin-user-pager` in Users, Audit, Errors, Logs, SiteLog, GiftRedeem); batches 9–12 do, as they redesign those pages.

## Review Focus

1. **Owner opens Admin → Traffic with a 90-day range on a big table**: the page shows totals and the chart, top lists are
   closed and run no query, the request list is one page, a runaway query is stopped by the timeout and the page says so
   instead of a 500. Pinned in Tasks 6 and 7.
2. **Legacy settings row** (no `listPageSize` etc. in the stored JSON): defaults apply. Pinned in Task 1.
3. **Pager on Arabic page**: previous/next arrows mirrored, numbers LTR, links keep every other query parameter. Pinned in Task 3.
4. **Two pagers on one page** with different `Param`: each changes only its own parameter. Pinned in Task 3.
5. **Page number past the end** (stale link after rows were deleted): consumers clamp via `PageRequest.ClampTo`. Pinned in Task 2.
6. **Reduced motion**: fold chevron and body show no animation. Pinned in Task 4.

---

## Query audit (findings table)

Method: grepped every `SELECT` in `Kingshot-Utils/**/*.cs`, then read each one that backs a page for (a) a growing table,
(b) no `LIMIT`, (c) paging in C# after loading everything, (d) a whole-table aggregate on every page view. Rows that are
single-row lookups, per-user/per-event/per-code reads, `FOR UPDATE` locks, migrations and background-job-only queries are not
listed. "Fixed here" means a task in this plan; "Owner batch" means the batch that redesigns the page must bound it using the
new pager.

| # | Page (who sees it) | Code | Table (growth) | Problem | Verdict | Action |
|---|---|---|---|---|---|---|
| 1 | Admin → Traffic (owner) | `Traffic/TrafficStats.cs` `SummaryAsync`, `RowsAsync` | `request_log` (every request, up to 30 d, millions) | 1 totals (`COUNT DISTINCT` ×2) + 1 bucket + 8 `GROUP BY` top-N + 1 `COUNT` + 1 rows query per view, all over the window; custom range unbounded; rows `ORDER BY id DESC` can filesort the window; page size hard-coded 50; **this took the site down** | **Dangerous** | **Fixed here** (Tasks 5–7): window clamp, cache, timeout, lazy top lists, index, late-row lookup, pager |
| 2 | Admin → Crawler (owner) | `Crawler/CrawlerJob.cs` `StatsAsync` | `crawl_queue` (>1 M rows, see migration 0034 comment) | `GROUP BY kind` + `SUM(due_utc <= now)` over the whole queue on every view | **Dangerous** | **Fixed here** (Task 8): cached |
| 3 | Admin → Usage (owner) | `MightPulse/ApiCallLog.cs` `SummaryAsync` | `api_calls` (90 d retention) | window function `LAG … OVER` re-run for 2 + N group queries over 24 h/7 d/30 d + 1 day on every view | **Dangerous** at 30 d | **Fixed here** (Task 8): cached per range |
| 4 | Admin → Gift redeem (owner) | `GiftCodes/Redeem/GiftRedeemService.cs` `ProgressAsync` | `gift_code_redemptions` (players × active codes) | `GROUP BY` over every redemption of every active code per view | Medium (bounded by active codes) | Owner batch 9: replace by per-code counters or cache; page the code list |
| 5 | Admin → Gift redeem players | `GiftCodePlayers.cs` lines 118/161 | `gift_code_players` | already `LIMIT @limit OFFSET @offset` | OK | Batch 9 swaps its pager for `_Pager` |
| 6 | Admin → Users | `Accounts/UserDirectory.cs` `SearchAsync` | `users` | already SQL-paged (const `PageSize`) | OK | Batch 10: use `AdminListPageSize` + `_Pager`. Note: leading-`%` `LIKE` and a per-row 24 h refresh sub-select are per page (≤ page size) so bounded |
| 7 | Admin → Audit | `Audit/AuditLog.cs` `SearchAsync` | `audit_log` | SQL-paged; `SELECT DISTINCT action` unbounded but tiny cardinality | OK | Batch 12: `AdminListPageSize` + `_Pager` |
| 8 | Admin → Errors / Logs / Site log | `ErrorLog.cs:95`, `AppLogStore.cs:64`, `SiteRequestLog.cs:273` | `error_log`, `app_log`, `site_requests` | SQL-paged | OK | Batch 12: `_Pager` |
| 9 | Admin → Site log summary | `SiteRequestLog.cs:314` | `site_requests` | windowed `GROUP BY outcome` (≤ 5 rows out) | OK | none |
| 10 | Admin → Claims | `Accounts/GovernorClaims.cs` `OpenAsync` | `governor_claims` (screenshots excluded: `IS NOT NULL` flag only) | open list unbounded (pending claims; grows if owner is slow) | Low | Owner batch 10: page it |
| 11 | Admin → Removals | `Privacy/PlayerRemovals.cs` `RemovedAsync`, `PendingAsync` | `player_removals`, `player_removal_requests` | whole lists, no `LIMIT` (the `IsRemoved` check uses a cached set, fine) | Low–medium | Owner batch 10: page both |
| 12 | Admin → Blocking | `Access/IpBlockList.cs:117`; `Controllers/AdminBlockingController.cs:52` (banned users) | `ip_blocks`, `users` | whole lists | Low (owner-created rows) | Owner batch 12: page both |
| 13 | Admin → Gift codes | `GiftCodeStore.cs:124` pending list; `GiftCodeSourceStore.cs:66` sources | `gift_codes`, `gift_code_sources` | unbounded pending list; the code list uses `LIMIT @limit` for history, active list unbounded (few) | Low | Owner batch 9: page pending |
| 14 | Public + admin Watchlist | `History/WatchlistStore.cs:36` | `watchlist` | whole table, but only history managers can add (`HistoryManagerPolicy`) | Low | Owner batch 6: page the public list |
| 15 | Public sign-ups / lineup | `Events/SignupService.cs:154` | `event_signups` per event | whole event's rows (per-event, hundreds) | Low | Owner batch 5: page/fold per team |
| 16 | Public Quiet members / alliance history | `History/HistoryStore.cs:167,186,340` | `player_snapshots` | `uid IN @uids`/alliance × `day >= @from` (up to `SnapshotRetentionDays` 365 × ~100 members ≈ 36 k rows) | Medium | Owner batch 6/3: the day window comes from a page setting; keep it bounded and fold heavy charts |
| 17 | Public Events calendar | `Events/EventStore.cs:158,196` | `events` | windowed by from/to; `LIMIT @limit` on lists | OK | none |
| 18 | Admin → Data | `StoredResourceSummary.cs:29` | `stored_resources` | `GROUP BY kind` but cached 1 min in memory | OK | none |
| 19 | (unused) | `StoredResourceStore.KindCountsAsync` | `stored_resources` | uncached `GROUP BY kind`; no caller today | Latent | Do not call from a page; batch 11 must use `StoredResourceSummary` |
| 20 | Search/suggest | `Search/SearchIndex.cs:250,294` | `search_players`, `search_alliances` | `LIMIT @limit` | OK | none |
| 21 | Bear hunt lists | `BearHunt/BearHuntStore.cs:95,133` | `bear_hunts`, entries | hunts `LIMIT @limit`; entries `hunt_id IN @ids` for those hunts | OK | Batch 5: use `_Pager` for the hunt list |
| 22 | Player/alliance/kingdom pages | MightPulse stored resources (`resource_key = @key`) | `stored_resources` | single-row lookups; rosters come from one stored JSON (≤ ~100 members) | OK | Batch 3: fold big rosters, page client-visible lists of > page size |
| 23 | Admin overview counts (batch 8) | `Features/Admin/AdminStatusService.cs:32` | `information_schema.tables` | metadata read, cheap | OK | Batch 8 must reuse cached summaries (Task 5 `SummaryCache`) for "needs attention" counts |

---

### Task 1: Settings: page sizes and heavy-summary limits

**Files:**
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Models/AdminPageModel.cs` (`SettingsForm`),
  `Kingshot-Utils/Controllers/AdminController.cs` (`SaveSettings`), `Kingshot-Utils/Views/Admin/Index.cshtml` (new fold after the
  "Limits" fold), `Resources/SharedResource.resx`, `Resources/SharedResource.ar.resx`
- Test: `Kingshot-Utils.Tests/Settings/SiteSettingsPagingTests.cs` (new); update `Kingshot-Utils.Tests/Admin/AdminPageTests.cs`
  helper `Form()` to add the five fields (values below) and one assertion block.

**Interfaces (exact):**
- Produces on `SiteSettings` (all `{ get; init; }`):
  `int ListPageSize = 25;` `int AdminListPageSize = 50;` `int SummaryCacheSeconds = 60;` `int SummaryTimeoutSeconds = 8;`
  `int TrafficMaxWindowDays = 90;`
  and constants `MinListPageSize = 5`, `MaxListPageSize = 100`, `MinSummaryCacheSeconds = 0`, `MaxSummaryCacheSeconds = 3600`,
  `MinSummaryTimeoutSeconds = 1`, `MaxSummaryTimeoutSeconds = 120`, `MinTrafficMaxWindowDays = 1`, `MaxTrafficMaxWindowDays = 3650`.
- `SettingsForm` gets `int? ListPageSize`, `int? AdminListPageSize`, `int? SummaryCacheSeconds`, `int? SummaryTimeoutSeconds`,
  `int? TrafficMaxWindowDays`, filled by `From(SiteSettings)`.
- Validation in `SaveSettings`: a **null** (field not posted) keeps the stored value; a value outside its range adds the error
  code `ListPageSizeRange`, `AdminListPageSizeRange`, `SummaryCacheRange`, `SummaryTimeoutRange`, `TrafficWindowRange`
  (resource `Admin.Error.<code>`).
- Consumers (batches 2–12, Task 7) read `(await settings.GetAsync(ct)).ListPageSize` / `.AdminListPageSize`; nothing hard-codes a size.

**Resource keys (English / Arabic), inside the batch blocks:**

| Key | English | Arabic |
|---|---|---|
| `Admin.Settings.PagesTitle` | `Lists and page weight` | `القوائم وثقل الصفحات` |
| `Admin.Settings.PagesHint` | `{0} rows per page, {1} in admin` | `{0} صفًا في الصفحة، و{1} في الإدارة` |
| `Admin.Settings.ListPageSize` | `Rows per page (public lists)` | `عدد الصفوف في الصفحة (القوائم العامة)` |
| `Admin.Settings.ListPageSizeHelp` | `How many rows a public list shows before it splits into pages. 5 to 100.` | `عدد الصفوف التي تعرضها القائمة العامة قبل أن تنقسم إلى صفحات. من 5 إلى 100.` |
| `Admin.Settings.AdminListPageSize` | `Rows per page (admin lists)` | `عدد الصفوف في الصفحة (قوائم الإدارة)` |
| `Admin.Settings.AdminListPageSizeHelp` | `The same for the admin pages. 5 to 100.` | `الأمر نفسه لصفحات الإدارة. من 5 إلى 100.` |
| `Admin.Settings.SummaryCacheSeconds` | `Keep big summaries for (seconds)` | `مدة حفظ الملخصات الكبيرة (بالثواني)` |
| `Admin.Settings.SummaryCacheSecondsHelp` | `Traffic, usage and crawler totals are reused for this long instead of being recounted on every view. 0 turns it off. Up to 3600.` | `يُعاد استخدام إجماليات الزيارات والاستخدام والزاحف طوال هذه المدة بدل إعادة العدّ في كل عرض. صفر يوقفها. حتى 3600.` |
| `Admin.Settings.SummaryTimeoutSeconds` | `Stop a summary that runs longer than (seconds)` | `إيقاف أي ملخص يستغرق أكثر من (بالثواني)` |
| `Admin.Settings.SummaryTimeoutSecondsHelp` | `Protects the server: a slow traffic summary is cancelled and the page says so. 1 to 120.` | `حماية للخادم: يُلغى ملخص الزيارات البطيء وتخبرك الصفحة بذلك. من 1 إلى 120.` |
| `Admin.Settings.TrafficMaxWindowDays` | `Widest traffic range (days)` | `أوسع مدى للزيارات (بالأيام)` |
| `Admin.Settings.TrafficMaxWindowDaysHelp` | `Admin → Traffic never summarises more than this many days at once. 1 to 3650.` | `لا تلخّص صفحة الزيارات أكثر من هذا العدد من الأيام دفعة واحدة. من 1 إلى 3650.` |
| `Admin.Error.ListPageSizeRange` | `Rows per page (public) must be a whole number from 5 to 100.` | `يجب أن يكون عدد الصفوف في الصفحة (العامة) عددًا صحيحًا من 5 إلى 100.` |
| `Admin.Error.AdminListPageSizeRange` | `Rows per page (admin) must be a whole number from 5 to 100.` | `يجب أن يكون عدد الصفوف في الصفحة (الإدارة) عددًا صحيحًا من 5 إلى 100.` |
| `Admin.Error.SummaryCacheRange` | `Keep-for seconds must be a whole number from 0 to 3600.` | `يجب أن تكون مدة الحفظ عددًا صحيحًا من 0 إلى 3600 ثانية.` |
| `Admin.Error.SummaryTimeoutRange` | `The summary time limit must be a whole number from 1 to 120 seconds.` | `يجب أن يكون الحد الزمني للملخص عددًا صحيحًا من 1 إلى 120 ثانية.` |
| `Admin.Error.TrafficWindowRange` | `The widest traffic range must be a whole number of days from 1 to 3650.` | `يجب أن يكون أوسع مدى للزيارات عددًا صحيحًا من الأيام من 1 إلى 3650.` |

- [ ] **Step 1: Failing tests** (`SiteSettingsPagingTests`)
  - `Defaults`: `var s = new SiteSettings();` asserts 25, 50, 60, 8, 90.
  - `Legacy_stored_row_loads_with_defaults`: insert `{"siteName":"Old"}` into `site_settings` (same helper as
    `SiteSettingsNameTests.Stored_settings_without_localized_names_keep_their_stored_name`), load through
    `ISiteSettingsService.GetAsync()`, assert the five defaults and `SiteName == "Old"`.
  - `Round_trips`: save `new SiteSettings { ListPageSize = 10, AdminListPageSize = 20, SummaryCacheSeconds = 0, SummaryTimeoutSeconds = 3, TrafficMaxWindowDays = 7 }`, reload, equal.
  - Admin post (copy the `AdminPageTests.Saving_valid_home_alliance_persists` pattern with `FakeMightPulseClient`):
    form values `ListPageSize=10`, `AdminListPageSize=20`, `SummaryCacheSeconds=30`, `SummaryTimeoutSeconds=5`,
    `TrafficMaxWindowDays=45` persist; each of `ListPageSize=4`, `ListPageSize=101`, `AdminListPageSize=0`, `SummaryCacheSeconds=3601`,
    `SummaryTimeoutSeconds=0`, `TrafficMaxWindowDays=3651` re-renders `/admin` (status 200) with `data-admin-error` or the matching
    `Admin.Error.<code>` text and does not persist; **omitting** all five fields keeps the stored values (so old callers still work).
  - `Admin_settings_page_has_the_fields`: GET `/admin?tab=settings` contains `name="ListPageSize"`, `name="AdminListPageSize"`,
    `name="SummaryCacheSeconds"`, `name="SummaryTimeoutSeconds"`, `name="TrafficMaxWindowDays"`, each with its `min`/`max`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SiteSettingsPagingTests|FullyQualifiedName~AdminPageTests"`; expect FAIL.
- [ ] **Step 3:** Implement. In the view, add `<details class="admin-fold" open="@openSettings">` with the `_AdminFold` partial
  (title `Admin.Settings.PagesTitle`, hint `Admin.Settings.PagesHint` with `ListPageSize`, `AdminListPageSize`) and five
  `<input class="form-control num" type="number" inputmode="numeric" min=… max=… step="1" required>` fields, each with a
  `<p class="meta" id="…-help">` and `aria-describedby`, copying the "Limits" fold markup. Add the resx block to both files.
- [ ] **Step 4:** Re-run the filter plus `LocalizationTests`; expect PASS.
- [ ] **Step 5:** Commit `Settings: list page sizes and heavy-summary limits`.

### Task 2: `PageRequest` and `Paged<T>`

**Files:**
- Create: `Kingshot-Utils/Paging/PageRequest.cs`, `Kingshot-Utils/Paging/Paged.cs`
- Test: `Kingshot-Utils.Tests/Paging/PagedTests.cs` (new)

**Interfaces (exact, spec 6.7):**
```csharp
namespace Kingshot_Utils.Paging;

public sealed record PageRequest(int Page, int Size)
{
    public const int MaxSize = 100;
    public const int MaxPage = 1_000_000;          // keeps Offset inside int
    public int Offset => (Page - 1) * Size;
    public static PageRequest From(int? page, int size);   // Page clamps to 1…MaxPage, Size to 1…MaxSize
    // additive: after COUNT(*), pull a stale page number back to the last page
    public PageRequest ClampTo(long total);                // Page = min(Page, max(1, ceil(total / Size)))
}

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)
{
    public int Pages { get; }        // max(1, ceil(Total / Size))
    public bool HasPrev { get; }     // Page > 1
    public bool HasNext { get; }     // Page < Pages
    public bool IsEmpty { get; }     // Items.Count == 0
    public int FirstRow { get; }     // IsEmpty ? 0 : (Page - 1) * Size + 1
    public int LastRow { get; }      // IsEmpty ? 0 : FirstRow + Items.Count - 1
    // additive helper
    public static Paged<T> Of(IReadOnlyList<T> items, long total, PageRequest request);
}
```
Usage rule for every consumer (document in XML comment on `PageRequest`): read the size from settings, run
`COUNT(*)`, `request = request.ClampTo(total)`, then `SELECT … LIMIT @take OFFSET @skip` with `take = request.Size`,
`skip = request.Offset`, return `Paged<T>.Of(rows, total, request)`.

- [ ] **Step 1: Failing tests** (`PagedTests`)
```csharp
[Fact] public void From_clamps() {
    Assert.Equal(new PageRequest(1, 25), PageRequest.From(null, 25));
    Assert.Equal(1, PageRequest.From(0, 25).Page);
    Assert.Equal(1, PageRequest.From(-4, 25).Page);
    Assert.Equal(PageRequest.MaxPage, PageRequest.From(int.MaxValue, 25).Page);
    Assert.Equal(1, PageRequest.From(1, 0).Size);
    Assert.Equal(100, PageRequest.From(1, 5000).Size);
}
[Fact] public void Offset_is_zero_based() { Assert.Equal(0, new PageRequest(1, 25).Offset); Assert.Equal(50, new PageRequest(3, 25).Offset); }
[Fact] public void ClampTo_pulls_a_stale_page_back() {
    Assert.Equal(4, new PageRequest(9, 25).ClampTo(100).Page);   // 100 rows = 4 pages
    Assert.Equal(1, new PageRequest(9, 25).ClampTo(0).Page);
    Assert.Equal(2, new PageRequest(2, 25).ClampTo(26).Page);
}
[Fact] public void Paged_math() {
    var p = new Paged<int>(Enumerable.Range(0, 25).ToList(), 2, 25, 312);
    Assert.Equal(13, p.Pages); Assert.True(p.HasPrev); Assert.True(p.HasNext); Assert.False(p.IsEmpty);
    Assert.Equal(26, p.FirstRow); Assert.Equal(50, p.LastRow);
    var last = new Paged<int>(new[] { 1, 2 }, 13, 25, 302);
    Assert.False(last.HasNext); Assert.Equal(301, last.FirstRow); Assert.Equal(302, last.LastRow);
    var empty = new Paged<int>(Array.Empty<int>(), 1, 25, 0);
    Assert.True(empty.IsEmpty); Assert.Equal(1, empty.Pages); Assert.Equal(0, empty.FirstRow); Assert.Equal(0, empty.LastRow);
    Assert.False(empty.HasPrev); Assert.False(empty.HasNext);
}
```
- [ ] **Step 2:** Run `--filter FullyQualifiedName~PagedTests`; expect FAIL (types missing).
- [ ] **Step 3:** Implement exactly as above (`Pages` uses `(int)Math.Max(1, (Total + Size - 1) / Size)`; `Of` builds `new Paged<T>(items, request.Page, request.Size, total)`).
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Paging: PageRequest and Paged<T>`.

### Task 3: `PagerVm`, `_Pager` and the pager CSS

**Files:**
- Create: `Kingshot-Utils/Paging/PagerVm.cs`, `Kingshot-Utils/Views/Shared/_Pager.cshtml`
- Modify: `Kingshot-Utils/Controllers/AdminStyleGuideController.cs`, `Kingshot-Utils/Views/AdminStyleGuide/Index.cshtml`
  (sample), `Kingshot-Utils/wwwroot/css/site.css` (batch block), both `.resx` (batch block)
- Test: `Kingshot-Utils.Tests/Paging/PagerVmTests.cs` (new), `Kingshot-Utils.Tests/Admin/StyleGuideTests.cs` (add components + pager test)

**Interfaces (exact):**
```csharp
public sealed record PagerVm(int Page, int Pages, long Total, string Param = "page", int Size = 0)
{
    public static PagerVm For<T>(Paged<T> paged, string param = "page");   // copies Page, Pages, Total, Size
    public bool Visible => Pages > 1;
    public int FirstRow { get; }   // Size > 0 ? (Page - 1) * Size + 1 : 0
    public int LastRow  { get; }   // Size > 0 ? (int)Math.Min(Total, (long)Page * Size) : 0
    public const int WindowSize = 5;
    public IReadOnlyList<int> Window { get; }          // up to 5 consecutive page numbers around Page, shifted to stay inside 1…Pages
    public bool ShowFirst { get; }                     // Window[0] > 1       (a "1" link + "…" before the window)
    public bool ShowLast { get; }                      // Window[^1] < Pages  (a "…" + last-page link after the window)
    public static string Href(string path, IQueryCollection query, string param, int page);
}
```
*Planner's call:* the spec's constructor is `PagerVm(int Page, int Pages, long Total, string Param = "page")`; `Size` is an extra
**trailing optional** parameter so "Rows 26–50 of 312" can be shown. Every spec-shaped call (`new PagerVm(2, 13, 312)` and
`PagerVm.For(paged, "p")`) compiles and works; with `Size == 0` the pager shows "Page 2 of 13" instead of the row range.

`Href(path, query, param, page)`: returns `path` + `?` + every key/value of `query` in original order and multiplicity **except**
`param`, then `param=page` appended last; `page <= 1` omits `param` entirely (so page 1 is the clean URL); no `?` when nothing remains;
values are URL-encoded with `Uri.EscapeDataString`.

`_Pager.cshtml` (`@model Kingshot_Utils.Paging.PagerVm`): returns nothing when `!Model.Visible`. Otherwise:
```html
<nav class="kc-pager" aria-label="@L["Pager.Label"]" data-pager="@Model.Param">
  <p class="kc-pager-rows">@rows</p>   <!-- Size>0: L["Pager.Rows"] with FirstRow, LastRow, Total (N0, dir=ltr numbers); else L["Pager.PageOf"] -->
  <ul class="kc-pager-list">
    <li> first: <a class="kc-pager-link kc-pager-edge" href="…page 1" aria-label="@L["Pager.First"]">«</a> (disabled span when Page == 1) </li>
    <li> prev:  <a class="kc-pager-link kc-pager-edge" rel="prev" href="…" aria-label="@L["Pager.Prev"]">‹</a> (disabled span when Page == 1) </li>
    <li> "1" link and "…" when ShowFirst </li>
    <li> each Window page: <a class="kc-pager-link" href aria-label="@string.Format(L["Pager.GoTo"].Value, n)">n</a>; the current one is
         <span class="kc-pager-link is-current" aria-current="page">n</span> </li>
    <li> "…" and last-page link when ShowLast </li>
    <li> next:  <a class="kc-pager-link kc-pager-edge" rel="next" …>›</a> (disabled span when Page == Pages) </li>
    <li> last:  <a class="kc-pager-link kc-pager-edge" …>»</a> (disabled span when Page == Pages) </li>
  </ul>
</nav>
```
Disabled ends are `<span class="kc-pager-link kc-pager-edge is-disabled" aria-disabled="true">`. Links come from
`PagerVm.Href(Context.Request.PathBase + Context.Request.Path, Context.Request.Query, Model.Param, n)`; edge glyphs get class
`kc-pager-flip` (mirrored in RTL). The page numbers carry `dir="ltr"`.

**CSS (inside the batch block):** `.kc-pager` (flex column, gap 10px, align center; row layout from 576px with the rows text at the
inline-start), `.kc-pager-rows` (`color: var(--ks-text-mute)`, mono numbers via `font-family: var(--ks-font-mono)` on the spans),
`.kc-pager-list` (flex, wrap, gap 6px, list-style none, padding 0), `.kc-pager-link` (inline-flex centre, `min-inline-size: 44px; min-block-size: 44px`,
`border: 1px solid var(--ks-line)`, radius `var(--ks-radius)`, background `var(--ks-panel)`, colour `var(--ks-text)`; hover border `var(--ks-line-gold)`;
`:focus-visible` 2px outline `var(--ks-gold)` offset 2px), `.is-current` (background `var(--ks-gold-deep)`, colour `#1A1610` raw-ok pair
already AA-tested in batch 1, border `var(--ks-gold-edge)`), `.is-disabled` (`opacity: .45; pointer-events: none`),
`.kc-pager-gap` (the "…", no border), and `[dir="rtl"] .kc-pager-flip, :lang(ar) .kc-pager-flip { transform: scaleX(-1); }`.

**Resource keys:** `Pager.Label` `Pages` / `الصفحات`; `Pager.Rows` `Rows {0}–{1} of {2}` / `الصفوف {0}–{1} من {2}`;
`Pager.PageOf` `Page {0} of {1}` / `الصفحة {0} من {1}`; `Pager.Prev` `Previous page` / `الصفحة السابقة`; `Pager.Next` `Next page` /
`الصفحة التالية`; `Pager.First` `First page` / `الصفحة الأولى`; `Pager.Last` `Last page` / `الصفحة الأخيرة`; `Pager.GoTo` `Page {0}` / `الصفحة {0}`.

**Style guide sample:** a section "Pager" (heading text `Pager`), two pagers on one page to prove independence:
`AdminStyleGuideController.Index` reads `int? sgpage` and `int? sgother` from the query and passes two fixed fake pages
(`Paged<string>` of 25 items, `Total = 312`, `Size = 25`, built with `PageRequest.From(sgpage, 25)`; second with `Param = "sgother"`,
`Total = 40`). The view renders `<partial name="_Pager" model='PagerVm.For(Model.SamplePager, "sgpage")' />` and the second one.
No database.

- [ ] **Step 1: Failing tests**
  - `PagerVmTests`: `Window` for `(Page 1, Pages 13)` = `[1,2,3,4,5]`, `ShowFirst` false, `ShowLast` true; `(7,13)` = `[5..9]`, both true;
    `(13,13)` = `[9..13]`, `ShowLast` false; `(2,3)` = `[1,2,3]`; `(1,1)` → `Visible` false; `FirstRow/LastRow` for
    `For(new Paged<int>(…25 items, 2, 25, 312), "p")` = 26 and 50; for `new PagerVm(13, 13, 302, Size: 25)` = 301 and 302; `Size` 0 → 0/0.
    `Href("/x", Query("a=1&p=4&a=2"), "p", 5)` = `/x?a=1&a=2&p=5`; page 1 → `/x?a=1&a=2`; `Href("/x", Query(""), "p", 1)` = `/x`;
    value `"a b&c"` is escaped (`a%20b%26c`).
  - `StyleGuideTests`: add `"kc-pager"`, `"kc-pager-link"`, `"kc-fold"` (Task 4) to the `Components` list. New test
    `Pager_sample_keeps_other_parameters_and_works_twice`: owner GET `/admin/style?sgpage=3&keep=1` → body contains
    `Rows 51–75 of 312`, an `href` `/admin/style?keep=1&sgpage=2` with `rel="prev"`, `aria-current="page"` on the `3`, a link to
    `sgpage=4`, and the second pager's links contain `sgpage=3` and `sgother=2` (both parameters survive); GET page 1 has no `rel="prev"`
    link and its prev control has `aria-disabled="true"`. Arabic: with the `.AspNetCore.Culture=c=ar|uic=ar` cookie the body contains
    `الصفوف 51–75 من 312` and `class="kc-pager-link kc-pager-edge kc-pager-flip"`.
  - CSS (`Features/SiteCssTests`): batch block markers exist exactly once and are the last block; `.kc-pager-link` declares
    `min-block-size: 44px` and `:focus-visible`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~PagerVmTests|FullyQualifiedName~StyleGuideTests|FullyQualifiedName~SiteCssTests"`; expect FAIL.
- [ ] **Step 3:** Implement `PagerVm`, the partial, CSS, resx, style-guide sample.
- [ ] **Step 4:** Re-run the filter plus `LocalizationTests`; expect PASS (the "no raw colours / every var defined" CSS tests from batch 1 must still pass: use tokens only, `/* raw-ok */` on the one dark-ink line).
- [ ] **Step 5:** Commit `Paging: PagerVm and the shared _Pager`.

### Task 4: `kc-fold` (collapse and expand cards)

**Files:**
- Modify: `Kingshot-Utils/wwwroot/css/site.css` (same batch block, after the pager rules), `Kingshot-Utils/Views/AdminStyleGuide/Index.cshtml`
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs`, `Kingshot-Utils.Tests/Admin/StyleGuideTests.cs`

**Markup contract (exact; no JS):**
```html
<details class="kc-panel kc-fold" [open]>
  <summary class="kc-fold-head">
    <span class="kc-fold-title">Title</span>
    <span class="kc-chip kc-fold-count">128</span>        <!-- optional count chip -->
    <svg class="kc-fold-chevron" aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2"><path d="m9 6 6 6-6 6"/></svg>
  </summary>
  <div class="kc-fold-body">…</div>
</details>
```
Lazy rule (documented in the style guide sample and used by Task 7): a heavy section that starts closed renders **no rows** in
`.kc-fold-body`; it renders a link `<a class="kc-btn kc-btn--ghost" href="?…&open=<id>">` that reloads the page with that section
open and its query run.

**CSS:** `.kc-fold-head` is `display:flex; align-items:center; gap:10px; min-block-size:44px; cursor:pointer; list-style:none;
padding: 10px 14px` with `::-webkit-details-marker{display:none}`; `.kc-fold-title` grows (`flex:1`, `--ks-font-display` in
`:lang(ar)` Reem Kufi inherited); `.kc-fold-chevron` has `transition: transform 200ms var(--ks-ease-out)`; `details[open] > .kc-fold-head
.kc-fold-chevron { transform: rotate(90deg); }`; in RTL the closed chevron points left (`[dir="rtl"] .kc-fold-chevron
{ transform: scaleX(-1); }` and open `scaleX(-1) rotate(90deg)`); `.kc-fold-body { padding: 0 14px 14px; }` and
`details[open] > .kc-fold-body { animation: kc-fold-in 220ms var(--ks-ease-out) both; }` with `@keyframes kc-fold-in
{ from { opacity: 0; transform: translateY(-6px); } to { opacity: 1; transform: none; } }`; `.kc-fold-head:focus-visible` outline 2px
`var(--ks-gold)`. `@media (prefers-reduced-motion: reduce) { .kc-fold-chevron { transition: none; } details[open] > .kc-fold-body
{ animation: none; } }` (inside the batch block; the batch-1 test that every animation is guarded must still pass).

**Style guide sample:** section "Fold" with one open fold (with count chip), one closed fold, and one closed "lazy" fold showing
the `?open=` link pattern.

- [ ] **Step 1: Failing tests:** `SiteCssTests.Fold_has_reduced_motion_guard` (the batch block contains `kc-fold-in` and a
  `prefers-reduced-motion` rule that sets `animation: none` for `.kc-fold-body`); `StyleGuideTests` GET `/admin/style` contains
  `<details class="kc-panel kc-fold"`, `class="kc-fold-head"`, `class="kc-fold-body"`, a fold with `open`, and the lazy link.
- [ ] **Step 2:** Run the same filter as Task 3; expect FAIL.
- [ ] **Step 3:** Implement CSS and sample.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `kc-fold: collapse and expand cards`.

### Task 5: `SummaryCache` and the `request_log` index

**Files:**
- Create: `Kingshot-Utils/Data/SummaryCache.cs`, `Kingshot-Utils/Data/Migrations/0039_request_log_static_utc_index.sql`
- Modify: `Kingshot-Utils/Program.cs` (or the extension that registers `TrafficStats`; register `SummaryCache` as a singleton next to it),
  `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs` (add `"0039_request_log_static_utc_index"` after `"0038_gift_code_expiry_check"`)
- Test: `Kingshot-Utils.Tests/Data/SummaryCacheTests.cs` (new), `MigrationRunnerTests`

**Interfaces:**
```csharp
public sealed class SummaryCache(TimeProvider time)
{
    public const int MaxEntries = 200;   // memory guard; oldest entry dropped first
    public async Task<T> GetOrAddAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory);
    // ttl <= 0: always calls factory and stores nothing. A factory that throws caches nothing.
    // Concurrent callers for the same key share one in-flight factory call.
}
```
Migration (separate statements so MySQL builds in place, as 0019 does):
```sql
-- request_log already has ix_request_log_utc (0013), which serves the window filter. The Traffic summaries always add
-- is_static = 0 (static files are excluded unless asked for), so this covers COUNT(*) and the bucket query from the index alone.
ALTER TABLE request_log ADD KEY ix_request_log_static_utc (is_static, utc);
```
*Planner's call:* the `utc` index the brief asks about **already exists** (`ix_request_log_utc`, migration 0013), so no `utc` index is
added; the new composite is the one the default query shape (`is_static = 0 AND utc >= … AND utc < …`) benefits from.

- [ ] **Step 1: Failing tests**
  - `SummaryCacheTests` with `FakeTimeProvider`: factory runs once for two calls inside the ttl, again after `Advance(ttl + 1s)`;
    `ttl = TimeSpan.Zero` runs it every time; a throwing factory is not cached (second call retries); different keys do not share;
    201 distinct keys keep the count at ≤ 200; two concurrent calls (`Task.WhenAll`) invoke the factory once.
  - `MigrationRunnerTests` expected list includes `0039_…`; add `Assert.Contains` on
    `SELECT index_name FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = 'request_log'` for
    `ix_request_log_static_utc` and `ix_request_log_utc`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SummaryCacheTests|FullyQualifiedName~MigrationRunnerTests"`; expect FAIL.
- [ ] **Step 3:** Implement (`ConcurrentDictionary<string, (DateTimeOffset Expires, Lazy<Task<object>> Task)>`; on add, drop expired and, if over `MaxEntries`, the oldest).
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `SummaryCache and request_log (is_static, utc) index`.

### Task 6: `TrafficStats` bounded

**Files:**
- Modify: `Kingshot-Utils/Traffic/TrafficStats.cs`
- Test: `Kingshot-Utils.Tests/Admin/TrafficBoundsTests.cs` (new); `RequestLogTests`, `IpBlockingTests`, `LikeEscapingTests` keep compiling (they call
  `TrafficStats.RowsAsync(new TrafficQuery(from, to, Ip: …))` and read `.Rows`; keep that shape).

**Interfaces (exact):**
- `TrafficQuery` keeps its current members and drops `public const int PageSize = 50;` for `public int Size { get; init; } = DefaultSize;`
  with `public const int DefaultSize = 50;` (only the test/default fallback; the controller always passes `AdminListPageSize`).
- `public enum TrafficTopKind { Paths, Countries, Devices, Browsers, Systems, Statuses, Ips, Referers }`.
- `TrafficSummary` becomes `record TrafficSummary(TrafficTotals Totals, IReadOnlyList<TrafficBucket> Series, bool Hourly, IReadOnlyDictionary<TrafficTopKind, IReadOnlyList<TrafficTop>> Tops, DateTime AsOfUtc)`;
  a kind that was not requested is **absent** from `Tops` (not an empty list), so the view can tell "not loaded" from "no data".
- `TrafficRows(IReadOnlyList<TrafficRow> Rows, long Total, int Page, int Size)` with `Pages => max(1, ceil(Total / Size))`.
- `TrafficStats(IMySqlDb db, ISiteSettingsService settings, SummaryCache cache, TimeProvider time)`:
  - `Task<TrafficSummary> SummaryAsync(TrafficQuery q, IReadOnlySet<TrafficTopKind> open, CancellationToken ct = default)` — runs exactly
    **2 + open.Count** queries (totals, series, one per open kind). Each result is cached in `SummaryCache` under
    `traffic|<part>|<from:o>|<to:o>|<every filter>` for `SummaryCacheSeconds`.
  - `public static string WithTimeout(string selectSql, int seconds)`: inserts `/*+ MAX_EXECUTION_TIME(<seconds*1000>) */` right after the first `SELECT`.
  - Every summary query and the rows queries go through `WithTimeout(…, SummaryTimeoutSeconds)`. A `MySqlConnector.MySqlException`
    with `Number == 3024` (or the connector's timeout) is rethrown as `public sealed class TrafficTooSlowException : Exception`.
  - `Task<TrafficRows> RowsAsync(TrafficQuery q, CancellationToken ct = default)` unchanged signature. Implementation:
    1. `SELECT COUNT(*) FROM request_log {where}` (not cached; index-only on the default shape).
    2. `q` page is clamped to the last page (`PageRequest.From(q.Page, q.Size).ClampTo(total)`).
    3. Ids first, then rows — avoids sorting wide rows: `SELECT id FROM request_log {where} ORDER BY utc DESC, id DESC LIMIT @take OFFSET @skip`, then
       `SELECT <columns> FROM request_log WHERE id IN @ids ORDER BY utc DESC, id DESC`.
  - `ForTraceAsync` unchanged (trace index exists; a trace has a handful of rows).
  - The old `skip`/`take` anonymous-object fields move to `@skip`/`@take` built from the clamped `PageRequest`.
  - The series loop keeps its 2000-bucket guard; with `TrafficMaxWindowDays` clamped upstream a 90-day daily series is 90 buckets.

- [ ] **Step 1: Failing tests** (`TrafficBoundsTests`, `SiteFactory`, seed 120 rows through `RequestLogWriter.TryWrite` + `FlushAsync` the way `RequestLogTests` does, all inside the last hour, `is_static = 0`)
  - `Every_query_is_windowed_and_the_list_is_limited`: `TrafficStats.BuildSql(q)` (internal, exposed to tests with `InternalsVisibleTo`
    already used by the test project; returns the list of SQL strings it would run for a summary with all kinds open plus the two rows queries) —
    assert **every** string contains `utc >= @from AND utc < @to`, every top-N string contains `LIMIT 10`, the id query contains
    `LIMIT @take OFFSET @skip`, and none of them lacks `request_log` filtering (no `FROM request_log` without a `WHERE`).
  - `Rows_are_paged_in_sql`: `Size = 50`: page 1 → 50 rows, `Total == 120`, `Pages == 3`; page 3 → 20; page 99 → clamped to page 3 (20 rows, `Page == 3`); order is newest first (`Utc` non-increasing).
  - `Summary_runs_only_the_requested_queries`: count queries with a wrapping `IMySqlDb` decorator (test helper `CountingDb : IMySqlDb` that forwards and counts `QueryAsync`/`QuerySingleOrDefaultAsync`/`ExecuteScalarAsync`):
    `open = {}` → 2 queries; `open = {Paths, Ips}` → 4.
  - `Summary_is_cached`: with `SummaryCacheSeconds = 60` and a `FakeTimeProvider`, two identical calls → the second runs 0 queries; after
    `Advance(61s)` it runs again; with `SummaryCacheSeconds = 0` it always runs.
  - `WithTimeout_adds_the_hint`: `WithTimeout("SELECT a FROM t", 8)` == `"SELECT /*+ MAX_EXECUTION_TIME(8000) */ a FROM t"`.
  - `Slow_summary_is_reported`: `SummaryTimeoutSeconds = 1` and a query forced slow with `TrafficStats` test seam
    `internal Func<string,string>? SqlTransform` that appends nothing but, for this test, replaces the totals SQL with
    `SELECT SLEEP(3) AS Requests, 0 AS UniqueIps, 0 AS Users, 0 AS ClientErrors, 0 AS ServerErrors, 0 AS AvgMs` → `TrafficTooSlowException`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~TrafficBoundsTests|FullyQualifiedName~RequestLogTests|FullyQualifiedName~IpBlockingTests|FullyQualifiedName~LikeEscapingTests"`; expect FAIL (compile errors first).
- [ ] **Step 3:** Implement; update the three older test files for the new constructor/record shapes only where they fail to compile.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Traffic: bounded, cached, time-limited, lazy summaries and a paged id-first row list`.

### Task 7: Admin → Traffic page (controller and view)

**Files:**
- Modify: `Kingshot-Utils/Controllers/AdminTrafficController.cs`, `Kingshot-Utils/Views/AdminTraffic/Index.cshtml`,
  `Kingshot-Utils/wwwroot/css/site.css` (batch block: only what is new, e.g. `.kc-fold-lazy`; delete CSS for `.rank-grid` wrappers that stop being used, keep `.rank-*` row styles), both `.resx` (batch block)
- Test: `Kingshot-Utils.Tests/Admin/TrafficPageTests.cs` (new); existing `RequestLogTests.Traffic_page_is_owner_only_and_shows_totals_rows_and_filters` must keep passing (update only changed markup assertions; list them in the commit message)

**Function checklist (every function stays; where it lives now):**

| Old function | Now |
|---|---|
| Range select 24h/7d/30d/90d/custom, From/To | unchanged form; custom range clamped to `TrafficMaxWindowDays` |
| Filters ip, path, status, country, user, bot, method, include-static | unchanged "More filters" |
| Six total tiles (`data-stat="requests|ips|users|4xx|5xx|ms"`) | unchanged, always loaded |
| Per-hour/per-day chart + "as table" view | unchanged, always loaded |
| Eight ranked lists (pages, countries, devices, browsers, systems, statuses, IPs, referers) with click-to-filter | each is a `kc-fold`; closed by default; opened by `?open=paths,countries,…`; only open ones query |
| Request table with 17 columns, trace link, UA fold, block-IP action | unchanged markup, `data-traffic-row` added on each `<tr>` |
| "Total" line (`data-traffic-total`) | unchanged |
| Old prev/next nav (`admin-user-pager`) | `_Pager` with `Param="page"`, size `AdminListPageSize` |
| Request-log settings form (`/admin/traffic/settings`) | unchanged |
| Flash messages `saved`, `range` | unchanged |

**Interfaces:**
- `TrafficFilterForm` gets `public string? Open { get; set; }` (comma list of kind names, case-insensitive; unknown names ignored; max 8).
- `AdminTrafficController.OpenKinds(string? open)` (public static) → `IReadOnlySet<TrafficTopKind>`.
- `AdminTrafficController.Url(...)` keeps its signature and also emits `open` when set (rank-link clicks keep the open folds).
- `ToQuery(form, nowUtc)` → also takes `int maxWindowDays` and `int pageSize`; if the range (preset or custom) is wider than
  `maxWindowDays`, `from` becomes `to - maxWindowDays` and `AdminTrafficPageModel` gets `bool Clamped`. New signature:
  `internal static TrafficQuery ToQuery(TrafficFilterForm f, DateTime nowUtc, int maxWindowDays, int pageSize, out bool clamped)`.
- `AdminTrafficPageModel(TrafficFilterForm Form, TrafficQuery Query, TrafficSummary Summary, TrafficRows Rows, SiteSettings Settings, string? Done, string? Error, bool Clamped, bool TooSlow)`.
- `Index` catches `TrafficTooSlowException` and renders the page with an empty-looking summary (`Totals` zero, `Series` empty, `Tops` empty), `TooSlow = true`; the filters and settings form still render.
- View: the rows get `<partial name="_Pager" model='PagerVm.For(new Paged<TrafficRow>(Model.Rows.Rows, Model.Rows.Page, Model.Rows.Size, Model.Rows.Total))' />`
  above and below the table; each ranked list is `<details class="kc-panel kc-fold" open="@isOpen">`; when closed: body shows the lazy link
  (`L["Admin.Traffic.LoadList"]`) to `AdminTrafficController.Url(f, ("open", <current open + this kind>), ("page", null))`; a count chip shows the number of rows once loaded.
  Footer line under the summary: `L["Admin.Traffic.AsOf"]` with `AsOfUtc` (so a cached result is honest about its age).

**Resource keys:** `Admin.Traffic.Clamped` `The range was cut to the last {0} days. Change the limit in Admin → Settings → Lists and page weight.` /
`تم اقتصار المدى على آخر {0} يومًا. غيّر الحد من الإدارة ← الإعدادات ← القوائم وثقل الصفحات.`;
`Admin.Traffic.TooSlow` `That summary took too long and was stopped to protect the server. Pick a shorter range or add a filter.` /
`استغرق هذا الملخص وقتًا طويلًا فتم إيقافه لحماية الخادم. اختر مدى أقصر أو أضف مرشّحًا.`;
`Admin.Traffic.AsOf` `Summary as of {0} UTC` / `الملخص حتى {0} بالتوقيت العالمي`;
`Admin.Traffic.LoadList` `Show this list` / `إظهار هذه القائمة`;
`Admin.Traffic.LoadListHint` `Closed lists are not counted until you open them.` / `لا تُحسب القوائم المغلقة إلا عند فتحها.`.

- [ ] **Step 1: Failing tests** (`TrafficPageTests`, owner session from `AdminSession.SignedInAsync`, 120 seeded rows)
  - `Default_view_runs_two_summary_queries_and_shows_one_page`: set `AdminListPageSize = 25`; GET `/admin/traffic`: exactly 25 `data-traffic-row`
    elements, `data-traffic-total="120"`, a `kc-pager` nav whose rows text is `Rows 1–25 of 120`, the eight folds are present and **none has the `open` attribute**,
    none contains an `rank-row`, and the counting DB saw 2 summary queries + 2 rows queries + 1 count.
  - `Open_param_loads_only_that_list`: GET `/admin/traffic?open=paths` → the Paths fold has `open` and `rank-row` elements; the Countries fold has no rows and has the lazy link whose `href` contains `open=paths%2Ccountries` (or `open=paths,countries` as encoded by `Url`).
  - `Page_two_keeps_filters`: GET `/admin/traffic?status=200&page=2` → the pager's prev link contains `status=200` and has no `page=` (page 1 is clean); page 99 renders the last page, not an error.
  - `Wide_custom_range_is_clamped`: `TrafficMaxWindowDays = 30`; GET `/admin/traffic?range=custom&from=2020-01-01&to=2026-11-23` → `Clamped` notice text present (`Admin.Traffic.Clamped` with 30) and the query's `FromUtc` is within 30 days of `ToUtc`; unit-test `ToQuery` directly for 90d with `maxWindowDays = 30` → clamped true; 24h with 30 → false.
  - `Too_slow_shows_a_notice_not_a_500`: register a `TrafficStats` whose `SummaryAsync` throws `TrafficTooSlowException` (test double through `SiteFactory` service override) → 200 with `Admin.Traffic.TooSlow` text, filters form and settings form still present.
  - `Owner_only`: anonymous GET `/admin/traffic` redirects/401 as before (existing test stays).
  - `OpenKinds_parses`: `"paths, IPS,nope"` → `{Paths, Ips}`.
  - Arabic render: the cookie culture `ar` GET contains `الصفوف 1–25 من 120` and `dir="rtl"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~TrafficPageTests|FullyQualifiedName~RequestLogTests"`; expect FAIL.
- [ ] **Step 3:** Implement controller then view. The controller reads `settings.AdminListPageSize`, `TrafficMaxWindowDays`; passes `OpenKinds(form.Open)`.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Admin → Traffic: windowed, lazy, paged`.

### Task 8: Other dangerous summaries (audit rows 2 and 3)

**Files:**
- Modify: `Kingshot-Utils/Crawler/CrawlerJob.cs` (`StatsAsync`), `Kingshot-Utils/MightPulse/ApiCallLog.cs` (`SummaryAsync`), and their constructors to take `SummaryCache` and `ISiteSettingsService` if they lack them
- Test: `Kingshot-Utils.Tests/Admin/SummaryCachingTests.cs` (new)

**Interfaces:** signatures unchanged. `CrawlerJob.StatsAsync` wraps **only** the `crawl_queue` `GROUP BY kind` query in
`cache.GetOrAddAsync("crawler|kinds", TimeSpan.FromSeconds(settings.SummaryCacheSeconds), …)` (the cheap state reads stay live).
`ApiCallLog.SummaryAsync(from, to)` caches its whole result under `usage|<from rounded down to the minute:o>|<to rounded down to the minute:o>`; callers pass
`now.AddSeconds(1)`, so rounding is what lets repeat views hit the cache. Ttl = `SummaryCacheSeconds`.

- [ ] **Step 1: Failing tests:**
  - Crawler: insert 3 `crawl_queue` rows of kind `player`, call `StatsAsync`, insert 2 more, call again → still 3 (cached); after advancing the fake clock past the ttl → 5; with `SummaryCacheSeconds = 0` → always fresh.
  - Usage: seed `api_calls` rows; `SummaryAsync(t, t.AddHours(1))` twice, second runs zero queries (counting DB); a different minute range runs again; `SummaryCacheSeconds = 0` always runs. The existing `ApiUsageTests` (charged counts) keep passing.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SummaryCachingTests|FullyQualifiedName~ApiUsageTests|FullyQualifiedName~CrawlerAdmin"`; expect FAIL.
- [ ] **Step 3:** Implement. Do not add a timeout here (*Planner's call*: the cache removes the repeat cost; the timeout is Traffic-only for now).
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Cache the crawler queue and API usage summaries`.

### Task 9: Whole-suite check, screenshots, PR notes

- [ ] **Step 1:** Run the full suite in the background: `dotnet test --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; fix regressions
  (expected touch points: `AdminPageTests.Form()`, `MigrationRunnerTests`, `StyleGuideTests`, `RequestLogTests` traffic assertions).
- [ ] **Step 2:** Run the app: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`.
  Playwright screenshots at 390 and 1280, `en` and `ar`, into `.superpowers/shots/batch-1b/` (git-ignored): `/admin/style` (pager, two pagers, folds);
  `/admin/traffic` and `/admin/traffic?open=paths` (both need the owner session and `request_log` rows: list them for the owner if sign-in or rows
  cannot be created locally); `/admin?tab=settings` (new fold). Check: 44px targets, focus ring on pager links and fold heads, Arabic mirroring, reduced motion.
- [ ] **Step 3:** Write the PR body: summary; this plan's audit table (rows 4–16 and 19 are the hand-off list for batches 3, 5, 6, 9, 10, 11, 12 — name the row numbers);
  "every list on the pages this batch touches": Traffic request list = pager (`AdminListPageSize`), eight ranked lists = lazy folds of ≤ 10 rows, chart = ≤ `TrafficMaxWindowDays` daily or ≤ 72 hourly buckets,
  `/admin/style` samples = fixed; the owner note: "run migration 0039 happens at startup (builds one index on `request_log`); consider lowering request-log retention if the table is large".
  End with the attribution lines from the session.
- [ ] **Step 4:** Commit any fixes; do not push, do not merge.
