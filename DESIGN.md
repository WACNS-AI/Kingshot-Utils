---
name: Kingdom Command
description: A bilingual alliance command hub for Kingshot, built for phones: true-black glass under a slow aurora, five themes, one accent per theme.
colors:
  night-bg: "#000000"
  night-surface: "#111116"
  night-text: "#F5F5F7"
  night-text-2: "#8E8E96"
  night-accent: "#7B5BFF"
  night-accent-2: "#00D4FF"
  day-bg: "#F5F5F7"
  day-surface: "#FFFFFF"
  day-text: "#1D1D1F"
  day-text-2: "#5B5B63"
  day-accent: "#5B3FE0"
  day-accent-2: "#0071B8"
  ember-bg: "#0C0605"
  ember-surface: "#1A0F0C"
  ember-text: "#FBF1EC"
  ember-accent: "#FF6A3D"
  ember-accent-2: "#FFB020"
  jade-bg: "#030A07"
  jade-surface: "#0C1612"
  jade-text: "#EEF8F3"
  jade-accent: "#1FD18B"
  jade-accent-2: "#36C5F0"
  contrast-bg: "#000000"
  contrast-surface: "#0A0A0A"
  contrast-text: "#FFFFFF"
  contrast-accent: "#FFE600"
  contrast-accent-2: "#00E5FF"
  win-night: "#30D158"
  loss-night: "#FF453A"
  warn-night: "#FF9F0A"
  info-night: "#64D2FF"
  aurora-violet: "#5B2BFF"
  aurora-blue: "#2E5BFF"
  aurora-magenta: "#B04BFF"
typography:
  display:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "3rem"
    fontWeight: 700
    lineHeight: 1.15
    letterSpacing: "-0.02em"
  headline:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "1.75rem"
    fontWeight: 650
    lineHeight: 1.15
    letterSpacing: "-0.02em"
  title:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "1.375rem"
    fontWeight: 600
    lineHeight: 1.15
  body:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "1rem"
    fontWeight: 400
    lineHeight: 1.55
  label:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "0.875rem"
    fontWeight: 600
    lineHeight: 1.3
  caption:
    fontFamily: "Inter, Noto Sans Arabic, system-ui, sans-serif"
    fontSize: "0.75rem"
    fontWeight: 400
    lineHeight: 1.3
  code:
    fontFamily: "JetBrains Mono, ui-monospace, Menlo, Consolas, monospace"
    fontSize: "0.9em"
    fontWeight: 400
rounded:
  xs: "2px"
  sm: "8px"
  md: "14px"
  lg: "20px"
  pill: "999px"
spacing:
  "1": "4px"
  "2": "8px"
  "3": "12px"
  "4": "16px"
  "5": "24px"
  "6": "32px"
  "7": "48px"
  "8": "64px"
  tap: "44px"
components:
  button-filled:
    backgroundColor: "{colors.night-accent}"
    textColor: "#000000"
    rounded: "{rounded.pill}"
    height: "44px"
    padding: "8px 24px"
  button-filled-small:
    backgroundColor: "{colors.night-accent}"
    textColor: "#000000"
    rounded: "{rounded.pill}"
    height: "44px"
    padding: "8px 16px"
  card-solid:
    backgroundColor: "{colors.night-surface}"
    textColor: "{colors.night-text}"
    rounded: "{rounded.lg}"
    padding: "24px"
  card-hero:
    backgroundColor: "{colors.night-surface}"
    textColor: "{colors.night-text}"
    rounded: "28px"
    padding: "32px"
  input:
    backgroundColor: "{colors.night-surface}"
    textColor: "{colors.night-text}"
    rounded: "{rounded.md}"
    height: "44px"
    padding: "8px 16px"
  chip:
    backgroundColor: "{colors.night-surface}"
    textColor: "{colors.night-text}"
    rounded: "{rounded.pill}"
    padding: "4px 12px"
---

# Design System: Kingdom Command

This file records the v2 "Aurora" system as shipped. The values come from `Kingshot-Utils/wwwroot/css/v2/app/` (tokens in `01-primitives.css` and `02-themes.css`), the `k-` tag helpers in `Kingshot-Utils/TagHelpers/K/` and the partials in `Kingshot-Utils/Views/Shared/K/`. Where the code and an older note disagree, the code wins, except for the 2026-12-06 bold direction below, which later PRs build toward (new tokens and rules land with the PRs named in `docs/superpowers/specs/2026-12-06-design-critique-fix-plan.md`). The owner's guide to themes, moods and alliance colours is `docs/themes-moods-and-alliance-colours.md`.

## Overview

**Creative North Star: "The Night Window"**

Kingdom Command is the war table at night: a true-black ground with slow coloured light behind frosted glass, and the game's own faces on the table. The light takes the colour of what is happening (a KvK battle, a prep day, a fresh gift code) and lights the edges of the chrome when the moment is live. Heroes, gear, flags and avatars are shown as art; the one number a page is about is a scoreboard numeral; us-versus-them is always mirrored. A member checks one figure in five seconds; an officer reads a whole roster; both should feel the page is bold and alive, never busy.

**Direction (2026-12-06, owner): bold, game-like.** Big game art (hero portraits 48 to 64 px, gear icons), live mood lighting, a war-room feel during KvK.

The system is phone first and mirrors cleanly for Arabic. Surfaces are near-black glass, hairline borders carry structure, type is large and tightly tracked at display sizes, and one accent (a violet-to-cyan gradient in the default theme) marks the thing to press. Depth is soft and deep rather than hard-edged.

Confirmed visual rejections: no official Kingshot or Century Games branding, panels or colours; no gold-and-dark leftovers from the retired identity; no motion that delays a number.

**Key Characteristics:**
- True black ground, frosted-glass surfaces, a slow drifting aurora behind everything.
- Game art leads every game thing: portraits, gear, flags, avatars; never an empty square.
- Scoreboard numerals for the page's one number; mirrored versus layouts with a centre shield seal.
- Five themes (Night, Day, Ember, Jade, High contrast) plus Auto, all driven by the same semantic tokens.
- One accent pair per theme, used for the primary action, focus and the current item; an alliance hue can replace the accent.
- Inter for Latin, Noto Sans Arabic for Arabic, tabular figures wherever numbers are compared.
- Large radii, pill buttons, a floating pill tab bar on phones, a slim glass top bar from 1024px.
- Motion is transform and opacity only, and all ambient motion stops under reduced motion.

## Bold game-like visual language

Eight rules (G1 to G8) that extend Aurora and do not replace it.
- **G1 Game art leads every game thing.** Heroes, gear, alliance flags and player avatars are art, never text alone. Sizes: 64 px hero portraits in the lineup and on hero cards, 56 px on pass cards, 48 px in compare and dossier rows, 40 px in roster rows, gear icons 32 px. Portrait frame: rounded square (`--k-radius-md`), 2 px ring in the quality tier colour.
- **G2 Quality tiers are data colours.** `--k-tier-1..5` (common to legendary), only for art rings, gear chips and tier badges, always with the tier word beside them or in the accessible name. They are data, so the One Accent Rule holds.
- **G3 Scoreboard numerals.** `--k-num-hero` for the one number a page is about (a KvK total, an alliance's power, my power): weight 800, tabular, tracking -0.03em (0 in Arabic), Latin digits, `dir="ltr"`, `white-space: nowrap`. Counts up once on first view (`data-reveal="count"`); the final value is in the HTML.
- **G4 Versus is mirrored.** Two halves around a centre seal: us at the inline start in `--k-series-1`, them at the inline end in `--k-series-2`, bars growing outward. Arabic mirrors (us on the right).
- **G5 The shield badge.** Numbered and ranked things wear the crest's pointed shield (`K/_ShieldBadge`): 28 px in rows, 36 px on the scoreboard, number in 700 weight, Latin digits; states `won`, `lost`, `live`, `soon` carry an icon in the badge corner.
- **G6 Live light.** During `prep` and `battle` the aurora tints and the top bar's bottom hairline and the tab bar's top hairline become a 2 px line in the mood colour with a slow 4 s breathing opacity (opacity only; off under reduced motion). A "Live" pill (pulsing dot plus the word) marks live blocks.
- **G7 The first screen holds the fact.** An entity page's first phone screen (390 x 844) shows its art, its scoreboard number and its verdict line. Nothing that answers "how are we doing?" sits in a closed fold; folds are for long secondary lists.
- **G8 Unofficial, still.** No official logos, panels, frames or UI chrome from the game; only content art (portraits, gear, flags, avatars), with the unofficial line on shared images.

## Logo

The crest is a pointed-base shield in brushed silver with a "K" monogram, and a soft glow that takes the current theme's accent. It lives in `wwwroot/img/k/` (`mark.svg`, `mark-on-dark.svg`, `favicon.svg`, `favicon.ico`, `icon-192.png`, `icon-512.png`, `icon-maskable-512.png` (the crest at 80% size on the Night ground, for launcher masks), `apple-touch-icon.png`, `og-default.png`) and is drawn in pages by the `K/_Crest` partial (decorative, empty alt; the brand name beside it names the site). It has no crown and no game artwork and must not resemble the official Kingshot logo. The site name is "Kingdom Command" (Arabic: قيادة المملكة).

## Colors

Colour is defined once per theme as semantic tokens on `[data-theme]` (`02-themes.css`). Components read only the `--k-` semantic tokens, never a raw hex. The frontmatter lists the key values of each theme; the full set per theme is `--k-bg`, `--k-surface`, `--k-surface-glass`, `--k-line`, `--k-line-strong`, `--k-text`, `--k-text-2`, `--k-accent`, `--k-accent-2`, `--k-on-accent`, `--k-focus`, `--k-aurora-1..3`, `--k-surface-chrome`, `--k-text-chrome`, `--k-tier-1..5`, `--k-num-hero`, `--k-win`, `--k-loss`, `--k-warn`, `--k-info`, `--k-series-1..6`, `--k-alliance-l` and `--k-alliance-c`.

### Primary
- **Violet-to-Cyan Signal** (Night `#7B5BFF` to `#00D4FF`): `--k-accent` to `--k-accent-2`. Filled buttons are a 135-degree gradient between them; the second colour is also the focus ring in Night (`#00D4FF`) and Ember and Jade (their accent-2). Day uses `#5B3FE0` to `#0071B8` with white text on it; the other themes put black text on the accent.
- **Ember Flame** (`#FF6A3D` to `#FFB020`), **Jade Signal** (`#1FD18B` to `#36C5F0`) and **Contrast Yellow** (`#FFE600` to `#00E5FF`): the accents of the other three themes. High contrast uses a white focus ring.

### Neutral
- **Obsidian** (Night ground `#000000`, surface `#111116`): the page and the opaque card face. Glass is `rgba(20,20,26,0.78)` over the aurora.
- **Paper** (Day ground `#F5F5F7`, surface `#FFFFFF`): the light theme. Ember (`#0C0605` / `#1A0F0C`) and Jade (`#030A07` / `#0C1612`) are tinted blacks.
- **Text** (Night `#F5F5F7`, secondary `#8E8E96`; Day `#1D1D1F` / `#5B5B63`): body and secondary text. Hairlines are 8% white (10% black in Day). `--k-line-strong` (42% white, 55% black in Day) is for control edges that must be seen.

### Status and data
- **Win, Loss, Warn, Info** (Night `#30D158`, `#FF453A`, `#FF9F0A`, `#64D2FF`): results, errors, caution and neutral information. Each theme retunes them for its own ground (Day: `#1A7F37`, `#CF222E`, `#8A5A00`, `#0A60C2`).
- **Series 1 to 6**: the chart palette, retuned per theme; series 1 and 2 are the accent pair.

### Aurora
- **Aurora 1 to 3** (Night `#5B2BFF`, `#2E5BFF`, `#B04BFF`): the three drifting glows. They are the only large areas of colour on the page. The ambient light never uses the accent's colour (cyan belongs to the accent).

### Quality tiers
- **Tier 1 to 5** (`--k-tier-1..5`; Night `#8E8E96`, `#30D158`, `#3E8BFF`, `#B04BFF`, `#FF9F0A`): data colours for game-art rings, gear chips and tier badges, always with the tier word. Each theme retunes them for its ground; High contrast uses its text colour with the tier word.

### Named Rules
**The Semantic Only Rule.** Components use `--k-` semantic tokens. A raw colour appears only in `01-primitives.css` and `02-themes.css` (the QR tile's white `--k-qr-bg` is the one primitive colour, because scanners need dark on light).

**The One Accent Rule.** Each theme has one accent pair. Colour that is not accent, state or data is neutral. The accent marks the primary action, focus and the current item; it is not decoration.

**The Contrast Rule.** Text pairs hold 4.5:1 and control edges 3:1 in every theme, and an alliance accent holds them for all 360 hues. Tests pin this; a new colour is checked in all five themes before it ships.

**The Art First Rule.** A hero, gear piece, alliance or player is drawn with its art at the size scale (64 lineup, 56 pass, 48 rows, 40 roster, 32 gear). Missing art becomes a monogram on the tier colour, never an empty square. UI controls keep our own line icons; game art is only for game things.

**The Scoreboard Rule.** The one number a page is about uses `--k-num-hero` (`clamp(2.5rem, 10vw, 4.5rem)`, 800 weight, tabular, Latin digits, no wrap) and counts up once.

**The Mirror Rule.** Us is at the inline start in series 1, them at the inline end in series 2, bars grow outward from a centre shield seal (40 px, "VS" in Latin in every language); the winner of a row is marked by a check and weight, not colour alone.

**The Hue Only Rule.** An alliance chooses only a hue. Lightness and chroma come from the theme (`--k-alliance-l`, `--k-alliance-c`), so the accent cannot fall below contrast.

## Typography

**Text and Display Font:** Inter (variable, weights 400 to 900, optical size axis kept), then Noto Sans Arabic, then `system-ui`.
**Arabic:** Noto Sans Arabic (variable) leads on `:lang(ar)` for display and text alike.
**Mono Font:** JetBrains Mono, for codes, ids and coordinates.

**Character:** One neo-grotesque family does everything; hierarchy comes from size, weight and tight tracking, not from a second typeface. All three families are self-hosted woff2 subsets (SIL OFL) with `font-display: swap`; Inter is preloaded on every page, and Noto Sans Arabic too on right-to-left pages.

### Hierarchy
The scale is `--k-text-xs` 0.75, `sm` 0.875, `md` 1, `lg` 1.125, `xl` 1.375, `2xl` 1.75, `3xl` 2.25 and `4xl` 3rem (rem).
- **Display** (700, 2.25rem, 3rem from 768px, line-height 1.15, tracking -0.02em): `h1`, the large page title.
- **Headline** (650, 1.75rem): `h2`, section titles.
- **Title** (600, 1.375rem): `h3`; `h4` is 1.125rem.
- **Body** (400, 1rem, line-height 1.55): reading text.
- **Label** (600, 0.875rem): controls, chips, table heads.
- **Caption** (0.75rem to 0.875rem): hints, ages, meta.

### Named Rules
**The Tabular Numbers Rule.** Numbers that are compared (tables, `time`, anything with `.k-num`) use tabular figures so columns stay aligned.

**The No Tracking In Arabic Rule.** Arabic text and headings have `letter-spacing: 0`; tracking breaks the joins between letters.

### Arabic and wrapping rules (R1 to R10)
Every new component follows these; S8-f enforces them on every route.
- **R1 Names and tags are isolates.** Player and alliance names: `<bdi dir="auto">`; tags: `<bdi dir="ltr">[TAG]</bdi>`.
- **R2 Numbers are isolated and whole.** `.k-num` and `data.num` are `direction: ltr; unicode-bidi: isolate; white-space: nowrap`. A number never wraps away from its unit, sign or `%`; the formatter uses U+00A0 between number and unit. Latin digits in every language.
- **R3 No tracking in Arabic.** A non-zero `letter-spacing` is allowed only on Latin-only content or with a `:lang(ar)` reset to 0.
- **R4 No mono in Arabic.** The mono font is only on elements that hold Latin-only content (codes, IDs, coordinates), which carry `dir="ltr" translate="no"`. A container is never mono.
- **R5 No case transforms in Arabic.** `text-transform: uppercase` has a `:lang(ar)` reset.
- **R6 Game terms stay Latin.** KvK, R1 to R5, UTC, TC, VIP and alliance tags stay Latin in every language, isolated `dir="ltr"`.
- **R7 Direction-neutral glyphs use physical sides.** Down and up carets, play icons and clocks do not mirror; "next" and "back" chevrons do (logical properties).
- **R8 Labels in small boxes break only between words.** Tabs, tiles, chips and countdown units use `overflow-wrap: normal` with `nowrap` and an ellipsis, or `text-wrap: balance` where two lines are allowed. `overflow-wrap: anywhere` is for user content (names, codes), never for labels.
- **R9 Latin names inside sentences are placeholders.** A Latin brand or name inside a translated sentence is a `{n}` placeholder rendered as a `dir="ltr"` isolate; punctuation stays in the resource string, outside the isolate.
- **R10 Arabic uses the Arabic face.** Noto Sans Arabic leads on `:lang(ar)` for display and text alike, including scoreboard numerals' labels; numerals themselves stay Inter (Latin digits).

## Layout

Phone first. The page frame (`_Layout`) has a content max width of 80rem (`--k-page-max`) and a reading width of 48rem (`--k-reading-max`); the gutter is 16px. Below 1024px, navigation is a floating near-opaque glass pill tab bar (Today, Codes, Alliance, Scout, KvK), 4rem high and at most 28rem wide, held 12px above the bottom edge and safe-area aware, and the page's bottom padding always clears it. Account, appearance and language live in the Me menu at the end of the header. From 1024px a slim glass top bar (3.5rem) carries the crest, the five destinations and the tools. The owner area has its own shell (`wwwroot/css/v2/admin`).

Spacing is an 8-step scale: 4, 8, 12, 16, 24, 32, 48 and 64px. Breakpoints in use: 640px (tables stack into cards below it), 40rem, 48rem, 52rem, 64rem (top bar) and 80rem. All layout uses logical properties (`inline-size`, `margin-inline`, `inset-inline-start`), so right-to-left mirrors without extra rules.

### Named Rules
**The 44px Rule.** Every control is at least 44px tall (`--k-tap`), including the small button size, which only tightens padding.

**The Age Rule.** Every data block says how old its data is (`K/_DataStatus`); a missing value reads "Not available", never a zero.

## Elevation & Depth

Hybrid: tonal layering at rest, soft deep shadow for lift, frosted glass for anything that floats over content.

### Shadow Vocabulary
- **Rest** (`--k-shadow-1: 0 1px 2px rgba(0,0,0,0.35), 0 4px 16px rgba(0,0,0,0.25)`): cards and filled buttons.
- **Lift** (`--k-shadow-2: 0 8px 40px rgba(0,0,0,0.45)`): pass cards, sheets, hovered filled buttons (plus a 1px accent-2 ring).
- **Glass** (`backdrop-filter: blur(24px) saturate(1.4)` over `--k-surface-glass`): top bar, tab bar and `glass` cards. Where `backdrop-filter` is unsupported the surface is the opaque `--k-surface`.
- **Focus** (`3px solid var(--k-focus)`, 2px offset): keyboard focus on every control.

### Named Rules
**The Glass Over Colour Rule.** Glass is used only where there is colour behind it to frost; on a plain ground use the solid surface.

**The Compositor Only Rule.** The aurora and every other ambient animation move with `transform` and `opacity` only. No blur is animated or applied to a moving layer.

## Shapes

Large soft corners and full pills. Radii: `xs` 2px, `sm` 8px, `md` 14px (inputs, rows), `lg` 20px (cards), hero and pass cards at 1.4 times `lg` (28px), and `pill` 999px for buttons, chips, the tab bar and segmented controls. Borders are 1px hairlines (`--k-line`); a control edge uses `--k-line-strong`. The crest's pointed-base shield is the only angular shape. It is also the badge shape (`K/_ShieldBadge`) for day numbers, top-3 ranks and the "new" marker.

## Components

Components are server-side: `k-` tag helpers (`TagHelpers/K/`) and `Views/Shared/K/` partials, each styled in `wwwroot/css/v2/app/` (files 20 to 55). `/admin/style` shows them.

### Buttons (`<k-button>`)
- **Kinds:** `filled` (accent gradient, `--k-on-accent` text, rest shadow), `glass` (frosted) and `plain` (text only). Sizes `md` and `sm`, both 44px tall.
- **Shape:** pill. **Press:** scales to 0.97. With `href` it renders as `a`; a disabled link loses its `href` and says `aria-disabled`.
- An unknown kind or size throws, so a typo shows the first time the page renders.

### Cards (`<k-card>`)
- **Kinds:** `solid` (default), `glass` and `hero` (large, with a faint aurora wash kept under the contrast limit).
- Border 1px `--k-line`, radius 20px, padding 24px (32px for hero).

### Fields (`<k-field>`, `<k-check>`, `<k-segmented>`)
- Inputs and selects are 44px with a 1px `--k-line-strong` edge, radius 14px, surface background. `k-field` wires the label, hint, error, `aria-describedby` and `aria-invalid`, and marks required fields in words.
- `k-check` renders a check box, or a `role="switch"` switch; `k-segmented` is a radio group drawn as one pill (arrow keys work without script).

### Table (`<k-table>`, `<k-sort-header>`)
- A caption is required and head cells carry `scope`. Below 640px each row becomes a card whose cells show their column name (`data-label`). `sticky` pins the head; sort heads sort either in the page or on the server (`?sort=&dir=`). Numbers are tabular.

### Confirm (`<k-confirm>`)
- A native `details`: the summary is the button, and opening it shows the question above the real action. Default variant is danger.

### Partials (`Views/Shared/K/`)
- **Page header** (`_PageHeader`): a large display title that tucks into a slim glass bar on scroll (scroll-driven where supported), a lead line, data age and actions.
- **Stat** (`_Stat`): label, one number, optional change and sparkline. The number counts up once on first view; its final value is already in the HTML.
- **Row** (`_Row`): the whole row is one link: avatar, title, meta, trailing value. Its avatar and name morph into the detail page.
- **Pass** (`_Pass`): the identity card of a player or alliance: gradient card, slow sheen, avatar, name, tag, headline number and share.
- **Countdown and phase bar** (`_Countdown`, `_PhaseBar`): day, hour and minute tiles as real `time` text; the ordered phases of an event with the current one marked in words and `aria-current`.
- **Notice, Empty, Skeleton, Fold, Sheet, Tabs, Pager, Chronicle, Avatar, ChartFrame, DataStatus, CopyButton**: as named. A sheet is a native `dialog` (bottom sheet on a phone, centred panel on a wide screen); tabs are links, so the address says which is open.
- **Theme studio** (`_ThemeStudio`): one preview tile per enabled theme, Auto first; a plain form that posts to `/theme`, enhanced by `k/theme.js`.
- **Spotlight search**: one overlay for players, alliances, kingdoms and pages, opened by the search buttons or by `/` and Ctrl/Cmd+K; without script it is the `/search` page.

### Alliance colour
- A `--k-alliance-hue` style on `<html>` replaces `--k-accent` with `oklch(var(--k-alliance-l) var(--k-alliance-c) hue)`. It applies on that alliance's pages, and everywhere for a signed-in member whose approved claim is in that alliance.

## Motion

- Motion is decoration. Every animation is off under `prefers-reduced-motion: reduce` and the content is readable before any animation ends.
- **Durations:** 120ms (presses), 220ms (state changes, page fades), 480ms (shared-element morphs). **Easings:** `cubic-bezier(0.22, 1, 0.36, 1)` (out) and `cubic-bezier(0.65, 0, 0.35, 1)` (in-out).
- **Aurora:** three radial glows drifting over 70, 90 and 110 seconds (shorter in tense moods), transform only. Reduced motion and Save-Data hold it still, not hidden; the High contrast theme hides it; Day shows it at 70% opacity.
- **Page morphs:** same-origin navigation fades with `@view-transition`; list avatars and names grow into the detail hero. Off under reduced motion.
- **Numbers and charts** animate once, at most 600ms, when first scrolled into view; never on tables. Day bars and head-to-head bars fill from the centre once, on first view.
- Directional motion mirrors in Arabic (`:dir(rtl)`).

## Moods

`<html data-mood>` is one of `calm`, `event`, `gift`, `prep` or `battle`, worked out by `Features/Mood/SiteMood` with the priority battle, prep, fresh gift code, open event, calm. A mood only tints the aurora, by mixing the theme's aurora colours with a state colour: event toward `--k-info`, gift toward `--k-warn` and `--k-win`, prep toward `--k-warn` (drift durations times 0.8), battle toward `--k-loss` (times 0.65). During `prep` and `battle` the mood also draws the 2 px edge line of the top bar (bottom) and tab bar (top) in the mood colour, with the opacity breathing over 4 s (off under reduced motion), and a "Live" pill marks live blocks. A mood never changes text, surfaces or controls.

## Voice

The site talks like an officer who knows the numbers: short, plain and calm, in both languages. It never sells, never jokes at the player's expense, and never pretends to be the game.

- **Plain and short.** One idea per sentence; the word a player uses in the game (governor, alliance, kingdom, KvK, Bear Hunt), not an engineer's word. A page lede is one or two sentences; a hint is one line.
- **Arabic is written, not translated.** Formal, short Modern Standard Arabic, the same length as the English or shorter; game terms the players use in Latin (KvK, R4, UTC) stay in Latin. Numbers, codes and signed changes are isolated left to right inside Arabic text (`+4.2%` keeps its sign in front).
- **Buttons say what happens.** A verb and its object ("Remove alliance", "Find a player", "Load this section"); the confirm repeats it ("Yes, remove"). Never "OK", "Submit" or "Click here".
- **Show what is true, and how old it is.** Every data block says when it was updated; old data is marked; a missing value is "Not available", never a zero or a guess.
- **Errors say what to do.** Name the field and the fix ("Enter a whole number from 1 to 9999"), not the fault ("Invalid input"). A bad day for the game API is a notice that says what the page shows instead, never a dead end.
- **Empty is not broken.** An empty state says what is missing and, where there is one, the next step ("No one is on your watchlist yet." with "Find a player").
- **Unofficial, always.** Never imitate Century Games or the game's own panels; anything shared outside the site carries "Unofficial fan tool · not affiliated with Century Games". No invented testimonials, usage numbers or player counts.
- **Times in both clocks.** The game runs on UTC: show UTC and the reader's local time.

## Do's and Don'ts

### Do:
- **Do** use `--k-` semantic tokens for every colour, and add a new colour to all five themes at once.
- **Do** keep every control 44px tall and use tabular figures wherever numbers are compared.
- **Do** use logical properties so Arabic mirrors, and check every new component right-to-left.
- **Do** reach for `<k-button>`, `<k-card>`, `<k-field>` and the `K/` partials before writing new markup; extend them if they fall short.
- **Do** put the final value of a number in the HTML and animate on top of it.
- **Do** show data age, and "Not available" for a missing value.
- **Do** keep ambient motion to `transform` and `opacity`, and stop it under reduced motion.

### Don't:
- **Don't** put a raw colour in a component stylesheet.
- **Don't** use glass on a plain ground, or animate a blur.
- **Don't** let an alliance pick more than a hue; contrast depends on it.
- **Don't** let the mood change anything except the aurora's tint and, when live, the chrome's edge line.
- **Don't** draw a game thing as text alone when its art exists, or leave an empty grey square where art is missing.
- **Don't** imitate Century Games' or Kingshot's logo, panels or colours, or invent testimonials and numbers.
- **Don't** use small controls, hover-only information or colour as the only signal.
