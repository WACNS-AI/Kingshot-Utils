# Revamp Stage 3: One Front-End Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One token system, one stylesheet built from ordered sources, no Bootstrap, a shared component set, a redesigned shell and page frame, and scripts as modules — the base every page moves onto in stage 4.

**Architecture:** CSS sources under `wwwroot/css/src/` in cascade layers are concatenated (in a fixed order) into the served `wwwroot/css/site.css`, which stays committed and is checked against its sources by a test. Bootstrap's classes the views use are first re-implemented in our own `base`/`components` layers so markup keeps working, then Bootstrap is deleted. Components are Razor partials or tag helpers shown on the style guide. A screenshot harness in the journey project renders key pages for visual review.

**Tech Stack:** ASP.NET Core 10 MVC, Razor, plain CSS (cascade layers, logical properties), ES modules, xunit, Playwright (journey project).

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md` §6.3 and `docs/superpowers/specs/2026-12-04-redesign-direction.md` (binding where they differ).

## Global Constraints

- Identity stays: `DESIGN.md` palette, fonts, crest, voice, Arabic first-class, logical properties, the five destinations, every URL and function.
- One PR per task, safe to deploy alone. Claude merges only green, reviewed PRs with no open comments (owner authorization 2026-12-04); one live-affecting PR at a time with `/healthz` and home checked after its deploy.
- No hardcoded limits added to site behaviour. Arabic and English resource files stay in parity.
- No build step that needs Node on the server or in the Docker image. The served stylesheet path stays `/css/site.css` (tests and the rate limiter request it).
- Tests: throwaway databases, `--artifacts-path .testbuild`, small `--filter` runs locally only; CI runs everything. `df -h /c` before and after. Never read secrets.
- Every redesign task attaches screenshots of the pages it changes (390 and 1280, en and ar) to its report, from the screenshot harness (Task 1).
- CSS tests that pin today's file structure are rewritten to pin the new rules, never deleted without a replacement assertion.
- Touch targets 44 px; focus visible (2 px gold-bright, 2 px offset); contrast pairs stay AA; all motion off under reduced motion; transform/opacity only.

## Review Focus

1. **A page that silently loses styling** because a Bootstrap class it used is not re-implemented: the route checks would still pass. Each task that removes CSS lists the classes removed and greps views for them.
2. **RTL**: every new rule uses logical properties; Arabic screenshots for every changed page.
3. **The concatenated `site.css` drifting from its sources** (someone edits the output): a test must fail.
4. **Popover menus without JS or on old browsers**: the account menu and multi-link tabs must still reach every link (native `popover` with a `<details>` fallback or links visible in the More sheet).
5. **Script modules**: a page that needs a feature module but does not load it (copy, sort, poller, live search) — the journeys and JS harness tests must cover each module's page.

---

### Task 1: Screenshot harness

**Branch:** `test/screenshots` · **Files:** `Kingshot-Utils.Journeys/Screens/ScreenshotTests.cs`, `Kingshot-Utils.Journeys/Screens/screens.txt`

- `ScreenshotTests.Capture` runs only when the environment variable `SCREENSHOTS_DIR` names a folder (skipped otherwise, with that reason). For every path in `screens.txt` (one per line, `#` comments; with a `user:` or `owner:` prefix for signed-in pages) at 390×844 and 1280×800 in `en` and `ar`, it saves a full-page PNG named `<slug>-<width>-<lang>.png`.
- `screens.txt` lists: `/`, `/scout`, `/players/{seeded id}`, `/alliances/{kid}/{tag}`, `/kingdoms/{kid}`, `/kvk`, `/events`, `/sign-ups/{code}`, `/gift-codes`, `/plans`, `/privacy`, `user:/account`, `user:/advisor`, `owner:/admin`, `owner:/admin/settings`, `owner:/admin/traffic`, `owner:/admin/gift-redeem`, `owner:/admin/users`, `owner:/admin/style`. Route values come from `SeededSite`.
- Test: with `SCREENSHOTS_DIR` set to a temp folder, the run writes 4 files per path, each a valid PNG larger than 10 KB.

### Task 2: CSS sources, layers and one token system (no visual change)

**Branch:** `style/css-sources`

- Split `wwwroot/css/site.css` into ordered files under `wwwroot/css/src/`: `00-fonts.css`, `01-tokens.css`, `02-base.css`, `03-shell.css`, `10-*.css` (one per component family), `20-*.css` (one per page area), `90-overrides.css`, and `_order.txt` listing them in order. The output starts with `@layer tokens, base, components, pages, overrides;` and each source file wraps its rules in its layer.
- A small MSBuild target in `Kingshot-Utils.csproj` (`BeforeTargets="Build"`, inputs/outputs for incremental builds) concatenates `_order.txt`'s files into `wwwroot/css/site.css` with a generated-file header comment. The output is committed. No Node, no tool to install.
- Test `SiteCssSourcesTests.Output_matches_its_sources`: concatenating the sources in order equals the committed `site.css` (after line-ending normalisation); the failure says "edit wwwroot/css/src, then build".
- Fold the batch blocks into the right files; merge selectors defined twice (keep the cascade's effective values); rename the pre-rebrand aliases to their current names and delete them (`--ks-hairline`→`--ks-line`, `--ks-ink`→`--ks-text`, `--ks-mute`→`--ks-text-mute`, `--ks-card`→`--ks-panel`, and the rest by their `var()` targets); `--ks-text-sm` → `--ks-text-xs`. Keep `--ks-series-1..7` (pinned by `AllianceServiceTests`). Add tokens: `--ks-space-1..7` (4, 8, 12, 16, 24, 32, 48 px), `--ks-radius-md: 8px`, `--ks-z-*` (base 0, raised 1, sticky 5, header 20, tabbar 1030, sheet 1040, popover 1050, skip 1100), `--ks-dur-fast: 120ms`, `--ks-dur: 200ms`, `--ks-dur-slow: 400ms`. One `prefers-reduced-motion` block replaces the ten (keep every rule they held).
- Cascade layers change specificity order: unlayered Bootstrap (until Task 3) would beat every layered rule. Put Bootstrap into the `vendor` layer by importing nothing new: instead keep Bootstrap's `<link>` but declare the layer order so `vendor` comes before `components` — if a plain `<link>` cannot be layered, leave this task's output unlayered (no `@layer` wrappers) and add the layers in Task 3 together with removing Bootstrap. Say which in the report.
- Rewrite `SiteCssTests`, `SiteCssBatch7Tests`, `EventCssCleanupTests` to read the sources (or the output) and pin the same rules without batch markers.
- No visual change: the controller compares the screenshot sets before and after.

### Task 3: Our own base layer; Bootstrap removed

**Branch:** `style/no-bootstrap`

- Implement in our stylesheet every Bootstrap class the views use today: `.btn`, `.btn-primary`, `.btn-outline-primary`, `.btn-outline-danger`, `.btn-sm`, `.btn-link`, `.form-label`, `.form-control` (+ `.is-invalid`), `.form-select`, `.form-check`, `.form-check-input`, `.form-check-label`, `.form-switch` if used, `.form-text`, `.table-responsive`, `.table`, `.visually-hidden`, `.row`, `.g-3`, `.col-12`, `.col-sm-6`, `.col-lg-4` (a small CSS grid), `.badge`, `.alert`, `.list-unstyled`, `.d-block`, `.mt-2`, `.mt-3`, `.mb-0`, `.align-self-end` — styled to `DESIGN.md`'s button and input specs, 44 px targets, logical properties. Also Bootstrap's reboot essentials the site relies on (box-sizing, margins on headings and paragraphs, form element font inheritance).
- Remove the `--bs-*` remap and Bootstrap override rules; remove both Bootstrap `<link>`s and the bundle `<script>` from `_Layout`; replace the two `data-bs-toggle="dropdown"` menus with native `<details>` menus (Task 5 makes them popovers); delete `wwwroot/lib/bootstrap`; drop `data-bs-theme`; add the cascade layers if Task 2 deferred them.
- Update `LocalizationTests`, `HeadersAndPreviewsTests`, `ShellTests`, `SiteCssTests` for the removal.
- New `NoBootstrapTests`: no view or layout references `lib/bootstrap`; no `data-bs-` attribute remains; every class token in the list above has a rule in the stylesheet.
- Screenshots before/after: differences allowed only where Bootstrap's look is replaced by ours; list them.

### Task 4: Component set and style guide

**Branch:** `style/components`

- Components as partials under `Views/Shared/Kc/` or tag helpers under `Kingshot-Utils/TagHelpers/` (builder's choice per component, one markup shape each): `_PageHeader` (eyebrow, h1, lede, actions, data-status slot), button (`kc-btn` primary/secondary/ghost/danger, `kc-btn--sm`), field (label, control, hint, error with `aria-describedby`/`aria-invalid`, required mark), checkbox/radio/switch, select, table (`kc-table`: the sort hook `site.js` uses, numeric cells, sticky head, `data-label` on cells and a stacked card layout below 640 px), fold, pager (existing `_Pager`), notice, **empty state** (`_EmptyState`: icon, one line, optional action), panel, stat, chip, segmented control, confirm (`<details>`-based), skeleton.
- Text in both languages through resource keys; every component on `/admin/style` in English and Arabic; `StyleGuideTests` assert each one.
- `DESIGN.md`: a Components section (purpose and markup shape per component) and a Voice section (from `PRODUCT.md`'s commitments); correct where it disagrees with the CSS (breakpoints, panel radius; the gold panel's shadow removed per "Panel Not Shadow").

### Task 5: Shell and page frame redesign

**Branch:** `style/shell`

- Top navigation from 1024 px; tab bar below 1024 px. Distinct `aria-label`s for the two main navigation landmarks (resource keys, both languages).
- Multi-link tabs and the account menu become native popovers (`popover` + `popovertarget`), styled as raised sheets, closing on outside tap and Escape; the same links stay reachable in the More sheet as the fallback.
- Header: refined spacing and a gold underline for the active tab; kingdom chip, clock, language and account keep their function.
- Every public page's top uses `_PageHeader` (move each page's existing `h1`/lede/hero into it without changing content); reading pages use the 48 rem width. A canonical `<link>` on every page.
- Standards fixes (spec §6.3 item 6): chronicle heading after the page `h1` in reading order; `:lang(ar)` resets wherever letter-spacing is set; 13 px Arabic floor; input borders and faint text raised to pass 3:1 / 4.5:1.
- Tests: `ShellTests` updated (popovers, labels, 1024 px); route checks and journeys green (the home journey covers the popover at 1280 and the tab bar at 390).

### Task 6: Scripts as modules and page budgets

**Branch:** `style/script-modules`

- `site.js` becomes `wwwroot/js/core.js` (clocks, local times, autosubmit, copy, More sheet, reload cap, `swapMain`/`ks:swapped`) loaded on every page as `type="module"`, and feature modules under `wwwroot/js/features/` loaded only by the pages that use them (through the `Scripts` section): `sort.js`, `countdown.js`, `poller.js`, `refresh.js`, `live-search.js`, `recaptcha.js`, `claim-run.js`, `admin.js`, `signups.js`. No bundler.
- Update the Node harnesses in `Kingshot-Utils.Tests/Js/` to load the module holding their feature.
- `BudgetTests`: stylesheet at most 70 KB raw; core plus a page's modules at most 15 KB for pages with no feature module; at most three font preloads; every `<script>` is `type="module"` or `defer` (except `early.js`).

## After the last task

Whole-stage review on the most capable model; then stage 4.
