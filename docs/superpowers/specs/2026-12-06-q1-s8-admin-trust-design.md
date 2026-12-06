# Q1 S8: admin "Needs you", admin restructure, redeem split, faster verification, privacy page, Arabic polish (2026-12-06)

**Status:** Draft for review
**Roadmap IDs:** K1, K2, K3, M1, M2, I1
**Overhaul plan sections:** §5 (admin restructure), §4.18 (Account: verification entry), §4.22 (privacy and site pages), §4.12 (the redeem admin split), §6 (settings), §9 decision 3 (screenshot reading)
**Depends on:**
- `2026-12-06-q1-s1-me-and-access-design.md`: `IGovernorVerification`, `IOptOutService`, `IPlayerPrivacy`, `IMeAccessor`, `RateKeys.For`, the verification ladder partial, the Eligibility admin page.
- `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: the settings catalog (`SettingDef`, `ISettings`), `IQuotaConsumer`, the quota verdict, `IScheduleMappingQueue`, the four new admin pages.
- `2026-12-06-q1-s3-navigation-search-changelog-design.md`: the Changelog admin page, stores `user_recent_search`, `user_nav_seen`, cookie `kc_seen`, local key `kc.recents.v1`.
- Siblings that add admin pages or stores and register with this spec: S4 (My targets store), S5 (`2026-12-06-q1-s5-kvk-design.md`), S6 (notifications), S7 (sign-ups, redeem registrations). S4, S6 and S7 are referenced by spec name only.

---

## 1. Goal and success checks

When this ships:

1. **K1.** The owner opens `/admin` and sees one ranked list of things that need a person: claims, privacy requests, screenshots to review, failing sources, failed redeems, unmapped game events, missing translations and quota warnings. Each row has a count, an age and one button. An item can be snoozed. A small badge with the total shows on every admin page.
2. **K2.** The admin menu has one final shape (section 4.1). Every page that siblings add has a place. The alliance colours page and the style guide are in the menu. The owner can type in a "Find a page" box to jump to any page.
3. **K3.** The 761-line gift-redeem page becomes four pages (Queue, Proxies, Exits, Limits). Behaviour does not change.
4. **M1.** A linked player can become Verified in about two minutes: get a short code, add it to the in-game name, press Check. The site reads the name from game data and verifies. If renaming is not possible, the player uploads one or two screenshots; the server reads them, then deletes them. Retention is set in admin.
5. **M2.** The privacy page lists every place we store anything (tables, cookies, browser keys, logs), generated from one catalog and guarded by a test, so it cannot go stale. A signed-in user sees what is held about them and can clear what is clearable. A removal request gets a private status link and a receipt that says what was deleted.
6. **I1.** Numbers look the same in Arabic on every page, bidirectional text no longer breaks signs and tags, and an admin page shows what is missing in each enabled language, for any number of languages.

Out of scope: the full Account split into sub-pages (Profile, Notifications, Connected logins), which S6 and a later account PR own; this spec adds only `/account/verify` and `/account/privacy` and places the S1 ladder on top of the Account page. The "Help localize" page and the translation dashboard (I2, I3, Q3) are not built; I1 leaves the seams they need.

---

## 2. Current state (what is wrong)

| Area | Where | Problem |
|---|---|---|
| Admin menu | `Admin/AdminNavigation.cs` | Six categories, 29 sections, a hard-coded list. No place for Eligibility, Quota, Game data, Notifications, Changelog, Schedule mapping, All settings. `AdminAllianceAccentController` (`admin/alliances/{kid}/{tag}/accent`) and `AdminStyleGuideController` (`admin/style`) have no entry. `AdminNavigationTests` asserts exactly 29. |
| Overview | `Features/AdminSite/AdminOverviewService.cs`, `AttentionRules.cs`, `Views/AdminOverview/*` | Nine health tiles plus failed or stalled job tiles. Claims and pending codes appear as tiles, but there is no age, no snooze, and nothing for removals, failed redeems, translations or quota. |
| Redeem admin | `Features/GiftCodes/Views/AdminGiftRedeem/Index.cshtml` (761 lines), `AdminGiftRedeemController.cs` (550 lines) | Status, proxies, exits, players, rosters, registered list, limits, reCAPTCHA, proxy settings and endpoint on one page. The Overview tiles link to `#redeem-exits`. |
| Verification | `Features/Accounts/GovernorClaims.cs`, `AccountController.FileClaim`, `Views/Account/Claim.cshtml` | "Verified" exists only after an owner approves a claim on an ID someone else holds. Slow and manual: screenshot, then an in-game mail with a code, then the owner. A free ID can never be verified. Claim screenshots are pruned (`PruneScreenshotsAsync`) only when the owner opens Admin Claims, so retention is not enforced if nobody looks. There is no OCR in the repo. |
| Privacy page | `Features/SitePages/Views/Privacy/Index.cshtml`, `PrivacyController` | Static text listing six sign-in items. It does not mention governor links, claims, registrations, sign-ups, refresh history, watch lists, logs, cookies other than three, browser keys, or any S1/S3 store. |
| Removals | `Features/SitePages/PlayerRemovals.cs`, `RemovePlayer.cshtml`, migration `0021_player_removals.sql` | The requester gets "sent" and nothing else: no status, no receipt. `contact` and `ip` are kept forever. Accepting deletes data but the counts are thrown away. |
| Languages | `Resources/SharedResource.resx` and `.ar.resx` (3,420 keys each), `LocalizationTests.Every_english_resource_key_exists_in_arabic` | The test checks key names only. A key can hold English text or an empty value in Arabic. Stored texts (event type names, `LocalizedSiteNames`, S3 changelog) have no completeness check. |
| Numbers | `Localization/NumberHtmlExtensions.cs` (`DisplayFormat`), `wwwroot/js/k/core.js` | Arabic is forced to Latin digits with "." and "," only where the helper is used. About 72 other places call `ToString("N0"/"P0"/...)` with `CurrentCulture`; in Arabic that uses the host's ICU separators, which can differ between a Windows dev machine and the Linux server. `Rank` prints "#4" with no bidi isolation, so signs can flip in RTL. |

---

## 3. Design overview and decisions

| # | Decision |
|---|---|
| D1 | The queue is a list of **sources** (`INeedsYouSource`), one per feature. Features register their own; the overview does not know about them. |
| D2 | The queue replaces the Claims and Codes tiles. Health tiles (keys, accounts, redeem, proxies, errors, crawler, database, jobs) stay as they are. |
| D3 | The menu stays a static list in `AdminNavigation.cs`. K2 sets the final structure and categories; each sibling PR adds its own one line. A category with no sections is not drawn. Tests check uniqueness, labels in every enabled language, and that each href has a route. |
| D4 | The redeem page is split into four controllers and views under the same route prefix, with an in-page tab strip. The menu keeps **one** "Redeem" entry. |
| D5 | Rename-code check is the strong proof (the name is read from game data). The screenshot path is the fallback. A screenshot can be edited, so a screenshot pass auto-grants only for an ID nobody else holds. A contested claim always goes to the owner, with the OCR result as help. |
| D6 | Screenshots are read in memory, never written to disk. They are written to the database only when a human must look (review, contested claim) or when the owner sets a non-zero keep time. |
| D7 | The privacy page is generated from a catalog (`PrivacyCatalog`). A test fails when a table, cookie or browser key exists that the catalog does not list. |
| D8 | Number style per language is an admin setting applied once, by cloning the request culture, so all existing `ToString("N0")` calls become consistent without editing them. |

---

## 4. Design: pages and components

### 4.1 K2: the final admin menu

Two levels as today (category row, section row). Section `id` is the nav id; label key is `Admin.Tab.<Id>`; category label key is `Admin.Cat.<Id>`. "Added by" says which PR puts the line in. Sections marked * are added by the named sibling PR; S8-a only reserves the category.

| Category | Section (id, href) | Added by |
|---|---|---|
| **Overview** | Overview (`overview`, `/admin`) | existing |
| | Status (`status`, `/admin/status`) | existing |
| **Community** | Events (`events`, `/admin/events`) | existing |
| | Event types (`eventtypes`, `/admin/event-types`) | existing |
| | Schedule mapping (`schedulemapping`, `/admin/schedule-mapping`) | S2 |
| | Bear Hunt (`bearhunt`, `/admin/bear-hunt`) | existing |
| | Alliance colours (`allianceaccents`, `/admin/alliance-accents`) | S8-a (new list page) |
| | Changelog (`changelog`, `/admin/changelog`) | S3 |
| | Lineup weights, Announcements | later (S7 and Q2); not reserved as ids |
| **Gift codes** | Codes (`giftcodes`, `/admin/gift-codes`) | existing |
| | Redeem (`giftredeem`, `/admin/gift-redeem`) with in-page tabs Queue, Proxies, Exits, Limits | S8-b |
| **Members & access** | Users (`users`) | existing (S8-d adds the verification column and buttons) |
| | Verification (`claims`, `/admin/claims`, label changes from "Claims") | S8-d |
| | Feature access (`access`) | existing (S1 extends) |
| | Eligibility (`eligibility`, `/admin/eligibility`) | S1 |
| | Plans (`plans`), Sign-in providers (`providers`) | existing |
| | Privacy requests (`removals`, `/admin/removals`, label changes from "Removals") | S8-e |
| **Game data** (new) | Tables (`gamedata`, `/admin/game-data`) | S2 |
| **Notifications** (new) | Channels, Templates, Send log | S6 (ids and hrefs are S6's; S8-a only creates the category) |
| **Data sources** | Key accounts, Keys, Usage, Crawler, Data, Data reset, History | existing |
| | Quota planner (`quota`, `/admin/quota`) | S2 |
| **Site & security** | Settings (`settings`), Controls, Password, Traffic, Blocking, Audit, Errors, Logs, Site log | existing |
| | All settings (`settingsall`, `/admin/settings/all`) | S2 |
| | Languages (`languages`, `/admin/languages`) | S8-f |
| | Style guide (`style`, `/admin/style`) | S8-a (menu entry only) |

S5 (`2026-12-06-q1-s5-kvk-design.md`) adds no admin page; its "KvK" settings group shows on All settings and in the S2 quota panel.

**Alliance colours page** (`/admin/alliance-accents`, owner policy). New list page in front of the existing per-alliance page. A table of rows in `alliance_accent` (kingdom, tag, colour swatch, updated), 50 per page by the existing `AdminListPageSize`, and a form "Kingdom number" + "Tag" + "Open". Open goes to the existing page; if the alliance is not in the search index the page says "That alliance is not in the search index yet, so it cannot be coloured." Needs `AllianceAccentStore.ListAsync(PageRequest)`. Empty: "No alliance has a colour yet."

**Find a page.** A search box at the top of the admin menu (setting `admin.menu.find`, default on). It filters the section list on the client by label text in the current language (data from the same `AdminNavigation` list, rendered as `data-find` attributes). Enter opens the first match. No server call.

**Phone.** The two rows stay horizontal scroll strips. Category row first, then the sections of the active category. The Find box is above them, full width. No page-level horizontal overflow at 375 px (checked by a journey test).

**Locator.** `AdminSectionLocator.IdFor` already prefers the longest href, so `/admin/gift-redeem/proxies` maps to `giftredeem` and `/admin/settings/all` maps to `settingsall`.

### 4.2 K1: the "Needs you" queue

**Layout, desktop.** On `/admin`, a card "Needs you" above the health tiles. One row per item, in order of severity then age:

`[severity dot] Title with count · oldest age · [Action button] [Snooze ▾]`

Example rows (English):

| Key | Text | Button |
|---|---|---|
| `claims.open` | "3 ownership claims are waiting. Oldest: 2 days." | Review |
| `claims.review` | "2 screenshots could not be read by the machine." | Review |
| `removals.pending` | "1 privacy request is waiting. Oldest: 9 days (target 14)." | Open |
| `codes.pending` | "4 gift codes wait for approval." | Approve |
| `sources.failing` | "Gift code source 'Example' has failed for 31 hours." / "MightPulse API: 62% of calls failed in the last hour." | Open |
| `redeem.failed` | "14 redeems failed in the last 24 hours (35%)." | Open |
| `schedule.unmapped` | "5 game events have no mapping." | Map them |
| `i18n.missing.ar` | "27 texts are missing in Arabic." | Fill in |
| `quota.tight` / `quota.over` | "API plan is at 91% of daily capacity." | Open planner |

Header: "Needs you (7)". Footer: "2 snoozed. Show." (a fold). Phone: each row stacks (title, then meta line, then full-width buttons at least 44 px high).

**Severity.** Bad (red), Warn (amber), Info (blue). Sorting: Bad, Warn, Info; inside a level, oldest first.

**Snooze.** The menu offers each value of `admin.queue.snoozeHours` (default "24 hours", "7 days"). A snoozed item is hidden until the time passes **or** its count grows above the count at snooze time. Stored in `admin_queue_snoozes`. Audited as `admin.queue-snooze`.

**States.**

| State | Text |
|---|---|
| Loading | Rendered with the page; no spinner. Sources run in parallel with a per-source timeout. |
| Empty | "Nothing needs you. Checked at 14:02 UTC." (the existing `Admin.Overview.Nothing` text is reused when the health tiles are also clear) |
| A source failed or timed out | One Info row: "Could not check {group}. [Try again]". The rest still show. |
| Queue off (`admin.queue.enabled` false) | The card is not drawn and the old Claims and Codes tiles come back. |

**Header badge.** `_AdminLayout` shows a pill "7" next to the menu when `admin.queue.headerBadge` is on and at least one Bad or Warn item exists. It uses the 30 second cached result, so it adds no query to most requests.

### 4.3 K3: the split redeem pages

All under `[Route("admin/gift-redeem")]`, owner policy. A shared partial `_RedeemTabs.cshtml` draws the four tabs with `aria-current`.

| Page | Route | Takes from the current view | Controller |
|---|---|---|---|
| Queue | `/admin/gift-redeem` | status stats and pause/resume (lines 65-157 incl. progress fold), add players (442), rosters and sync list (458), registered players (511-621) | `AdminGiftRedeemController` (keeps `Index`, `pause`, `resume`, `players/*`, `roster`, `sync*`, `code/{id}/claims`) |
| Proxies | `/admin/gift-redeem/proxies` | proxy section (158-402), add proxies, import, check, prune, tasks, proxy sources, proxy settings fold (736) | new `AdminRedeemProxiesController` (`proxies/*` actions move here, same URLs with the new prefix) |
| Exits | `/admin/gift-redeem/exits` | the `redeem-exits` fold (403-439) as a full page, plus the "use direct" switch | new `AdminRedeemExitsController` (GET only; `exits` data from `IRedeemExits`) |
| Limits | `/admin/gift-redeem/limits` | settings form (622-761 without proxy fields): enabled, rate, retries, delay, parallel, pause rules, sync hours, leavers, who may register, reCAPTCHA, endpoint and signing key | new `AdminRedeemLimitsController` (`Save`) |

Rules:

- The one big `GiftRedeemSettingsForm` splits into `RedeemLimitsForm` and `RedeemProxySettingsForm`. Each save changes **only its own fields** (the existing "null means keep" pattern for `RosterSyncPaused` is used for every field not on the posted form), so saving one page can never reset the other.
- `done` and `error` codes, and every `data-admin-*` marker the tests read, keep their names. Each action redirects to the page that owns it.
- Overview tile links change: proxies to `/admin/gift-redeem/proxies`, exits to `/admin/gift-redeem/exits`.
- `S1` removes `WhoMayRegister` and `AllianceTags` after one release; K3 moves them as they are.
- The view becomes partials (`_Status`, `_Progress`, `_AddPlayers`, `_Rosters`, `_Registered`, `_ProxyList`, `_ProxyImport`, `_ExitList`, `_LimitsForm`, `_ProxySettings`), none over 150 lines.

### 4.4 M1: faster verification (`/account/verify`)

**Entry points.** Step 2 of the S1 ladder ("Prove it is you") links here. The claim page `/account/claim?id=` also offers the same two choices before it asks for a screenshot.

**Page, desktop.** Reading width. Top: the linked player card (name, ID, kingdom, tag from the stored copy; only the ID if none). Below, two cards: **Quick check (rename)** (recommended) and **Screenshot**. Phone: the same two cards stacked, buttons full width.

**Rename flow.**

1. Button "Get my code". The page then shows the code in large type (for example `K7M2`), a countdown "Valid for 30 minutes", and steps. Default steps (editable in admin, section 8):
   - "In the game, change your governor name and add the code anywhere in it, for example Raven K7M2."
   - "Come back and press Check."
   - "After it works you can change your name back."
2. Button "Check now". The page runs up to `verify.rename.maxChecks` checks, one every `verify.rename.pollSeconds` (script; without script the button is manual). The status line says "Checking… (2 of 6). Game data can take a minute or two to show the new name."
3. Success: "You are verified. You can change your name back now." with a link to what it unlocks (the S1 ladder).

| State | Text |
|---|---|
| Signed out | "Sign in to verify your player." (sign-in button) |
| Not linked | "Link your player first." (S1 link field) |
| Already verified | "You are verified (since {date}, by {method})." and no form |
| Feature off (`verify.enabled` or `verify.rename.enabled`) | "Quick check is switched off. Use a screenshot." / if both off "Verification is switched off right now." |
| Code issued | code, countdown, steps |
| Checked, name not there yet | "We read your name as '{name}'. The code is not in it yet. Check that you saved the new name." |
| Checked, data old | "Game data has not caught up yet. We will look again in {n} seconds." |
| Game data down | "We cannot reach game data right now. Your code stays valid until {time}." |
| Player not found | "No player with this ID was found." |
| All checks used | "That code is used up. Get a new one." |
| Expired | "That code expired. Get a new one." |
| Rate limit | "Too many tries. Try again in {n} minutes." |
| Opted-out player | Works (nothing is stored). Note: "You opted out. We read your name once to check the code and keep nothing." |
| Held by another account | The page switches to the claim flow (section 6.3). |

**Screenshot flow.** Same page, second card. Steps (editable): "Open your governor profile in the game. Type your code in any chat or mail box. Upload up to two screenshots: one showing your governor ID and name, one showing the code. One screenshot is fine if it shows all three." Form: file inputs (PNG, JPEG, WEBP, checked by their first bytes with `ClaimScreenshot.ContentTypeOf`), size limit `verify.screenshot.maxKb`. Result states: "Read and verified", "We could not read it clearly; the owner will look (kept for {n} hours, then deleted)", "The ID on the picture is not your ID.", "We could not find the code.", "Busy, try again in a minute", "Screenshot reading is off."

Wording shown near the upload: "We read the picture on our server. Unless the owner has to look at it, we delete it right after reading."

### 4.5 M1: admin Verification page (`/admin/claims`, label "Verification")

Sections: **Needs a look** (verification attempts with status `review` and contested claims; each with the image, the OCR flags "ID found / code found / name close", Approve and Reject with a note), **Open claims** (existing list; each now shows the auto result badge when a rename or OCR check ran), **Decided** (existing), **Settings** (the existing claim settings plus the `verify.*` group embedded from the S2 settings page).

Admin Users page: a "Verification" column ("Verified by rename-code on 2026-12-01", "Linked", "None") and two owner buttons, "Mark verified" (needs a reason) and "Remove verification". They call `IGovernorVerification.GrantAsync(..., method: "owner")` and `RevokeAsync(..., reason: "owner")`. Audited `verification.grant` and `verification.revoke` (names from S1).

### 4.6 M2: privacy pages

**`/privacy` (public, signed out OK).** Existing summary kept. "What we store" becomes generated groups, each a table with columns *What*, *What it holds*, *Why*, *Kept for*, *How to remove it*:

1. **Your account** (only relevant if you sign in).
2. **Your browser** (cookies, local storage, session storage).
3. **Players** (public game data we copy: profile copies, search rows, history snapshots; explains the opt-out).
4. **Logs and security** (request log, errors, API calls, audit, blocks).
5. **Things you do** (sign-ups, redeem registrations, targets, notifications, recents, what's-new marks).

Retention text is computed from the live settings ("30 days", "until you delete your account"). Below: "Remove my player from this site" (the existing form) and "Delete my account".

**`/account/privacy` (signed in).** A "What we hold about you" table: store name, how many rows, last change, and a **Clear** button where the user may clear it (recents, what's-new marks, refresh history, device hint (client side), notification tokens (S6), sign-up edit tokens). Stores that cannot be cleared by one click (account, links, verification, claims) link to the right page or to "Delete my account". Below: "Your player" opt-out block: shows status if the linked player has opted out; a verified holder can opt out or opt back in (S1 service); others get the request form. "Download my data" appears only when J10 exists (a flag in the catalog row; not built here).

States: signed out (redirect to sign-in with return), loading (server-rendered), empty store ("Nothing stored."), clear confirmation ("Cleared 12 items."), error ("We could not clear that. Nothing was changed.").

**Removal receipt.** After the request is filed, the page shows once: "Request received. Keep this private link: `/privacy/removal/{token}`. Anyone with the link can see the status." (also a Copy button). The status page `/privacy/removal/{token}`:

| Status | Text |
|---|---|
| pending | "Received on {date}. The owner reviews requests within {privacy.removal.reviewTargetDays} days." |
| accepted | "Done on {date}. Your player is not shown and not saved any more. Deleted: {list with counts}." |
| rejected | "Not accepted on {date}. {decision note}" |
| unknown token | A plain 404 page (same text for malformed and unknown tokens). |

The page shows no name, only the dates, the status, the owner's note and the deleted counts. It sends `noindex` and `Referrer-Policy: no-referrer`.

Admin Privacy requests page: the existing pending and removed lists, plus an optional "Note to the requester" field on accept and reject, and the deleted counts on each decided row.

### 4.7 I1: languages and Arabic polish

**`/admin/languages` (owner).** A matrix: rows are *sources*, columns are the enabled languages (from `EnabledCultures`; any number). Cell: number of problems or a tick.

| Source | Check |
|---|---|
| UI strings (resx) | key present, value not blank, placeholders `{0}` match the default language, plural keys have all five suffixes, value not identical to the default language unless allowed |
| Site name | per-language name set |
| Event types | name per language |
| Changelog (S3) | text per language per published entry |
| Others register themselves (S6 templates, S7, S2 game data names) | through `ILocalizedTextSource` |

Click a cell to list the problems (source, key or name, problem, link to fix, filter by problem). Buttons: "Download missing as CSV" (key, default text, language; this is the hand-off to translators and later to I2). A banner on `/admin/settings` when a language is enabled that has no resx: "There is no translation file for '{culture}'. Pages show the default language."

**Number and bidi polish (all languages).**

- One setting `i18n.numberStyles` (section 8) holds per language: digits (`latin` or `native`), decimal separator, group separator, negative sign. Default for `ar`: Latin digits, "." and ",", "-" (today's behaviour, now applied everywhere). Languages without an entry use the .NET culture as it is.
- `NumberStyleMiddleware` runs right after request localization. It sets `CultureInfo.CurrentCulture` to a cached clone of the request culture with that style (cache key: culture name + settings instance). All existing `ToString("N0")`, `"P0"` calls then print the same way without edits. `DisplayFormat()` reads the same style, so there is a single source.
- `native` digits apply only to display numbers (`<data class="num">` content and the script formatter), never to IDs, codes, inputs or URLs.
- `core.js` reads `<html data-num-digits data-num-decimal data-num-group>` instead of the fixed `numberingSystem: "latn"`.
- CSS: `.num, data.num { direction: ltr; unicode-bidi: isolate; }` so `#4`, `-5%`, `+3` and `07:33 UTC` never flip. The rank helper keeps its text.
- New helper `Html.PlayerName(name)` renders `<bdi dir="auto">`; `Html.AllianceTag(tag)` renders `<bdi dir="ltr">[TAG]</bdi>`. A source-scan test fails when a `.cshtml` prints a raw `NickName`/`Nickname`/`AllianceTag` property outside these helpers (allow list file for exceptions).
- Plural categories (`Plural.Category`) get a rule table per language code instead of an `ar` special case: Arabic keeps its rules; languages not in the table use "One/Other". A test checks that each resx has the five suffixes only for keys that use them.

---

## 5. Data model

Migration numbers are provisional (head is 0051 now; S1, S2, S3 use others). Renumber at PR time. Each migration is a separate file.

### 5.1 `NNNN_admin_queue_snoozes.sql` (S8-c)

```sql
CREATE TABLE admin_queue_snoozes (
    item_key VARCHAR(80) NOT NULL PRIMARY KEY,
    until_utc DATETIME(6) NOT NULL,
    count_at_snooze INT NOT NULL,
    snoozed_by VARCHAR(60) NULL,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Retention: expired rows deleted by the daily maintenance job. Classified in `DataGroups.Kept` (site setup).

### 5.2 `NNNN_verification_attempts.sql` (S8-d)

```sql
CREATE TABLE verification_attempts (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    method VARCHAR(20) NOT NULL,          -- rename-code | screenshot
    code VARCHAR(12) NOT NULL,
    status VARCHAR(16) NOT NULL,          -- open | passed | failed | review | expired | cancelled
    claim_id BIGINT NULL,
    checks INT NOT NULL DEFAULT 0,
    last_check_utc DATETIME(6) NULL,
    last_result VARCHAR(24) NULL,         -- name-missing | not-fresh | api-down | not-found | id-mismatch | code-missing | unreadable
    flags_json JSON NULL,                 -- booleans and numbers only: idFound, codeFound, nameScore, imageCount
    created_utc DATETIME(6) NOT NULL,
    expires_utc DATETIME(6) NOT NULL,
    decided_utc DATETIME(6) NULL,
    decided_by VARCHAR(60) NULL,
    KEY ix_va_user (user_id, status),
    KEY ix_va_status (status, expires_utc),
    KEY ix_va_gov (governor_id),
    CONSTRAINT fk_va_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE verification_images (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    attempt_id BIGINT NOT NULL,
    ord TINYINT NOT NULL,
    content_type VARCHAR(20) NOT NULL,
    bytes MEDIUMBLOB NOT NULL,
    created_utc DATETIME(6) NOT NULL,
    delete_after_utc DATETIME(6) NOT NULL,
    KEY ix_vi_delete (delete_after_utc),
    CONSTRAINT fk_vi_attempt FOREIGN KEY (attempt_id) REFERENCES verification_attempts (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

ALTER TABLE governor_claims
    ADD COLUMN method VARCHAR(20) NOT NULL DEFAULT 'screenshot',   -- screenshot | rename-code
    ADD COLUMN attempt_id BIGINT NULL,
    ADD COLUMN auto_result VARCHAR(40) NULL;
```

`governor_claims.screenshot` is already nullable (`0031_governor_claims.sql`), so a rename-code claim has none (its `screenshot_type` is stored as empty string). No text read from an image is ever stored; only the flags above.

Retention: images by `delete_after_utc`; attempts deleted `verify.attempt.keepDays` (30) after their last change. Both tables are in `DataGroups.Kept` (members) and listed in the privacy catalog.

### 5.3 `NNNN_removal_receipts.sql` (S8-e)

```sql
ALTER TABLE player_removal_requests
    ADD COLUMN receipt_hash CHAR(64) NULL,
    ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'form',   -- form | self
    ADD COLUMN user_id BIGINT NULL,
    ADD COLUMN decision_note VARCHAR(300) NULL,
    ADD COLUMN cleared_json JSON NULL,                       -- {"search_players":1,"stored_resources":2,...}
    ADD UNIQUE KEY ux_removal_receipt (receipt_hash);
```

The token is 32 random bytes, base64url, shown once; only its SHA-256 is stored. After a decision, `contact` and `ip` are set to NULL after `privacy.removal.contactKeepDays`; the row itself is deleted `privacy.removal.receiptKeepDays` after the decision (the `player_removals` list entry stays, because it is what honours the opt-out). Backfill: none (old rows have no token).

### 5.4 No table for I1 or the catalogs

Settings go through the S2 catalog (`app_settings`). Catalog descriptors are code.

### 5.5 Data-reset classification

`DataGroups.Kept` gains `admin_queue_snoozes`, `verification_attempts`, `verification_images`. The existing every-table-is-classified test must pass.

---

## 6. Services and logic

### 6.1 K1: queue

```csharp
public enum QueueSeverity { Info = 0, Warn = 1, Bad = 2 }

public sealed record NeedsYouItem(
    string Key,                      // "claims.open", "i18n.missing.ar"
    string Group,                    // claims | privacy | codes | sources | redeem | schedule | language | quota
    QueueSeverity Severity,
    string TitleKey, IReadOnlyList<string> Args,
    int Count, DateTime? OldestUtc,
    string Href, string ActionKey);

public interface INeedsYouSource
{
    string Group { get; }
    Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct);
}

public interface INeedsYouService
{
    Task<NeedsYouResult> GetAsync(CancellationToken ct);     // visible items, snoozed count, failed groups
    Task SnoozeAsync(string key, int hours, string? by, CancellationToken ct);
}
```

`NeedsYouService`:

1. Runs all registered sources in parallel, each with a timeout `admin.queue.sourceTimeoutMs`. A source that throws or times out yields one Info item `queue.check-failed.<group>`.
2. Removes snoozed items (`until_utc > now` and `Count <= count_at_snooze`).
3. Sorts by severity then oldest.
4. Caches the result `admin.queue.cacheSeconds` in memory. It is dropped on `RemovalRequested` (exists), `VerificationNeedsReview`, `ClaimFiled`, `GiftCodePublished` (exists) and on a snooze. Other nodes see changes within the cache time.

Sources built in S8-c (queries use existing indexes, capped counts like `AdminOverviewStore.CountCap`):

| Source | Query | Severity rule (all thresholds are settings) |
|---|---|---|
| claims | `governor_claims WHERE status='open'` (count, min created) | Warn at any; Bad when oldest older than `claimBadHours` (72) |
| verification review (S8-d) | `verification_attempts WHERE status='review'` | Warn; Bad over `reviewWarnHours` x 2 |
| privacy | `player_removal_requests WHERE status='pending'` | Warn; Bad when oldest older than `removalDueDays` (14) |
| codes | `gift_codes WHERE status='pending'` | Warn |
| sources | `GiftCodeSourceStore` rows `Failed` or `Unavailable` with `LastOkUtc` older than `sourceStaleHours` (24); MightPulse API and website scraper: share of failed rows in `api_calls` for the last `apiFailWindowMinutes` with at least `apiFailMinCalls` calls (website rows are those whose `error` starts with `site`) | Warn at or above `apiFailPercent` (50); Bad when every enabled source of a kind is failing |
| redeem | `gift_code_redemptions WHERE status IN ('failed','rejected')` updated in the last `redeemWindowHours` | Warn at `redeemFailMin` (10); Bad at `redeemFailPercent` (30) of attempts |
| schedule (S2) | `IScheduleMappingQueue.CountUnmappedAsync` | Warn |
| language (S8-f) | `ILocalizationAudit.CountProblemsAsync` per enabled culture, blank and missing only | Info up to `i18nWarnCount` (20), Warn above |
| quota (S2) | `IQuotaPlanner.BuildAsync(null, ct)` (S2 real method; cached facts plus the queue cache, so it runs at most once per cache period) | Warn on Tight, Bad on Over |

**Never self-pausing.** The queue only reports. It never switches a source off (owner rule).

Overview changes: `AdminOverviewService` stops adding the claims and codes tiles when `admin.queue.enabled`; the rest of the tiles code is unchanged. `AttentionRules.Claims` and `Codes` stay for the off case.

Admin layout badge: `_AdminLayout` calls `INeedsYouService.GetAsync` (cached) and shows the count of Bad and Warn items.

### 6.2 K2: menu code

`AdminNavigation.Categories` gets the new categories and entries from 4.1. `CategoryOf`, `Find` and `AdminSectionLocator` do not change. Tests (section 11) replace the "exactly 29" check. `_AdminNav.cshtml` skips a category with no sections and adds the Find box.

### 6.3 M1: verification

```csharp
public interface IVerificationService
{
    Task<AttemptView> StartRenameAsync(long userId, CancellationToken ct);       // idempotent: returns the open attempt
    Task<CheckOutcome> CheckRenameAsync(long userId, long attemptId, CancellationToken ct);
    Task<ScreenshotOutcome> SubmitScreenshotsAsync(long userId, IReadOnlyList<UploadedImage> images, CancellationToken ct);
    Task CancelAsync(long userId, long attemptId, CancellationToken ct);
    Task<ReviewResult> DecideReviewAsync(long attemptId, bool approve, string? note, string by, CancellationToken ct);
}
public interface IScreenshotReader
{
    bool Available { get; }
    Task<ScreenshotReading> ReadAsync(ReadOnlyMemory<byte> image, CancellationToken ct);   // lines of text; nothing stored
}
```

**Code.** `RandomNumberGenerator.GetString` over the same alphabet as claims (`GovernorClaimStore.CodeAlphabet`, no 0, O, 1, I, L), length `verify.rename.codeLength` (4). Four characters from 31 give 923,521 values; with the per-attempt limits that is enough, because a code only counts for one user, one governor, one attempt and `verify.rename.ttlMinutes`.

**Start.** Requires a signed-in user with a link (`IMeAccessor`, level at least Linked) and not already verified for that pair. Creates or returns the open `rename-code` attempt (one open attempt per user and method). Counts toward `verify.attemptsPerDay` (via `RateKeys.For`).

**Check algorithm** (`CheckRenameAsync`):

1. Load the attempt; it must belong to the user, be `open`, and not past `expires_utc` (else mark `expired`). The link must still be the same pair (else `cancelled`). `checks < verify.rename.maxChecks`.
2. Rate: `verify.rename.checksPerHour` per user.
3. Read: `IMightPulseRefresher.RefreshAsync(new PlayerResource(governorId, PlayerIdType.GovernorId), CallPriority.Interactive, userId, ct)`. This is a live read (`max_age` = `verify.rename.maxAgeSeconds`, never below the API minimum 60). Only an Ok answer replaces the stored copy (existing rule, which already honours the opt-out list).
4. `checks++`, `last_check_utc`.
5. If Ok: the answer's governor id must equal the attempt's, and its uid must equal the known uid when we have one. Normalise both the name and the code: Unicode NFKC, remove spaces and common separators, upper-case. **Pass** when the normalised name contains the normalised code. Otherwise, if `Fresh` is false and `CachedAtUtc` is older than the attempt start: result `not-fresh`; else `name-missing`.
6. NotFound: `not-found`. Any other status: `api-down`. Neither consumes a check beyond the counter above.
7. **Pass**: in one transaction set the attempt `passed`, then:
   - **Own free ID** (nobody else holds it): `IGovernorVerification.GrantAsync(userId, governorId, method: "rename-code", sourceClaimId: null)`.
   - **Held by another account** (the user came through the claim flow, so `claim_id` is set; the claim row is created with `method='rename-code'` and no screenshot): apply `verify.rename.claimOverVerified` when the holder is Verified, else `verify.rename.autoApproveClaims`. `auto` means `GovernorClaimStore.ApproveAsync(claimId, "auto: rename-code")` (moves the link; S1 revokes the old holder's verification) then `GrantAsync` with method `rename-code`. `queue` leaves the claim `open` with `auto_result='rename-code passed'` for the owner (the queue shows it as Warn). `refuse` rejects it.
   
   `GrantAsync` must be an idempotent upsert on `(user_id, governor_id)`: calling it after `ApproveAsync` changes the stored method from `claim` to `rename-code`. This is expected from S1 (section 13).

**Screenshots** (`SubmitScreenshotsAsync`):

1. Gates: `verify.screenshot.mode` is not `off`, reader `Available`, per-user `verify.screenshot.perDay`, count at most `verify.screenshot.maxImages`, each at most `verify.screenshot.maxKb`, type by first bytes, decoded pixel count at most `ocr.maxPixels` (checked from the header before decoding, so a decompression bomb is refused).
2. The images stay in memory. Each is read by `IScreenshotReader`.
3. `ScreenshotMatcher.Evaluate(lines, governorId, code, storedNickname)` is a pure function:
   - ID found: some digit run (after converting Arabic-Indic digits to Latin) equals the governor ID within `verify.screenshot.idMaxEdits` (0).
   - A different 5-12 digit run that looks like an ID and is not ours, and ours is absent: `id-mismatch`.
   - Code found: after upper-casing and removing spaces, a line contains the code within `verify.screenshot.codeMaxEdits` (0).
   - Name score: best similarity (1 - edit distance / length) of any line to the stored nickname; used only when `verify.screenshot.requireName` is on (default off, Arabic names read poorly), threshold `verify.screenshot.nameMinSimilarity` (80).
   - Fewer than `verify.screenshot.minLines` (3) lines read: `unreadable`.
4. Outcome:
   - Pass and the ID is free and mode is `auto`: grant (method `screenshot`), images dropped.
   - Pass but contested claim, or mode is `review`: attempt `review`; images saved with `delete_after_utc = now + reviewKeepHours`; event `VerificationNeedsReview`.
   - `unreadable`: attempt `review` (a human may read what the machine could not), same keep time.
   - `id-mismatch` or `code-missing` with enough text read: attempt `failed`; images dropped at once.
5. When the images are not saved, nothing about them exists after the request ends. If `verify.screenshot.keepMinutesAfterRead` is above 0, they are saved with that delete time even on pass or fail.

**OCR engine.** `TesseractCliReader` starts the `tesseract` program (path `ocr.exePath`, data `ocr.dataPath`, languages `ocr.languages`, default `eng+ara`) as a child process, writes the image to its standard input and reads text from its standard output, so no file touches the disk. Before that, SkiaSharp (already a dependency) decodes, scales to at most `ocr.maxEdgePx` on the long side and converts to grey. At most `ocr.maxParallel` (1) reads run at once; more than `ocr.maxQueue` waiting get "busy". A read longer than `ocr.timeoutSeconds` is killed. `Available` is false when the program or data is missing; the admin page shows "Screenshot reading: not installed" and the feature falls back to `review` for every upload. The binary and language data are installed on the server (deploy notes), never committed.

**Sweep.** `VerificationSweepJob` (name `verification-sweep`, added to `JobNames`, leader only, every `verify.sweep.intervalMinutes`): deletes images past `delete_after_utc`, marks open attempts past `expires_utc` as `expired`, deletes attempts older than `verify.attempt.keepDays`, and prunes claim screenshots older than `ClaimScreenshotKeepDays` (today this runs only when the owner opens the Claims page). It logs the counts. It never calls the API.

**Review decisions** (`DecideReviewAsync`): approve grants (and approves the linked claim when there is one), reject marks `failed` with the owner's note; images are deleted in both cases. Audited `verification.review`.

**Domain events (new):** `VerificationNeedsReview(AttemptId)`, `VerificationAttemptPassed(UserId, GovernorId, Method)`, `VerificationAttemptFailed(UserId, GovernorId, Reason)`. Handlers: `NeedsYouCache` (drops the queue cache). S6 may notify the user on pass and the owner on review. S1's `GovernorVerified` is still raised by `GrantAsync`.

### 6.4 M2: privacy

```csharp
public enum StoreKind { Table, Cookie, BrowserKey, Log }
public enum StoreAudience { Everyone, SignedIn, TrackedPlayers }
public sealed record StoreDescriptor(
    string Key,                      // "user_recent_search"
    StoreKind Kind, StoreAudience Audience,
    string Group,                    // account | browser | players | logs | activity
    string RetentionRule,            // "setting:RequestLogRetentionDays" | "account" | "session" | "days:365" | "until-removed"
    bool UserClearable, bool InExport);

public interface IPrivacyStore                       // implemented by features that own per-user rows
{
    string Key { get; }
    Task<StoreCount> CountForUserAsync(long userId, CancellationToken ct);
    Task<int> ClearForUserAsync(long userId, CancellationToken ct);       // only when UserClearable
}
public static class PrivacyCatalog { public static IReadOnlyList<StoreDescriptor> All { get; } }
```

Text for each row comes from resource keys `Privacy.Store.<Key>.Name`, `.What`, `.Why`, `.Remove` in every language. `RetentionRule` is resolved against the live settings at render time.

**The catalog at S8-e merge** (S3, S6, S7 add their own descriptors in their PRs; the test forces it):

| Group | Stores |
|---|---|
| account | `users`, `user_logins`, `user_roles`, `user_plans`, `user_preference`, `user_locale` (S1), `governor_links`, `governor_verifications` (S1), `governor_claims`, `verification_attempts`, `verification_images`, `advisor_accounts` |
| activity | `watchlist` (S4 renames it; the key follows the table), `gift_code_players`, `gift_code_redemptions`, `event_signups`, `bear_hunt_entries`, `refresh_log`, `user_recent_search` (S3), `user_nav_seen` (S3), notification tokens and webhooks (S6), sign-up and redeem registration data (S7) |
| players | `stored_resources`, `search_players`, `search_alliances`, `player_snapshots`, `alliance_snapshots`, `alliance_roster_days`, `kingdom_snapshots`, `kvk_matchups`, `player_removals`, `player_removal_requests` |
| logs | `request_log`, `site_requests`, `error_log`, `app_log`, `audit_log`, `api_calls`, `login_failures`, `ip_blocks` (with the retention settings that exist: `RequestLogRetentionDays`, `SiteRequestLogRetentionDays`, `ErrorLogRetentionDays`, `AppLogRetentionDays`, `AuditLogRetentionDays`, `ApiCallLogRetentionDays`, `RefreshLogRetentionDays`) |
| browser | cookies `.KingshotUtils.User`, `.KingshotUtils.External` (only while signing in), `.AspNetCore.Culture`, `k_theme`, `ks_su_<code>` (sign-up edit token, path `/sign-ups/<code>`), `kc_seen` (S3), antiforgery cookie; local keys `ku.me.governor` (S1 device hint), `kc.recents.v1` (S3); session keys used by the reload guard in `core.js`, `countdown.js`, `pending.js` |
| not personal (listed in the test only) | `images` (avatar cache), `crawl_*`, `data_protection_keys`, `site_settings`, `app_settings`, `feature_access`, `app_flags`, `roles`, `plans`, `event_types`, `gift_codes`, `gift_code_sources`, `alliance_accent`, `job_status`, `admin_*`, `data_reset_state`, `search_rebuild_state`, `changelog_entries`, `admin_queue_snoozes` (each with a reason string) |

The admin cookie `.KingshotUtils.Admin` is listed under browser, audience "the site owner".

**Coverage tests** (`PrivacyCatalogTests`):

1. Every table in the schema (read from `information_schema`) is in `PrivacyCatalog` or in the `NotPersonal` list with a reason. A new table fails the build until classified (same idea as the data-reset test).
2. A source scan of `*.cs` for `Cookies.Append(` and `Cookie.Name =` and of `wwwroot/js` for `localStorage`, `sessionStorage` and `document.cookie`: every cookie name or key found must appear in a browser descriptor. Files are matched against an allow list of names, so renaming a cookie without updating the catalog fails.
3. Every descriptor has `Name`, `What`, `Why` and `Remove` text in English and in every other resx.
4. Every `UserClearable` descriptor has an `IPrivacyStore`.

**Receipts.** `PlayerRemovals.RequestAsync` now returns `RemovalReceipt(long RequestId, string Token)` (token generated there; hash stored). `AcceptAsync` captures each statement's affected-row count into `cleared_json` and the optional note into `decision_note`. S1's `IOptOutService.RequestAsync` returns the same record; for an instant self-service accept (S1), the receipt is created the same way with `source='self'` and status `accepted`.

**Status page** `GET /privacy/removal/{token}`: hash the token, look up by `receipt_hash`; rate limited per address (`privacy.status.perIpPerMinute`); constant-time compare is not needed for a hashed lookup; unknown or malformed token returns the same 404.

### 6.5 I1: languages

```csharp
public interface ILocalizedTextSource                 // implemented by features with stored per-language text
{
    string SourceKey { get; }                         // "eventtypes", "changelog"
    string LabelKey { get; }
    Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct);
}
public sealed record MissingText(string SourceKey, string Item, string Culture, string Problem, string? Href);

public interface ILocalizationAudit
{
    Task<AuditResult> RunAsync(CancellationToken ct);                       // all sources, cached i18n.audit.cacheMinutes
    Task<IReadOnlyDictionary<string,int>> CountProblemsAsync(CancellationToken ct);   // per culture, for the queue
}
```

Resx reading: `ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)` for each enabled culture and the default. Problems: `missing`, `blank`, `placeholder-mismatch` (set of `{n}` indexes differs), `plural-incomplete` (a key family ends in one of `.One .Two .Few .Many .Other` and not all five exist), `same-as-default` (value equals the default text, contains a letter, and the key does not start with a prefix in `i18n.audit.sameAsEnglishOk`). `same-as-default` is Info, the rest count toward the queue.

`NumberStyleMiddleware` and `NumberStyles` (section 4.7) live in `Localization/`. `NumberStyles.For(CultureInfo, settings)` returns a cached read-only clone. Digits `native` use `culture.NumberFormat.NativeDigits` in the display helpers only.

Adding a language (the "any number of languages" path): enable the code in Settings, add the resx file (or, later, I2's stored translations behind the same `ILocalizedTextSource` idea). The Languages page, the queue item, the number styles and the CSV export need no change.

---

## 7. MightPulse usage and quota

| Item | Detail |
|---|---|
| Endpoint | `GET /players/{governor_id}` with `max_age=60` (the API minimum), base include only. Through `IMightPulseRefresher.RefreshAsync`, priority Interactive. Fields read: `nick_name`, `governor_id`, `uid`, `fresh`, `cached_at`. The stale fields `online`, `last_active_at`, `last_login` are never read. |
| Trigger | A user pressing Check, or the page's automatic re-check (every `verify.rename.pollSeconds`, at most `verify.rename.maxChecks` per attempt). No schedule, no background call. |
| Cost | The first call of an attempt is charged. A follow-up within 10 minutes of a call that queued an update is free on the MightPulse side (`X-Free-Followup`), but the plan does not rely on it: it assumes `verify.rename.chargedPerAttempt` (2) charged calls per attempt. |
| Estimate | `verify.rename.planAttemptsPerDay` (40) x 2 = **80 calls a day**, about 0.2% of the 45,000-call pool. Worst case per user: `attemptsPerDay` (5) x `maxChecks` (6) = 30 calls a day, with the per-hour cap of 12. |
| Quota planner | `VerificationQuotaConsumer : IQuotaConsumer`, feature key `verify.rename`, `EnabledSettingKey` `verify.rename.enabled`, one `QuotaLine` (`GET /players/{id}`, `max_age=60`, "when a user checks", `CallsPerDay` from the settings above, `Cost` Charged, `BurstCalls` 1, `CostKind` `player`). Switching the setting on shows the S2 switch-on check. |
| K1 queue | Reads only the local `api_calls`, `gift_code_sources` and other tables, plus S2's cached quota verdict. No API call. |
| Screenshots | No API call. |

---

## 8. Admin settings

All keys are registered in the S2 catalog (`SettingDef` lists in `AdminQueueSettings`, `VerifySettings`, `PrivacySettings`, `I18nSettings`), each with English and Arabic label and help, a default inside its range, and shown on the named page (embedded group) and on All settings.

| Key | Admin page | Type | Default | Meaning |
|---|---|---|---|---|
| `admin.queue.enabled` | Overview (queue settings fold) | bool | on | Show the Needs you card. Off brings back the old Claims and Codes tiles. |
| `admin.queue.cacheSeconds` | Overview | int 0..300 | 30 | How long the queue is cached. |
| `admin.queue.sourceTimeoutMs` | Overview | int 200..10000 | 2000 | Per-source time limit. |
| `admin.queue.headerBadge` | Overview | bool | on | Count pill in the admin header. |
| `admin.queue.snoozeHours` | Overview | int list | 24, 168 | Snooze choices. |
| `admin.queue.groupsOff` | Overview | text list | empty | Groups hidden from the queue. |
| `admin.queue.claimBadHours` | Overview | int 1..720 | 72 | A claim older than this is Bad. |
| `admin.queue.reviewWarnHours` | Overview | int 1..720 | 24 | A screenshot review older than this is Warn (twice this: Bad). |
| `admin.queue.removalDueDays` | Overview | int 1..90 | 14 | A privacy request older than this is Bad. |
| `admin.queue.sourceStaleHours` | Overview | int 1..720 | 24 | A failing gift code source counts after this long without success. |
| `admin.queue.apiFailPercent` | Overview | int 1..100 | 50 | Failed share of API or website calls that raises an item. |
| `admin.queue.apiFailMinCalls` | Overview | int 1..1000 | 10 | Fewest calls in the window before the share counts. |
| `admin.queue.apiFailWindowMinutes` | Overview | int 5..1440 | 60 | Window for that share. |
| `admin.queue.redeemFailMin` | Overview | int 1..1000 | 10 | Failed redeems in the window that raise a Warn. |
| `admin.queue.redeemFailPercent` | Overview | int 1..100 | 30 | Failed share that raises a Bad. |
| `admin.queue.redeemWindowHours` | Overview | int 1..168 | 24 | Window for failed redeems. |
| `admin.queue.i18nWarnCount` | Overview | int 0..10000 | 20 | Missing texts above which the language item is Warn. |
| `admin.menu.find` | Site settings | bool | on | "Find a page" box in the admin menu. |
| `verify.enabled` | Verification | bool | on | Master switch for M1. |
| `verify.rename.enabled` | Verification | bool | on | Rename-code check on or off. |
| `verify.rename.codeLength` | Verification | int 3..8 | 4 | Characters in the code. |
| `verify.rename.ttlMinutes` | Verification | int 5..1440 | 30 | Life of a code. |
| `verify.rename.maxChecks` | Verification | int 1..20 | 6 | Checks per code. |
| `verify.rename.pollSeconds` | Verification | int 10..120 | 20 | Gap between automatic checks. |
| `verify.rename.checksPerHour` | Verification | int 1..120 | 12 | Checks per user per hour. |
| `verify.attemptsPerDay` | Verification | int 1..50 | 5 | New codes per user per day. |
| `verify.rename.maxAgeSeconds` | Verification | int 60..3600 | 60 | `max_age` sent with the live read (never below 60). |
| `verify.rename.claimOverVerified` | Verification | enum queue/auto/refuse | queue | What a passed rename does to a claim when the holder is verified. |
| `verify.rename.autoApproveClaims` | Verification | bool | on | Approve the claim at once when the holder is not verified. |
| `verify.rename.planAttemptsPerDay` | Verification | int 0..10000 | 40 | Planning figure for the quota planner. |
| `verify.rename.chargedPerAttempt` | Verification | decimal 0..20 | 2 | Charged calls assumed per attempt. |
| `verify.screenshot.mode` | Verification | enum off/review/auto | auto | `auto` grants on a clean pass for a free ID; `review` sends all to the owner. |
| `verify.screenshot.contestedMode` | Verification | enum review/auto | review | Same for claims on an ID someone holds. |
| `verify.screenshot.maxImages` | Verification | int 1..4 | 2 | Images per submit. |
| `verify.screenshot.maxKb` | Verification | int 64..10240 | 4096 | Largest image. |
| `verify.screenshot.perDay` | Verification | int 1..50 | 3 | Submits per user per day. |
| `verify.screenshot.reviewKeepHours` | Verification | int 1..720 | 72 | How long images stay when a human must look. |
| `verify.screenshot.keepMinutesAfterRead` | Verification | int 0..1440 | 0 | Keep images this long after a clean read (0: delete at once). |
| `verify.screenshot.requireName` | Verification | bool | off | Also require a name match. |
| `verify.screenshot.nameMinSimilarity` | Verification | int 50..100 | 80 | Name match threshold. |
| `verify.screenshot.idMaxEdits` | Verification | int 0..2 | 0 | Digit errors allowed in the ID. |
| `verify.screenshot.codeMaxEdits` | Verification | int 0..2 | 0 | Character errors allowed in the code. |
| `verify.screenshot.minLines` | Verification | int 1..20 | 3 | Fewer lines than this counts as unreadable. |
| `verify.attempt.keepDays` | Verification | int 1..365 | 30 | Attempt rows deleted after this. |
| `verify.sweep.intervalMinutes` | Verification | int 1..60 | 5 | Sweep job tick. |
| `verify.help.renameSteps` | Verification | localized text | empty (resx default) | Steps text per language. |
| `verify.help.screenshotSteps` | Verification | localized text | empty (resx default) | Steps text per language. |
| `ocr.exePath` | Verification | text | `tesseract` | Program to run. |
| `ocr.dataPath` | Verification | text | empty | Language data folder. |
| `ocr.languages` | Verification | text | `eng+ara` | Languages to read. |
| `ocr.maxParallel` | Verification | int 1..4 | 1 | Reads at the same time. |
| `ocr.maxQueue` | Verification | int 0..20 | 4 | Waiting reads before "busy". |
| `ocr.timeoutSeconds` | Verification | int 3..120 | 20 | Time limit for one read. |
| `ocr.maxPixels` | Verification | int 1,000,000..50,000,000 | 12,000,000 | Largest decoded image. |
| `ocr.maxEdgePx` | Verification | int 600..4000 | 1800 | Long side after scaling. |
| `privacy.removal.reviewTargetDays` | Privacy requests | int 1..90 | 7 | Days promised on the status page. |
| `privacy.removal.contactKeepDays` | Privacy requests | int 0..365 | 90 | Contact and address deleted this long after a decision (0: at once). |
| `privacy.removal.receiptKeepDays` | Privacy requests | int 30..3650 | 365 | Request row deleted this long after a decision. |
| `privacy.status.perIpPerMinute` | Privacy requests | int 1..600 | 20 | Status page limit per address. |
| `privacy.myData.clearEnabled` | Privacy requests | bool | on | Show Clear buttons on `/account/privacy`. |
| `privacy.contactText` | Privacy requests | localized text | empty | Contact line shown on the privacy page. |
| `i18n.numberStyles` | Languages | JSON per language | `ar`: latin, ".", ",", "-" | Digits, separators and sign per language. |
| `i18n.audit.sameAsEnglishOk` | Languages | text list | `Brand.`, `Num.`, `Lang.` | Key prefixes allowed to equal the default text. |
| `i18n.audit.cacheMinutes` | Languages | int 0..120 | 10 | Audit cache. |
| `i18n.audit.inQueue` | Languages | bool | on | Feed the queue. |
| Existing, unchanged | Verification (moved) | | | `ClaimsEnabled`, `ClaimContactGovernorId`, `ClaimScreenshotMaxKb`, `ClaimMaxOpenPerAccount`, `ClaimScreenshotKeepDays`, `ClaimNoticeDays`. |

New admin pages: Alliance colours, Languages (menu in 4.1); the Verification page replaces Claims; the Redeem pages are split. Every POST has `[ValidateAntiForgeryToken]` and the `[Audit(...)]` filter (`admin.queue-snooze`, `verification.review`, `verification.grant`, `verification.revoke`, `privacy.removal-decide`, `language.save`, `redeem.limits-save`, `redeem.proxy-settings-save`).

---

## 9. Access and privacy

| Item | Rule |
|---|---|
| Admin pages | Owner login only, as now. The queue and badge render only inside admin. |
| Feature keys | `account.verify` (audience `signed-in`, not previewable) gates `/account/verify`; `account.privacy` (`signed-in`) gates `/account/privacy`. Both are registered in S1's feature catalog. `/privacy` and `/privacy/removal/{token}` stay open to everyone, always on (they are the removal path). |
| Signed-out visitors | `/privacy` and the removal pages work. Verify and My data send to sign-in. |
| Preview | Not previewable (they act on an account). |
| Opt-out (M3) | The queue lists counts only, no player names. The review page shows the player's name only from the stored copy, via `IPlayerPrivacy` (an opted-out player's name is hidden; the owner still sees the ID). The rename check reads an opted-out player's name once, keeps nothing, and the S1 filter in the refresh path still stops the save. |
| Sensitive data | Screenshots can show a name, ID, kingdom and chat. They are read in memory, deleted right after (default), and saved only for review for the time the owner sets. No text read from an image is stored. They are never served to anyone but the owner (`GET /admin/claims/{id}/screenshot` pattern, owner policy, `Cache-Control: no-store`). |
| Codes | Random, single use, bound to user, governor and attempt, short life. Logged by attempt id only; the code is never written to the request log or audit text. |
| Receipts | The token is a capability: random, only its hash is stored, shown once, status page is `noindex`, no referrer, same 404 for unknown and malformed. |
| Privacy page | Generated from the catalog, so the list cannot hide a store. It contains no secrets and no per-user data when signed out. |
| Repo | No keys, no tessdata, no secrets in the repository. The OCR program path and data folder are admin settings. |

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down during a check | Result `api-down`; code stays valid; message tells the time it is valid until; the check is not blamed on the user's count beyond the counter. No retry storm: automatic checks stop after `maxChecks`. |
| Data not fresh yet after the rename | `not-fresh`; try again in `pollSeconds`; the follow-up call is free when the first queued an update. |
| Name too long for the code | The code is short and may go anywhere in the name. If the game refuses, the user switches to the screenshot card. |
| Two accounts verify the same ID by rename | The second goes through the claim path; if the holder is verified, `claimOverVerified` decides (default: owner queue). |
| Player renames back before we read | The name no longer has the code; `name-missing`. They try again. |
| Name contains the code by chance | A 4-character code from a 31-character alphabet appears by accident with probability about 1 in 900,000 per position; the code is also issued per attempt, so a stale name cannot match a new code. |
| Screenshot edited | Mode `auto` only for a free ID; contested claims always reach the owner. A verified holder keeps protection from automatic claims (`claimOverVerified`). |
| OCR engine missing, crashes or times out | `Available` false or the read fails: the upload becomes a review item (images saved for `reviewKeepHours`). The process is killed at the timeout; a crash never takes the site down (child process). |
| Many uploads at once | More than `ocr.maxQueue` waiting get "busy". |
| App restarts mid-attempt | Attempts live in the database; images were never on disk; the sweep removes expired rows. |
| Linked ID changes during an attempt | Attempt `cancelled`. |
| Verified user unlinks | S1 revokes verification; open attempts cancelled by the sweep. |
| Queue source slow or failing | One Info item "Could not check {group}"; the page still loads in about the timeout. |
| Snoozed item grows | Reappears when the count exceeds the count at snooze. |
| Quota verdict unavailable (S2) | The quota source returns no item; the planner page shows why. |
| Language enabled without resx | Languages page shows red; pages fall back to the default language (existing behaviour). |
| Setting for number style malformed | The catalog rejects it on save; at runtime a bad value falls back to the culture's own format and logs once. |
| Removal receipt link lost | The requester files again; the owner sees both and accepts either (the existing accept closes every pending request for that ID). |
| Token guessing | 256-bit token, hashed lookup, per-address rate limit; the status page reveals no personal data. |
| Admin splits: a post lands on the wrong page after the refactor | Each action redirects to the page that owns it; a test posts each form and checks the redirect target. |

---

## 11. Acceptance checks and test plan

### Acceptance

**K1 and K2**
- With 1 open claim, 1 pending removal and 1 pending code, `/admin` lists three items with counts and ages, Bad before Warn, and no Claims or Codes tile.
- A source that throws shows "Could not check {group}" and the other items still show.
- Snoozing hides an item; it comes back when the count rises or the time ends.
- The header badge shows the Warn and Bad count and hides at zero.
- The menu has every section in 4.1 that exists at that PR; no category is drawn empty; each href returns 200 for the owner; labels exist in English and Arabic.
- `/admin/alliance-accents` lists colours and opens the existing page; `/admin/style` is in the menu.
- Find a page filters by the current language and Enter opens the first match.

**K3**
- Each of the four redeem pages renders; every old POST works at its new URL and redirects to its own page.
- Saving Limits does not change proxy settings, and saving proxy settings does not change Limits.
- Overview tiles link to the new pages.

**M1**
- Start returns the same open attempt on a second press; a code expires after `ttlMinutes`.
- A name containing the code passes: the user becomes Verified with method `rename-code` and Me shows it at once.
- `name-missing`, `not-fresh`, `api-down`, `not-found` show their own text; none grants.
- After `maxChecks` the attempt is used up.
- A rename pass on a held ID follows `claimOverVerified` (queue, auto, refuse) and `autoApproveClaims`.
- A screenshot with the ID and code (fake reader) on a free ID grants in `auto` and leaves no row in `verification_images`; with `keepMinutesAfterRead` 10 it leaves rows with `delete_after_utc` ten minutes ahead.
- Unreadable or contested uploads become `review`, with images deleted at the review keep time, by the sweep, even if the owner never opens a page.
- A forged-type file (wrong first bytes) and an oversize pixel count are refused before decoding.
- Old claim screenshots are pruned by the job without opening the Claims page.
- No call reads `online`, `last_active_at` or `last_login`.

**M2**
- Every table is classified; adding a table without a descriptor fails the build; so does a new cookie or browser key.
- `/privacy` shows all groups with retention text taken from the settings; changing `RequestLogRetentionDays` changes the text.
- `/account/privacy` shows counts and Clear removes recents, nav marks and refresh history for the user only.
- A removal request shows a private link once; the status page shows pending, then accepted with the deleted counts or rejected with the note; an unknown token gives 404; contact and address are removed after `contactKeepDays`.

**I1**
- In Arabic, a count printed with `ToString("N0")`, a compact number and a script-formatted number all use the same separators and digits, on a Windows and a Linux host.
- `#4`, `-5%` and `07:33 UTC` keep their order in an RTL page.
- A resx value that is blank, has different placeholders or an incomplete plural group is reported; an English-identical value is Info only unless allowed.
- Enabling a third language adds a column without code changes.

### Test plan

| Layer | Tests |
|---|---|
| Unit | Queue severity rules and snooze logic (pure functions); `ScreenshotMatcher` (digit normalisation incl. Arabic-Indic, code, name similarity, mismatch); code generator alphabet and length; rename normalisation (NFKC, separators, case); `NumberStyles.For` formats; `PrivacyCatalog` retention resolver; `LocalizationAudit` problem rules (placeholders, plural, same-as-default). |
| Integration (SiteFactory, real MySQL, fake `IScreenshotReader`, fake MightPulse client) | Overview with seeded rows; snooze; header badge; each redeem page and each POST; verification start/check/pass/fail paths; claim paths with the three `claimOverVerified` values; screenshot paths and image deletion; sweep job; privacy page and account privacy; removal receipt end to end including `cleared_json`; languages page with a seeded missing text. |
| Architecture / source scans | `AdminNavigationTests` (unique ids, labels in each resx, hrefs routable, no empty category drawn, no `?tab=`); `PrivacyCatalogTests` (tables, cookies, browser keys); `PlayerNameHelperTests` (no raw nickname in views); resx health for every `SharedResource.*.resx`; `NoRawNumberFormatTests` is not added (the middleware makes it unnecessary). |
| Journeys | Owner: open Overview, snooze, follow a button; Redeem tabs; menu on a 375 px phone with no horizontal page overflow. Member: link, get code, (fake game data) rename, become Verified. Visitor: file a removal request, open the status link. Arabic: privacy page and verify page in RTL. |
| Existing tests to change | `AdminNavigationTests` (the 29 count), `AdminGiftRedeem*` tests and journeys (routes and markers), `AttentionRules` tests (Claims and Codes tiles only when the queue is off), `PrivacyPagesRedesignTests` (static list gone), removal tests (the receipt), the data-reset classification test. |

All timing-sensitive tests use the existing non-parallel `TimingSensitive` collection. Test runs follow the repo's rule: `--artifacts-path .testbuild`, two threads.

---

## 12. Delivery: ordered PRs

One PR per feature; the Codex review loop on each; the owner merges.

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
| S8-a | **K2 admin menu**: final categories and entries, Alliance colours list page, style guide entry, Find a page, test rewrite | S | none | none |
| S8-b | **K3 redeem split**: four controllers, partials, forms, tile links, tests | M | none (do before S8-c: both touch Overview tile links) | none |
| S8-c | **K1 queue**: sources interface and service, claims, privacy, codes, sources, redeem sources, snoozes, card, badge. Later sources are added by their owners: schedule (S2 `IScheduleMappingQueue`), quota (S2 verdict), review (S8-d), language (S8-f) | M | S8-a, S8-b | `admin_queue_snoozes` |
| S8-d | **M1 verification**: attempts, images, claim columns, services, OCR reader, pages, admin Verification page, Users buttons, sweep job, quota consumer, queue source | L | S8-c; S1 PR 1 (`IGovernorVerification`) and PR 2 (Me, ladder); S2 settings and quota consumer interfaces | `verification_attempts`, `verification_images`, claim columns (stacked on S8-c) |
| S8-e | **M2 privacy**: catalog, tests, `/privacy`, `/account/privacy`, receipts and status page, admin note and counts, retention job | M | S8-d; S1 PR 7 (`IOptOutService`); S3 descriptors are added by S3's PRs | `removal_receipts` (stacked on S8-d) |
| S8-f | **I1 languages**: number styles middleware and JS, bidi helpers and CSS, audit and sources, Languages page, resx health tests, queue source | M | S2 settings mechanism; S8-c for the queue source (optional) | none |

Merge order: S8-a, S8-b in parallel; S8-c; S8-d; S8-e; S8-f any time after S2's settings PR. S3, S6 and S7 PRs that add stores add one `StoreDescriptor` each and register an `IPrivacyStore` and, for stored text, an `ILocalizedTextSource`.

---

## 13. Owner check

None. Every call above (code length, time limits, thresholds, default modes) is an admin setting. One fact the code cannot show: the game's name-length limit and the cost of a rename. Both paths (rename and screenshot) are first class and each can be switched off, so the owner can turn off the rename path if renaming costs players too much.

## Interfaces this spec expects from siblings

| From | Interface | Used for |
|---|---|---|
| S1 | `IGovernorVerification.GrantAsync(userId, governorId, method, sourceClaimId?)` as an **idempotent upsert** (a later call replaces the method), `RevokeAsync`, `IsVerifiedAsync`; events `GovernorVerified`, `GovernorVerificationRevoked` | M1 grant, Users buttons |
| S1 | `IOptOutService.RequestAsync(...)` returning `RemovalReceipt(RequestId, Token)`, `UndoAsync`; `PlayerOptedOut` | M2 receipts and the opt-out block |
| S1 | `IMeAccessor`, `RateKeys.For`, ladder partial `K/_VerificationLadder` (step 2 links to `/account/verify`), feature keys `account.verify`, `account.privacy` | pages, limits |
| S2 | `ISettings`, `SettingDef` catalog; `IQuotaConsumer`; `IQuotaPlanner.BuildAsync(null, ct)` (exists); verdict and percent read from its `QuotaPlan`; `IScheduleMappingQueue.CountUnmappedAsync`; admin pages Quota planner, All settings, Schedule mapping, Game data | queue, menu, settings |
| S3 | Admin Changelog page (`changelog`); stores `user_recent_search`, `user_nav_seen`, cookie `kc_seen`, key `kc.recents.v1` (descriptors added by S3's PRs); `ILocalizedTextSource` for changelog texts | menu, privacy, languages |
| S4, S6, S7 | Their stores and admin pages: `StoreDescriptor` plus `IPrivacyStore`, `ILocalizedTextSource` for templates and names, menu lines under the categories in 4.1 (S6 owns the Notifications entries) | privacy, languages, menu |
| S5 | None required (no admin page; its settings group appears on All settings) | menu |
