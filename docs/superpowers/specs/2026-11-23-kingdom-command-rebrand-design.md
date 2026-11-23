# Kingdom Command: rebrand and UI restructure (design)

Date: 2026-11-23. Status: draft for owner approval.
Approved mockup: direction **D** on the canvas https://claude.ai/artifact/Ef7vKJf8mg2hgfBT6sBmTP#artboard-Combined
(A's look, B's intel feed, C's category blocks). Mockup numbers are sample data.
Owner approval covers the items marked *Claude's call*; changing one after batch 1 means reworking the stacked
batches, so raise doubts before building.

## 1. Intent and why

The owner finds the current site (stitched-wool look: indigo shell, linen cards, `DESIGN.md`) "too odd and boring:
no animation, no UX, nothing special or impressive", next to community sites such as ks-atlas.com and kingdom846.com.
When a member opens a link, the first two seconds should feel like **part of the game** and a **powerful command
centre**. This is a full rebrand and a restructure of the public UI, not a recolour.

## 2. Decisions the owner made

- **Look:** direction D. Near-black and gold, a carved-crest display face, drifting embers, a "War Room" panel with
  live countdowns; an "Intel feed" of what just happened; C's chunky category blocks (gift-code card with a pressable
  Claim button, coloured icon tiles for tools).
- **Name:** **Kingdom Command**. The address stays **kingshot.wacns.com**.
- **Rollout:** approach 1 (below): theme and shell first, then pages in batches, one PR each.
- **Process:** each batch in its own git worktree under the repo's `.claude/worktrees/`, built by subagents in
  parallel where batches are independent.

## 3. Goals, non-goals, anti-goals

Goals
- Every public page uses the new look, nav and components, in English and Arabic (RTL), at 390px first.
- Home becomes D: what matters right now in the first screen, with motion.
- Navigation restructured into five clear destinations (section 6).
- New name and logo everywhere a visitor sees one: header, titles, manifest, icons, share image, footer, emails if any.
- Every page is **redesigned, not just reskinned**: each one is rethought for its job in the new components (owner:
  "consider the pages"). Appendix A lists every page and its batch, so none is left behind.
- The admin area gets a **full redesign** with better categories, keeping every existing function; its workflows may
  be improved (owner decision, section 6.6).

Non-goals
- No light theme in this project (D is dark-only). *Claude's call*: one theme halves the work; a light theme can come
  later from the same tokens.
- No new data features beyond Claim-from-Home and the admin "needs attention" overview (section 6.6). The intel feed and tiles use data the site already has.
- No front-end framework rewrite (approach 3 was dropped).
- No general performance pass beyond what the batches touch (fonts become woff2; see section 8).

Anti-goals (a failure even if it works)
- Looking like Century Games' official branding, logo or site. The "unofficial fan tool, not affiliated with
  Century Games" line stays.
- Arabic feeling second-class: wrong fonts, broken RTL mirroring, clipped text.
- Motion that gets in the way: delaying content, hiding numbers until an animation ends, or ignoring
  `prefers-reduced-motion`.
- Fake urgency or invented numbers. Every countdown and count is real; empty states say so.
- Slower on a phone than today.

## 4. Constraints (from the project)

- ASP.NET Core MVC, server-rendered Razor, Bootstrap 5, `wwwroot/css/site.css` (tokens as `--ks-*` custom properties,
  ~100 KB) and `wwwroot/js/site.js` (vanilla). Localization in `Resources/SharedResource.resx` / `.ar.resx`.
- Feature gates hide sections (`_Layout.cshtml` builds `nav` and removes hidden ones). Hidden features must also
  vanish from the new tabs, tiles and feed.
- "Everything configurable" (owner rule): the site name is `SiteSettings.SiteName` (admin-editable, default
  "Kingshot Utils"). The rename changes the default and every hard-coded "Kingshot Utils" string (3 in each resx)
  to use the setting. The live admin value must be changed too: call this out in the PR.
- One PR per feature, stacked when they depend on each other; **never merge** (merging deploys). The owner merges.
- Tests: `--artifacts-path .testbuild`, `MaxParallelThreads=2`.
- Data honesty principle from PRODUCT.md: show how old data is.

## 5. Approaches considered

1. **Theme and shell first, then pages in batches (picked).** Batch 1 swaps the tokens, fonts, logo and layout,
   so every page turns dark-and-gold at once. Later batches rebuild page groups. Players see progress immediately,
   each PR is reviewable, fits PR-per-feature. Cost: for a while some pages are new colours on an old layout.
2. **Everything at once.** One branch, one switch. Rejected: a huge review, nothing ships for a long time,
   conflicts with feature work.
3. **Separate front-end app (React/Tailwind).** Rejected: discards Razor views, localization and feature gates,
   heavier on phones.

## 6. The design

### 6.1 Brand
- Name: "Kingdom Command"; Arabic **قيادة المملكة** (*Claude's call*, owner may correct).
- Logo: a new gold crest (shield with crown or keep), SVG, in the style of the mockup's shield mark. Replaces
  everything under `wwwroot/img/brand/` (mark, mark-on-dark, favicon.svg, favicon.ico, apple-touch-icon,
  icon-192/512, og-default). The logo must not resemble the official Kingshot logo.
- `BrandController` theme colour and manifest background become the new near-black; manifest name updated.

### 6.2 Visual system (from mockup D)
- Colours: page near-black with a warm radial glow at the top (`#0E0F14`, glow `#2A1F12`); panel `#171922`;
  line `#2C2E3A`; gold line `rgba(226,185,91,.35–.5)`; text `#F1EBDD`; muted `#BDB4A1`; gold `#E2B95B`,
  bright gold `#F3D58C`, deep gold `#C9A24A`/edge `#8A6420`; ember `#F2A54A`; enemy/loss `#E0663A`/`#F08A66`;
  win `#7FB36A`; info `#9FB4E8`. Category tile colours: gold, ember, sage, crimson, violet, teal (gradients with a
  darker inset bottom edge). All text pairs must reach WCAG AA (4.5:1; 3:1 at 24px+): the builder verifies each.
- Semantic meanings stay fixed site-wide (win, loss/enemy, stale, info, action), as the old Fixed State Rule did.
- Type: display **Cinzel** (Latin headings); Arabic headings **Reem Kufi** (*Claude's call*, Cinzel has no Arabic);
  body **Readex Pro** (kept, covers both scripts); numbers, codes, timers **JetBrains Mono** with tabular figures.
  All self-hosted as subset woff2 (Latin + Arabic where relevant), OFL licence files kept beside them.
- Components: panel (rounded 16, gold or neutral hairline), War Room hero panel (gold border, sheen), pressable
  primary button (gold gradient, 4px bottom edge that collapses on press), category tile (icon square + label),
  feed row (tinted icon square, title, age line, whole row is a link), countdown tile, split bar, chips, tables,
  forms and notices restyled to match. Touch targets ≥ 44px. Inline stroke SVG icons, no emoji.
- Motion vocabulary (CSS only, plus the existing JS for countdowns): rise-in on cards (staggered), slide-in on feed
  rows, sheen across the hero, ember particles (3–5, decorative), pulse on "live" dots, split bar grows on load,
  bob on the gift chest, glint on the Claim button, press-down on buttons and tiles. Every animation is off under
  `prefers-reduced-motion: reduce`. Content is readable before any animation finishes.
- RTL: layouts mirror; directional motion (slide-in) mirrors; numbers and codes stay LTR.

### 6.3 Navigation (restructure)
Five destinations, the same on the phone bottom bar and the desktop top bar:

| Tab | Holds (existing routes keep their URLs) |
|---|---|
| **Home** | `/` (the D home) |
| **Scout** | players, alliances, kingdoms: one search page with a type switch, then the existing profile, roster, compare and leaderboard pages |
| **KvK** | `/kvk` and matchups |
| **Events** | game calendar, `/events`, `/sign-ups`, `/bear-hunt` |
| **More** | gift codes, watchlist, quiet members (history), plans, privacy, account / sign-in, language, admin (owner only) |

- *Claude's call*: no URL changes; "Scout" is a new landing page (e.g. `/scout`) that hosts the unified search and
  links into the existing player/alliance/kingdom routes. Old entry pages (`/players`, `/alliances`, `/kingdoms`)
  keep working.
- Gift codes also surface on Home (card) so members reach them in one tap.
- Hidden features disappear from tabs, the More sheet, Home tiles and the feed. If every item of a tab is hidden,
  the tab disappears.

### 6.4 Home (D)
Top to bottom: header (crest, name, kingdom chip, language button) · **War Room panel**: live status line
(KvK prep day when one runs, else the next notable event), title, three countdown tiles (daily reset UTC, next
calendar event, next KvK day or next reset-based event), KvK split bar with both totals when a matchup exists ·
search with live suggestions (existing `_SearchSuggest`) · **gift-code card**: count of active codes, newest code,
Claim (goes to gift codes / copies) · **Intel feed**: newest items from (a) new gift codes, (b) watchlist changes,
(c) quiet members for the home alliance; each with age and a link; "View all" · **Alliance tools** grid:
Roster, Bear Hunt, Sign-ups, KvK, Watchlist, History (only those not hidden) · bottom bar.
- **Feed sources, exactly** (*Claude's call*, no new event tracking): (a) gift codes, dated by `FirstSeenUtc`;
  (b) watchlist entries with a notable 7-day change from `HistoryService` (`WatchedPlayerAsync`,
  `AllianceChange7dAsync`), dated by the latest snapshot they come from and worded as "+12% this week", not as an
  event; (c) one row with the quiet-member count from `QuietMembersAsync` for the home alliance, dated by its latest
  snapshot, shown only when the home has an alliance tag. Diffing snapshots into dated events is out of scope.
- **Claim** (owner decision): when the visitor is signed in and has a registered governor ID whose claim is
  **approved** (`GovernorClaimStatus.Approved`), Claim redeems from Home directly: it redeems every active code that
  ID has not redeemed yet, through the existing `GiftRedeemService.RedeemNowAsync` (same gates: `GiftCodeFeatures.Redeem`,
  anti-forgery, the live-API rate limit, pause/postpone rules), and shows the outcome on the card (redeemed N, already
  had M, and any that need attention, linking to `/gift-codes/me`). *Claude's call*: "Claim all" rather than one code,
  since the card counts all active codes; codes are redeemed one after another, never in parallel. Everyone else:
  Claim links to `/gift-codes` (copying, registering, signing in). The card says which case applies ("Claim for
  <governor name>" vs "Get codes").
- **Whose home** (*Claude's call*): the War Room, header kingdom chip and quiet row follow the existing
  `HomeKingdomResolver` (the visitor's own home if set, else the site's). The chip changes from site-home-only to
  that resolved home. No new kingdom picker for signed-out visitors.
- Empty and missing states are honest: no KvK running → panel shows the next scheduled event instead; no feed items →
  one line saying nothing new, never fake rows; no home kingdom set → the panel invites picking a kingdom.
- Existing Home content not in D (chronicle band, stat strip, calendar list) moves to its natural tab (Events,
  Scout) or is dropped where duplicated. *Claude's call*; builder lists what moves where in the plan.

### 6.5 Other pages
Each batch **redesigns** its pages (Appendix A): rethinks the layout for what the page is for, top task first, in
the new components, with the D vocabulary (hero panel for the page's key fact, category blocks, feed-style lists,
countdowns where time matters). It also keeps every current function, gate and data-age label, and
fixes anything the new layout makes worse. The Nov 15 audit fixes (quiet link, local times on sign-ups, suggestions,
win colour, folded hero gear) must survive.

### 6.6 Admin area (full redesign, owner decision)
Rules: **every existing admin function stays** (every form, action, filter, export, import, toggle). URLs keep
working. Workflows may be improved: fewer steps, bulk actions where the page already acts on one item at a time,
clearer status, confirmations for destructive actions, consistent tables with search/filter. Each batch lists, in
its PR, every function on the old pages and where it now lives, so nothing is lost.

- Auto-redeem progress per code keeps **Waiting** (unpaused IDs) and **Paused** (queued for paused IDs) as separate counts (owner, 2026-11-23); batch 9's redesign must keep both.

New categories (*Claude's call*, replacing today's Site / Data / People / Tools / Safety in `AdminNavigation`):

| Category | Pages (today's section ids) |
|---|---|
| **Overview** (new admin home) | a "needs attention" board: pending governor claims, pending gift codes, failing or exhausted API keys / MightPulse accounts, auto-redeem paused, proxy health, recent errors, crawler state, with counts and one-tap links; plus site status (`status`) |
| **Community** | events, event types, sign-ups/lineups, Bear Hunt (hunts, import) |
| **Gift codes** | codes (approve / test), auto-redeem (`giftredeem`, code claims), proxies |
| **Members & access** | users, governor claims, plans, access (feature gates), sign-in providers, removals |
| **Data sources** | MightPulse API accounts, API keys, usage, crawler, data, history snapshots |
| **Site & security** | settings, controls, owner password, traffic, blocking, audit, errors, logs, site log |

- The Overview board only reads data the stores already hold (counts and states); it adds no new tracking.
- Layout: the same dark-and-gold system, denser (admin works on desktop and phone): a category rail (side on desktop,
  top sheet on phone), page header with the page's key status, cards and data tables, sticky action bars for forms.
- The current `/admin` tabbed page (`settings`, `controls`, `status`, `password` as in-page tabs) splits into real
  pages under their new categories. *Claude's call*.

### 6.7 Lists and page weight (owner decision, 2026-11-23)
The owner: "use pagination and collapse and expand cards when needed because when it has much records server is
down". The live server is a small free Oracle box; on 2026-11-23 it fell over (app and tunnel) seconds after
Admin → Traffic was opened. So every batch obeys these rules:

- **No unbounded list.** Any list that can grow with data (members, players, alliances, kingdoms, codes, events,
  sign-ups, hunts, users, claims, keys, logs, traffic rows, feed items…) is paged **in the database query**
  (`LIMIT`/`OFFSET`, or keyset where a list is very large) — never loaded whole and cut in C#. A short fixed list
  (five tabs, a handful of settings) needs no pager.
- **One pager for the whole site.** Batch 1b builds it; every batch uses it, none writes its own:
  - `Kingshot_Utils.Paging.PageRequest` — `record PageRequest(int Page, int Size)` with `int Offset`,
    `static PageRequest From(int? page, int size)` (page clamps to ≥ 1, size clamps to 1…`PageRequest.MaxSize` = 100).
  - `Kingshot_Utils.Paging.Paged<T>` — `record Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)` with
    `int Pages`, `bool HasPrev`, `bool HasNext`, `bool IsEmpty`, `int FirstRow`, `int LastRow`.
  - `Views/Shared/_Pager.cshtml`, model `Kingshot_Utils.Paging.PagerVm(int Page, int Pages, long Total, string Param = "page")`
    (`PagerVm.For(paged, param)`): plain links that keep the current query string and change only `Param`, so it
    works without JavaScript, can be used twice on one page with different params, and hides itself when `Pages <= 1`.
    Shows "Rows 26–50 of 312", previous / next, first / last and a window of page numbers; 44px targets; RTL-correct.
  - **Rows per page is an admin setting** (`SiteSettings.ListPageSize`, default 25, 5…100; `SiteSettings.AdminListPageSize`,
    default 50, 5…100) on Admin → Settings (the owner's rule: everything is configurable in admin). Lists read it; nothing hard-codes a size.
- **Collapse and expand cards.** `kc-fold`: `<details class="kc-panel kc-fold">` + `<summary class="kc-fold-head">`
  (title, optional count chip, chevron) + `<div class="kc-fold-body">`. No JS; keyboard and screen-reader native;
  chevron turns and the body slides in with `kc-` motion (none under reduced motion); RTL-mirrored. Use it for
  secondary sections, per-row detail (e.g. an API key's stats, a log entry's full text), and long forms' advanced
  options. The page's top task stays open; secondary sections may start closed. **A closed fold still costs the
  query**, so a heavy section that starts closed loads its rows only when opened (link to the page with
  `?open=<section>`, or a fragment endpoint), or is paged anyway.
- **Heavy summaries are bounded.** Totals, "top N" and charts over big tables (traffic, request logs, history)
  must filter by a time window the owner picks with a default no wider than today's, and must not run a whole-table
  scan per page view where an index or a cached value would do. Batch 1b fixes Admin → Traffic as the first case.
- Each batch's PR lists every list on its pages and how it is bounded (pager, fixed size, or window).

## 7. Batches (one PR each)

| # | Batch | Depends on |
|---|---|---|
| 1 | Foundation: tokens, fonts (woff2), logo and icons, manifest/theme colour, rename (setting default + resx), layout shell (header, 5-tab bottom bar, desktop nav, More sheet, footer), base components and motion utilities, `DESIGN.md` and `PRODUCT.md` updated | — |
| 1b | Lists and page weight (6.7): `PageRequest`/`Paged<T>`, `_Pager`, `kc-fold`, the two page-size settings, Admin → Traffic made light | 1 |
| 2 | Home (D), including the intel feed query | 1b |
| 3 | Scout: `/scout` landing, player / alliance / kingdom search, profiles, rosters, compare, leaderboard | 1b |
| 4 | KvK pages | 1b |
| 5 | Events: calendar, events, sign-ups, lineup, Bear Hunt | 1b |
| 6 | Gift codes, watchlist, quiet members | 1b |
| 7 | Account, sign-in, claim, plans, privacy, status, error and gate pages | 1b |
| 8 | Admin shell: new categories in `AdminNavigation`, admin layout, Overview "needs attention" board, `/admin` tabs split into pages | 1b |
| 9 | Admin · Community and Gift codes pages | 8 |
| 10 | Admin · Members & access pages | 8 |
| 11 | Admin · Data sources pages | 8 |
| 12 | Admin · Site & security pages | 8 |

Batch 1 first, alone. Then batches 2–8 in parallel, then 9–12 in parallel once 8 exists; each in its own worktree
branched from the batch it depends on (stacked PRs), each built by its own subagent. Shared files (`site.css`,
`site.js`, resx) will conflict: each batch adds its CSS in a clearly delimited section and its strings in a block,
and the builder rebases batches as earlier ones change.

Interim bar for pages batch 1 reskins but has not redesigned yet (*Claude's call*): **dark and readable**: correct contrast, no light boxes left on dark, nothing broken or clipped, in both languages. They need not
look finished. Each later batch deletes the old CSS its pages no longer use.

## 8. Quality bar for every batch
- Checked at 390px and desktop, English and Arabic, with Playwright screenshots attached to the PR.
- AA contrast, 44px targets, keyboard focus visible on dark, reduced motion honoured.
- No heavier than today: fonts as subset woff2, no new JS libraries; CSS for removed old components deleted.
- Existing tests pass; new view-model or query code (e.g. the feed) gets tests.

## 9. Left to the builder
- Exact token names and how the old `--ks-*` tokens map (keep names where it eases the migration or rename).
- Exact crest drawing, within 6.1.
- Which Bootstrap parts to drop; whether jQuery can go (only if nothing needs it).
- The feed's item limit and ordering, within 6.4.
- How the More sheet opens (bottom sheet vs dropdown), within 6.3.
- Per-page layouts within 6.5 and 6.6; admin workflow improvements, as long as every function is kept and listed.

## Appendix A. Every page and its batch

Public (`Views/…`):
- **2 Home:** Home/Index; components GameCalendar (moves to Events), History (embedded panels).
- **3 Scout:** new `/scout`; Players/Index, Search, Profile, Compare, Removed; Alliances/Index, Search, Details,
  Compare; Kingdoms/Index, Details, Leaderboard; WatchButton component.
- **4 KvK:** Kvk/Index, Matchups (+ `_Matchup`, `_HeadToHead`).
- **5 Events:** Events/Index; Signups/Index, Event, Lineup; BearHunt/Index, Hunt; GameCalendar component.
- **6 Gift codes and tracking:** GiftCodes/Index, Me; Watchlist/Index; History/Quiet.
- **7 Account and system:** Account/SignIn, Index, Claim, EmailInUse; Plans/Index; Privacy/Index, DeleteData,
  RemovePlayer; Status/NotFound, TooManyRequests; Shared/Error, FeatureGatePage.

Admin (`Views/Admin…`):
- **8 Shell and Overview:** Admin/Index (split), Login, Claim; `_AdminNav`, `_AdminHead`, `_AdminFold`, `_KeyHealth`.
- **9 Community and Gift codes:** AdminEvents (Index, Event, EditSignup, `_Lineup`); AdminEventTypes (Index, Edit);
  AdminBearHunt (Index, Hunt, Import); AdminGiftCodes; AdminGiftRedeem (Index, CodeClaims, proxies).
- **10 Members & access:** AdminUsers, AdminClaims, AdminPlans, AdminAccess, AdminProviders, AdminRemovals.
- **11 Data sources:** AdminApiAccounts, AdminKeys, AdminUsage, AdminCrawler, AdminData, AdminHistory.
- **12 Site & security:** settings/controls/password (from Admin/Index), AdminTraffic, AdminBlocking, AdminAudit,
  AdminDiagnostics (Errors, Error, Logs, Trace), AdminSiteLog (Index, Detail).
