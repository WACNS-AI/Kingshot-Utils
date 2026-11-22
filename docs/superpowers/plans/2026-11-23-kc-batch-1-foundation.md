# Kingdom Command, Batch 1: Foundation — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the whole site into "Kingdom Command": new name, crest, dark-and-gold tokens, fonts, five-tab shell,
shared components and motion. Every existing page ends up dark and readable; later batches redesign pages on top.

**Architecture:** Token-first. `site.css` gets a new `:root` palette and the old `--ks-*` names are re-pointed at it,
so every existing rule turns dark at once; Bootstrap switches to its dark colour mode. New shared components and
motion classes use a `kc-` prefix and are the vocabulary batches 2–12 build with. Navigation moves from the inline
array in `_Layout.cshtml` into a testable `SiteNavigation` class.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Bootstrap 5.3.3 (CSS + bundle JS, no jQuery), vanilla JS,
xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 4, 6.1–6.3, 7, 8;
Appendix A). Mockup D: https://claude.ai/artifact/Ef7vKJf8mg2hgfBT6sBmTP#artboard-Combined

## Global Constraints

- Worktree: `.claude/worktrees/kc-foundation`, branch `feature/kc-foundation` from `origin/main` (fetch first).
- One PR for this batch; **never merge** (merging deploys). PR body says batches 2–8 stack on this branch.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`
  while iterating; full suite once at the end, in the background.
- Name: "Kingdom Command"; Arabic "قيادة المملكة". Address unchanged (kingshot.wacns.com).
- Colours (exact): bg `#0E0F14`, glow `#2A1F12`, panel `#171922`, line `#2C2E3A`, gold line `rgba(226,185,91,.4)`,
  text `#F1EBDD`, muted `#BDB4A1`, faint `#8C8576`, gold `#E2B95B`, bright gold `#F3D58C`, deep gold `#C9A24A`,
  gold edge `#8A6420`, ember `#F2A54A`, enemy `#E0663A`, enemy text `#F08A66`, win `#7FB36A`, info `#9FB4E8`.
- Fonts: Cinzel (Latin display), Reem Kufi (Arabic display), Readex Pro (body), JetBrains Mono (numbers, codes,
  timers); self-hosted subset woff2 with their OFL files.
- AA contrast (4.5:1; 3:1 at 24px+), touch targets ≥ 44px, visible focus on dark, every animation off under
  `prefers-reduced-motion: reduce`, no fake numbers, Arabic RTL mirrored, numbers and codes LTR.
- Never resemble Century Games' official logo or site; keep the "unofficial, not affiliated" footer line.
- Keep these hooks other tests rely on: `<header class="shell">`, `class="tabbar"`, `data-nav="<section>"` on main
  menu links, `data-admin-link`, `data-signin-link`, `id="utc-clock"`, the language `<select>` with `value="en"`/`"ar"`,
  `class="chronicle"`, `class="brand-mark"` on the header logo `<img>`.
- No new JS libraries. Interim bar for not-yet-redesigned pages: dark and readable (spec §7).

## Review Focus

1. **Arabic visitor on any page**: name shows as "قيادة المملكة", headings use Reem Kufi not Cinzel, nav mirrors.
   Pinned in Task 1 (layout test) and Task 5 (shell test).
2. **Owner switched a feature off** (hidden gate): it disappears from tabs and the More sheet; a tab whose children
   are all hidden disappears. Pinned in Task 4.
3. **Live database still says "Kingshot Utils"** (stored settings): the site shows the stored name, untouched, and
   the PR tells the owner to change it. Pinned in Task 1.
4. **Visitor with reduced motion**: nothing animates. Pinned in Task 6 (CSS test).
5. **Old page using a token that no longer resolves** (broken remap → invisible text). Pinned in Task 2
   (every `var(--ks-…)` used is defined).

---

### Task 0: Worktree and spec

- [ ] **Step 1:** `git fetch origin && git worktree add .claude/worktrees/kc-foundation -b feature/kc-foundation origin/main`
- [ ] **Step 2:** Copy the spec and this plan into the worktree's `docs/superpowers/` (they are untracked in the main
  checkout) and commit: `docs: Kingdom Command rebrand spec and batch 1 plan`.

### Task 1: Localized site name

**Files:**
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Controllers/BrandController.cs`,
  `Kingshot-Utils/Controllers/AdminController.cs` (SaveSettings), `Kingshot-Utils/Models/AdminPageModel.cs`
  (SettingsForm), `Kingshot-Utils/Views/Admin/Index.cshtml` (site fold), `Kingshot-Utils/Views/Shared/_Layout.cshtml`
  (every `site.SiteName`), the three resx strings that say "Kingshot Utils" (`Plans.Intro`, `Privacy.Intro`,
  `DeleteData.Provider.Body`, en and ar) and the views that render them.
- Test: `Kingshot-Utils.Tests/Settings/SiteSettingsNameTests.cs` (new); update the existing "Kingshot Utils"
  assertions in `Admin/AdminPageTests.cs`, `Features/HeadersAndPreviewsTests.cs`, `Localization/ShellResilienceTests.cs`.

**Interfaces:**
- Produces: `SiteSettings.SiteName` default `"Kingdom Command"`;
  `IReadOnlyDictionary<string,string> SiteSettings.LocalizedSiteNames` default `{ ["ar"] = "قيادة المملكة" }`;
  `string SiteSettings.NameFor(string cultureName)` → the localized name for that culture's two-letter language if
  present and non-blank, else `SiteName`. Layout and every view use `site.NameFor(CultureInfo.CurrentUICulture.Name)`.
  Resx strings take the name as `{0}`.

- [ ] **Step 1: Failing tests**
  - `NameFor_returns_arabic_name_for_ar_and_ar_SA` → `"قيادة المملكة"`.
  - `NameFor_falls_back_to_SiteName_for_unknown_or_blank` → `new SiteSettings { SiteName = "X", LocalizedSiteNames = new Dictionary<string,string>{["ar"]=" "} }.NameFor("ar") == "X"`.
  - `Stored_settings_without_localized_names_keep_their_stored_name`: save JSON `{"siteName":"Kingshot Utils"}`
    straight into `site_settings`, load via `ISiteSettingsService` → `SiteName == "Kingshot Utils"` and
    `NameFor("en") == "Kingshot Utils"` (owner's stored value wins; nothing silently renamed).
  - Layout: GET `/players` with the Arabic culture cookie contains `<title>` ending `· قيادة المملكة` and
    `og:site_name` content `قيادة المملكة`; English contains `Kingdom Command`.
  - Admin: posting settings with `LocalizedSiteNames[ar]=اسم` saves it; blank removes the entry; > 60 chars is an error
    keyed `LocalizedSiteName`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SiteSettingsNameTests|FullyQualifiedName~AdminPageTests"`; expect FAIL.
- [ ] **Step 3:** Implement. Admin form shows one extra text input per enabled culture other than the default,
  named `LocalizedSiteNames[<culture>]`, `maxlength="60"`, `dir="auto"`. Manifest uses `NameFor(DefaultCulture)`.
  Update the existing assertions that expect "Kingshot Utils" to expect "Kingdom Command".
- [ ] **Step 4:** Re-run the filter plus `HeadersAndPreviewsTests|ShellResilienceTests|LocalizationTests`; expect PASS.
- [ ] **Step 5:** Commit `Site name per language, renamed to Kingdom Command`.

### Task 2: Dark tokens and Bootstrap dark mode

**Files:**
- Modify: `Kingshot-Utils/wwwroot/css/site.css` (`:root` block lines ~13–99, Bootstrap overrides ~101–212, and the
  ~30 raw colours after line 100), `Kingshot-Utils/Views/Shared/_Layout.cshtml` (`<html data-bs-theme="dark">`,
  theme-color meta from `BrandController.ThemeColor`).
- Test: `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (new; reads `site.css` from the repo root like
  `Js/SiteJsReloadCapTests.RepoRoot`).

**Interfaces:**
- Produces (new tokens, exact names): `--ks-bg`, `--ks-bg-glow`, `--ks-panel`, `--ks-panel-raised` (`#1E2130`),
  `--ks-line`, `--ks-line-gold`, `--ks-text`, `--ks-text-mute`, `--ks-text-faint`, `--ks-gold`, `--ks-gold-bright`,
  `--ks-gold-deep`, `--ks-gold-edge`, `--ks-ember`, `--ks-enemy`, `--ks-enemy-text`, `--ks-win`, `--ks-info`;
  category tiles `--ks-cat-{gold,ember,sage,crimson,violet,teal}-{top,bottom,edge}` with values from mockup D
  (gold `#F3D58C/#C9A24A/#8A6420`, ember `#F2A54A/#C66A22/#7E3F10`, sage `#9CC786/#5E8A49/#3B5A2C`,
  crimson `#E0663A/#A23B2C/#5E1F15`, violet `#B48AD8/#7A4FA6/#4A2C68`, teal `#6FB8B0/#3E7E78/#24504C`);
  fonts `--ks-font` (Readex Pro stack), `--ks-font-display` (`"Cinzel", "Reem Kufi", serif`; under `:lang(ar)`
  `"Reem Kufi", sans-serif`), `--ks-font-mono` (`"JetBrains Mono", ui-monospace, monospace`);
  radii `--ks-radius: 12px`, `--ks-radius-lg: 16px`. Old names (`--ks-linen`, `--ks-card`, `--ks-ink`, `--ks-mute`,
  `--ks-indigo*`, `--ks-on-indigo*`, `--ks-hairline`, `--ks-action*`, `--ks-tint-*`, `--ks-state-*`, `--ks-wool-*`,
  `--ks-series-*`) stay defined and point at the new ones (tints become ~14% alpha of their hue on panel).
  `BrandController.ThemeColor = BackgroundColor = "#0E0F14"`.

- [ ] **Step 1: Failing tests** in `SiteCssTests`:
  - `Every_custom_property_used_is_defined`: every `var(--ks-…)` name in `site.css` appears as a declaration.
  - `No_raw_colours_outside_tokens`: after the `:root` block, no `#hex`, `rgb(`, `rgba(` except inside `var(`
    fallbacks, `color-mix(` with tokens, or lines marked `/* raw-ok */` (allowed only for the shadow/glow rgba
    values the motion section needs).
  - `Text_pairs_meet_AA`: parse `:root` hexes and assert contrast ≥ 4.5 for text/bg, text/panel, text-mute/panel,
    text-faint/bg (≥ 4.5), gold/panel, gold-bright/panel, enemy-text/panel, win/panel, info/panel, and dark ink
    `#1A1610` on gold-deep (button label). Use the WCAG relative-luminance formula.
  - Manifest test in `HeadersAndPreviewsTests` expects `theme_color` `#0E0F14`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~HeadersAndPreviewsTests"`; expect FAIL.
- [ ] **Step 3:** Rewrite `:root`, re-point old names, replace the 30 raw colours with tokens, add
  `data-bs-theme="dark"`, set Bootstrap overrides (`--bs-body-bg`, `--bs-body-color`, `--bs-border-color`,
  `--bs-primary` → gold, form/table/dropdown surfaces → panel). If a pair fails AA, adjust the muted/faint value
  minimally and note it in DESIGN.md (Task 8).
- [ ] **Step 4:** Re-run the filter; expect PASS.
- [ ] **Step 5:** Commit `Dark and gold tokens; Bootstrap dark mode`.

### Task 3: Fonts as woff2

**Files:**
- Create: `wwwroot/fonts/ReadexPro-Variable.woff2` (Latin + Arabic subset), `Cinzel-Variable.woff2` (Latin),
  `ReemKufi-Variable.woff2` (Arabic + Latin digits/punctuation), `JetBrainsMono-Variable.woff2` (Latin), and
  `Cinzel-OFL.txt`, `ReemKufi-OFL.txt`, `JetBrainsMono-OFL.txt`; delete `ReadexPro-Variable.ttf`.
- Create: `scripts/fonts/subset.ps1` (records the exact download URLs from the google/fonts GitHub repo and the
  `pyftsubset` commands with `--flavor=woff2 --layout-features='*'` and unicode ranges, so the files can be rebuilt).
- Modify: `site.css` `@font-face` blocks (`font-display: swap`), `_Layout.cshtml` preload (Readex woff2 always;
  Cinzel when LTR, Reem Kufi when RTL).
- Test: `SiteCssTests`.

- [ ] **Step 1: Failing tests:** `Every_font_face_points_to_an_existing_woff2` (parse `src: url(...)`, file exists
  under `wwwroot`, ends `.woff2`, starts with bytes `wOF2`); `Fonts_are_lighter_than_before`: total size of
  `wwwroot/fonts/*.woff2` < 278,544 bytes (the old TTF); `Each_font_has_its_licence` (an `*-OFL.txt` per family).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteCssTests`; expect FAIL.
- [ ] **Step 3:** `pip install fonttools brotli`, run the script, add `@font-face` rules and preloads.
- [ ] **Step 4:** Re-run; expect PASS. Also `HeadersAndPreviewsTests` (versioned links) PASS.
- [ ] **Step 5:** Commit `Self-hosted woff2 fonts: Cinzel, Reem Kufi, JetBrains Mono, Readex Pro`.

### Task 4: SiteNavigation (five destinations)

**Files:**
- Create: `Kingshot-Utils/Features/SiteNavigation.cs`
- Modify: `_Layout.cshtml` (lines 21–47 replaced by a call to it), resx (`Nav.Scout`, `Nav.Events`,
  `Nav.More`, `Nav.Quiet` if missing; en + ar)
- Test: `Kingshot-Utils.Tests/Features/SiteNavigationTests.cs`

**Interfaces:**
- Produces:
  `public sealed record NavLink(string Section, string Href, string LabelKey);`
  `public sealed record NavTab(string Id, string Href, string LabelKey, string IconId, IReadOnlyList<NavLink> Links);`
  `public static IReadOnlyList<NavTab> SiteNavigation.Build(IReadOnlySet<string> hiddenSections, bool isOwner)`
  `public static string SiteNavigation.TabFor(string section)` (request path's first segment → tab id; unknown → `"home"`).
  Tabs and links in this order:
  `home` (`/`) · `scout` (players `/players`, alliances `/alliances`, kingdoms `/kingdoms`; tab href = first visible
  link; batch 3 later points it at `/scout`) · `kvk` (`/kvk`) · `events` (events `/events`, sign-ups `/sign-ups`,
  bear-hunt `/bear-hunt`; href `/events`) · `more` (gift-codes, watchlist, history `/history/quiet`, plans, privacy,
  account `/account`, admin `/admin` owner only). Section ids stay the existing ones; `history` and `privacy`,
  `plans`, `account` are new link sections.
  Icon ids: `home`, `scout`, `kvk`, `events`, `more` (inline SVG paths from mockup D, rendered by a `_NavIcon` partial).

- [ ] **Step 1: Failing tests:** five tabs in order when nothing hidden; `hidden={"players","alliances"}` keeps
  scout with href `/kingdoms`; hiding all three scout sections removes the tab; admin link only when `isOwner`;
  `TabFor("bear-hunt") == "events"`, `TabFor("gift-codes") == "more"`, `TabFor("") == "home"`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteNavigationTests`; expect FAIL.
- [ ] **Step 3:** Implement; the layout keeps its gate checks (`Access.GateAsync` per section, same feature ids)
  and passes the hidden set in.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Five-destination site navigation`.

### Task 5: Shell (header, bottom bar, desktop nav, More sheet, footer, chronicle)

**Files:**
- Modify: `_Layout.cshtml`, `site.css` sections `shell`, `banner`, `notices`, `chronicle`, `footer`,
  `phone bottom tab bar`, `≥ 768px`, `brand line`; `site.js` (remove `fitTopnav` if no longer needed; More sheet open/close).
- Create: `Views/Shared/_NavIcon.cshtml`.
- Test: `Kingshot-Utils.Tests/Features/ShellTests.cs` (new); existing `StatusPagesTests`, `OwnerTests`,
  `LocalizationTests` must stay green.

**Interfaces:**
- Consumes: `SiteNavigation.Build/TabFor` (Task 4); `HomeKingdomResolver.ResolveAsync()` → `HomeChoice(Kid, Tag, Personal)`.
- Produces markup hooks later batches rely on: `<header class="shell">` with `.brand` (crest `img.brand-mark` +
  `.brand-name` in `--ks-font-display`), `.kingdom-chip` (resolved home, links to `/kingdoms/{kid}`; absent when no
  home), language form, account/sign-in; `<nav class="tabbar">` with `a.tab[data-tab=<id>]` and
  `aria-current="page"` on the active tab, the More tab being a `<details class="kc-more" id="more-sheet">` whose
  `<summary>` is the tab and whose list (styled as a bottom sheet) holds the More links, each `data-nav=<section>`;
  works without JS, `site.js` only closes it on outside click / Escape; desktop `nav.topnav` with the same five and a More dropdown;
  footer unchanged text, restyled.

- [ ] **Step 1: Failing tests:** `/` has exactly five `class="tab"` links with `data-tab` home/scout/kvk/events/more;
  `/bear-hunt` marks `data-tab="events"` with `aria-current="page"`; signed-in user with a personal home 1241 sees
  `kingdom-chip` linking `/kingdoms/1241` (use the existing personal-home test helpers in
  `Accounts/PersonalHomeTests.cs`); hidden gift codes → no `data-nav="gift-codes"` anywhere; Arabic page has
  `dir="rtl"` and the five tabs.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~ShellTests|FullyQualifiedName~StatusPagesTests|FullyQualifiedName~OwnerTests"`; expect ShellTests FAIL.
- [ ] **Step 3:** Build the shell to mockup D: near-black header with gold hairline, 72px bottom bar with icon +
  label tabs (label visible, ≥ 44px), active tab gold tint, body background `--ks-bg` with the `--ks-bg-glow` radial
  at the top. Remove the jQuery
  `<script>` and delete `Views/Shared/_ValidationScriptsPartial.cshtml`, `wwwroot/lib/jquery*` (no view uses them).
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Kingdom Command shell: header, five tabs, More sheet`.

### Task 6: Components and motion (the `kc-` vocabulary)

**Files:**
- Modify: `site.css` (new section `/* --- kc components --- */` and `/* --- kc motion --- */`, replacing the old
  `reduced motion` section).
- Create: `Controllers/AdminStyleGuideController.cs` (`GET /admin/style`, owner only, same guard as other admin
  controllers), `Views/AdminStyleGuide/Index.cshtml` showing every component below in en and ar.
- Test: `SiteCssTests`, `Kingshot-Utils.Tests/Admin/StyleGuideTests.cs`.

**Interfaces (produces, exact class names):**
- Containers: `.kc-panel`, `.kc-panel--gold`, `.kc-hero` (gold border, sheen child `.kc-sheen`), `.kc-section-title`.
- Actions: `.kc-btn` (gold gradient, `--ks-gold-edge` 4px bottom shadow, collapses on `:active`), `.kc-btn--ghost`,
  `.kc-btn--danger`; Bootstrap `.btn-primary` / `.btn-outline-primary` restyled to match.
- Data: `.kc-count` (+ `.kc-count-label`, `.kc-count-value` in mono, works with existing `time[data-countdown]`),
  `.kc-split` (+ `.kc-split-us`, `.kc-split-them`, width from `--kc-split`), `.kc-feed` / `.kc-feed-row`
  (+ `.kc-feed-icon--{gold,ember,win,enemy,info}`, `.kc-feed-title`, `.kc-feed-meta`), `.kc-tiles` / `.kc-tile`
  (+ `.kc-tile-icon--{gold,ember,sage,crimson,violet,teal}`), `.kc-chip`, `.kc-live` (pulsing dot), `.kc-code`
  (mono, LTR), tables (`.table` restyled), form controls, notices.
- Motion: keyframes `kc-rise`, `kc-slide`, `kc-sheen`, `kc-pulse`, `kc-bob`, `kc-glint`, `kc-ember`; utility
  classes of the same names plus `.kc-ember-field` (absolute decorative layer, `aria-hidden`); stagger via
  `style="--kc-delay: 120ms"`. Entrance animations start at opacity .35 (never 0) and last ≤ 400ms; total stagger
  ≤ 400ms. `kc-slide` mirrors under `[dir=rtl]`.
- Reduced motion: `@media (prefers-reduced-motion: reduce) { *, *::before, *::after { animation: none !important; transition-duration: 0s !important; } }`.

- [ ] **Step 1: Failing tests:** `SiteCssTests.Every_kc_keyframe_is_used_and_reduced_motion_stops_all` (each
  `@keyframes kc-*` referenced by an `animation` rule; the reduced-motion block above present verbatim);
  `Entrance_keyframes_never_start_invisible` (`kc-rise`/`kc-slide` `from` has no `opacity: 0`);
  `StyleGuideTests`: owner GET `/admin/style` 200 and contains each class above; anonymous gets the same response
  other admin pages give (redirect to `/admin/login`).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SiteCssTests|FullyQualifiedName~StyleGuideTests"`; expect FAIL.
- [ ] **Step 3:** Implement the CSS from mockup D's values and the style guide page.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `kc components and motion, with an owner style guide`.

### Task 7: Crest logo and brand files

**Files:**
- Replace in `wwwroot/img/brand/`: `mark.svg`, `mark-on-dark.svg`, `favicon.svg`, `apple-touch-icon.png` (180),
  `icon-192.png`, `icon-512.png` (crest at 62% on `#0E0F14`, maskable safe zone), `og-default.png` (1200×630:
  crest, "Kingdom Command", one line, the unofficial notice, on the dark glow), `wwwroot/favicon.ico` (16/32/48).
- Create: `scripts/brand/render.ps1` documenting how the PNG/ICO files are rendered from the SVGs (any rasterizer,
  e.g. `npx @resvg/resvg-js-cli`, ICO via Pillow).

- [ ] **Step 1:** Draw the crest SVG: a gold-edged shield (`#E2B95B` stroke on `#1A1610`) bearing a keep/tower
  silhouette in gold (no crown: crowns are the game's own symbol), readable at 32px; `favicon.svg` drops interior
  detail below 24px. Must not resemble the official Kingshot logo.
- [ ] **Step 2:** Render the PNGs and ICO.
- [ ] **Step 3:** Run `--filter FullyQualifiedName~HeadersAndPreviewsTests` (every brand file served, versioned); expect PASS.
- [ ] **Step 4:** Commit `Kingdom Command crest and brand files`.

### Task 8: Interim pass, docs, PR

**Files:** `DESIGN.md` (rewritten for the new system: tokens, fonts, components, motion rules, logo, Do/Don't),
`PRODUCT.md` (name, brand commitments, logo line), any `site.css` fixes from the check below.

- [ ] **Step 1:** Run the site from the worktree (not Rider's copy; e.g. `dotnet run --project Kingshot-Utils --urls http://localhost:5199`
  with the dev settings), then take Playwright screenshots at 390×844 and 1280×800 in en and ar of: `/`, `/players`,
  a player profile, `/alliances`, an alliance, `/kingdoms`, `/kvk`, `/events`, `/sign-ups`, `/bear-hunt`,
  `/gift-codes`, `/watchlist`, `/history/quiet`, `/account`, `/signin`, `/plans`, `/privacy`, a 404, `/admin`,
  `/admin/style`. Fix anything not "dark and readable" (light boxes, unreadable text, clipped Arabic, broken
  layout). Save the screenshots under the scratchpad for the PR.
- [ ] **Step 2:** Update `DESIGN.md` and `PRODUCT.md`; commit `Design system docs for Kingdom Command`.
- [ ] **Step 3:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 4:** Push and open the PR against `main` (do not merge). Body: what changed, screenshots, the
  `kc-` vocabulary list, "**After merging: change Site name in Admin → Settings to Kingdom Command; the stored
  value still says Kingshot Utils**", and that batches 2–8 stack on this branch.

---

Batches 2–12 get their own plans (`docs/superpowers/plans/2026-11-2x-kc-batch-N-*.md`) once this batch's
interfaces exist; each uses the `kc-` vocabulary and tokens above.
