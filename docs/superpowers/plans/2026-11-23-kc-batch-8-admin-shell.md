# Kingdom Command, Batch 8: Admin shell — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the owner area its new frame: six categories (spec 6.6), a category rail on desktop and a top sheet on phones,
a page header that carries the page's key status, sticky form action bars, a light "needs attention" Overview as the
new admin home, and the old tabbed `/admin` page split into real pages with old URLs redirecting. Every admin function stays.

**Architecture:** Every owner page already calls the one partial `_AdminNav` (or `_AdminHead`, which calls it) with its
section id, so the shell is rebuilt **inside that partial** and all ~28 pages get it without being edited. The admin
`div.admin` becomes a two-column grid on desktop (rail | content). `AdminNavigation` stays the single map. The Overview
reads only counts and states the stores already hold: three indexed `COUNT`/`MAX` queries, one `SELECT 1`, and in-memory
reads (key pool, redeem exits, crawler fields). The `/admin?tab=` page becomes four pages under their categories
(`/admin/settings`, `/admin/controls`, `/admin/status`, `/admin/password`), and `/admin` itself becomes the Overview.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Bootstrap 5.3.3 dark mode, Dapper over MySQL, vanilla JS, xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 4, 6.6, 6.7, 7, 8; Appendix A item 8).
Owner brief: "Admin page full redesign and categorize use better ones but preserve existing functionality but you can enhance
the process how its made."

## Global Constraints

- Worktree: `.claude/worktrees/kc-admin-shell`, branch `feature/kc-admin-shell`. **Stacked on batch 1b** (it supplies `kc-fold`,
  `PageRequest`, `Paged<T>`, `_Pager`, `PagerVm`, `SiteSettings.AdminListPageSize`). Tasks 1–5 do not need 1b. **Before Task 6, rebase onto
  batch 1b's branch** (ask the orchestrator for its name) and confirm `Views/Shared/_Pager.cshtml`, the `kc-fold` CSS and the
  `kc-fold` sample in `Views/AdminStyleGuide/Index.cshtml` exist. Where this plan says "kc-fold markup", copy the exact markup
  from that style-guide sample (the chevron element is 1b's choice). Batches 2–7 and 9–12 are separate PRs; never merge anything.
- This batch **consumes** 1b's pager and `AdminListPageSize`; it does not create or change them.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2` while iterating;
  full suite once at the end, in the background. Never without those flags.
- Everything configurable: the only new number is the Overview error window, a setting (Task 3). The Overview's count display cap
  (`AdminOverviewStore.CountCap = 1000`) is a safety bound on a query, not a business rule; the page shows "1,000+" beyond it.
- Never auto-pause sources: the Overview only reports; it has no button that pauses or resumes anything.
- CSS goes in ONE block at the end of `site.css`: `/* ==== kc batch 8: admin shell ==== */` … `/* ==== end kc batch 8 ==== */`.
  New strings go in ONE block at the end of both `.resx` files: `<!-- kc batch 8 -->` … `<!-- end kc batch 8 -->`. JS goes in a
  delimited block in `site.js` (`// ==== kc batch 8 ====` … `// ==== end kc batch 8 ====`). Old admin CSS/JS this batch makes dead is
  **deleted in place** (Task 7). No new JS libraries, no jQuery.
- Admin copy uses the existing resource-key style (`Admin.*`); both `SharedResource.resx` and `SharedResource.ar.resx` get every key
  with the exact text given below.
- Keep these hooks other tests rely on: `<div class="admin">`, `<header class="admin-top">`, `data-admin-title` on the page `<h1>`,
  `data-admin-cat="<id>"` + `aria-current=true` on the current category link, `href="<page>" aria-current=page` on the current page link
  (unquoted attribute values exactly as `_AdminNav` writes them today), `data-admin-done="saved"`-style flashes and
  `data-admin-error="<code>"` notices, `data-claim-prompt`, `data-cached-only`, `data-connection`, `data-key-tier`, `data-quota`,
  `data-keys-empty`, `data-key-id`.
- Quality bar (spec 8): 390px and desktop, English and Arabic (RTL), AA contrast, 44px targets, visible focus, reduced motion.
- Interim rule for inner pages (batches 9–12 redesign them): they only need to sit correctly in the shell and be dark and readable.

## Review Focus

1. **Old bookmark `/admin?tab=settings&done=saved` or `?tab=controls&conn=Ok`** lands on the new page with its flash. Pinned in Task 2.
2. **Overview weight**: opening `/admin` runs at most 5 SQL statements, each an indexed count/max/`SELECT 1`, never a table scan, and
   no call to MightPulse. Pinned in Task 4 (recording-database test).
3. **One check fails** (database down, key pool empty, redeem state row missing): that tile says "Could not be checked", the page
   still renders. Pinned in Task 4.
4. **Owner on a phone, Arabic**: the sheet opens, lists all six categories mirrored, the sticky save bar is not hidden behind the
   bottom tab bar. Task 8 (screenshots).
5. **Nothing lost**: every function of the old `/admin` page exists on a new page. Pinned by the checklist test in Task 2.
6. **Owner sign-in and claim flows** (`/admin/login`, `/admin/claim`, `?returnUrl`) still work, and sign-in still lands on `/admin`. Existing tests.

## Lists on these pages and how each is bounded (spec 6.7, goes in the PR)

| Page | List | Bound |
|---|---|---|
| Overview | nine attention tiles | fixed (nine) |
| Overview | nothing else grows with data | every figure is one `COUNT`/`MAX` over an indexed status or time column (window = setting), or an in-memory read |
| Admin menu (rail and sheet) | 6 categories, 28 pages | fixed |
| Status | API key health rows | in memory (`ApiKeyPool.Snapshot()`), paged with `PageRequest`/`_Pager` (param `keys`), size `SiteSettings.AdminListPageSize` |
| Settings, Controls, Password | none | forms |

Not paged because fixed: the nine tiles, the menu. The old page ran the live usage call and a database-size query on **every** tab;
now only Status does (Settings, Controls and Password no longer load `AdminStatus`).

## Where every function of the old `/admin` page lives now

| Old (in `/admin` tabs) | New home | Notes |
|---|---|---|
| Settings tab: home kingdom + alliance, site name, per-language names, banner, languages, limits, refresh and retention | `/admin/settings` (Site & security) | same form `POST /admin/settings`; same field names and validation |
| Settings tab: "Access" radio card (disabled, "coming later") | `/admin/settings` | kept as is (inert preview) |
| Controls tab: cached-only toggle, test connection, clear cache, download backup | `/admin/controls` (Site & security) | same POST routes; `GET /admin/backup` unchanged |
| Status tab: key tier, daily/minute quota bars, key health list, link to API keys, database reachable + size | `/admin/status` (Overview category) | key list now paged |
| Password tab: change owner password | `/admin/password` (Site & security) | same `POST /admin/password` |
| Claim-ownership prompt banner | `/admin` (Overview) | `data-claim-prompt` kept |
| "done" flashes (`saved`, `cache`, `cached-on`, `cached-off`, `password`) and the connection result | the page that did the action | POST handlers redirect to the new page |
| `/admin?tab=settings\|controls\|status\|password` | 301 to the page above (keeps `done` / `conn`) | `AdminLegacyRoutes` |
| New | `/admin` Overview "needs attention" board | spec 6.6 |
| Login, Claim | unchanged URLs; restyled with `kc-panel` | Task 8 |

Pages elsewhere keep every URL; only their category changes (Task 1). Category map:

| Category (id) | Pages (section ids) |
|---|---|
| Overview (`overview`) | overview `/admin`, status `/admin/status` |
| Community (`community`) | events, eventtypes (new nav entry, was reachable only from Events), bearhunt |
| Gift codes (`giftcodes`) | giftcodes, giftredeem (this page also holds code claims and the proxy list) |
| Members & access (`members`) | users, claims, plans, access, providers, removals |
| Data sources (`datasources`) | apiaccounts, keys, usage, crawler, data, history |
| Site & security (`site`) | settings, controls, password, traffic, blocking, audit, errors, logs, sitelog |

*Planner's call:* "sign-ups/lineups" are pages under `/admin/events/{id}`, so they live under Events; "proxies" and "code claims" are
sections of the Auto-redeem page, reached from its tab (the Overview's proxy tile links to `/admin/gift-redeem#redeem-exits`).
`/admin/style` (the style guide) stays unlisted, a developer tool.

---

### Task 0: Worktree state

- [ ] **Step 1:** The worktree and branch exist. Run `git status` (clean apart from this plan, which is already committed).

### Task 1: The new category map

**Files:**
- Modify: `Kingshot-Utils/Admin/AdminNavigation.cs`, `Kingshot-Utils/Resources/SharedResource.resx`, `Kingshot-Utils/Resources/SharedResource.ar.resx`,
  `Kingshot-Utils/Views/AdminEventTypes/Index.cshtml` (line 9: nav id `"events"` → `"eventtypes"`), `Kingshot-Utils/Views/AdminEventTypes/Edit.cshtml` (line 13, same change).
- Test: `Kingshot-Utils.Tests/Admin/AdminNavigationTests.cs`

**Interfaces:**
- Produces: same public types (`AdminSection(Id, Href, LabelKey)`, `AdminCategory(Id, LabelKey, Sections)`, `AdminNavigation.Categories`,
  `CategoryOf`, `Find`). Content replaced by exactly:

```csharp
public static readonly IReadOnlyList<AdminCategory> Categories =
[
    new("overview", "Admin.Cat.Overview", [
        new("overview", "/admin", "Admin.Tab.Overview"),
        new("status", "/admin/status", "Admin.Tab.Status"),
    ]),
    new("community", "Admin.Cat.Community", [
        new("events", "/admin/events", "Admin.Tab.Events"),
        new("eventtypes", "/admin/event-types", "Admin.Tab.EventTypes"),
        new("bearhunt", "/admin/bear-hunt", "Admin.Tab.BearHunt"),
    ]),
    new("giftcodes", "Admin.Cat.GiftCodes", [
        new("giftcodes", "/admin/gift-codes", "Admin.Tab.GiftCodes"),
        new("giftredeem", "/admin/gift-redeem", "Admin.Tab.GiftRedeem"),
    ]),
    new("members", "Admin.Cat.Members", [
        new("users", "/admin/users", "Admin.Tab.Users"),
        new("claims", "/admin/claims", "Admin.Tab.Claims"),
        new("plans", "/admin/plans", "Admin.Tab.Plans"),
        new("access", "/admin/access", "Admin.Tab.Access"),
        new("providers", "/admin/providers", "Admin.Tab.Providers"),
        new("removals", "/admin/removals", "Admin.Tab.Removals"),
    ]),
    new("datasources", "Admin.Cat.DataSources", [
        new("apiaccounts", "/admin/api-accounts", "Admin.Tab.ApiAccounts"),
        new("keys", "/admin/keys", "Admin.Tab.Keys"),
        new("usage", "/admin/usage", "Admin.Tab.Usage"),
        new("crawler", "/admin/crawler", "Admin.Tab.Crawler"),
        new("data", "/admin/data", "Admin.Tab.Data"),
        new("history", "/admin/history", "Admin.Tab.History"),
    ]),
    new("site", "Admin.Cat.SiteSecurity", [
        new("settings", "/admin/settings", "Admin.Tab.Settings"),
        new("controls", "/admin/controls", "Admin.Tab.Controls"),
        new("password", "/admin/password", "Admin.Tab.Password"),
        new("traffic", "/admin/traffic", "Admin.Tab.Traffic"),
        new("blocking", "/admin/blocking", "Admin.Tab.Blocking"),
        new("audit", "/admin/audit", "Admin.Tab.Audit"),
        new("errors", "/admin/errors", "Admin.Tab.Errors"),
        new("logs", "/admin/logs", "Admin.Tab.Logs"),
        new("sitelog", "/admin/site-log", "Admin.Tab.SiteLog"),
    ]),
];
```
  `CategoryOf` falls back to `Categories[0]` (overview). 28 sections.
- New resource keys (all in the `kc batch 8` block; delete the five old `Admin.Cat.Site/Data/People/Tools/Safety` entries in place from both files):

| Key | English | Arabic |
|---|---|---|
| `Admin.Cat.Overview` | Overview | نظرة عامة |
| `Admin.Cat.Community` | Community | المجتمع |
| `Admin.Cat.GiftCodes` | Gift codes | رموز الهدايا |
| `Admin.Cat.Members` | Members & access | الأعضاء والصلاحيات |
| `Admin.Cat.DataSources` | Data sources | مصادر البيانات |
| `Admin.Cat.SiteSecurity` | Site & security | الموقع والأمان |
| `Admin.Tab.Overview` | Overview | نظرة عامة |
| `Admin.Tab.EventTypes` | Event types | أنواع الفعاليات |

  (`&` is written `&amp;` in the resx XML.)

- [ ] **Step 1: Failing tests** (replace the bodies in `AdminNavigationTests`):
  - `Every_owner_page_appears_once`: ids distinct, `Assert.Equal(28, ids.Count)`.
  - `A_page_opens_its_own_area` Theory: `("overview","overview")`, `("status","overview")`, `("eventtypes","community")`, `("bearhunt","community")`, `("giftredeem","giftcodes")`, `("claims","members")`, `("plans","members")`, `("removals","members")`, `("crawler","datasources")`, `("history","datasources")`, `("settings","site")`, `("controls","site")`, `("sitelog","site")`, `("logs","site")`.
  - `Unknown_page_falls_back_to_the_first_area` → `"overview"`.
  - `No_page_still_points_at_a_tab_url`: `Assert.DoesNotContain("?tab=", href)` for every section.
  - `Every_label_has_english_and_arabic_text`: load both `.resx` with `XDocument.Load` (path from the repo root like `SiteJsReloadCapTests.RepoRoot`), assert every `Categories[*].LabelKey` and `Sections[*].LabelKey` has a non-blank `<value>` in each file.
  - `Owner_page_shows_its_area_and_page_name` (keep): `/admin/crawler` contains `data-admin-cat="datasources" aria-current=true` and `href="/admin/crawler" aria-current=page` and not `data-admin-cat="overview" aria-current`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~AdminNavigationTests`; expect FAIL.
- [ ] **Step 3:** Replace the map, add the resource block, delete the five old category keys, fix the two event-type views' nav id.
- [ ] **Step 4:** Re-run; expect PASS. (`/admin/settings` etc. do not exist yet, so only the unit tests and the crawler page test can pass; that is expected until Task 2.)
- [ ] **Step 5:** Commit `Admin: six categories from spec 6.6`.

### Task 2: Split `/admin` into real pages; old URLs redirect

**Files:**
- Create: `Kingshot-Utils/Admin/AdminLegacyRoutes.cs`, `Kingshot-Utils/Controllers/AdminOverviewController.cs`,
  `Kingshot-Utils/Views/AdminOverview/Index.cshtml` (a minimal page for now: `_AdminNav` with `"overview"`, the claim-prompt notice moved from the old page; Task 5 fills the board),
  `Kingshot-Utils/Views/Admin/Settings.cshtml`, `Controls.cshtml`, `Status.cshtml`, `Password.cshtml`.
- Modify: `Kingshot-Utils/Controllers/AdminController.cs`, `Kingshot-Utils/Models/AdminPageModel.cs`.
- Delete: `Kingshot-Utils/Views/Admin/Index.cshtml` (its markup moves into the four views, unchanged except for the points below).
- Test: `Kingshot-Utils.Tests/Admin/AdminLegacyRoutesTests.cs` (new), `Kingshot-Utils.Tests/Admin/AdminPageTests.cs` (update), plus the files in the update table.

**Interfaces:**
- Produces:
  `public static class AdminLegacyRoutes { public static string? TargetFor(string? tab, string? done, string? conn); }` in `Kingshot_Utils.Admin`.
  Rules: `tab` compared case-insensitively; `settings|controls|status|password` map to `/admin/settings`, `/admin/controls`, `/admin/status`, `/admin/password`;
  anything else (or null) → `null`. Append `?done=<done>` only when `done` is one of `saved, cache, cached-on, cached-off, password` (ordinal); append `conn=<conn>` (joined with `&` or `?`) only when `Enum.TryParse<MightPulseStatus>(conn, out var s) && Enum.IsDefined(s)`, written as `s.ToString()`. Nothing else from the query is forwarded.
  `AdminOverviewController`: `[Route("admin")] [Authorize(Policy = AdminAuth.OwnerPolicy)]`, ctor `(AccountService accounts, CurrentVisitor visitor)`;
  `[HttpGet("")] Index(string? tab, string? done, string? conn, CancellationToken ct)`: if `AdminLegacyRoutes.TargetFor(...)` is non-null → `RedirectPermanent(target)`; else set
  `ViewData["ClaimPrompt"] = visitor.UserId is { } uid && !await accounts.IsOwnerAsync(uid, ct) && !await accounts.OwnerExistsAsync(ct);` (the exact expression the old `AdminController.Index` used) and `return View();`.
  `AdminController`: remove `Index`/`ParseTab`'s default-to-Settings use; add `[HttpGet("settings")] Settings(string? done)`, `[HttpGet("controls")] Controls(string? done, string? conn)`, `[HttpGet("status")] Status(string? done)`, `[HttpGet("password")] Password(string? done)`.
  Each loads `settingsService.GetAsync` and returns `View("<Name>", await PageAsync(AdminTab.<Name>, settings, SettingsForm.From(settings), [], Whitelist(done, DoneCodes), ParseConnection(conn), ct))`.
  `PageAsync` loads `AdminStatus` **only when `tab == AdminTab.Status`**; `AdminPageModel.Status` becomes `AdminStatus?`.
  `RedirectToTab` now builds `/admin/<tab lower>` + `?done=…` / `&conn=…` (same whitelisting as before).
  Error re-renders: `SaveSettings` → `View("Settings", …)`, `ChangePassword` → `View("Password", …)`.
  Views: each new view starts `<div class="admin">` + `<partial name="_AdminNav" model='"settings"' />` (ids: `settings`, `controls`, `status`, `password`) and keeps the old inline `data-admin-done` flash and `data-admin-error` notices **verbatim** (so existing assertions hold); only the pane wrappers (`tab-content`, `tab-pane`, `id="pane-*"`, `role="tabpanel"`) and the `AdminNavToggle` view-data go away. Status keeps `status.Usage`/`status.Keys` access behind `Model.Status!`.

- [ ] **Step 1: Failing tests**
  - `AdminLegacyRoutesTests` (Theory):
    `("settings",null,null) → "/admin/settings"`, `("Controls","cache","Ok") → "/admin/controls?done=cache&conn=Ok"`, `("status",null,null) → "/admin/status"`,
    `("password","password",null) → "/admin/password?done=password"`, `("settings","evil\"><x>",null) → "/admin/settings"`, `("settings",null,"nope") → "/admin/settings"`, `("bogus","saved",null) → null`, `(null,"saved",null) → null`.
  - `AdminPageTests` new/changed:
    `Old_tab_urls_redirect_permanently`: signed-in owner, `GET /admin?tab=status` → `HttpStatusCode.MovedPermanently`, `Location` `/admin/status`; `GET /admin?tab=controls&conn=Ok&done=cache` → `/admin/controls?done=cache&conn=Ok`.
    `Overview_is_the_admin_home`: `GET /admin` → 200, contains `class="admin"` and `data-admin-cat="overview" aria-current=true`.
    `Each_old_function_exists_on_its_new_page` (the checklist): owner GETs and asserts
      `/admin/settings` contains `action="/admin/settings"` and each of `name="HomeKingdomId"`, `HomeAllianceTag`, `SiteName`, `Banner`, `EnabledCultures`, `DefaultCulture`, `InteractiveDailyReserve`, `PerIpPermitsPerMinute`, `AutoRefreshAgeHours`, `HomeScoresRefreshMinutes`, `HomeDataRefreshMinutes`, `RefreshLogRetentionDays`;
      `/admin/controls` contains `action="/admin/cached-only"`, `action="/admin/test-connection"`, `action="/admin/cache/clear"`, `href="/admin/backup"`, `data-cached-only=`;
      `/admin/status` contains `data-key-tier=`, `href="/admin/keys"`, and the database state text `Admin.Status.DbReachable` (assert on the English "Reachable" text the resx gives);
      `/admin/password` contains `action="/admin/password"`, `name="current"`, `name="next"`.
    `Settings_page_does_not_call_the_usage_endpoint`: `FakeMightPulseClient` counts `GetUsageAsync` calls; `GET /admin/settings`, `/admin/controls`, `/admin/password` → 0 calls; `GET /admin/status` → 1.
  - Update existing tests (mechanical):

| File | Change |
|---|---|
| `Admin/AdminPageTests.cs` | every `PostFormAsync("/admin", "/admin/settings", …)` → form page `"/admin/settings"`; `"/admin/cached-only"`, `"/admin/test-connection"`, `"/admin/cache/clear"` → form page `"/admin/controls"`; `"/admin/password"` → form page `"/admin/password"`; `GetAsync("/admin?tab=status")` → `"/admin/status"`; the two `GetAsync("/admin")` that read settings fields (`Home_fields_carry_the_input_limits`, `Settings_page_has_a_name_input_for_each_non_default_enabled_language`) → `"/admin/settings"`; `Status_never_contains_full_api_key` → `"/admin/status"` (it asserts `/admin/keys` link) |
| `Admin/AuditLogTests.cs` | lines 21, 65: `"/admin?tab=controls"` → `"/admin/controls"` |
| `Diagnostics/TracingTests.cs` | line 44: same |
| `Keys/AdminKeysPageTests.cs` | line 261: `"/admin?tab=status"` → `"/admin/status"` |

  `Accounts/OwnerTests`, `Admin/AdminAuthTests`, `Accounts/AccountPageTests`, `Accounts/AdminUsersPageTests` only GET `/admin` and check status codes, redirects and `data-claim-prompt`; they stay valid because `/admin` keeps the claim prompt (do not edit them; run them).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~AdminLegacyRoutesTests|FullyQualifiedName~AdminPageTests"`; expect FAIL.
- [ ] **Step 3:** Implement as above. Delete `Views/Admin/Index.cshtml`. Remove the unused `AdminNavToggle` branch from `_AdminNav` in Task 6, not here (the partial still compiles).
- [ ] **Step 4:** Re-run those plus `--filter "FullyQualifiedName~OwnerTests|FullyQualifiedName~AdminAuthTests|FullyQualifiedName~AuditLogTests|FullyQualifiedName~TracingTests|FullyQualifiedName~AdminKeysPageTests|FullyQualifiedName~AccountPageTests|FullyQualifiedName~AdminNavigationTests"`; expect PASS.
- [ ] **Step 5:** Commit `Admin: /admin tabs become real pages; old tab URLs redirect`.

### Task 3: The Overview error-window setting

**Files:**
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Models/AdminPageModel.cs` (`SettingsForm`), `Kingshot-Utils/Controllers/AdminController.cs` (`SaveSettings`), `Kingshot-Utils/Views/Admin/Settings.cshtml`, both resx (batch 8 block).
- Test: `Kingshot-Utils.Tests/Admin/AdminPageTests.cs`, `Kingshot-Utils.Tests/Settings/OverviewWindowSettingTests.cs` (new).

**Interfaces:**
- Produces: `SiteSettings.OverviewWindowHours` (`int`, `init`, default `24`); constants `SiteSettings.MinOverviewWindowHours = 1`, `MaxOverviewWindowHours = 720`.
  `SettingsForm.OverviewWindowHours` (`int?`), copied in `From`. Validation in `SaveSettings`: `if (form.OverviewWindowHours is not (>= SiteSettings.MinOverviewWindowHours and <= SiteSettings.MaxOverviewWindowHours)) errors.Add("OverviewWindowRange");` and saved into `current with { OverviewWindowHours = … }`.
  Settings view: new fold "Owner overview" after "Refresh and retention", using the `_AdminFold` partial and `<details class="admin-fold">` exactly like its neighbours (Task 8 converts all folds to `kc-fold` at once), one number input `id="OverviewWindowHours" name="OverviewWindowHours" type="number" inputmode="numeric" min="1" max="720" step="1" required aria-describedby="overviewwindow-help"`.
- Resource keys (batch 8 block):

| Key | English | Arabic |
|---|---|---|
| `Admin.Settings.OverviewTitle` | Owner overview | نظرة المالك العامة |
| `Admin.Settings.OverviewHint` | Counts errors from the last {0} hours | يعدّ الأخطاء خلال آخر {0} ساعة |
| `Admin.Settings.OverviewWindow` | Error window (hours) | نافذة الأخطاء (بالساعات) |
| `Admin.Settings.OverviewWindowHelp` | How far back the Overview counts recent errors. 1 to 720. | إلى أي مدة سابقة تحسب النظرة العامة الأخطاء الحديثة. من 1 إلى 720. |
| `Admin.Error.OverviewWindowRange` | The error window must be between 1 and 720 hours. | يجب أن تكون نافذة الأخطاء بين 1 و720 ساعة. |

- [ ] **Step 1: Failing tests**
  - `OverviewWindowSettingTests.Stored_settings_without_the_field_get_24`: write JSON `{"siteName":"X"}` straight into `site_settings` (same technique as `SiteSettingsNameTests.Stored_settings_without_localized_names_keep_their_stored_name`), load via `ISiteSettingsService` → `OverviewWindowHours == 24`.
  - `AdminPageTests`: add `["OverviewWindowHours"] = "24"` to the `Form()` helper defaults (all existing settings posts need it, since the field is required); `Theory` `Overview_window_out_of_range_is_rejected` with `"0"`, `"721"`, `""` → `data-admin-error="OverviewWindowRange"`; `Valid_window_persists` → post `"48"`, then `(await Settings(f)).OverviewWindowHours == 48`.
  - `GET /admin/settings` contains `name="OverviewWindowHours"` and `value="24"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~OverviewWindowSettingTests|FullyQualifiedName~AdminPageTests"`; expect FAIL.
- [ ] **Step 3:** Implement; Arabic strings exactly as the table.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Admin: Overview error window is a setting`.

### Task 4: Overview data (store, rules, service)

**Files:**
- Create: `Kingshot-Utils/Features/Admin/AdminOverviewStore.cs`, `Kingshot-Utils/Features/Admin/AttentionRules.cs`, `Kingshot-Utils/Features/Admin/AdminOverviewService.cs`.
- Modify: `Kingshot-Utils/Program.cs` (register next to `AdminStatusService`: `builder.Services.AddScoped<Kingshot_Utils.Features.Admin.AdminOverviewStore>();` and `AdminOverviewService`, both scoped).
- Create (test helper): `Kingshot-Utils.Tests/Infrastructure/RecordingMySqlDb.cs`.
- Test: `Kingshot-Utils.Tests/Admin/AttentionRulesTests.cs`, `Kingshot-Utils.Tests/Admin/AdminOverviewStoreTests.cs`, `Kingshot-Utils.Tests/Admin/AdminOverviewServiceTests.cs`.

**Interfaces:**
- Produces (namespace `Kingshot_Utils.Features.Admin`):

```csharp
public enum AttentionLevel { Bad, Warn, Ok, Off, Unknown }   // declaration order is the sort order: Bad first

/// One tile of the Overview. Id is one of: claims, codes, keys, accounts, redeem, proxies, errors, crawler, database.
public sealed record AttentionItem(
    string Id,
    AttentionLevel Level,
    string SummaryKey,                 // a resource key, e.g. "Admin.Overview.Claims.Waiting"
    IReadOnlyList<string> SummaryArgs, // already formatted for display
    string Href,
    long? Count = null)
{
    public bool NeedsAttention => Level is AttentionLevel.Bad or AttentionLevel.Warn;
}

public sealed class AdminOverviewStore(IMySqlDb db, TimeProvider time)
{
    public const int CountCap = 1000;
    public Task<long> OpenClaimCountAsync(CancellationToken ct = default);   // SELECT COUNT(*) FROM governor_claims WHERE status = 'open'   (ix_governor_claims_status)
    public Task<long> PendingCodeCountAsync(CancellationToken ct = default); // SELECT COUNT(*) FROM gift_codes WHERE status = 'pending'      (ix_gift_codes_status)
    public Task<(long Count, bool Capped)> RecentErrorCountAsync(int hours, CancellationToken ct = default);
        // SELECT COUNT(*) FROM (SELECT 1 FROM error_log WHERE utc >= @since LIMIT @cap) t   with @cap = CountCap + 1; Capped = count > CountCap; returned Count is min(count, CountCap)   (ix_error_log_utc)
    public Task<bool> PingAsync(CancellationToken ct = default);             // SELECT 1; false on any exception except OperationCanceledException
}

public static class AttentionRules   // pure, no I/O: every threshold in the plan lives here
{
    public static bool IsUsable(ApiKeyHealth h, DateTimeOffset now);
        // h.Enabled && !h.Invalid && !h.BreakerOpen && !(h.BlockedUntil is { } b && b > now) && h.Latest?.RemainingDay != 0
    public static AttentionItem Claims(long open);
    public static AttentionItem Codes(long pending);
    public static AttentionItem Keys(IReadOnlyList<ApiKeyHealth> keys, DateTimeOffset now);
    public static AttentionItem Accounts(IReadOnlyList<ApiKeyHealth> keys, DateTimeOffset now);
    public static AttentionItem Redeem(bool enabled, RedeemState state, DateTime nowUtc);
    public static AttentionItem Proxies(bool redeemEnabled, IReadOnlyList<ExitStatus> exits, DateTime nowUtc);
    public static AttentionItem Errors(long count, bool capped, int hours);
    public static AttentionItem Crawler(bool enabled, DateTimeOffset? lastTickUtc, string? lastError);
    public static AttentionItem Database(bool reachable);
    public static AttentionItem Unknown(string id, string href);   // "Could not be checked"
}

public sealed record AdminOverview(IReadOnlyList<AttentionItem> Items)
{
    public IReadOnlyList<AttentionItem> Attention => Items.Where(i => i.NeedsAttention).OrderBy(i => i.Level).ToList();
    public IReadOnlyList<AttentionItem> Clear => Items.Where(i => !i.NeedsAttention).ToList();
}

public sealed class AdminOverviewService(AdminOverviewStore store, ApiKeyPool pool, GiftRedeemService redeem, IRedeemExits exits,
    CrawlerJob crawler, ISiteSettingsService settings, TimeProvider time, ILogger<AdminOverviewService> logger)
{
    public Task<AdminOverview> GetAsync(CancellationToken ct = default);
}
```
  Rules (exact):
  - `Claims`: `Ok` / key `Admin.Overview.Claims.None` when 0; else `Warn` / `Admin.Overview.Claims.Waiting`, args `[count]`, `Count = count`. Href `/admin/claims`.
  - `Codes`: 0 → `Ok` `Admin.Overview.Codes.None`; else `Warn` `Admin.Overview.Codes.Waiting`. Href `/admin/gift-codes`.
  - `Keys` (href `/admin/keys`): no keys → `Warn` `Admin.Overview.Keys.None`; usable == 0 → `Bad` `Admin.Overview.Keys.NoneUsable` args `[total]`; usable < enabled-and-valid count? Use: `usable < total` → `Warn` `Admin.Overview.Keys.Some` args `[usable, total]`; else `Ok` `Admin.Overview.Keys.All` args `[total]`.
  - `Accounts` (href `/admin/api-accounts`): group keys by `AccountGroup` (ordinal ignore case). No keys → `Off` `Admin.Overview.Accounts.None`. `broken` = groups with zero usable keys. broken == groups → `Bad` `Admin.Overview.Accounts.AllDown` args `[groups]`; broken > 0 → `Warn` `Admin.Overview.Accounts.SomeDown` args `[broken, groups]`; else `Ok` `Admin.Overview.Accounts.AllUp` args `[groups]`.
  - `Redeem` (href `/admin/gift-redeem`): `!enabled` → `Off` `Admin.Overview.Redeem.Off`; `state.IsPaused(nowUtc)`: reason `owner` → `Warn`, any other → `Bad`; key `Admin.Overview.Redeem.Paused` args `[reasonText]` where `reasonText` is the English/Arabic is **not** resolved here: pass the reason code as the arg and let the view translate through `Admin.Overview.Pause.<reason>` (fallback to the raw code); not paused → `Ok` `Admin.Overview.Redeem.Running`.
  - `Proxies` (href `/admin/gift-redeem#redeem-exits`): `!redeemEnabled` → `Off` `Admin.Overview.Proxies.Off`; no exit with `IsProxy` → `Off` `Admin.Overview.Proxies.DirectOnly`; `ready` = exits whose `CoolingUntilUtc` is null or `<= nowUtc`; ready == 0 → `Bad` `Admin.Overview.Proxies.AllCooling`; ready < total → `Warn` `Admin.Overview.Proxies.Some` args `[ready, total]`; else `Ok` `Admin.Overview.Proxies.Ready` args `[ready, total]`.
  - `Errors` (href `/admin/errors`): count 0 → `Ok` `Admin.Overview.Errors.None` args `[hours]`; else `Warn` `Admin.Overview.Errors.Some` args `[countText, hours]` where `countText = count.ToString("N0", CultureInfo.InvariantCulture) + (capped ? "+" : "")`, `Count = count`.
  - `Crawler` (href `/admin/crawler`): `!enabled` → `Off` `Admin.Overview.Crawler.Off`; `lastError` non-blank → `Warn` `Admin.Overview.Crawler.Error` (the error text is **never** shown here, it can hold a URL; the crawler page shows it); `lastTickUtc` null → `Ok` `Admin.Overview.Crawler.Waiting`; else `Ok` `Admin.Overview.Crawler.Running`.
  - `Database` (href `/admin/status`): reachable → `Ok` `Admin.Overview.Database.Ok`; else `Bad` `Admin.Overview.Database.Down`.
  - `Unknown(id, href)`: `Level.Unknown`, key `Admin.Overview.Unknown`, no args. `NeedsAttention` is false for `Unknown`, but the Overview lists Unknown items in the attention group's header count? No: Unknown sits in "All clear" with its own chip (see Task 5).
  - `AdminOverviewService.GetAsync`: reads `settings` once; then each of the nine checks runs **sequentially**, each wrapped `try { … } catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Overview check {Id} failed", id); items.Add(AttentionRules.Unknown(id, href)); }`. Order of `Items`: claims, codes, keys, accounts, redeem, proxies, errors, crawler, database. Uses `await pool.EnsureLoadedAsync(ct)` then `pool.Snapshot()`; `redeem.StateAsync(ct)`; `exits.Status(settings)`; `crawler.LastTickUtc`, `crawler.LastError` (in-memory properties; **never** `CrawlerJob.StatsAsync`, which groups the whole crawl queue); `settings.CrawlerEnabled`, `settings.GiftRedeemEnabled`, `settings.OverviewWindowHours`. It never calls `IMightPulseClient`.
- Test helper: `RecordingMySqlDb : IMySqlDb` wraps an inner `IMySqlDb`, appends each statement's SQL to `public List<string> Statements`, and delegates every member.

- [ ] **Step 1: Failing tests**
  - `AttentionRulesTests` (pure): for every rule above, one `[Fact]` per branch, e.g. `Keys_with_none_usable_is_bad` (two keys, both `BreakerOpen: true` → `Level.Bad`, `SummaryKey == "Admin.Overview.Keys.NoneUsable"`, `SummaryArgs == ["2"]`); `Key_with_zero_remaining_day_is_not_usable` (`Latest = new RateLimitSnapshot(null, null, null, 5000, 0, null)`); `Key_blocked_until_the_future_is_not_usable`; `Accounts_group_by_account_group` (two keys in `"a"` unusable, one in `"b"` usable → `Warn`, args `["1","2"]`); `Redeem_paused_by_owner_is_warn_and_other_reasons_are_bad`; `Redeem_off_is_off_even_when_paused`; `Proxies_none_cooling_is_ok` / `all cooling is bad` / `direct only is off`; `Errors_capped_shows_plus` (`count 1000, capped true, hours 24` → args `["1,000+", "24"]`); `Crawler_error_never_leaks_its_text` (`lastError = "https://x/?key=secret"` → no arg contains `secret`); `Database_down_is_bad`; `NeedsAttention` is true only for Bad and Warn; `AdminOverview.Attention` is ordered Bad before Warn.
  - `AdminOverviewStoreTests` (uses `SiteFactory` DB like other store tests): seed 2 open + 1 approved `governor_claims` (helper from `Accounts/` tests) → `OpenClaimCountAsync() == 2`; seed 3 pending + 1 active `gift_codes` → `PendingCodeCountAsync() == 3`; insert 5 `error_log` rows at `now - 1h` and 2 at `now - 30h` → `RecentErrorCountAsync(24) == (5, false)`; `RecentErrorCountAsync(48) == (7, false)`; insert `CountCap + 5` rows → `(1000, true)`; `PingAsync() == true`.
  - `Overview_queries_are_bounded` (in the same file): wrap the factory's `IMySqlDb` in `RecordingMySqlDb`, build `new AdminOverviewStore(recording, TimeProvider.System)`, call all four methods; assert `recording.Statements.Count == 4`, every statement matches `Regex.IsMatch(sql, @"COUNT\(\*\)|SELECT 1")`, none matches `\bGROUP BY\b|information_schema|\bJOIN\b`, and `RecentErrorCountAsync`'s statement contains `LIMIT @cap` and `WHERE utc >=`.
  - `AdminOverviewServiceTests`: `Failing_check_becomes_Unknown_not_an_error` (build the service with a `RecordingMySqlDb` subclass or an `AdminOverviewStore` fake that throws from `OpenClaimCountAsync`; assert the other eight items are present and the claims item has `Level.Unknown`); `Does_not_call_the_usage_endpoint` (`FakeMightPulseClient` usage call count stays 0 across `GetAsync`); `Statement_budget`: `GetAsync` on a seeded DB issues ≤ 5 SQL statements (4 from the store + 1 `SELECT … FROM gift_redeem_state WHERE id = 1` from `StateAsync`).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~AttentionRulesTests|FullyQualifiedName~AdminOverviewStoreTests|FullyQualifiedName~AdminOverviewServiceTests"`; expect FAIL.
- [ ] **Step 3:** Implement. `AttentionRules` holds all logic; the service only gathers inputs.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Admin: Overview data (nine cheap checks)`.

### Task 5: The Overview page

**Files:**
- Modify: `Kingshot-Utils/Controllers/AdminOverviewController.cs`, `Kingshot-Utils/Views/AdminOverview/Index.cshtml`, both resx (batch 8 block).
- Test: `Kingshot-Utils.Tests/Admin/AdminOverviewPageTests.cs`

**Interfaces:**
- Consumes: `AdminOverviewService.GetAsync`; `_AdminNav` (`"overview"`); `ViewData["AdminHeadStatus"]` (Task 6 defines it; this task sets it as `AdminHeadStatus`, see below, so build Task 6's record first or add the record here: it lives in `Kingshot-Utils/Features/Admin/AdminHeadStatus.cs`, **created in this task**, used by Task 6 and 8).
- Produces: `public sealed record AdminHeadStatus(string Text, string Tone) { public const string ViewDataKey = "AdminHeadStatus"; }` with `Tone` one of `ok`, `warn`, `bad`, `info`.
  `AdminOverviewController` gains the `AdminOverviewService` ctor argument; `Index` returns `View(await overview.GetAsync(ct))` (model `AdminOverview`) and sets `ViewData[AdminHeadStatus.ViewDataKey]` to `Attention.Count == 0 ? new(L["Admin.Overview.HeaderClear"], "ok") : new(string.Format(L["Admin.Overview.HeaderNeeds"], Attention.Count), Attention.Any(i => i.Level == Bad) ? "bad" : "warn")` (use `IStringLocalizer`/`IViewLocalizer` the way other controllers in this project resolve resource text; if none does, set the two keys in the view instead and pass only count and tone through ViewData).
  View markup (inside `<div class="admin">` after the `_AdminNav` partial and the claim-prompt notice copied from the old page, unchanged):
  - `<p class="meta admin-card-lede">@L["Admin.Overview.Lede"]</p>`
  - If `Attention.Count == 0`: `<div class="kc-panel admin-board-empty" data-overview-empty><p>@L["Admin.Overview.Nothing"]</p></div>`; else `<h2 class="kc-section-title">@L["Admin.Overview.NeedsHeading"]</h2><ul class="admin-board" data-overview="attention">` with one `<li>` per attention item.
  - Tile markup (same for both groups): `<li><a class="admin-item admin-item--@level" href="@item.Href" data-overview-item="@item.Id" data-level="@level"><span class="admin-item-title">@L[$"Admin.Overview.{Pascal(id)}.Title"]</span><span class="admin-item-count num" dir="ltr">@(item.Count)</span><span class="admin-item-summary">@summary</span><span class="admin-item-chip chip">@L[$"Admin.Overview.Level.{level}"]</span><span class="admin-item-go">@L["Admin.Overview.Open"]</span></a></li>`. `Pascal(id)` maps `claims→Claims, codes→Codes, keys→Keys, accounts→Accounts, redeem→Redeem, proxies→Proxies, errors→Errors, crawler→Crawler, database→Database`. The count span is omitted when `Count is null`. `summary` = `string.Format(L[item.SummaryKey].Value, item.SummaryArgs.Cast<object>().ToArray())`; for `redeem` with key `Admin.Overview.Redeem.Paused` the single arg is translated first: `L[$"Admin.Overview.Pause.{arg}"]` if that key exists (check `.ResourceNotFound`) else the raw arg.
  - The "All clear" group is a `kc-fold` (copy 1b's markup), **closed**, titled `@L["Admin.Overview.ClearHeading"]` with a count chip of `Clear.Count`, containing the same `<ul class="admin-board" data-overview="clear">`. (Closed costs nothing extra: the data is already loaded.)
  - Footer links row: `<p class="meta"><a href="/admin/status">@L["Admin.Overview.SiteStatus"]</a></p>`.
- Resource keys (batch 8 block):

| Key | English | Arabic |
|---|---|---|
| `Admin.Overview.Lede` | What needs you right now. Everything here comes from what the site already stores; nothing on this page calls the game or MightPulse. | ما يحتاج إليك الآن. كل ما هنا من بيانات الموقع المخزّنة، ولا شيء في هذه الصفحة يتصل باللعبة أو MightPulse. |
| `Admin.Overview.NeedsHeading` | Needs attention | يحتاج انتباهك |
| `Admin.Overview.ClearHeading` | All clear | كل شيء سليم |
| `Admin.Overview.Nothing` | Nothing needs you right now. | لا شيء يحتاج إليك الآن. |
| `Admin.Overview.HeaderClear` | All clear | كل شيء سليم |
| `Admin.Overview.HeaderNeeds` | {0} need attention | {0} تحتاج انتباهك |
| `Admin.Overview.Open` | Open | فتح |
| `Admin.Overview.SiteStatus` | Site status and API quota | حالة الموقع وحصة API |
| `Admin.Overview.Unknown` | Could not be checked just now | تعذّر الفحص الآن |
| `Admin.Overview.Level.Bad` | Problem | مشكلة |
| `Admin.Overview.Level.Warn` | Check | راجِع |
| `Admin.Overview.Level.Ok` | OK | سليم |
| `Admin.Overview.Level.Off` | Off | متوقف |
| `Admin.Overview.Level.Unknown` | Unknown | غير معروف |
| `Admin.Overview.Claims.Title` | Governor claims | طلبات ملكية المعرّف |
| `Admin.Overview.Claims.None` | No claims waiting | لا طلبات معلّقة |
| `Admin.Overview.Claims.Waiting` | {0} waiting for your decision | {0} بانتظار قرارك |
| `Admin.Overview.Codes.Title` | Gift codes to review | رموز هدايا للمراجعة |
| `Admin.Overview.Codes.None` | The review queue is empty | قائمة المراجعة فارغة |
| `Admin.Overview.Codes.Waiting` | {0} waiting to be approved or rejected | {0} بانتظار الموافقة أو الرفض |
| `Admin.Overview.Keys.Title` | API keys | مفاتيح API |
| `Admin.Overview.Keys.None` | No API keys added yet | لم تُضف مفاتيح API بعد |
| `Admin.Overview.Keys.NoneUsable` | None of the {0} keys can take calls | لا يقبل أي من المفاتيح الـ {0} الطلبات |
| `Admin.Overview.Keys.Some` | {0} of {1} keys can take calls | {0} من {1} مفاتيح تقبل الطلبات |
| `Admin.Overview.Keys.All` | All {0} keys can take calls | كل المفاتيح الـ {0} تقبل الطلبات |
| `Admin.Overview.Accounts.Title` | MightPulse accounts | حسابات MightPulse |
| `Admin.Overview.Accounts.None` | No accounts have keys yet | لا حسابات لها مفاتيح بعد |
| `Admin.Overview.Accounts.AllDown` | None of the {0} accounts has a key that can take calls | لا يملك أي من الحسابات الـ {0} مفتاحاً يقبل الطلبات |
| `Admin.Overview.Accounts.SomeDown` | {0} of {1} accounts have no key that can take calls | {0} من {1} حسابات بلا مفتاح يقبل الطلبات |
| `Admin.Overview.Accounts.AllUp` | All {0} accounts have a working key | لكل حسابات الـ {0} مفتاح يعمل |
| `Admin.Overview.Redeem.Title` | Auto-redeem | الاستلام التلقائي |
| `Admin.Overview.Redeem.Off` | Auto-redeem is switched off | الاستلام التلقائي متوقف |
| `Admin.Overview.Redeem.Running` | Running | يعمل |
| `Admin.Overview.Redeem.Paused` | Paused: {0} | متوقف مؤقتاً: {0} |
| `Admin.Overview.Pause.rate-limit` | the game asked us to slow down | طلبت اللعبة التمهّل |
| `Admin.Overview.Pause.exits` | every connection is cooling down | كل الاتصالات في فترة تهدئة |
| `Admin.Overview.Pause.captcha` | a captcha is blocking it | كابتشا تعيق العملية |
| `Admin.Overview.Pause.owner` | paused by you | أوقفتَه أنت |
| `Admin.Overview.Proxies.Title` | Proxies | الوكلاء (Proxy) |
| `Admin.Overview.Proxies.Off` | Auto-redeem is off, so no proxy is used | الاستلام التلقائي متوقف، فلا يُستخدم وكيل |
| `Admin.Overview.Proxies.DirectOnly` | Using the direct connection only | يُستخدم الاتصال المباشر فقط |
| `Admin.Overview.Proxies.Ready` | {0} of {1} connections ready | {0} من {1} اتصالات جاهزة |
| `Admin.Overview.Proxies.Some` | {0} of {1} connections ready, the rest are cooling down | {0} من {1} اتصالات جاهزة والبقية في فترة تهدئة |
| `Admin.Overview.Proxies.AllCooling` | Every connection is cooling down | كل الاتصالات في فترة تهدئة |
| `Admin.Overview.Errors.Title` | Recent errors | أخطاء حديثة |
| `Admin.Overview.Errors.None` | None in the last {0} hours | لا أخطاء في آخر {0} ساعة |
| `Admin.Overview.Errors.Some` | {0} in the last {1} hours | {0} في آخر {1} ساعة |
| `Admin.Overview.Crawler.Title` | Crawler | الزاحف |
| `Admin.Overview.Crawler.Off` | The crawler is switched off | الزاحف متوقف |
| `Admin.Overview.Crawler.Waiting` | On, waiting for its first run since the site started | يعمل، بانتظار أول تشغيل منذ بدء الموقع |
| `Admin.Overview.Crawler.Running` | Running | يعمل |
| `Admin.Overview.Crawler.Error` | Its last run reported an error | آخر تشغيل أبلغ عن خطأ |
| `Admin.Overview.Database.Title` | Database | قاعدة البيانات |
| `Admin.Overview.Database.Ok` | Reachable | متاحة |
| `Admin.Overview.Database.Down` | Not reachable | غير متاحة |

- [ ] **Step 1: Failing tests** (`AdminOverviewPageTests`, owner session, `SiteFactory` + `FakeMightPulseClient`):
  - `Overview_lists_nine_tiles`: `GET /admin` → exactly nine `data-overview-item=` attributes (ids as above), both groups combined.
  - `Pending_claim_and_code_show_up_as_attention`: seed one open claim and two pending codes → `data-overview="attention"` contains `data-overview-item="claims"` with `data-level="Warn"` and the count `1`, and `codes` with `2`; the tiles link to `/admin/claims` and `/admin/gift-codes`.
  - `Nothing_waiting_says_so`: fresh DB with one working key in `FakeApiKeyStore` → `data-overview-empty` present (only if all nine are Ok/Off; seed accordingly: crawler off by default, redeem enabled with no state row ok, no keys → `Keys.None` is Warn, so the fresh-DB test seeds one key and asserts `data-overview-empty`).
  - `Error_window_follows_the_setting`: insert one error 30 hours old; with `OverviewWindowHours = 24` the errors tile is in the clear group; after saving `48` it is in the attention group.
  - `Arabic_page_translates_the_tiles`: culture cookie `ar` → page contains `يحتاج انتباهك` or `كل شيء سليم` and the tiles' titles.
  - `Overview_makes_no_api_call`: usage call count 0.
  - `Old_claim_prompt_still_shows`: reuse the `OwnerTests` scenario helper only via the existing tests (they must keep passing); no new test needed.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~AdminOverviewPageTests`; expect FAIL.
- [ ] **Step 3:** Implement the controller, view and resource block. Styling comes in Task 7; for now unstyled markup is fine.
- [ ] **Step 4:** Re-run plus `OwnerTests`; expect PASS.
- [ ] **Step 5:** Commit `Admin: Overview needs-attention board`.

### Task 6: Shell markup (rail, sheet, page header, `_AdminHead`, `_AdminFold`)

> Before this task: rebase onto batch 1b (see Global Constraints).

**Files:**
- Modify: `Kingshot-Utils/Views/Shared/_AdminNav.cshtml` (rewrite), `Kingshot-Utils/Views/Shared/_AdminHead.cshtml`, `Kingshot-Utils/Views/Shared/_AdminFold.cshtml`.
- Create: `Kingshot-Utils/Views/Shared/_AdminMenu.cshtml`.
- Modify (fold markup): `Kingshot-Utils/Views/Admin/Settings.cshtml` (every `<details class="admin-fold" …>` → 1b's `kc-fold`, keeping `open="@…"` logic and `class="… admin-fold"`).
- Modify: both resx (batch 8 block).
- Test: `Kingshot-Utils.Tests/Admin/AdminShellTests.cs` (new), `Kingshot-Utils.Tests/Admin/AdminNavigationTests.cs` (still green).

**Interfaces:**
- `_AdminMenu.cshtml`: model `string` (current section id). Renders exactly:
  `<ul class="admin-menu">` with one `<li>` per `AdminNavigation.Categories`; inside each `<li>`: `<a class="admin-cat@(here ? " active" : "")" href="@c.Sections[0].Href" data-admin-cat="@c.Id" @(here ? "aria-current=true" : "")>@L[c.LabelKey]</a>` (same attribute text `_AdminNav` writes today), and **only for the current category** `<ul class="admin-subnav">` of `<li><a class="admin-sub@(active ? " active" : "")" href="@s.Href" @(active ? "aria-current=page" : "")>@L[s.LabelKey]</a></li>`.
- `_AdminNav.cshtml` (model `string` section id) renders, in this order, two sibling elements:
  1. `<aside class="admin-side">` containing `<details class="admin-sheet"><summary class="admin-sheet-toggle"><span class="admin-sheet-label">@L["Admin.Menu.Open"]</span><span class="admin-sheet-where" dir="auto">@L[current.LabelKey]</span><svg class="summary-chevron" …></svg></summary><nav class="admin-sheet-body" aria-label="@L["Admin.Tabs"]"><partial name="_AdminMenu" model="@Model" /></nav></details>` and `<nav class="admin-rail" aria-label="@L["Admin.Tabs"]"><partial name="_AdminMenu" model="@Model" /></nav>`. (Both exist in the DOM; CSS shows one per breakpoint. Same links twice is deliberate: no JS, no duplicated server logic.)
  2. `<header class="admin-top">` containing `<div class="admin-head"><div class="admin-where"><p class="admin-eyebrow">@L["Admin.Title"] · @L[current.LabelKey]</p><h1 class="page-title" data-admin-title>@pageName</h1></div><div class="admin-head-tools">@status chip<form method="post" action="/admin/logout">@Html.AntiForgeryToken()<button type="submit" class="btn btn-outline-primary">@L["Admin.SignOut"]</button></form></div></div></header>`.
  Status chip: when `ViewData[AdminHeadStatus.ViewDataKey] is AdminHeadStatus s` → `<span class="admin-status-chip admin-status-chip--@s.Tone" data-admin-status="@s.Tone" role="status">@s.Text</span>`; absent → nothing.
  The `AdminNavToggle` branch and the Bootstrap-tab markup are deleted.
  Sheet closing: `<details>` needs no JS; the site's existing "More" sheet script is not reused.
- `_AdminHead.cshtml` unchanged except it still calls `_AdminNav` (verify it passes `view-data` through: `<partial name="_AdminNav" model="@Model.Nav" view-data="ViewData" />` so a page's `AdminHeadStatus` reaches the shell).
- `_AdminFold.cshtml`: renders `<summary class="kc-fold-head">` with the title, the hint as the count/hint chip position 1b's sample uses, and 1b's chevron markup; name and `(string Title, string? Hint)` model stay.
- Resource keys (batch 8 block): `Admin.Menu.Open` = `Owner menu` / `قائمة المالك`.

- [ ] **Step 1: Failing tests** (`AdminShellTests`):
  - `Every_owner_page_sits_in_the_shell` (Theory over `AdminNavigation.Categories.SelectMany(c => c.Sections)` hrefs via `MemberData`): owner `GET href` → 200 and contains `class="admin-side"`, `class="admin-rail"`, `class="admin-sheet"`, `<header class="admin-top">`, `data-admin-title`. (28 GETs against one factory; use `FactoryWith(new FakeMightPulseClient())`.)
  - `Current_category_expands_its_pages`: `/admin/usage` → within `class="admin-rail"` the substring `data-admin-cat="datasources" aria-current=true` and `href="/admin/usage" aria-current=page`; the `members` category's pages (`href="/admin/users"`) do **not** appear inside the rail (only its category link).
  - `Header_shows_the_page_status_when_given`: `GET /admin` contains `data-admin-status=` (Task 5 sets it).
  - `Arabic_shell_mirrors`: culture cookie `ar` → `<html … dir="rtl"` and the six Arabic category names from Task 1 all appear.
  - `Sign_out_form_is_in_the_header`: contains `action="/admin/logout"` once inside `admin-top`.
  - `Settings_folds_use_the_kc_fold_markup`: `/admin/settings` has no `class="admin-fold"` without `kc-fold` (assert `Regex.Matches(html, "<details class=\"[^\"]*kc-fold").Count >= 5`).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~AdminShellTests`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run with `AdminNavigationTests`, `AdminPageTests`; expect PASS.
- [ ] **Step 5:** Commit `Admin: rail, top sheet and page header`.

### Task 7: Shell CSS, dead CSS/JS removed, usage bars off the pale blue

**Files:**
- Modify: `Kingshot-Utils/wwwroot/css/site.css`, `Kingshot-Utils/wwwroot/js/site.js`.
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs`, `Kingshot-Utils.Tests/Js/SiteJsAdminShellTests.cs` (new, reads `site.js` like `SiteJsReloadCapTests`).

**What to build (CSS, inside the batch 8 block at the end of `site.css`; tokens only, no raw colours):**
- `.admin`: below 992px `display: block; max-inline-size: 46rem`; from 992px `display: grid; grid-template-columns: 15rem minmax(0, 1fr); column-gap: 24px; max-inline-size: 78rem`. `.admin > .admin-side { grid-column: 1; grid-row: 1 / span 99; align-self: start; position: sticky; inset-block-start: 16px }` (if `.shell` is sticky, offset by its height; check `.shell` in `site.css`). `.admin > :not(.admin-side) { grid-column: 2; min-inline-size: 0 }`.
- `.admin-rail`: hidden below 992px; from 992px a `kc-panel`-style column (`background: var(--ks-panel)`, `border: 1px solid var(--ks-line)`, `border-radius: var(--ks-radius-lg)`), `.admin-menu` a vertical list, `.admin-cat` / `.admin-sub` rows with `min-block-size: 44px`, active category gold text + inline-start gold bar (`border-inline-start: 3px solid var(--ks-gold)`), active page `background: color-mix(in srgb, var(--ks-gold) 14%, var(--ks-panel))` and `font-weight: 600`, `:focus-visible` outline `var(--ks-focus)`. Sub-pages indented with `padding-inline-start`.
- `.admin-sheet`: shown below 992px, hidden from 992px. `summary.admin-sheet-toggle` a full-width 48px bar (panel look, label left, current category and chevron right, chevron turns when `[open]`), `.admin-sheet-body` a panel under it, `max-block-size: 70vh; overflow-y: auto` so a long category list scrolls. Menu rows 44px.
- `.admin-top` / `.admin-head`: panel-looking header (`background: var(--ks-panel)`, border, radius), title in `--ks-font-display`, eyebrow muted small caps; `.admin-head-tools` flex with the chip and the sign-out button, wrapping on phones.
- `.admin-status-chip` + `--ok` (win), `--warn` (ember), `--bad` (`--ks-enemy-text`), `--info` (info): a 14%-tint background via `color-mix(in srgb, <tone> 14%, var(--ks-panel))`, text in the tone, 1px border at 45% of the tone, `min-block-size: 32px`, pill radius.
- Overview board: `.admin-board` grid `repeat(auto-fill, minmax(16rem, 1fr))`, `gap: 12px`, list reset. `.admin-item` a panel-looking link (`display: grid`, `grid-template-areas: "title count" "summary summary" "chip go"`, `min-block-size: 44px`, `border-inline-start: 4px solid var(--item-tone)`), `--item-tone` per level: `--bad` enemy, `--warn` ember, `--ok` win, `--off` `var(--ks-text-faint)`, `--unknown` info. `.admin-item-count` mono (`var(--ks-font-mono)`, `font-variant-numeric: tabular-nums`, 1.5rem), `.admin-item-chip` uses `.chip`'s look with the tone, `.admin-item-go` muted with a `::after` arrow that mirrors under `[dir=rtl]`. Hover: `border-color` gold; press: `transform: translateY(1px)` (off under reduced motion). `.admin-board-empty` a gold-hairline panel.
- `.admin-actionbar`: `position: sticky; inset-block-end: calc(var(--ks-tabbar-h) + env(safe-area-inset-bottom, 0px) + 8px)` below the breakpoint where `.tabbar { display: none }` begins (see the `@media` near line 1059 of `site.css`; mirror its breakpoint), `inset-block-end: 12px` above it; `z-index: 5`; panel-raised background, gold hairline, radius, `padding: 10px 12px`, `display: flex; gap: 12px; justify-content: flex-end; flex-wrap: wrap`; buttons 44px tall; `box-shadow` using a token-derived `color-mix`.
- Usage bars (spec: "Known on live: Status/API-keys usage bars still use the old pale blue"): `.fill-bar { background: var(--ks-gold) }`, `.fill--high .fill-bar { background: var(--ks-ember) }`, `.fill--full .fill-bar { background: var(--ks-enemy) }` (default gold so "high" must move to ember to stay distinguishable); `.col-chart-bar` and `.rank-bar` (the API-usage page's charts, also used by Traffic) → `background: var(--ks-gold)`. Edit those rules **in place** (lines ~1791, 1799–1800, 3801, 3892) rather than overriding them in the batch block.
- Delete (in place): the old two-row nav rules `.admin-cats`, `.admin-cats::-webkit-scrollbar`, `.admin-cats li`, `.admin-cat` (and `:hover`, `.active`), `.admin-subnav`, `.admin-sub` (and `:hover`, `.active`), `.admin-cats.is-cut`/`.admin-subnav.is-cut` (and their `:dir(rtl)`), and `.admin-panes > .tab-pane.active`, `.admin-panes > .tab-pane:not(.active)`, `.admin-pane-stack` (the `.admin-panes` grid rule stays: inner pages use it). The new rules in the batch block re-use the class names `.admin-cat`, `.admin-sub`, `.admin-subnav`.
- **JS (`site.js`)**: delete the nav-row edge-fade loop over `.admin-cats, .admin-subnav` and the `shown.bs.tab` handler in the "Owner pages" block (lines ~507–528). Keep the `invalid` listener, but widen its selector to `details.admin-fold, details.kc-fold`. Leave the search-index rebuild poller untouched. No new JS is needed (the sheet is a `<details>`). If nothing is left that needs a delimited block, add none.

- [ ] **Step 1: Failing tests**
  - `SiteCssTests`: `Fill_bars_are_not_pale_blue`: the `.fill-bar`, `.col-chart-bar` and `.rank-bar` rule bodies contain no `--ks-wool-woad`, `--ks-info` or `--ks-series-1`, and contain `--ks-gold` (for `.fill--high .fill-bar` expect `--ks-ember`, for `.fill--full .fill-bar` `--ks-enemy`); `Admin_batch_block_is_delimited` (both marker comments present, the end marker is the last non-blank content of the file); `Old_admin_tab_rules_are_gone` (no `.admin-cats`, `.admin-pane-stack`, `.tab-pane` substrings); `No_raw_colours_in_the_admin_block` (the existing raw-colour test already covers the file, so just run it); `Admin_shell_is_hidden_and_shown_by_breakpoint` (the block contains `.admin-rail` with `display: none` and a `min-width: 992px` media query that shows it, and `.admin-sheet` hidden inside that query).
  - `SiteJsAdminShellTests`: `site.js` no longer contains `admin-cats` or `shown.bs.tab` or `data-admin-label`, and still contains `data-rebuild-url`.
  - Existing `Every_custom_property_used_is_defined` and reduced-motion tests must pass (the press `transform` on `.admin-item` sits inside the `prefers-reduced-motion: reduce` blanket rule already).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~SiteJsAdminShellTests"`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run; expect PASS. Also `--filter FullyQualifiedName~AdminShellTests`.
- [ ] **Step 5:** Commit `Admin: shell styles; usage bars use gold, not pale blue`.

### Task 8: Pages adopt the shell (status chips, sticky bars, Status key paging, Login and Claim)

**Files:**
- Modify: `Kingshot-Utils/Views/Admin/Settings.cshtml`, `Controls.cshtml`, `Status.cshtml`, `Password.cshtml`, `Kingshot-Utils/Views/Admin/Login.cshtml`, `Kingshot-Utils/Views/Admin/Claim.cshtml`, `Kingshot-Utils/Controllers/AdminController.cs` (Status action, status chips), both resx (batch 8 block), `Kingshot-Utils/wwwroot/css/site.css` (batch 8 block: `.admin-login` rules if needed).
- Test: `Kingshot-Utils.Tests/Admin/AdminShellTests.cs`, `Kingshot-Utils.Tests/Admin/AdminPageTests.cs`

**Interfaces:**
- Header status per page (set as `ViewData[AdminHeadStatus.ViewDataKey]` in each view's top `@{ }` block from the model; `Tone` in parentheses):
  - Settings: `form.HomeKingdomId is { } k` → `L["Admin.Header.HomeSet", "#" + k + (tag is null ? "" : " · " + tag)]` (`ok`); else `L["Admin.Header.HomeUnset"]` (`warn`).
  - Controls: `L["Admin.Header.CachedOnly", L[settings.CachedOnlyMode ? "Admin.Controls.On" : "Admin.Controls.Off"]]` (`warn` when on, else `info`).
  - Status: DB reachable → `L["Admin.Status.DbReachable"]` (`ok`) else `L["Admin.Status.DbUnreachable"]` (`bad`).
  - Password: none.
- Sticky bars: wrap the Settings form's `<button type="submit" class="btn btn-primary admin-submit">` in `<div class="admin-actionbar">` inside the form (after the folds); same for the Password form. The submit button text and `class` stay (`btn btn-primary`) so existing selectors keep working.
- Status page key list: controller `Status` action reads `keysPage` (`int?`), builds `var req = PageRequest.From(keysPage, settings.AdminListPageSize); var all = status.Keys; var paged = new Paged<ApiKeyHealth>(all.Skip(req.Offset).Take(req.Size).ToList(), req.Page, req.Size, all.Count);` and passes it on the model (add `Paged<ApiKeyHealth>? KeyPage` to `AdminPageModel`, null except on Status). The view loops `Model.KeyPage.Items` (instead of `status.Keys`) and renders `<partial name="_Pager" model='PagerVm.For(Model.KeyPage, "keys")' />` under the list. Each key row's detail (`_KeyHealth` partial) sits in a closed `kc-fold` (title: label + `kss_••••last4`, hint: breaker state word) so a long list stays one line per key; the per-key quota numbers stay inside the fold. `data-key-id`, `data-keys-empty`, `data-breaker`, `data-remaining-day`, `data-remaining-minute` attributes stay.
- Login and Claim: wrap the existing `<section class="signin">` body in a `kc-panel kc-panel--gold` container; heading uses `kc-section-title` plus the existing `page-title` class; the submit becomes `class="kc-btn"`; all `data-login-*`, `data-claim-*`, `name`, `id` hooks, the `autofocus`, and the sign-in link stay. Check at 390px that the panel has side gutters.
- Resource keys (batch 8 block):

| Key | English | Arabic |
|---|---|---|
| `Admin.Header.HomeSet` | Home: {0} | الرئيسية: {0} |
| `Admin.Header.HomeUnset` | No home kingdom set | لم تُحدَّد مملكة رئيسية |
| `Admin.Header.CachedOnly` | Cached-only: {0} | وضع المخزّن فقط: {0} |

- [ ] **Step 1: Failing tests**
  - `Settings_header_says_when_no_home_is_set`: fresh site → `/admin/settings` contains `data-admin-status="warn"` and "No home kingdom set"; after saving home `42` / `ABC` it contains `data-admin-status="ok"` and `#42 · ABC`.
  - `Controls_header_follows_cached_only`: after `POST /admin/cached-only enabled=true`, `/admin/controls` contains `data-admin-status="warn"` and `Cached-only: On`; off → `info`.
  - `Settings_and_password_have_a_sticky_action_bar`: both pages contain `class="admin-actionbar"` wrapping a `type="submit"`.
  - `Status_key_list_is_paged_by_the_admin_page_size`: save `AdminListPageSize = 5` (setting exists after rebase onto 1b), add 7 keys to `FakeApiKeyStore`, `/admin/status` has 5 `data-key-id=` and a pager link `?keys=2`; `/admin/status?keys=2` has the other 2; `/admin/status?keys=99` clamps to the last page (no exception).
  - `Status_key_rows_start_closed`: each key row's `<details` has no `open` attribute.
  - `Login_and_claim_keep_their_hooks`: existing `OwnerTests`/`AdminAuthTests` pass; `/admin/login` contains `kc-panel`, `data-login-unconfigured` or `name="password"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~AdminShellTests|FullyQualifiedName~AdminPageTests|FullyQualifiedName~OwnerTests|FullyQualifiedName~AdminAuthTests"`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Admin: pages adopt the shell`.

### Task 9: Verify, screenshots, PR

**Files:** none new (screenshots go to `.superpowers/shots/batch-8/`, git-ignored). Edit only to fix what the checks find.

- [ ] **Step 1: Full suite** in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS. Fix regressions (likely only the mechanical test edits listed in Task 2).
- [ ] **Step 2: Run the site** from this worktree: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`. Sign in as owner needs the owner password and a DB; if it cannot be created in the dev environment, list these pages for the owner to check instead: everything under `/admin`. Where sign-in works, capture with Playwright at 390×844 and 1280×800, English and Arabic (`.AspNetCore.Culture` cookie `c=ar|uic=ar`): `/admin`, `/admin/settings`, `/admin/controls`, `/admin/status`, `/admin/password`, `/admin/login`, and three inner pages in the shell (`/admin/users`, `/admin/crawler`, `/admin/gift-redeem`). Check for each: the rail (desktop) or sheet (phone, open it once), page header chip, sticky save bar not covered by the bottom tab bar, no horizontal scroll, Arabic mirrored, focus ring visible, 44px targets, reduced motion (set `prefers-reduced-motion` and confirm tile press and sheet do not animate).
- [ ] **Step 3: Contrast** of the new chips and tile tones: assert in `SiteCssTests.Text_pairs_meet_AA` (extend its list) that `--ks-win`, `--ks-ember`, `--ks-enemy-text`, `--ks-info` on `--ks-panel` and on the 14% tint reach 4.5:1; fix any tone that fails by using its `-text` variant in the chip, never by changing a token.
- [ ] **Step 4: Old URLs by hand**: `/admin?tab=settings`, `/admin?tab=controls&conn=Ok`, `/admin?tab=status`, `/admin?tab=password&done=password` each land on the right page with its flash.
- [ ] **Step 5: Push and open the PR** against batch 1b's branch (stacked; do not merge). Body: what changed; the "where every function lives" table and category map from this plan; the lists table (spec 6.7); "Overview runs at most 5 statements: 3 indexed counts or max, one `SELECT 1`, one primary-key read of `gift_redeem_state`, no API call"; "the old page ran the live usage call and a database-size scan on every tab, now only Status does"; screenshots; "Batches 9–12 plug their pages into this shell: they only set `ViewData[AdminHeadStatus.ViewDataKey]` and replace `details.admin-fold` with `kc-fold`"; and the merge-conflict note: the Settings form/`Form()` test helper also change in batch 1b (page-size settings), so expect a trivial rebase.

---

Batches 9–12 redesign the inner admin pages inside this shell; this batch touches them only through `_AdminNav`, the two event-type nav ids (Task 1) and the CSS that makes them sit in the rail layout.
