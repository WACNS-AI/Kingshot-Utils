# Kingdom Command, Batch 6: Gift codes, watchlist, quiet members — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Redesign `/gift-codes`, `/gift-codes/me`, `/watchlist` and `/history/quiet` in the Kingdom Command look
(hero panel, code cards, feed rows, folds), keep every function, fix the long-code wrap, and bound every list that can
grow (active codes, past codes, watchlist, the quiet members' three groups).

**Architecture:** Same controllers, routes, gates and POST endpoints. New *store* methods return `Paged<T>` from SQL
(`COUNT(*)` + `LIMIT @Size OFFSET @Offset`); controllers build a `PageRequest` from a query parameter and
`SiteSettings.ListPageSize`; views render `_Pager` and `kc-fold`. One delimited CSS block and one resx block.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper/MySQL (tests run on the real test DB through `SiteFactory`),
xUnit, Playwright for screenshots.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 6.2, 6.5, 6.7, 8; Appendix A "6").

## Global Constraints

- Worktree `.claude/worktrees/kc-gifts`, branch `feature/kc-gifts`, stacked on batch 1b (`feature/kc-paging`).
  **Batch 1b is not merged when this plan is written.** This batch only *consumes* what 1b builds, with exactly these
  names and no others: `Kingshot_Utils.Paging.PageRequest` (`From(int? page, int size)`, `Offset`, `Page`, `Size`),
  `Kingshot_Utils.Paging.Paged<T>` (`Items`, `Page`, `Size`, `Total`, `Pages`, `HasPrev`, `HasNext`, `IsEmpty`,
  `FirstRow`, `LastRow`), `Views/Shared/_Pager.cshtml` with model `PagerVm` built by `PagerVm.For(paged, "param")`,
  `SiteSettings.ListPageSize`, and the `kc-fold` markup `<details class="kc-panel kc-fold"><summary class="kc-fold-head">
  …</summary><div class="kc-fold-body">…</div></details>` (spec 6.7). If a name differs when the branch is rebased,
  fix the call sites, never re-implement the helper. Never write a second pager.
- One PR, never merged (merge deploys). Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`;
  full suite once at the end in the background.
- CSS: all new CSS goes in ONE block at the very end of `site.css`:
  `/* ==== kc batch 6: gifts, watchlist, quiet ==== */` … `/* ==== end kc batch 6 ==== */`.
  Delete the old rules these pages no longer use (listed in Task 2). Strings: ONE block at the end of both resx files:
  `<!-- kc batch 6 -->` … `<!-- end kc batch 6 -->`. No new JS, no jQuery (the existing `data-copy` and `data-countdown`
  handlers in `site.js` are reused as they are).
- Everything configurable: the only number that matters (rows per page) is `SiteSettings.ListPageSize`. The one new
  setting is `GiftCodesShowPast` (Task 1). Nothing else is hard-coded.
- Keep these hooks other tests rely on: `data-giftcode`, `data-giftcode-new`, `data-giftcode-no-expiry` (exact markup
  `data-giftcode-no-expiry title="No expiry announced">—</span>`), `data-giftcodes-intro`, `data-giftcodes-empty`,
  `data-giftcodes-auto`, `data-giftcodes-official`, `data-copy`; Me page: `data-me-notice`, `data-me-paused`,
  `data-me-needs-link`, `data-me-own-id`, `data-me-register`, `data-me-player`, `data-me-paused-id`, `data-me-reregister`,
  `data-me-no-codes`, `data-me-code`, `data-me-status`, `data-me-redeem`, `data-me-remove`; watchlist:
  `data-watchlist="alliance|player"`, `data-watchlist-empty`, `data-quiet-link`; quiet: `data-quiet-none`,
  `data-quiet-empty`, `data-quiet-group="quiet|signals|nodata"`.
- Quality bar (spec 8): 390 and 1280, English and Arabic (RTL), AA, 44px targets, visible focus, reduced motion. Codes,
  IDs and numbers stay `dir="ltr"`.

## Lists on these pages and how each is bounded (spec 6.7; copy into the PR body)

| Page | List | Bound |
|---|---|---|
| `/gift-codes` | Active codes | SQL page, param `page`, `ListPageSize` |
| `/gift-codes` | Past codes (ended, expired) | `kc-fold`, starts closed, **query runs only when `?open=past` or `?past=N` is present**, SQL page, param `past` |
| `/gift-codes/me` | The player's codes | SQL page over active codes, param `page`; the player's results are fetched only for those code ids |
| `/watchlist` | Alliances, Players | Two SQL pages, params `ap` and `pp`; per-row 7-day change is looked up only for the visible rows (at most `ListPageSize` each) |
| `/history/quiet` | Alliance picker | Fixed: home + watched alliances (watchlist is owner-curated; `<select>`, not a list of rows) |
| `/history/quiet` | Quiet / Recent signals / Not enough data | One alliance's current roster (the roster *is* the bound; all history queries are limited to the window `from` date). Classification needs every member's series, so the three groups are classified in memory and then **paged** (params `qp`, `sp`, `np`). Reliability (event sign-up) lookup runs only for the members on visible pages. Signals and Not-enough-data are `kc-fold`s that start closed and carry no rows or reliability query until `?open=signals` / `?open=nodata` (or their page param) is present. |

*Planner's call:* the quiet list cannot be cut in SQL because "quiet" is computed from each member's time series
(`HistoryMath.Quietness`). The SQL inputs are already bounded (one roster, one window), so the cut happens after
classification, and the expensive per-row work (reliability) happens only for the visible rows. Stated in the PR.

## Review Focus

1. **"FORTHEKINGDOM" (13 chars) and a 40-char code**: one line, never wrapped, every card in a row the same height. Pinned in Task 3 (markup carries `--kc-len`) and Task 2 (CSS test) and measured in Task 8.
2. **Visitor opens page 2 of a list that shrank to one page**: page clamps to the last page, no empty page, no 500. Pinned in Tasks 1, 4, 5, 6.
3. **Past codes fold closed**: the past-codes query must not run. Pinned in Task 3 (test with a counting store).
4. **Gift status needs sign-in**: `/gift-codes/me` redirects anonymous visitors to `/signin`; the public list shows no one's ID. Pinned in Task 4 (existing test kept).
5. **Owner switched `GiftCodesShowPast` off**: no past-codes fold at all, and `?open=past` shows nothing extra. Pinned in Task 3.

## Function checklist (every function on the old pages and where it lives now)

| Old function | Now |
|---|---|
| Gift list: title, owner intro or built-in lede, preview text | Same view, hero panel top (Task 3) |
| Active code cards, tap to copy (`data-copy`, copy status line from `site.js`) | `kc-code-card` (Task 3) |
| New badge inside the owner's window, expiry in UTC with local time (`data-local="both"`), no-expiry dash | Same data, same hooks, in the card (Task 3) |
| Empty state | Same notice (Task 3) |
| Auto-redeem notice and link to `/gift-codes/me` (feature-gated) | Kept below the list (Task 3) |
| "How to redeem" line with the official page link | Kept (Task 3) |
| Me: back link, notices, runs-paused warning, needs-link, register form, re-register, status header, paused chips, per-code chips, redeem-now, remove ID | Same, in `kc-panel`s; code list paged; remove ID in a `kc-fold` (Task 4) |
| Me: sign-in gate, owner can view any ID, `not-yours` notice | Controller untouched (Task 4) |
| Watchlist: alliance and player tables, name links, power, 7-day change (`_Change`), "n/a" marks, owner Remove button, empty states, quiet-members link (Nov 15 audit fix: quiet link) | Feed rows, same data, same hooks (Task 5) |
| Quiet: not-logins notice, alliance picker, alliance heading link, three groups with count, help, member link, power, last signal day, reliability or n/a | Same, groups are folds, paged (Task 6) |
| Claim-by-screenshot ticket flow | Not on these pages (Account, batch 7); nothing changes here |

---

### Task 1: Paged store methods and the one setting

**Files:**
- Modify: `Kingshot-Utils/GiftCodes/GiftCodeStore.cs`, `Kingshot-Utils/GiftCodes/Redeem/GiftRedeemService.cs`,
  `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Controllers/AdminGiftCodesController.cs`
  (`GiftCodeSettingsForm` and `SaveSettings` only), `Kingshot-Utils/Views/AdminGiftCodes/Index.cshtml` (one checkbox next to
  the "new badge hours" field).
- Test: `Kingshot-Utils.Tests/GiftCodes/GiftCodePagingTests.cs` (new).

**Interfaces (produces, exact):**
```csharp
// GiftCodeStore
public sealed record ActiveSummary(long Total, DateTime? SoonestExpiryUtc);
public Task<Paged<GiftCode>> ActivePagedAsync(PageRequest page, CancellationToken ct = default);   // same WHERE/ORDER as ActiveAsync
public Task<ActiveSummary> ActiveSummaryAsync(CancellationToken ct = default);                      // COUNT(*), MIN(expires_utc) over active
public Task<Paged<GiftCode>> PastPagedAsync(PageRequest page, CancellationToken ct = default);     // status IN ('ended','expired'),
                                                                                                    // ORDER BY COALESCE(ended_utc, expires_utc, first_seen_utc) DESC, id DESC
// GiftRedeemService
public Task<IReadOnlyList<RedemptionRow>> ResultsForAsync(string governorId, IReadOnlyCollection<long> codeIds, CancellationToken ct = default); // WHERE code_id IN @codeIds; empty ids -> empty list, no query
public Task<(long Claimed, long Total)> ClaimProgressAsync(string governorId, CancellationToken ct = default); // Claimed = rows with status IN ('success','already') on ACTIVE codes; Total = active codes
// SiteSettings
public bool GiftCodesShowPast { get; init; } = true;   // "Show past codes on the public page"
```
`ActiveAsync` and the old `ResultsForAsync(string, ct)` stay (the job, the admin pages and other tests call them).
Page clamping: if `page.Page` is beyond the last page, re-query the last page (compute `Total` first, then
`PageRequest.From(Math.Min(page.Page, pages), page.Size)`), so the result never has an empty page when `Total > 0`.

- [ ] **Step 1: Failing tests** in `GiftCodePagingTests` (use `GiftCodeEnv`; helper `Add(n)` calls `env.Codes.AddByOwnerAsync($"CODE{i:000}", null)` after `env.Clock.Advance(1 min)` so order is deterministic):
```csharp
[Fact] public async Task Active_page_is_bounded_and_counted()
{
    using var env = new GiftCodeEnv();
    for (var i = 1; i <= 30; i++) { env.Clock.Advance(TimeSpan.FromMinutes(1)); await env.Codes.AddByOwnerAsync($"CODE{i:000}", null); }
    var p = await env.Codes.ActivePagedAsync(PageRequest.From(2, 10));
    Assert.Equal(10, p.Items.Count); Assert.Equal(30, p.Total); Assert.Equal(3, p.Pages);
    Assert.Equal("CODE020", p.Items[0].Code); // newest first: page 1 is 030..021
}
[Fact] public async Task Page_past_the_end_returns_the_last_page()
{ /* 12 codes, From(9, 10) -> Page == 2, Items.Count == 2 */ }
[Fact] public async Task Summary_reports_total_and_soonest_expiry()
{ /* one code expiring 2026-12-31, one 2026-12-01, one none -> Total 3, SoonestExpiryUtc 2026-12-01 */ }
[Fact] public async Task Past_page_holds_only_ended_and_expired_newest_first()
{ /* add 3, End one (EndAsync), one expiry in the past then ExpireDueAsync; Total == 2; the active one is absent; a rejected one (RecordFoundAsync publish:false then RejectAsync) is absent */ }
[Fact] public async Task Results_for_codes_only_reads_the_given_ids()
{ /* register player via env's GiftCodePlayers, queue results for 3 codes, ResultsForAsync(gid, [id1]) -> 1 row; ResultsForAsync(gid, []) -> empty */ }
[Fact] public async Task Settings_roundtrip_GiftCodesShowPast()
{ /* default true; Configure(s => s with { GiftCodesShowPast = false }); reload -> false */ }
```
- [ ] **Step 2:** Run `--filter FullyQualifiedName~GiftCodePagingTests`; expect FAIL (compile).
- [ ] **Step 3:** Implement. SQL shape (both pages): `SELECT COUNT(*) FROM gift_codes WHERE <cond>` via `ExecuteScalarAsync<long>`, then
  `SELECT {Columns} FROM gift_codes WHERE <cond> ORDER BY … LIMIT @Size OFFSET @Offset` with `new { now, Size = req.Size, Offset = req.Offset }`.
  Add the setting; add `ShowPast` (bool) to `GiftCodeSettingsForm.From` and the save path; a checkbox
  `name="ShowPast"` labelled `Admin.GiftCodes.Set.ShowPast` with help `Admin.GiftCodes.Set.ShowPastHelp` (strings in Task 2).
- [ ] **Step 4:** Re-run the filter plus `FullyQualifiedName~GiftCodesPagesTests|FullyQualifiedName~GiftCodeStoreTests`; expect PASS.
- [ ] **Step 5:** Commit `Gift codes: paged active and past queries, show-past setting`.

### Task 2: Strings and the CSS block

**Files:**
- Modify: `Kingshot-Utils/Resources/SharedResource.resx`, `Kingshot-Utils/Resources/SharedResource.ar.resx`,
  `Kingshot-Utils/wwwroot/css/site.css`.
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (add three tests; the file exists from batch 1).

**Interfaces (produces):** the resource keys below (English | Arabic), inside `<!-- kc batch 6 -->`…`<!-- end kc batch 6 -->`:

| Key | English | Arabic |
|---|---|---|
| `GiftCodes.Hero.Active` | Active codes | الرموز النشطة |
| `GiftCodes.Hero.Soonest` | Next to expire | أقرب انتهاء |
| `GiftCodes.Hero.NoneExpire` | No expiry announced | لا يوجد موعد انتهاء معلن |
| `GiftCodes.Past.Title` | Past codes | الرموز السابقة |
| `GiftCodes.Past.Help` | Ended or expired. They no longer work. | رموز منتهية أو منقضية، ولم تعد صالحة. |
| `GiftCodes.Past.Empty` | No past codes yet. | لا توجد رموز سابقة بعد. |
| `GiftCodes.Past.Ended` | Ended | انتهى |
| `GiftCodes.Past.Show` | Show past codes | عرض الرموز السابقة |
| `GiftCodes.Past.ListLabel` | Past gift codes | رموز الهدايا السابقة |
| `GiftCodes.Me.CodesTitle` | Your codes | رموزك |
| `GiftCodes.Me.Progress` | {0} of {1} codes claimed | تمت المطالبة بـ {0} من {1} رمزًا |
| `Watchlist.Hero.Summary` | Watching {0} alliances and {1} players | تتم متابعة {0} تحالفًا و{1} لاعبًا |
| `Watchlist.Rank` | Power {0} | القوة {0} |
| `Quiet.Hero.Summary` | {0} quiet · {1} with recent signals · {2} without enough data | {0} صامتون · {1} بإشارات حديثة · {2} بلا بيانات كافية |
| `Quiet.Fold.Load` | Show these {0} members | عرض هؤلاء الأعضاء ({0}) |
| `Admin.GiftCodes.Set.ShowPast` | Show past codes on the public page | عرض الرموز السابقة في الصفحة العامة |
| `Admin.GiftCodes.Set.ShowPastHelp` | Adds a closed "Past codes" section below the list. | يضيف قسمًا مطويًا بعنوان «الرموز السابقة» أسفل القائمة. |

**CSS block contents (exact class names; all colours from `--ks-*` tokens, no raw hex):**
- `.kc-codes` — `display:grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 16rem), 1fr)); grid-auto-rows: 1fr; gap: 12px; list-style:none; margin:0; padding:0;` (`grid-auto-rows: 1fr` makes every card in the list the same height).
- `.kc-code-card` — `container-type: inline-size; display:flex; flex-direction:column; gap:8px; padding:12px; border:1px solid var(--ks-line); border-radius:var(--ks-radius-lg); background:var(--ks-panel); min-block-size: 8.5rem;` and `.kc-code-card--new { border-color: var(--ks-line-gold); }`, `.kc-code-card--claimed { opacity:.8 }`, `.kc-code-card--past { opacity:.7 }`.
- `.kc-code-copy` — the copy button: `display:flex; align-items:center; justify-content:space-between; gap:10px; min-block-size:52px; padding:8px 12px; border:1.5px dashed var(--ks-gold-deep); border-radius:var(--ks-radius); background:transparent; color:var(--ks-text); text-align:start; cursor:pointer;` hover/`:focus-visible` solid gold border plus a `outline: 2px solid var(--ks-gold-bright); outline-offset: 2px`.
- `.kc-code-text` — **the wrap fix**: `font-family:var(--ks-font-mono); font-variant-numeric:tabular-nums; font-weight:600; letter-spacing:.02em; white-space:nowrap; overflow:hidden; font-size: clamp(.8rem, calc(86cqi / (var(--kc-len, 12) * .68)), 1.375rem);` (a mono glyph is about .6em wide plus .02em spacing, so the code always fits the card's inner width on one line; a 13-char code stays at the max size on a 16rem card, a 40-char code shrinks).
- `.kc-code-hint` — `font-size:.8125rem; color:var(--ks-text-mute); display:inline-flex; gap:4px; align-items:center;` icons use `stroke:currentColor`; `[data-copied]` swaps copy/check icons (same rules as the old `.giftcode-copy[data-copied]`), and turns the hint `var(--ks-win)`.
- `.kc-code-meta` — `display:flex; flex-wrap:wrap; align-items:center; gap:6px 12px; margin:0; min-block-size:2.75rem;` (two lines reserved so a card with a "New" chip is not taller than one without).
- `.kc-hero-stats` — `display:grid; grid-template-columns: repeat(auto-fit, minmax(9rem, 1fr)); gap:12px;` used inside `.kc-hero` for the top facts.
- `.kc-fold-link` — a fold head that is a link (closed fold with nothing loaded yet): same box as `.kc-fold-head` (`display:flex; justify-content:space-between; min-block-size:44px; align-items:center; padding:12px 16px; color:var(--ks-text); text-decoration:none;`), chevron `›` drawn with a CSS mask-free border triangle that points inline-end and mirrors under `[dir=rtl]`.
- `.kc-watch-row` — `.kc-feed-row` variant: grid `auto 1fr auto auto`, collapses to two rows under 30rem; `.kc-watch-power` mono, `.kc-watch-remove` 44px target.
- `.kc-quiet-row` — feed-style row: name (link), then a meta line "power · last signal · reliability", `min-block-size:56px`.

**Old CSS to delete** (these pages were the only users; grep each name in `Views/` first and keep it if anything else uses it):
`.giftcode-list`, `.giftcode`, `.giftcode-copy` and its `:hover/:focus-visible/[data-copied]/svg/.copy-done` rules,
`.giftcode-code`, `.giftcode-copy-hint`, `.giftcode-meta`, `.giftcode-expiry`, `.giftcode--claimed`, `.giftcode-auto`
(keep `.giftcode-admin-actions`, `.giftcode-admin-grid`: batch 9 owns them), `.giftcode-redeem` (re-declare in the block
if still used), `.watch-form` (re-declare inside `.kc-watch-remove`).

- [ ] **Step 1: Failing tests** in `SiteCssTests`:
```csharp
[Fact] public void Batch6_block_is_delimited_and_last()
{
    var css = File.ReadAllText(CssPath);
    var start = css.IndexOf("/* ==== kc batch 6: gifts, watchlist, quiet ==== */", StringComparison.Ordinal);
    var end = css.IndexOf("/* ==== end kc batch 6 ==== */", StringComparison.Ordinal);
    Assert.True(start > 0 && end > start);
}
[Fact] public void Gift_code_text_never_wraps_and_cards_share_a_height()
{
    var css = File.ReadAllText(CssPath);
    var text = Regex.Match(css, @"\.kc-code-text\s*\{[^}]*\}").Value;
    Assert.Contains("white-space: nowrap", text);
    Assert.Contains("var(--kc-len", text);
    Assert.DoesNotContain("overflow-wrap", text);
    Assert.Contains("grid-auto-rows: 1fr", Regex.Match(css, @"\.kc-codes\s*\{[^}]*\}").Value);
}
[Fact] public void Old_gift_card_rules_are_gone()
{
    var css = File.ReadAllText(CssPath);
    Assert.DoesNotContain(".giftcode-list", css);
    Assert.DoesNotContain(".giftcode-copy", css);
}
```
  (`SiteCssTests` already has the existing "every `var(--ks-…)` is defined" and "no raw colours" tests; they must keep passing, so use only existing tokens.)
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteCssTests`; expect the three new tests FAIL.
- [ ] **Step 3:** Add the resx blocks (both files, same key order), add the CSS block at the very end, delete the old rules.
- [ ] **Step 4:** Re-run the filter; expect PASS. Also run `FullyQualifiedName~LocalizationTests` (a test checks `.ar.resx` has every key): PASS.
- [ ] **Step 5:** Commit `Batch 6: strings and CSS block`.

### Task 3: Public gift codes page

**Files:**
- Modify: `Kingshot-Utils/Controllers/GiftCodesController.cs` (`GiftCodeCard`, `GiftCodesPageVm`, `Index` only),
  `Kingshot-Utils/Views/GiftCodes/Index.cshtml`.
- Test: `Kingshot-Utils.Tests/GiftCodes/GiftCodesPagesTests.cs` (update and add).

**Interfaces:**
- Produces:
```csharp
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew);                // unchanged
public sealed record GiftCodesPageVm(
    Paged<GiftCodeCard> Codes,            // active, paged
    ActiveSummary Summary,                // hero numbers
    Paged<GiftCodeCard>? Past,            // null when closed-and-not-loaded or ShowPast is off
    bool ShowPast,                        // fold exists at all
    bool PastOpen,                        // ?open=past or ?past present
    long? PastTotal,                      // only known when Past was loaded
    string RedeemPageUrl, string? Intro, bool AutoRedeem);
```
  `Index(int? page, int? past, string? open, CancellationToken ct)`: `size = s.ListPageSize`; `PastOpen = open == "past" || past is not null`;
  `Past` is loaded only when `s.GiftCodesShowPast && PastOpen`. Past cards use `IsNew=false`.
- Consumes: `PageRequest.From(page, size)`, `PagerVm.For(paged, "page")`, `PagerVm.For(past, "past")`.

**Markup (exact structure):**
```cshtml
<section class="kc-hero kc-rise" aria-labelledby="gc-title"> <span class="kc-sheen" aria-hidden="true"></span>
  <h1 class="page-title" id="gc-title">@L["GiftCodes.Title"]</h1>
  (intro or lede paragraph, same hooks as today)
  <div class="kc-hero-stats">
    <div class="kc-count"><span class="kc-count-label">@L["GiftCodes.Hero.Active"]</span><span class="kc-count-value">@Model.Summary.Total</span></div>
    <div class="kc-count"><span class="kc-count-label">@L["GiftCodes.Hero.Soonest"]</span>
       <span class="kc-count-value">@(soonest is { } e ? <time data-countdown datetime="...Z">--:--:--</time> : L["GiftCodes.Hero.NoneExpire"])</span></div>
  </div>
</section>
<ul class="kc-codes" aria-label="@L["GiftCodes.ListLabel"]">
 <li class="kc-code-card kc-rise [kc-code-card--new]" data-giftcode="@c.Code" style="--kc-delay:@(i*40)ms">
   <button type="button" class="kc-code-copy" data-copy="@c.Code" aria-label="@L["Copy.Label", c.Code]">
     <code class="kc-code-text" dir="ltr" style="--kc-len:@c.Code.Length">@c.Code</code>
     <span class="kc-code-hint" aria-hidden="true">(copy icon, check icon, @L["GiftCodes.TapToCopy"])</span></button>
   <p class="kc-code-meta"> (new chip with data-giftcode-new) + expiry span exactly as today </p>
 </li></ul>
<partial name="_Pager" model="PagerVm.For(Model.Codes, "page")" />
```
  Stagger delay `min(i*40, 400)` ms (batch 1 rule). After the pager: the auto-redeem notice and the redeem line, unchanged. Past section, when `Model.ShowPast`:
  `<details class="kc-panel kc-fold" data-giftcodes-past @(PastOpen ? "open" : "")>`; summary `kc-fold-head` with title and, when loaded,
  a `kc-chip` count. Body: if `Past is null` a `kc-fold-link` anchor `href="/gift-codes?open=past"` text `GiftCodes.Past.Show` (reaches here only when JS-less user opens the fold: one tap loads it). If loaded and empty: `GiftCodes.Past.Empty`; else help line + `<ul class="kc-codes" aria-label="@L["GiftCodes.Past.ListLabel"]">` of `kc-code-card kc-code-card--past` cards (same markup, chip `GiftCodes.Past.Ended` instead of "New", hook `data-giftcode-past="@c.Code"` and **no** `data-giftcode` so existing tests keep counting only active codes) + `PagerVm.For(past, "past")`.

- [ ] **Step 1: Failing tests** (add to `GiftCodesPagesTests`; update where noted):
```csharp
[Fact] public async Task Long_codes_are_sized_by_length_and_stay_on_one_line()
{
    using var env = new GiftCodeEnv();
    await env.Codes.AddByOwnerAsync("FORTHEKINGDOM", null);
    await env.Codes.AddByOwnerAsync("A" + new string('B', 39), null);
    var html = await GetHtml(env, "/gift-codes");
    Assert.Contains("style=\"--kc-len:13\"", html);
    Assert.Contains("style=\"--kc-len:40\"", html);
    Assert.DoesNotContain("giftcode-copy", html);   // old markup gone
}
[Fact] public async Task Active_codes_are_paged_by_the_list_page_size()
{
    using var env = new GiftCodeEnv();
    await env.Configure(s => s with { ListPageSize = 5 });
    for (var i = 1; i <= 12; i++) { env.Clock.Advance(TimeSpan.FromMinutes(1)); await env.Codes.AddByOwnerAsync($"CODE{i:000}", null); }
    var p1 = await GetHtml(env, "/gift-codes");
    Assert.Equal(5, Regex.Matches(p1, "data-giftcode=\"").Count);
    var p3 = await GetHtml(env, "/gift-codes?page=3");
    Assert.Equal(2, Regex.Matches(p3, "data-giftcode=\"").Count);
    var p9 = await GetHtml(env, "/gift-codes?page=9");   // clamps to the last page, 200
    Assert.Equal(2, Regex.Matches(p9, "data-giftcode=\"").Count);
}
[Fact] public async Task Closed_past_fold_does_not_load_past_codes()
{
    using var env = new GiftCodeEnv();
    await env.Codes.AddByOwnerAsync("OLD0001", null); var old = await env.Codes.FindAsync("OLD0001");
    await env.Codes.EndAsync(old!.Id);
    var closed = await GetHtml(env, "/gift-codes");
    Assert.Contains("data-giftcodes-past", closed);
    Assert.DoesNotContain("data-giftcode-past=\"OLD0001\"", closed);
    Assert.Contains("href=\"/gift-codes?open=past\"", closed);
    var open = await GetHtml(env, "/gift-codes?open=past");
    Assert.Contains("data-giftcode-past=\"OLD0001\"", open);
    Assert.DoesNotContain("data-giftcode=\"OLD0001\"", open);
}
[Fact] public async Task Past_fold_is_hidden_when_the_owner_turns_it_off()
{ /* Configure(s => s with { GiftCodesShowPast = false }); GET ?open=past -> no "data-giftcodes-past" */ }
[Fact] public async Task Hero_shows_the_active_count_and_the_soonest_expiry()
{ /* two codes, expiring 2026-12-31 and 2026-12-01 -> html contains datetime="2026-12-01T00:00:00Z" inside a time[data-countdown] */ }
```
  Existing tests in this file keep passing unchanged (`Lists_active_codes_with_copy_and_new_badge`, `Missing_expiry_shows_dash`, `Queued_codes_...`, `Hidden_feature_is_404...`, `Owner_text_replaces_the_lede`, `Arabic_page_renders`); if `Arabic_page_renders` asserts old strings, update it to the new hero strings and say so in the commit.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~GiftCodesPagesTests`; expect new tests FAIL.
- [ ] **Step 3:** Implement the controller VM/`Index` and the view as specified. `Index` calls `codes.ActivePagedAsync`, `codes.ActiveSummaryAsync`, and `PastPagedAsync` only when `Past` must load.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Gift codes page: hero, one-line code cards, paged list, past codes fold`.

### Task 4: Gift status page (`/gift-codes/me`)

**Files:**
- Modify: `Kingshot-Utils/Controllers/GiftCodesController.cs` (`GiftCodeMeVm`, `MePageAsync` only),
  `Kingshot-Utils/Views/GiftCodes/Me.cshtml`.
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemPagesTests.cs` (update/add).

**Interfaces:**
- `GiftCodeMeVm.Codes` becomes `Paged<GiftCodeMeRow>`; add `long Claimed` and `long TotalActive` (init properties, default 0).
  `Me(string? id, string? done, int? page, ct)` threads `page` into `MePageAsync(…, int? page)`.
- `MePageAsync`: `var paged = await codes.ActivePagedAsync(PageRequest.From(page, s.ListPageSize), ct)`; results via
  `redeem.ResultsForAsync(player.GovernorId, paged.Items.Select(c => c.Id).ToList(), ct)`; progress via `redeem.ClaimProgressAsync`.
  When there is no player, `Codes` is `Paged` empty (`new Paged<GiftCodeMeRow>([], 1, size, 0)`).
- Gate unchanged: anonymous → redirect `/signin?returnUrl=%2Fgift-codes%2Fme`; no one else's ID is shown.

**Layout:** notices as today; status header as a `kc-hero` (nickname, ID, since-date, paused chip, and `GiftCodes.Me.Progress` with `{0}`=Claimed, `{1}`=TotalActive in a `kc-count`); register / re-register forms in a `kc-panel kc-panel--gold`
with `kc-btn` submit; codes in `<h2 class="kc-section-title">@L["GiftCodes.Me.CodesTitle"]</h2>` then `ul.kc-codes` of
`kc-code-card` (same copy button, `--kc-len`, status chip, "Redeem now" as `kc-btn kc-btn--ghost` with `data-me-redeem`; `kc-code-card--claimed` when claimed), then `_Pager` (param `page`); "Remove my ID" inside a closed
`<details class="kc-panel kc-fold">` titled `GiftCodes.Me.RemoveTitle`, body keeps `RemoveHelp` and the `data-me-remove` form (`kc-btn kc-btn--danger`). Every `data-me-*` hook from Global Constraints stays.

- [ ] **Step 1: Failing tests** (`RedeemPagesTests`, reuse its helpers for a signed-in user with a linked governor ID and a registered player):
```csharp
[Fact] public async Task Me_page_codes_are_paged_and_results_cover_only_the_page()
{ /* ListPageSize=5, 12 active codes, player registered with results queued; GET /gift-codes/me -> 5 data-me-code; ?page=3 -> 2; progress text "0 of 12 codes claimed" */ }
[Fact] public async Task Me_page_progress_counts_claimed_active_codes()
{ /* mark 2 results 'success' and 1 'already' on active codes, 1 'success' on an ended code -> "3 of N" */ }
[Fact] public async Task Anonymous_visitor_is_sent_to_sign_in_and_sees_no_ids()
{ /* GET /gift-codes/me anonymous -> 302 Location starts with /signin?returnUrl= ; body of /gift-codes has no governor id */ }
[Fact] public async Task Remove_form_lives_in_a_closed_fold()
{ /* html contains <details class="kc-panel kc-fold" ... around data-me-remove and not "open" */ }
```
  Existing `RedeemPagesTests` that assert `data-me-*` hooks keep passing; any that read `giftcode--claimed` or `giftcode-copy` change to `kc-code-card--claimed` / `kc-code-copy` (list them in the commit).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~RedeemPagesTests`; expect new tests FAIL.
- [ ] **Step 3:** Implement `ClaimProgressAsync` use, VM change, view.
- [ ] **Step 4:** Re-run `RedeemPagesTests|GiftCodesPagesTests`; expect PASS.
- [ ] **Step 5:** Commit `Gift status page: hero, paged codes, remove ID in a fold`.

### Task 5: Watchlist

**Files:**
- Modify: `Kingshot-Utils/History/WatchlistStore.cs` (add paged list), `Kingshot-Utils/Controllers/WatchlistController.cs`
  (`WatchlistPageVm` and `Index` only), `Kingshot-Utils/Views/Watchlist/Index.cshtml`.
- Test: `Kingshot-Utils.Tests/History/WatchlistStoreTests.cs`, `Kingshot-Utils.Tests/History/WatchlistTests.cs`.

**Interfaces:**
```csharp
// WatchlistStore
public Task<Paged<WatchEntry>> ListPagedAsync(string kind, PageRequest page, CancellationToken ct = default);
// WHERE kind = @kind ORDER BY added_utc, id LIMIT @Size OFFSET @Offset + COUNT(*) WHERE kind = @kind; clamps like Task 1.
// WatchlistController
public sealed record WatchlistPageVm(Paged<WatchRowVm> Alliances, Paged<WatchRowVm> Players, bool CanManage);
// Index(int? ap, int? pp, ct). ListAsync() stays (QuietMembersAsync uses it).
```
Per-row `history.WatchedAllianceAsync` / `WatchedPlayerAsync` run only for the rows of the two visible pages.

**Layout:** `kc-hero` with the title, lede and `Watchlist.Hero.Summary` (`{0}`=alliances total, `{1}`=players total); the quiet-members link stays as a `kc-btn kc-btn--ghost` with `data-quiet-link` (only when the feature is on). Each kind is a `kc-panel` section `data-watchlist="alliance|player"` with `kc-section-title`, a `div.kc-feed` of `a.kc-feed-row.kc-watch-row` (icon square, name, power `kc-watch-power`, 7-day change via `_Change`), the owner's Remove form (`kc-btn kc-btn--ghost`, 44px) outside the link, and a `_Pager` with param `ap` / `pp`. Empty state notice with `data-watchlist-empty` kept. Because a row is a link and a form cannot sit inside an `<a>`, the row is a `div.kc-feed-row` with the name as the stretched link (`::after` covering the row) and the form beside it.

- [ ] **Step 1: Failing tests:**
```csharp
// WatchlistStoreTests
[Fact] public async Task Paged_list_is_bounded_per_kind_and_ordered_by_added()
{ /* add 7 players + 2 alliances; ListPagedAsync("player", From(2,3)) -> 3 items, Total 7, ids in added order; "alliance" -> Total 2 */ }
[Fact] public async Task Paged_list_past_the_end_returns_last_page() { /* From(9,3) -> Page 3, 1 item */ }
// WatchlistTests
[Fact] public async Task Watchlist_pages_players_and_alliances_separately()
{ /* ListPageSize=2, 5 players, 3 alliances; GET /watchlist -> 2 + 2 rows (count `<div class="kc-feed-row kc-watch-row`); ?pp=3 -> 1 player row, still 2 alliance rows; ?ap=2 -> 1 alliance row */ }
```
  Existing `WatchlistTests` keep passing: `Anyone_can_view_the_watchlist`, `Only_the_owner_sees_watch_buttons`, `Only_the_owner_can_add_or_remove`, `Watchlist_shows_7_day_change_or_not_available` (update markup assertions from `<td …>` to the new row markup only if they match table tags; list what changed in the commit).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~WatchlistStoreTests|FullyQualifiedName~WatchlistTests"`; expect new FAIL.
- [ ] **Step 3:** Implement store, controller, view.
- [ ] **Step 4:** Re-run the same filter plus `QuietMembersTests`; expect PASS.
- [ ] **Step 5:** Commit `Watchlist: feed rows, paged per kind`.

### Task 6: Quiet members

**Files:**
- Modify: `Kingshot-Utils/History/HistoryViewModels.cs` (`QuietMembersVm`), `Kingshot-Utils/History/HistoryService.cs`
  (`QuietMembersAsync` only), `Kingshot-Utils/Controllers/HistoryController.cs`, `Kingshot-Utils/Views/History/Quiet.cshtml`.
- Test: `Kingshot-Utils.Tests/History/QuietMembersTests.cs`.

**Interfaces:**
```csharp
// HistoryViewModels.cs
public sealed record QuietGroupVm(QuietStatus Status, long Total, Paged<QuietMemberVm>? Page);   // Page null = not loaded (closed fold)
public sealed record QuietMembersVm(
    IReadOnlyList<QuietAllianceOption> Options, QuietAllianceOption? Selected,
    IReadOnlyList<QuietGroupVm> Groups,          // always 3, in order Quiet, RecentSignals, NotEnoughData
    int Days, bool HasRoster);
// HistoryService
public sealed record QuietPaging(int? QuietPage, int? SignalsPage, int? NoDataPage, IReadOnlySet<string> Open, int Size);
public Task<QuietMembersVm> QuietMembersAsync(string? selected, QuietPaging paging, CancellationToken ct);
// HistoryController: Quiet(string? a, int? qp, int? sp, int? np, string? open, ct);
//   Open = set of values from `open` split on ',' (allowed: "signals","nodata"); a group is loaded when it is Quiet,
//   or its name is in Open, or its page param is not null. Size = SiteSettings.ListPageSize.
```
Old `QuietMembersAsync(string?, ct)` and `QuietMembersVm.Members` are removed (only the controller and `QuietMembersTests` use them; `Members` consumers: the view).
In `QuietMembersAsync`: classification exactly as today (power, signals, latest for the whole roster, all windowed by `from`);
then group, order each group as today (`LastSignalDay`, then name) and page the group in memory with `Paged<T>` built from the group list
(`new Paged<QuietMemberVm>(items.Skip(req.Offset).Take(req.Size).ToList(), page, size, total)`, page clamped); the reliability
lookup (`signups.ReliabilityAsync`) runs **after paging, for the governor IDs of loaded groups' visible members only**, and a
group that is not loaded gets `Page = null` and costs no reliability query.

**Layout:** header, notice (signals are not logins), picker (as today), `kc-hero` with the alliance link and `Quiet.Hero.Summary` (`{0}`,`{1}`,`{2}` = the three totals). Quiet group: an open `kc-fold` (`<details open>`), `data-quiet-group="quiet"`, title + count chip, help line, `div.kc-feed` of `div.kc-feed-row.kc-quiet-row` (name link, then meta "power · last signal day (dir=ltr) · reliability or n/a"), `_Pager` param `qp`. Signals and Not-enough-data: closed `kc-fold`s, `data-quiet-group="signals|nodata"`, `open` attribute only when loaded; when `Page is null` the body is a `kc-fold-link` anchor to the same URL with `open=<name>` (keeping `a`) and text `Quiet.Fold.Load` (`{0}` = total); pagers `sp`, `np`. Empty group: the help line only. `data-quiet-none` and `data-quiet-empty` hooks stay.

- [ ] **Step 1: Failing tests** (use `HistorySite`, `HistoryStoreTests.SeedPlayer/SeedRoster/SeedAlliance`; helper `SeedMany(n)` seeds `n` members with a power change today so they land in "recent signals"):
```csharp
[Fact] public async Task Recent_signals_are_paged_and_closed_by_default()
{
    await SeedManyAsync(60);                       // 60 members with a signal today
    await SetPageSizeAsync(25);
    var closed = await env.GetAsync("/history/quiet?a=1241/NAM", owner: true);
    Assert.Contains("data-quiet-group=\"signals\"", closed);
    Assert.DoesNotContain("<tr", closed);          // no table
    Assert.Equal(0, Regex.Matches(Group(closed, "signals"), "kc-quiet-row").Count);   // nothing loaded
    Assert.Contains("open=signals", closed);
    var open = await env.GetAsync("/history/quiet?a=1241/NAM&open=signals", owner: true);
    Assert.Equal(25, Regex.Matches(Group(open, "signals"), "kc-quiet-row").Count);
    var p3 = await env.GetAsync("/history/quiet?a=1241/NAM&sp=3", owner: true);        // page param loads it too
    Assert.Equal(10, Regex.Matches(Group(p3, "signals"), "kc-quiet-row").Count);
    Assert.Contains("(60)", Group(closed, "signals"));    // the count chip is known without loading rows
}
[Fact] public async Task Service_pages_groups_and_skips_unloaded_ones()
{ /* HistoryService.QuietMembersAsync(.., new QuietPaging(null,null,null, Open: empty, Size: 10)) -> Groups[1].Page is null, Groups[1].Total == 60, Groups[0].Page is not null */ }
[Fact] public async Task Page_past_the_end_shows_the_last_page() { /* sp=99 -> 10 rows (60 % 25) */ }
```
  `Group(html, status)` in this file changes its regex end marker from `</section>` to `</(section|details)>` (it must also match the old wrapper); update the existing tests `Owner_sees_signals_quiet_and_not_enough_data`, `The_window_is_an_owner_setting`, `Any_alliance_with_history...`, `Switched_off_only_home_and_watched...`, `A_bad_alliance_key_falls_back_to_the_picker`, `Visitors_do_not_see_the_list_by_default` — where they read signals rows, request `&open=signals` / `&open=nodata`. List each in the commit message.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~QuietMembersTests`; expect FAIL.
- [ ] **Step 3:** Implement VM, service, controller, view.
- [ ] **Step 4:** Re-run `QuietMembersTests|WatchlistTests|HistoryPagesTests`; expect PASS.
- [ ] **Step 5:** Commit `Quiet members: groups as folds, paged, rows loaded on open`.

### Task 7: Arabic, accessibility and regression sweep

**Files:**
- Test: `Kingshot-Utils.Tests/Features/Batch6AccessibilityTests.cs` (new).
- Modify: only what the tests find (views from Tasks 3-6).

- [ ] **Step 1: Failing tests** (anonymous client unless noted; use `GiftCodeEnv` for gift pages and `HistorySite` for the rest):
```csharp
[Theory] [InlineData("/gift-codes")] [InlineData("/watchlist")]
public async Task Arabic_pages_are_rtl_with_ltr_codes(string url)
{ /* Arabic cookie; html has dir="rtl"; every <code class="kc-code-text"> has dir="ltr" */ }
[Fact] public async Task Pages_without_folds_js_still_show_the_top_task()
{ /* /gift-codes shows the active list without ?open; /history/quiet shows the Quiet group open */ }
[Fact] public async Task Every_pager_link_keeps_the_other_query_parameters()
{ /* /watchlist?ap=2&pp=1 : the pp pager's "next" link contains ap=2 */ }
[Fact] public async Task Hidden_features_stay_hidden()
{ /* hide watchlist and quiet via access settings (see existing hidden-feature tests): /watchlist and /history/quiet are 404, nav has no data-nav="watchlist" */ }
```
- [ ] **Step 2:** Run `--filter FullyQualifiedName~Batch6AccessibilityTests`; fix views until PASS.
- [ ] **Step 3:** Commit `Batch 6: RTL, gating and pager checks`.

### Task 8: Screenshots, measurement, full suite, PR

**Files:** none tracked (screenshots go to `.superpowers/shots/batch-6/`, git-ignored).

- [ ] **Step 1:** Run the app: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`. Seed through the admin pages or the dev DB: 40 active codes including `FORTHEKINGDOM` and one 40-character code, 10 past codes, a watchlist with 30 players and 6 alliances, and a roster of 90 members for the quiet page (use the owner session for admin and quiet).
- [ ] **Step 2:** With Playwright at 390x844 and 1280x800, English and Arabic, screenshot into `.superpowers/shots/batch-6/`: `/gift-codes`, `/gift-codes?open=past`, `/watchlist`, `/history/quiet?a=…` (open and closed signals). Name files `gift-codes-390-en.png` and so on.
- [ ] **Step 3:** Measure with `browser_evaluate` at both widths: all `.kc-code-card` boxes in one grid have equal `offsetHeight`, `FORTHEKINGDOM`'s `.kc-code-text` has `scrollWidth <= clientWidth` and its `getClientRects().length === 1`, the 40-character code too, and no horizontal page scroll. Record the numbers in the PR body.
- [ ] **Step 4:** `/gift-codes/me` needs a signed-in session with a linked ID and a registered player, which the screenshot run cannot create: list it (and its two languages) for the owner to check after merge; the PR body says so.
- [ ] **Step 5:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 6:** Push the branch and open a PR against `feature/kc-paging` (do not merge). Body: what changed, the lists table from this plan, the function checklist, the screenshots, the measurements, "stacked on batch 1b", and "After merging: `GiftCodesShowPast` defaults to on; turn it off in Admin → Gift codes if past codes should not be public".

---

## Notes for the builder

- Conflicts to expect when batches rebase: `site.css`, both resx files (blocks are delimited), and `AdminGiftCodesController` / `Views/AdminGiftCodes/Index.cshtml` (batch 9 redesigns them; this batch touches only the one `ShowPast` field, keep it when rebasing).
- Claim-by-screenshot ticket flow and sign-in gate for gift status: unchanged here; `/gift-codes/me` code path for sign-in is not edited.
