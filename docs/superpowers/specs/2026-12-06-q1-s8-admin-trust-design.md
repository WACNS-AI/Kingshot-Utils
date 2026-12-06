# Q1 S8: admin "Needs you", admin restructure, redeem split, faster verification, privacy page, Arabic polish (2026-12-06)

**Status:** Draft for review
**Roadmap IDs:** K1, K2, K3, M1, M2, I1
**Overhaul plan sections:** §5 (admin restructure), §4.18 (Account: verification entry), §4.22 (privacy and site pages), §4.12 (the redeem admin split), §6 (settings), §9 decision 3 (screenshot reading)
**Depends on:**
- `2026-12-06-q1-s1-me-and-access-design.md`: `IGovernorVerification`, `IOptOutService`, `IPlayerPrivacy`, `IMeAccessor` (incl. `IsStrong`, setting `me.officer_methods`), the verification ladder partial, the Eligibility admin page. (S8-d does not need `RateKeys.For`: its caps count the user's own attempt rows.)
- `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: the settings catalog (`SettingDef`, `ISettings`), `IQuotaConsumer`, the quota verdict, `IScheduleMappingQueue`, the four new admin pages.
- `2026-12-06-q1-s3-navigation-search-changelog-design.md`: the Changelog admin page, stores `user_recent_search`, `user_nav_seen`, cookie `kc_seen`, local key `kc.recents.v1`.
- Siblings that add admin pages or stores and register with this spec: S4 (My targets store), S5 (`2026-12-06-q1-s5-kvk-design.md`), S6 (notifications), S7 (sign-ups, redeem registrations). S4, S6 and S7 are referenced by spec name only.

---

> **Changed by the design critique fix plan** (`2026-12-06-design-critique-fix-plan.md`): (1) **S8-a** splits the overloaded "Site & security" category into **Monitoring** (Status, Traffic, Errors, Logs, Site log, Audit) and **Settings** (Settings, All settings, Controls, Password, Blocking, Languages, Style guide); "Data sources" is renamed **Data and history** (History stays there); the `plans` section is labelled **Plans and tiers** (fix plan §2.11). Size unchanged. (2) **S8-f** runs the fix plan's Arabic layout journey (`ArabicLayoutJourney`) on every route in `RouteCatalog`, adds the R1, R2 and R6 checks to its bidi source scan, and lists the reusable Arabic rule set R1 to R10 on the Languages page; DC-2 (ship-now) has already fixed what users see and added the CSS lint `ArabicCssRulesTests` (fix plan §4.3, §4.4). (3) The privacy catalog (S8-e) lists the fix plan's cookie `kc_last` (Cookie, group browser, retention `nav.recall_days`, user-clearable on `/appearance`).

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
| D5 | Rename-code check is the strong proof (the name is read from game data). The screenshot path is the fallback. A screenshot can be edited, so a screenshot pass auto-grants only for an ID nobody else holds, and the grant has method `screenshot`, which S1 does not count as strong: it does not make the player an officer, and it does not allow an instant opt-out (S1 `me.officer_methods`, `privacy.auto_accept_methods`). A contested claim always goes to the owner, with the OCR result as help. |
| D6 | Screenshots are read in memory, never written to disk. They are written to the database only when a human must look (review, contested claim) or when the owner sets a non-zero keep time. |
| D9 | The OCR program ships **inside the site's Docker image** (the live site is a container on an arm64 Oracle Ampere A1 server; a program installed on the host is not visible to it). Its path is deploy configuration, not a web setting. |
| D7 | The privacy page is generated from a catalog (`PrivacyCatalog`). A test fails when a table, cookie or browser key exists that the catalog does not list. |
| D8 | Number style per language is an admin setting applied once, by cloning the request culture, so all existing `ToString("N0")` calls become consistent without editing them. |

---

## 4. Design: pages and components

### 4.1 K2: the final admin menu

Two levels as today (category row, section row). Section `id` is the nav id; label key is `Admin.Tab.<Id>`; category label key is `Admin.Cat.<Id>`. "Added by" says which PR puts the line in. Sections marked * are added by the named sibling PR; S8-a only reserves the category.

| Category | Section (id, href) | Added by |
|---|---|---|
| **Overview** | Overview (`overview`, `/admin`) | existing |
| **Monitoring** (new, fix plan §2.11) | Status (`status`, `/admin/status`) | existing (moved) |
| | Traffic, Errors, Logs, Site log, Audit | existing (moved from Site & security) |
| **Community** | Events (`events`, `/admin/events`) | existing |
| | Event types (`eventtypes`, `/admin/event-types`) | existing |
| | Schedule mapping (`schedulemapping`, `/admin/schedule-mapping`) | S2 |
| | Bear Hunt (`bearhunt`, `/admin/bear-hunt`) | existing |
| | Alliance colours (`allianceaccents`, `/admin/alliances`) | S8-a (new list page; the path is the parent of the existing `/admin/alliances/{kid}/{tag}/accent`, so `AdminSectionLocator` marks both) |
| | Changelog (`changelog`, `/admin/changelog`) | S3 |
| | Targets and feeds (`targetsfeeds`, `/admin/targets-feeds`; setting groups `targets`, `changes`, `boards` and the tracked-set status) | S4 |
| | Lineup weights, Announcements | later (S7 and Q2); not reserved as ids |
| **Gift codes** | Codes (`giftcodes`, `/admin/gift-codes`) | existing |
| | Redeem (`giftredeem`, `/admin/gift-redeem`) with in-page tabs Queue, Proxies, Exits, Limits | S8-b |
| **Members & access** | Users (`users`) | existing (S8-d adds the verification column and buttons) |
| | Verification (`claims`, `/admin/claims`, label changes from "Claims") | S8-d |
| | Feature access (`access`) | existing (S1 extends) |
| | Eligibility (`eligibility`, `/admin/eligibility`) | S1 |
| | Plans and tiers (`plans`; label changed, fix plan §2.11), Sign-in providers (`providers`) | existing |
| | Privacy requests (`removals`, `/admin/removals`, label changes from "Removals") | S8-e |
| **Game data** (new) | Tables (`gamedata`, `/admin/game-data`) | S2 |
| **Notifications** (new) | Channels (`notifications`, `/admin/notifications`) | S6-1 (S8-a only creates the category) |
| | Web push (`notifypush`, `/admin/notifications/push`) | S6-4 |
| | Alert types (`notifytypes`, `/admin/notifications/types`) | S6-1 |
| | Templates (`notifytemplates`, `/admin/notifications/templates`) | S6-1 |
| | Alliance channels (`notifytargets`, `/admin/notifications/targets`) | S6-5 |
| | Send log (`notifylog`, `/admin/notifications/log`) | S6-1 |
| | Calendar feeds (`notifycalendar`, `/admin/notifications/calendar`) | S6-7 |
| **Data and history** (was "Data sources", fix plan §2.11) | Key accounts, Keys, Usage, Crawler, Data, Data reset, History | existing (History gains S2's Insights group and S4's "Intel" section; no new page) |
| | Quota planner (`quota`, `/admin/quota`) | S2 |
| **Settings** (was "Site & security", fix plan §2.11) | Settings (`settings`), Controls, Password, Blocking | existing (Traffic, Audit, Errors, Logs and Site log moved to Monitoring) |
| | All settings (`settingsall`, `/admin/settings/all`) | S2 |
| | Languages (`languages`, `/admin/languages`) | S8-f |
| | Style guide (`style`, `/admin/style`) | S8-a (menu entry only) |

S5 (`2026-12-06-q1-s5-kvk-design.md`) adds no admin page; its "KvK" settings group shows on All settings and in the S2 quota panel. S7 adds no page either: its groups are sections of existing pages (Schedule mapping "Pages", Settings "Navigation" for the strip, Events settings, Gift redeem "Page", Bear Hunt "Officer views") and the waitlist table on the admin event page. S1's Feature access and Plans pages are extended in place. Every admin page any Q1 spec adds is in the table above (cross-checked against all eight specs; the canonical list is in `2026-12-06-q1-index.md`).

**Alliance colours page** (`/admin/alliances`, owner policy). New list page in front of the existing per-alliance page. A table of rows in `alliance_accent` (kingdom, tag, colour swatch, updated), 50 per page by the existing `AdminListPageSize`, and a form "Kingdom number" + "Tag" + "Open". Open goes to the existing page; if the alliance is not in the search index the page says "That alliance is not in the search index yet, so it cannot be coloured." Needs `AllianceAccentStore.ListAsync(PageRequest)`. Empty: "No alliance has a colour yet."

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
| `removals.pending` | "1 privacy request is waiting. Oldest: 9 days (target 7)." | Open |
| `codes.pending` | "4 gift codes wait for approval." | Approve |
| `sources.failing` | "Gift code source 'Example' has failed for 31 hours." / "MightPulse API: 62% of calls failed in the last hour." | Open |
| `redeem.failed` | "14 redeems failed in the last 24 hours (35%)." | Open |
| `schedule.unmapped` | "5 game events have no mapping." | Map them |
| `i18n.missing.ar` | "27 texts are missing in Arabic." | Fill in |
| `quota.tight` / `quota.over` | "API plan is at 91% of daily capacity." | Open planner |

Header: "Needs you (7)". Footer: "2 snoozed. Show." (a fold). Phone: each row stacks (title, then meta line, then full-width buttons at least 44 px high).

**Severity.** Bad (red), Warn (amber), Info (blue). Sorting: Bad, Warn, Info; inside a level, oldest first.

**Snooze.** The menu offers each value of `admin.queue.snooze_hours` (default "24 hours", "7 days"). A snoozed item is hidden until the time passes **or** its count grows above the count at snooze time. Stored in `admin_queue_snoozes`. Audited as `admin.queue-snooze`.

**States.**

| State | Text |
|---|---|
| Loading | Rendered with the page; no spinner. Sources run in parallel with a per-source timeout. |
| Empty | "Nothing needs you. Checked at 14:02 UTC." (the existing `Admin.Overview.Nothing` text is reused when the health tiles are also clear) |
| A source failed or timed out | One Info row: "Could not check {group}. [Try again]". The rest still show. |
| Queue off (`admin.queue.enabled` false) | The card is not drawn and the old Claims and Codes tiles come back. |

**Header badge.** `_AdminLayout` shows a pill "7" next to the menu when `admin.queue.header_badge` is on and at least one Bad or Warn item exists. It uses the 30 second cached result, so it adds no query to most requests.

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
2. Button "Check now". The page runs up to `verify.rename.max_checks` checks, one every `verify.rename.poll_seconds` (script; without script the button is manual). The status line says "Checking… (2 of 6). Game data can take a minute or two to show the new name."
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

**Screenshot flow.** Same page, second card. Steps (editable): "Open your governor profile in the game. Type your code in any chat or mail box. Upload up to two screenshots: one showing your governor ID and name, one showing the code. One screenshot is fine if it shows all three." Form: file inputs (PNG, JPEG, WEBP, checked by their first bytes with `ClaimScreenshot.ContentTypeOf`), size limit `verify.screenshot.max_kb`. Result states: "Read and verified", "We could not read it clearly; the owner will look (kept for {n} hours, then deleted)", "The ID on the picture is not your ID.", "We could not find the code.", "Busy, try again in a minute", "Screenshot reading is off."

Wording shown near the upload: "We read the picture on our server. Unless the owner has to look at it, we delete it right after reading." The page also says: "A screenshot verifies you for most things. Officer tools need the quick rename check." Reason: D5.

### 4.5 M1: admin Verification page (`/admin/claims`, label "Verification")

Sections: **Needs a look** (verification attempts with status `review` and contested claims; each with the image, the OCR flags "ID found / code found / name close", Approve and Reject with a note), **Open claims** (existing list; each now shows the auto result badge when a rename or OCR check ran), **Decided** (existing), **Settings** (the existing claim settings plus the `verify.*` group embedded from the S2 settings page).

Admin Users page: a "Verification" column ("Verified by rename-code on 2026-12-01", "Linked", "None") and two owner buttons, "Mark verified" (needs a reason) and "Remove verification". They call `IGovernorVerification.GrantAsync(..., method: "owner")` and `RevokeAsync(..., reason: "owner")`. Audited `verification.grant` and `verification.revoke` (names from S1); the owner's reason is written into the audit entry text (the verification row has no reason column).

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

**Removal receipt.** After the request is filed, the POST response itself (not a redirect, so the token never travels in a `Location` header or query string; `Cache-Control: no-store`) shows once: "Request received. Keep this private link: `/privacy/removal/{token}`. Anyone with the link can see the status." (also a Copy button). The status page `/privacy/removal/{token}`:

| Status | Text |
|---|---|
| pending | "Received on {date}. The owner reviews requests within {privacy.removal.review_target_days} days." |
| accepted | "Done on {date}. Your player is not shown and not saved any more. Deleted: {list with counts}." |
| rejected | "Not accepted on {date}. {decision note}" |
| unknown token | A plain 404 page (same text for malformed and unknown tokens). |

The page shows no name, only the dates, the status, the owner's note and the deleted counts. It sends `noindex`, `Referrer-Policy: no-referrer` and `Cache-Control: no-store`.

**Token in logs.** `Traffic/RequestLog.cs` writes the raw path to `request_log` (only query strings are redacted today). S8-e adds a short list of secret path prefixes to `RequestLog` (`/privacy/removal/`) and the same rule to the error log's path field: the part after the prefix is stored as `***`. Without it, every status visit would leave the capability in the logs for `RequestLogRetentionDays`.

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

- One setting `i18n.number_styles` (section 8) holds per language: digits, decimal separator, group separator, negative sign. **Q1 ships `latin` digits only.** `native` would reach only the display helpers, while the ~60 raw `ToString("N0")` calls would stay Latin, so a page would mix digit shapes. The option is listed as "later" in the editor and rejected on save. Default for `ar`: Latin digits, "." and ",", "-" (today's behaviour, now applied everywhere). Languages without an entry use the .NET culture as it is.
- `NumberStyleMiddleware` runs right after request localization. It sets `CultureInfo.CurrentCulture` to a cached clone of the request culture with that style (cache key: culture name + settings instance). All existing `ToString("N0")`, `"P0"` calls then print the same way without edits. `DisplayFormat()` reads the same style, so there is a single source.
- When `native` digits come later, they apply only to display numbers (`<data class="num">` content and the script formatter), never to IDs, codes, inputs or URLs, and only after every raw format call goes through the helpers.
- `core.js` reads `<html data-num-digits data-num-decimal data-num-group>` instead of the fixed `numberingSystem: "latn"`.
- CSS: `.num, data.num { direction: ltr; unicode-bidi: isolate; }` so `#4`, `-5%`, `+3` and `07:33 UTC` never flip. The rank helper keeps its text.
- New helper `Html.PlayerName(name)` renders `<bdi dir="auto">`; `Html.AllianceTag(tag)` renders `<bdi dir="ltr">[TAG]</bdi>`. A source-scan test fails when a `.cshtml` prints a raw `NickName`/`Nickname`/`AllianceTag` property outside these helpers (allow list file for exceptions).
- Plural categories (`Plural.Category`) get a rule table per language code instead of an `ar` special case: Arabic keeps its rules; languages not in the table use "One/Other". A test checks that each resx has the five suffixes only for keys that use them.

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is 0051). Each migration is a separate file.

### 5.1 `0060_admin_queue_snoozes.sql` (S8-c)

```sql
CREATE TABLE admin_queue_snoozes (
    item_key VARCHAR(80) NOT NULL PRIMARY KEY,
    until_utc DATETIME(6) NOT NULL,
    count_at_snooze INT NOT NULL,
    snoozed_by VARCHAR(60) NULL,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- The redeem queue source reads one time window; without this it scans every redemption ever made.
CREATE INDEX ix_gift_code_redemptions_updated ON gift_code_redemptions (updated_utc, status);
```

Retention: expired rows deleted by the daily maintenance job. Classified in `DataGroups.Kept` (site setup).

### 5.2 `0065_verification_attempts.sql` (S8-d; both tables and the claim columns)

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

Retention: images by `delete_after_utc`; attempts deleted `verify.attempt.keep_days` (30) after their last change. Both tables are in `DataGroups.Kept` (members) and listed in the privacy catalog.

### 5.3 `0070_removal_receipts.sql` (S8-e)

```sql
-- receipt_hash, source and user_id are added earlier by S1-7 (0055_player_removals_self_service.sql),
-- because S1's IOptOutService.RequestAsync already returns the receipt token.
ALTER TABLE player_removal_requests
    ADD COLUMN decision_note VARCHAR(300) NULL,
    ADD COLUMN cleared_json JSON NULL;                       -- {"search_players":1,"stored_resources":2,...}
```

The token (generated by S1-7) is 32 random bytes, base64url, shown once; only its SHA-256 is stored. After a decision, `contact` and `ip` are set to NULL after `privacy.removal.contact_keep_days`; the row itself is deleted `privacy.removal.receipt_keep_days` after the decision (the `player_removals` list entry stays, because it is what honours the opt-out). Backfill: none (old rows have no token).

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
    string Group,                    // claims | privacy | codes | sources | redeem | schedule | language | quota | notifications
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

1. Runs all registered sources in parallel, each with a timeout `admin.queue.source_timeout_ms`. A source that throws or times out yields one Info item `queue.check-failed.<group>`.
2. Removes snoozed items (`until_utc > now` and `Count <= count_at_snooze`).
3. Sorts by severity then oldest.
4. Caches the result `admin.queue.cache_seconds` in memory. It is dropped on `RemovalRequested` (exists), `VerificationNeedsReview`, `VerificationAttemptPassed`, `VerificationAttemptFailed`, `ClaimFiled`, `GiftCodePublished` (exists), S6's `NotificationDeliveryFailed`, and on a snooze. Other nodes see changes within the cache time.

Sources built in S8-c (queries use existing indexes, capped counts like `AdminOverviewStore.CountCap`):

| Source | Query | Severity rule (all thresholds are settings) |
|---|---|---|
| claims | `governor_claims WHERE status='open'` (count, min created) | Warn at any; Bad when oldest older than `claim_bad_hours` (72) |
| verification review (S8-d) | `verification_attempts WHERE status='review'` | Warn; Bad over `review_warn_hours` x 2 |
| privacy | `player_removal_requests WHERE status='pending'` | Warn; Bad when oldest is older than `privacy.removal.review_target_days` (7), the same number the status page promises |
| codes | `gift_codes WHERE status='pending'` | Warn |
| sources | `GiftCodeSourceStore` rows `Failed` or `Unavailable` with `LastOkUtc` older than `source_stale_hours` (24); MightPulse API and website scraper: share of failed rows in `api_calls` for the last `api_fail_window_minutes` with at least `api_fail_min_calls` calls (website rows are those whose `error` starts with `site`) | Warn at or above `api_fail_percent` (50); Bad when every enabled source of a kind is failing |
| redeem | `gift_code_redemptions WHERE updated_utc >= window start` grouped by status (failed = `failed`, `rejected`), through the new index `ix_gift_code_redemptions_updated` (section 5.1); window `redeem_window_hours` | Warn at `redeem_fail_min` (10); Bad at `redeem_fail_percent` (30) of attempts in the window |
| schedule (S2) | `IScheduleMappingQueue.CountUnmappedAsync` | Warn |
| language (S8-f) | `ILocalizationAudit.CountProblemsAsync` per enabled culture, blank and missing only | Info up to `i18n_warn_count` (20), Warn above |
| quota (S2) | `IQuotaPlanner.BuildAsync(null, ct)` (S2 real method; cached facts plus the queue cache, so it runs at most once per cache period) | Warn on Tight, Bad on Over |
| notifications (S6) | `INotifyHealth.BrokenTargetsAsync` (targets whose last `notify.health.target_failures` deliveries failed permanently) | Warn |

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

**Code.** `RandomNumberGenerator.GetString` over the same alphabet as claims (`GovernorClaimStore.CodeAlphabet`, today `private`; S8-d makes it `internal`; no 0, O, 1, I, L), length `verify.rename.code_length` (4). Four characters from 31 give 923,521 values; with the per-attempt limits that is enough, because a code only counts for one user, one governor, one attempt and `verify.rename.ttl_minutes`.

**Start.** Requires a signed-in user with a link (`IMeAccessor`, level at least Linked) and not already verified for that pair. Creates or returns the open `rename-code` attempt (one open attempt per user and method). Counts toward `verify.attempts_per_day`: the cap is the number of the user's own `verification_attempts` rows created in the last 24 hours (`ix_va_user` covers it), so it needs no rate-key helper and survives restarts and several nodes.

**Check algorithm** (`CheckRenameAsync`):

1. Load the attempt; it must belong to the user, be `open`, and not past `expires_utc` (else mark `expired`). The link must still be the same pair (else `cancelled`). `checks < verify.rename.max_checks`.
2. Rate: `verify.rename.checks_per_hour` per user, counted as the sum of `checks` on the user's attempts with `last_check_utc` in the last hour (same table, no limiter).
3. Read: inside `ApiCallSource.Use(ApiCallSource.Verify)` (new constant `"verify"`, so `api_calls` and the quota planner can count these calls; it is not a background source), call `IMightPulseRefresher.RefreshAsync(new PlayerResource(governorId, PlayerIdType.GovernorId), CallPriority.Interactive, userId, ct)`. This is a live read; `RefreshAsync` always sends `max_age=60` (the API minimum), so there is no setting for it. Only an Ok answer replaces the stored copy (existing rule, which already honours the opt-out list).
4. `checks++`, `last_check_utc`.
5. If Ok: the answer's governor id must equal the attempt's, and its uid must equal the known uid when we have one. Normalise both the name and the code: Unicode NFKC, remove spaces and common separators, upper-case. **Pass** when the normalised name contains the normalised code. Otherwise, if `Fresh` is false and `CachedAtUtc` is older than the attempt start: result `not-fresh`; else `name-missing`.
6. NotFound: `not-found`. Any other status: `api-down`. Neither consumes a check beyond the counter above.
7. **Pass**: in one transaction set the attempt `passed`, then:
   - **Own free ID** (nobody else holds it): `IGovernorVerification.GrantAsync(userId, governorId, method: "rename-code", sourceClaimId: null)`.
   - **Held by another account** (the user came through the claim flow, so `claim_id` is set; the claim row is created with `method='rename-code'`, no screenshot, and a normal 6-character claim code from `GovernorClaimStore.NewCode()`, because `governor_claims.code` is `CHAR(6) NOT NULL`): apply `verify.rename.claim_over_verified` when the holder is **strongly** verified (S1 `IsStrong`: method in `me.officer_methods`), else `verify.rename.auto_approve_claims`. A holder verified only by screenshot does not block a rename proof, because the rename proof is the stronger one. `auto` means `GovernorClaimStore.ApproveAsync(claimId, "auto: rename-code")` (moves the link; S1 revokes the old holder's verification) then `GrantAsync` with method `rename-code`. `queue` leaves the claim `open` with `auto_result='rename-code passed'` for the owner (the queue shows it as Warn). `refuse` rejects it.
   
   `GrantAsync` must be an idempotent upsert on `(user_id, governor_id)`: calling it after `ApproveAsync` changes the stored method from `claim` to `rename-code`. S1 §6.1a defines it exactly so.

**Screenshots** (`SubmitScreenshotsAsync`):

1. Gates: `verify.screenshot.mode` is not `off`, reader `Available`, per-user `verify.screenshot.per_day` (counted from the user's `screenshot` attempt rows in the last 24 hours), count at most `verify.screenshot.max_images`, each at most `verify.screenshot.max_kb`, type by first bytes, decoded pixel count at most `ocr.max_pixels` (read from the header with `SKCodec.Create(...).Info` before decoding, so a decompression bomb is refused). The submit action carries `[RequestDeadline(DeadlineKind.Long)]`: the public deadline (10 s by default) is shorter than two reads plus a wait for a free reader.
2. The images stay in memory. Each is read by `IScreenshotReader`.
3. `ScreenshotMatcher.Evaluate(lines, governorId, code, storedNickname)` is a pure function:
   - ID found: some digit run (after converting Arabic-Indic digits to Latin) equals the governor ID within `verify.screenshot.id_max_edits` (0).
   - A different 5-12 digit run that looks like an ID and is not ours, and ours is absent: `id-mismatch`.
   - Code found: after upper-casing and removing spaces, a line contains the code within `verify.screenshot.code_max_edits` (0).
   - Name score: best similarity (1 - edit distance / length) of any line to the stored nickname; used only when `verify.screenshot.require_name` is on (default off, Arabic names read poorly), threshold `verify.screenshot.name_min_similarity` (80).
   - Fewer than `verify.screenshot.min_lines` (3) lines read: `unreadable`.
4. Outcome:
   - Pass and the ID is free and mode is `auto`: grant (method `screenshot`), images dropped.
   - Pass but contested claim, or mode is `review`: attempt `review`; images saved with `delete_after_utc = now + reviewKeepHours`; event `VerificationNeedsReview`.
   - `unreadable`: attempt `review` (a human may read what the machine could not), same keep time.
   - `id-mismatch` or `code-missing` with enough text read: attempt `failed`; images dropped at once.
5. When the images are not saved, nothing about them exists after the request ends. If `verify.screenshot.keep_minutes_after_read` is above 0, they are saved with that delete time even on pass or fail.

**OCR engine.** `TesseractCliReader` runs the `tesseract` program as a child process. SkiaSharp (already a dependency, used for share cards) first decodes the upload, scales it so the long side is at most `ocr.max_edge_px`, converts it to grey and **re-encodes it as a fresh PNG**. Only that PNG goes to Tesseract, on standard input (`tesseract stdin stdout -l <langs> --psm <psm>`), and the text comes back on standard output. So no file touches the disk, and Tesseract's own image parsers never see the user's bytes. Arguments go through `ProcessStartInfo.ArgumentList`, never a built string. Concurrency: at most `ocr.max_parallel` (1) reads at once. A request waits at most `ocr.max_wait_seconds` (30) for a free reader. More than `ocr.max_queue` waiting get "busy". A read longer than `ocr.timeout_seconds` is killed (whole process tree). On save, the catalog checks `ocr.timeout_seconds x verify.screenshot.max_images + ocr.max_wait_seconds` is at most `RequestDeadlineLongSeconds - 10`. `Available` is false when the program or the language data is missing (checked once at start and on the admin page with `tesseract --list-langs`). Then the admin page shows "Screenshot reading: not installed" and every upload goes to `review`.

**Where Tesseract comes from (D9).** The live site is the Docker image built by `.github/workflows/image.yml` from `Dockerfile`, for `linux/arm64` (the Oracle Ampere A1 server) and `linux/amd64`. Today the final stage has no `RUN` step, so arm64 needs no emulation. S8-g changes three things:
- `Dockerfile` final stage, before `USER $APP_UID`: `RUN apt-get update && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-eng tesseract-ocr-ara && rm -rf /var/lib/apt/lists/*`, and `ENV OMP_THREAD_LIMIT=1` (Tesseract would otherwise use every core of the 2-OCPU server).
- `image.yml` adds `docker/setup-qemu-action@v3` before buildx, because that `RUN` now executes for arm64. The GitHub Actions layer cache keeps it to the first build after a base-image change.
- The image grows by about 30 to 40 MB. Memory per read at 1800 px is well under 200 MB, inside the app's `mem_limit: 3g`.

Nothing is installed on the host and nothing is committed except those lines. The language data comes from the distribution packages (`tessdata_fast` models); `Ocr:DataPath` empty means the package default.

**Deploy configuration, not web settings.** The program path and data folder are `Ocr:ExePath` (default `tesseract`) and `Ocr:DataPath` (default empty) in `appsettings.json` and environment variables. A web setting that names a program to run would let a stolen owner session run anything in the container. The admin Verification page shows both values read-only, with the detected version and languages. `ocr.languages` and `ocr.psm` stay web settings. `ocr.languages` must match `^[a-z_]{3,}(\+[a-z_]{3,})*$` and name only installed languages.

**Sweep.** `VerificationSweepJob` (name `verification-sweep`, added to `JobNames`, leader only, every `verify.sweep.interval_minutes`): deletes images past `delete_after_utc`, marks open attempts past `expires_utc` as `expired`, deletes attempts older than `verify.attempt.keep_days`, and prunes claim screenshots older than `ClaimScreenshotKeepDays` (today this runs only when the owner opens the Claims page). It logs the counts. It never calls the API.

**Review decisions** (`DecideReviewAsync`): approve grants (and approves the linked claim when there is one), reject marks `failed` with the owner's note; images are deleted in both cases. Audited `verification.review`.

**Domain events (new):** `VerificationNeedsReview(AttemptId)`, `VerificationAttemptPassed(UserId, GovernorId, Method)`, `VerificationAttemptFailed(UserId, GovernorId, Reason)`, and `ClaimFiled(ClaimId, UserId, GovernorId)` (raised by `GovernorClaimStore` when a claim is filed, S8-d). Handler: `NeedsYouCache` (drops the queue cache). S6 lists all four as ignored events (no notification); the user's notice comes from S1's `GovernorVerified`, which `GrantAsync` still raises, and claim answers from S6's `ClaimDecided`.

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
| activity | `watchlist` (S4 keeps the table as the owner's Featured list; its descriptor is "not personal" from S4-h), S4's `user_targets`, `user_target_groups`, `target_alerts`, S5's `kvk_dossier_refreshes`, `gift_code_players`, `gift_code_redemptions`, `event_signups`, `bear_hunt_entries`, `refresh_log`, `user_recent_search` (S3), `user_nav_seen` (S3), notification tokens and webhooks (S6), sign-up and redeem registration data (S7) |
| players | `stored_resources`, `search_players`, `search_alliances`, `player_snapshots`, `alliance_snapshots`, `alliance_roster_days`, `kingdom_snapshots`, `kvk_matchups`, `player_removals`, `player_removal_requests` |
| logs | `request_log`, `site_requests`, `error_log`, `app_log`, `audit_log`, `api_calls`, `login_failures`, `ip_blocks` (with the retention settings that exist: `RequestLogRetentionDays`, `SiteRequestLogRetentionDays`, `ErrorLogRetentionDays`, `AppLogRetentionDays`, `AuditLogRetentionDays`, `ApiCallLogRetentionDays`, `RefreshLogRetentionDays`) |
| browser | cookies `.KingshotUtils.User`, `.KingshotUtils.External` (only while signing in), `.AspNetCore.Culture`, `k_theme`, `ks_su_<code>` (old sign-up edit token, path `/sign-ups/<code>`), `ks_sv_<code>` (S7, path `/sign-ups`), `ks_strip_hidden` (S7 local key), `ku.chat.format` (S6 local key), the service-worker static cache (S6), `kc_seen` (S3), antiforgery cookie; local keys `ku.me.governor` (S1 device hint), `kc.recents.v1` (S3); session keys used by the reload guard in `core.js`, `countdown.js`, `pending.js` |
| not personal (listed in the test only) | `images` (avatar cache), `crawl_*`, `data_protection_keys`, `site_settings`, `app_settings`, `feature_access`, `app_flags`, `roles`, `plans`, `event_types`, `gift_codes`, `gift_code_sources`, `alliance_accent`, `job_status`, `admin_*`, `data_reset_state`, `search_rebuild_state`, `changelog_entries`, `admin_queue_snoozes` (each with a reason string) |

The admin cookie `.KingshotUtils.Admin` is listed under browser, audience "the site owner".

**Coverage tests** (`PrivacyCatalogTests`):

1. Every table in the schema (read from `information_schema`) is in `PrivacyCatalog` or in the `NotPersonal` list with a reason. A new table fails the build until classified (same idea as the data-reset test).
2. A source scan of `*.cs` for `Cookies.Append(` and `Cookie.Name =` and of `wwwroot/js` for `localStorage`, `sessionStorage` and `document.cookie`: every cookie name or key found must appear in a browser descriptor. Files are matched against an allow list of names, so renaming a cookie without updating the catalog fails.
3. Every descriptor has `Name`, `What`, `Why` and `Remove` text in English and in every other resx.
4. Every `UserClearable` descriptor has an `IPrivacyStore`.

**Receipts.** S1-7 makes `PlayerRemovals.RequestAsync` and `IOptOutService.RequestAsync` return `RemovalReceipt(long RequestId, string Token)` (S1 §6.6; token generated there, hash stored in `receipt_hash`). S8-e shows the token once as the private link. `AcceptAsync` captures each statement's affected-row count into `cleared_json` and the optional note into `decision_note`. For an instant self-service accept (S1), the receipt is created the same way with `source='self'` and status `accepted`.

**Status page** `GET /privacy/removal/{token}`: hash the token, look up by `receipt_hash`; rate limited per address (`privacy.status.per_ip_per_minute`, its own limiter policy `removal-status`); constant-time compare is not needed for a hashed lookup; unknown or malformed token returns the same 404; the path is redacted in the logs (above).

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
    Task<AuditResult> RunAsync(CancellationToken ct);                       // all sources, cached i18n.audit.cache_minutes
    Task<IReadOnlyDictionary<string,int>> CountProblemsAsync(CancellationToken ct);   // per culture, for the queue
}
```

Resx reading: `ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)` for each enabled culture and the default. Problems: `missing`, `blank`, `placeholder-mismatch` (set of `{n}` indexes differs), `plural-incomplete` (a key family ends in one of `.One .Two .Few .Many .Other` and not all five exist), `same-as-default` (value equals the default text, contains a letter, and the key does not start with a prefix in `i18n.audit.same_as_english_ok`). `same-as-default` is Info, the rest count toward the queue.

`NumberStyleMiddleware` and `NumberStyles` (section 4.7) live in `Localization/`. `NumberStyles.For(CultureInfo, settings)` returns a cached read-only clone. The clone also changes how forms parse decimals in that language (model binding uses `CurrentCulture`), which is intended: inputs use the same separators the page shows.

Adding a language (the "any number of languages" path): enable the code in Settings, add the resx file (or, later, I2's stored translations behind the same `ILocalizedTextSource` idea). The Languages page, the queue item, the number styles and the CSV export need no change.

---

## 7. MightPulse usage and quota

| Item | Detail |
|---|---|
| Endpoint | `GET /players/{governor_id}` with `max_age=60` (the API minimum), base include only. Through `IMightPulseRefresher.RefreshAsync`, priority Interactive. Fields read: `nick_name`, `governor_id`, `uid`, `fresh`, `cached_at`. The stale fields `online`, `last_active_at`, `last_login` are never read. |
| Trigger | A user pressing Check, or the page's automatic re-check (every `verify.rename.poll_seconds`, at most `verify.rename.max_checks` per attempt). No schedule, no background call. |
| Cost | The first call of an attempt is charged. A follow-up within 10 minutes of a call that queued an update is free on the MightPulse side (`X-Free-Followup`), but the plan does not rely on it: it assumes `verify.rename.charged_per_attempt` (2) charged calls per attempt. |
| Estimate | `verify.rename.plan_attempts_per_day` (40) x 2 = **80 calls a day**, about 0.2% of the 45,000-call pool. Worst case per user: `attempts_per_day` (5) x `max_checks` (6) = 30 calls a day, with the per-hour cap of 12. |
| Quota planner | `VerificationQuotaConsumer : IQuotaConsumer`, feature key `verify.rename`, `EnabledSettingKey` `verify.rename.enabled`, one `QuotaLine` (`GET /players/{id}`, `max_age=60`, "when a user checks", `CallsPerDay` from the settings above, `Cost` Charged, `BurstCalls` 1, `CostKind` `player`). Switching the setting on shows the S2 switch-on check. |
| K1 queue | Reads only the local `api_calls`, `gift_code_sources` and other tables, plus S2's cached quota verdict. No API call. |
| Screenshots | No API call. |

---

## 8. Admin settings

All keys are registered in the S2 catalog (`SettingDef` lists in `AdminQueueSettings`, `VerifySettings`, `PrivacySettings`, `I18nSettings`), each with English and Arabic label and help, a default inside its range, and shown on the named page (embedded group) and on All settings.

| Key | Admin page | Type | Default | Meaning |
|---|---|---|---|---|
| `admin.queue.enabled` | Overview (queue settings fold) | bool | on | Show the Needs you card. Off brings back the old Claims and Codes tiles. |
| `admin.queue.cache_seconds` | Overview | int 0..300 | 30 | How long the queue is cached. |
| `admin.queue.source_timeout_ms` | Overview | int 200..10000 | 2000 | Per-source time limit. |
| `admin.queue.header_badge` | Overview | bool | on | Count pill in the admin header. |
| `admin.queue.snooze_hours` | Overview | int list | 24, 168 | Snooze choices. |
| `admin.queue.groups_off` | Overview | text list | empty | Groups hidden from the queue. |
| `admin.queue.claim_bad_hours` | Overview | int 1..720 | 72 | A claim older than this is Bad. |
| `admin.queue.review_warn_hours` | Overview | int 1..720 | 24 | A screenshot review older than this is Warn (twice this: Bad). |
| `admin.queue.source_stale_hours` | Overview | int 1..720 | 24 | A failing gift code source counts after this long without success. |
| `admin.queue.api_fail_percent` | Overview | int 1..100 | 50 | Failed share of API or website calls that raises an item. |
| `admin.queue.api_fail_min_calls` | Overview | int 1..1000 | 10 | Fewest calls in the window before the share counts. |
| `admin.queue.api_fail_window_minutes` | Overview | int 5..1440 | 60 | Window for that share. |
| `admin.queue.redeem_fail_min` | Overview | int 1..1000 | 10 | Failed redeems in the window that raise a Warn. |
| `admin.queue.redeem_fail_percent` | Overview | int 1..100 | 30 | Failed share that raises a Bad. |
| `admin.queue.redeem_window_hours` | Overview | int 1..168 | 24 | Window for failed redeems. |
| `admin.queue.i18n_warn_count` | Overview | int 0..10000 | 20 | Missing texts above which the language item is Warn. |
| `admin.menu.find` | Site settings | bool | on | "Find a page" box in the admin menu. |
| `verify.enabled` | Verification | bool | on | Master switch for M1. |
| `verify.rename.enabled` | Verification | bool | on | Rename-code check on or off. |
| `verify.rename.code_length` | Verification | int 3..8 | 4 | Characters in the code. |
| `verify.rename.ttl_minutes` | Verification | int 5..1440 | 30 | Life of a code. |
| `verify.rename.max_checks` | Verification | int 1..20 | 6 | Checks per code. |
| `verify.rename.poll_seconds` | Verification | int 10..120 | 20 | Gap between automatic checks. |
| `verify.rename.checks_per_hour` | Verification | int 1..120 | 12 | Checks per user per hour. |
| `verify.attempts_per_day` | Verification | int 1..50 | 5 | New codes per user per day. |
| `verify.rename.claim_over_verified` | Verification | enum queue/auto/refuse | queue | What a passed rename does to a claim when the holder is verified. |
| `verify.rename.auto_approve_claims` | Verification | bool | on | Approve the claim at once when the holder is not verified. |
| `verify.rename.plan_attempts_per_day` | Verification | int 0..10000 | 40 | Planning figure for the quota planner. |
| `verify.rename.charged_per_attempt` | Verification | decimal 0..20 | 2 | Charged calls assumed per attempt. |
| `verify.screenshot.mode` | Verification | enum off/review/auto | auto | `auto` grants on a clean pass for a free ID; `review` sends all to the owner. |
| `verify.screenshot.contested_mode` | Verification | enum review/auto | review | Same for claims on an ID someone holds. |
| `verify.screenshot.max_images` | Verification | int 1..4 | 2 | Images per submit. |
| `verify.screenshot.max_kb` | Verification | int 64..10240 | 4096 | Largest image. |
| `verify.screenshot.per_day` | Verification | int 1..50 | 3 | Submits per user per day. |
| `verify.screenshot.review_keep_hours` | Verification | int 1..720 | 72 | How long images stay when a human must look. |
| `verify.screenshot.keep_minutes_after_read` | Verification | int 0..1440 | 0 | Keep images this long after a clean read (0: delete at once). |
| `verify.screenshot.require_name` | Verification | bool | off | Also require a name match. |
| `verify.screenshot.name_min_similarity` | Verification | int 50..100 | 80 | Name match threshold. |
| `verify.screenshot.id_max_edits` | Verification | int 0..2 | 0 | Digit errors allowed in the ID. |
| `verify.screenshot.code_max_edits` | Verification | int 0..2 | 0 | Character errors allowed in the code. |
| `verify.screenshot.min_lines` | Verification | int 1..20 | 3 | Fewer lines than this counts as unreadable. |
| `verify.attempt.keep_days` | Verification | int 1..365 | 30 | Attempt rows deleted after this. |
| `verify.sweep.interval_minutes` | Verification | int 1..60 | 5 | Sweep job tick. |
| `verify.help.rename_steps` | Verification | localized text | empty (resx default) | Steps text per language. |
| `verify.help.screenshot_steps` | Verification | localized text | empty (resx default) | Steps text per language. |
| `ocr.languages` | Verification | text, pattern-checked, installed languages only | `eng+ara` | Languages to read. |
| `ocr.psm` | Verification | int 3..13 | 11 | Tesseract page segmentation mode (11: sparse text, suits game screens). |
| `ocr.max_wait_seconds` | Verification | int 0..60 | 30 | Longest wait for a free reader before "busy". |
| (deploy config) `Ocr:ExePath`, `Ocr:DataPath` | Verification (read-only display) | text | `tesseract`, empty | Program and language data. Not editable on the web (D9). |
| `ocr.max_parallel` | Verification | int 1..4 | 1 | Reads at the same time. |
| `ocr.max_queue` | Verification | int 0..20 | 4 | Waiting reads before "busy". |
| `ocr.timeout_seconds` | Verification | int 3..120 | 20 | Time limit for one read. |
| `ocr.max_pixels` | Verification | int 1,000,000..50,000,000 | 12,000,000 | Largest decoded image. |
| `ocr.max_edge_px` | Verification | int 600..4000 | 1800 | Long side after scaling. |
| `privacy.removal.review_target_days` | Privacy requests | int 1..90 | 7 | Days promised on the status page. |
| `privacy.removal.contact_keep_days` | Privacy requests | int 0..365 | 90 | Contact and address deleted this long after a decision (0: at once). |
| `privacy.removal.receipt_keep_days` | Privacy requests | int 30..3650 | 365 | Request row deleted this long after a decision. |
| `privacy.status.per_ip_per_minute` | Privacy requests | int 1..600 | 20 | Status page limit per address. |
| `privacy.my_data.clear_enabled` | Privacy requests | bool | on | Show Clear buttons on `/account/privacy`. |
| `privacy.contact_text` | Privacy requests | localized text | empty | Contact line shown on the privacy page. |
| `i18n.number_styles` | Languages | JSON per language | `ar`: latin, ".", ",", "-" | Digits, separators and sign per language. |
| `i18n.audit.same_as_english_ok` | Languages | text list | `Brand.`, `Num.`, `Lang.` | Key prefixes allowed to equal the default text. |
| `i18n.audit.cache_minutes` | Languages | int 0..120 | 10 | Audit cache. |
| `i18n.audit.in_queue` | Languages | bool | on | Feed the queue. |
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
| Repo | No keys, no tessdata, no secrets in the repository. The OCR program comes from distribution packages in the image; its path and data folder are deploy configuration (D9), never web settings. |

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down during a check | Result `api-down`; code stays valid; message tells the time it is valid until; the check is not blamed on the user's count beyond the counter. No retry storm: automatic checks stop after `max_checks`. |
| Data not fresh yet after the rename | `not-fresh`; try again in `poll_seconds`; the follow-up call is free when the first queued an update. |
| Name too long for the code | The code is short and may go anywhere in the name. If the game refuses, the user switches to the screenshot card. |
| Two accounts verify the same ID by rename | The second goes through the claim path; if the holder is verified, `claim_over_verified` decides (default: owner queue). |
| Player renames back before we read | The name no longer has the code; `name-missing`. They try again. |
| Name contains the code by chance | A 4-character code from a 31-character alphabet appears by accident with probability about 1 in 900,000 per position; the code is also issued per attempt, so a stale name cannot match a new code. |
| Screenshot edited | Mode `auto` only for a free ID; contested claims always reach the owner. A verified holder keeps protection from automatic claims (`claim_over_verified`). |
| OCR engine missing, crashes or times out | `Available` false or the read fails: the upload becomes a review item (images saved for `review_keep_hours`). The process tree is killed at the timeout; a crash never takes the site down (child process). |
| Image built without Tesseract (old image, or S8-g not merged) | `Available` false; screenshots go to the owner's review; the rename path is unaffected. |
| Forged screenshot of someone else's free ID | May pass in `auto` mode, but the grant is method `screenshot`: no officer tools, no instant opt-out (S1), and a later rename proof by the real player wins the claim at once. |
| Many uploads at once | More than `ocr.max_queue` waiting get "busy". |
| App restarts mid-attempt | Attempts live in the database; images were never on disk; the sweep removes expired rows. |
| Linked ID changes during an attempt | Attempt `cancelled`. |
| Verified user unlinks | S1 keeps the verification row but it stops counting (linking back restores it, S1 §5.1); open attempts are cancelled by the sweep because the pair no longer matches. |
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
- `/admin/alliances` lists colours and opens the existing page; on the existing per-alliance page the menu marks Alliance colours; `/admin/style` is in the menu.
- Find a page filters by the current language and Enter opens the first match.

**K3**
- Each of the four redeem pages renders; every old POST works at its new URL and redirects to its own page.
- Saving Limits does not change proxy settings, and saving proxy settings does not change Limits.
- Overview tiles link to the new pages.

**M1**
- Start returns the same open attempt on a second press; a code expires after `ttl_minutes`; a sixth new code in 24 hours is refused (counted from `verification_attempts`).
- Rename checks are logged in `api_calls` with source `verify`.
- A rename pass on an ID held by an account verified only by screenshot approves the claim at once (with `auto_approve_claims` on).
- A screenshot submit with a 15-second fake read finishes without a 503 (long deadline).
- The built image (both architectures) answers `tesseract --list-langs` with `eng` and `ara`; the admin page shows the version read-only; there is no web field for the program path.
- A name containing the code passes: the user becomes Verified with method `rename-code` and Me shows it at once.
- `name-missing`, `not-fresh`, `api-down`, `not-found` show their own text; none grants.
- After `max_checks` the attempt is used up.
- A rename pass on a held ID follows `claim_over_verified` (queue, auto, refuse) and `auto_approve_claims`.
- A screenshot with the ID and code (fake reader) on a free ID grants in `auto` and leaves no row in `verification_images`; with `keep_minutes_after_read` 10 it leaves rows with `delete_after_utc` ten minutes ahead.
- Unreadable or contested uploads become `review`, with images deleted at the review keep time, by the sweep, even if the owner never opens a page.
- A forged-type file (wrong first bytes) and an oversize pixel count are refused before decoding.
- Old claim screenshots are pruned by the job without opening the Claims page.
- No call reads `online`, `last_active_at` or `last_login`.

**M2**
- Every table is classified; adding a table without a descriptor fails the build; so does a new cookie or browser key.
- `/privacy` shows all groups with retention text taken from the settings; changing `RequestLogRetentionDays` changes the text.
- `/account/privacy` shows counts and Clear removes recents, nav marks and refresh history for the user only.
- A removal request shows a private link once, in the POST response (no redirect); the status page shows pending, then accepted with the deleted counts or rejected with the note; an unknown token gives 404; contact and address are removed after `contact_keep_days`.
- After a status-page visit, `request_log.path` holds `/privacy/removal/***`, not the token.

**I1**
- In Arabic, a count printed with `ToString("N0")`, a compact number and a script-formatted number all use the same separators and digits, on a Windows and a Linux host.
- `#4`, `-5%` and `07:33 UTC` keep their order in an RTL page.
- A resx value that is blank, has different placeholders or an incomplete plural group is reported; an English-identical value is Info only unless allowed.
- Enabling a third language adds a column without code changes.

### Test plan

| Layer | Tests |
|---|---|
| Unit | Queue severity rules and snooze logic (pure functions); `ScreenshotMatcher` (digit normalisation incl. Arabic-Indic, code, name similarity, mismatch); code generator alphabet and length; rename normalisation (NFKC, separators, case); `NumberStyles.For` formats; `PrivacyCatalog` retention resolver; `LocalizationAudit` problem rules (placeholders, plural, same-as-default). |
| Integration (SiteFactory, real MySQL, fake `IScreenshotReader`, fake MightPulse client) | Overview with seeded rows; snooze; header badge; each redeem page and each POST; verification start/check/pass/fail paths; claim paths with the three `claim_over_verified` values; screenshot paths and image deletion; sweep job; privacy page and account privacy; removal receipt end to end including `cleared_json`; languages page with a seeded missing text. |
| Architecture / source scans | `AdminNavigationTests` (unique ids, labels in each resx, hrefs routable, no empty category drawn, no `?tab=`); `PrivacyCatalogTests` (tables, cookies, browser keys); `PlayerNameHelperTests` (no raw nickname in views); resx health for every `SharedResource.*.resx`; `NoRawNumberFormatTests` is not added (the middleware makes it unnecessary). |
| Journeys | Owner: open Overview, snooze, follow a button; Redeem tabs; menu on a 375 px phone with no horizontal page overflow. Member: link, get code, (fake game data) rename, become Verified. Visitor: file a removal request, open the status link. Arabic: privacy page and verify page in RTL. |
| Existing tests to change | `AdminNavigationTests` (the 29 count), `AdminGiftRedeem*` tests and journeys (routes and markers), `AttentionRules` tests (Claims and Codes tiles only when the queue is off), `PrivacyPagesRedesignTests` (static list gone), removal tests (the receipt), the data-reset classification test. |

All timing-sensitive tests use the existing non-parallel `TimingSensitive` collection. Test runs follow the repo's rule: `--artifacts-path .testbuild`, two threads.

---

## 12. Delivery: ordered PRs

One PR per feature; the Codex review loop on each; the owner merges.

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
| S8-a | **K2 admin menu**: final categories and entries (with the fix plan's Monitoring and Settings split), Alliance colours list page, style guide entry, Find a page, test rewrite | S | none | none |
| S8-b | **K3 redeem split**: four controllers, partials, forms, tile links, tests | M | none (do before S8-c: both touch Overview tile links) | none |
| S8-c | **K1 queue**: sources interface and service, claims, privacy, codes, sources, redeem sources, snoozes, card, badge. Later sources: schedule (S2 `IScheduleMappingQueue`) and quota (S2 verdict) are written here once S2-5 and S2-6 exist (else by the later of the two), review (S8-d), language (S8-f), notifications (S6-5, `INotifyHealth`) | M | S8-a, S8-b | `0060_admin_queue_snoozes` |
| S8-d | **M1 rename check**: attempts and images tables, claim columns, `IVerificationService` rename path, `/account/verify` (rename card; screenshot card shows "coming soon" or the old claim upload), claim-flow choice, admin Verification page (Needs a look, Open, Decided, Settings), Users column and buttons, sweep job (images, attempts, claim screenshots), `ApiCallSource.Verify`, quota consumer, queue source | M | S8-c; S1-1 (`IGovernorVerification`) and S1-2 (Me, ladder, `IsStrong`); S2-1 (settings) and S2-6 (quota consumer interface) | `0065_verification_attempts` (both tables and the claim columns) |
| S8-g | **M1 screenshot reading**: `IScreenshotReader`, `TesseractCliReader`, `ScreenshotMatcher`, the screenshot card and its states, review path with saved images, `Ocr:*` deploy config, **Dockerfile** (Tesseract packages, `OMP_THREAD_LIMIT`) and **`image.yml`** (`setup-qemu-action`) | M | S8-d | none |
| S8-e | **M2 privacy**: catalog, tests, `/privacy`, `/account/privacy`, receipts and status page, admin note and counts, retention job | M | S8-d; S1-7 (`IOptOutService`, receipt token columns). S8-e writes descriptors for every store that exists when it merges, siblings' included; PRs merged later add their own | `0070_removal_receipts` |
| S8-f | **I1 languages**: number styles middleware and JS, bidi helpers and CSS, the fix plan's `ArabicLayoutJourney` on every route and the R1, R2, R6 checks, audit and sources, Languages page, resx health tests, queue source | M | S2 settings mechanism; S8-c for the queue source (optional) | none |

Merge order: S8-a, S8-b in parallel; S8-c; S8-d; then S8-e and S8-g in either order; S8-f any time after S2's settings PR. S8-g changes the image every deploy uses, so merge it on its own and watch the first arm64 build. (Split from S8-d at review: S8-d was L and mixed the rename path with an image and CI change.) Their places in the global order are in `2026-12-06-q1-index.md`. Every sibling PR that adds a store adds one `StoreDescriptor` per table, cookie or browser key (S1 §5.7, S2 §9, S3 §9, S4 §9, S5 §9, S6 §5.7, S7 §5.4 list them) and registers an `IPrivacyStore` where the store is user-clearable and, for stored per-language text, an `ILocalizedTextSource` (S2 `gamedata`, S3 `changelog`, S6 `notify.templates`, S7 `signups.presets`).

---

## 13. Owner check

None. Every call above (code length, time limits, thresholds, default modes) is an admin setting. One fact the code cannot show: the game's name-length limit and the cost of a rename. Both paths (rename and screenshot) are first class and each can be switched off, so the owner can turn off the rename path if renaming costs players too much.

## Interfaces this spec expects from siblings

| From | Interface | Used for |
|---|---|---|
| S1 | `IGovernorVerification.GrantAsync(userId, governorId, method, sourceClaimId?)` as an **idempotent upsert** (a later call replaces the method), `RevokeAsync(userId, governorId, reason)`, `IsVerifiedAsync`, `GetAsync` (defined in S1 §6.1a); events `GovernorVerified`, `GovernorVerificationRevoked` | M1 grant, Users buttons |
| S1 | `IOptOutService.RequestAsync(userId?, governorId, reason, contact)` returning `RemovalReceipt(long RequestId, string Token)`, `UndoAsync(userId, governorId)` (defined in S1 §6.6; token columns in S1's 0055); `PlayerOptedOut` | M2 receipts and the opt-out block |
| S1 | `IMeAccessor` (incl. `IsStrong`), settings `me.officer_methods` and `privacy.auto_accept_methods`, ladder partial `K/_VerificationLadder` (step 2 links to `/account/verify`), feature keys `account.verify`, `account.privacy` | pages, D5 |
| S2 | `ISettings`, `SettingDef` catalog; `IQuotaConsumer`; `IQuotaPlanner.BuildAsync(null, ct)` (exists); verdict and percent read from its `QuotaPlan`; `IScheduleMappingQueue.CountUnmappedAsync`; admin pages Quota planner, All settings, Schedule mapping, Game data | queue, menu, settings |
| S3 | Admin Changelog page (`changelog`); stores `user_recent_search`, `user_nav_seen`, cookie `kc_seen`, key `kc.recents.v1` (descriptors added by S3's PRs); `ILocalizedTextSource` for changelog texts | menu, privacy, languages |
| S4, S6, S7 | Their stores and admin pages: `StoreDescriptor` plus `IPrivacyStore`, `ILocalizedTextSource` for templates and names, menu lines under the categories in 4.1 (S6 owns the Notifications entries) | privacy, languages, menu |
| S5 | None required (no admin page; its settings group appears on All settings) | menu |
