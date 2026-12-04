# Redesign direction: stages 3 and 4 (design)

Date: 2026-12-04. Extends `2026-12-03-site-revamp-design.md` §6.3–6.4. Audited against `main` at `8483b06`.

## Why this exists

On 2026-12-04 the owner asked, before handing the night's work over: "redesign the whole layout and design while
preserving the theme colors and identity i want maximized ux and ui", and authorized Claude to approve plans and merge
green work without asking. The revamp design had stages 3–4 keep today's look and only rebuild its foundation. This
document widens them to a real redesign of layout and components. **Every decision below is Claude's call** under that
authorization, recorded for the owner to review.

## What stays (identity)

- The palette in `DESIGN.md` (dark war room, gold, ember, the state colours, the six category tones) and the four fonts
  (Cinzel / Reem Kufi display, Readex Pro body, JetBrains Mono codes). No new colours except tints mixed from these.
- The name, crest, the unofficial line, Arabic as a first-class reader, RTL by logical properties.
- The five destinations (Home, Scout, KvK, Events, More), every URL, every function, the admin categories.
- The named rules in `DESIGN.md` (Gold Is Pressable, Panel Not Shadow, Tabular Numbers, Show The Age, …).

## What changes

1. **One system, written down.** Tokens for spacing (4, 8, 12, 16, 24, 32, 48), radius (4, 8, 12, 16 — the missing 8),
   z-index (base, sticky, header, tabbar, sheet, popover, skip), motion (fast 120 ms, base 200 ms, slow 400 ms) and
   the existing colours. Pre-rebrand aliases are renamed away. `DESIGN.md` is corrected where it and the CSS disagree
   (breakpoints, panel radius, the gold panel's shadow) and gains a components section and a voice section.
2. **Shell.** The desktop top navigation starts at 1024 px (tablets in landscape get it; the bottom tab bar is for
   below 1024). The two main navigation landmarks get distinct labels. The account and multi-link tab menus become
   native popovers (no library). The header keeps crest, kingdom chip, clock, language and account, with clearer
   spacing and a visible active state; the footer stays one quiet line.
3. **Page frame.** Every page opens with the same page header: optional eyebrow, the single `h1`, an optional lede,
   optional actions on the end side, and the data-age line where the page shows game data. Two widths: reading pages
   (forms, account, privacy) at 48 rem, data pages at the content maximum.
4. **Components** (partials or tag helpers, one markup shape each, shown on the style guide in both languages):
   button (primary, secondary, ghost, danger; default and small; 44 px targets), field (label, control, hint, error,
   required mark), checkbox / radio / switch, select, table (sortable header, numeric alignment, sticky head, and on
   phones a stacked card per row using each cell's label), fold, pager, notice, **empty state** (new: icon, one line,
   one action), panel, stat, chip, segmented control, confirm (details-based "are you sure"), skeleton.
5. **Admin** becomes a consistent tool: every page in the shell uses the page header, panels and folds for sections,
   the table component for lists, a two-column form grid from 768 px, and the sticky action bar for forms.
6. **Advisor** is rebuilt on the components and localized (today it is hard-coded English on a Bootstrap grid).
7. **Phones first.** Every page is checked at 390 px in both languages; no sideways scroll; tables become cards.
8. **Lighter pages.** Bootstrap is removed. One stylesheet built from ordered sources in cascade layers, at most
   70 KB raw; at most 15 KB of script on a page that uses no feature module; scripts as ES modules loaded by the pages
   that use them.

## Approaches considered

- **A. Restyle in place, component by component (chosen).** Foundation first (stage 3), then each page group moves
  onto the components (stage 4). Every PR deploys alone; the browser journeys and the route checks from stage 2 guard
  each step.
- **B. New design system beside the old, switch at the end.** Two stylesheets live at once; a big-bang switch the
  revamp design forbids.
- **C. Visual refresh only (tokens and colours), keep layouts.** Cheapest; does not deliver the layout and UX the
  owner asked for.

## How it is checked

- Stage 2's route checks (one `h1`, one `main`, `lang`/`dir`) and browser journeys (no console error, no sideways
  scroll at 390 px, both languages) run on every PR.
- A screenshot set (journey project, opt-in by environment variable) renders the key pages at 390 and 1280 in both
  languages for review; each redesign PR attaches before/after for its pages.
- Existing CSS tests that pin today's file layout are rewritten to pin the new rules (tokens only, logical
  properties, contrast pairs, reduced motion), never deleted without a replacement.

## Left to the builder

The exact component API (partial vs tag helper per component), class names inside the `kc-` namespace, and the order
of page groups in stage 4.
