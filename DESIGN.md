---
name: Kingdom Command
description: A bilingual, dark-and-gold alliance command hub for Kingshot, built for phones, with the kingdom's war room in gold on near-black.
colors:
  bg: "#0E0F14"
  bg-glow: "#2A1F12"
  panel: "#171922"
  panel-raised: "#1E2130"
  line: "#2C2E3A"
  line-gold: "rgba(226,185,91,0.4)"
  text: "#F1EBDD"
  text-mute: "#BDB4A1"
  text-faint: "#8C8576"
  on-gold: "#1A1610"
  gold: "#E2B95B"
  gold-bright: "#F3D58C"
  gold-deep: "#C9A24A"
  gold-edge: "#8A6420"
  ember: "#F2A54A"
  enemy: "#E0663A"
  enemy-text: "#F08A66"
  win: "#7FB36A"
  info: "#9FB4E8"
  cat-crimson-bottom: "#A23B2C"
  cat-violet-top: "#B48AD8"
  cat-teal-top: "#6FB8B0"
  cat-sage-top: "#9CC786"
  wool-rose: "#D9789F"
typography:
  display:
    fontFamily: "Cinzel, Reem Kufi, serif"
    fontSize: "1.5rem"
    fontWeight: 700
    lineHeight: 1.25
  headline:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
    fontSize: "1.25rem"
    fontWeight: 700
    lineHeight: 1.2
    fontFeature: "tnum"
  title:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
    fontSize: "1.125rem"
    fontWeight: 600
    lineHeight: 1.3
  body:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
    fontSize: "0.9375rem"
    fontWeight: 400
    lineHeight: 1.55
  label:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
    fontSize: "0.75rem"
    fontWeight: 600
    letterSpacing: "0.1em"
  caption:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
    fontSize: "0.75rem"
    fontWeight: 400
    lineHeight: 1.3
  code:
    fontFamily: "JetBrains Mono, ui-monospace, monospace"
    fontSize: "1.5rem"
    fontWeight: 600
    letterSpacing: "0.04em"
rounded:
  sm: "4px"
  md: "8px"
  lg: "12px"
  xl: "16px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  gutter: "16px"
  gutter-wide: "24px"
  touch: "44px"
components:
  button-primary:
    backgroundColor: "{colors.gold}"
    textColor: "{colors.on-gold}"
    rounded: "{rounded.md}"
    height: "44px"
  button-primary-hover:
    backgroundColor: "{colors.gold-bright}"
  button-outline:
    backgroundColor: "transparent"
    textColor: "{colors.gold}"
    rounded: "{rounded.md}"
    height: "44px"
  input:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.text}"
    rounded: "{rounded.md}"
    height: "44px"
  panel:
    backgroundColor: "{colors.panel}"
    rounded: "{rounded.lg}"
    padding: "16px"
  hero-panel:
    backgroundColor: "{colors.panel}"
    rounded: "{rounded.xl}"
    padding: "18px"
  chip:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.text}"
    rounded: "{rounded.sm}"
    padding: "6px 10px"
    height: "36px"
  shell-header:
    backgroundColor: "{colors.bg}"
    textColor: "{colors.text}"
    height: "56px"
  tabbar:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.text-mute}"
    height: "72px"
  data-table-cell:
    textColor: "{colors.text}"
    typography: "{typography.body}"
    padding: "9px 12px"
  fill-meter:
    backgroundColor: "{colors.line}"
    rounded: "3px"
    height: "14px"
  notice:
    backgroundColor: "{colors.panel}"
    textColor: "{colors.text}"
    rounded: "{rounded.md}"
    padding: "12px 14px"
---

# Design System: Kingdom Command

## Overview

**Creative North Star: "The War Room at Night"**

A command room lit by its own gold. The ground is near-black with a warm glow at the top edge, panels are a shade lighter, and gold marks what matters: the primary action, the milestone, the current place. Data is set in the same family as the text, with numbers and codes in a monospace face so they read as instruments. The palette is dark and gold for the whole site, not only the home page.

Density is high and calm. Players read it in short bursts on cheap phones, often in daylight, so contrast and size come first and effects come second. Hierarchy comes from weight and colour, not from size jumps. Arabic is a first-class reader: every directional rule is written in logical properties, the RTL layout mirrors, and tracked uppercase labels are switched off for Arabic.

The world refuses two defaults: the grey-white card grid with a single blue, and the fake-game panel that copies a publisher's look. Gold here is the site's own colour. Official game or publisher branding is never imitated.

**Key Characteristics:**
- Near-black ground (`#0E0F14`) with a warm `#2A1F12` glow at the top, and `#171922` panels with `#2C2E3A` hairlines.
- Gold (`#E2B95B`, bright `#F3D58C`) for the primary action, focus, the active tab and milestones.
- Warm off-white text (`#F1EBDD`) and warm mute (`#BDB4A1`), never pure white or cool grey.
- Ember (`#F2A54A`) for stale or warning states, madder-red `#E0663A` for enemy and loss, sage `#7FB36A` for win.
- Cinzel for Latin display, Reem Kufi for Arabic display, Readex Pro for body in both scripts, JetBrains Mono for numbers, codes and timers.
- Motion is decoration that respects reading: it is off under `prefers-reduced-motion`, and the content is readable before any animation ends.

## Logo

**The crest.** A dark shield (`#1A1610`) with a gold edge, holding a gold keep with three merlons and a gate arch. There is no crown, no game artwork and no publisher lettering. It sits near the mockup's header shield, and it does not resemble the official Kingshot logo.

- **Files** (`wwwroot/img/brand/`): `mark.svg` (the crest for light grounds), `mark-on-dark.svg` (the crest for the dark ground, the header and the favicon-sized tab), `favicon.svg` (a bolder keep for 16 to 24px). Rendered from those by `scripts/brand/render.ps1`: `/favicon.ico` (16, 32, 48), `apple-touch-icon.png` (180), `icon-192.png`, `icon-512.png`, and `og-default.png` (1200 x 630 link preview: crest, name, one line, the unofficial notice).
- **Lockup:** the crest on the start side of the name, 32px tall in the header. The name stays set in Cinzel as text, never baked into the mark, so it follows the owner's site name and both scripts.
- **Sizes:** the window slit drops out in the favicon; the merlons merge below 24px, so use `favicon.svg` under 24px.
- **Clear space:** at least a quarter of the crest's width on every side.

### Named Rules

**The Our Own Mark Rule.** No crown, no game artwork, no publisher lettering, and no neon glow. The crest is flat gold and dark ink.

**The Two Grounds Rule.** The dark crest is the default. On a light ground (print, a light link preview) use the light variant. Never recolour the crest, set it on a photo, or stretch it.

**The Unofficial Card Rule.** Anything that shares the mark outside the site (link previews, posts) carries "Unofficial fan tool · not affiliated with Century Games".

## Colors

A near-black ground lit by a single warm gold, with state colours that appear only when they mean something.

### Primary
- **Gold** (`gold`, `#E2B95B`): the action colour. Primary buttons (a gold gradient with a deeper gold edge, dark ink text), links, focus rings, the active sort arrow and the active tab marker. Hover and focus move to **Bright Gold** (`gold-bright`, `#F3D58C`).
- **Deep Gold** (`gold-deep`, `#C9A24A`) and **Gold Edge** (`gold-edge`, `#8A6420`): the bottom face of a pressable gold button and the inset edge of a category tile.

### Secondary
- **Ember** (`ember`, `#F2A54A`): stale data, warnings and "may be outdated" badges. Never a milestone.
- **Enemy** (`enemy`, `#E0663A`; text `enemy-text`, `#F08A66`): loss, enemy, error. The opposing kingdom's name and bars.
- **Win** (`win`, `#7FB36A`): win and joined.
- **Info** (`info`, `#9FB4E8`): information and neutral notices.

### Categorical
- The seven alliance series, in assignment order: woad (`info`, `#9FB4E8`), madder (`enemy`, `#E0663A`), teal (`cat-teal-top`, `#6FB8B0`), sage (`win`, `#7FB36A`), rose (`wool-rose`, `#D9789F`), heather (`cat-violet-top`, `#B48AD8`), ember (`ember`, `#F2A54A`). Every series is a different hue, so no two alliances share a colour; rose is the fifth and is clearly pink against madder's orange-red and heather's violet. Rose reaches about 6:1 on the panel, so it also passes AA if used as text.
- Category tiles use gradients per hue: gold, ember, sage, crimson (`enemy` to `cat-crimson-bottom`), violet and teal, each with a darker inset bottom edge.

### Text
- **Text** (`text`, `#F1EBDD`): all running text and headings. **Text Mute** (`text-mute`, `#BDB4A1`): secondary text, table headers, labels. **Text Faint** (`text-faint`, `#8C8576`): decorative or tertiary text only, never small body copy.
- All text pairs on the panel meet WCAG AA (4.5:1 for body, 3:1 for 24px and up).

### Neutral
- **Ground** (`bg`, `#0E0F14`) with a warm glow (`bg-glow`, `#2A1F12`) at the top edge.
- **Panel** (`panel`, `#171922`) for cards, inputs and chips; **Raised Panel** (`panel-raised`, `#1E2130`) for hover and the chronicle band.
- **Line** (`line`, `#2C2E3A`): hairlines, row dividers and the track of every meter. **Gold Line** (`line-gold`, 40% gold): the header and framed-panel edges.

### Named Rules

**The Gold Is Pressable Rule.** Gold on a link, button, focus ring or sort arrow means "you can press this". As a mark (a milestone, a current place) it is data, and it is never used as body text that looks like a link.

**The One Thread Per Alliance Rule.** An alliance's colour comes only from the series helper: its id maps to one of seven series (`ally-c1` to `ally-c7`, setting `--ally`), so it looks the same on every page. Two alliances shown side by side never share a colour. Never assign an alliance a hex by hand.

**The Fixed State Rule.** Enemy is loss or enemy, win is win or joined, ember is stale or warning, gold is milestone, the current place or the action. These meanings do not move between pages, and gold is never an alliance's thread.

## Typography

**Display Font (Latin):** Cinzel, self-hosted variable (`Cinzel-Variable.woff2`), for page titles and the brand name.
**Display Font (Arabic):** Reem Kufi, self-hosted variable, for Arabic headings (Cinzel has no Arabic).
**Body Font:** Readex Pro, self-hosted variable (`ReadexPro-Variable.woff2`), covering Latin and Arabic.
**Numbers and codes:** JetBrains Mono, self-hosted variable, with tabular figures for timers, gift codes and the header ID.

All four are subset woff2 files with their OFL licence text kept beside them (`wwwroot/fonts/`). Nothing loads from a third-party CDN.

**Character:** A serif display face for the war-room titles, a clean humanist sans for everything you read, and a monospace for anything you copy or count. The size ramp stays short (12, 15, 18, 24px).

### Hierarchy
- **Display** (Cinzel or Reem Kufi, 700, 1.5rem rising to 1.75rem from 768px, 1.25): page titles only.
- **Headline** (Readex Pro, 700, 1.25rem rising to 1.5rem from 768px, 1.2, tabular): totals and the one number a screen is about.
- **Title** (Readex Pro, 600, 1.125rem, 1.3): panel titles, admin group titles, stat values.
- **Body** (Readex Pro, 400, 0.9375rem / 15px, 1.55): all running text and every data-table cell. Ledes stop at 65ch; notices at 70ch.
- **Label** (Readex Pro, 600, 0.75rem, 0.1em tracking, uppercase in Latin scripts): section headings and the chronicle title, in mute.
- **Caption** (Readex Pro, 400, 0.75rem / 12px): data-status lines, stat labels, the local time under the clock. 12px is the floor: nothing on the site is set smaller.
- **Code** (JetBrains Mono, 600, 1.5rem, 0.04em tracking): gift codes and the copy target. Always LTR.

### Named Rules

**The One Size Table Rule.** Data tables are set at body size throughout. Headers are mute at 600, row headers 500, totals 700 over a rule, unavailable values mute at 400. Rank is shown by weight, never by a bigger font.

**The Tabular Numbers Rule.** Every number, time and table uses tabular figures so columns and live timers do not jitter.

**The Arabic Joining Rule.** Under `lang=ar`, tracked uppercase labels drop their letter-spacing and case. Never track or transform Arabic text.

## Layout

A single centred column, 1200px max, with a 16px gutter on phones that widens to 24px from 768px. The header, the page and any band share that edge.

Phones get a fixed 72px tab bar at the bottom with the five destinations (Home, Scout, KvK, Events, More), padded for the safe area; the body reserves that space. From 768px the same five destinations become a top nav inside the 56px header, with More and Scout and Events as dropdowns. The home dashboard is one column on phones and two columns from 992px. Profile pages split into main plus a side column from 1024px.

Spacing runs on a 4px base: 4, 8, 12, 16, 24. Every interactive target is at least 44px tall; links that draw smaller extend their hit area invisibly.

Wide tables scroll inside their panel with an edge fade while columns are cut off. On phones, roster columns that would be cut fold into a second line under the main value.

### Named Rules

**The Logical Direction Rule.** Write every edge as inline/block start and end. Masks, scroll fades, chevrons and animations each carry an explicit RTL variant. Numbers, codes and split bars stay LTR (`direction: ltr`).

**The Show The Age Rule.** Every data block ends with its data-status line (when it was updated, and an ember stale badge when old). Missing values render as a mute "Not available", never a zero.

## Elevation & Depth

Flat by default, layered by tone. Depth comes from a lighter panel on the near-black ground, with a 1px hairline border. The gold glow at the top of the page is the only ambient light.

### Shadow Vocabulary
- **Raised** (`0 6px 18px` at 45% black): only things that float above the page, such as the More sheet and dropdown menus.
- **Focus** (a 2px gold outline with a 2px offset; bright gold on dark): every focusable element.

### Named Rules

**The Panel Not Shadow Rule.** Cards and panels never take a shadow. Lift comes from tone and the hairline, not from a glow.

## Shapes

Gently rounded, never pill-shaped. Panels use 12px; hero panels 16px; buttons, inputs and notices 8px; chips and badges 4px; meters 3px. The status swatch (a 10px square with 2px corners) is the system's recurring mark: on chips, notices, admin states and alliance names.

Lines come in two kinds: a 1px hairline separates rows and outlines surfaces, and a 4px gold rule (`--ks-rule`) marks the header edge and the tab bar's top edge.

## Components

### Buttons
- **Shape:** 8px, at least 44px tall, weight 500 or 600.
- **Primary (`.btn-primary`, `.kc-btn`):** gold gradient with a deeper gold edge and dark ink text. The gradient and edge apply only to enabled buttons; a disabled one lies flat and muted.
- **Danger (`.kc-btn--danger`):** flat madder fill with text that passes AA on the fill.
- **Ghost (`.kc-btn--ghost`):** gold text and border on transparent, filling gold on hover.
- **Outline (`.btn-outline-primary`):** gold text and border on transparent. A disabled outline uses muted text at full opacity (the "coming soon" plan button), so it stays readable.
- **Sort controls** in table heads are unstyled buttons with a two-arrow SVG; the active direction strokes gold.

### kc- Vocabulary (Kingdom Command components)
The batch-1 components live in `site.css` under the `kc-` prefix. Use them for new work; the rest of the site will move to them in later batches.

- **Layout and surfaces:** `kc-panel` (plain panel), `kc-panel--gold` (gold-edged panel), `kc-hero` (the war-room hero: gold border, gradient, a sheen and embers behind the content), `kc-tiles` and `kc-tile` (category tile grid), `kc-tile-icon` with `--gold`, `--ember`, `--sage`, `--crimson`, `--violet`, `--teal`.
- **Feed:** `kc-feed`, `kc-feed-row` (the whole row is a link), `kc-feed-icon` with `--gold`, `--ember`, `--enemy`, `--info`, `--win`, `kc-feed-title`, `kc-feed-meta`.
- **Numbers:** `kc-count`, `kc-count-label`, `kc-count-value` (countdown tile), `kc-section-title`, `kc-code` (gift code).
- **Split:** `kc-split`, `kc-split-us`, `kc-split-them` (the us-versus-them bar; `direction: ltr`, so us is always the left segment and them the right, in both languages).
- **Chips and status:** `kc-chip`, `kc-live` (live dot).
- **More sheet:** `kc-more`, `kc-more-sheet`, `kc-more-heading`, `kc-more-list`, `kc-more-link`.
- **Motion:** `kc-rise`, `kc-slide` (feed rows, mirrored in Arabic), `kc-sheen` (across the hero), `kc-ember` in `kc-ember-field` (decorative), `kc-pulse`, `kc-bob`, `kc-glint` (over `kc-btn`).

### Chips
- **Style:** panel fill, 1px border in the chip's state tone, 4px corners, 12px weight 500, 36px tall, with a leading swatch.
- **State:** enemy for loss, win for join, gold for milestone, info for information, ember for stale.

### Cards / Containers
- **Corner Style:** 12px (16px for hero panels).
- **Background:** panel on the near-black ground.
- **Shadow Strategy:** none (see Elevation).
- **Border:** 1px hairline; gold-line border on hero and gold panels.
- **Internal Padding:** 12px on phones, 16px from 768px. One panel per form or table; panels never nest.

### Inputs / Fields
- **Style:** panel fill, hairline border, 8px corners, 44px tall, text in `text`.
- **Focus:** gold border with a gold halo at 25%.
- **Error:** enemy border and a 12px enemy message under the field.

### Navigation
- **Header:** 56px near-black ground under a 4px gold rule; the crest and name at the start edge, then the clock with local time, and a language select, outlined in gold line.
- **Tab bar (phones):** five equal columns on the panel colour under a gold top rule. The current tab's marker is gold and its label turns bright.
- **Top nav (768px and up):** the five destinations in mute, the current one in gold with a bottom bar.
- **More sheet:** the links of any tab with more than one visible link are grouped under headings, above More's own links.

### Chronicle Band
A horizontal band of recent events under the header, with a horizontally scrolling row of chips, edge-faded at the end. It keeps its layout in both directions and links each chip to its event.

### Fill Meters
Capacity is drawn as a fill against its hard limit, with the numbers in a caption above. A 14px track in the line colour, 3px corners. The fill is gold by default, ember when high and enemy when full. Fills grow from the start edge over 700ms.

### KvK Split and Head-to-Head
- **Split bar (`kc-split`):** the home share in gold against the opponent in enemy red, a 10px band, LTR in both languages.
- **Head-to-head:** a centred label over a pair of 14px bars growing outward from the middle, home gold, opponent enemy.

### Notices
A panel-coloured row with a leading 10px tone swatch and text up to 70ch. Info uses an info tint, warning uses an ember tint, error an enemy tint, waiting the plain panel. They replace stock alerts for API problems and stale-data fallbacks.

## Motion rules

- Motion is decoration. Every animation is off under `prefers-reduced-motion: reduce`, and the content is readable before any animation finishes.
- Rise-in on cards (staggered by `--kc-delay`), slide-in on feed rows (mirrored in Arabic), sheen across the hero, ember particles (3 to 5, decorative), a pulse on live dots, the split bar growing on load, a glint across the primary button, and a press-down on buttons.
- The sheen and the embers are invisible at rest (`opacity: 0`) and only the animation raises them, so with animations off nothing is left on the page as a static band or dot.
- The hero's content sits above the sheen and the embers (`z-index`), so the sheen never paints over text.
- `kc-sheen` is a band 30% of the hero wide that sweeps fully across it and fades in and out, starting and ending outside the hero. It mirrors in Arabic: `[dir="rtl"] .kc-hero` sets `--kc-sheen-dir: -1`, which flips the direction of the keyframes (as `--kc-slide-x` does for `kc-slide`). `kc-glint` mirrors the same way with `--kc-glint-dir`.
- Use transform and opacity only for motion; never animate layout.

## Do's and Don'ts

### Do:
- **Do** use gold only for what can be pressed, is the current place, or is a milestone; the rest of the page is near-black and warm white.
- **Do** colour alliances only through the series helper (`ally-cN` setting `--ally`), and give a pair two different threads.
- **Do** keep data tables at body size (15px) and rank rows by weight; use tabular figures for every number and time.
- **Do** draw capacities as a fill against the hard limit, with the count and limit in the caption.
- **Do** end every data block with its age, and render missing values as "Not available", never 0.
- **Do** write layout in logical properties and give every directional mask, chevron and animation an RTL twin.
- **Do** keep every target at least 44px tall, and switch off tracking and uppercase under `lang=ar`.
- **Do** keep numbers, codes and the split bar LTR.
- **Do** remove every sheen, ember and slide animation under reduced motion, and check that nothing is left static behind.

### Don't:
- **Don't** put a light ground or card on the page; the ground is near-black (`#0E0F14`) and panels are `#171922`.
- **Don't** put shadows on cards or panels; reserve the raised shadow for things that float.
- **Don't** use ember for a milestone, or gold for a warning; the fixed state meanings do not move.
- **Don't** set small text in faint colours, or in a faded primary: a disabled control still has to read on the panel.
- **Don't** imitate official Kingshot or Century Games branding, and don't copy a publisher's game-panel look.
- **Don't** hard-code a system font for numbers or codes; use the JetBrains Mono token.
