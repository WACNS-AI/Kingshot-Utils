# UI Fixes and Player Removal Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the six public-UI problems still open from the UI inventory, the last being a way for a tracked player to ask to be removed, which the owner accepts in admin, after which the site deletes and stops saving that player.

**Architecture:** Five small view/script fixes, then a `PlayerRemovals` service over two new tables (`player_removal_requests`, `player_removals`). A public form files requests; `/admin/removals` accepts, rejects and undoes them. Every writer of player data (`StoredResourceStore.SaveAsync`, `SearchIndex.IndexAsync`) asks `PlayerRemovals` before saving, and the profile page shows a "removed" notice instead of data.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, MySQL 8 via `IMySqlDb` (Dapper), xUnit with `SiteFactory` (real MySQL), Node harnesses for `site.js`.

**Spec:** `docs/superpowers/specs/2026-11-15-pipeline-design.md` §3 Step 1 and §3A ("Accepting a removal request"); problems and fixes as described in `inventory-kingshot-utils.md`.

## Global Constraints

- Every new string exists in both `Kingshot-Utils/Resources/SharedResource.resx` and `SharedResource.ar.resx`; layouts use logical properties and work right-to-left.
- No inline `<script>`, `on*=` handlers or `javascript:` URLs (CSP `script-src 'self'`; `HeadersAndPreviewsTests` enforces it).
- Numbers use `Html.CompactNumber(value, nullMark: true)`; missing values render "—", never 0.
- Owner checks use `CurrentVisitor.IsOwner`; admin controllers use `[Authorize(Policy = AdminAuth.OwnerPolicy)]` and appear in `Views/Shared/_AdminNav.cshtml`.
- Removal is keyed by governor ID (the string form `IdParsing.TryParseGovernorId` returns); the uid known at accept time is stored too, so `player:uid:{uid}` copies are covered.
- New migration file: `Kingshot-Utils/Data/Migrations/0021_player_removals.sql`. The History plan then takes `0022` (Task 7 updates that plan).
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<filter>" -- xUnit.MaxParallelThreads=2`.
- Commits end with the session's attribution lines.

## Decisions made here (log each in `decisions.md`)

- The removal request form is always on and not behind Feature access: it is a privacy route, and switching it off would leave tracked players with no way to ask. Limits are fixed: reason ≤ 500 chars, contact ≤ 200 chars, the existing `LiveApiRateLimiting.PolicyName` per-IP limit applies to the POST.
- Alliance rosters keep a removed player's row (the roster is the alliance's data, and totals would otherwise be wrong) but render the name as "Removed player" with no link.
- The sign-in page drops the owner-password link; `/admin/login` stays reachable directly and is in the README.
- Accepting a request is final for stored data (copies are deleted); "Undo" only lets the site save the player again.

## Review Focus

1. A removed player arriving inside a players batch, a leaderboard or an alliance roster copy → the search index gets no row for them (Task 6 test `Indexing_skips_removed_player_inside_roster`).
2. A lookup by uid instead of governor ID for a removed player → still shows the removed notice (Task 6 test `Profile_by_uid_of_removed_player_shows_notice`).
3. Two requests for the same governor ID → both listed; accepting one closes the others (Task 5 test `Accepting_closes_other_pending_requests_for_same_id`).
4. An error page reached by a POST, or with an off-site original path → no "try again" link, Home link only (Task 1 test `Error_page_omits_retry_for_post_and_offsite_paths`).
5. Removal list changes on one node while another node caches it → the cache lives at most 60 seconds (Task 4 test `Removed_set_cache_expires_after_60_seconds` using `FakeTimeProvider`).

---

### Task 1: Error page has a way forward

**Files:**
- Modify: `Kingshot-Utils/Models/ErrorViewModel.cs`, `Kingshot-Utils/Controllers/HomeController.cs:28`, `Kingshot-Utils/Views/Shared/Error.cshtml`, both `.resx`
- Test: `Kingshot-Utils.Tests/Diagnostics/DiagnosticsPagesTests.cs` (error-page tests live there)

**Interfaces:**
- Produces: `ErrorViewModel.RetryPath : string?` — the original local path and query, or null.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] // an exception on GET /players/123 re-executes to /error
public async Task Error_page_links_home_and_back_to_the_failed_page()
{
    // arrange a GET that throws (use the existing throwing-endpoint fixture in DiagnosticsPagesTests)
    Assert.Contains("href=\"/\"", html);
    Assert.Contains("data-error-retry href=\"/players/123\"", html);
}

[Fact]
public async Task Error_page_omits_retry_for_post_and_offsite_paths()
{
    Assert.Contains("href=\"/\"", html);
    Assert.DoesNotContain("data-error-retry", html);
}
```

- [ ] **Step 2: Run them, expect FAIL** (no links rendered).
- [ ] **Step 3: Implement.** In `HomeController.Error`, read `IExceptionHandlerPathFeature.Path` or `IStatusCodeReExecuteFeature.OriginalPath + OriginalQueryString`; set `RetryPath` only when the original method was GET and the path starts with `/` and not `//` or `/\`. `Error.cshtml` adds `<p class="error-actions"><a class="btn btn-primary" href="/">@L["Error.Home"]</a> <a class="btn btn-outline-primary" data-error-retry href="@Model.RetryPath">@L["Error.Retry"]</a></p>` (retry only when set). Change `Error.Body` to "The page couldn't be shown. Try again in a moment." (Arabic to match). New keys: `Error.Home` "Go to the home page", `Error.Retry` "Try again".
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `fix(ui): the error page links home and back to the page that failed`.

### Task 2: Compact power in name-search results

**Files:**
- Modify: `Kingshot-Utils/Views/Players/Search.cshtml:68`
- Test: `Kingshot-Utils.Tests/Features/SearchTests.cs`

- [ ] **Step 1: Failing test** `Search_results_show_compact_power_with_exact_title`: seed a hit with power `1234567890`; assert the cell contains `1.23B` and `title="1,234,567,890"`.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3:** Replace the `ToString("N0")` cell with `@Html.CompactNumber(h.Power, nullMark: true)` (it already renders the exact value in `title`; if it does not, match how the profile page renders power).
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `fix(ui): name search shows power like every other table`.

### Task 3: Owner-only setup text, no owner link on sign-in, refresh limits as text

**Files:**
- Modify: `Kingshot-Utils/Views/Home/Index.cshtml:28`, `Kingshot-Utils/Views/Account/SignIn.cshtml:36`, `Kingshot-Utils/Views/Shared/_DataStatus.cshtml:98`, `Kingshot-Utils/wwwroot/css/site.css`, both `.resx`
- Test: `Kingshot-Utils.Tests/Features/HomePageTests.cs`, `Kingshot-Utils.Tests/Accounts/OwnerTests.cs:186`, the existing data-status test file (find `data-refresh` assertions with Grep)

**Interfaces:**
- Consumes: `CurrentVisitor` injected into the views (`@inject Kingshot_Utils.Accounts.CurrentVisitor Visitor`).

- [ ] **Step 1: Failing tests**
  - `Unconfigured_home_shows_setup_link_only_to_owner`: anonymous → contains `Home.NotConfiguredVisitor` text "This site isn't set up yet. Check back soon." and no `href="/admin"`; owner session → contains `href="/admin"`.
  - Change `OwnerTests` line 186 to `Assert.DoesNotContain("data-break-glass", html);` and rename the test to say the sign-in page has no owner link.
  - `Blocked_refresh_reason_is_text_not_a_disabled_button`: with the refresh blocked as `TooSoon`, assert `<span class="data-status-limit"` contains "Next refresh in" and no `data-refresh disabled`.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** Home: `@if (Visitor.IsOwner)` keeps the current sentence and link, else `Home.NotConfiguredVisitor`. SignIn: delete the `signin-alt` paragraph. `_DataStatus`: replace the disabled button with `<span class="data-status-limit">@reason</span>`; style it at body text colour and size (`color: var(--text)` or the token the status line uses for normal text; no reduced opacity).
- [ ] **Step 4: Run, expect PASS**, then run the whole `Features` and `Accounts` folders to catch other assertions on the removed markup.
- [ ] **Step 5: Commit** `fix(ui): owner-only setup text and limits shown as readable text`.

### Task 4: The pending notice stops promising a refresh after the cap

**Files:**
- Modify: `Kingshot-Utils/Views/Shared/_ApiProblem.cshtml`, `Kingshot-Utils/wwwroot/js/site.js:68-95`, `Kingshot-Utils.Tests/Js/reload-cap-harness.js`, both `.resx`
- Test: `Kingshot-Utils.Tests/Js/SiteJsReloadCapTests.cs`

**Interfaces:**
- Produces: markup contract on the Pending notice — `data-stalled-text="<localized>"` on `[data-problem="Pending"]`, and a `<button type="button" class="btn btn-outline-primary btn-sm" data-reload hidden>` inside it.

- [ ] **Step 1: Failing tests.** Extend the harness so its stub DOM contains the Pending notice markup above; after the 12th reload it reports `stalledTextShown` and `reloadButtonVisible`. Test `Site_js_shows_stalled_message_after_cap`: asserts `"stalledTextShown":true` and `"reloadButtonVisible":true`. Add a second check: clicking the button clears the count (`"countAfterClick":null`) and reloads.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** In the `retry` branch, when `reloads >= MAX_AUTO_RELOADS`: set the notice's `.notice-text` text to `data-stalled-text`, unhide `[data-reload]`, and on click remove `reloadKey` (in try/catch) and reload. Keep the existing storage-access count assertion true (update the expected count in `Site_js_caps_automatic_reloads_with_guarded_session_storage` if the click adds one access, still inside `try`). New key `Problem.PendingStalled`: "This is taking longer than usual. Reload the page to check again."; `Problem.Reload`: "Reload".
- [ ] **Step 4: Run, expect PASS.**
- [ ] **Step 5: Commit** `fix(ui): a stalled pending page says so and offers a reload`.

### Task 5: Removal list storage and service

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0021_player_removals.sql`, `Kingshot-Utils/Privacy/PlayerRemovals.cs`
- Modify: `Kingshot-Utils/Program.cs` (register singleton), `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs:76` (add `"0021_player_removals"`)
- Test: `Kingshot-Utils.Tests/Privacy/PlayerRemovalsTests.cs`

**Interfaces:**
- Consumes: `IMySqlDb`, `StoredResourceStore.DeleteAsync(string key)`, `TimeProvider`, `IMemoryCache`.
- Produces (in `PlayerRemovals`):
  - `Task<long> RequestAsync(string governorId, string? contact, string reason, string? ip, CancellationToken ct)`
  - `Task<IReadOnlyList<RemovalRequest>> PendingAsync(CancellationToken ct)`; `record RemovalRequest(long Id, string GovernorId, string? Contact, string Reason, DateTime CreatedUtc)`
  - `Task AcceptAsync(long requestId, long? decidedBy, CancellationToken ct)`, `Task RejectAsync(long requestId, long? decidedBy, CancellationToken ct)`
  - `Task<IReadOnlyList<PlayerRemoval>> RemovedAsync(CancellationToken ct)`; `record PlayerRemoval(string GovernorId, string? Uid, DateTime RemovedUtc)`
  - `Task UndoAsync(string governorId, CancellationToken ct)`
  - `Task<bool> IsRemovedAsync(string? governorId, string? uid, CancellationToken ct)` — served from a cached set (60 s TTL, cleared on accept/undo on this node).

Tables:

```sql
CREATE TABLE player_removal_requests (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    governor_id VARCHAR(20) NOT NULL,
    contact VARCHAR(200) NULL,
    reason VARCHAR(500) NOT NULL,
    ip VARCHAR(45) NULL,
    status ENUM('pending','accepted','rejected') NOT NULL DEFAULT 'pending',
    created_utc DATETIME(6) NOT NULL,
    decided_utc DATETIME(6) NULL,
    decided_by BIGINT NULL,
    KEY ix_removal_requests_status (status, created_utc),
    KEY ix_removal_requests_gid (governor_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE player_removals (
    governor_id VARCHAR(20) NOT NULL PRIMARY KEY,
    uid VARCHAR(20) NULL,
    removed_utc DATETIME(6) NOT NULL,
    request_id BIGINT NULL,
    KEY ix_player_removals_uid (uid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

- [ ] **Step 1: Failing tests** (real MySQL via `SiteFactory`):
  - `Accept_adds_to_list_and_deletes_stored_copies_and_search_rows`: seed `player:governor:111` and `player:uid:999` copies and a search row for governor 111 / uid 999; request + accept; assert both copies gone, search row gone, `IsRemovedAsync("111", null)` and `IsRemovedAsync(null, "999")` true.
  - `Accepting_closes_other_pending_requests_for_same_id`: two requests for 111; accept the first; `PendingAsync` is empty and the second is `accepted`.
  - `Reject_leaves_data_and_list_untouched`.
  - `Undo_lets_the_player_be_saved_again`: after undo, `IsRemovedAsync("111", null)` is false.
  - `Removed_set_cache_expires_after_60_seconds`: insert a row directly in SQL; still false; advance `FakeTimeProvider` 61 s; true.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.** Accept runs in one transaction: look up the uid from the search index row for the governor ID, insert into `player_removals` (upsert), mark every pending request for that ID accepted, delete `search_*` player rows for the governor ID and uid; then, outside the transaction, `StoredResourceStore.DeleteAsync` both keys. Record an audit row through the existing `AuditLog` as other admin actions do.
- [ ] **Step 4: Run, expect PASS**, plus `MigrationRunnerTests`.
- [ ] **Step 5: Commit** `feat(privacy): removal list for tracked players`.

### Task 6: Request form, admin page, and writers that respect the list

**Files:**
- Create: `Kingshot-Utils/Controllers/AdminRemovalsController.cs`, `Kingshot-Utils/Views/AdminRemovals/Index.cshtml`, `Kingshot-Utils/Views/Privacy/RemovePlayer.cshtml`, `Kingshot-Utils/Views/Players/Removed.cshtml`
- Modify: `Kingshot-Utils/Controllers/PrivacyController.cs`, `Kingshot-Utils/Views/Privacy/DeleteData.cshtml` (link to the new form), `Kingshot-Utils/Views/Shared/_AdminNav.cshtml`, `Kingshot-Utils/Controllers/PlayersController.cs:59`, `Kingshot-Utils/MightPulse/Storage/StoredResourceStore.cs:74`, `Kingshot-Utils/Search/SearchIndex.cs:38`, the alliance roster view (`Views/Alliances/Details.cshtml`), both `.resx`
- Test: `Kingshot-Utils.Tests/Privacy/RemovalPagesTests.cs`

**Interfaces:**
- Consumes: everything `PlayerRemovals` produces (Task 5).
- Routes: `GET/POST /privacy/remove-player` (anonymous, antiforgery, `[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]` on POST); `GET /admin/removals`, `POST /admin/removals/{id}/accept`, `POST /admin/removals/{id}/reject`, `POST /admin/removals/undo` (form field `governorId`).

- [ ] **Step 1: Failing tests**
  - `Request_form_files_a_pending_request`: POST valid ID + reason → redirect to `/privacy/remove-player?sent=1`, which shows "Your request was sent. The site owner will review it."; `PendingAsync` has one row.
  - `Request_form_rejects_invalid_id_and_long_reason`: invalid ID → field error "Enter a governor ID (digits only)."; 501-char reason → 400 or field error, no row.
  - `Admin_removals_requires_owner`: anonymous GET `/admin/removals` → redirect to sign-in.
  - `Owner_accepts_and_profile_shows_notice`: owner accepts; `GET /players/111` → status 410, contains "Removed at the player's request".
  - `Profile_by_uid_of_removed_player_shows_notice`.
  - `Saving_a_removed_players_copy_is_skipped`: `StoredResourceStore.SaveAsync` of `player:governor:111` after accept → `GetAsync` returns null.
  - `Indexing_skips_removed_player_inside_roster`: index an alliance roster copy containing governor 111 → `SearchPlayersAsync` for its name finds nothing.
  - `Roster_shows_removed_player_without_name_or_link`.
- [ ] **Step 2: Run, expect FAIL.**
- [ ] **Step 3: Implement.**
  - `PlayersController.Profile`: before calling `players.GetProfileAsync`, if `IsRemovedAsync(governorId, null)` (or the resolved uid) → status 410 and `View("Removed")`. The view says "Removed at the player's request" with a link to Home.
  - `StoredResourceStore.SaveAsync`: for keys parsed as `PlayerResource`, skip when removed. `SearchIndex.IndexAsync`: drop removed players from the rows it writes. Both take `PlayerRemovals?` as an optional constructor dependency, like `SearchIndex?` today, so existing tests still construct them.
  - Roster view: a member whose governor ID is removed renders `L["Players.RemovedName"]` ("Removed player") with no link; the controller passes the removed set.
  - Admin page: pending requests (ID, contact, reason, date, Accept / Reject buttons), then the removed list with Undo. Accept and Undo show a one-line explanation of what happens; no browser confirm dialogs.
  - `DeleteData.cshtml` gets a short section "Are you a player tracked on this site?" linking to `/privacy/remove-player`.
- [ ] **Step 4: Run the new tests, then the full suite**, expect PASS.
- [ ] **Step 5: Commit** `feat(privacy): players can ask to be removed, and the owner decides in admin`.

### Task 7: Keep later plans honest

**Files:**
- Modify: `docs/superpowers/plans/2026-11-14-history.md` (Global Constraints), `docs/superpowers/plans/2026-11-14-foundation-roadmap.md` (point to the 2026-11-15 pipeline), `inventory-kingshot-utils.md` (mark the six items fixed), `decisions.md` (the four decisions above)

- [ ] **Step 1:** Add to the History plan's Global Constraints: "The snapshot recorder and any watchlist skip governor IDs and uids on the removal list (`PlayerRemovals.IsRemovedAsync`); accepting a removal also deletes that player's snapshots (extend `PlayerRemovals.AcceptAsync`). Migration number is `0022`."
- [ ] **Step 2:** Add a line at the top of the foundation roadmap: "Superseded for order by `docs/superpowers/specs/2026-11-15-pipeline-design.md`; items 2–5 are now built just before the feature that needs them."
- [ ] **Step 3:** Update the inventory and `decisions.md`.
- [ ] **Step 4: Commit** `docs: later plans respect the removal list; pipeline order`.
