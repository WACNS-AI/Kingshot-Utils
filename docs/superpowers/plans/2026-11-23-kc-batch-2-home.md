# Kingdom Command, Batch 2: Home (D) — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild Home as mockup D: a War Room hero with live countdowns and the KvK split, search, a gift-code card whose Claim button redeems directly for signed-in approved governors, a bounded Intel feed, and coloured tool tiles. Every current Home function stays.

**Architecture:** `HomeService` keeps loading the same sections in parallel and gains three bounded, testable pieces: a pure `WarRoomBuilder` (countdown tiles, status line), a `HomeFeedService` (gift codes + watchlist changes + quiet row, every read capped in SQL and the slow part cached), and a `HomeClaimService` (eligibility + sequential "claim all" through the existing `GiftRedeemService.RedeemNowAsync`). The view is rebuilt from `kc-` components; the chronicle band, events list and calendar list leave Home because `/kvk` and `/events` already show them.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper/MySQL, vanilla JS, xUnit with `SiteFactory`/`GiftCodeEnv`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 4, 6.2, 6.4, 6.7, 8; Appendix A "2 Home"). Mockup D: `Combined.dc.html` (the "War Room combined home" artboard); https://claude.ai/artifact/Ef7vKJf8mg2hgfBT6sBmTP#artboard-Combined

## Global Constraints

- Worktree `.claude/worktrees/kc-home`, branch `feature/kc-home`, stacked on batch 1b (`PageRequest`, `Paged<T>`, `_Pager`, `kc-fold` CSS, `ListPageSize`). One PR; **never merge**. If `.kc-fold` is missing from `site.css` when you start, rebase onto the 1b branch first. Home consumes only the `kc-fold` markup from 1b; it builds no pager (every Home list is fixed-size, see "Lists" below).
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`; full suite once at the end, in the background.
- Everything configurable: the feed limit, watchlist scan size, change threshold, cache minutes and claim cap are `SiteSettings` fields edited in admin (Task 1). No literal limit in code except the validation ranges.
- CSS only inside `/* ==== kc batch 2: home ==== */ … /* ==== end kc batch 2 ==== */` at the end of `site.css`. Strings only inside `<!-- kc batch 2 -->` … `<!-- end kc batch 2 -->` at the end of `Resources/SharedResource.resx` and `.ar.resx`, all keys prefixed `HomeKc.`. JS only in a delimited block in `site.js`. No new libraries, no jQuery.
- Colours, fonts, motion: the batch-1 tokens and `kc-` classes only (`kc-hero`, `kc-sheen`, `kc-panel`, `kc-btn`, `kc-count`, `kc-split`, `kc-feed`, `kc-feed-row`, `kc-tiles`, `kc-tile`, `kc-chip`, `kc-live`, `kc-code`, `kc-rise`, `kc-slide`, `kc-bob`, `kc-glint`, `kc-ember-field`). No raw colours outside tokens.
- Honesty: every countdown and count is real; empty states say so; data-age labels (`_DataStatus`) stay on KvK, alliance, kingdom and "you" blocks.
- Hooks existing tests rely on stay: `data-state="not-configured"`, `data-section="kvk|alliance|kingdom|you"`, `data-day-cell`/`data-status`/`data-outcome`, `data-day-mark`, `data-stat="power-gain|you-power|you-power-gain|you-gift-codes"` (`data-count`), `data-home-find`, `id="home-find"`, `data-home-personal`, `data-home-you="none"`, `<meta name="retry-after">`, the `kvk-split` `role="img"` with its `aria-label`.
- Quality bar: 390px and 1280px, English and Arabic (RTL), AA contrast, 44px targets, visible focus, reduced motion; numbers/codes LTR.

## Lists on Home and how each is bounded (spec 6.7)

| List | Bound |
|---|---|
| Intel feed | at most `SiteSettings.HomeFeedItems` rows (default 6, 3-15), assembled from three capped sources (below); no pager, no "view all" page (*Planner's call*: each row links to its own page, so a second feed page would be a new feature) |
| Feed source: gift codes | SQL `LIMIT @limit` (`GiftCodeStore.ActiveHeadAsync`), `limit = HomeFeedItems` |
| Feed source: watchlist | SQL `LIMIT @limit` on the newest watch entries (`WatchlistStore.RecentAsync`), `limit = HomeFeedWatchScan` (default 10, 1-30); the per-entry history reads are therefore at most 30 |
| Feed source: quiet | one row, at most one alliance (the home alliance); result cached `HomeFeedCacheMinutes` |
| Gift card | `COUNT(*)` plus the newest 1 code in SQL (`ActiveHeadAsync(1)`), never the whole list |
| Claim all | at most `HomeClaimMaxCodes` (default 10, 1-30) codes per click, SQL `LIMIT` in `ActiveUnredeemedAsync` |
| Alliance tools tiles | fixed set of six |
| Search suggestions | existing `/players/suggest` (already bounded) |
| Day pips | fixed, at most the matchup's prep days |

Folds: the kingdom/alliance stats go in one `kc-fold` that starts **open** (*Planner's call*: it costs no extra query, the alliance and kingdom calls were already made on every Home load, and it is the old Home's core data). Nothing heavy starts closed.

## Review Focus

1. **Signed-in visitor whose link is not approved, not registered for auto-redeem, or whose account has no governor**: no Claim POST form is rendered, the button is a plain link to `/gift-codes`, and a forged POST to `/home/claim` redeems nothing. Pinned in Task 5.
2. **Claim while redeeming is paused or the game says slow down**: stop at once, say so, never loop on; double POST must not run two redemptions in parallel. Pinned in Task 5.
3. **Personal home differs from the site home** (quiet list only knows the site home and watched alliances): the quiet row must describe the resolved home alliance or not appear, never another alliance's count. Pinned in Task 3.
4. **Hidden feature** (gift codes, watchlist, quiet, calendar, sign-ups, bear hunt): its feed rows, tiles and countdown tile vanish; if every feed source is hidden the feed reads "Nothing new right now". Pinned in Tasks 3 and 7.
5. **Huge watchlist or many gift codes**: queries stay `LIMIT`ed (tests insert more rows than the limit and assert the cap). Pinned in Task 2.

---

### Task 1: Home settings (limits in admin)

**Files:**
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Models/AdminPageModel.cs` (new `HomeFeedForm`), `Kingshot-Utils/Controllers/AdminController.cs` (new action; do **not** touch `SaveSettings`), `Kingshot-Utils/Views/Admin/Index.cshtml` (new `<details class="admin-fold">` inside the Settings tab, own `<form>`), resx blocks.
- Test: `Kingshot-Utils.Tests/Settings/HomeFeedSettingsTests.cs` (new)

**Interfaces:**
- Produces on `SiteSettings` (all `init`): `int HomeFeedItems = 6` (3-15), `int HomeFeedWatchScan = 10` (1-30), `double HomeFeedMinChangePercent = 3` (0.5-50), `int HomeFeedCacheMinutes = 10` (0-120, 0 = no cache), `int HomeClaimMaxCodes = 10` (1-30). Static `SiteSettings.HomeFeedRanges` is not needed; ranges live in the controller.
- Produces `public sealed class HomeFeedForm { int? Items; int? WatchScan; double? MinChangePercent; int? CacheMinutes; int? ClaimMaxCodes; static HomeFeedForm From(SiteSettings s); }`
- Produces `POST /admin/home-feed` → `AdminController.SaveHomeFeed([FromForm] HomeFeedForm form, CancellationToken ct)`: out-of-range or missing field returns the Settings tab with error key `HomeFeedRange`; success saves via `settingsService.SaveAsync(current with {...})` and `RedirectToTab(AdminTab.Settings, "saved")`.

- [ ] **Step 1: Failing tests** (`HomeFeedSettingsTests`, using `SiteFactory` + the owner session helper from `AdminPageTests`):
  - `Defaults_are_6_10_3_10_10`: `new SiteSettings()` has `HomeFeedItems == 6`, `HomeFeedWatchScan == 10`, `HomeFeedMinChangePercent == 3`, `HomeFeedCacheMinutes == 10`, `HomeClaimMaxCodes == 10`.
  - `Owner_can_save_valid_values`: POST `/admin/home-feed` with `Items=8&WatchScan=12&MinChangePercent=2.5&CacheMinutes=0&ClaimMaxCodes=5` redirects, and the stored settings equal those values.
  - `Out_of_range_values_are_refused_and_nothing_is_saved`: `Items=2`, `Items=16`, `WatchScan=0`, `MinChangePercent=0.1`, `CacheMinutes=121`, `ClaimMaxCodes=31` each return the page containing `HomeFeedRange` and leave stored settings unchanged.
  - `Anonymous_post_is_redirected_to_login`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~HomeFeedSettingsTests`; expect FAIL.
- [ ] **Step 3:** Implement. The fold lists five labelled number inputs (`name` = form field, `min`/`max`/`step` from the ranges, `inputmode="decimal"` for the percent) with help text, a Save button posting to `/admin/home-feed`. Error text key `Admin.Error.HomeFeedRange` follows the existing `Admin.Error.*` pattern. Strings (en / ar), all inside the batch 2 block:
  - `HomeKc.Admin.Title` "Home feed and claim" / "موجز الرئيسية والاستلام"
  - `HomeKc.Admin.Items` "Feed rows on Home" / "عدد صفوف الموجز في الرئيسية" (help: "3 to 15." / "من 3 إلى 15.")
  - `HomeKc.Admin.WatchScan` "Watchlist entries checked for the feed" / "عدد عناصر قائمة المراقبة المفحوصة للموجز" (help: "The newest N entries are checked for a notable weekly change. 1 to 30." / "يُفحص أحدث N عنصراً بحثاً عن تغيّر أسبوعي ملحوظ. من 1 إلى 30.")
  - `HomeKc.Admin.MinChange` "Notable weekly change (percent)" / "التغيّر الأسبوعي الملحوظ (نسبة مئوية)" (help: "A watched player or alliance appears in the feed when its 7-day power change is at least this much, up or down. 0.5 to 50." / "يظهر اللاعب أو التحالف المراقَب في الموجز عندما يبلغ تغيّر قوته خلال 7 أيام هذه النسبة على الأقل، صعوداً أو هبوطاً. من 0.5 إلى 50.")
  - `HomeKc.Admin.CacheMinutes` "Feed cache (minutes)" / "مدة تخزين الموجز مؤقتاً (دقائق)" (help: "How long the watchlist and quiet-member rows are reused. 0 turns the cache off. 0 to 120." / "المدة التي تُعاد فيها صفوف المراقبة والأعضاء الهادئين. 0 يوقف التخزين المؤقت. من 0 إلى 120.")
  - `HomeKc.Admin.ClaimMax` "Codes per Claim click" / "عدد الرموز لكل ضغطة استلام" (help: "Claim on Home redeems at most this many codes at a time. 1 to 30." / "يسترد زر الاستلام في الرئيسية هذا العدد من الرموز كحد أقصى في كل مرة. من 1 إلى 30.")
  - `Admin.Error.HomeFeedRange` "Check the numbers: each must be inside the range shown." / "تحقق من الأرقام: يجب أن يقع كل رقم ضمن النطاق المعروض."
- [ ] **Step 4:** Re-run the filter plus `AdminPageTests`; expect PASS.
- [ ] **Step 5:** Commit `Home feed and claim limits as admin settings`.

### Task 2: Bounded queries

**Files:**
- Modify: `Kingshot-Utils/GiftCodes/GiftCodeStore.cs`, `Kingshot-Utils/History/WatchlistStore.cs`, `Kingshot-Utils/Accounts/GovernorClaims.cs`, `Kingshot-Utils/History/HistoryService.cs`, `Kingshot-Utils/History/HistoryViewModels.cs`
- Test: `Kingshot-Utils.Tests/GiftCodes/GiftCodeStoreTests.cs` (add), `Kingshot-Utils.Tests/History/WatchlistStoreTests.cs` (add), `Kingshot-Utils.Tests/Accounts/GovernorClaimTests.cs` (add), `Kingshot-Utils.Tests/History/QuietMembersTests.cs` (add)

**Interfaces:**
- Produces `GiftCodeStore`:
  `Task<(long Total, IReadOnlyList<GiftCode> Newest)> ActiveHeadAsync(int limit, CancellationToken ct = default)` — same active filter as `ActiveAsync` (status active, not past expiry); `Total` from `SELECT COUNT(*)`; `Newest` ordered `first_seen_utc DESC, id DESC LIMIT @limit` (limit clamped 0..100).
  `Task<IReadOnlyList<GiftCode>> ActiveUnredeemedAsync(string governorId, int limit, CancellationToken ct = default)` — active codes with no `gift_code_redemptions` row for `governorId` in status `success`/`already`, oldest `first_seen_utc` first, `LIMIT @limit` (clamped 1..100).
- Produces `WatchlistStore.Task<IReadOnlyList<WatchEntry>> RecentAsync(int limit, CancellationToken ct = default)` — `ORDER BY added_utc DESC, id DESC LIMIT @limit` (clamped 1..100), same row mapping as `ListAsync`.
- Produces `GovernorClaimStore.Task<bool> HasApprovedAsync(long userId, string governorId, CancellationToken ct = default)` — `EXISTS` on `governor_claims` with `claimant_user_id`, `governor_id`, `status = 'approved'`.
- Produces `QuietMembersVm.DateOnly? LatestDay { get; init; }` (default null) set by `HistoryService.QuietMembersAsync` to `rosters[^1].Day` when rosters exist.
- Produces on `HistoryService`: `Task<WatchedChange> WatchedPlayerChangeAsync(long governorId, long? uid, CancellationToken ct)` and `Task<WatchedChange> WatchedAllianceChangeAsync(int kid, string tag, long? aid, CancellationToken ct)` with `public sealed record WatchedChange(string? Name, long? Power, long? Change7d, DateOnly? LatestDay)` in `HistoryViewModels.cs`. The two existing `Watched*Async` methods keep their signatures and call these.

- [ ] **Step 1: Failing tests**
  - `ActiveHead_counts_all_but_returns_only_limit`: add 12 active codes with `AddByOwnerAsync`, `ActiveHeadAsync(3)` → `Total == 12`, `Newest.Count == 3`, newest first by `FirstSeenUtc`; expired and pending codes are not counted.
  - `ActiveHead_limit_zero_returns_no_rows_but_the_count`.
  - `ActiveUnredeemed_skips_success_and_already_and_respects_limit`: 5 codes, rows `success` for #1 and `already` for #2, `queued` for #3 → `ActiveUnredeemedAsync(gid, 10)` returns #3,#4,#5; with limit 2 returns 2.
  - `Watchlist_Recent_returns_newest_limit_only`: add 5 watch entries, `RecentAsync(2)` returns the two newest.
  - `HasApproved_true_only_for_approved_claim_of_that_user_and_governor` (open, rejected, withdrawn and another user's approved claim give false) — reuse the helpers in `GovernorClaimTests`.
  - `Quiet_vm_carries_the_latest_roster_day`: after the existing quiet-members fixture, `LatestDay` equals the last roster day; with no rosters it is null.
  - `WatchedChange_has_latest_snapshot_day` for a player and an alliance with two snapshots a week apart; no snapshot → all null.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~GiftCodeStoreTests|FullyQualifiedName~WatchlistStoreTests|FullyQualifiedName~GovernorClaimTests|FullyQualifiedName~QuietMembersTests|FullyQualifiedName~HistoryStoreTests"`; expect FAIL (does not compile).
- [ ] **Step 3:** Implement with parameterised Dapper queries (`LIMIT @limit`). Keep `ActiveAsync` and `ListAsync` untouched.
- [ ] **Step 4:** Re-run the same filter; expect PASS.
- [ ] **Step 5:** Commit `Bounded reads for the Home feed and gift card`.

### Task 3: Intel feed

**Files:**
- Create: `Kingshot-Utils/Features/Home/HomeFeed.cs` (records + `FeedAge`), `Kingshot-Utils/Features/Home/HomeFeedService.cs`
- Modify: `Kingshot-Utils/Program.cs` (register `HomeFeedService` scoped next to `HomeService`; add `builder.Services.AddMemoryCache();` only if `IMemoryCache` is not already registered)
- Test: `Kingshot-Utils.Tests/Features/HomeFeedTests.cs` (new)

**Interfaces:**
- Consumes: Task 1 settings; Task 2 `GiftCodeStore.ActiveHeadAsync`, `WatchlistStore.RecentAsync`, `HistoryService.WatchedPlayerChangeAsync/WatchedAllianceChangeAsync/QuietMembersAsync` (+`LatestDay`), `HistoryService.Key(QuietAllianceOption)`; `IAccessService.GateAsync(string, ct)` (hidden = `FeatureGate.Hidden`); feature ids `GiftCodeFeatures.List`, `HistoryFeatures.Watchlist`, `HistoryFeatures.Quiet`.
- Produces:
  `public enum FeedKind { GiftCode, Watch, Quiet }`
  `public enum FeedTone { Win, Ember, Info }` (gift code → Win, watch → Ember, quiet → Info; maps to `kc-feed-icon--win|ember|info`)
  `public sealed record FeedItemVm(FeedKind Kind, FeedTone Tone, string TitleKey, IReadOnlyList<string> TitleArgs, string Href, DateTime? WhenUtc, string SourceKey)` — `TitleKey` is a plural base key where a count drives wording.
  `public static class FeedAge { public static (string Key, int N) For(TimeSpan age); }` → `age < 1 min` → `("HomeKc.Age.Now", 0)`; `< 60 min` → `("HomeKc.Age.Minutes", minutes)`; `< 48 h` → `("HomeKc.Age.Hours", hours)`; else `("HomeKc.Age.Days", days)`; negative age counts as now. The view appends `.One/.Two/...` via `Plural.Key`.
  `public sealed class HomeFeedService(GiftCodeStore codes, WatchlistStore watchlist, HistoryService history, IAccessService access, ISiteSettingsService settings, IMemoryCache cache, TimeProvider time, ILogger<HomeFeedService> logger)` with `Task<IReadOnlyList<FeedItemVm>> GetAsync(HomeChoice home, CancellationToken ct)`.
- Rules (*the algorithm the signature does not determine*):
  1. Read settings once. Gift rows (only if `GiftCodeFeatures.List` not hidden): `ActiveHeadAsync(HomeFeedItems)` newest codes → `FeedItemVm(GiftCode, Win, "HomeKc.Feed.Code", [code], "/gift-codes", FirstSeenUtc, "HomeKc.Feed.Source.Codes")`. Never cached (new codes must show at once).
  2. Slow rows (watch + quiet), cached in `IMemoryCache` under `home-feed:{kid}:{tag}` for `HomeFeedCacheMinutes` (0 = bypass cache), computed once per key; per-source try/catch (log warning, source contributes nothing; never throws into the page):
     - Watch (only if `HistoryFeatures.Watchlist` not hidden): `RecentAsync(HomeFeedWatchScan)`; for each entry fetch `WatchedChange`; skip when `Power`, `Change7d` or `LatestDay` is null or `Power - Change7d <= 0`; `pct = Change7d / (Power - Change7d) * 100`; keep when `Math.Abs(pct) >= HomeFeedMinChangePercent`. Title key `HomeKc.Feed.Watch`, args `[label, signedPct]` where `label` is `[TAG] name` for alliances (tag only when no name) and the player name (or governor id) for players, and `signedPct` is `"+4.1%"`/`"-8%"` in invariant culture, one decimal trimmed (`0.#`). `Href`: alliances `/alliances/{kid}/{Uri.EscapeDataString(tag)}`, players `/players/{governorId}`. `WhenUtc = LatestDay` at 00:00 UTC.
     - Quiet (only if `HistoryFeatures.Quiet` not hidden and `home.Tag` not blank): `QuietMembersAsync(HistoryService.Key(new QuietAllianceOption(home.Kid, home.Tag)))`; use it only if `Selected` equals that option (case-insensitive tag) and `HasRoster`; `n = Members.Count(m => m.Result.Status == QuietStatus.Quiet)`; add one row only if `n > 0`: title key `HomeKc.Feed.Quiet` (plural by `n`), args `[n, Days]`, `Href = "/history/quiet?alliance=" + Uri.EscapeDataString(key)` (check `HistoryController` for the real query-parameter name and use it), `WhenUtc = LatestDay`, source `HomeKc.Feed.Source.Roster`.
  3. Merge, order by `WhenUtc` descending (null last), then kind order GiftCode, Watch, Quiet, take `HomeFeedItems`.

- [ ] **Step 1: Failing tests** (`HomeFeedTests`, `GiftCodeEnv` for codes, the History test environment from `QuietMembersTests` for snapshots, a `FakeTimeProvider`):
  - `FeedAge_buckets`: 30 s → Now; 5 min → (Minutes, 5); 59 min → Minutes; 3 h → (Hours, 3); 47 h → Hours; 49 h → (Days, 2); -5 min → Now.
  - `Gift_rows_are_capped_at_HomeFeedItems_even_with_more_codes` (12 codes, setting 4 → at most 4 gift rows and total 4).
  - `Watch_rows_only_for_changes_at_or_over_threshold`: +12% kept, +1% dropped, -8% kept with `"-8%"`, null baseline dropped.
  - `Watch_scan_is_capped`: 15 watch entries with scan setting 3 → at most 3 history lookups (count calls via the store's rows: only the 3 newest can appear).
  - `Quiet_row_appears_for_home_alliance_with_count_and_snapshot_date`.
  - `Quiet_row_is_absent_for_a_personal_home_the_quiet_list_does_not_serve` (Review Focus 3): home tag differs from the site home and `QuietMembersAnyAlliance` is false → no quiet row.
  - `Hidden_features_remove_their_rows` (hide gift codes, watchlist, quiet via access settings one at a time).
  - `Order_is_newest_first_and_never_longer_than_the_limit`.
  - `Slow_rows_are_cached_for_the_configured_minutes_and_gift_rows_are_not`: add a code after the first call → it appears; add a watch entry → it does not until `HomeFeedCacheMinutes` pass (advance the fake clock); with cache minutes 0 it does.
  - `A_failing_source_is_skipped_not_thrown` (a store that throws for watchlist still returns gift rows).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~HomeFeedTests`; expect FAIL.
- [ ] **Step 3:** Implement per the rules above.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Intel feed: gift codes, watchlist changes, quiet members`.

### Task 4: War Room builder

**Files:**
- Create: `Kingshot-Utils/Features/Home/WarRoom.cs`
- Test: `Kingshot-Utils.Tests/Features/WarRoomTests.cs` (new)

**Interfaces:**
- Consumes: `KvkVm`/`KvkDayVm` (`Status`, `BeginIso`, `Day`, `Numeral`), `GameCalendarVm`/`CalendarItem`, `EventItemVm`, `UpcomingEvents.Parse(string?)` (make it `public`; it is `internal` today).
- Produces:
  `public enum WarRoomMode { KvkPrep, NextEvent, Quiet }`
  `public sealed record CountdownTileVm(string LabelKey, string? LabelArg, string? Name, DateTime? UntilUtc, bool IsDailyReset)` (`UntilUtc` null = "None scheduled"; `LabelArg` fills `{0}` in the label, `Name` is an event name shown with `dir="auto"`).
  `public sealed record WarRoomVm(WarRoomMode Mode, int? Day, int? DayCount, string? NextName, string SubKey, IReadOnlyList<string> SubArgs, string? LeadKey, IReadOnlyList<string> LeadArgs, IReadOnlyList<CountdownTileVm> Tiles)`
  `public static class WarRoomBuilder { public static WarRoomVm Build(int kid, KvkVm? kvk, GameCalendarVm? calendar, IReadOnlyList<EventItemVm> apiEvents, DateTime nowUtc); }`
- Rules:
  - `Mode`: `kvk.HasInProgressDay` → `KvkPrep` with `Day` = that day's `Day`, `DayCount = kvk.Days.Count`; else the soonest future event (calendar item or API event) → `NextEvent` with `NextName`; else `Quiet`.
  - `SubKey`/`SubArgs`: kvk with opponent and not bye → `HomeKc.Sub.Matchup` `[kid, oppKid]`, plus when `DaysEnded > 0` a second sentence is rendered by the view from `HomeKc.Sub.Leading|Behind|Level` with `[wins, losses]` (`wins = DaysWon`, `losses = days with Outcome Loss`; equal → Level with `[wins]`); bye → `HomeKc.Sub.Bye` `[kid]`; no kvk → `HomeKc.Sub.Kingdom` `[kid]`. The leading phrase is `LeadKey`/`LeadArgs`.
  - Tiles, always three, in order: (1) `HomeKc.Tile.Reset`, `calendar.NextResetUtc`, `IsDailyReset = true` (when `calendar` is null the builder cannot know the reset: the caller always passes a calendar vm; see Task 6); (2) `HomeKc.Tile.NextEvent`, the first calendar item with `StartsUtc > now`, else the first API event with begin > now, else `UntilUtc = null`; (3) when KvK has a `Soon` day with a parsed begin > now: `HomeKc.Tile.KvkDay` with `LabelArg = day numeral`; else `HomeKc.Tile.Then`, the first API/calendar event that is not the one tile 2 shows (by name+time), else `UntilUtc = null`.

- [ ] **Step 1: Failing tests** (`WarRoomTests`, fixed `nowUtc = 2026-11-12T12:00Z`):
  - `In_progress_prep_day_sets_KvkPrep_with_day_and_count` (day 3 of 5).
  - `Without_a_running_day_the_next_event_sets_NextEvent_and_its_name`.
  - `Nothing_scheduled_is_Quiet_and_tiles_two_and_three_have_null_until`.
  - `Tile_one_is_always_the_daily_reset_and_flagged`.
  - `Tile_three_is_the_next_soon_kvk_day_with_numeral`; `Tile_three_never_repeats_tile_two_s_event`.
  - `Lead_phrase`: 2 wins 1 loss → `("HomeKc.Sub.Leading", ["2","1"])`; 1-2 → `Behind ["1","2"]`; 1-1 → `Level ["1"]`; no ended days → `LeadKey == null`.
  - `Bye_and_no_kvk_subtitles`.
  - `Past_events_are_ignored`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~WarRoomTests`; expect FAIL.
- [ ] **Step 3:** Implement per the rules; pure, no I/O, culture-invariant strings.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `War Room view model`.

### Task 5: Claim from Home

**Files:**
- Create: `Kingshot-Utils/Features/Home/HomeClaimService.cs`
- Modify: `Kingshot-Utils/Controllers/HomeController.cs` (new action), `Kingshot-Utils/Program.cs` (register scoped)
- Test: `Kingshot-Utils.Tests/Features/HomeClaimTests.cs` (new)

**Interfaces:**
- Consumes: `GovernorLinkStore.GetAsync(userId)`, `GovernorClaimStore.HasApprovedAsync` (Task 2), `GiftCodePlayers.GetAsync(governorId)` (registered, `Paused`), `GiftCodeStore.ActiveUnredeemedAsync` (Task 2), `GiftRedeemService.StateAsync/RedeemNowAsync(governorId, codeId, ct)` returning `(RedeemNowResult, RedeemOutcome?)`, `SiteSettings.HomeClaimMaxCodes`, `IAccessService.CanAsync(GiftCodeFeatures.Redeem)`.
- Produces:
  `public enum ClaimCase { SignedOut, NoGovernor, NotApproved, NotRegistered, PlayerPaused, Ready }`
  `public sealed record ClaimEligibility(ClaimCase Case, string? GovernorId)`
  `public enum ClaimStop { None, Paused, Postponed, CapReached, NotEligible }`
  `public sealed record ClaimAllResult(int Redeemed, int Already, int Attention, ClaimStop Stop)`
  `public sealed class HomeClaimService(...)` with `Task<ClaimEligibility> EligibilityAsync(long? userId, CancellationToken ct)` and `Task<ClaimAllResult> ClaimAllAsync(long? userId, CancellationToken ct)`.
  `HomeController`: `[HttpPost("/home/claim"), ValidateAntiForgeryToken, EnableRateLimiting(LiveApiRateLimiting.PolicyName), RequireFeature(GiftCodeFeatures.Redeem)] Task<IActionResult> Claim(CancellationToken ct)` → redirect `/#gift-card` after storing the result in `TempData["HomeClaim"]` as `"{Redeemed},{Already},{Attention},{Stop}"`.
- Rules: `EligibilityAsync`: no `userId` → `SignedOut`; no link → `NoGovernor`; no approved claim for that link → `NotApproved`; not in `gift_code_players` → `NotRegistered`; `Paused` → `PlayerPaused`; else `Ready` (*Planner's call*: "registered and approved" read literally from spec 6.4 as an approved governor claim plus the existing auto-redeem registration; an ID linked without a claim keeps the "Get codes" link). `ClaimAllAsync`: not `Ready` → `(0,0,0,NotEligible)`; take `ActiveUnredeemedAsync(gid, HomeClaimMaxCodes + 1)`; process at most `HomeClaimMaxCodes`, **one after another** (`await` in a `foreach`, no `Task.WhenAll`); count `Success` → Redeemed, `AlreadyRedeemed` → Already, any other `Done` outcome → Attention, `CodeNotActive` → skip; `Paused` → stop `Paused`; `Postponed` → stop `Postponed`; `NotRegistered` → stop `NotEligible`; when more than the cap existed and no earlier stop → `CapReached`. Serialise per user: a `ConcurrentDictionary<long, SemaphoreSlim>` (static, one slot per user) with `WaitAsync(0)`; a second concurrent call returns `(0,0,0,NotEligible)` without redeeming.

- [ ] **Step 1: Failing tests** (`HomeClaimTests`, using `RedeemEnv` for the queue and a fake game client the way `RedeemRunTests` does):
  - `Eligibility_by_case`: signed out; no link; link without approved claim; approved but not registered; approved, registered, paused; all good → each expected `ClaimCase`.
  - `ClaimAll_redeems_every_unredeemed_active_code_in_order`: 3 codes, game answers success, already, success → `(2,1,0,None)`.
  - `ClaimAll_counts_other_outcomes_as_attention` (dead code, rejected, needs-manual).
  - `ClaimAll_stops_on_pause_and_postpone`: second call returns Paused → result stops, third code never called (assert the fake game saw 2 calls).
  - `ClaimAll_is_capped_and_reports_CapReached`: 5 codes, `HomeClaimMaxCodes = 2` → 2 attempts, `Stop == CapReached`.
  - `ClaimAll_runs_codes_sequentially`: the fake game records overlapping calls; max concurrency is 1.
  - `Concurrent_double_click_redeems_once`: two simultaneous `ClaimAllAsync` for one user → the second returns `NotEligible` and the game saw each code once.
  - `Ineligible_post_redeems_nothing` (HTTP): signed-in user with link but no approved claim POSTs `/home/claim` with a valid anti-forgery token → redirect, `TempData` says `0,0,0,NotEligible`, game never called; anonymous POST redirects to `/signin`-style sign-in handling used by `GiftCodesController` (`/signin?returnUrl=%2F`); missing anti-forgery token → 400; redeem feature hidden → hidden-feature response used by `RequireFeature`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~HomeClaimTests`; expect FAIL.
- [ ] **Step 3:** Implement. The controller action returns `Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/"))` when `visitor.UserId` is null (same pattern as `GiftCodesController.SignIn`).
- [ ] **Step 4:** Re-run; expect PASS. Also run `--filter FullyQualifiedName~RedeemPagesTests` (redeem behaviour unchanged).
- [ ] **Step 5:** Commit `Claim gift codes from Home for approved governors`.

### Task 6: Wire HomeService, HomeVm and controller

**Files:**
- Modify: `Kingshot-Utils/Features/Home/HomeService.cs`, `Kingshot-Utils/Features/Home/HomeViewModels.cs`, `Kingshot-Utils/Controllers/HomeController.cs`, `Kingshot-Utils/Program.cs`
- Delete: `Kingshot-Utils/Features/Home/HomeChronicle.cs`; the `Home.Chronicle.*` keys from both resx
- Test: `Kingshot-Utils.Tests/Features/HomeServiceTests.cs` (modify)

**Interfaces:**
- Consumes: Tasks 3, 4, 5; `GameCalendarService.GetAsync(CultureInfo, ct)` and `GameCalendarService.NextReset(now, setting)`; `IAccessService.CanAsync(EventFeatures.Calendar, ct)`.
- Produces: `HomeService` new optional constructor parameters (after the existing ones, defaults null so current test constructions compile): `GameCalendarService? calendar = null, HomeFeedService? feed = null, HomeClaimService? claim = null, ISiteSettingsService? settings = null, IAccessService? access = null` (the existing `giftCodes` parameter is reused for the gift card). `HomeVm` gains init properties: `WarRoomVm? WarRoom`, `IReadOnlyList<FeedItemVm> Feed = []`, `GiftCardVm? Gift`, `bool CalendarVisible`.
  `public sealed record GiftCardVm(long ActiveCount, string? NewestCode, ClaimCase Case, string? GovernorName, int? ToRedeem, int ClaimCap)` (`ClaimCap` = `HomeClaimMaxCodes`) — `GovernorName` from the `YouVm` already loaded; `ToRedeem` reused from `YouVm.GiftCodesToRedeem` when `Case == Ready`.
- Behaviour: `GetAsync` adds three guarded parallel tasks (`calendar`, `feed`, `gift`) to the existing `Task.WhenAll`; each failing task becomes "nothing" for its section, never an exception. `WarRoom` is built after all tasks finish via `WarRoomBuilder.Build(kid, kvk?.Model, calendarVm ?? fallback, UpcomingEvents, now)`; when the calendar is hidden (`CalendarVisible == false`) or fails, pass a `GameCalendarVm(now, GameCalendarService.NextReset(now, settings.GameDailyResetUtc), [])` so tile 1 still works. `Gift` is null when `GiftCodeFeatures.List` is hidden. `Gift.ActiveCount/NewestCode` come from `ActiveHeadAsync(1)`. `HomeController.Index` no longer sets the chronicle `ViewData`, and drops the `IStringLocalizer` parameter.
- `HomeChronicle` and its tests are removed (*Planner's call*: day results now show as War Room day pips and `/kvk` shows the full history).

- [ ] **Step 1: Failing tests** (add to `HomeServiceTests`; update the three `HomeChronicle.Build` tests by deleting them):
  - `Configured_home_includes_war_room_feed_and_gift_card` (gift code in the store, a calendar event, KvK fixture → `WarRoom.Tiles.Count == 3`, `Feed` has the code, `Gift.ActiveCount == 1`).
  - `Calendar_hidden_still_gives_the_daily_reset_tile`.
  - `Gift_card_is_null_when_gift_codes_list_is_hidden`.
  - `A_throwing_feed_or_calendar_does_not_break_the_other_sections`.
  - `Gift_card_case_follows_claim_eligibility_and_names_the_governor` (approved and registered user → `Case == Ready`, `GovernorName` set).
  - Existing tests in the file stay and pass unchanged otherwise.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~HomeServiceTests`; expect FAIL.
- [ ] **Step 3:** Implement; remove `HomeChronicle.cs`, its resx keys, and the chronicle lines in `HomeController`.
- [ ] **Step 4:** Re-run `--filter "FullyQualifiedName~HomeServiceTests|FullyQualifiedName~ShellResilienceTests"`; expect PASS (the layout still supports `ViewData[ChronicleItem.ViewDataKey]` for other pages).
- [ ] **Step 5:** Commit `Home loads War Room, feed and gift card`.

### Task 7: Home view (D)

**Files:**
- Modify: `Kingshot-Utils/Views/Home/Index.cshtml` (rewrite); resx blocks (en + ar)
- Create: `Kingshot-Utils/Views/Home/_WarRoom.cshtml`, `_GiftCard.cshtml`, `_IntelFeed.cshtml`, `_AllianceTools.cshtml`, `_KingdomFold.cshtml` (one responsibility each, all take the matching vm)
- Test: `Kingshot-Utils.Tests/Features/HomePageTests.cs`, `Kingshot-Utils.Tests/Features/UxPassTests.cs`, `Kingshot-Utils.Tests/Accounts/GovernorLinkTests.cs` (update as listed), `Kingshot-Utils.Tests/Features/HomeDPageTests.cs` (new)

**Interfaces:**
- Consumes: `HomeVm` (Task 6), `WarRoomVm`, `FeedItemVm`, `FeedAge.For`, `GiftCardVm`, `ClaimCase`, `TempData["HomeClaim"]`, `_DataStatus`, `_ApiProblem`, `_Avatar`, `_SearchSuggest` via `data-suggest-url`, `Html.CompactNumber/Rank/GameName/LocalTime`, `kc-` classes.
- Page order (configured): `<h1 class="visually-hidden">` · whose-home line (kept, `data-home-personal`) · **War Room** `section.kc-hero#war-room[data-section="war-room"]` (`kc-sheen`, `kc-ember-field` with 3 `aria-hidden` embers, `.kc-live` dot + status line, `<h1 class="kc-hero-title">` is *not* used: keep the visually-hidden h1 and make the title an `h2`, three `.kc-count` tiles each `<time class="kc-count-value" dir="ltr" data-countdown datetime="{iso}">HH:MM:SS</time>` (tile 1 inside `[data-calendar-reset]` so the existing script rolls it over), the KvK block: day pips (`ol` with the existing `data-day-cell`/`data-status`/`data-outcome` and `data-day-mark` shapes), `kc-split` bar with both totals (`#1241 · 48.2M` / `#1187 · 39.5M`, `role="img"` + the existing `Kvk.SplitLabel` aria-label), the `Kvk.ByeNote`, `Kvk.ScoresNotPublished` and `_ApiProblem` notes, `_DataStatus`, and an "Open KvK" link; when `Model.Kvk` has no model the panel shows the `_ApiProblem` and still the tiles) · **search** (`data-home-find`, `id="home-find"`, `type="search"`, `data-suggest-url="/players/suggest"`, only when `player.lookup` is not hidden; submit button 44px) · **gift card** `section#gift-card.kc-panel--gold` · **"You" panel** (kept as is: `data-section="you"`, avatar, name, id, kingdom and alliance links, three stats incl. `you-gift-codes` link, `_DataStatus`, open link; the invite link `data-home-you="none"` for signed-in without a governor) · **Intel feed** · **Alliance tools** · **Kingdom and alliance fold** (`<details class="kc-panel kc-fold" open>`; inside: the alliance block `data-section="alliance"` and kingdom block `data-section="kingdom"` exactly as today's contents, restyled with `kc-` classes, `data-stat="power-gain"` kept).
- Gift card rules: count line via `Plural.Key("HomeKc.Gift.Count", n)` (`HomeKc.Gift.Count.None` when 0) with `.kc-bob` chest icon; "Newest:" + `<span class="kc-code" dir="ltr">`; **Claim** area:
  - `ClaimCase.Ready` and Redeem feature not hidden: `<form method="post" action="/home/claim">` with anti-forgery token (`@Html.AntiForgeryToken()`), button `.kc-btn` with `.kc-glint`, label `HomeKc.Gift.ClaimFor` (governor name or id); when `ToRedeem == 0` no form, show `HomeKc.Gift.AllDone` and a ghost link to `/gift-codes/me`.
  - every other case (or Redeem hidden): `<a class="kc-btn" href="/gift-codes">` labelled `HomeKc.Gift.Get`.
  - after a claim: a `role="status"` line from `TempData["HomeClaim"]` (parse the four numbers; unknown or malformed text renders nothing): `HomeKc.Gift.Result` `[redeemed, already]`; when `attention > 0` also `HomeKc.Gift.Attention` `[n]` with link `HomeKc.Gift.AttentionLink` to `/gift-codes/me`; the stop reason line from `HomeKc.Gift.Stopped.Paused|Postponed|Cap|NotEligible` (`Cap` takes `Gift.ClaimCap`); zero redeemed and zero already with no stop → `HomeKc.Gift.None`.
- Feed rules: `section[data-section="feed"]` with `<h2>` + `.kc-live` dot; `ol/ul.kc-feed` of `a.kc-feed-row.kc-slide[style="--kc-delay:{i*80}ms"]` (icon square `.kc-feed-icon--{tone}` with inline stroke SVG: chest for gift, trend arrow for watch, clock for quiet; title via the key + args — the watch label and percentage inside `<bdi>`; meta = age (`Plural.Key(FeedAge key, n)`; `HomeKc.Age.Now` when `n == 0`) + " · " + source; empty → `<p class="meta" data-feed-empty>` with `HomeKc.Feed.Empty`.
- Alliance tools: six `a.kc-tile` in `.kc-tiles` in this order and tones: Roster (gold, `/alliances/{kid}/{tag}` only when the home has a tag), Bear Hunt (ember, `/bear-hunt`, `BearHuntFeatures.View`), Sign-ups (sage, `/sign-ups`, `EventFeatures.Signups`), KvK (crimson, `/kvk`), Watchlist (violet, `/watchlist`, `HistoryFeatures.Watchlist`), History (teal, `/history/quiet`, `HistoryFeatures.Quiet`); a tile whose feature is hidden (`GateAsync` is `Hidden`) is omitted; the section is omitted when none remain. Icons: the mockup's SVG paths.
- Unconfigured (`!Model.Configured`): keep today's behaviour in new dress: `.kc-panel` notice with `data-state="not-configured"` (owner sees the admin link), the three search panels (player, alliance with `_SearchForm`, kingdom) as `kc-panel`s, and the `GameCalendar` view component (unchanged call).
- Strings (en / ar), inside the batch 2 block. Plural families list all five suffixes `.One .Two .Few .Many .Other`; English uses `One` and `Other` text for all, Arabic as given.
  - `HomeKc.WarRoom` "War Room" / "غرفة العمليات"
  - `HomeKc.Status.KvkPrep` "KvK prep · day {0} of {1}" / "تحضيرات حرب الممالك · اليوم {0} من {1}"
  - `HomeKc.Status.Next` "Next up · {0}" / "التالي · {0}"
  - `HomeKc.Status.Quiet` "Nothing scheduled right now" / "لا شيء مجدول الآن"
  - `HomeKc.Sub.Matchup` "Kingdom #{0} vs #{1}" / "المملكة #{0} ضد #{1}"
  - `HomeKc.Sub.Bye` "Kingdom #{0} · no opponent this round" / "المملكة #{0} · بلا خصم في هذه الجولة"
  - `HomeKc.Sub.Kingdom` "Kingdom #{0}" / "المملكة #{0}"
  - `HomeKc.Sub.Leading` "leading {0} days to {1}" / "متقدمة {0} أيام مقابل {1}"
  - `HomeKc.Sub.Behind` "behind {0} days to {1}" / "متأخرة {0} أيام مقابل {1}"
  - `HomeKc.Sub.Level` "level, {0} days each" / "متعادلتان، {0} أيام لكل منهما"
  - `HomeKc.Tile.Reset` "Daily reset" / "إعادة التعيين اليومية"
  - `HomeKc.Tile.NextEvent` "Next event" / "الحدث التالي"
  - `HomeKc.Tile.KvkDay` "KvK day {0}" / "يوم {0} من حرب الممالك"
  - `HomeKc.Tile.Then` "Then" / "ثم"
  - `HomeKc.Tile.None` "None scheduled" / "لا شيء مجدول"
  - `HomeKc.Gift.Count.{One,Other}` "1 free gift code" / "{0} free gift codes"; ar: One "رمز هدية مجاني واحد", Two "رمزا هدية مجانيان", Few "{0} رموز هدايا مجانية", Many "{0} رمز هدية مجاني", Other "{0} رمز هدية مجاني"; `HomeKc.Gift.Count.None` "No active gift codes" / "لا توجد رموز هدايا فعّالة"
  - `HomeKc.Gift.Newest` "Newest:" / "الأحدث:"
  - `HomeKc.Gift.ClaimFor` "Claim for {0}" / "استلام لـ {0}"
  - `HomeKc.Gift.Get` "Get codes" / "احصل على الرموز"
  - `HomeKc.Gift.AllDone` "All claimed" / "تم استلام الكل"
  - `HomeKc.Gift.Result` "Redeemed {0}, already had {1}." / "تم استرداد {0}، ولديك {1} مسبقاً."
  - `HomeKc.Gift.Attention` "{0} need attention." / "{0} تحتاج إلى انتباه."
  - `HomeKc.Gift.AttentionLink` "See details" / "عرض التفاصيل"
  - `HomeKc.Gift.None` "Nothing to claim right now." / "لا شيء للاستلام الآن."
  - `HomeKc.Gift.Stopped.Paused` "Redeeming is paused right now. Try again later." / "الاسترداد متوقف مؤقتاً الآن. حاول لاحقاً."
  - `HomeKc.Gift.Stopped.Postponed` "The game asked us to slow down. The rest will wait; try again soon." / "طلبت اللعبة التمهّل. سيتأخر الباقي؛ حاول بعد قليل."
  - `HomeKc.Gift.Stopped.Cap` "Stopped after {0} codes. Claim again for the rest." / "توقفنا بعد {0} رموز. اضغط استلام مرة أخرى للباقي."
  - `HomeKc.Gift.Stopped.NotEligible` "Claiming from Home is not available for your account. Use the gift codes page." / "الاستلام من الرئيسية غير متاح لحسابك. استخدم صفحة رموز الهدايا."
  - `HomeKc.Feed.Title` "Intel feed" / "موجز المعلومات"
  - `HomeKc.Feed.Empty` "Nothing new right now." / "لا جديد الآن."
  - `HomeKc.Feed.Code` "New gift code: {0}" / "رمز هدية جديد: {0}"
  - `HomeKc.Feed.Watch` "{0} {1} this week" / "{0} {1} هذا الأسبوع"
  - `HomeKc.Feed.Quiet.{One,Other}` "1 member quiet for {1}+ days" / "{0} members quiet for {1}+ days"; ar: One "عضو واحد هادئ منذ {1}+ أيام", Two "عضوان هادئان منذ {1}+ أيام", Few "{0} أعضاء هادئون منذ {1}+ أيام", Many "{0} عضواً هادئاً منذ {1}+ أيام", Other "{0} عضواً هادئاً منذ {1}+ أيام"
  - `HomeKc.Feed.Source.Codes` "gift codes" / "رموز الهدايا"; `.Watch` "watchlist" / "قائمة المراقبة"; `.Roster` "roster · signals, not login times" / "القائمة · إشارات نشاط لا أوقات دخول"
  - `HomeKc.Age.Now` "just now" / "الآن"
  - `HomeKc.Age.Minutes.{One,Other}` "1 min ago" / "{0} min ago"; ar: One "قبل دقيقة", Two "قبل دقيقتين", Few "قبل {0} دقائق", Many "قبل {0} دقيقة", Other "قبل {0} دقيقة"
  - `HomeKc.Age.Hours.{One,Other}` "1 h ago" / "{0} h ago"; ar: One "قبل ساعة", Two "قبل ساعتين", Few "قبل {0} ساعات", Many "قبل {0} ساعة", Other "قبل {0} ساعة"
  - `HomeKc.Age.Days.{One,Other}` "1 day ago" / "{0} days ago"; ar: One "قبل يوم", Two "قبل يومين", Few "قبل {0} أيام", Many "قبل {0} يوماً", Other "قبل {0} يوماً"
  - `HomeKc.Tools.Title` "Alliance tools" / "أدوات التحالف"; `HomeKc.Tool.Roster` "Roster" / "القائمة"; `HomeKc.Tool.History` "History" / "السجل"; Bear Hunt, Sign-ups, KvK, Watchlist reuse `Nav.BearHunt`, `Nav.Signups`, `Nav.Kvk`, `Nav.Watchlist`
  - `HomeKc.Fold.Title` "Your kingdom and alliance" / "مملكتك وتحالفك"
  - `HomeKc.CalendarLink` "Full calendar" / "التقويم الكامل" (link in the hero to `/events`, shown only when the calendar is visible)

- [ ] **Step 1: Failing tests** (`HomeDPageTests`, `FakeMightPulseClient` setup copied from `HomePageTests.ConfiguredFake`):
  - `Home_has_war_room_three_countdowns_and_split_bar`: `id="war-room"`, three `data-countdown` times, `role="img"` split with both totals, `class="kc-hero"`.
  - `Prep_day_status_line_names_day_and_total` (fixture with an in-progress day → `KvK prep · day 2 of 5`).
  - `Unconfigured_home_keeps_search_panels_and_marker`.
  - `Gift_card_shows_count_and_newest_code` and `Gift_card_hidden_when_gift_codes_hidden`.
  - `Anonymous_claim_is_a_link_not_a_form`: `href="/gift-codes"`, no `action="/home/claim"`.
  - `Approved_registered_governor_sees_a_claim_form_with_antiforgery_and_their_name` (use `UserSession` + the approved-claim and registration helpers from `GovernorClaimTests`/`GiftCodePlayers`).
  - `Claim_result_line_after_post`: POST then follow redirect → `role="status"` contains `Redeemed 1, already had 0.`; stop reasons render their text; a tampered `TempData` cannot inject markup (HTML-encoded).
  - `Feed_shows_rows_with_ages_and_links_and_is_capped` (setting `HomeFeedItems = 3` with 5 codes → exactly 3 `kc-feed-row`), `Feed_empty_line_when_nothing_new`.
  - `Hidden_features_drop_their_tiles` (hide bear hunt, watchlist → tiles absent; hide all → no `kc-tiles`).
  - `Arabic_home_is_rtl_and_uses_arabic_copy` (`dir="rtl"`, `غرفة العمليات`, `موجز المعلومات`; countdown and code elements carry `dir="ltr"`).
  - `Kingdom_and_alliance_fold_is_open_and_keeps_power_gain_stat`.
  - `Retry_after_meta_still_emitted_for_pending_sections`.
  - Update existing: `HomePageTests` line 117 (chronicle on Home) → assert **no** `class="chronicle"` on a configured home; `data-section="events"` assertions (lines 113 and nearby) → assert `data-section="war-room"` instead and that the next event name appears in a tile; every other assertion listed in Global Constraints keeps passing. `UxPassTests` quick-link assertions: replace "chips for gift codes / sign-ups / bear hunt" with the equivalent tile/gift-card assertions. `GovernorLinkTests.YouBlock` still finds `data-section="you"` followed by `</section>`: keep the panel a `<section>` with no nested `<section>`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~HomeDPageTests|FullyQualifiedName~HomePageTests|FullyQualifiedName~UxPassTests|FullyQualifiedName~GovernorLinkTests|FullyQualifiedName~PersonalHomeTests"`; expect FAIL.
- [ ] **Step 3:** Build the views and add the strings (both resx, same keys, in the delimited blocks). Each partial stays under ~120 lines.
- [ ] **Step 4:** Re-run the filter; expect PASS. Then `--filter "FullyQualifiedName~LocalizationTests"` (every key exists in both languages).
- [ ] **Step 5:** Commit `Home as the War Room: hero, gift card, intel feed, tool tiles`.

### Task 8: CSS and JS for Home

**Files:**
- Modify: `Kingshot-Utils/wwwroot/css/site.css` (new block at the very end, delete the old `home` section), `Kingshot-Utils/wwwroot/js/site.js` (only if needed, see below)
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (add)

**Interfaces:**
- Produces classes used in Task 7 (add inside the batch block only): `.kc-hero-top`, `.kc-hero-status`, `.kc-hero-title`, `.kc-hero-sub`, `.kc-hero-lead`, `.kc-tilegrid` (three-up `kc-count` grid; one column stack under 340px), `.kc-day-pips` (+ `.kc-day-pip--win|loss|tie|live|soon`, shape marks stay, colours come from the fixed win/enemy/info tokens), `.kc-split-totals` (two mono totals, mirrored under RTL), `.home-search` (50px field, gold search icon, 44px submit), `.kc-gift` (+ `.kc-gift-chest`, `.kc-gift-main`, `.kc-gift-result`), `.kc-feed-head`, `.kc-tools-title`, `.home-you`, `.home-stats`, `.home-fold-grid`. The `.kc-bob`, `.kc-glint`, `.kc-slide`, `.kc-rise` and `kc-ember` motion come from batch 1; the block only sets which elements carry them and the `--kc-delay` staggers (hero 0ms, gift 100ms, tiles 300-600ms in 60ms steps).
- Delete from `site.css`: every `.home-*` rule in the old `/* home */` section (about lines 3145-3640) that Task 7's markup no longer uses, found by `grep -o 'home-[a-z0-9-]*' Kingshot-Utils/Views -r` against the old selectors. Keep `.kvk-split*` and anything another page uses (check with the same grep over `Views/`), and the unrelated "Feature gates" rules that sit at the end of that section.
- JS: none required (countdowns, suggestions and rollover exist). If the claim button needs a double-submit guard, add in a block `/* ==== kc batch 2: home ==== */ … /* ==== end kc batch 2 ==== */` a `submit` handler on `form[action="/home/claim"]` that sets `aria-busy="true"` and `disabled` on its button after the first submit.

- [ ] **Step 1: Failing tests** (`SiteCssTests`):
  - `Batch2_block_exists_once_at_the_end`: `site.css` ends with `/* ==== end kc batch 2 ==== */` (plus whitespace) and contains `/* ==== kc batch 2: home ==== */` exactly once, and (when later batches have not merged) it is the last delimited block.
  - `No_selector_for_removed_home_markup`: none of `.home-vs`, `.home-days`, `.home-day`, `.home-members`, `.home-events`, `.home-event`, `.home-find`, `.home-quick`, `.home-grid`, `.home-block`, `.home-card`, `.home-foot` appears in `site.css`.
  - `Every_home_class_used_in_views_has_a_rule_or_is_a_hook`: every `class` token starting `kc-hero-`, `kc-gift`, `kc-day-`, `kc-tilegrid` found in `Views/Home/*.cshtml` appears as a selector in `site.css`.
  - Existing `SiteCssTests` (tokens defined, no raw colours, AA pairs, reduced motion) still pass with the new block, so the block uses only `var(--ks-…)` and `color-mix`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteCssTests`; expect FAIL.
- [ ] **Step 3:** Write the CSS to mockup D's values (hero gradient `160deg` panel to bg, gold border, tile `rgba` backdrop via `color-mix` of tokens, 10px split bar with growth transition `1.2s` from `--kc-split` set by an inline style, feed rows 12px padding, tile icons 46px, gift card gold gradient with 4px bottom edge). Responsive: single column to 640px, hero and gift side by side from 900px (hero spans two columns, feed and tools sit to its right) in a two-column grid. RTL: use logical properties (`inline-size`, `padding-inline`); the split bar's home fill starts at the inline start.
- [ ] **Step 4:** Re-run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~HomeDPageTests"`; expect PASS.
- [ ] **Step 5:** Commit `Home styles for the War Room; old home CSS removed`.

### Task 9: Screenshots, full suite, PR

**Files:** none new in the repo (shots go to `.superpowers/shots/batch-2/`, git-ignored).

- [ ] **Step 1:** Run the app: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`. With Playwright capture `/` at 390x844 and 1280x800 in English and Arabic (cookie `.AspNetCore.Culture=c%3Dar%7Cuic%3Dar`) into `.superpowers/shots/batch-2/home-{390,1280}-{en,ar}.png`, plus an unconfigured-home shot if the dev DB has no home kingdom. Check: hero readable before animation ends, countdowns tick, split bar grows, no clipped Arabic, 44px targets, focus ring on the search field, Claim button and feed rows, reduced motion (`page.emulateMedia({ reducedMotion: 'reduce' })`) stops every animation. Fix anything wrong in the Task 8 block and re-run `SiteCssTests`.
- [ ] **Step 2:** List for the owner (cannot be captured without sign-in and a database row): the signed-in approved-governor Claim states (ready, all claimed, result line, each stop reason) and the feed with watch and quiet rows.
- [ ] **Step 3:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 4:** Push and open the PR against the batch 1b branch (never merge). PR body: what changed; screenshots; the function checklist below; the lists-and-bounds table above; "**After merging:** Admin → Settings → Home feed and claim has the five new limits"; the owner questions below.

---

## Function checklist: every function on the old Home and where it lives now

| Old Home function | Now |
|---|---|
| Not configured: owner link to admin / visitor message, `data-state="not-configured"` | Same, in a `kc-panel` (Task 7, unconfigured branch) |
| Unconfigured: game calendar, player / alliance / kingdom search panels, alliance picker | Same panels as `kc-panel`s; `GameCalendar` component call unchanged |
| "Whose home" line with Change / Set link (`data-home-personal`) | Kept, under the header, above the War Room |
| Quick player search with live suggestions (`data-home-find`, `/players/suggest`) | Search field under the hero (same hooks, gated by `player.lookup`) |
| Quick chips: gift codes, sign-ups, bear hunt (gated) | Gift card (gift codes) and tool tiles (sign-ups, bear hunt) |
| "You" block: avatar, name, id, kingdom and alliance links, power + rank, 7-day gain, gift codes to redeem link, data age, open-player link, invite when unlinked | Kept as a panel (`data-section="you"`), same stats and hooks |
| KvK: season title, home vs opponent with scores, bye note, split bar with aria-label, five day pips with result shapes, scores-not-published note, API problem, data age, open KvK | War Room: status line (prep day n of m), subtitle, lead phrase, day pips with shapes, split bar with totals, same notes, `_DataStatus`, open KvK link |
| Alliance card: swatch, tag, name, power + rank, kills, 7-day gain, members meter, data age, open link | "Your kingdom and alliance" fold (open), same content |
| Kingdom card: name, power + rank, players, 7-day gain, data age, open link | Same fold |
| Game calendar: daily reset countdown (rolls over), coming events with sign-up links | Reset countdown is War Room tile 1 (same `[data-calendar-reset]` rollover); the event list lives on `/events` (already there); hero links to it |
| "Next events" list (5 API events) | War Room tiles 2 and 3 show the next ones; full list is `/events/{kid}` (link in the hero) |
| Chronicle band (day results, matchup) | Dropped: day pips in the hero carry the results; `/kvk` has the detail |
| `<meta name="retry-after">` for pending sections | Kept (`HomeVm.RetryAfterSeconds`) |
| Live-API rate limit on `Index` | Kept, and the same policy on `POST /home/claim` |
| New: gift card, Claim from Home, Intel feed, War Room countdowns, tool tiles, admin limits | Tasks 1-7 |

## Owner questions

1. "Registered and approved governor" is read as: signed in, has a linked governor ID with an **approved governor claim**, and is registered for auto-redeem. A governor ID linked without ever filing a claim gets the "Get codes" link instead of a Claim button. Say if every linked, registered ID should be able to claim from Home.
2. The Intel feed has no "View all" page (each row links to its own page). Say if you want one.
