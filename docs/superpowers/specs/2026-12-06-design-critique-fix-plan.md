# Design critique fix plan: the five priority issues (2026-12-06)

- **Status:** Draft for review. Build-ready: every decision is made here (the owner delegates detail design calls).
- **Covers:** the five priority issues of the 2026-12-06 design critique of Kingdom Command (v2 "Aurora"), plus the process fix for the critique gate.
- **Inputs:** the critique evidence (`.impeccable/critique/2026-12-06T09-28-19Z__kingshot-utils-views-shared-layout-cshtml.md`, local to the main checkout, not committed), `PRODUCT.md`, `DESIGN.md`, the real code (cited as `file:line`, read on branch `docs/design-critique-fix-plan`, cut from `main` at `ec1bcd10`), the Q1 index and specs S1 to S9, and the Q1 mockups in `docs/superpowers/mockups/q1/`.
- **Changes:** S3 (tab plan replaced), S4, S5, S8, S9 (each has a "Changed by the design critique fix plan" note), and `2026-12-06-q1-index.md` (new PRs, ship-now lane, recounted tiers and weeks).

---

## 0. Where we start

### 0.1 Critique score

**22 / 40.** The shell is well built (tokens, RTL logical properties, 44 px targets, data age everywhere), but the site's look is invisible (the aurora is painted over), the menu is grouped by data type instead of by the player's job, nothing on the pages says "Kingshot" except the words, Arabic has visible breaks, and the alliance page opens with an empty title and pushes the roster below the fold.

### 0.2 The owner's three answers (binding)

| Question | Answer |
|---|---|
| Fix order | **Aurora first.** The aurora and moods are the identity; they must be visible before anything is built on top of them. |
| Tone | **Bold, game-like.** Big game art (hero portraits 48 to 64 px, gear icons), live mood lighting, a war-room feel during KvK. |
| Scope | **All five priority issues**, each its own PR, split further where one PR would be too big. |

### 0.3 How this plan relates to the Q1 index

The Q1 plan (`2026-12-06-q1-index.md`, 76 PRs) already rebuilds most pages. This plan does not run beside it. It does three things:

1. **Ship-now lane (ahead of Q1).** Ten small PRs with no dependency on any Q1 foundation. They fix what every visitor sees today and can be built before S1-1 or in parallel with it. They are the first ten rows of the global build order.
2. **Folds into existing Q1 PRs.** Where a Q1 PR already plans the page, the fix becomes part of that PR's scope (its spec is edited and carries a "Changed by the design critique fix plan" note).
3. **A few new Q1 PRs.** Where no Q1 PR owns the work (game art, the KvK war room, "new this week"), a new PR is added to the global order.

| Issue | Ships now (standalone) | Folds into Q1 PRs | New Q1 PRs |
|---|---|---|---|
| 1. Aurora and moods visible | **DC-1** | none (DESIGN.md direction in DC-11) | none |
| 2. Navigation by job, recall-first entry | **S3-a** (re-scoped, moved forward), **DC-4**, **DC-5**, **DC-6**, **DC-7** | S3-c (Pages group), S8-a (admin split), S9-a (Welcome and recall) | none |
| 3. Kingshot-only signature features | **DC-11** (visual language in DESIGN.md) | S5-b (scoreboard and numbered day badges), S4-d (portraits), S4-e (pulse strip), S4-f (concentration ring, division strip), S5-c (reuses both) | **DC-9** game art, **S5-b2** war room, **S4-l** new this week |
| 4. Arabic and wrapping | **DC-2** | S8-f (rule set check on every route) | none |
| 5. Alliance page | **DC-3** (empty title), **DC-10** (hero, roster first) | S4-e (keeps the new layout, carries sort into CSV and share) | none |
| Process | **DC-11** (new surface brief, critique gate by URL) | none | none |

**Ship now (the first ten rows):** DC-11, DC-1, DC-2, DC-3, DC-6, DC-7, DC-5, DC-4, S3-a, DC-10. The Aurora fix (DC-1) and the Arabic hotfixes (DC-2) are under a day each and go first. All ten need no migration and no S1/S2 interface; where they add settings they use today's `SiteSettings` store (the S2-2 settings sweep moves them into the catalog under the dotted names given here).

**Totals after this plan:** 88 PRs (was 76): 58 Essential (was 47), 30 Can slip (was 29). Details and the recount are in section 7 and in the index.

### 0.4 Rules this plan follows

- **Everything configurable.** Every switch, number, list and text below is an admin setting (key, page, default in each section). Ship-now PRs add `SiteSettings` properties on **Admin > Settings**; the dotted key is the catalog name S2-2 will give them.
- **i18n.** Every user string is a resource key with English and Arabic in the same PR. Arabic wording is given for key text; the rest is written by the PR in the same register (DESIGN.md, Voice).
- **Public repo.** No keys, hosts, accounts or private data in this plan or the PRs.
- **Owner merges.** Merging deploys. No agent merges. Each PR goes through the Codex review loop.
- **Sizes** use the Q1 index scale: **S** up to 2 days, **M** up to a week, **L** up to 3 weeks (typical S 1, M 3, L 8 build days).
- **Tiers** use the Q1 index rule: Essential when the Q1 exit check needs it, it is a security, privacy or trust fix, it is part of what every visitor sees first, or an Essential PR depends on it. The owner's binding scope answer ("all five") makes each issue's first fix Essential.

---

## 1. Aurora and moods visible (issue P0-1)

### 1.1 Evidence

| What | Where |
|---|---|
| The aurora is a fixed layer behind the page | `Kingshot-Utils/wwwroot/css/v2/app/05-aurora.css:12-14` (`position: fixed; inset: 0; z-index: -1`), drawn once by `Views/Shared/K/_LayoutHookAurora.cshtml:16-20` |
| `html` and `body` both paint the opaque ground | `wwwroot/css/v2/app/03-reset.css:15` (`html { background: var(--k-bg) }`) and `:21` (`body { background: var(--k-bg) }`). Because `html` has its own background, the body's background does not move to the canvas; it is painted as the body's own box, in the root stacking context **after** negative z-index children. So the body's black box covers the aurora on every page. Setting the body background to transparent in DevTools shows the violet, magenta and green glow at once. |
| Moods are invisible for the same reason | `05-aurora.css:21-45` (`[data-mood=event|gift|prep|battle] .k-aurora`), `<html data-mood>` set in `Views/Shared/_Layout.cshtml:26` from `Features/Mood/SiteMood.cs` |
| Auto picks Day on light-system phones | `wwwroot/css/v2/app/02-themes.css:4-5` (`auto` is Night) and `:65-95` (`@media (prefers-color-scheme: light) [data-theme=auto]` is Day); the site default is `auto` (`Settings/SiteSettings.cs:215`, resolved in `Features/Theming/ThemeResolver.cs:59`). Most Android and iOS phones are in light mode by default, so most first visits see near-white cards and never meet the Night look. |
| Low contrast "Scout" label, 3.8:1 at 390 px | the inactive phone tab label: `wwwroot/css/v2/app/10-shell.css:492-503` (`color: var(--k-text-2)`, 12 px, 600) over the tab bar glass `:473-489` (`--k-surface-glass`, 78% opaque, `saturate(160%)`). Text this small needs 4.5:1, and the glass lets whatever is behind it through. |
| The shared cyan glow | `--k-aurora-2: #00c6ff` (`02-themes.css:19`, built into `wwwroot/css/app.css:123`), used by the glows and by the hero card edge and glow (`30-cards.css:40,48`) and the pass card (`52-pass.css:16`). The detector flags violet plus neon cyan on black as the generic "dark glow" palette, and the same cyan is the Night accent's second colour (`--k-accent-2: #00d4ff`), so the ambient light competes with the thing to press. |

### 1.2 Decisions

1. **Paint the ground once, on `html`.** `body` gets `background: transparent`. Nothing else in the page frame paints a full-page opaque ground (checked: the other `var(--k-bg)` uses are local, `50-countdown.css:144,154` phase dots and `55-studio.css:96,111` preview tiles). The aurora stays at `z-index: -1`.
2. **Night is the default for new visitors.** The code default `DefaultTheme` becomes `night`, and a one-time startup step changes a stored `auto` to `night` (section 1.4). **Auto keeps its honest meaning** ("follow my phone"): a visitor who picks Auto still gets Day in light mode. The owner chose bold; the first impression must be the Night look, but a visitor's own choice is respected.
3. **Day keeps the light, stronger.** Day and Auto-in-light raise the aurora from 55% to 70% opacity (`05-aurora.css:88-90`, `:112-116`). Day cards stay opaque white, so text contrast does not move; the glow shows in the gutters and behind glass chrome.
4. **The ambient light never uses the accent's colour.** Night `--k-aurora-2` changes from `#00C6FF` (neon cyan) to `#2E5BFF` (royal blue); Day `--k-aurora-2` from `#5CCFFF` to `#7B93FF`. Cyan stays only in the accent pair (action, focus, current item). Ember, Jade and High contrast are unchanged (their glows already differ from their accents; High contrast has no aurora).
5. **Navigation chrome reads on any light.** A new token `--k-surface-chrome` (glass that is 90% opaque) replaces `--k-surface-glass` on the top bar (`10-shell.css:59`) and tab bar (`:486`); cards keep the lighter glass. Inactive tab labels move from `--k-text-2` to a new `--k-text-chrome` that is one step brighter than `--k-text-2` in every dark theme. A test pins the worst case (section 1.6).
6. **The owner can turn the light down, never off by accident.** One setting scales the aurora's opacity (30 to 100%). Moods keep their existing switches.
7. **Moods stay aurora-only in DC-1.** The bold war-room light on the nav edge during KvK is S5-b2's job (section 3.5), so this PR stays a pure fix.

### 1.3 Files and selectors

| File | Change |
|---|---|
| `wwwroot/css/v2/app/03-reset.css` | `body { background: transparent; }` (line 21). `html` keeps `background: var(--k-bg)` (line 15). A comment says why. |
| `wwwroot/css/v2/app/02-themes.css` | Night/Auto `--k-aurora-2: #2e5bff`; Day and Auto-light `--k-aurora-2: #7b93ff`. New tokens per theme: `--k-surface-chrome` (Night/Auto `rgba(14,14,18,0.9)`, Day/Auto-light `rgba(255,255,255,0.9)`, Ember `rgba(26,15,12,0.9)`, Jade `rgba(12,22,18,0.9)`, Contrast `#0a0a0a`) and `--k-text-chrome` (Night/Auto `#a8a8b0`, Day `#4a4a52`, Ember `#cdb6aa`, Jade `#a9c4b8`, Contrast `#ffffff`). |
| `wwwroot/css/v2/app/05-aurora.css` | `.k-aurora { opacity: var(--k-aurora-strength, 1); }`; Day and Auto-light rules multiply: `opacity: calc(0.7 * var(--k-aurora-strength, 1))`. |
| `wwwroot/css/v2/app/10-shell.css` | `.k-topbar` (line 59) and `.k-tabbar::before` (line 486) use `--k-surface-chrome`; `.k-tabbar .k-tab` (line 499) uses `--k-text-chrome`. |
| `Views/Shared/_Layout.cshtml:26` | add `--k-aurora-strength:{n}` to the `<html>` style attribute (invariant culture, two decimals) next to `--k-alliance-hue`. |
| `Settings/SiteSettings.cs` | `DefaultTheme` default `"night"`; new `AuroraStrengthPercent` (int, default 100, clamped 30 to 100). |
| `Features/Theming/ThemeDefaultUpgrade.cs` (new) | one-time hosted startup step (section 1.4). |
| `Views/Shared/K/_ThemeStudio.cshtml` and resx | Auto tile caption (section 1.5). |
| `Admin` Settings page, Appearance group | the new aurora strength field. |
| `DESIGN.md` | not edited here; DC-11 applies the direction notes (section 3.2), including the new tokens and the 70% Day value. |

### 1.4 One-time default change

`ThemeDefaultUpgrade` runs at startup on the leader node. If the flag `theme_default_night_v1` is not in `crawl_state` (the same guard S2's `GameDataSeeder` uses) and the stored `SiteSettings.DefaultTheme` is `auto`, it sets `night`, saves through `ISiteSettingsService` (so `SiteSettingsChanged` fires and caches drop), writes an audit row "Default theme changed from Auto to Night (design critique fix plan)", and sets the flag. Any other stored value is left alone. The owner can set Auto back in Admin > Settings; the step never runs again.

### 1.5 Design

**Desktop (1024 px and up).** Every page shows the three glows behind the content: violet top-start, royal blue bottom-end, magenta in the middle, drifting over 70, 90 and 110 seconds. Cards stay glass or solid as today; the gutters, the space between cards and anything behind glass carry the light. The top bar is near-opaque glass.

**Phone (below 1024 px).** Same light; the floating tab bar is near-opaque glass, so its labels read at the same contrast whatever glow passes under it.

**States.**

| State | Aurora |
|---|---|
| Night, Ember, Jade | full light at the owner's strength |
| Day, Auto on a light phone | 70% of the owner's strength |
| High contrast | none (unchanged) |
| Reduced motion, Save-Data | still, not hidden (unchanged) |
| Mood `event`, `gift`, `prep`, `battle` | tinted as `05-aurora.css:21-45` says, now visible |
| Owner strength 30% | faint light; still never pure black in the gutters |

**Wording.**

| Key | English | Arabic |
|---|---|---|
| `Theme.Auto.Caption` | Follows your phone: Night, or Day in light mode | يتبع هاتفك: ليلي، أو نهاري في الوضع الفاتح |
| `Admin.Settings.AuroraStrength` | Background light strength | شدة الإضاءة الخلفية |
| `Admin.Settings.AuroraStrength.Help` | How strong the moving colour light behind every page is. 100 is full. | مدى قوة الضوء الملوّن المتحرك خلف كل صفحة. 100 هي الشدة الكاملة. |

### 1.6 Admin settings

| Key (catalog name) | `SiteSettings` property | Page | Type | Default | Meaning |
|---|---|---|---|---|---|
| `appearance.default_theme` | `DefaultTheme` (existing) | Admin > Settings > Appearance | theme id | `night` (was `auto`) | theme a visitor with no saved choice sees |
| `appearance.aurora_strength_percent` | `AuroraStrengthPercent` (new) | Admin > Settings > Appearance | int 30-100 | 100 | opacity of the aurora layer |
| `appearance.enabled_themes` | `EnabledThemes` (existing) | Admin > Settings > Appearance | list | all five | unchanged |

### 1.7 Acceptance checks

1. `getComputedStyle(document.body).backgroundColor` is `rgba(0, 0, 0, 0)` on every page; `html` is `--k-bg`.
2. **Pixel check (the visual regression for this issue).** Journey on the test database, Night theme, `prefers-reduced-motion: reduce` (so the glows hold still and the screenshot is deterministic), page `/privacy`:
   - 390 x 844: the pixel at (6, 300), in the gutter left of the cards, is **not pure `#000000`**; its brightest channel is at least 8.
   - 1280 x 800: the pixel at (24, 640) is not pure `#000000`.
   - Theme `contrast`: the same pixel **is** `#000000` (the aurora is off there).
   - Theme `day`: the pixel is not exactly `#F5F5F7`.
   - Mood `battle` (attribute set on `<html>` in the test; CSS only): at the blob-1 point (40, 80) at 390 px, red is greater than blue; with mood `calm` blue is greater than red.
3. A new visitor with `prefers-color-scheme: light` and no theme cookie gets `data-theme="night"`; a visitor who picked Auto gets Day in light mode.
4. After the first start with a stored `auto`, `DefaultTheme` is `night`, one audit row exists, and a second start changes nothing.
5. The theme contrast test in `Kingshot-Utils.Tests/V2/AppCssTests.cs` (around line 164, using `ContrastMath`) gains a "chrome" case: `--k-text-chrome` and `--k-text` against `--k-surface-chrome` composited over the theme's brightest aurora colour at full strength hold 4.5:1 in all five themes.
6. No component stylesheet uses `--k-aurora-2` as a text or border colour that must meet contrast (source scan; the hero edge at `30-cards.css:40` is decorative and stays allowed in the scan's list).
7. Admin > Settings shows the strength field; 30 sets `--k-aurora-strength:0.30` on `<html>`.

### 1.8 Tests

| Level | Tests |
|---|---|
| Unit | `ThemeDefaultUpgrade` (auto to night once, other values untouched, flag idempotent); `ThemeResolver` default night; settings clamp 30-100 |
| CSS source | the reset's `body` rule has no opaque background; the chrome tokens exist in every theme block; `--k-aurora-2` differs from `--k-accent-2` in every theme |
| Contrast | the chrome case above, all themes |
| Journeys (phone and desktop, en and ar) | the five pixel checks above (new cases in `Kingshot-Utils.Journeys/Journeys/V2ThemeJourneys.cs`); Arabic mirrors the blobs (blob 1 at top-right) |

### 1.9 PRs

| PR | What | Size | Deps | Migration | Tier |
|---|---|---|---|---|---|
| **DC-1** | Aurora visible, Night first: reset fix, default upgrade, aurora-2 retune, chrome tokens, strength setting, pixel journey | S | none | none | Essential (ships now, first code PR) |

---

## 2. Navigation regrouped by job, and recall-first entry fixed (issue P0-2)

This section **replaces S3's tab plan** (S3 §2 D1 and §4.1 to §4.3; S3 is edited to point here). S3's mechanisms stay as S3 wrote them: the `NavItem` table, longest-prefix active item, legacy redirects (S3-b), unified search (S3-c), dots (S3-d). S9's Home modes stay, with the Welcome mode and the kingdom source changed (section 2.10).

### 2.1 Evidence

| Finding | Where |
|---|---|
| Menu grouped by data type, with a junk drawer | `Kingshot-Utils/Features/SiteNavigation.cs:18-58`: Home / Scout (Players, Alliances, Kingdoms) / KvK (one page) / Events (Events, Sign-ups, Bear Hunt) / More (Gift codes, Watchlist, Quiet members, Plans, Privacy, Account). |
| The phone More sheet repeats Scout and Events | `Views/Shared/_Layout.cshtml:218-266` (`#more-sheet`, 11 rows, Advisor at `:266`) |
| Pages in no menu and not found by the spotlight | `/players/compare`, `/alliances/compare`, `/kvk/matchups`, `/advisor` (account popover only, `_Layout.cshtml:160`). The spotlight's "pages" group only matches menu labels (`Features/Search/SiteSearch.cs:139-150`). |
| Appearance only in the footer, language a raw select | the theme studio is a layout hook (`Views/Shared/K/_LayoutHookStudio.cshtml:33`); language is `<select id="lang-select">` in the top bar (`_Layout.cshtml:129-135`, styled `10-shell.css:301-310`, squeezed to 5rem on phones `:114-117`). |
| Recall-first entry: an empty number box | Home not configured (`Features/Home/Views/Home/Index.cshtml:43-112`: three forms and "This site isn't set up yet"), `/kvk` (`Kvk/_KvkGo`), `/kingdoms` (go form in `Kingdoms/Views/Kingdoms/Index.cshtml`), `/alliances` (Scout hub). |
| Inconsistent sub-navigation and titles | Scout tabs show on `/alliances` but not on `/kingdoms`; the browser title says "Scout" on one and "Kingdoms" on the other. |
| Quota-out dead ends with saved data on disk | `/kingdoms/2585`, `/kvk/2585`, `/kvk/matchups` show only `K/_ApiProblem` (`Views/Shared/K/_ApiProblem.cshtml:12-40`) when the client returns `QuotaExhausted` (`MightPulse/ResilientMightPulseClient.cs:373` cached-only mode, `:515-526` no key or breaker open), although `stored_resources` holds an older copy. PRODUCT.md principle 5 says fall back to saved data. "Data service busy" and a warning also show twice on one page. |
| Empty states with no next step | `/sign-ups` (`Signups.Empty` "No events are open for sign-up right now."), `/bear-hunt` (`BearHunt.Lede` ends "Results are entered by the site owner."; `BearHunt.NoResults`). There are 54 `KEmptyVm(` calls in views; many pass no action. |
| Admin "Site and security" overloaded | S8 §4.1 still lists Settings, Controls, Password, Traffic, Blocking, Audit, Errors, Logs and Site log in one category; Plans sits under Members, History under Data sources. |

### 2.2 Decisions

| # | Decision | Why |
|---|---|---|
| N1 | **Five tabs by job: Today, Codes, Alliance, Scout, KvK.** Account is not a tab: it is the **Me** menu at the end of the header, on every screen. | The critique's grouping (Today / My alliance / Scout / KvK / Account) is right about jobs, but a tab spent on settings is a tab taken from gift codes, the highest-traffic member feature (Q1 index §5.1). Every phone convention puts account and settings behind the avatar. The Account group survives intact as the Me menu. |
| N2 | **Gift codes is its own tab, "Codes".** One item, so the tab is a direct link to `/gift-codes`. | The owner asked for codes as a primary destination. A tab is one tap from anywhere. |
| N3 | **"Today", not "Home".** The tab id stays `home` and the path `/`; the page title stays "My Command" (S9). | The tab says what the page answers: what needs me today (briefing, reset, events, the Advisor's next step). |
| N4 | **"Scout", not "Intel".** The label is Scout (Arabic "استطلاع", already `Nav.Scout`); S3's URLs stay (`/intel`, `/intel/compare`, `/intel/targets`, `/intel/suggest`). | Scouting is the game's own word and today's label; players already know it. "Intel" is our word. Keeping the URLs avoids reworking S3 and S4, and `/scout` already redirects to `/intel` (S3 §4.4). |
| N5 | **"Alliance", not "My alliance".** The tab opens *my* alliance (`/alliance` resolves, S3 §4.2); one word fits five slots in Arabic ("التحالف"). | 12 px labels at 320 px. |
| N6 | **KvK stays Latin in every language** (`Nav.Tab.Kvk` = "KvK", `bdi dir=ltr`), as S3 D1 and DESIGN.md Voice say. Page titles keep `Nav.Kvk`. Shipped now in DC-2. | "حرب الممالك" wraps in the tab bar. |
| N7 | **My targets lives under Scout**, not under Alliance. | Targets are other players, alliances and kingdoms you watch: that is scouting. My own members' activity lives under Alliance. |
| N8 | **Advisor lives under Today.** | Planning today's upgrades is a daily job, and S9's My player card already shows the Advisor's next step. |
| N9 | **No entry page opens on an empty number box.** Every entry resolves the kingdom (and alliance) in this order: the signed-in user's own choice or linked player (`MeContext`, S1-2; until then `HomeKingdomResolver`), then this device's remembered kingdom and alliance (cookie `kc_last`, section 2.6), then the site's home kingdom. Only when all three are empty does a page ask, and then with a picker plus something to look at. | Recall, not recognition, was the critique's main complaint. |
| N10 | **Appearance and language are one page, `/appearance`,** reachable from the Me menu and the footer, working signed out. The header keeps a small language button (globe plus current language), never a select. | Language must be findable on a first visit by an Arabic reader without dominating a 360 px header. |
| N11 | **The spotlight indexes every page**, not only menu labels: a `PageCatalog` with labels and search words per language (section 2.7). | `/advisor`, compare and pairings were unfindable. |
| N12 | **A saved copy beats a dead end.** When a live read cannot run (limit used up, breaker open, cached-only mode, too slow), the client serves the newest stored copy up to 30 days old, marked as saved (section 2.8). | PRODUCT principle 5. |
| N13 | **Every empty state names a next step** (section 2.9). | DESIGN.md Voice: "Empty is not broken." |
| N14 | **Admin: Monitoring and Settings are separate categories** (section 2.11). | The overloaded "Site & security". |

### 2.3 The final menu tree

**Phone tab bar (below 1024 px).** Five equal slots, in this order (mirrored in Arabic): icon 24 px over a one-line 12 px label, hit area at least 48 x 56 px.

| Slot | Tab id | Label EN | Label AR | Opens | Icon id (`_NavIcon`) |
|---|---|---|---|---|---|
| 1 | `home` | Today | اليوم | `/` | `home` (existing) |
| 2 | `codes` | Codes | الهدايا | `/gift-codes` | `gift` (new: a ribboned box) |
| 3 | `alliance` | Alliance | التحالف | `/alliance` (resolves) | `alliance` (new: a shield with two figures) |
| 4 | `scout` | Scout | استطلاع | `/intel` | `scout` (existing) |
| 5 | `kvk` | KvK | KvK | `/kvk` (resolves) | `kvk` (existing) |

The round search button stays above the bar at the inline end (`k-search-slot--tabbar`, `10-shell.css:546-550`), and hidden whenever a field has focus or the page has its own search field, so it never covers content (section 4.2, fix 8).

**Phone header.** Crest; kingdom chip (the resolved kingdom of N9, "#240"; tap opens the kingdom page); search icon; language button ("EN" or "ع", 44 px); Me (avatar, or a person icon when signed out). The brand name stays visually hidden below 768 px as today.

**Desktop top bar (1024 px and up).** Crest and "Kingdom Command"; the five tabs (a tab with two or more visible items opens the existing native popover with its items; Codes is a plain link); then search, kingdom chip, UTC and local clock, language button, Me.

**Items inside each tab** (order = popover order on desktop and sub-nav chip order on phones):

| Tab | Item key | Label EN | Label AR | Path | Gate | Built by |
|---|---|---|---|---|---|---|
| Today | `home.command` | My Command | قيادتي | `/` | none | today's Home, then S9 |
| | `home.schedule` | Schedule | الجدول | `/schedule` (until S7-a: `/events`) | `schedule.view` (until S7-a: `events.calendar`) | S7 |
| | `home.advisor` | Advisor | المستشار | `/advisor` | `advisor.use` | existing |
| Codes | `codes.list` | Gift codes | رموز الهدايا | `/gift-codes` | `giftcodes.list` | existing, S7-h reworks |
| Alliance | `alliance.mine` | My alliance | تحالفي | `/alliance` | none | S3-a |
| | `alliance.activity` | Member activity | نشاط الأعضاء | `/alliance?tab=quiet` (until S4-e: `/history/quiet` for my alliance) | `history.quiet` | S4-e |
| | `alliance.signups` | Sign-ups | التسجيل | `/sign-ups` | `events.signups` | existing |
| | `alliance.bear` | Bear Hunt | صيد الدب | `/bear-hunt` | `bearhunt.view` | existing |
| | `alliance.officers` | Officer views | أدوات الضباط | `/alliance/officers` | `alliance.officer-views` | S7-g adds the row |
| Scout | `scout.search` | Search | بحث | `/intel` | `player.lookup` or `alliance.lookup` | S3-a (thin page), S3-c |
| | `scout.kingdoms` | Kingdoms | الممالك | `/kingdoms` | none | existing, S4-f |
| | `scout.compare` | Compare | مقارنة | `/intel/compare` | `player.compare` or `alliance.compare` | S3-a shell, S4-i |
| | `scout.targets` | My targets | أهدافي | `/intel/targets` (until S4-h: `/watchlist`) | `intel.targets` (until S4-h: `history.watchlist`) | S4-h |
| KvK | `kvk.warroom` | War room | غرفة الحرب | `/kvk` (resolves to `/kvk/{kid}`) | none | existing, S5-b, S5-b2 |
| | `kvk.pairings` | Pairings | المواجهات | `/kvk/matchups` | `kvk.matchups` | existing, S5-a |
| | `kvk.opponent` | Opponent | الخصم | `/kvk/{kid}/opponent` | `kvk.dossier` | S5-c adds the row |
| | `kvk.prep` | Prep boards | لوحات التحضير | `/kvk/{kid}/prep` | `kvk.prep-board` | S5-c adds the row, hidden until S5-f |

`{kid}` in the KvK rows is the resolved kingdom of N9; when none is known those two rows are not drawn. S3's item keys `intel.*` become `scout.*`, and `kvk.matchup` becomes `kvk.warroom` (S3-d changelog entries name these keys; nothing is stored yet).

**Me menu** (header popover; a bottom sheet on phones, using the existing `K/_Sheet` contract):

| Signed out | Signed in |
|---|---|
| Sign in · Appearance and language · What's new · Privacy · Help localize | Name and linked player (S1 `MeChip`) · Account · My sign-ups (S7-f) · Notifications (S6-2) · Appearance and language · What's new (S3-d) · Privacy · Help localize · Admin (owner only) · Sign out |

Rows whose page does not exist yet are not drawn (My sign-ups, Notifications, What's new and Help localize appear with their PRs).

**Footer (everyone):** the unofficial line, then Privacy · What's new · Appearance and language. Plans leaves the footer (S3 `nav.plans_page_enabled`, default off).

**Visible-item rule** (unchanged from S3 §4.1): a tab with one visible item is a direct link; two or more is a popover on desktop and a sub-nav chip strip on phones; none drops the tab. The sub-nav strip shows on **every** page of a multi-item tab, detail pages included (so `/kingdoms/240` shows the Scout strip with Kingdoms active, fixing the `/kingdoms` versus `/alliances` mismatch). The browser `<title>` is always the page title, never the tab label.

### 2.4 Where every current route lands

The active tab is the longest matching item prefix (S3 §4.5), with one person-aware rule: an alliance page whose kingdom and tag equal the resolved alliance (N9) marks **Alliance**; any other alliance page marks **Scout**.

| Route (GET) | Tab / item | Redirect (S3-b mechanism; status per S3 §4.4) |
|---|---|---|
| `/` | Today / My Command | none |
| `/events`, `/events/{kid}`, `/events/go` | Today / Schedule | to `/schedule` when S7-a ships (S3 rows, pending until then) |
| `/schedule` | Today / Schedule | none |
| `/advisor` | Today / Advisor | none |
| `/gift-codes`, `/gift-codes/{code}`, `/gift-codes/me`, `/claims/run/{id}` | Codes | none (`/gift-codes/me` keeps S7-h's redirect into the page) |
| `/alliance` | Alliance / My alliance | resolves (S3 §4.2, with N9's order) |
| `/alliances/{kid}/{tag}` (my alliance) | Alliance / My alliance | none |
| `/alliances/{kid}/{tag}` (any other) | Scout / Search | none |
| `/history/quiet` | Alliance / Member activity | to `/alliances/K/TAG?tab=quiet` when S4-e ships |
| `/sign-ups`, `/sign-ups/**` | Alliance / Sign-ups | none |
| `/bear-hunt`, `/bear-hunt/**` | Alliance / Bear Hunt | none |
| `/alliance/officers` | Alliance / Officer views | none (S7-g) |
| `/intel`, `/intel/suggest` | Scout / Search | none |
| `/scout`, `/search`, `/players`, `/alliances`, `/players/search`, `/players/lookup`, `/players/suggest`, `/alliances/search`, `/alliances/suggest`, `/alliances/lookup`, `/kingdoms/go`, `/search/suggest` | Scout / Search | S3 §4.4 rows (Active in S3-b) |
| `/players/{id}` | Scout / Search | none |
| `/kingdoms`, `/kingdoms/{kid}`, `/kingdoms/{kid}/boards`, `/kingdoms/{kid}/boards/{slug}` | Scout / Kingdoms | none |
| `/intel/compare` | Scout / Compare | none |
| `/players/compare`, `/alliances/compare` | Scout / Compare | to `/intel/compare` when S4-i ships (S4 §4.8) |
| `/watchlist` | Scout / My targets | to `/intel/targets` when S4-h ships |
| `/intel/targets` | Scout / My targets | none |
| `/kvk` | KvK / War room | 302 to `/kvk/{kid}` when a kingdom resolves (section 2.6); else the pick page |
| `/kvk/{kid}`, `/kvk/go` | KvK / War room | `/kvk/go` per S3 §4.4 |
| `/kvk/matchups` | KvK / Pairings | none |
| `/kvk/{kid}/opponent`, `/kvk/{kid}/prep` | KvK / Opponent, Prep boards | none |
| `/account`, `/account/**`, `/signin` | Me menu (no tab active) | none |
| `/appearance` (new) | Me menu | none |
| `/changelog` | Me menu | none (S3-d) |
| `/privacy`, `/privacy/**` | Me menu | none |
| `/plans` | Me menu | to `/account` while `nav.plans_page_enabled` is off (S3) |
| `/admin/**` | admin shell (its own menu, section 2.11) | none |
| Infrastructure (`/img/{hash}`, `/og/**`, `/status/{code}`, `/refresh/status`, `/site.webmanifest`, `/healthz`, `/signin/callback`, `/Home/Error`, `/gift-codes/{code}/qr.svg`, CSV exports) | none | none |

A route test walks every `GET` attribute route in `Features/**/Controllers` and fails when a route that is not infrastructure has no row in this mapping (`NavCoverageTests`, section 2.16).

### 2.5 Gift codes as a primary destination

- The Codes tab (slot 2) links straight to `/gift-codes`. When there are fresh codes the tab shows a count badge: signed out, active codes published in the last `codes.badge_fresh_hours`; signed in, S7's "to claim" count once S7-h ships (until then the same as signed out). The badge is text ("2") with `aria-label` "2 new codes", never colour alone.
- Today's first screen carries the gift card (S9 §4.6; and in DC-5's interim Welcome, section 2.10).
- The spotlight answers "code", "codes", "gift", "redeem", "rewards", "كود", "رموز", "هدايا" with the Gift codes page first (section 2.7).

### 2.6 Remember the last kingdom and alliance (cookie, no sign-in)

**Cookie `kc_last`.** `HttpOnly`, `Secure`, `SameSite=Lax`, path `/`, max age `nav.recall_days` days (default 180). Value `v1.{kid}.{allianceKid}.{tagBase64Url}` (alliance parts empty when unknown). It holds only public game identifiers (a kingdom number and an alliance tag), never a player id and never a user id. The server uses it only to choose a default page: values are parsed as an int and a tag of at most 24 characters, and a forged kingdom simply shows "No kingdom {n} found".

**Written** by a result filter `RememberVisitFilter` on three actions when they render data (status 200 with a model; not NotFound, not a preview): `KingdomsController.Details` (kingdom), the KvK kingdom page in `KvkController` (kingdom), `AlliancesController.Details` (kingdom and alliance). Opening a spotlight result goes through those pages, so it is remembered too. Bots (`IsBotVisitor`) never get the cookie. Signed-in users get it as well, so the device behaves the same after sign-out.

**Read** by one service:

```csharp
public enum EntrySource { Personal, Linked, Remembered, Site }
public sealed record EntryKingdom(int Kid, EntrySource Source);
public sealed record EntryAlliance(int Kid, string Tag, EntrySource Source);
public interface IEntryContext
{
    Task<EntryKingdom?> KingdomAsync(CancellationToken ct);     // N9 order
    Task<EntryAlliance?> AllianceAsync(CancellationToken ct);
    void Remember(HttpContext http, int kid, (int Kid, string Tag)? alliance);
    void Forget(HttpContext http);                              // deletes kc_last
}
```

DC-6 implements it over `HomeKingdomResolver` (`Features/Accounts/UserHome.cs:47`, the personal choice), the cookie and the site settings. **S1-2 changes only the first source** to `IMeAccessor` (`MeContext.Kingdom`, `MeContext.Alliance`); consumers do not change.

**Used by (no empty number box anywhere):**

| Entry | With a resolved kingdom | Without |
|---|---|---|
| `/kvk` | 302 to `/kvk/{kid}` (the war room) | Pick page: title "Which kingdom are you in?", the kingdom picker (S3 `K/_KingdomPicker`; until S3-c the existing go form), and "Live now": up to `nav.kvk_entry_live_rows` stored pairings in prep or battle (`kvk_matchups`, strongest first), each a link |
| `/kingdoms` | the list, with a pinned card "Your kingdom: K240" at the top (Remembered adds "Last kingdom you viewed") | the list as today |
| `/alliance` | 302 to `/alliances/{kid}/{tag}` | S3 §4.2 pick panel |
| `/` (Home) | Home for that kingdom (section 2.10) | Welcome (section 2.10) |
| Header kingdom chip | "#240"; for Remembered the chip's tooltip says "Last kingdom you viewed" | chip hidden |

**Forget.** `/appearance` has a "This device" block: "This device remembers kingdom 240 and [NAM]. Forget" (`POST /appearance/forget`, antiforgery). The privacy page (S8 M2) lists `kc_last` as a Cookie store (group browser, retention `nav.recall_days`, user-clearable through that button).

### 2.7 The spotlight indexes every page

**`PageCatalog`** (new, `Features/Search/PageCatalog.cs`): one row per user-facing page: key, href (or a resolver for `{kid}` pages), gate key, label resource key, and a search-words resource key `Page.{key}.Words` (comma list, per language). It is built from the nav table (every item of section 2.3, every Me-menu row) plus pages that are in no menu: Compare players and Compare alliances (until S4-i), My kingdom's leaderboards, Appearance and language, What's new, Privacy, Account, Sign in, Help localize; for the owner, the admin sections from `AdminNavigation` (group "Admin").

Matching: label prefix, then word prefix in the label or the words, in the visitor's language and in English (so an Arabic visitor typing "kvk" finds the KvK pages). Up to `search.suggest_per_group` rows. Gates: `CanOpenAsync` (S1-3; until then `GateAsync` is not `Hidden`). The group is "Pages" ("الصفحات") and comes first when the query matches no player, alliance or kingdom.

Search words (EN / AR): Gift codes "code, codes, gift, redeem, rewards / كود, رمز, رموز, هدية, هدايا, استرداد"; Pairings "pairings, matchups, opponents, draw / مواجهات, قرعة, خصوم"; Appearance "theme, dark, light, night, day, colour, language / مظهر, ثيم, داكن, فاتح, لغة, عربي"; Advisor "advisor, upgrade, plan, build / مستشار, ترقية, خطة, بناء"; Bear Hunt "bear, hunt, damage / دب, صيد"; War room "kvk, war, prep, battle / حرب, تحضير, معركة". The PR writes the words for every row.

**DC-7 now** feeds `PageCatalog` into today's `SiteSearch` (replacing the menu-label loop at `SiteSearch.cs:139-150`); **S3-c** keeps it as the Pages group of `UnifiedSearch`. DC-7 also removes the doubled close control in the spotlight (the browser's own search-field clear button next to `k-spot-close`, `_LayoutHookSpotlight.cshtml:18-20`): `.k-spot input[type=search]::-webkit-search-cancel-button { appearance: none; }` in `51-spotlight.css`, so one X remains.

### 2.8 Quota-out: fall back to saved data

**Where.** One place, `MightPulse/ResilientMightPulseClient.cs`, in the branches that return a failure instead of a live answer: cached-only mode (`:373`), no key (`:526`), breaker open (`:524`) and a visitor-lane deadline that ends in `TimedOut` (`:513`). Before returning the failure, the client reads `StoredResourceStore.GetAsync(key)` (`MightPulse/Storage/StoredResourceStore.cs:68`). If a copy exists and is no older than `api.saved_copy_max_age_days`, it returns `Ok` with that value, `IsStale = true`, `AgeSeconds` and `DataTime` from the copy, and `ErrorCode = "saved:" + reason` (`limit`, `paused`, `busy`, `slow`). `StoredOnly` paths are untouched (they already read stored copies only). The background refresh still queues as today, so the page updates by itself when the service is back.

**The stored-hit path too.** Most visitor reads on a bad day never reach those failure branches. `Run<T>` first serves a memory hit or a stored copy through `ServedAsync` (`ResilientMightPulseClient.cs:342-363`, and the memory hit at `:572`). `ServedAsync` only marks `IsStale` when the site is in fallback (cached-only, API off, or no key available for this priority), with no reason code and no age limit. DC-4 therefore changes `ServedAsync` as well:
- When `fallback` is true, it sets `ErrorCode = "saved:" + reason` from the same cause: `CachedOnlyMode` → `paused`, `!MightPulseApiEnabled` → `paused`, no key available → `limit`.
- It applies the same `api.saved_copy_max_age_days` limit. A copy older than the limit is returned as `Unavailable` with `ErrorCode = "saved:too-old"`, so `K/_ApiProblem` shows its next step instead of very old data.
- Out of fallback (normal days), `ServedAsync` is unchanged: no code and no age limit, because the refresh-on-view rules already decide freshness.

Both paths, the failure branches and `ServedAsync`, use one helper, `SavedCopyPolicy.Apply(result, reason, settings)`, so the codes, the age limit and the notice match whichever branch served the page. Acceptance checks for 2.8 cover each path: a memory hit, a stored hit, cached-only mode, no key, breaker open and visitor timeout. Each must render the reason-specific line, and a copy older than the limit must render the no-copy next step.

**What the page shows.** `K/_DataStatus` (already on every data page) renders one line for a `saved:*` result, and `K/_ApiProblem` renders nothing for an `Ok` result, so the "Data service busy" plus warning pair cannot both show:

| Reason | English | Arabic |
|---|---|---|
| `limit` | Live data is paused: today's data limit is used up. Showing our saved copy from {date} ({age} old). | البيانات المباشرة متوقفة مؤقتًا: نفد حد البيانات لليوم. نعرض نسختنا المحفوظة من {date} (قبل {age}). |
| `paused` | Live data is paused by the site owner. Showing our saved copy from {date} ({age} old). | أوقف مالك الموقع البيانات المباشرة مؤقتًا. نعرض نسختنا المحفوظة من {date} (قبل {age}). |
| `busy`, `slow` | The game data service is busy. Showing our saved copy from {date} ({age} old). It updates when the service is back. | خدمة بيانات اللعبة مشغولة. نعرض نسختنا المحفوظة من {date} (قبل {age}). ستُحدَّث عند عودة الخدمة. |

With no copy at all, `K/_ApiProblem` stays and gains a next step: "Try again after {time} UTC" for `limit` (the reset time the quota governor already knows), and links to what works without live data (Pairings, Search).

**Pages that now work on a bad day:** `/kingdoms/{kid}`, `/kvk/{kid}` (the matchup, both kingdoms and the scores, each from its copy), `/kvk/matchups` (the stored `kvk_matchups` index renders even when its refresh call fails), `/alliances/{kid}/{tag}`, `/players/{id}`.

### 2.9 Empty states with a next step

Rule: `KEmptyVm` with no action is allowed only for filtered lists that already show a "Clear filters" link. A source-scan test (`EmptyStateNextStepTests`) lists every `new KEmptyVm(` call in `.cshtml` files and fails when the action is null and the call is not on the allow-list file.

| Page | English | Arabic | Next step |
|---|---|---|---|
| `/sign-ups`, none open | No sign-ups are open right now. Officers open them before each event. | لا يوجد تسجيل مفتوح الآن. يفتحه الضباط قبل كل فعالية. | "See the schedule" (`/schedule`; until S7-a `/events`); officers also see "Open a sign-up" (the existing admin event page) |
| `/bear-hunt`, no results | No Bear Hunt results yet. The next hunt is {when}. | لا توجد نتائج لصيد الدب بعد. الصيد القادم {when}. | "See the schedule" (S6's "Remind me" replaces it when S6-6 ships) |
| `/bear-hunt` lede | Who joined, who dealt the most damage, and how the alliance's hunts are trending. | من شارك، ومن ألحق أكبر ضرر، وكيف تتطور صيدات التحالف. | "Results are entered by the site owner." moves to the empty state's small print as "Results are added after each hunt." / "تُضاف النتائج بعد كل صيد." |
| `/watchlist`, empty | No one is on the watchlist yet. | لا أحد في قائمة المتابعة بعد. | "Find a player" (`/intel`; until S3-a `/search`) |
| Alliance roster empty | We have no roster for this alliance yet. It is read on the next refresh. | ليست لدينا قائمة أعضاء لهذا التحالف بعد. ستُقرأ في التحديث القادم. | "Refresh now" (existing refresh button) |
| Kingdom page, nothing stored | We have not stored this kingdom yet. | لم نحفظ هذه المملكة بعد. | "Load it now" (the page's live load) or, on a bad day, "Try again after {time} UTC" |

`{when}` is the next Bear Hunt from `IScheduleService` (S2) when it exists, else from today's events list; with nothing scheduled the line reads "No hunt is scheduled yet." / "لا يوجد صيد مجدول بعد."

### 2.10 The first screen when the site is not set up (and Home's kingdom)

**Now (DC-5, interim until S9-a).** The not-configured branch of `Index.cshtml:43-112` is replaced for every visitor who is not the owner. When `IEntryContext.KingdomAsync` returns a kingdom (for example a remembered one), the configured Home renders for that kingdom (`HomeService` takes the kingdom from `IEntryContext` instead of only `HomeKingdomResolver`), with the lead "Kingdom 240, the last kingdom you viewed. Change" (Change opens the kingdom field). Otherwise **Welcome**, top to bottom:

1. Hero card (`k-card kind=hero`): "Kingdom Command" (display size) and one line: "Gift codes, KvK and alliance intel for Kingshot, on your phone." / "رموز الهدايا وحرب الممالك ومعلومات التحالفات في Kingshot، على هاتفك."
2. **Which kingdom are you in?** One numeric field (`inputmode=numeric`, `dir=ltr`) and "Open my kingdom" (GET `/kingdoms/go`; the kingdom picker after S3-c). Opening a kingdom remembers it (section 2.6), so the next visit opens straight on it.
3. **Gift codes** card: up to `home.welcome_codes_shown` active codes with copy buttons (today's `_GiftCard` data for signed-out visitors) and "All codes".
4. **Daily reset** countdown (`K/_Countdown` to 00:00 UTC) and the next scheduled event, if any.
5. The search field (one field to `/search`; to `/intel` after S3-a).

Phone: the same order, one column; the kingdom field is in the first screen at 390 x 844. Desktop: hero and kingdom field across the top, then gift codes and countdown side by side. The owner still sees the set-up notice above Welcome (`Home.NotConfigured`). The visitor sentence "This site isn't set up yet. Check back soon." is deleted.

**Later (S9-a).** S9's `Welcome` mode becomes the design above, and S9's `KingdomBriefing` mode also covers a signed-out visitor with a **remembered** kingdom (not only the site home kingdom). S9 is edited; S9-a depends on DC-5 and DC-6.

### 2.11 Admin menu: Monitoring and Settings split

S8-a's final menu (S8 §4.1) changes as follows (S8 is edited):

| Category | Sections |
|---|---|
| **Overview** | Overview |
| **Monitoring** (new; from "Site & security" and Overview) | Status, Traffic, Errors, Logs, Site log, Audit |
| **Settings** (was "Site & security") | Settings, All settings (S2), Controls, Password, Blocking, Languages (S8-f), Style guide |
| Community, Gift codes, Notifications, Game data | unchanged |
| **Members & access** | Users, Verification, Feature access, Eligibility, **Plans and tiers** (the `plans` label: plans are the tiers features are assigned to, so they sit beside Feature access), Sign-in providers, Privacy requests |
| **Data and history** (was "Data sources") | Key accounts, Keys, Usage, Quota planner, Crawler, Data, Data reset, **History** (stays: snapshot retention and insight settings are data the site keeps) |

### 2.12 Appearance and language

- **`/appearance`** (new, `Features/Theming/Controllers/AppearanceController.cs`, GET, everyone; it changes only this device): title "Appearance and language" / "المظهر واللغة"; sections **Theme** (`K/_ThemeStudio`, unchanged; posts to `/theme`), **Language** (one large radio per enabled language, in its own name, posting to `/language/set`), **This device** (the remembered kingdom and alliance, Forget). The footer's theme studio hook (`_LayoutHookStudio`) becomes a footer link.
- **Language button** in the header: a 44 px pill with a globe glyph and the current language's short name (`EN`, `ع`), opening a native popover that lists each enabled language in its own name as a form button posting to `/language/set`. Without scripts it is a link to `/appearance#language`. The `<select id="lang-select">` and `.k-lang-go` are removed.

### 2.13 Wording (new or changed keys)

| Key | English | Arabic |
|---|---|---|
| `Nav.Tab.Today` | Today | اليوم |
| `Nav.Tab.Codes` | Codes | الهدايا |
| `Nav.Tab.Alliance` | Alliance | التحالف |
| `Nav.Scout` (kept) | Scout | استطلاع |
| `Nav.Tab.Kvk` | KvK | KvK |
| `Nav.Me` | Me | أنا |
| `Nav.WarRoom` | War room | غرفة الحرب |
| `Nav.MemberActivity` | Member activity | نشاط الأعضاء |
| `Nav.Appearance` | Appearance and language | المظهر واللغة |
| `Nav.Codes.Badge` (plural family) | {0} new codes | {0} رموز جديدة |
| `Kvk.Pick.Title` | Which kingdom are you in? | في أي مملكة أنت؟ |
| `Kvk.Pick.LiveNow` | Live now | مباشر الآن |
| `Kingdoms.YourKingdom` | Your kingdom: K{0} | مملكتك: K{0} |
| `Entry.Remembered` | Last kingdom you viewed | آخر مملكة شاهدتها |
| `Appearance.Device` | This device remembers kingdom {0} and [{1}]. | هذا الجهاز يتذكر المملكة {0} و[{1}]. |
| `Appearance.Forget` | Forget | انسَ |
| `Home.Welcome.Lede` | Gift codes, KvK and alliance intel for Kingshot, on your phone. | رموز الهدايا وحرب الممالك ومعلومات التحالفات في Kingshot، على هاتفك. |
| `Home.Welcome.Kingdom` | Which kingdom are you in? | في أي مملكة أنت؟ |
| `Home.Welcome.Open` | Open my kingdom | افتح مملكتي |
| `Search.Group.Pages` | Pages | الصفحات |

### 2.14 Admin settings

| Key | `SiteSettings` property (ship-now PRs) | Page | Type | Default | Meaning |
|---|---|---|---|---|---|
| `nav.recall_enabled` | `RecallEnabled` | Settings > Navigation | bool | true | write and read `kc_last` |
| `nav.recall_days` | `RecallDays` | Settings > Navigation | int 1-400 | 180 | cookie lifetime |
| `nav.kvk_entry_live_rows` | `KvkEntryLiveRows` | Settings > Navigation | int 0-30 | 10 | "Live now" pairings on the KvK pick page |
| `nav.codes_badge` | `CodesTabBadge` | Settings > Navigation | bool | true | count badge on the Codes tab |
| `codes.badge_fresh_hours` | `CodesBadgeFreshHours` | Settings > Navigation | int 1-168 | 48 | window for the signed-out badge |
| `nav.language_button` | `LanguageButton` | Settings > Navigation | bool | true | header language button (off: language only on `/appearance`) |
| `api.saved_copy_enabled` | `SavedCopyFallback` | Data and history > Data | bool | true | serve saved copies when live reads cannot run |
| `api.saved_copy_max_age_days` | `SavedCopyMaxAgeDays` | Data and history > Data | int 1-365 | 30 | oldest saved copy shown |
| `search.pages_enabled` | `SearchPagesGroup` | Settings > Search | bool | true | the Pages group |
| `home.welcome_codes_shown` | `WelcomeCodesShown` | Settings > Home | int 0-10 | 3 | codes on the Welcome card |
| S3's `nav.legacy_redirect_mode`, `nav.plans_page_enabled`, `nav.subnav_strip`, `nav.tabbar_search_button` | as S3 §8 | | | | unchanged |
| `Page.{key}.Words` | resx (checked by S8-f's Languages audit) | | text | section 2.7 | spotlight words |

### 2.15 Acceptance checks

1. Phone and desktop, English and Arabic: the bar shows exactly Today, Codes, Alliance, Scout, KvK (gated items excepted), in that order (mirrored in Arabic), each label on one line at 320 px.
2. No `#more-sheet`, no `<select id="lang-select">` and no footer theme studio remain; the Me menu shows the rows of section 2.3 for each visitor type.
3. `NavCoverageTests`: every GET route that is not infrastructure maps to a tab or the Me menu (section 2.4), and every menu href answers 200, 302 or the gate page.
4. `/alliances/240/NAM` marks Alliance when `IEntryContext.AllianceAsync` is K240 [NAM], and Scout otherwise; `/kingdoms/240` shows the Scout sub-nav with Kingdoms active and the browser title "Kingdom 240".
5. After viewing `/kingdoms/241`, a new visit to `/kvk` answers 302 to `/kvk/241`, `/` shows kingdom 241, and the header chip reads "#241"; after Forget, `/kvk` shows the pick page with up to 10 live pairings. A bot user agent gets no cookie.
6. Spotlight: "redeem" and "هدايا" put Gift codes first; "advisor", "compare", "pairings", "theme" and "language" each return their page; the owner typing "traffic" gets the admin page; a signed-out visitor never sees an admin row. The dialog has one close control.
7. Quota-out (fake client in cached-only mode, a 3-day-old stored copy): `/kingdoms/2585`, `/kvk/2585`, `/kvk/matchups`, an alliance page and a player page answer 200 with the data, the `limit` line and exactly one notice; with no copy the page shows `_ApiProblem` with "Try again after".
8. `EmptyStateNextStepTests` passes.
9. Not configured, signed out, no cookie: `/` shows Welcome (kingdom field, gift codes, reset countdown, search) and no "isn't set up" sentence; the owner also sees the set-up notice.
10. Admin: categories Overview, Monitoring, Settings, Community, Gift codes, Members & access, Data and history, Game data, Notifications; Traffic is under Monitoring; no category has more than 9 sections.
11. `/appearance` works signed out; choosing Arabic there switches the language; the header language button opens the list, and without scripts it is a link.

### 2.16 Tests

| Level | Tests |
|---|---|
| Unit | `SiteNavigation` table (order, ids, one-item tab is a link, person-aware alliance rule); `EntryContext` precedence (personal, remembered, site) and cookie parsing (bad values ignored, size cap); `PageCatalog` matching (prefix, words, both languages, gates); `ResilientMightPulseClient` saved-copy branches (each reason, age cap, setting off) |
| Integration (`SiteFactory`, test database) | `RememberVisitFilter` writes only on 200 with data; `/kvk` resolution; `NavCoverageTests` over all attribute routes; saved-copy pages with the fake client; admin menu categories |
| Source scan | `EmptyStateNextStepTests`; no `lang-select` left in views |
| Journeys (phone and desktop, en and ar: `MenusJourney`, `V2ShellJourneys`, `PublicHomeJourney`, `V2SpotlightJourneys`, `KvkJourney`) | tab bar fits at 320 px; Me sheet on a phone; remembered kingdom across visits; spotlight finds Gift codes in Arabic; Welcome first screen; quota-out page renders the saved copy |

### 2.17 PRs

| PR | What | Size | Deps | Migration | Tier |
|---|---|---|---|---|---|
| **DC-6** | Remember last kingdom and alliance: `kc_last`, `RememberVisitFilter`, `IEntryContext`, `/kvk` pick page and redirect, `/kingdoms` pinned card, header chip source, Forget endpoint | S | none | none | Essential (ships now) |
| **DC-7** | Spotlight indexes every page: `PageCatalog`, `Page.*.Words` EN/AR, `SiteSearch` pages group, one close control | S | none | none | Essential (ships now) |
| **DC-5** | First screen and empty states: Welcome (interim), Home for a remembered kingdom, empty-state rule and texts, `EmptyStateNextStepTests` | S | DC-6 | none | Essential (ships now) |
| **DC-4** | Saved copy when live data cannot run: client fallback, `K/_DataStatus` saved line, `_ApiProblem` next step, one notice | M | none | none | Essential (ships now) |
| **S3-a** (re-scoped, moved forward) | Navigation regrouped by job: the tree of 2.3, Me menu, language button, `/appearance` page (with DC-6's device block), sub-nav on every page, titles, Codes badge, person-aware active tab, `NavCoverageTests`; `/alliance` resolver on `IEntryContext`; gates by `GateAsync` until S1-3 swaps in `CanOpenAsync` (S1-3's PR makes that one-line change) | M | DC-6 (was S1-2) | none | Essential (ships now) |
| S8-a (extended) | Monitoring and Settings categories, renamed labels (section 2.11) | S (unchanged) | none | none | Essential |
| S3-c (extended) | Pages group from `PageCatalog` inside `UnifiedSearch` | L (unchanged) | as before | as before | Essential |
| S9-a (extended) | Welcome and remembered-kingdom briefing (section 2.10) | L (unchanged) | adds DC-5, DC-6 | none | Essential |

---

## 3. Kingshot-only signature features, in the bold game-like style (issue P1-3)

### 3.1 Evidence

| Finding | Where |
|---|---|
| Every page is the same template: H1, notice, card stack, lookup form, folds | e.g. `Features/Alliances/Views/Alliances/Details.cshtml:124-193`, `Features/Players/Views/Players/Profile.cshtml`, `Features/Kvk/Views/Kvk/_Matchup.cshtml` |
| Hero portraits are 44 px and fall back to an empty grey square | `Features/Players/Views/Players/_HeroCard.cshtml:9-16` (`k-hero-icon--blank`), styled `wwwroot/css/v2/app/60-players.css:156-162` (`2.75rem`, `background: var(--k-line)`). Yeonwoo and Chenko render as grey squares (no `Icon` in the answer, or a dead URL). |
| Gear is a text table; there is no gear art at all | `HeroGearDto` (`MightPulse/Dtos/PlayerDto.cs:125-135`) has `Slot`, `Quality`, `QualityKey` but no icon field |
| No mirrored KvK head-to-head | `Features/Kvk/Views/Kvk/_HeadToHead.cshtml`, metric list `HeadToHead.Metrics` (`KvkViewModels.cs:136`): a two-column text list |
| Prep days are a plain list with tiny share bars | `_Matchup.cshtml:157-209` (`<ol class="k-kvk-days">`); S5-b already replaces it with mirrored day bars |
| `/kvk` needs input before it shows anything | `Kvk/Index.cshtml` with `_KvkGo` |
| Growth, stalling and history are hidden | the alliance and player history sit in a closed "History" fold (`Features/Scout/Views/Scout/_HistoryFold.cshtml`), loaded only with `?open=history` |
| The wanted functions are written down but never built | the old surface brief (`.impeccable/surfaces/kingshot-utils-views-home-index-cshtml.md`, "Inspiration noted by the user"): mirrored KvK stat bars, prep-day rows with numbered day badges, top-10 power concentration, a town-centre division strip, a KvK history table, "new this week" |

### 3.2 The bold game-like visual language (decided)

Eight rules. They extend Aurora; they do not replace it. DC-11 writes them into DESIGN.md (section 3.10) before any feature PR uses them.

| # | Rule | Concretely |
|---|---|---|
| G1 | **Game art leads every game thing.** Heroes, gear, alliance flags and player avatars are shown as art, never as text alone. UI controls keep our own line icons; game art is only for game things. | Sizes: 64 px hero portraits in the lineup and on hero cards, 56 px on pass cards, 48 px in compare and dossier rows, 40 px in roster rows; gear icons 32 px. Portrait frame: rounded square (`--k-radius-md`), 2 px ring in the quality tier colour. Missing art is never an empty square (section 3.3). |
| G2 | **Quality tiers are data colours.** Five new tokens per theme, `--k-tier-1..5` (common, uncommon, rare, epic, legendary), used only for art rings, gear chips and tier badges, always with the tier word beside it or in the accessible name. | Night: `#8E8E96`, `#30D158`, `#3E8BFF`, `#B04BFF`, `#FF9F0A`; each theme retunes them for its ground; High contrast uses its text colour with the tier word. They are data, so the One Accent Rule holds. |
| G3 | **Scoreboard numerals.** The one number a page is about (a KvK total, an alliance's power, my power) is a scoreboard numeral. | New token `--k-num-hero: clamp(2.5rem, 10vw, 4.5rem)`, weight 800, tabular, tracking -0.03em (0 in Arabic), Latin digits, `dir=ltr`, never wrapping (`white-space: nowrap`). Counts up once on first view (existing `data-reveal="count"`), final value in the HTML. |
| G4 | **Versus is mirrored.** Any us-versus-them view is two halves around a centre seal: us at the inline start in `--k-series-1`, them at the inline end in `--k-series-2`, bars growing outward from the centre. | Centre seal: the crest's pointed shield, 40 px, with "VS" (Latin in every language). Arabic mirrors (us on the right). The winner of each row gets a check badge and bold weight, not colour alone. |
| G5 | **The shield badge.** Numbered and ranked things wear the crest's pointed shield: KvK day numbers, top-3 ranks, the "new" marker. | `K/_ShieldBadge` (new partial): 28 px (rows) or 36 px (scoreboard), number in 700 weight, Latin digits; states `won`, `lost`, `live`, `soon` drawn with an icon in the badge corner. The shield stays the only angular shape. |
| G6 | **Live light.** A live game moment lights the chrome, not only the background. | During the `prep` and `battle` moods the aurora tints (as today) **and** the top bar's bottom hairline and the tab bar's top hairline become a 2 px line in the mood colour with a slow 4 s breathing opacity (opacity only; off under reduced motion). A "Live" pill (pulsing dot plus the word) marks live blocks. |
| G7 | **The first screen holds the fact.** An entity page's first phone screen (390 x 844) shows its art, its scoreboard number and its verdict line. Nothing that answers "how are we doing?" sits in a closed fold. | Folds remain for long secondary lists only. |
| G8 | **Unofficial, still.** No official logos, panels, frames or UI chrome from the game; only content art (portraits, gear, flags, avatars) from the sources below, with the unofficial line on shared images. | As PRODUCT.md, Game art. |

### 3.3 Hero portraits and gear icons (new PR DC-9)

**Sources, in order (first that yields an image wins):**

| # | Source | How |
|---|---|---|
| 1 | The URL MightPulse returns (`HeroDto.Icon`, `MightPulse/Dtos/PlayerDto.cs:89`; alliance `FlagUrl`; player avatar) | fetched once by the server into the existing image store (`Features/Images/ImageStore`, served at `/img/{hash}`, `Features/Images/Controllers/ImagesController.cs:13`); the page never hotlinks |
| 2 | Game-data table `heroes` (new, S2 `IGameData`, seeded): columns `hero_id`, `name_key`, `portrait_url`, `quality`, `source`, `checked_on`; and table `gear-icons`: row key `{slot}:{quality}`, column `icon_url`, `source`, `checked_on` | seeded from a community asset set (kingshotdata.com, g2384/Kingshot-Data) by `GameDataSeeder` with the source and date on each row; the PR records each set's licence in the table's source text, and seeds only the names (no URLs) for a set whose licence does not allow reuse, so the owner fills them in Admin > Game data. URLs are fetched into the image store like source 1 (`gameart.remote_fetch_enabled`). |
| 3 | **Monogram portrait** (never an empty square) | the hero's initials in 800 weight on a gradient of its quality tier colour (G2), with the shield silhouette as a faint watermark; `role="img"`, `aria-label` = hero name. Gear: an in-house slot glyph (one SVG per `HeroGearDto.Slot` value seen in the fixtures, plus a generic glyph) tinted by quality. |

A source-1 image that fails to fetch is retried by the existing image job; until then the page uses source 2 or 3, decided on the server (no broken-image icon, no client `onerror` swap).

**Component.** `K/_GameArt` (new partial, `GameArtVm(Kind hero|gear|flag|avatar, string Name, string? ImageHash, int? Quality, int Size, string? Slot)`), CSS in `wwwroot/css/v2/app/38-gameart.css` (layer `k-components`). It replaces `_HeroCard.cshtml:9-16` and the `.k-hero-icon` rules (`60-players.css:156-162`); S4-d's hero lineup, S5-c's dossier rows, S4-e's roster and S4-i's compare use it.

**Design.** Profile hero lineup (S4-d): a row of five 64 px portraits with quality ring, name under each, level and stars beside it, power below, and the four gear icons (32 px, 2 x 2) under the portrait with their enhancement level as a small number; tap opens the hero card. Phone: horizontal scroll strip with snap, each card 132 px wide. Desktop: five across. An all-"Not available" gear column collapses into one line "Gear not available" (critique minor).

**States.** Image stored: art. URL known, not yet fetched: monogram now, art on a later view. No URL anywhere: monogram. Hero name missing: "?" monogram with "Unknown hero". `gameart.enabled` off: monograms everywhere (no outside fetch).

### 3.4 Mirrored KvK head-to-head, prep-day rows and numbered day badges (S5-b, extended)

S5-b already builds the verdict line and mirrored day bars (S5 §4.1). This plan extends it:

- **Numbered shield day badges** (G5) replace roman numerals: "1" to "5" (Latin digits in every language), with the day theme under the badge ("Construction"), the status in the badge corner (live dot, check for won, cross for lost, clock for soon), and `aria-label` "Day 2, Research, won".
- **Scoreboard head** above the day rows: both kingdom numbers and names, the two totals as scoreboard numerals (G3), the centre seal (G4) with the tally "3–1" under it, then the S5 verdict line.
- **Mirrored head-to-head** (G4) replaces `_HeadToHead.cshtml`'s text list: each metric of `kvk.head_to_head_metrics` (S2) is one row, label in the centre column, our value and bar at the inline start, theirs at the inline end, bars scaled to the larger of the two, the larger side bold with a check badge. Phone: the same three columns at 12 px label size; values are compact numbers; rows 56 px tall. S5-c's dossier reuses the partial unchanged.
- S5-b grows from S to **M**.

### 3.5 A live war room on the KvK tab (new PR S5-b2)

**No input.** `/kvk` resolves the kingdom (DC-6, section 2.6) and opens `/kvk/{kid}`. The page **is** the war room whenever the kingdom has a current pairing.

**Layout, top to bottom (phone and desktop):**

1. **War band** (full width, glass on the aurora): the phase bar (`K/_PhaseBar`: Draw, Prep 1 to 5, Battle, Result) with the current phase marked, a countdown to the end of the current phase (`K/_Countdown`), and the Live pill (G6). Desktop: one row. Phone: phase bar on one row, countdown and Live pill on the next.
2. **Scoreboard** (S5-b, section 3.4) with kingdom banners where stored.
3. **Prep days** (S5-b rows).
4. **Head-to-head** (section 3.4).
5. **Next moves**: link rows to Opponent dossier, Prep boards, All pairings (S5 §4.1.3), each with its art icon.

**Light.** While the kingdom is in prep or battle, the site mood for this page is `prep` or `battle` (the page passes its kingdom's phase to `SiteMood` for this response), so the aurora and the chrome edge (G6) light up here even when the site's home kingdom is calm.

**Refresh.** The page reloads itself every `kvk.live_refresh_seconds` while a day is live (existing behaviour, S5 §4.1.3); the countdown ticks on the client.

**States.**

| State | Shows |
|---|---|
| Prep day live | full war room, Live pill, `prep` light |
| Battle day | war band at Battle, scoreboard of the season, `battle` light, link to the dossier first |
| Between prep days | war band with "Next: Day 3 starts in 5 h", no Live pill |
| Season ended | war band at Result, the result as a scoreboard ("We won 3–2"), no light |
| No pairing (bye or between seasons) | "No KvK this week for Kingdom 240." / "لا توجد حرب ممالك لهذه المملكة هذا الأسبوع." with the next draw time when the schedule knows it, last season's result, and "All pairings" |
| Saved copy (DC-4) | everything from stored copies with the saved line; countdowns still run |
| No kingdom known | the pick page (section 2.6) |

**Wording.**

| Key | English | Arabic |
|---|---|---|
| `Kvk.WarRoom.Title` | War room: Kingdom {0} | غرفة الحرب: المملكة {0} |
| `Kvk.WarRoom.Live` | Live | مباشر |
| `Kvk.WarRoom.EndsIn` | {phase} ends in {time} | تنتهي {phase} خلال {time} |
| `Kvk.WarRoom.Next` | Next: Day {0} starts in {1} | التالي: اليوم {0} يبدأ خلال {1} |
| `Kvk.WarRoom.NoKvk` | No KvK this week for Kingdom {0}. | لا توجد حرب ممالك للمملكة {0} هذا الأسبوع. |
| `Kvk.WarRoom.Result.Won` / `.Lost` | We won {0}–{1} / We lost {0}–{1} | فزنا {0}–{1} / خسرنا {0}–{1} |

### 3.6 Movers, stalling and growth on top of the alliance page (S4-e, extended)

S4 §4.6 puts gainers and stallers in a Growth **tab**. This plan moves the answer to the top: a **pulse strip** under the alliance hero, on every tab:

| Tile | Shows | Source |
|---|---|---|
| Movers | the top `alliance.pulse.movers_shown` (3) gainers over `alliance.pulse.window_days` (7): 40 px avatar, name, "+84M" | `HistoryService` rankings (existing gainers) through S2 `IInsightEngine` |
| Stalling | the count of members whose power changed less than `alliance.pulse.stall_percent` (0.5%) over the window with at least `alliance.pulse.min_days` (3) stored days, the first three avatars, link to Member activity | same series |
| Growth | the alliance's 7-day change as a scoreboard numeral, a sparkline, and S2's `Rel7` label ("Faster than the kingdom", "Slower than the kingdom", "In line with the kingdom") | S2 `SeriesInsight.Rel7` |

Desktop: three tiles in a row. Phone: one card with three rows (64 px each), movers' avatars inline. States: fewer than `alliance.pulse.min_days` stored days: one line "Pulse appears after {n} days of history." Opted-out members are dropped from movers and stalling (S1 surface `Roster`, mask). The Growth tab keeps the full rankings, the pyramid and the TC division strip. S4-e's size stays L.

### 3.7 Top-10 power concentration and the town-centre division strip

- **Concentration ring.** On the kingdom page (S4-f), the existing top 1 / 10 / 20 shares become one `K/_Ring` (S9's component) showing the top-`kingdom.concentration_ring_top` (10) share of kingdom power as a big centred percentage, with the top-1 and top-20 shares as two small chips beside it. The dossier (S5-c) shows the ring for both kingdoms side by side (G4 order). `K/_Ring` is S9's component (S9 §4.9 owns its design); it is created by whichever of S5-c and S9-a lands first, the pattern the Q1 index already uses for `.k-feed`.
- **Division strip** (`K/_DivisionStrip`, new partial, created by S5-c, reused by S4-e and S4-f): one full-width bar split into town-centre divisions by player count, highest division at the inline start, each segment labelled with its range and count ("TC 30+ · 412"), colours `--k-series-1..n` in order, a text legend below, and a coverage line ("Based on 1,830 of 2,310 players we track."). Divisions come from the one existing key S2's sweep already defines, `alliance.tc_bucket_bounds` (default `20,24,29`, giving "up to 20", "21–24", "25–29", "30+"); the kingdom page and the dossier read the same key, so every strip on the site has the same divisions (no new key). Used on the kingdom page (all stored players of the kingdom), the alliance Growth tab and the pulse-strip card link (members), and the dossier (both kingdoms stacked, us first).

### 3.8 "New this week" (new PR S4-l)

A kingdom page section (and the source for a card on S9's signed-out kingdom briefing):

| Group | Rule | Source |
|---|---|---|
| Moved in | players whose `transfer` change event in the last `intel.new_week_days` (7) days ends in this kingdom | S4 `change_events` |
| New strong alliances | alliances in this kingdom's top 20 by power today that were not in it `intel.new_week_days` ago | S4-g board captures when present, else `kingdom_snapshots` alliance lists |
| New in the top 10 | players in the kingdom's top 10 by power now and not a week ago | S4-g board captures (group hidden without them) |
| New gift codes | codes published in the window | `GiftCodeStore` |

Each group shows up to `intel.new_week_rows` (5) rows with art (G1) and the shield "new" badge (G5). Empty week: "Nothing new this week." with "See the kingdom's boards". Opted-out players are dropped (S1 surface `Board`). No API calls.

### 3.9 How this maps onto Q1 PRs (no duplicates)

| Feature | Already planned in | This plan |
|---|---|---|
| Visual language G1 to G8 | none | **DC-11** writes it into DESIGN.md (ship now) |
| Hero portraits, gear icons, fallback | S4-d hero lineup (A9) uses `HeroDto.Icon` only | **DC-9** (new): `K/_GameArt`, sources 1 to 3, game tables `heroes`, `gear-icons`; **S4-d** uses it and gains dependency DC-9 |
| Mirrored head-to-head, numbered day badges | S5-b day bars (mirrored), S5-c reuses `_HeadToHead` | **S5-b extended** (S to M): shield day badges, scoreboard head, mirrored head-to-head |
| Live war room, no input | S5-b verdict and auto-reload; S9-c removes Home's War Room | **S5-b2** (new): war band, mood light on the page, `/kvk` resolution (with DC-6) |
| Movers, stalling, growth on top | S4-e Growth tab; S9-e Home alliance pulse | **S4-e extended**: pulse strip on every tab (S9-e keeps its Home card, same data) |
| Top-10 concentration | S4-f concentration (existing figures), S5-c composition bars | **S4-f extended**: `K/_Ring`; **S5-c**: ring for both kingdoms (`K/_Ring` from whichever of S5-c and S9-a lands first) |
| Town-centre division strip | S4-e TC spread, S5-c TC level counts | **S5-c extended** creates `K/_DivisionStrip`; S4-e and S4-f reuse; one bounds key (`alliance.tc_bucket_bounds`) |
| "New this week" | none (S4-e "Joined" badges only) | **S4-l** (new) |
| KvK history table | Q2 B5 (`kvk.history` row not added in Q1) | unchanged: stays Q2 |

### 3.10 Proposed DESIGN.md diff (applied by DC-11, not edited here)

Replace the **Overview** opening and add the rules below. Everything else in DESIGN.md stays.

```diff
 **Creative North Star: "The Night Window"**
-Kingdom Command is a window onto the kingdom at night: a true-black ground with slow, soft light behind frosted glass. The light is the only decoration. It drifts, it takes the colour of whatever is happening (a KvK battle, a fresh gift code), and it never competes with the numbers sitting on the glass in front of it. A member checks one figure in five seconds; an officer reads a whole roster; both should feel the page is calm and alive rather than busy.
+Kingdom Command is the war table at night: a true-black ground with slow coloured light behind frosted glass, and the game's own faces on the table. The light takes the colour of what is happening (a KvK battle, a prep day, a fresh gift code) and lights the edges of the chrome when the moment is live. Heroes, gear, flags and avatars are shown as art; the one number a page is about is a scoreboard numeral; us-versus-them is always mirrored. A member checks one figure in five seconds; an officer reads a whole roster; both should feel the page is bold and alive, never busy.
+
+**Direction (2026-12-06, owner): bold, game-like.** Big game art (hero portraits 48 to 64 px, gear icons), live mood lighting, a war-room feel during KvK.
 
 **Key Characteristics:**
 - True black ground, frosted-glass surfaces, a slow drifting aurora behind everything.
+- Game art leads every game thing: portraits, gear, flags, avatars; never an empty square.
+- Scoreboard numerals for the page's one number; mirrored versus layouts with a centre shield seal.
```

```diff
 ### Aurora
-- **Aurora 1 to 3** (Night `#5B2BFF`, `#00C6FF`, `#B04BFF`): the three drifting glows. They are the only large areas of colour on the page.
+- **Aurora 1 to 3** (Night `#5B2BFF`, `#2E5BFF`, `#B04BFF`): the three drifting glows. They are the only large areas of colour on the page. The ambient light never uses the accent's colour (cyan belongs to the accent).
+
+### Quality tiers
+- **Tier 1 to 5** (`--k-tier-1..5`; Night `#8E8E96`, `#30D158`, `#3E8BFF`, `#B04BFF`, `#FF9F0A`): data colours for game-art rings, gear chips and tier badges, always with the tier word.
```

```diff
+### Named Rules (new)
+**The Art First Rule.** A hero, gear piece, alliance or player is drawn with its art at the size scale (64 lineup, 56 pass, 48 rows, 40 roster, 32 gear). Missing art becomes a monogram on the tier colour, never an empty square.
+**The Scoreboard Rule.** The one number a page is about uses `--k-num-hero` (800 weight, tabular, Latin digits, no wrap) and counts up once.
+**The Mirror Rule.** Us is at the inline start in series 1, them at the inline end in series 2, bars grow outward from a centre shield seal; the winner of a row is marked by a check and weight, not colour alone.
```

```diff
 ## Shapes
-... The crest's pointed-base shield is the only angular shape.
+... The crest's pointed-base shield is the only angular shape. It is also the badge shape (`K/_ShieldBadge`) for day numbers, top-3 ranks and the "new" marker.
```

```diff
 ## Layout
-Below 1024px, navigation is a floating glass pill tab bar (Home, Scout, KvK, Events, More), ...
+Below 1024px, navigation is a floating near-opaque glass pill tab bar (Today, Codes, Alliance, Scout, KvK), ... Account, appearance and language live in the Me menu at the end of the header.
```

```diff
 ## Moods
-... A mood never changes text, surfaces or controls.
+... During `prep` and `battle` the mood also draws the 2 px edge line of the top bar and tab bar in the mood colour (opacity breathing, off under reduced motion). A mood never changes text, surfaces or controls.
```

```diff
 ### Don't:
-- **Don't** let the mood change anything except the aurora's tint.
+- **Don't** let the mood change anything except the aurora's tint and, when live, the chrome's edge line.
+- **Don't** draw a game thing as text alone when its art exists, or leave an empty grey square where art is missing.
```

The Motion section adds: "Day bars and head-to-head bars fill from the centre once, at most 600 ms, on first view; never on tables." The Colors section lists the new tokens `--k-surface-chrome`, `--k-text-chrome`, `--k-tier-1..5`, `--k-num-hero` and the Day aurora at 70%.

### 3.11 Admin settings

| Key | Page | Type | Default | Meaning |
|---|---|---|---|---|
| `gameart.enabled` | Game data > Tables (S2-7b; until then Settings > Appearance) | bool | true | show game art; off draws monograms only |
| `gameart.remote_fetch_enabled` | same | bool | true | fetch art URLs from game tables into the image store |
| Game tables `heroes`, `gear-icons` | Game data > Tables | table | seeded | names, URLs, quality, source, checked on |
| `kvk.warroom.enabled` | All settings > KvK (S5 group) | bool | true | war-room layout on `/kvk/{kid}` |
| `kvk.warroom.chrome_glow` | All settings > KvK | bool | true | the live edge line (G6) |
| `kvk.warroom.page_mood` | All settings > KvK | bool | true | the page's kingdom phase sets the mood for that page |
| `alliance.pulse.enabled` | History > Intel (S4 group) | bool | true | pulse strip |
| `alliance.pulse.window_days` | History > Intel | int 3-30 | 7 | window |
| `alliance.pulse.movers_shown` | History > Intel | int 1-5 | 3 | movers listed |
| `alliance.pulse.stall_percent` | History > Intel | decimal 0-5 | 0.5 | stall threshold |
| `alliance.pulse.min_days` | History > Intel | int 2-14 | 3 | days needed before the strip shows |
| `kingdom.concentration_ring_top` | History > Intel | int 5-50 | 10 | N for the ring |
| `alliance.tc_bucket_bounds` (existing S2 sweep key, now read by every division strip) | History > Intel | int list | 20,24,29 | division bounds |
| `intel.new_week_enabled` | History > Intel | bool | true | "New this week" |
| `intel.new_week_days` | History > Intel | int 3-14 | 7 | window |
| `intel.new_week_rows` | History > Intel | int 1-20 | 5 | rows per group |

### 3.12 Acceptance checks

1. No rendered page contains `k-hero-icon--blank` or an `<img>` without a resolved `src`; a fixture hero with no `Icon` and no game-table row renders a monogram with its name as the accessible name.
2. A hero with a game-table URL and no API icon renders `/img/{hash}` after the image job runs once; before that, a monogram.
3. Profile lineup at 390 px: five 64 px portraits in a snap strip; at 1280 px, five across.
4. `/kvk/240` on a live prep day shows the war band, a Live pill, the scoreboard with "3–1", numbered shield badges "1" to "5", the mirrored head-to-head, and `<html data-mood="prep">` even when the site's home kingdom is calm; the top bar edge line is drawn (computed 2 px border in the mood colour) and absent under reduced motion's animation (line present, no animation).
5. `/kvk` with a remembered kingdom lands on the war room in one redirect.
6. The alliance page shows the pulse strip above the tabs with three movers, the stall count and the growth label; an alliance with 2 days of history shows the "Pulse appears after" line.
7. The kingdom page ring shows the top-10 share equal to `sum(top 10 power) / kingdom power` to one decimal; the division strip's segment counts add up to the coverage count.
8. "New this week" lists a fixture transfer into the kingdom and a new top-20 alliance; an opted-out player is not listed.
9. Visual regression (screenshot journeys, phone and desktop, en and ar): war room, alliance hero with pulse strip, profile lineup; stored as baselines in `Kingshot-Utils.Journeys/Screens/`; a diff over 2% of pixels fails.

### 3.13 Tests

| Level | Tests |
|---|---|
| Unit | `GameArtResolver` source order and fallback; monogram initials (Latin, Arabic, CJK names, emoji); `ShieldBadge` states; mirrored row maths (scale to the larger side, ties); pulse maths (stall rule, min days); division bounds parsing; new-this-week rules |
| Integration | game tables seeded with sources; image job fetches a game-table URL into the store; war room page mood override; pulse strip with seeded snapshots; opt-out on every list |
| Accessibility | art `aria-label`s; shield badges have text states; mirrored rows readable without colour |
| Journeys | the three screenshot baselines; Arabic mirroring of the versus layouts (us on the right) |

### 3.14 PRs

| PR | What | Size | Deps | Migration | Tier |
|---|---|---|---|---|---|
| **DC-11** | Design docs: DESIGN.md direction (section 3.10), new surface brief (section 6) | S | none | none | Essential (ships now; builders follow it) |
| **DC-9** | Game art: `K/_GameArt`, `38-gameart.css`, tier tokens, monograms, slot glyphs, game tables `heroes` and `gear-icons` (seeded by `GameDataSeeder`, no SQL migration), image-store fetch of table URLs, `_HeroCard` uses it | M | S2-7, DC-11 | none (rows seeded by S2-7's seeder) | Essential (S4-d depends on it) |
| S5-b (extended) | shield day badges, scoreboard head, mirrored head-to-head (`K/_ShieldBadge`) | M (was S) | as before | none | Essential |
| **S5-b2** | War room: war band, page mood, chrome edge light, states, `/kvk` resolution with `IEntryContext` | S | S5-b, DC-6 | none | Essential |
| S4-d (extended) | hero lineup on `K/_GameArt`, gear grid, collapsed all-"Not available" gear | L (unchanged) | adds DC-9 | as before | Essential |
| S4-e (extended) | pulse strip; division strip reuse | L (unchanged) | adds DC-10 | as before | Essential |
| S4-f (extended) | concentration ring; division strip reuse | L (unchanged) | as before | as before | Essential |
| S5-c (extended) | creates `K/_DivisionStrip`; ring for both kingdoms | M (unchanged) | as before | none | Essential |
| **S4-l** | New this week | S | S4-f, S4-a | none | Can slip: the kingdom page answers without it |

---

## 4. Arabic and wrapping fixes (issue P1-4)

### 4.1 Evidence and root causes

| # | Finding | Root cause (file:line) |
|---|---|---|
| A1 | On `/gift-codes`, "ينتهي" and "عُثر عليه" render in JetBrains Mono with 0.608 px letter-spacing | three rules share the class `.k-code` in one bundle (`Kingshot-Utils.csproj:40` joins every `v2/app/*.css`): the inline chip `60-home.css:114-124` (`font-family: var(--k-font-mono); letter-spacing: 0.04em`) and `60-accounts.css:140-148` also match the card `li.k-code` (`60-gifts.css:51`), so the whole card, including `.k-code__meta` and `.k-code__expiry-label` (`60-gifts.css:194-214`, from `_CodeExpiry.cshtml:5` and `_CodeFound.cshtml:5`), inherits mono and tracking. 0.04em of 15.2 px is the 0.608 px. |
| A2 | "Expires —" for a code with no expiry | `Features/GiftCodes/Views/GiftCodes/_CodeExpiry.cshtml:10-13` prints a dash (the words exist only for screen readers) |
| A3 | Arabic desktop Home: countdown tiles stack vertically; English: the unit label breaks "MINUTE / S" on Home and Events | `.k-cd__unit` has `overflow-wrap: anywhere` (`50-countdown.css:85-92`), which lets the browser break inside a word **and** shrinks the tile's min-content width to one letter; `.k-cd` is `inline-block` (`:6-10`), so in a narrow grid track each tile wraps onto its own row |
| A4 | Pass card "17.5 مليون" wraps | `.k-pass__value` (`52-pass.css:143-144`) is `--k-text-4xl` with no `nowrap`, and the compact formatter joins number and unit with an ordinary space |
| A5 | Tab "حرب الممالك" wraps | the tab bar uses `Nav.Kvk`; `.k-tabbar .k-tab-label` allows wrapping on purpose (`10-shell.css:537-544`) |
| A6 | Footer reads "Century .Games" in Arabic; at 390 px "Games." is alone on the last line on every page | `_Layout.cshtml:205` wraps the name in a bare `<bdi>` by string replace and leaves the full stop outside, then the paragraph wraps freely |
| A7 | RTL dropdown carets render "<" | `.k-topnav-caret` (`10-shell.css:176-183`) is drawn with `border-inline-end` and `border-block-end` turned 45 degrees; in RTL `inline-end` is the left border, so the chevron turns sideways. A down caret has no reading direction. |
| A8 | Floating search button covers the first field and gift-code text on phones | `.k-spot-btn--tab` (`51-spotlight.css:49-53`) in the slot above the tab bar (`10-shell.css:546-550`) floats over content |
| A9 | Gift auto-redeem notice squeezed to about 110 px | the notice is a flex item with no `min-inline-size: 0` and no basis, so the action button wins the row |
| A10 | Spotlight shows two adjacent X buttons | covered by DC-7 (section 2.7) |

### 4.2 The fix list (DC-2, ships now)

| # | Fix | Files and selectors |
|---|---|---|
| 1 | The inline code chip gets its own class, `.k-code-chip`; `.k-code` means only the gift card. The chip keeps mono and tracking (codes are Latin). The card uses the text font; only `.k-code__text` is mono, with `dir="ltr" translate="no"`. | `60-home.css:114-124` and `60-accounts.css:140-158` rename to `.k-code-chip`; views that draw the chip (Home `_GiftCard.cshtml`, `_IntelFeed.cshtml`, the claim run and account pages: every `class="k-code"` that is not `li.k-code`) switch class; `60-gifts.css:108-117` (`.k-code__text`) carries the mono font |
| 2 | "No expiry known" in words, visible. | `_CodeExpiry.cshtml:10-13` prints `GiftCodes.NoExpiry`; resx EN "No expiry known", AR "لا يُعرف تاريخ الانتهاء" |
| 3 | Countdown units never break inside a word; tiles share one row. | `50-countdown.css`: `.k-cd { display: block; inline-size: 100%; }`; `.k-cd__unit { overflow-wrap: normal; white-space: nowrap; letter-spacing: 0.06em; }` (Arabic reset stays at `:94-97`); `.k-cd__tile { flex: 1 1 0; min-inline-size: 3.75rem; }`; `.k-cd__tiles { flex-wrap: nowrap; }` and a container query (`container-type: inline-size` on `.k-cd`) that allows wrapping only below 15rem |
| 4 | Big numbers never wrap; number and unit stay together. | `52-pass.css:143-144`: `.k-pass__value { white-space: nowrap; font-size: clamp(2rem, 9vw, var(--k-text-4xl)); unicode-bidi: isolate; }`; the compact formatter (`Html.CompactPlain`, `Html.CompactNumber`) joins number and unit with U+00A0 in every language |
| 5 | KvK stays Latin in the tab bar; tab labels never wrap. | the tab loop in `_Layout.cshtml` uses `Nav.Tab.{id}` when that key exists (`Nav.Tab.Kvk` = "KvK" in every resx, inside `<bdi dir="ltr">`); `10-shell.css:537-544`: `white-space: nowrap; overflow: hidden; text-overflow: ellipsis; overflow-wrap: normal` |
| 6 | The footer's company name is one isolate, with the full stop outside, and no one-word last line. | `Footer.Unofficial` becomes "Unofficial fan tool, not affiliated with {0}." / "أداة غير رسمية صنعها لاعبون، ولا علاقة لها بشركة {0}."; `_Layout.cshtml:205` formats `{0}` as `<bdi dir="ltr" class="k-nowrap">Century Games</bdi>` (no string replace); `.k-footer p { text-wrap: balance; }` |
| 7 | Down carets use physical sides. | `10-shell.css:176-188`: `border-right` and `border-bottom` instead of the inline and block logical sides (with a comment: a down caret has no reading direction) |
| 8 | The floating search button never covers a field. | `10-shell.css`: `body:has(:is(input, textarea, select):focus) .k-search-slot--tabbar, body:has([data-page-search]) .k-search-slot--tabbar { display: none; }`; pages with their own search field mark it `data-page-search` |
| 9 | The auto-redeem notice takes the row. | the gift page's notice row: notice `flex: 1 1 18rem; min-inline-size: 0;` and the button `flex: none` |
| 10 | No tracking and no mono on Arabic text anywhere. | every rule with a non-zero `letter-spacing` or the mono font either carries the existing `/* Latin ... */` marker (it only ever holds Latin) or gets a `:lang(ar)` reset; DC-2 fixes the rules the lint test (4.4 A) finds |

### 4.3 The reusable rule set (DESIGN.md gets it through DC-11; S8-f enforces it everywhere)

| # | Rule |
|---|---|
| R1 | **Names and tags are isolates.** Player and alliance names: `<bdi dir="auto">`; tags: `<bdi dir="ltr">[TAG]</bdi>` (S8-f's `Html.PlayerName`, `Html.AllianceTag`). |
| R2 | **Numbers are isolated and whole.** `.k-num` and `data.num` are `direction: ltr; unicode-bidi: isolate; white-space: nowrap`. A number never wraps away from its unit, sign or `%`; the formatter uses U+00A0 between number and unit. Latin digits in every language (S8-f `i18n.number_styles`). |
| R3 | **No tracking in Arabic.** A non-zero `letter-spacing` is allowed only on Latin-only content (marked) or with a `:lang(ar)` reset to 0. |
| R4 | **No mono in Arabic.** The mono font is only on elements that hold Latin-only content (codes, IDs, coordinates), which carry `dir="ltr" translate="no"`. A container is never mono. |
| R5 | **No case transforms in Arabic.** `text-transform: uppercase` has a `:lang(ar)` reset (Arabic has no capitals). |
| R6 | **Game terms stay Latin.** KvK, R1 to R5, UTC, TC, VIP and alliance tags stay in Latin in every language, isolated `dir="ltr"`. |
| R7 | **Direction-neutral glyphs use physical sides.** Down and up carets, play icons and clocks do not mirror; "next" and "back" chevrons do (logical properties). |
| R8 | **Labels in small boxes break only between words.** Tabs, tiles, chips and countdown units use `overflow-wrap: normal` with `nowrap` and an ellipsis, or `text-wrap: balance` where two lines are allowed. `overflow-wrap: anywhere` is for user content (names, codes), never for labels. |
| R9 | **Latin names inside sentences are placeholders.** A Latin brand or name inside a translated sentence is a `{n}` placeholder rendered as a `dir="ltr"` isolate; punctuation stays in the resource string, outside the isolate. |
| R10 | **Arabic uses the Arabic face.** Noto Sans Arabic leads on `:lang(ar)` for display and text alike, including scoreboard numerals' labels; numerals themselves stay Inter (Latin digits). |

### 4.4 The automated check

**A. CSS lint (source scan), `ArabicCssRulesTests`** in `Kingshot-Utils.Tests/V2/` beside `AppCssTests.cs`. Reads `wwwroot/css/v2/app/*.css` and fails on:
- a `letter-spacing` other than `0`/`normal`, or `font-family: var(--k-font-mono)`, in a rule with no `/* Latin` marker on the declaration and no `:lang(ar)` rule for the same selector setting `letter-spacing: 0` (R3, R4);
- `text-transform: uppercase` with no `:lang(ar)` reset (R5);
- `border-inline-*` or `inset-inline-*` inside a selector containing `caret` (R7);
- `overflow-wrap: anywhere` in a selector containing `label`, `unit`, `tab`, `chip` or `badge` (R8);
- two rule blocks in different files whose selector is the same bare class (the A1 class of bug), unless listed in an allow file.

**B. Layout journey, `ArabicLayoutJourney`** (`Kingshot-Utils.Journeys/Journeys/`), at 390 x 844 and 1280 x 800, Arabic and English, on a route list. In-page checks:
1. every `.k-num`, `.k-pass__value`, `.k-cd__unit`, `.k-tab-label` and `[data-nowrap]` element's text sits on exactly one line. Measure the text, not the element: `Element.getClientRects()` returns one rectangle for a block or grid item (`.k-cd__unit` is a grid item) even when its text wraps. The check builds a `Range` over the element's contents (`range.selectNodeContents(el)`), takes `range.getClientRects()`, drops zero-width fragments, and groups the rest into lines by rounded `top` (fragments within 2px count as one line). There must be exactly one group. A fixture page in the journey with a deliberately wrapping `.k-cd__unit` proves the check fails when it should;
2. every `.k-cd__tile` of a countdown has the same `offsetTop` (one row) at 360 px and wider;
3. no element whose own text contains an Arabic letter has a computed `letter-spacing` other than `0px` or a computed font family starting with "JetBrains Mono";
4. the footer paragraph's last line holds more than one word;
5. `document.documentElement.scrollWidth <= clientWidth` (no sideways scroll);
6. every `.k-topnav-caret` points down (its computed `border-right-width` is the drawn side in both directions).

DC-2 runs B on five pages: `/`, `/gift-codes`, `/events`, `/kvk/{kid}` (fixture), `/alliances/{kid}/{tag}` (fixture). **S8-f** extends it to every route in `Kingshot-Utils.Tests/Pages/RouteCatalog.cs` and adds R1, R2 and R6 checks (raw names outside the helpers, numbers outside `.k-num`, KvK in Arabic text not isolated), folding A and B into I1's "resx health and bidi" work.

### 4.5 Wording

| Key | English | Arabic |
|---|---|---|
| `GiftCodes.NoExpiry` | No expiry known | لا يُعرف تاريخ الانتهاء |
| `Footer.Unofficial` | Unofficial fan tool, not affiliated with {0}. | أداة غير رسمية صنعها لاعبون، ولا علاقة لها بشركة {0}. |
| `Nav.Tab.Kvk` | KvK | KvK |

### 4.6 Admin settings

None new. The number style (`i18n.number_styles`) and the Languages page stay S8-f's.

### 4.7 Acceptance checks

1. On `/gift-codes` in Arabic, `.k-code__expiry-label` has `letter-spacing: 0px` and a Noto Sans Arabic font; the code text alone is mono.
2. A code with no expiry reads "No expiry known" (and the Arabic text), never a dash.
3. Home and Events countdowns: tiles on one row at 360 px and up in both languages; the unit label is one line ("MINUTES").
4. The pass card's power reads "17.5 مليون" on one line at 390 px in Arabic and "17.5M" in English.
5. The tab bar in Arabic reads "KvK" on one line.
6. The footer in Arabic shows "Century Games." in the right order with the full stop after the name; at 390 px in English the last line has at least two words.
7. In Arabic the top-bar carets point down.
8. Focusing any field on a phone hides the floating search button.
9. `ArabicCssRulesTests` and `ArabicLayoutJourney` pass.

### 4.8 Tests

| Level | Tests |
|---|---|
| CSS source | `ArabicCssRulesTests` (4.4 A) |
| Unit | compact formatter joins with U+00A0 (en, ar); footer formatting puts the full stop outside the isolate |
| Journeys | `ArabicLayoutJourney` (4.4 B) on five pages; `GiftCodesJourney` gains the Arabic label checks |

### 4.9 PRs

| PR | What | Size | Deps | Migration | Tier |
|---|---|---|---|---|---|
| **DC-2** | Arabic and wrapping hotfixes: fixes 1 to 10, `ArabicCssRulesTests`, `ArabicLayoutJourney` on five pages | S | none | none | Essential (ships now, second code PR) |
| S8-f (extended) | `ArabicLayoutJourney` over every route, R1, R2 and R6 checks, rule set in the Languages audit | M (unchanged) | as before | none | Can slip (unchanged; DC-2 already fixed what users see) |

---

## 5. Alliance page cleanup (issue P1-5)

### 5.1 Evidence

| Finding | Where |
|---|---|
| `<h1 id="alliance-title"></h1>` renders empty | `Features/Alliances/Views/Alliances/Details.cshtml:126` passes `TitleContent(a.Tag, a.Name)` (built at `:17-23` as a `HtmlContentBuilder`). `Views/Shared/K/_PageHeader.cshtml` writes `Model.TitleContent` **twice**: first in the decorative tuck bar (`:6`), then in the `h1` (`:8`). Razor's buffered writer moves an `IHtmlContentContainer` into the page buffer instead of copying it (`HtmlContentBuilder.MoveTo` empties the builder), so the first write takes the content and the `h1` gets nothing. The tuck bar is `aria-hidden`, so the page has no accessible title at all. |
| The name appears only as an H2 in the pass card, about 500 px down at 390 px | `Details.cshtml:129` (`K/_Pass`) |
| Above the roster on a phone: flag, an unlabeled orange swatch, kingdom chip, "Compare with another alliance", two timestamps, the pass card, then the same power again | `:78` (`.k-ally-swatch`, `aria-hidden`, no words), `:79`, `:107` (compare button), `:128` (`K/_DataStatus`) plus the pass card's own age, `:129` (pass power) and `:131-135` (stat grid power, rank, members) |
| Roster paged 25 of 99; sort not carried to CSV or share | `Features/Alliances/RosterPaging.cs`, `K/_Pager` at `:189`; no CSV today (S4-e adds one); the pass card's share link (`:129`, `KPassVm` href) drops `?sort=` |
| Quiet members not next to the roster | the link sits in the facts line (`:96-99`, `/history/quiet?a=...`), far from the roster |
| "Roster" twice | `<h2>` `Alliances.Roster` (`:139`) and the table caption with the same key (`:146`) |
| "Compare alliances" twice on `/alliances` | the Scout hub draws the compare form and a compare link |
| Tool tiles in six colours | `Features/Home/Views/Home/_AllianceTools.cshtml:19-28` tones `gold`, `ember`, `sage`, `crimson`, `violet`, `teal`, styled `60-home.css:551-567`; breaks the One Accent Rule |

### 5.2 Decisions

1. **Fix the title for every page, in the partial.** `K/_PageHeader` renders `TitleContent` once into a string (`IHtmlContent.WriteTo` a `StringWriter`, HTML-encoded parts already encoded) and writes that `HtmlString` into both places. Any caller may then pass a builder. The alliance view also builds an `HtmlString` directly (belt and braces).
2. **One hero.** The pass card and the stat grid merge into one hero card: flag (56 px, G1), name and tag as the real `h1`, kingdom chip, leader, then a scoreboard row of three: **Power** (scoreboard numeral, G3, with its rank chip "#7 in K240"), **Members** ("98 / 100"), **7-day change** (from the stored history; "Not available" without a baseline). Power is shown once. The swatch becomes a labelled chip "Alliance colour" (only when the owner set a colour; otherwise not drawn). One data age line (`K/_DataStatus`) for the page. Actions (Track/Watch, Compare, Share, owner's Colour link) are one row of glass buttons; on phones the row shows Share and a "More" button opening a `K/_Sheet` with the rest.
3. **Roster in the first screen.** Directly under the hero; on a 390 x 844 phone the roster heading and at least the first two members are visible without scrolling (the hero is at most 360 px tall on phones).
4. **Show all members, sortable.** No pager: an alliance has at most 100 members (the game's cap; setting below), so the roster renders every row and sorts on the server (`?sort=&dir=`, existing `k-sort-header`). A roster larger than `alliance.roster_show_all_max` falls back to the pager (S4-e's filters handle the rest).
5. **Sort carries everywhere.** The current `sort` and `dir` are added to the share link, the copy-link button, and (when S4-e ships) the CSV link and copy-roster summary. The roster's sort state is in the address, so a shared link opens sorted the same way.
6. **Quiet members beside the roster.** The roster heading row holds the heading "Members (98)", a "Member activity" chip with the quiet count ("Quiet: 6"), and the share and download actions. Until S4-e it links to `/history/quiet?a=K/TAG`; after S4-e it is the Quiet tab.
7. **No doubles.** The table caption becomes visually hidden (screen readers keep it, `k-sr`); the heading is the only visible "Members". On `/alliances` (until S3-b redirects it) only one compare entry remains: the form.
8. **One accent for tool tiles.** Every `.k-home-tile` uses the accent for its icon tile (gradient `--k-accent` to `--k-accent-2` at 16% on the surface) and neutral text; `data-tone` and the six tone rules are deleted. S9-c deletes the tiles later; this keeps the rule until then.

### 5.3 Files and selectors

| File | Change |
|---|---|
| `Views/Shared/K/_PageHeader.cshtml:6,8` | render `TitleContent` once to a string, write it twice |
| `Features/Alliances/Views/Alliances/Details.cshtml` | `TitleContent` returns `HtmlString`; hero merge (`:124-136` replaced by one hero block); swatch chip; one `K/_DataStatus`; actions row; roster section moves up and gets the heading row; pager only above the show-all limit; caption `k-sr` |
| `Features/Alliances/AllianceViewModels.cs`, `RosterPaging.cs` | `ShowAll` when `MemberCount <= alliance.roster_show_all_max`; 7-day change from the history store (read only, already stored) |
| `Views/Shared/K/_Pass.cshtml` | the alliance page no longer draws it (player pages keep it until S4-d); the share link takes the current query's `sort` and `dir` |
| `wwwroot/css/v2/app/60-alliances.css` | `.k-ally-hero` grid: identity, scoreboard row, actions; phone height cap; `.k-ally-roster-head` row; `.k-ally-swatch` becomes `.k-ally-colour-chip` |
| `Features/Home/Views/Home/_AllianceTools.cshtml:17-28`, `60-home.css:551-567` | tones removed, one accent rule |
| resx EN/AR | keys below |

### 5.4 Design

**Phone (390 px), first screen:** top bar; hero card: flag 56 px at the inline start, then the `h1` "[NAM] Nameless Ones" (tag isolate plus name isolate) and on the next line the kingdom chip "K240" and "Leader: Aziz"; scoreboard row of three columns (Power "4.1B" with "#7 in K240" under it; Members "98/100"; 7 days "+2.3%"); one age line "Updated 12 min ago"; actions row (Share, More). Then the roster head row: "Members (98)", chip "Quiet: 6", sort note "Sorted by power"; then member cards (S4-e's card layout when it ships; until then the existing table-to-cards view below 640 px).

**Desktop (1280 px):** hero across the full width: identity on the inline start, scoreboard row in the middle, actions on the inline end; roster below as the full table with sticky head, all rows, sort heads.

**States.**

| State | Shows |
|---|---|
| Normal | as above |
| Not found / pending / failed | unchanged (`Details.cshtml:32-43`), with the header title fixed by the partial |
| Saved copy (DC-4) | hero and roster from the stored copy, the saved line in place of the age line |
| No roster | the empty state of section 2.9 ("It is read on the next refresh." with Refresh now) |
| Removed (opted-out) members | unchanged: "Hidden player" rows, not linked |
| More than `alliance.roster_show_all_max` members | the pager returns below the table |
| Arabic | mirrored; tag `dir=ltr`; numbers isolated (section 4.3) |

**Wording.**

| Key | English | Arabic |
|---|---|---|
| `Alliances.Members.Heading` | Members ({0}) | الأعضاء ({0}) |
| `Alliances.Quiet.Chip` | Quiet: {0} | خاملون: {0} |
| `Alliances.SortedBy` | Sorted by {0} | مرتّب حسب {0} |
| `Alliances.Change7d` | 7 days | 7 أيام |
| `Alliances.ColourChip` | Alliance colour | لون التحالف |
| `Alliances.MembersOfCap` | {0}/{1} | {0}/{1} |
| `Alliances.More` | More | المزيد |

### 5.5 Admin settings

| Key | `SiteSettings` property | Page | Type | Default | Meaning |
|---|---|---|---|---|---|
| `alliance.roster_show_all_max` | `RosterShowAllMax` | Settings > Pages | int 25-500 | 150 | show every member up to this many; above it the pager returns |
| `alliance.member_cap` | the S2 sweep key `home.alliance_member_cap` (`AllianceSummaryVm.MemberCap = 100` today), read here too | (S2) | int | 100 | the "/100" in the members figure |

S4's `alliance.roster_page_size` (50) applies only above `alliance.roster_show_all_max` (S4 edited).

### 5.6 Acceptance checks

1. `/alliances/240/NAM`: `h1#alliance-title` has text "[NAM] Nameless Ones" (both isolates) and the tuck bar has the same text; a unit test renders `K/_PageHeader` with a `HtmlContentBuilder` title and asserts both copies are non-empty.
2. Power appears once on the page (one element with `data-stat="power"`); no `k-pass` element on the alliance page.
3. At 390 x 844 the roster heading and two member rows are inside the first viewport (journey, `getBoundingClientRect().top < 844`).
4. An alliance with 99 members shows 99 rows and no pager; sorting by kills keeps all 99 rows; the share link and copy link carry `sort=kills&dir=desc`.
5. The "Quiet: n" chip sits in the roster head row and links to the quiet view.
6. One visible "Members" heading; the caption is visually hidden.
7. Home tool tiles: no `data-tone` attribute; every icon tile computes the same background.
8. Arabic: the h1 reads tag then name correctly; numbers do not wrap (section 4 checks).

### 5.7 Tests

| Level | Tests |
|---|---|
| Unit | `_PageHeader` with a builder title (both copies); roster show-all threshold; share link keeps sort |
| Integration | alliance page HTML: one power, h1 text, no pager at 99 members, chip link |
| Journeys | `ScoutPagesJourney` (alliance part): first-screen roster at 390 px, sort and share; Arabic mirror |
| Visual | screenshot baseline of the alliance hero (phone and desktop, en and ar), shared with section 3.12 |

### 5.8 PRs

| PR | What | Size | Deps | Migration | Tier |
|---|---|---|---|---|---|
| **DC-3** | Title fix in `K/_PageHeader` (every page) and the alliance `HtmlString`; caption and duplicate fixes; regression test | S | none | none | Essential (ships now) |
| **DC-10** | Alliance hero merge, roster first, show all, sort carried into share, quiet chip beside the roster, colour chip, tool tiles on one accent | M | DC-3 | none | Essential (ships now) |
| S4-e (extended) | keeps DC-10's hero and roster-first order; CSV and copy summary carry `sort` and `dir`; Quiet tab replaces the chip's target; pulse strip (section 3.6) | L (unchanged) | adds DC-10 | as before | Essential |

---

## 6. Process: the surface brief and the critique gate

### 6.1 Evidence

- `.impeccable/surfaces/kingshot-utils-views-home-index-cshtml.md` still describes the retired "Chronicle Thread" world (linen ground, woad indigo, weld gold, Readex Pro, a Bootstrap note, tabs Home / Players / Alliances / KvK / More). Any design pass that reads it is pointed at the wrong world.
- `impeccable detect` cannot read `.cshtml` (Razor is not HTML until it runs), so a file-based critique of `Views/**` finds nothing and passes. Only scans of served URLs count.

### 6.2 Decisions

1. **Replace the brief** with the text in 6.3 (same file path and slug, so tools that look it up find the new one). Applied in **DC-11** with the DESIGN.md diff of section 3.10. The old text is not kept (git history has it).
2. **The critique gate scans URLs.** A design PR (any PR that changes `wwwroot/css/v2/**`, `Views/**` or `Features/**/Views/**`) runs the detector against the running app on the test database (`kingshot_test`, never the live schema), at 390 x 844 and 1280 x 800, in English and Arabic, on the route list below, and pastes the summary (score and findings count per route) into the PR description. A drop of more than 2 points against the previous PR's numbers on any route, or a new P0/P1 finding, blocks "ready for review" until fixed or explained.
3. **Route list for the gate** (kept in `.impeccable/gate-routes.txt`, added by DC-11): `/`, `/gift-codes`, `/alliance` (fixture alliance), `/intel`, `/kingdoms/{fixture}`, `/players/{fixture}`, `/kvk/{fixture}`, `/kvk/matchups`, `/sign-ups`, `/bear-hunt`, `/appearance`, `/account` (signed in). Pages added by later PRs join the list in those PRs.
4. **The CLAUDE.md / AGENTS.md flow is unchanged**; the gate lives in the PR checklist: `.github/pull_request_template.md` (it does not exist yet; DC-11 creates it, and S3-e adds its own `[ListsPlayers]` line to the same file) holds the line "Design change? Paste the URL-scan summary (390 and 1280, en and ar)."

### 6.3 The new surface brief (full text for DC-11)

```markdown
---
version: 2
slug: "kingshot-utils-views-home-index-cshtml"
primary_target: "Kingshot-Utils/Features/Home/Views/Home/Index.cshtml"
related_targets: ["Kingshot-Utils/Views/Shared/_Layout.cshtml", "Kingshot-Utils/Features/Kvk/Views/Kvk", "Kingshot-Utils/Features/Alliances/Views/Alliances/Details.cshtml"]
---

# Surface: site shell, Today (Home) and the war room

**Mode:** Operate.
**World:** Aurora, bold and game-like (DESIGN.md is the source of truth; this brief only frames the surface).
**Scope:** the shared layout (top bar, phone tab bar, Me menu, footer), the Today page ("My Command") and the KvK war room. Every other page inherits this world.

**Audience and job:**
- Members, on phones between game sessions: "what needs me today?" (codes, reset, my player, the next event) in five seconds.
- Officers: the jumping-off point into the roster, scouting and KvK, and the war room during KvK.
- Many read Arabic; every layout mirrors and every number stays whole.

**Navigation:** five tabs by job: Today, Codes, Alliance, Scout, KvK. Account, appearance and language live in the Me menu. No page opens on an empty number box: the kingdom comes from the user, then this device's last kingdom, then the site's.

**Content:**
- Today: ranked briefing cards, my player (portrait, scoreboard power, verdict), KvK now, gift codes, alliance pulse.
- War room: phase bar and countdown, scoreboard with the centre shield seal, numbered shield day badges, mirrored head-to-head, links to the opponent dossier and prep boards.

**Constraints:**
- True-black ground; the aurora must be visible behind every page (the body never paints an opaque ground).
- Game art leads every game thing (portraits 48 to 64 px, gear icons 32 px); missing art is a monogram, never an empty square.
- One accent per theme; quality tiers and chart series are data colours; moods tint the aurora and, when live, the chrome's edge line.
- EN/AR with RTL; no tracking or mono on Arabic; KvK, R4/R5, UTC and tags stay Latin.
- Readable outdoors on cheap phones; 44 px targets.
- Unofficial: no Century Games or Kingshot logos, panels or UI chrome.

**Memorable moment:** during a KvK prep day the whole site lights up: the aurora turns amber, the tab bar's edge breathes in the same light, and the war room opens on its own with the live score.

**Not this:** a grey-white card grid; gold on navy "fake game panels"; violet-and-cyan glow as decoration; every page as H1 + notice + card stack + lookup form.

**First viewport, phone (390 x 844), Today, signed in:**
1. Slim top bar: crest, kingdom chip, search, language button, Me.
2. Briefing hero with up to four ranked cards (one tap each).
3. My player: 64 px portrait, scoreboard power, verdict line.
4. Floating near-opaque tab bar: Today, Codes, Alliance, Scout, KvK.

**Critique gate:** the detector runs on served URLs (390 and 1280, en and ar), never on `.cshtml` files. Route list: `.impeccable/gate-routes.txt`.
```

### 6.4 PRs

Part of **DC-11** (section 3.14): the brief, `.impeccable/gate-routes.txt`, the PR template line, and the DESIGN.md diff. Docs only: the `changes` job skips build and deploy (S3 §3.4).

---

## 7. Build order, totals and the 6-week cut

### 7.1 The ship-now lane (first ten rows of the global order)

| Row | PR | What | Size | Deps |
|---|---|---|---|---|
| 1 | DC-11 | Design docs: DESIGN.md direction, surface brief, gate routes | S | none |
| 2 | DC-1 | Aurora visible, Night first | S | none |
| 3 | DC-2 | Arabic and wrapping hotfixes | S | none |
| 4 | DC-3 | Alliance title fix (every page header) | S | none |
| 5 | DC-6 | Remember last kingdom and alliance | S | none |
| 6 | DC-7 | Spotlight indexes every page | S | none |
| 7 | DC-5 | First screen and empty states | S | DC-6 |
| 8 | DC-4 | Saved copy when live data cannot run | M | none |
| 9 | S3-a | Navigation regrouped by job (moved forward from row 21) | M | DC-6 |
| 10 | DC-10 | Alliance hero, roster first | M | DC-3 |

All ten can start on day one except DC-5, S3-a (after DC-6) and DC-10 (after DC-3). Together about 16 build days: under two weeks on two lanes, in parallel with S1-1 and S2-1. DC-1 and DC-2 are under a day each and go first. None has a migration, so no Q1 migration number moves.

### 7.2 New PRs inside Q1

| PR | Row after | Size | Deps | Tier |
|---|---|---|---|---|
| DC-9 Game art | S2-7 | M | S2-7, DC-11 | Essential |
| S5-b2 War room | S5-b | S | S5-b, DC-6 | Essential |
| S4-l New this week | S4-f | S | S4-f, S4-a | Can slip |

Changed rows: S3-a (moved to row 9, deps DC-6 instead of S1-2), S5-b (S to M), S4-d (adds DC-9), S4-e (adds DC-10), S9-a (adds DC-5, DC-6). Extended scope with no size change: S3-c, S4-e, S4-f, S5-c, S8-a, S8-f, S9-a.

### 7.3 Totals

| | Before | After |
|---|---|---|
| PRs | 76 | **88** (DC 10, S4 12, S5 7; others unchanged) |
| Essential | 47 (8 S, 24 M, 15 L, about 200 build days) | **58** (15 S, 28 M, 15 L, about 219 build days) |
| Can slip | 29 (14 S, 15 M, about 59 build days) | **30** (15 S, 15 M, about 60 build days) |
| Essential on three lanes | about 12 to 14 weeks | **about 13 to 15 weeks** (four lanes: about 11) |
| Longest chain | S1-1, S1-2, S1-3, S1-6, S1-8, S4-d, S4-e, about 41 build days | unchanged (DC-9 and DC-10 finish long before S4-d and S4-e need them) |

### 7.4 The 6-week cut

The cut grows from 9 to **18 PRs**: the nine new ship-now PRs join it (S3-a was already in it), and S3-a no longer waits for S1-2. About 55 build days (the old nine were about 42, and S3-a was already among them); the longest chain is still S1-1, S1-2, S6-1, S6-2, S6-4 (about 30 build days), so it fits six weeks with three lanes (two lanes is exactly at the limit). The visible win becomes: **the site looks like Kingdom Command (aurora, Night, Arabic intact), the menu is by job with codes one tap away, every entry opens on your kingdom, bad API days show saved data, the alliance page leads with its roster, and members can install the site and get a push for a new code and an event reminder.**

Global row numbers, the dependency check and the tier check are in `2026-12-06-q1-index.md` §5 (re-run by script after this plan).

---

## 8. Owner check

1. **Community game art licences.** DC-9 seeds hero and gear art URLs from community sets (PRODUCT.md names kingshotdata.com and g2384/Kingshot-Data). If a set's licence does not allow reuse, the seed carries names only and the site shows monograms until the owner fills URLs in Admin > Game data. The owner decides whether to ask those projects for permission.
2. **Night replaces a stored Auto default.** DC-1 changes the stored default theme from Auto to Night once (audit-logged). Visitors who chose a theme keep it. If the owner wants light phones to keep getting Day by default, set Auto back in Admin > Settings after the merge; the change never repeats.
