# Kingdom Command v2.0 "Aurora": design

Date: 2026-12-05. Status: draft for the owner's approval. Once approved it supersedes the brand look in DESIGN.md and
PRODUCT.md (dark and gold, gold crest); Wave 4 rewrites those sections.

## Intent

The owner wants a brand-new design for the whole site, "v2.0 where everything is new and impressive", competing with
Apple's design: **rich and cinematic like Apple product pages, a premium feel, without losing usability**. It must
support theming. The identity is new too (owner chose "B: new identity"). It should feel mind-blowing on first open,
and still let a member check a number in five seconds between game sessions.

The direction was picked from mockups (`.superpowers/brainstorm/561252-1796418395/content/aurora-v2.html`):

- **Look:** "Obsidian Aurora". True black ground, soft moving colour light (violet, cyan, magenta), very large tight
  sans-serif headlines, frosted-glass surfaces, gradient numerals.
- **From "Sapphire Crown":** the silver-metal shield crest and the segmented countdown (days, hours, minutes tiles).
- **All nine signature moments** (owner: "include all 9"): living aurora, rolling countdown with phase bar, fluid page
  morphs, shareable player and alliance passes, spotlight search, large titles that tuck away, numbers that come alive,
  alliance colours, theme studio.

## Goals

1. Every public and admin page redesigned in the Aurora language: about 170 views, one new layout shell.
2. Themes: Aurora Night (default dark), Aurora Day (light), Ember, Jade, High contrast. The default follows the phone's
   light or dark setting; the visitor can pick; the owner sets the site default in admin.
3. The nine signature moments, each useful, not decoration (details below).
4. Faster than today: served stylesheet at most **70 KB** minified (today 133 KB), core script at most 15 KB.
5. Arabic right-to-left is first-class in every new component; WCAG 2.2 AA in every theme.

## Non-goals

- New features beyond the nine moments and what they need (no new game tools, no Discord bot).
- Changing data, controllers' behaviour or URLs, except the new endpoints listed here.
- A native app.

## Anti-goals (failure even if it "works")

- Pretty but slow: animation that janks a cheap Android phone, or a heavier page than today.
- Motion that delays information: a number must be readable at once; animation only decorates a value already in the
  HTML.
- Anything that looks like the official Kingshot or Century Games branding.
- Two half-designs live at once on the public site.
- Gold-and-dark leftovers: the old identity is retired, not mixed in.

## Constraints (unchanged from PRODUCT.md unless stated)

- ASP.NET Core 10 MVC, server-rendered Razor, own CSS (no framework), small ES modules opted in per page
  (`PageModules`). No SPA, no build-time JS framework.
- Phone first, link first, bilingual (en, ar), `dir="auto"` on names, large touch targets (44 px minimum).
- Every limit and default is an admin setting (`SiteSettings`), never hard-coded.
- `prefers-reduced-motion: reduce` turns off all non-essential motion; `Save-Data` or a low-end hint turns off the moving
  aurora (static gradient instead).
- Browser support: full experience on current Safari (iOS 18+), Chrome and Edge; everything works without View
  Transitions, scroll-driven animations or `backdrop-filter`, just plainer.
- Tests stay the safety net. Tests that pin the old look are rewritten for the new one, not deleted.

## Approaches considered

1. **New design system beside the old one, pages moved in parallel waves on an integration branch (chosen).** v2 lives
   in its own CSS sources and layout; feature pages move over in parallel PRs into a long-lived `v2` branch; one final
   PR `v2` into `main` swaps the site at once and deletes the old CSS. Many agents can work without touching the same
   files, and the live site never shows a mix.
2. One giant branch with no per-page PRs: no reviewable steps, blocks parallel work.
3. Restyle the existing classes in place: cannot deliver a new identity, and the live site would show a half-redesign
   for weeks.

The owner handed over the how ("go ahead", "use existing agents and skills"); approach 1 is my call.

## The identity

- **Name:** stays "Kingdom Command" / "قيادة المملكة" (my call: the brief was a new look, not a rename).
- **Crest:** new silver-metal shield (pointed-base shield silhouette, brushed-metal gradient, a monogram "K"), with a
  soft coloured glow that takes the current theme's accent. Delivered as SVG (`mark.svg`, `mark-on-dark.svg`,
  favicon, app icons 192/512, apple-touch-icon) and a new `og-default.png`. Must not resemble the official logo.
- **Type:** a neo-grotesque with tight display tracking.
  - Latin: **Inter** (variable, OFL), display sizes use negative tracking (about -0.04em at 40 px and up).
  - Arabic: **Noto Kufi Arabic** (variable, OFL) for display, **Noto Sans Arabic** (variable, OFL) for text.
  - Mono: JetBrains Mono stays.
  - Self-hosted, subset with `scripts/fonts/subset.ps1`, `font-display: swap`, all files together under the existing
    font byte budget (278,544 bytes; the builder may lower it).
  - Numbers use tabular figures everywhere data is compared.
- **Colour (Aurora Night):** ground `#000000`; raised surfaces near-black glass (`rgba(20,20,26,.78)` over the aurora,
  solid `#111116` where glass is off); hairlines `rgba(255,255,255,.08)`; text `#F5F5F7`, secondary `#8E8E96`;
  accent gradient violet `#7B5BFF` to cyan `#00D4FF`; aurora colours violet `#5B2BFF`, cyan `#00C6FF`, magenta
  `#B04BFF`; states win `#30D158`, loss and enemy `#FF453A`, warning `#FF9F0A`, info `#64D2FF`. Exact values for the
  other themes are the builder's, inside the contrast rules.
- **Shape and depth:** large radii (cards 22 to 30 px, pills fully round), glass on top of colour, deep soft shadows,
  floating pill tab bar on phones.

## Theming architecture

- **Three token layers** in CSS custom properties, all under a new prefix `--k-` (so v2 never collides with `--ks-`):
  1. primitives (raw palette, type scale, space, radius, motion);
  2. semantic tokens (`--k-bg`, `--k-surface`, `--k-surface-glass`, `--k-line`, `--k-text`, `--k-text-2`,
     `--k-accent`, `--k-accent-2`, `--k-on-accent`, `--k-aurora-1..3`, state and chart series tokens);
  3. component tokens where a component needs its own knob.
  Components use semantic tokens only.
- **Theme selection:** `<html data-theme="night|day|ember|jade|contrast" data-mood="…" style="--k-alliance-hue:…">`.
  - The server renders `data-theme`, so there is no flash: from a `theme` cookie, else the signed-in account's saved
    preference, else "auto".
  - "auto" renders both Night and Day rules under `prefers-color-scheme`, so it follows the phone.
  - `color-scheme` and `<meta name="theme-color">` follow the theme (one meta per scheme via `media`).
- **Settings:** `SiteSettings.DefaultTheme` (auto by default) and `SiteSettings.EnabledThemes` (which themes visitors may
  pick), edited in Admin → Settings.

## The nine signature moments

1. **Living aurora.** A fixed background layer of three soft radial gradients drifting slowly (transform-only animation,
   no `filter: blur` on the moving layer, so cheap phones stay smooth). Its colours come from `data-mood`:
   - `calm` (default): violet, cyan, magenta;
   - `prep`: KvK prep running: violet, deeper;
   - `battle`: a KvK battle day is live: ember red and orange;
   - `gift`: a gift code published in the last `GiftMoodHours` hours (setting, default 24): gold;
   - `event`: a calendar event is open now: the theme accent.
   Priority battle > prep > gift > event > calm. A new `SiteMood` service computes it from `KvkService` (home kingdom),
   `GameCalendarService` and `GiftCodeStore`, cached (setting `MoodCacheSeconds`, default 60), never calls the
   MightPulse API on its own. Off when reduced motion or Save-Data: a static gradient in the same colours.
2. **Rolling countdown and phase bar.** A `_Countdown` partial renders day, hour and minute tiles, with seconds where it
   fits, as real text inside `<time datetime>`, and `countdown.js` grows a digit-roll (each digit a vertical strip
   moved by transform). A `_PhaseBar` partial shows the steps of KvK (prep days, battle), a Bear Hunt or an event, with
   the current step lit. Used on home, KvK, events and Bear Hunt.
3. **Fluid page morphs.** Cross-document View Transitions (`@view-transition { navigation: auto; }`). Rows in player,
   alliance and kingdom lists carry `view-transition-name` on their avatar and name, and the detail page's hero uses the
   same names, so the row grows into the page. Tab switches cross-fade; back navigation reverses. Names are unique per
   page (an id-based name only on the tapped row is set just before navigation by a small script). Off under reduced
   motion. No change to routing.
4. **Shareable passes.** Player and alliance pages open with a wallet-style "pass" (gradient card, light sheen, avatar,
   name, tag, kingdom, the headline number, a QR to the page). "Share card" uses the Web Share API with the page URL
   (falls back to copy link).
   - Link previews: a new endpoint renders the pass as a 1200×630 PNG for `og:image`
     (`/og/player/{id}.png`, `/og/alliance/{id}.png`), set through the existing `LinkPreview.Set`, so links in chat
     apps show the card.
   - Images are rendered server-side with **SkiaSharp** (plus `SkiaSharp.NativeAssets.Linux.NoDependencies` for the
     Docker image on arm64 and amd64), cached on disk keyed by entity and a hash of the data shown, with a size and age
     cap (settings `ShareCardCacheMb`, `ShareCardMaxAgeHours`). Fonts embedded from `wwwroot/fonts`. Arabic text shaped
     correctly (HarfBuzzSharp) or the card shows Latin-only fields; the builder confirms which works before relying
     on it.
5. **Spotlight search.** One overlay for players, alliances, kingdoms and pages. Opened by the search button in the
   header (desktop) and on the floating tab bar (phone), and by "/" or Ctrl/Cmd+K on a keyboard. (The mockup's
   "pull down" is dropped: browsers own pull-down for refresh.) A new `GET /search/suggest?q=` returns grouped results
   from the existing `SearchIndex` plus kingdoms by number and pages from `SiteNavigation` (respecting feature gates).
   Works without JS as a plain `/search?q=` results page. Keyboard and screen-reader complete (combobox pattern).
6. **Large titles that tuck away.** Page titles at display size that shrink into a slim glass bar on scroll, using
   scroll-driven animations (`animation-timeline: scroll()`); where unsupported, the title simply scrolls away and a
   compact bar is always shown. Part of the new `_PageHeader`.
7. **Numbers that come alive.** Headline stats count up from 0 and sparklines and charts draw in, once, when they first
   scroll into view (IntersectionObserver in a `reveal` module). The final value is in the HTML from the server; the
   animation is 600 ms at most; off under reduced motion; never on tables.
8. **Alliance colours.** An alliance can have an accent hue. With no officer role in the app today, the **owner sets
   it in admin** (alliance edit), my call; a later officer role can take it over. The hue tints `--k-accent` (and the
   aurora) on that alliance's pages, and for signed-in visitors whose approved governor claim is in that alliance,
   everywhere. Contrast is guaranteed by deriving the accent in OKLCH at fixed lightness and chroma per theme from the
   hue alone. Stored as an `alliance_accent` table (alliance id, hue 0 to 359) in a new migration.
9. **Theme studio.** A theme picker sheet (from the account menu and a footer link) with a live preview tile per
   theme; the choice is saved in the `theme` cookie and, for signed-in users, on their account. "Auto" is the first
   option.

## Layout shell (new `_Layout`)

- Phone: floating glass pill tab bar (Home, Scout, KvK, Events, More), a search button in it, safe-area aware; large
  title header per page; the "More" sheet as a native-feeling bottom sheet.
- Tablet and desktop: slim glass top bar with crest, primary nav, search, clock (UTC and local), language and account;
  content max width about 1200 px; hero sections can go full-bleed.
- Data freshness ("updated 12 min ago", stale marks) keeps its place on every data page (PRODUCT principle 2).
- Admin keeps its own navigation but in the Aurora language (a sidebar on desktop, a sheet on phone).

## Components (one shared library, built first)

Buttons (filled accent, glass, plain), segmented control, inputs and selects, toggles and checks, cards (solid, glass,
hero), stat tile (number, delta, sparkline), list rows (avatar, title, meta, trailing value, chevron), data table (sort,
sticky header, phone stacking with labels, fold for long lists), pager, tabs, sheet and popover, notice, empty state,
skeleton, chip and badge, avatar and crest, countdown, phase bar, pass card, chart frame. A `/style-guide` page shows
every component in every theme (exists today, rebuilt).

## Delivery

- Long-lived branch `v2` from `main`. Every task is a PR into `v2`; one final PR `v2` → `main` swaps the site. CI tests
  stay off on GitHub during v2 (owner, 2026-12-04); builders run the affected test filters and the journeys locally
  before pushing; the full suite runs locally once before the final PR.
- Waves, each wave's tasks run in parallel (up to about 20 agents; one owner per shared file):
  - **Wave 0, foundation:** tokens and themes, fonts, crest and brand assets, new layout shell, component library,
    style guide, theme cookie and settings. Everything after depends on it.
  - **Wave 1, signature systems:** SiteMood and aurora, countdown and phase bar, view transitions, spotlight search,
    share cards and OG images, large titles, reveal module, alliance colours, theme studio.
  - **Wave 2, public pages by feature:** Home, Players, Alliances, Kingdoms, Scout, KvK, Events and Sign-ups, Bear
    Hunt, Gift codes, History and Watchlist, Advisor, Plans, Accounts, Site pages (privacy, status), error pages.
  - **Wave 3, admin pages:** Admin site, data, members, gift codes, events, Bear Hunt.
  - **Wave 4, finish:** delete old CSS and `--ks-` tokens, enforce the 70 KB budget, rewrite DESIGN.md and PRODUCT.md
    brand sections, screenshot pass in en and ar at phone, tablet and desktop in every theme, final whole-branch review.
- Owner previews: screenshots from `ScreenshotTests` posted per wave, and a local run against `kingshot_test` on request.

## Tests

- Old-look tests are rewritten: token, contrast and colour tests run per theme (every text pair at least 4.5:1, every
  control edge at least 3:1, in all five themes and for alliance accents across the hue range); keyframe and font tests
  updated to the new counts; the theme-color test follows the theme.
- New tests: theme cookie and default rendering, SiteMood priority, search suggest grouping and gates, OG image endpoint
  (content type, size, cache), alliance accent storage and contrast, reduced-motion rules present, layout landmarks.
- Journeys updated to the new markup, plus journeys for spotlight, theme switch and a row-to-page navigation.
- `SiteCssClassUsageTests` keeps the CSS free of unused classes; the budget test moves to 70 KB at the end of Wave 4.

## Decisions from the builder check (my calls unless marked)

- **CI:** GitHub tests are off (`RUN_TESTS=false`, set 2026-12-04 night at the owner's request for v2). Each task updates
  the tests its change breaks in the same PR; a wave is not done until its filtered tests and the journeys pass locally.
- **Stylesheet budget:** PR #172 adds the minified build output (`site.min.css`) and moves `BudgetTests` onto it. v2
  keeps that build step (.NET, no JS tooling). Two served sheets: `app.min.css` for every public page, held to
  **70 KB**, and `admin.min.css` loaded only on `/admin` pages, held to its own ratchet (start at 40 KB). No per-feature
  sheets.
- **Fonts:** Inter (variable) and Noto Sans Arabic (variable) are required; Arabic display uses Noto Sans Arabic's heavy
  weights. Noto Kufi Arabic is added only if all files still fit the 278,544-byte font budget after subsetting. The
  budget is not raised.
- **Alliance identity:** an alliance is kingdom id + tag, as in its URL today (`alliances/{kid}/{tag}`). The accent table
  is `alliance_accent (kingdom_id, tag, hue)`; the card route is `/og/alliance/{kid}/{tag}.png`. A tag rename loses the
  colour; the owner sets it again.
- **Share-card data and access:** drawn only from stored data (snapshots and the search index), never a live MightPulse
  call. The endpoint applies the same feature gate as the page; when the page is gated for an anonymous visitor
  (crawlers are anonymous) it serves the default `og-default.png` instead of the card.
- **Theme preference:** new table `user_preference (user_id, theme)`. Signed in: the account wins and the cookie is
  rewritten to match on sign-in and on change. Signed out: the cookie. Neither: the site default.
- **Site-wide search page:** `/search?q=` is in scope (the no-JS fallback for spotlight).
- **`main` keeps moving (owner: "No, keep both going").** Page and design work continues on `main` in the old look
  while v2 is built. Every day a "sync" task merges `main` into `v2`. Any view or CSS that changed on `main` since the
  last sync is redone in the Aurora language in that same sync PR (a ported view must match `main`'s behaviour and
  markup hooks). A view already moved to v2 takes `main`'s logic changes and keeps v2's look. The final `v2` → `main`
  PR starts with one last sync.
- **Migrations:** numbered from the current highest on `main` at the time each PR is opened; the merge of `main` into
  `v2` resolves clashes by renumbering the `v2` one.

## Left to the builder

Exact non-default theme palettes inside the contrast rules, spacing and type scale values, component internals,
animation curves and durations within the limits above, crest drawing details, and how waves split into tasks.
