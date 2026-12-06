# Q1 S3: navigation, unified search, changelog and CI tests (2026-12-06)

**Status:** Draft for review
**Roadmap IDs:** A28 (unified search), H6 (changelog and "new" dots), J11 (CI tests back on). Also the navigation work of batch B.
**Overhaul-plan sections:** §2 (new structure), §3 F5 (unified search), §4.2 (Intel), §4.17 (Plans leaves the menu), §7 batch B, and the nav parts of §4.9, §4.6, §4.4 (redirect targets only).
**Depends on:**
- `2026-12-06-q1-s1-me-and-access-design.md`: `MeContext` (home alliance, home kingdom), the `preview` audience, feature keys, per-user rate keys.
- `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: the quota planner (J5) and the settings sweep (J7).

> **Changed by the design critique fix plan** (`2026-12-06-design-critique-fix-plan.md`, §2): the tab plan below is replaced by the plan's job-based menu: **Today, Codes, Alliance, Scout, KvK** on the phone bar and desktop top bar, with Account, Appearance and language, What's new, Privacy and Admin in a **Me** menu at the end of the header. The tab and item tree, the route mapping, the remembered kingdom (`IEntryContext`, cookie `kc_last`), the page catalog for the spotlight and the `/appearance` page are defined in the fix plan §2.3 to §2.7; this spec keeps its mechanisms (the `NavItem` table, longest-prefix active item, legacy redirects, unified search, dots, CI). **S3-a moves to the ship-now lane** (row 9 of the index): it depends on DC-6 instead of S1-2, its `/alliance` resolver reads `IEntryContext`, and its menu gates use `GateAsync` until S1-3 swaps in `CanOpenAsync`. Labels: the Intel tab and page are labelled **Scout** (URLs `/intel/**` unchanged); item keys `intel.*` become `scout.*`, `kvk.matchup` becomes `kvk.warroom`. S3-c also hosts the fix plan's `PageCatalog` as the Pages group.

**Used by:** S4 (Intel: My targets, Compare, alliance tabs), S5 (KvK menu entries), S6 (Notifications entry in the avatar menu), S7 (Schedule page), S8 (admin placement of the Changelog page).

---

## 1. Goal and success checks

When this ships a visitor can:

1. See five tabs on every screen: **Today**, **Codes**, **Alliance**, **Scout**, **KvK** (fix plan §2.3; this list replaced Home, Intel, KvK, Alliance, Tools). On a phone they are the bottom bar; no "More" sheet remains; account, appearance and language are in the **Me** menu.
2. Find a player, alliance or kingdom from one place: the search button (or `/`, or `Ctrl/Cmd+K`) opens a quick dialog, and `/intel` is the full page with type chips and filters.
3. Type a governor ID that the site has never stored and open it live with one tap.
4. Open any old link (`/scout`, `/players/search?q=x`, `/events/go?kid=240`, ...) and land on the right new page.
5. Open **What's new** (`/changelog`), and see a small dot on the menu items the owner marked as new until they visit them.

The owner can write changelog entries in admin (in every enabled language), and can switch the CI test job back on safely.

**Success checks (measurable):**
- Every URL in the redirect table (section 4.4) answers with the stated status and the stated target in one hop.
- The 8 old search paths (section 3.2) are gone from code; one search service answers the spotlight, the Intel page and the kingdom picker.
- A tab bar with five items fits at 320 px wide with labels not clipped, in English and Arabic.
- A full run of the main suite and the journeys is green three times in a row on CI before `RUN_TESTS` is switched on (section 11).

**Non-goals:** the content of the Home briefing (batch I), the Schedule page (S7), My targets and Compare name picker (S4), notification settings (S6). S3 only gives them a place in the menu and keeps their old URLs working.

---

## 2. Decisions made here (the owner delegated detail design)

| # | Decision |
|---|---|
| D1 | *Superseded by the fix plan §2.2 (N1 to N6): tabs Today, Codes, Alliance, Scout, KvK. The KvK Latin rule below still holds.* Old text: Tab labels: Home, Intel, KvK, Alliance, Tools. The Home page title is "My Command"; the tab label stays "Home" so it fits a 5-slot bar. Arabic: الرئيسية، استخبارات، KvK، التحالف، الأدوات. The KvK **tab** uses a new short key `Nav.Tab.Kvk` = "KvK" in every language, wrapped in `bdi dir=ltr`, so it fits the 5-slot bar; page titles and the desktop popover heading keep the existing `Nav.Kvk` ("حرب الممالك" in Arabic). |
| D2 | No hub pages. A tab link goes to its first visible page. On phones the sibling pages are reached through a **sub-nav strip** (horizontal chips under the header), because the "More" sheet is gone. |
| D3 | *Updated by the fix plan §2.3 and §2.12:* the avatar menu is the **Me** menu, shown to everyone (signed out: Sign in, Appearance and language, What's new, Privacy, Help localize); Appearance and language is the page `/appearance`; the header language select becomes a language button. Old text: Account, Notifications (S6), Privacy, Appearance, What's new and Admin live in the avatar menu (signed in) and the footer (everyone). Signed-out phones get a Sign in button in the header and the footer links at the bottom. |
| D4 | Old URLs: **301** when the target is fixed and permanent, **302** when the target depends on who is asking or the target page is not final. A setting can force all to 302 (section 8). |
| D5 | Menu items are data (one table in `SiteNavigation.cs`), each with a stable key, a feature gate key and path prefixes. Siblings add their entries by adding one row. |
| D6 | Search is one service, three faces: the spotlight dialog (quick), `/intel` (full, with filters), and a kingdom picker partial (KvK and Schedule use it). |
| D7 | Recents are recorded when the user **opens a result**, never while typing. Signed-in: server table. Signed-out: `localStorage`. |
| D8 | Changelog "new" dots are driven only by changelog entries that name a menu item. Visits clear the dot (database for signed-in users, a small cookie for others). |
| D9 | CI: `RUN_TESTS` is flipped on only after a forced dry run on a branch is green three times (section 11). |

---

## 3. Current state

### 3.1 Navigation

| What | File | Problem |
|---|---|---|
| Menu data | `Kingshot-Utils/Features/SiteNavigation.cs` | Already five tabs, but they are Home, **Scout**, KvK, **Events**, **More**. `More` holds Gift codes, Watchlist, Quiet members, Plans, Privacy, Account (and Admin for the owner). Sections are matched by the first path segment only (`TabOfSection`). |
| Shell | `Features/Shell/ShellModelFactory.cs`, `ShellModel.cs` | `HiddenSectionsAsync` hides six sections by feature gate. `ActiveTab` comes from the first path segment. Shared with search. |
| Layout | `Views/Shared/_Layout.cshtml` | Top bar popovers per tab, phone tab bar of 4 tabs plus a **More** bottom sheet (`#more-sheet`), account popover that lists Advisor. Footer links Plans and Privacy. |
| Icons | `Views/Shared/_NavIcon.cshtml` | Icon ids `home`, `scout`, `kvk`, `events`, `more`. |
| Labels | `Resources/SharedResource.resx` and `.ar.resx` | `Nav.Scout`, `Nav.Events`, `Nav.More`, `Scout.*`, `Events.*` hub keys. |
| Plans | `Features/Plans/Controllers/PlansController.cs`, footer link in `_Layout` | Page is public and linked from the menu and footer. Plan 4.17 hides it. |
| Hub pages | `Features/Scout/*` (hub builder and `Index.cshtml`), `Features/Events/Views/Events/Hub.cshtml` | Hold forms and links only. |
| Redirects | only `AdminLegacyRoutes` (`AdminOverviewController`) | No site-wide legacy redirect mechanism. |

Tests that assert the current menu: `Kingshot-Utils.Tests/Features/SiteNavigationTests.cs`, `ShellTests.cs`, `Pages/RouteCatalog.cs` and `EveryRouteTests.cs`, `Features/Batch6AccessibilityTests.cs`; journeys `MenusJourney`, `V2ShellJourneys`, `PublicHomeJourney`, `ScoutPagesJourney`, `V2SpotlightJourneys`, `FindPlayerJourney`.

### 3.2 The 8 search paths (all replaced)

| # | Path | Files |
|---|---|---|
| 1 | Home's three search forms (player lookup, alliance lookup plus alliance search, kingdom go) | `Features/Home/Views/Home/Index.cshtml` (the `k-home-search` block, about lines 100 to 140); inline suggest by `wwwroot/js/features/live-search.js` |
| 2 | `/search` full page | `Features/Search/Controllers/SearchController.cs` (`Index`), `Features/Search/Views/Search/Index.cshtml` |
| 3 | Spotlight dialog and `/search/suggest` | `Views/Shared/K/_LayoutHookSpotlight.cshtml`, `wwwroot/js/k/spotlight.js`, `wwwroot/css/v2/app/51-spotlight.css`, `SearchController.Suggest`, `Features/Search/Views/Search/_Suggest.cshtml`, `Features/Search/SiteSearch.cs` |
| 4 | Scout hub tabs (`/scout`, and `/players`, `/alliances` index pages that reuse it) | `Features/Scout/Controllers/ScoutController.cs`, `Features/Scout/ScoutHubBuilder.cs`, `ScoutViewModels.cs`, `Features/Scout/Views/Scout/Index.cshtml`, `_KingdomGo.cshtml` |
| 5 | `/players/search`, `/players/lookup`, `/players/suggest` | `Features/Players/Controllers/PlayersController.cs`; views `Players/_LookupForm`, `Players/Search`, and the shared `Views/Shared/_SearchSuggest.cshtml` (also used by alliances) |
| 6 | `/alliances/search`, `/alliances/suggest` | `Features/Alliances/Controllers/AlliancesController.cs`; views `_SearchForm` |
| 7 | `/alliances/lookup` (exact kingdom plus tag) | `AlliancesController.Lookup`, `Alliances/Views/Alliances/_LookupForm.cshtml` |
| 8 | `/kingdoms/go` | `Features/Kingdoms/Controllers/KingdomsController.cs` (`Go`), `Kingdoms/Views/Kingdoms/Index.cshtml` (form at about line 31), `Scout/_KingdomGo.cshtml` |

Two more of the same kind that the plan does not count, folded in here: `/events/go` (`EventsController.Go`, `Events/Views/Events/_KingdomGo.cshtml`, `Hub.cshtml`) and `/kvk/go` (`KvkController.Go`, `Kvk/Views/Kvk/_KvkGo`, used on `Kvk/Index.cshtml`). Shared pieces (root folder `Kingshot-Utils/Search/`, not under `Features/`): `SearchIndex.cs`, `SearchSuggest.cs` (`SearchSuggestVm`), `SearchBackfill.cs`, `SearchRebuildJob.cs`. Pages that are not search but draw search pieces: `Players/Profile.cshtml` and `Alliances/Details.cshtml` (`_LookupForm`), and the three detail pages that draw `Scout/_HistoryFold.cshtml` (see 4.5).

**What is wrong:**
- Two different engines: `SiteSearch` (spotlight, full page) and `SearchIndex` called directly by two controllers. Different limits and different gate checks.
- No filters. `search_players` has no town-center level (`tc_level`), so a TC filter is impossible today.
- A governor ID that is not stored only works from the spotlight and `/players/lookup`; nothing says "live".
- No recents. Kingdom results are a single "Kingdom 240" row with no facts.
- `SiteSearch` groups are silently dropped when a gate asks for sign-in; the visitor sees "no results" and does not learn why.
- The debounce (150 ms) and the group size are fixed in JS/C#.

### 3.3 Changelog, "new" dots

None exist (`grep -ri changelog` finds nothing). Admin has no page for it. User state tables: `user_preference` (theme only, `0050_user_preference.sql`).

### 3.4 CI

`.github/workflows/image.yml` has a `test` job gated by `vars.RUN_TESTS != 'false'`. The repository variable `RUN_TESTS` is `false` (set 2026-12-04T20:58Z; confirmed with `gh variable list`). `deploy` accepts a skipped test job only while `RUN_TESTS == 'false'`. Docs-only changes skip build, test and deploy through the `changes` job. The test job: MySQL 8.0 on the host network, `dotnet test Kingshot-Utils.Tests -c Release ... xUnit.MaxParallelThreads=2`, then Playwright journeys (Chromium; phone and desktop; English and Arabic), traces uploaded on failure. Last full green run on main: 2026-12-05 (v2.0 merge, 6m36s with tests off; tests-on runs took 8 to 16 min).

---

## 4. Design: navigation

### 4.1 The menu tree

> **Superseded.** The final tree is in the design critique fix plan §2.3 (tabs Today, Codes, Alliance, Scout, KvK; item keys `home.*`, `codes.list`, `alliance.*`, `scout.*`, `kvk.*`; Me menu; footer) and every route's place is in its §2.4. The table below is kept only as the record of the earlier plan; build from the fix plan.

Each row is a menu item: key, label (English), path, gate key (feature key whose `Hidden` state removes the item), owner of the page.

| Tab (key, href) | Item key | Label | Path | Gate | Built by |
|---|---|---|---|---|---|
| **Home** (`home`, `/`) | `home` | Home (page title "My Command") | `/` | none | S9 (`2026-12-06-q1-s9-home-my-command-design.md`; today's Home until then) |
| **Intel** (`intel`, `/intel`) | `intel.search` | Search | `/intel` | `player.lookup` or `alliance.lookup` (hidden only if both hidden) | S3 |
| | `intel.kingdoms` | Kingdoms | `/kingdoms` | none | existing |
| | `intel.compare` | Compare | `/intel/compare` | `player.compare` or `alliance.compare` | S3 shell page, S4 fills it |
| | `intel.targets` | My targets | `/intel/targets` (until S4-h ships: `/watchlist`) | `intel.targets` (until S4-h: `history.watchlist`) | S4 |
| **KvK** (`kvk`, `/kvk`) | `kvk.matchup` | Matchup | `/kvk` | none | existing, S5 reworks |
| | `kvk.pairings` | Pairings | `/kvk/matchups` | `kvk.matchups` | existing |
| | `kvk.opponent` | Opponent | `/kvk/{kid}/opponent` (`kid` = `MeContext.Kingdom.Kid`, else the site home kingdom) | `kvk.dossier` | S5-c adds the row |
| | `kvk.prep` | Prep | `/kvk/{kid}/prep` (same `kid` rule) | `kvk.prep-board` | S5-c adds the row, hidden until S5-f |
| | `kvk.history` | Season history | `/kvk/history` | not in Q1 (B5 is Q2; no row is added in Q1) | Q2 |
| **Alliance** (`alliance`, `/alliance`) | `alliance.mine` | My alliance | `/alliance` (resolves, see 4.2) | none | S3 |
| | `alliance.signups` | Sign-ups | `/sign-ups` | `events.signups` | existing |
| | `alliance.bear` | Bear Hunt | `/bear-hunt` | `bearhunt.view` | existing |
| | `alliance.officers` | Officer views | `/alliance/officers` | `alliance.officer-views` (hidden for everyone else) | S7-g adds the row |
| **Tools** (`tools`, first visible item) | `tools.schedule` | Schedule | `/schedule` (until S7-a ships: `/events`) | `schedule.view` (until S7-a: `events.calendar`) | S7 |
| | `tools.codes` | Gift codes | `/gift-codes` | `giftcodes.list` | existing, S7 reworks |
| | `tools.advisor` | Advisor | `/advisor` | `advisor.use` (S1) | existing |
| | `tools.calculators` | Calculators | `/tools/calculators` | `calculators.use` (S1) | later; the row is added when the page exists |

**Not in the tabs:**

| Where | Items |
|---|---|
| Avatar menu (signed in) | Account, My sign-ups (S7-f, `/sign-ups/mine`), Notifications (S6-2), What's new, Appearance (opens the theme control on `/account`), Privacy, Admin (owner only), Sign out |
| Footer (everyone) | Privacy, What's new, plus links sibling specs add (Help localize) |
| Removed from the menu | Players, Alliances (their search is Intel), Events, Scout, More, Quiet members, Watchlist (becomes My targets), Plans |

**Item order inside a tab** is the table order. Visible-item rule is unchanged: a tab with one visible item is a direct link; with two or more it is a popover on desktop and a sub-nav strip on phones; with none it is dropped.

### 4.2 The Alliance tab resolves, it does not list

`/alliance` is a small controller action (no view of its own):

| Visitor | Result |
|---|---|
| `MeContext` (S1) has a home alliance | 302 to `/alliances/{kid}/{tag}` |
| Signed in, no alliance | 302 to `/intel?type=alliances&pick=mine` and the Intel page shows the panel "Pick your alliance to open this tab. Search for it below, then press Set as mine." with the button leading to `/account#acct-home` |
| Signed out, home alliance set in site settings | 302 to that alliance page |
| Signed out, none | same as signed in without alliance |

### 4.3 Phone bottom bar and header

*Updated by the fix plan §2.3:* the five slots are Today, Codes, Alliance, Scout, KvK; the header carries crest, kingdom chip, search, language button and Me (the language select is gone on every width); the tab and header chrome use the near-opaque `--k-surface-chrome` (fix plan §1).

**Bottom bar (below 1024 px):** five equal slots in tab order, mirrored in right-to-left. Each slot: icon (24 px) over a label (12 px, one line, ellipsis). Minimum hit area 48 by 56 px. Safe-area inset padding. The round **search button** stays above the bar at the inline end (existing `k-search-slot--tabbar`), and the header also carries a search icon. Active tab: icon and a 2 px indicator in the accent colour (`--k-accent`; v2's default Night theme has no gold). The "new" dot is a 8 px circle at the top inline-end corner of the icon.

**Header (phone):** brand, kingdom chip (existing), clock (collapses to UTC only below 380 px), search icon, avatar or Sign in. The language select moves into the avatar menu below 640 px (signed-out phones: into the footer) so the header does not overflow. Desktop header keeps it.

**Sub-nav strip:** under the header, only when the active tab has two or more visible items and width is below 1024 px. A horizontally scrollable row of chips (`K/_Tabs` component), the active chip is scrolled into view, `aria-label` is the tab name. Desktop uses the existing popovers.

**Desktop top bar:** Today, Codes, Alliance, Scout, KvK (fix plan §2.3; was Home, Intel, KvK, Alliance, Tools); tabs with more than one item open the existing native popover. Dots appear next to the label and on each popover row.

### 4.4 Old route table

All redirects apply to GET and HEAD only. Each rule matches the **exact path** shown (case-insensitive, one optional trailing slash), never a prefix: `/watchlist` does not catch `POST /watchlist/add` or `/watchlist/remove` (those stay until S4-h removes them), and `/events/{kid}` matches only an all-digit segment, so `/events/go` has its own rule. Query strings are mapped as stated; unknown keys are kept (so `utm_*` survive). Status "auto" means: 301 normally, 302 if the setting `nav.legacy_redirect_mode` is `temporary`.

The table was checked against every attribute route in `Features/**/Controllers` and the conventional route `{controller=Home}/{action=Index}/{id?}` in `Program.cs` on 2026-12-06. Public GET routes that are neither redirected nor in the kept list below are infrastructure and are untouched: `/signin`, `/signin/callback`, `/account/claim`, `/claims/run/{id}`, `/gift-codes/me`, `/kingdoms/{kid}/boards/{slug}`, `/refresh/status`, `/status/{code}`, `/img/{hash}`, `/site.webmanifest`, `/privacy/delete-data`, `/privacy/remove-player`, `/healthz`, and the conventional `/Home/Index`, `/Home/Error`. POST-only routes (`/language/set`, `/theme`, `/home/claim`, `/refresh`, `/advisor`, account and sign-up posts) are never redirected.

| Old URL | New URL | Status | Live from |
|---|---|---|---|
| `/scout` and `/scout?type=T` | `/intel?type=T` (T in players, alliances, kingdoms; else none) | auto (301) | S3 |
| `/scout?type=T&compare=1&a=..&b=..` | `/intel/compare?type=T&a=..&b=..` | auto | S3 |
| `/players` | `/intel?type=players` | auto | S3 |
| `/alliances` | `/intel?type=alliances` | auto | S3 |
| `/search?q=Q` | `/intel?q=Q` | auto | S3 |
| `/search/suggest?q=Q` | `/intel/suggest?q=Q` (308, so the spotlight of an old cached page still works) | 308 always | S3 |
| `/players/search?q=Q&page=N` | `/intel?type=players&q=Q&page=N` | auto | S3 |
| `/players/suggest?q=Q` | `/intel/suggest?type=players&q=Q` | 308 | S3 |
| `/players/lookup?id=X` | governor ID: `/players/{id}`; text: `/intel?type=players&q=X` | 302 (depends on input) | S3 |
| `/alliances/search?q=Q&page=N` | `/intel?type=alliances&q=Q&page=N` | auto | S3 |
| `/alliances/suggest?q=Q` | `/intel/suggest?type=alliances&q=Q` | 308 | S3 |
| `/alliances/lookup?kid=K&tag=T` | valid: `/alliances/{K}/{T}`; invalid: `/intel?type=alliances&q=K T` | 302 | S3 |
| `/kingdoms/go?kid=K` | valid: `/kingdoms/{K}`; invalid: `/intel?type=kingdoms&q=K` | 302 | S3 |
| `/kvk/go?kid=K` | valid: `/kvk/{K}`; invalid: `/kvk?kid=K` (the page shows "No kingdom K found") | 302 | S3 |
| `/events/go?kid=K` | `/schedule?kingdom=K` (valid), else `/schedule` | 302 | S7 |
| `/events` | `/schedule` | auto | S7 |
| `/events/{kid}` | `/schedule?kingdom={kid}` | auto | S7 |
| `/watchlist` | `/intel/targets` | auto | S4 |
| `/history/quiet?a=K/TAG` | `/alliances/K/TAG?tab=quiet`; without `a`: the visitor's home alliance with `?tab=quiet`, else `/intel?type=alliances` | 302 | S4 |
| `/plans` | `/account` while setting `nav.plans_page_enabled` is false | 302 | S3 |

**Kept routes** (they stay, they are pages, not search): `/players/{id}`, `/players/compare`, `/alliances/{kid}/{tag}`, `/alliances/compare`, `/kingdoms`, `/kingdoms/{kid}`, boards, `/kvk`, `/kvk/{kid}`, `/kvk/matchups`, `/sign-ups/**`, `/bear-hunt/**`, `/gift-codes/**`, `/advisor`, `/account/**`, `/privacy/**`, share cards `/og/**`.

**Rows not live yet.** The table lives in code as two lists: `Active` and `Pending`. A pending row is not served; the sibling PR that creates the target moves the row to `Active` in the same PR. A unit test fails if a pending row's target route now exists (so nobody forgets). Until then the old page keeps working and the menu item points at the old path (the "Until S7 ships" cells above).

**Mechanism:** `LegacyRedirectMiddleware` in `Features/Shell/`, registered in `Program.cs` right after `SiteRequestLocalizationMiddleware` and **before** `app.UseRouting()` (static files are endpoints there, `MapStaticAssets`, so they are not in the way). The site's sign-in wall is the authorization fallback policy (`SiteAccessRequirement`), which runs at `UseAuthorization`, so an old link shared with a signed-out visitor goes to the new URL first, then through the wall with the right `returnUrl`. Rules are pure functions `(path, query) -> target or null` (unit-testable). Each hit is tagged for the existing request log: `RequestLog.RouteOf` (`Traffic/RequestLog.cs`) today reads the route only from the matched endpoint, and a request answered before routing has none, so S3-b adds one `HttpContext.Items` key `RequestLog.RouteOverride` that `RouteOf` reads first; the middleware sets it to `legacy:<old pattern>`. The owner sees in Admin Traffic which old URLs are still used before deleting a rule. Targets are built from constants and validated tokens (kingdom ints, tags escaped with `Uri.EscapeDataString`); no user-supplied host or path is ever used, so there is no open redirect.

### 4.5 Code changes in navigation

- `SiteNavigation`: new record `NavItem(Key, Href, LabelKey, GateKey, Prefixes[])` and `NavTab(Id, Href, LabelKey, IconId, Items[])`. Active item = longest matching prefix of the request path (so `/kvk/matchups` marks Pairings and `/alliances/12/NAM` marks Intel Search, while `/alliance` marks Alliance). `TabOfSection` and `IsKnownSection` are replaced by `Resolve(path) -> (tabId, itemKey)?`.
- `ShellModelFactory.HiddenSectionsAsync` becomes `HiddenGatesAsync` and returns gate keys; `SiteSearch` no longer calls it (search checks gates itself, section 5.6). On failure the gated items are hidden, as today.
- **Links to previewable pages use `IAccessService.CanOpenAsync` (S1 §6.2), not `CanAsync`.** `CanOpenAsync` is true for `Allowed` or `Preview`, so a menu item, quick chip, Home field or search box that leads to a previewable page (player, alliance, kingdom, KvK pairings, sign-ups) stays visible to a signed-out visitor when its key is at `preview`. `HiddenGatesAsync` hides an item only when `CanOpenAsync` is false. `CanAsync` stays for actions that need full access.
- `ShellModel`: drops `More` and `Section`/`SectionInMenu`; adds `ActiveItem`, `NewDots` (set of item keys), `ChangelogDot` (bool).
- `_Layout.cshtml`: remove the More sheet and `moreTab`; add the sub-nav strip; avatar popover holds the account links; footer links change; tab bar loops over all tabs.
- `_NavIcon.cshtml`: add `gift` and `alliance`; keep `home`, `scout`, `kvk`; delete `events`, `more` (fix plan §2.3).
- **Move first, then delete.** `Features/Scout/` holds two pieces that live pages still use: `Views/Scout/_HistoryFold.cshtml` with `HistoryFoldVm.cs` (drawn by `Players/Views/Players/Profile.cshtml`, `Alliances/Views/Alliances/Details.cshtml` and `Kingdoms/Views/Kingdoms/Details.cshtml`) and `ScoutHubBuilder` (injected into `PlayersController`, `AlliancesController`, `KingdomsController`). S3-c2 moves `_HistoryFold` and `HistoryFoldVm` to `Features/History/` (views referenced by the new path) and removes the `ScoutHubBuilder` parameter from the three controllers once their index/search actions are gone. `_LookupForm` is still drawn on the player profile (not-found state) and on alliance details; both are replaced by a small `Intel/_SearchField` partial (one field posting to `/intel`) in the same PR.
- Then delete: `Features/Scout/**`, `Events/Views/Events/Hub.cshtml` and `_KingdomGo.cshtml` (when S7 lands), `Kvk/_KvkGo` and `Features/KingdomGoFormVm.cs` (after the kingdom picker replaces both uses on `Kvk/Index.cshtml`), the `Go`, `Lookup`, `Search`, `Suggest` actions and their views (`Players/_LookupForm`, `Players/Search`, `Alliances/_LookupForm`, `_SearchForm`, `Search`, `Views/Shared/_SearchSuggest.cshtml`), `Scout.*`/`Nav.Scout`/`Nav.Events`/`Nav.More` resource keys. Delete `Fixtures` and tests that assert them (section 11). A build-time check (the existing view-compilation in Release) catches any partial left pointing at a deleted path.
- `PlansController`: when `nav.plans_page_enabled` is false, 302 to `/account`; the footer link goes away either way. Admin plan assignment is untouched.
- Home (until batch I): replace the three search panels with one `<form action="/intel" method="get">` search field and the existing War Room; keep everything else.

### 4.6 Wording (English; Arabic added to the `.ar.resx` in the same PR)

| Key | Text |
|---|---|
| `Nav.Home` | Home |
| `Nav.Tab.Today`, `Nav.Tab.Codes`, `Nav.Tab.Alliance`, `Nav.Me`, `Nav.WarRoom`, `Nav.MemberActivity`, `Nav.Appearance` | see the fix plan §2.13 (English and Arabic) |
| `Nav.Intel` | Intel (not used as a tab label; the tab is `Nav.Scout` "Scout") |
| `Nav.Kvk` | KvK (existing key; Arabic stays "حرب الممالك") |
| `Nav.Tab.Kvk` | KvK (same in every language; tab bar only) |
| `Nav.Alliance` | Alliance |
| `Nav.Tools` | Tools |
| `Nav.Search` | Search |
| `Nav.Compare` | Compare |
| `Nav.Targets` | My targets |
| `Nav.MyAlliance` | My alliance |
| `Nav.Pairings` | Pairings |
| `Nav.Schedule` | Schedule |
| `Nav.WhatsNew` | What's new |
| `Nav.Main.SubNav` | Pages in {0} |
| `Alliance.Pick.Title` | Pick your alliance |
| `Alliance.Pick.Body` | Pick your alliance to open this tab. Search for it below, then press Set as mine. |

---

## 5. Design: unified search

### 5.1 Faces

| Face | Route | When |
|---|---|---|
| **Spotlight** (dialog) | opened by the header button, the phone round button, `/`, `Ctrl/Cmd+K`; fetches `/intel/suggest` | quick jump |
| **Intel page** | `GET /intel` | full results, filters, chips, recents, pinned |
| **Kingdom picker** | partial `K/_KingdomPicker` | KvK landing, Schedule kingdom switch, Compare; fetches `/intel/suggest?type=kingdoms` |

Both fragments and the page are produced by one service, `UnifiedSearch` (replaces `SiteSearch`). The spotlight form's action becomes `/intel` so Enter with nothing chosen goes to the full page; without scripts the buttons are plain links to `/intel`.

### 5.2 Intel page layout

Desktop (at least 1024 px), top to bottom:
1. Page header: "Intel" and the lede "Find any player, alliance or kingdom."
2. Search field (large, `type=search`, `dir=auto`, `maxlength=100`, placeholder "Name, tag, governor ID or kingdom number") and a Search button.
3. **Type chips** (radio group): All, Players, Alliances, Kingdoms. Each shows a count after a search (`Players 42`).
4. **Filters row**: Kingdom, Alliance tag, Power from/to, TC from/to, then "Clear filters". Chips that do not apply to the chosen type are disabled with a tooltip "Not used for alliances". Active filters repeat as removable chips above the results.
5. **Quick chips** (when the query is empty): My alliance, My kingdom, KvK opponent, Opponent's top alliance. Each fills the filters (My alliance = kingdom plus tag from `MeContext`; opponent chips need S5 and are hidden until S5 provides `IKvkOpponent`). A chip with no data is hidden, never disabled-empty.
6. **Recents** (empty query): up to `search.recents_max` rows, each with a remove (x) button and a "Clear all" link. Beside it **Pinned targets**: S4 supplies `IMyTargets` (top 5); until then the block is not drawn.
7. **Results**: grouped sections in "All", a single list in a typed view. Paged (10 per page default, from `ListPageSize`).

Phone: the search field is sticky under the header; type chips scroll horizontally; **Filters** is a button that opens a bottom sheet (existing `K/_Sheet` contract) with the same fields, "Apply" and "Clear"; the count of active filters shows on the button ("Filters 2"). Result rows are 64 px tall, full width.

### 5.3 Result rows

| Type | Row |
|---|---|
| Player | avatar initial, nickname, `[TAG]` isolate, line: `K1241 · TC 30 · 1.2M`. Opted-out players never appear. |
| Alliance | tag chip, name, line: `K1241 · 98 members · 4.1B` |
| Kingdom | `Kingdom 240`, name if known, line: `#7 by power · 1.9B · 2,310 players · vs K241 (KvK)` and, when the stored snapshot is old, `as of 3 Dec` |
| Live ID | "Not in our records yet. Look up ID 12345678 live" with a "Live" badge (section 5.5) |
| Alliance by exact form | "Open [NAM] in kingdom 240" (live if not stored) |

A slot at the row end (`Intel/_RowActions`) is empty in S3; S4 puts Track and Compare buttons there.

### 5.4 Query parsing

Run in this order on the trimmed, 100-character-capped text:

1. **Governor ID**: `IdParsing.TryParseGovernorId` succeeds. Row "Open player {id}" first (stored or live).
2. **Alliance exact form**: matches `^(?:k)?(\d{1,5})\s*[/\s]\s*\[?([^\]\s]{1,24})\]?$` (for example `240 NAM`, `K240/NAM`, `240 [NAM]`) or the reverse `NAM 240`. Row "Open [NAM] in kingdom 240". This replaces `/alliances/lookup`.
3. **Kingdom number**: all digits, 1 to 5 characters, or `k`/`#` plus digits. Tested before the minimum length, so kingdoms 1 to 9 work (same rule as today).
4. **Text**: needs at least `SearchMinChars` characters (existing setting, default 2). Players: ID or uid equal, name equals, name prefix, ngram full text (existing `PlayerOrder`). Alliances: tag equals, tag prefix, name prefix, full text (existing `AllianceOrder`).

With **filters and no text** the search is allowed ("TC 25+ in K240, power over 50M"): it lists players by power descending. A filter-only search needs at least one of Kingdom or Alliance tag, so the scan stays bounded (otherwise the page asks the visitor to add a kingdom or alliance).

### 5.5 Live ID lookup

Shown only when all hold: the text is a valid governor ID; no stored row matches it; the player is not opted out (`IPlayerPrivacy.IsOptedOutAsync`, S1); gate `player.lookup` is Allowed; feature `search.live-lookup` is Allowed for the visitor; the setting `search.live_lookup_enabled` is on. The row links to the existing profile `/players/{id}`, which already does the live fetch through `PlayerService` with `LiveApiRateLimiting.PolicyName` and the interactive daily reserve. If the player is on the removal list the row reads "This player asked to be removed." and links nowhere.

### 5.6 States

| State | What the visitor sees |
|---|---|
| Idle, empty query | recents, pinned, quick chips, hint "Type at least {min} characters, or a governor ID." |
| Too short | hint line only, no request sent |
| Loading | after 200 ms, three skeleton rows; `aria-busy=true` on the results region |
| Results | groups with counts; status text for screen readers "{n} results" (existing plural keys) |
| Empty | "No match for "{q}". Check the spelling, search by governor ID, or remove filters." with a "Clear filters" button when filters are on; for a digit-only query also the live row |
| Hidden results because of a TC filter | line "{n} players have no stored TC level and are hidden while a TC filter is on." |
| Error / busy (fragment 429 or 5xx) | "Search is having trouble. Try again in a moment." with a Retry button; the form still submits to the full page, which works without scripts |
| Gate asks for sign-in | one row per such type: "Sign in to search players" linking to `/signin?returnUrl=...` (today the group just disappears) |
| Gate hidden or off | the type chip and its results are not drawn |
| No access (site wall `RequireSignIn`, signed out) | the sign-in page, as for every page; search is not part of the S1 read-only preview |

### 5.7 Keyboard and phone behaviour

| Input | Behaviour |
|---|---|
| `/` (no field focused), `Ctrl/Cmd+K` | open the spotlight; focus and select the input |
| Down / Up | move the highlighted option (wraps); `aria-activedescendant` follows |
| Home / End | first / last option |
| Enter | open the highlighted option, else submit to `/intel?q=` |
| Delete or Backspace on a highlighted **recent** | remove that recent |
| Esc | close; focus returns to the opener |
| Tab | moves to the "See all results and filters" link, then the close button (focus stays inside the dialog) |
| IME composition | ignored until it ends (existing `isComposing` guard) |
| Intel page | the field is autofocused only when the device has a hover pointer (no keyboard pop-up on phones); chip group uses arrow keys; `/` focuses the field |

Phone: the spotlight dialog is full screen below 640 px, the input is 16 px or larger (no iOS zoom), `enterkeyhint=search`, results scroll inside the dialog, the dialog closes on back gesture (history entry pushed while open). RTL: input `dir=auto`, `[TAG]` isolated with `bdi dir=ltr` (existing `SpotlightText`), numbers `dir=ltr`, chevrons mirrored by CSS logical properties.

The debounce is `search.debounce_ms` (default 150), passed to the script as `data-delay`; the script keeps stale-answer protection (sequence number plus `AbortController`).

### 5.8 Wording

| Key | Text |
|---|---|
| `Intel.Title` | Scout (fix plan N4) |
| `Intel.Lede` | Find any player, alliance or kingdom. |
| `Search.Placeholder` | Name, tag, governor ID or kingdom number |
| `Search.Type.All` / `.Players` / `.Alliances` / `.Kingdoms` | All / Players / Alliances / Kingdoms |
| `Search.Filters` | Filters |
| `Search.Filter.Kingdom` / `.Alliance` / `.PowerFrom` / `.PowerTo` / `.TcFrom` / `.TcTo` | Kingdom / Alliance tag / Power from / Power to / TC from / TC to |
| `Search.Filter.NotForType` | Not used for {0} |
| `Search.Filter.NeedScope` | Add a kingdom or an alliance tag to search by filters alone. |
| `Search.Recents` | Recent searches |
| `Search.Recents.Clear` | Clear all |
| `Search.Recents.Remove` | Remove {0} from recent searches |
| `Search.Live.Row` | Not in our records yet. Look up ID {0} live |
| `Search.Live.Badge` | Live |
| `Search.Live.Removed` | This player asked to be removed. |
| `Search.OpenAlliance` | Open [{0}] in kingdom {1} |
| `Search.Empty` | No match for "{0}". Check the spelling, search by governor ID, or remove filters. |
| `Search.NoTc` | {0} players have no stored TC level and are hidden while a TC filter is on. |
| `Search.SignInFor` | Sign in to search {0} |
| `Search.Error` | Search is having trouble. Try again in a moment. |
| `Search.SeeAll` | See all results and filters |
| `Search.AsOf` | as of {0} |
| `Search.Kingdom.Line` | #{0} by power · {1} · {2} players · vs K{3} (KvK) |

---

## 6. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is `0051`): `0071_search_filters.sql` and `0072_user_recent_search.sql` (S3-c), `0067_changelog.sql` (S3-d, both tables of 6.3).

### 6.1 `0071_search_filters.sql` (changes to existing search tables)

```sql
ALTER TABLE search_players
    ADD COLUMN tc_level INT NULL AFTER power,
    ADD KEY ix_search_players_kid_power (kid, power),
    ADD KEY ix_search_players_tag_power (alliance_tag, power),
    DROP KEY ix_search_players_kid;
ALTER TABLE kingdom_snapshots
    ADD KEY ix_kingdom_snapshots_day_power (day, power);
```

Index choice: a filter-only search is always scoped by kingdom or alliance tag (5.4), so `(kid, power)` serves "kingdom, by power" and `(alliance_tag, power)` serves "tag, by power" (tag alone or tag plus kingdom). No bare `power` index: nothing unscoped sorts by power, and `search_players` is the most-written table (every stored copy upserts into it), so every extra index costs on each write. The existing `ix_search_players_kid (kid)` becomes redundant and is dropped in the same migration. `search_alliances` gets no new index (its primary key `(kid, tag)` already serves the kingdom filter; alliances are never filter-only).

`SearchIndex.AddPlayer` reads the player's town-center level (`PlayerDto.TownCenterLevel`) into a new `PlayerRow.Tc`, and the `"alliance"` case of `SearchIndex.Collect` reads it for every roster member (`RosterMemberDto.TownCenterLevel`, filled by the `members_full` roster call), which is where most TC values come from. Board rows (`ranks`, `kingdom`) carry no TC. The upsert uses `tc_level = COALESCE(new.tc_level, search_players.tc_level)`, so a row without TC never clears a known value. Existing rows fill as stored copies are re-indexed; after deploy the owner presses **Rebuild search** once (existing admin button, `SearchRebuildJob`) to backfill from stored copies. No API call is made. Until a row has a value, TC-filtered searches skip it and say so (section 5.6).

### 6.2 `0072_user_recent_search.sql`

```sql
CREATE TABLE user_recent_search (
    user_id BIGINT NOT NULL,
    kind VARCHAR(10) NOT NULL,          -- player | alliance | kingdom
    ref_key VARCHAR(40) NOT NULL,       -- governor id, "kid/TAG", or kid
    label VARCHAR(100) NOT NULL,        -- display name at the time
    used_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (user_id, kind, ref_key),
    KEY ix_user_recent_search_used (user_id, used_utc),
    CONSTRAINT fk_user_recent_search_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Written by `POST /intel/recent` (antiforgery, rate limited, body: kind, ref_key) when the visitor opens a result; the server re-reads the label from the index (never trusts the client's text). Trimmed to `search.recents_max` rows per user on write. Deleted with the account (cascade) and by "Clear all". Retention: rows older than `search.recents_retention_days` (default 90) are deleted by the existing daily maintenance job. Signed-out visitors keep the same list in `localStorage` key `kc.recents.v1` (same cap, never sent to the server). At display time every player recent is re-checked against the removal list (opt-out, M3): a removed player's recent is dropped from the list and deleted.

### 6.3 `0067_changelog.sql`: `changelog_entries` and `user_nav_seen`

```sql
CREATE TABLE changelog_entries (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    published_utc DATETIME(6) NOT NULL,      -- future value = scheduled, hidden until then
    is_published TINYINT(1) NOT NULL DEFAULT 0,
    kind VARCHAR(16) NOT NULL,               -- a value from setting changelog.kinds
    nav_item VARCHAR(40) NULL,               -- menu item key that gets a dot, or NULL
    link_href VARCHAR(200) NULL,             -- internal path starting with "/", validated
    titles JSON NOT NULL,                    -- {"en":"..","ar":".."}
    bodies JSON NOT NULL,                    -- {"en":"..","ar":".."}
    announced_utc DATETIME(6) NULL,          -- set once when ChangelogEntryPublished is raised
    created_by BIGINT NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_changelog_published (is_published, published_utc, id),
    KEY ix_changelog_announce (is_published, announced_utc, published_utc),
    KEY ix_changelog_nav (nav_item, published_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE user_nav_seen (
    user_id BIGINT NOT NULL,
    nav_key VARCHAR(40) NOT NULL,            -- menu item key, or "changelog"
    seen_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (user_id, nav_key),
    CONSTRAINT fk_user_nav_seen_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

`titles` and `bodies` follow the stored-text pattern already used for event type names and `LocalizedSiteNames`: two flat dictionaries keyed by culture (two maps, not one nested map, so each is passed straight to the existing `LocalizedText.Pick(IReadOnlyDictionary<string,string>, CultureInfo)` in `Features/Events/EventType.cs`), picked with its fallback (current culture, then language, then default culture, then English). Any language in `EnabledCultures` can have text; the admin form shows one tab per enabled language. The migration seeds one published entry ("A new menu and one search", English and Arabic, `nav_item = intel.search`) so the dot can be seen on first deploy. No entry text is hardcoded in views.

Signed-out visitors: cookie `kc_seen` (path `/`, `SameSite=Lax`, `Secure`, one year, `HttpOnly`: only the server reads it), value `key:epochMinutes;key:epochMinutes`, at most 20 keys and 600 bytes (oldest dropped). It stores nothing personal. It is listed on the privacy page by S8.

---

## 7. Services and logic

### 7.1 `UnifiedSearch` (replaces `SiteSearch`)

```csharp
public enum SearchType { All, Players, Alliances, Kingdoms }
public enum SearchMode { Suggest, Page }
public sealed record SearchFilters(int? Kid, string? AllianceTag, long? PowerMin, long? PowerMax, int? TcMin, int? TcMax);
public sealed record SearchRequest(string Query, SearchType Type, SearchFilters Filters, int Page, SearchMode Mode);
public sealed record SearchHit(string Kind, string Title, string? Tag, string? Meta, string Href, bool Live, string RefKey);
public sealed record SearchGroup(string Kind, IReadOnlyList<SearchHit> Hits, long Total, string? Notice);
public sealed record SearchResult(string Query, bool TooShort, bool NeedScope, IReadOnlyList<SearchGroup> Groups,
                                  IReadOnlyList<SignInPrompt> SignIn, int HiddenNoTc);
public interface IUnifiedSearch { Task<SearchResult> RunAsync(SearchRequest request, CancellationToken ct); }
```

Rules:
- **Gates:** per type, `IAccessService.GateAsync`: Allowed, show; SignIn or Plan needed, add a `SignInPrompt` instead of results; Hidden, skip. An unreadable gate is closed (as today). Whether the search box itself is drawn uses `CanOpenAsync` (section 4.5).
- **`preview` on a search key (note for the owner).** Search, suggest, compare and lookup are not `[Previewable]` actions (S1 §6.4: only endpoints with `[Previewable(key)]` run the preview path). So setting `player.lookup` (or `alliance.lookup`) to `preview` lets a signed-out visitor open a shared player page as a preview, but their search and suggest for that type return the sign-in prompt (`NeedsSignIn`). The admin Feature access page shows this line under the two keys.
- **Size:** `Suggest` returns `search.suggest_per_group` hits per group (existing `SearchSuggestResults`, default 8); `Page` uses `ListPageSize` rows per page and the existing reach cap `SearchMaxResults` (100). In "All" page mode each group shows `search.all_group_size` (default 5) with a "See all {n}" link that switches the chip.
- **Group order for All:** governor-ID-shaped query: Players, Alliances, Kingdoms; kingdom-number-shaped: Kingdoms, Players, Alliances; alliance-exact form: Alliances, Players, Kingdoms; otherwise Players, Alliances, Kingdoms.
- **Player SQL** keeps the existing `PlayerOrder` ranking and `VisiblePlayer` clause (opt-out and removals are checked at read time). Filters add `AND kid = @kid AND alliance_tag = @tag COLLATE utf8mb4_0900_ai_ci AND power BETWEEN @pmin AND @pmax AND tc_level BETWEEN @tmin AND @tmax`; filter-only searches order by `power DESC, governor_id`. All values are parameters.
- **Alliance SQL** keeps `AllianceOrder`; filters: kid, power range.
- **Kingdom hits:** candidates are kingdom numbers whose decimal text starts with the query (from the latest rows of `kingdom_snapshots`, at most `search.suggest_per_group`), plus the exact number whether stored or not, plus name matches from `kvk_matchups.name`. `BrowseOtherGate.BlockedAsync` drops kingdoms the visitor may not open. Preview facts come from one query: latest `kingdom_snapshots` row per kingdom (power, player count, alliance count, day), the rank as `1 + COUNT(rows of the same day with higher power)` (index `ix_kingdom_snapshots_day_power`), and the KvK opponent from `kvk_matchups` (`kid = k OR opponent_kid = k`). A snapshot older than `search.kingdom_preview_max_age_days` (default 3) shows "as of {date}"; no row shows only "Kingdom N".
- **No API calls** for suggestions or results, ever. The only live call is the user's own tap on a live row (section 5.5).
- **Page caching:** results are never cached (`no-store` on the fragment, as today).

### 7.2 Other new services

| Service | Job |
|---|---|
| `RecentSearches` | read, add, remove, clear for a user; re-checks opt-out when reading |
| `LegacyRedirects` | the two rule lists and `TryMap(path, query)`; used by the middleware |
| `ChangelogService` | list published entries (keyset paging by `published_utc DESC, id DESC`), admin CRUD, validation |
| `NavDots` | per request, given the user (or cookie) and the visible items, returns the set of item keys with a dot and the `changelog` flag |

### 7.3 Dot rules

An item key `K` has a dot for a visitor when there is at least one entry with `is_published`, `nav_item = K`, `published_utc <= now`, `published_utc >= now - changelog.dot_days` (default 14), and `published_utc > seen(K)`, where `seen(K)` is the visitor's `user_nav_seen` row (or cookie value). A tab shows a dot when any of its items does. The **What's new** link (avatar menu and footer) shows a dot when any published entry has `published_utc > seen("changelog")` within the same window.

Clearing: when a full HTML GET returns 200 for a page whose active item is `K` **and `K` currently has a dot**, the shell upserts `seen(K) = now` (or rewrites the cookie). A page without a dot writes nothing, so a normal page view costs no write. The dot is still drawn on **that** response (so the visitor sees it once more on arrival, then it is gone next time). Visiting `/changelog` sets `seen("changelog") = now`. Prefetches, HEAD requests and fragment fetches never clear. One cheap query per page: entries within the window, cached per request and for 60 seconds in memory (setting `changelog.cache_seconds`).

### 7.4 Domain events

| Event | Raised by | Handled by |
|---|---|---|
| `ChangelogEntryPublished(id, kind, navItem)` | `ChangelogService` when an entry becomes visible (on save with a past date, and by a minute-tick job for scheduled entries) | S6 `Notifier` may offer an optional "What's new" push (off by default); S3 itself handles it by clearing the dot cache |
| `SiteSettingsChanged` (existing) | settings save | clears the nav and search settings snapshot |

A small job `ChangelogPublishJob` (leader only, every minute, existing job host and a `job_status` row like the other jobs) finds entries with `is_published = 1 AND announced_utc IS NULL AND published_utc <= now`, and for each runs `UPDATE changelog_entries SET announced_utc = now WHERE id = @id AND announced_utc IS NULL`; only when that changes one row does it raise the event. This marker is race-free on two nodes and handles entries scheduled out of id order (`job_status` has fixed columns and no place for a high-water mark). Saving with a past date uses the same claim-then-raise step at once. Un-publishing and re-publishing an entry does not announce it again.

### 7.5 Changelog page `/changelog`

Reverse chronological list, grouped by month ("December 2026"). Entry: kind badge (New, Improved, Fixed, Removed; the kinds list is a setting), title, body (plain text: blank line = paragraph, lines starting `- ` = bullet; everything HTML-encoded, links are not auto-linked), date, optional "Try it" button to `link_href`. Filter chips by kind. Keyset paging, `changelog.page_size` entries per page (default 20). States: loading (server rendered, none), empty ("Nothing here yet. Check back soon."), no access (gate page), error (standard error page). Signed-out visitors see it when audience allows (below). `<meta name=robots content=index>`; entries have anchors `#e{id}` and share links.

### 7.6 Admin: Changelog page

`/admin/changelog` (new `AdminChangelogController`, placed under the **Community** category now; S8 may move it). List with filters (draft, scheduled, published), a "New entry" form: kind, publish date and time (UTC, with "Publish now"), menu item select (the nav table, "None"), link (checked: must start with `/`, not `//`, no scheme, max 200), one tab per enabled language with title (max 120) and body (max 4000). Save as draft or publish. A yellow warning on save when an enabled language has no text ("Arabic text is empty; Arabic visitors will see English"), as in overhaul 4.10. Delete asks for confirmation. Every change is written to the audit log.

---

## 8. Admin settings

New keys are registered in S2's settings catalog (`SettingDef` list `NavSearchSettings`, catalog naming: lower case, dotted, `_` between words) and shown on admin **Settings**, new section "Navigation, search and changelog", and on All settings. Rows marked "existing" are today's `SiteSettings` properties; they keep their place and name in code (the dotted name is only their label here).

| Key | Admin page | Type | Default | Meaning |
|---|---|---|---|---|
| `nav.legacy_redirect_mode` | Settings > Navigation | `auto`/`temporary` | `auto` | `auto` = 301 for fixed targets, 302 for the rest; `temporary` = every legacy redirect is 302 (use for a safe first week) |
| `nav.plans_page_enabled` | Settings > Navigation | bool | false | when off, `/plans` goes to `/account` and no link points at it |
| `nav.subnav_strip` | Settings > Navigation | bool | true | show the phone sub-nav strip |
| `nav.tabbar_search_button` | Settings > Navigation | bool | true | the round search button above the tab bar |
| `search.min_chars` (existing `SearchMinChars`) | Settings > Search | int 1-10 | 2 | text shorter than this waits |
| `search.max_results` (existing `SearchMaxResults`) | Settings > Search | int | 100 | reach cap across pages |
| `search.suggest_per_group` (existing `SearchSuggestResults`) | Settings > Search | int 1-20 | 8 | spotlight rows per group |
| `search.all_group_size` | Settings > Search | int 1-20 | 5 | rows per group in the "All" page view |
| `search.debounce_ms` | Settings > Search | int 50-1000 | 150 | typing delay before a suggest request |
| `search.recents_max` | Settings > Search | int 0-50 | 10 | recents kept per user (0 turns recents off) |
| `search.recents_retention_days` | Settings > Search | int 0-365 | 90 | older recents deleted (0 keeps them) |
| `search.filters_enabled` | Settings > Search | bool | true | show the filters row |
| `search.filter_tc_ceiling` | Settings > Search | int | 60 | highest TC level a filter field accepts |
| `search.filter_only_needs_scope` | Settings > Search | bool | true | a filters-only search needs a kingdom or alliance tag |
| `search.live_lookup_enabled` | Settings > Search | bool | true | show the live ID row |
| `search.kingdom_preview_max_age_days` | Settings > Search | int | 3 | older snapshots show "as of" |
| `search.skeleton_delay_ms` | Settings > Search | int | 200 | wait before skeleton rows |
| `changelog.enabled` | Settings > Changelog | bool | true | page, link and dots on or off |
| `changelog.kinds` | Settings > Changelog | list | new, improved, fixed, removed | allowed kinds; labels are resource keys `Changelog.Kind.{kind}` |
| `changelog.dot_days` | Settings > Changelog | int 0-90 | 14 | how long a dot can show (0 turns dots off) |
| `changelog.page_size` | Settings > Changelog | int 5-100 | 20 | entries per page |
| `changelog.cache_seconds` | Settings > Changelog | int 0-600 | 60 | in-memory cache of the dot query |
| Feature key `search.live-lookup` | Admin > Feature access | audience | `signed-in` | who may see the live row (can be assigned to a tier later) |
| Feature key `changelog.view` | Admin > Feature access | audience | `preview` (S1) | who may open `/changelog` |
| Feature key `intel.search` | Admin > Feature access | audience | `everyone` | who may open `/intel` (type results still follow `player.lookup` and `alliance.lookup`) |
| Changelog entries | Admin > Changelog | table | seeded 1 entry | content, section 7.6 |

The per-IP limiter (`SuggestionPermitsPerMinute`, existing) keeps limiting `/intel/suggest`; S1 switches signed-in visitors to a per-user key.

---

## 9. Access and privacy

| Thing | Rule |
|---|---|
| New feature keys | `intel.search`, `search.live-lookup`, `changelog.view` (added to `FeatureCatalog` with `Feature.<key>.Name/.Description` resource keys). Menu items use the item's `GateKey`. `me.dashboard` (S1 key table, owner S3, default `signed-in`, not previewable; gates S9's personal Home) is added to `FeatureCatalog` by **whichever of S3-a or S9-a lands first**; the other PR checks the row exists and adds nothing. The Home tab itself stays ungated (`none`). |
| Audiences | `everyone`, `signed-in`, `owner`, `off`, `plan:<key>` (so the live row can sit behind a supporter tier later), and S1's `preview` for the changelog |
| Opt-out (M3) | Every player list (results, suggestions, recents, pinned) goes through S1's `IPlayerPrivacy`: `UnifiedSearch` carries `[ListsPlayers(PrivacySurface.Search)]` (and `Suggest` for the spotlight) and keeps the `VisiblePlayer` SQL guard; `RecentSearches` uses surface `Search`. A removed player's recent is deleted when seen. A live lookup of a removed ID is refused. |
| Sensitive data | Results show no shield, burn or location data. |
| Personal data stored | `user_recent_search` (what the user opened), `user_nav_seen` (which pages they saw), cookie `kc_seen`, browser key `kc.recents.v1`. All deleted with the account. Recents are never read by anyone else and never used for analytics. |
| Privacy catalog (S8 M2) | S3-c adds `StoreDescriptor`s `user_recent_search` (Table, group activity, retention `setting:search.recents_retention_days`, user-clearable, `IPrivacyStore` `RecentSearchesPrivacyStore`) and `kc.recents.v1` (BrowserKey, browser, cleared by "Clear all"); S3-d adds `user_nav_seen` (Table, activity, retention account, user-clearable, `IPrivacyStore` `NavSeenPrivacyStore`), `kc_seen` (Cookie, browser, one year) and `changelog_entries` ("not personal"). `search_players.tc_level` is a column of an existing "players" store. S3-d also registers an `ILocalizedTextSource` `changelog` (title and body per enabled language of every published entry) for S8's Languages page. |
| Abuse | `/intel/recent` is POST with antiforgery, rate limited, accepts only `kind` and `ref_key` and re-reads the label. `link_href` is validated server side. Changelog text is HTML-encoded on output. Redirect targets are built from constants. |

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| Search index empty or being rebuilt | results are fewer; a notice "Search is catching up" shows while `SearchRebuildJob` runs (read from `job_status`) |
| MightPulse down | search is unaffected (stored data only); a live row opens the profile page, which shows its normal "temporarily unavailable" state |
| Access store unreadable | gates closed: no typed results, menu items gated by it hidden, page still renders |
| Changelog query fails | no dots, `/changelog` shows the standard error; the rest of the page renders |
| Player renamed or moved | the index holds the last stored name and kingdom; a recent shows the label at the time but opens the live profile by ID |
| Alliance tag reused in another kingdom | alliance recents and exact-form rows carry both kingdom and tag |
| Kingdom with no snapshot | row shows only "Kingdom N" and still opens |
| Old cached page calls `/players/suggest` or `/search/suggest` | 308 to `/intel/suggest` keeps it working |
| Bookmarked `/scout?type=alliances&compare=1&a=..` | redirected to `/intel/compare` with the same values |
| Very long or odd input | capped at 100 characters, control characters stripped (existing `SearchSuggestVm.Clean`), all SQL parameterised; a LIKE pattern escapes `%` and `_` |
| Dot cookie full or blocked | no dots for that visitor; never an error |
| Arabic digits in filters | normalised to ASCII digits before parsing |
| Two tabs open | dots clear on the next full page load |
| Redirect loop risk | targets are never legacy sources; a unit test walks every rule's target through the matcher and expects `null` |

---

## 11. CI tests back on (J11)

### 11.1 What must be green first

`RUN_TESTS` is `false` today. It is switched on only after all of this:

1. **Dry-run switch.** `image.yml` gains a `workflow_dispatch` input `force_tests` (boolean, default false). Three conditions change:
   - `test`: `(vars.RUN_TESTS != 'false' || inputs.force_tests)` added to its `if`.
   - `build`: today any manual run pushes the image, because the push flag is `github.event_name != 'pull_request'` (a branch run pushes `:sha-…` and `:unpublished`, a main run pushes `:latest`). The `docker/build-push-action` `push:` becomes `${{ github.event_name != 'pull_request' && !inputs.force_tests }}`, so a forced test run builds but never publishes an image.
   - `deploy`: `&& !inputs.force_tests` is added, so a forced run started on `main` by mistake can never deploy.
   For `push` and `pull_request` events `inputs.force_tests` is empty (false), so nothing else changes; the `changes` job already counts a manual run as code. This lets the branch prove itself without flipping the repository variable.
2. **Fix the stale tests** of removed or moved pages (list below) so the main suite is green.
3. **Main suite green, three forced runs in a row** on the PR branch (`dotnet test Kingshot-Utils.Tests -c Release`, two threads). Includes the `[NodeFact]` script tests (Node 22).
4. **Journeys green, three times in a row**, phone and desktop, English and Arabic (`Kingshot-Utils.Journeys`).
5. **Total time** under the job's 45 minute timeout (target under 15 minutes).
6. Only then: `gh variable set RUN_TESTS --body true` (or delete the variable), and say so in the PR. The owner is told, since it changes what gates a merge. "Protect main" stays non-strict.

### 11.2 Tests that must change with this work

| Test | Change |
|---|---|
| `Features/SiteNavigationTests.cs`, `ShellTests.cs` | rewrite for five new tabs and item keys, longest-prefix active item |
| `Features/ScoutHubTests.cs`, `ScoutFormsTests.cs` | delete; replaced by Intel tests |
| `Features/SearchPagesTests.cs`, `SearchPagingTests.cs`, `SearchSuggestTests.cs`, `SearchTests.cs`, `V2/SearchTests.cs` | port to `/intel` and `/intel/suggest`; keep the assertions on ranking, paging, opt-out |
| `Events/EventHubTests.cs`, `EventsTabTests.cs`, `EventPagesTests.cs` | stay until S7; then redirect assertions |
| `History/WatchlistTests.cs`, `QuietMembersTests.cs`, `WatchlistQueryCountTests.cs` | stay until S4; then redirect assertions |
| `Features/HomePageTests.cs`, `HomeDPageTests.cs`, `PublicHomePagesTests.cs`, `Accounts/PersonalHomeTests.cs` | the three search forms are gone |
| `Pages/RouteCatalog.cs`, `EveryRouteTests.cs` | remove deleted routes, add `/intel`, `/intel/suggest`, `/intel/compare`, `/alliance`, `/changelog`, `/admin/changelog` |
| `Features/Batch6AccessibilityTests.cs` | tab bar and sub-nav landmarks |
| `Js/CoreMenuTests.cs` and spotlight script tests | More-sheet logic removed; recents and Delete key added |
| Journeys `MenusJourney`, `V2ShellJourneys`, `PublicHomeJourney`, `ScoutPagesJourney`, `V2SpotlightJourneys`, `FindPlayerJourney`, `PublicAccountJourney` | retarget to the new menu and search |
| `Fixtures/service-registrations.txt` / `ServiceRegistrationOrderTests` | regenerate (new services) |

### 11.3 Known flaky or fragile tests (from git history)

| Area | History | Guard |
|---|---|---|
| Traffic time-limit tests (`Admin/TrafficBoundsTests`, `Speed/*`) | still flaky under load (commit `0cd87257`) | already in the non-parallel `TimingSensitive` collection; keep every new timing test there |
| Claim-run worker ticks (`GiftCodes/ClaimRunWorkerTests`, `ParkedTickAsync`) | a tick that did not land waited two minutes (`75da8fd8`) | the helper now advances the fake clock again; no real sleeps in new tests |
| Watchlist query count (`History/WatchlistQueryCountTests`) | count flake fixed in #171 | assert on the bound, not an exact count |
| Proxy import and shared Home claim locks (`RedeemProxyList`, `HomeServiceTests`) | fixed in #101 | do not share static locks across tests |
| MySQL connect timeouts, hung tests | memory pressure in the test process (#123, `SiteFactory` disposal), MySQL on the host network, `--skip-name-resolve`, `max-connections=500` | keep two threads; if a "Connect Timeout" appears, look at memory first |
| `ServiceRegistrationOrderTests` snapshot | OS-specific line endings (#171) | fixture is normalised; regenerate on Linux |
| `A_disposed_site_is_freed` | Linux only | skipped on Windows |
| Journeys | Chromium start and timing | run after the main suite even if it failed; traces uploaded on failure |

New tests in this spec avoid the known causes: no real-time sleeps (use the fake clock and `Eventually`), no exact query counts, no shared statics.

---

## 12. MightPulse usage and quota

**No new endpoints and no new scheduled calls.** Suggestions, results, filters, kingdom previews, recents and the changelog read only stored data (`search_*`, `kingdom_snapshots`, `kvk_matchups`).

The one place a call can happen is the live ID row, which opens `/players/{id}`. That is the existing `GET /players/{id}` path through `PlayerService` (an interactive visitor lane call, also taken by the player page today), limited by `LiveApiRateLimiting.PolicyName`, `InteractiveDailyReserve` and the cache (a stored copy is served without a call). It is registered with the quota planner (S2, J5) as feature `search.live-lookup`:

| Item | Value |
|---|---|
| Endpoint | player by governor ID (existing call); cost kind `player` (S2 §6.3 resource-key prefix) |
| Parameters | `id`; `wait` and `max_age` as set for the interactive lane |
| Frequency | only on a user's tap on a live row, for an ID not in the index |
| Estimated daily cost | `active_users x live_taps_per_user`; planning default 0.15 taps per daily user, so 300 daily users cost about 45 calls; the planner shows this beside `InteractiveDailyReserve` and the setting `search.live_lookup_enabled` lets the owner switch it off if the plan is tight |
| Stale fields | none of `online`, `last_active_at`, `last_login` is read or shown |

---

## 13. Acceptance checks

**Navigation**
- The layout shows exactly Today, Codes, Alliance, Scout, KvK (fix plan §2.15; hidden gates and empty tabs excepted) on desktop and phone, in English and Arabic (mirrored).
- No element with `#more-sheet` exists; no link to `/scout`, `/events` hub, `/plans`, `/watchlist` or `/history/quiet` remains in the shell.
- `/kvk/matchups` marks KvK > Pairings; `/alliances/12/NAM` marks Scout, or Alliance when it is the resolved alliance (fix plan §2.4); `/alliance`, `/sign-ups`, `/bear-hunt` mark Alliance.
- Every Active row of the redirect table returns the stated status with one `Location`, keeps `utm_*`, and a signed-out visitor on a `RequireSignIn` site is sent to sign-in with the **new** URL as `returnUrl`.
- With `nav.legacy_redirect_mode = temporary`, every legacy redirect is 302 (the 308 suggest ones stay 308).
- `/plans` goes to `/account` while `nav.plans_page_enabled` is false.
- `/alliance` follows the four cases of section 4.2.
- At 320 px wide the bar fits five labels without overflow.

**Search**
- The same query gives the same ranking in the spotlight and on `/intel`.
- Governor ID, `240 NAM`, `K240`, `240` and a text query each produce the first row stated in section 5.4.
- A TC filter hides rows without TC and shows the "{n} players have no stored TC level" line; clearing it restores them.
- A filters-only search without kingdom or alliance tag asks for one.
- An unknown ID shows the live row only when all conditions of section 5.5 hold; a removed player never appears in results, suggestions or recents.
- A signed-in user who opens a result sees it in recents on another device; a signed-out user sees it on the same browser; "Clear all" empties both; deleting the account removes the rows.
- Kingdom rows show rank, players and KvK opponent from stored data; an old snapshot shows "as of".
- Without JavaScript, `/intel?q=..&type=..` and the filter form work as plain GET.
- Keyboard map of section 5.7 works (journey test); `Delete` removes a highlighted recent.
- No request to MightPulse happens while typing (test with the fake client: zero calls).

**Changelog and dots**
- An entry with a future date is hidden until its time; the job raises `ChangelogEntryPublished` once.
- A published entry naming `intel.search` shows a dot on the Intel tab and the Search item for a visitor who has not visited; after visiting Search the dot is gone on the next page load; after `changelog.dot_days` it is gone for everyone.
- Cookie and database states give the same result; blocked cookies never error.
- An entry with only English text shows English to Arabic visitors; admin warns on save.
- A `link_href` of `//evil.example` or `javascript:` is rejected.
- Body text is encoded: `<script>` appears as text.

**CI**
- The workflow still passes `actionlint` style checks and the docs-only skip logic is unchanged.
- A manual run with `force_tests = true` runs the test job while `RUN_TESTS` is `false`, pushes no image to the registry, and skips `deploy` even when started on `main`.
- The legacy-redirect middleware's hits show in Admin Traffic with route `legacy:<pattern>` (not empty).

### Test plan

| Level | Tests |
|---|---|
| Unit | `LegacyRedirects` (every row, query mapping, loop check, pending-vs-active check); `SiteNavigation` (longest prefix, gates, one-item tabs); query parser (ID, alliance exact form, kingdom number, text, Arabic digits); dot rules (windows, seen, cookie parsing and size cap); changelog validation (`link_href`, kinds, language warning); filter parsing and bounds |
| Integration (SiteFactory, real MySQL) | `/intel` and `/intel/suggest` with seeded players; filters and `tc_level` COALESCE on re-index; opt-out removal at read time; gate cases (hidden, sign-in, allowed); recents CRUD and cascade; kingdom preview query and rank ties; changelog CRUD, scheduling, publish job; redirect middleware ordering with `RequireSignIn`; `/alliance` resolution; zero API calls while searching |
| Script tests (Node) | spotlight: recents view, Delete key, debounce from `data-delay`, stale answer ignored, focus return, IME guard |
| Journeys (Playwright, phone and desktop, en and ar) | find a player by name and by ID from the spotlight; use Intel filters on phone through the bottom sheet; open an old `/scout` link; see and clear a "new" dot; Arabic tab bar mirrored |
| Accessibility | combobox roles, `aria-activedescendant`, live status text, focus trap in the dialog, 44 px targets |

---

## 14. Delivery (PRs, one per feature)

Migrations chain only inside search and changelog, so those stack; navigation does not need a migration.

| # | PR | Size | Depends on | Contents |
|---|---|---|---|---|
| 1 | **S3-a: new navigation shell** (re-scoped by the fix plan §2: menu by job, Me menu, language button, `/appearance`, sub-nav on every page, `NavCoverageTests`) | M | DC-6 (`IEntryContext`; was S1 `MeContext`) | `SiteNavigation` rewrite, layout, sub-nav strip, icons, avatar menu and footer, `/alliance` action, `/intel/compare` shell page (existing compare forms), `PlansController` switch, menu settings, the `me.dashboard` row in `FeatureCatalog` if S9-a has not added it (§9), resx EN and AR. The menu item for Search points at `/intel`, which in this PR is a thin page hosting the old search form (so nothing breaks) |
| 2 | **S3-b: legacy redirects** | S | S3-a | `LegacyRedirects`, middleware, request-log route tag, active rows for scout, players, alliances, search, kvk/go, kingdoms/go; pending rows for events, watchlist, history/quiet. Deletes nothing: the middleware runs before routing, so the old actions are simply no longer reached; S3-c2 deletes them |
| 3 | **S3-c: unified search** | L | S3-a, S3-b; S2 quota planner entry (can follow) | migrations 0071 (`search_filters`) and 0072 (`user_recent_search`), `UnifiedSearch`, `/intel`, `/intel/suggest`, `/intel/recent`, recents table, spotlight JS and CSS changes, kingdom picker, live row, Home's single field, TC from rosters in `SearchIndex`; one-time "Rebuild search" noted in the PR |
| 3b | **S3-c2: retire the old search paths** | M | S3-c | move `_HistoryFold`/`HistoryFoldVm` to `Features/History/`, `Intel/_SearchField` replaces `_LookupForm` on profile and alliance details, drop `ScoutHubBuilder` from three controllers, delete the 8 old paths, `Features/Scout/**`, `_KvkGo`, `KingdomGoFormVm` and their tests, move the matching redirect rows to Active. Split from S3-c so the big feature PR and the big deletion PR are reviewed separately; either can be reverted alone |
| 4 | **S3-d: changelog and dots** | M | S3-a | migration 0067 (`changelog_entries`, `user_nav_seen`), `ChangelogService`, `/changelog`, admin page, publish job, `NavDots`, cookie, seeded entry |
| 5 | **S3-e: CI tests back on** | S | S3-c2 merged (so the stale tests are gone); runs last | `force_tests` input in `image.yml`, test fixes list, the PR-template checklist line "Lists players? The class carries `[ListsPlayers]` and takes `IPlayerPrivacy` (S1)", three green forced runs, then the variable flip (done by the owner or on the owner's word) |

Sibling PRs move pending redirect rows to Active: S7-a (events), S4-h (watchlist), S4-e (quiet), and add menu rows: S5-c (`kvk.opponent`, `kvk.prep`), S7-g (`alliance.officers`), S7-f (My sign-ups in the avatar menu), S6-2 (Notifications link in the avatar menu). Global IDs, order and migration numbers: `2026-12-06-q1-index.md`.

Merge order: S3-a, S3-b, S3-c, S3-c2 and S3-d (d can go in parallel with c and c2), then S3-e. The owner merges; merging deploys.

---

## 15. Interfaces expected from siblings

| From | Interface | Used for |
|---|---|---|
| S1 | `MeContext` (home kingdom, home alliance tag), audience value `preview`, feature keys for Advisor and calculators, per-user rate keys | `/alliance` resolution, quick chips, changelog audience, limiter |
| S2 | quota planner registration call for `search.live-lookup`; settings sweep conventions (key naming and the admin settings section) | section 12 and 8 |
| S4 | `IMyTargets` (top 5 for the Intel page), the route `/intel/targets`, alliance page `?tab=quiet`, row-action partial content, name-picker content for `/intel/compare` | menu, redirects, Intel page |
| S5 | `IKvkOpponent` (opponent kingdom and top alliance for a kingdom), menu rows `kvk.opponent` and `kvk.prep` (no `kvk.history` in Q1) | Intel quick chips, KvK tab |
| S6 | Notifications page route and link in the avatar menu, `IInboxCounter` for the unread count; handler `NotifyOnChangelogPublished` (type `site.changelog`, push off by default) | menu |
| S7 | `/schedule` route with a `kingdom` query value, `/alliance/officers` row, `/sign-ups/mine` link, `DayStrip` on the shell model | redirects, Tools and Alliance tabs |
| S8 | places the admin Changelog page in the restructured admin; lists `kc_seen`, recents and nav-seen on the privacy page | admin, privacy |

## 15a. Changed by the design critique fix plan

| What | Change |
|---|---|
| Tabs | Today, Codes, Alliance, Scout, KvK (fix plan §2.3), replacing Home, Intel, KvK, Alliance, Tools |
| Account | Me menu for everyone; `/appearance` page; language button replaces the select |
| `/alliance` and kingdom entries | read `IEntryContext` (user, remembered `kc_last`, site) |
| Search | `UnifiedSearch` gains the Pages group from `PageCatalog` (fix plan §2.7) |
| S3-a | ship-now lane, depends on DC-6 only |
| Labels | Intel page and tab read "Scout"; URLs unchanged |

## 16. Owner check

None. The one thing worth the owner's attention is not a question: flipping `RUN_TESTS` to `true` (PR S3-e) makes tests gate merges again, which slows merges to about 8 to 16 minutes each.
