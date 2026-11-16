---
name: Kingshot Utils
description: A bilingual phone-first hub for Kingshot alliances, with the kingdom's story stitched in dyed wool.
colors:
  shell-indigo: "#1F2D45"
  shell-indigo-raised: "#2A3B58"
  shell-marker: "#4A5A78"
  on-indigo: "#F3EFE3"
  on-indigo-muted: "#B9C2D3"
  linen: "#E3E5E0"
  linen-deep: "#D8DBD3"
  card-linen: "#F3F4F0"
  hairline: "#C5C9BF"
  stitch: "#8C9184"
  track: "#D3D6CD"
  ink: "#1D2433"
  mute: "#535967"
  wool-woad: "#2E5C8A"
  woad-pressed: "#244A70"
  wool-madder: "#A23B2C"
  wool-weld: "#D1A72A"
  wool-sage: "#6E8B4E"
  wool-teal: "#3E7E78"
  wool-indigo: "#4B5A8C"
  wool-buff: "#B8976A"
  wool-sky: "#4890DE"
  wool-heather: "#B466AE"
  sage-ink: "#4C6435"
  weld-ink: "#6E5410"
  tint-woad: "#DCE6F0"
  tint-madder: "#F1DEDA"
  tint-weld: "#F3E8C6"
  tint-sage: "#E1E8D8"
  tint-indigo: "#E0E3EE"
typography:
  display:
    fontFamily: "Readex Pro, system-ui, Segoe UI, Tahoma, sans-serif"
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
rounded:
  swatch: "2px"
  meter: "3px"
  sm: "4px"
  md: "8px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  gutter: "16px"
  gutter-wide: "24px"
  touch: "44px"
components:
  button-primary:
    backgroundColor: "{colors.wool-woad}"
    textColor: "#FFFFFF"
    rounded: "{rounded.md}"
    height: "44px"
  button-primary-hover:
    backgroundColor: "{colors.woad-pressed}"
  button-outline:
    backgroundColor: "transparent"
    textColor: "{colors.wool-woad}"
    rounded: "{rounded.md}"
    height: "44px"
  input:
    backgroundColor: "{colors.card-linen}"
    textColor: "{colors.ink}"
    rounded: "{rounded.md}"
    height: "44px"
  panel:
    backgroundColor: "{colors.card-linen}"
    rounded: "{rounded.md}"
    padding: "16px"
  chip:
    backgroundColor: "{colors.card-linen}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "6px 10px"
    height: "36px"
  chronicle-band:
    backgroundColor: "{colors.linen-deep}"
    padding: "8px 16px"
  shell-header:
    backgroundColor: "{colors.shell-indigo}"
    textColor: "{colors.on-indigo}"
    height: "56px"
  tabbar:
    backgroundColor: "{colors.shell-indigo}"
    textColor: "{colors.on-indigo-muted}"
    height: "64px"
  data-table-cell:
    textColor: "{colors.ink}"
    typography: "{typography.body}"
    padding: "9px 12px"
  fill-meter:
    backgroundColor: "{colors.track}"
    rounded: "{rounded.meter}"
    height: "14px"
  notice:
    backgroundColor: "{colors.card-linen}"
    textColor: "{colors.ink}"
    rounded: "{rounded.md}"
    padding: "12px 14px"
---

# Design System: Kingshot Utils

## Overview

**Creative North Star: "Chronicle Thread"**

The kingdom's story stitched as it happens. The system borrows from a medieval embroidered chronicle: a cool flax-grey linen ground with a faint warp-and-weft texture, a deep woad-indigo shell bound by a weld-gold rule, and data coloured in seven dyed-wool hues. One element is woven: the chronicle band under the header, a stitched strip of recent events between two dashed rules. Everything else is clean, dense operating UI that players read in short bursts on cheap phones outdoors.

Density is high and calm. Cards are lighter linen on darker linen, separated by hairlines rather than shadows. Hierarchy comes from weight and colour, not from size jumps: data tables run at one type size, and numbers are always tabular. Arabic is a first-class reader. Every directional rule is written in logical properties, every stitch animation has a right-to-left twin, and tracked uppercase labels are switched off for Arabic, where they would break letter joining.

The world refuses two category defaults: the grey-white card grid with a single blue, and the dark-navy-and-gold fake-game panel. Warmth comes from the wool colours, never from a cream or beige ground. Official game or publisher branding is never imitated.

**Key Characteristics:**
- Woad-indigo shell with a 4px weld-gold rule; a matching 3px rule tops the phone tab bar.
- Cool linen ground with a 3px warp/weft texture; lighter linen cards with a hairline.
- Seven wool colours as the categorical palette; each alliance keeps one everywhere.
- Dashed "stitch" rules only on woven elements: the chronicle band and the KvK split bars.
- Readex Pro for Latin and Arabic in one family, tabular numerals throughout.
- Fills drawn against a hard limit, revealed by a short stitch-in that respects reading direction.

## Logo

**The stitched shield.** A woad shield crossed by a weld band (the chronicle band from the header), with one dashed stitch running round inside it. It reads as a guild crest without a crown: crowns are what every other Kingshot tool uses, and the crown is the game's own symbol. Chosen by the owner on 2026-11-16 from three directions (shield, banner, monogram).

- **Files** (`wwwroot/img/brand/`): `mark.svg` for light grounds; `mark-on-dark.svg` (a 2.5-unit linen edge) on shell indigo and any dark ground; `favicon.svg` (shield and band only, with a linen edge in dark browser themes). Rendered from those: `/favicon.ico` (16, 32, 48), `apple-touch-icon.png` (180), `icon-192.png`, `icon-512.png` (the mark at 62% on shell indigo, inside the maskable safe zone), `og-default.png` (1200 x 630 link preview: mark, name, one line, the unofficial notice).
- **Lockup:** the mark on the start side of the name, spanning the name and the kingdom line, 10px apart; 32px in the header. Under 480px the header has no room for the name, so the shield stands alone and the name stays in the link for screen readers. The name stays set in Readex Pro as text, never baked into the mark, so it follows the owner's site name and both scripts.
- **Sizes:** the stitch shows from 32px up and drops out below 24px; under 24px use `favicon.svg`.
- **Clear space:** at least a quarter of the mark's width on every side.

### Named Rules

**The Our Own Mark Rule.** No crown, no game artwork, no publisher lettering, and no neon gamer glow. The mark is flat wool colours on linen or indigo.

**The Two Grounds Rule.** On light grounds use `mark.svg`; on dark grounds use `mark-on-dark.svg`. Never recolour the mark, set it on a photo, or stretch it.

**The Unofficial Card Rule.** Anything that shares the mark outside the site (link previews, posts) carries "Unofficial fan tool · not affiliated with Century Games".

## Colors

A cool linen-and-indigo ground carrying a saturated dyed-wool palette that only appears when it means something.

### Primary
- **Woad** (wool-woad): the action colour. Buttons, links, focus rings, the active sort arrow, caret and accent colour. It is also the home side in every head-to-head, and the default fill for capacity meters. Pressed and hovered actions darken to **Pressed Woad** (woad-pressed).

### Secondary
- **Madder** (wool-madder): loss, enemy, error. The opposing kingdom's name, score and bars; a lost prep day; the full state of a fill meter; field errors.
- **Weld** (wool-weld): milestone, stale data, current place. Never an alliance colour. The shell and tab-bar rules, the active nav and tab marker, focus on indigo, an in-progress prep day, the high state of a fill meter, the stale badge, star pips. For small text use **Weld Ink** (weld-ink); raw weld fails contrast as text.
- **Sage** (wool-sage): win and joined. For text and filled badges use **Sage Ink** (sage-ink).

### Tertiary
- **Sky** (wool-sky): the third alliance series only. A light woad, told apart from woad by lightness; it took the slot from weld so no alliance reads as stale.
- **Heather** (wool-heather): the sixth alliance series only. It took the slot from wool indigo, which read as woad (and means information).
- **Teal** (wool-teal): the members fill and the fifth alliance series.
- **Wool Indigo** (wool-indigo): information state and notice swatches. Never an alliance colour.
- **Buff** (wool-buff): seventh series only.
- **Tints** (tint-woad, tint-madder, tint-weld, tint-sage, tint-indigo): pale backgrounds for state rows, selected dropdown items, skill-level cells, rank tags and the text selection. Tints carry state on a surface; the full wool colour carries it on a mark.

### Neutral
- **Shell Indigo** (shell-indigo): header and phone tab bar. **Raised Indigo** (shell-indigo-raised) and **Marker Indigo** (shell-marker) are its hover and idle-marker steps.
- **Undyed Linen** (on-indigo) and **Pale Woad** (on-indigo-muted): text on the shell, active and idle.
- **Flax Linen** (linen): the page ground, under the warp/weft texture. **Deep Linen** (linen-deep): the chronicle band, avatar and icon wells, dropdown hover.
- **Card Linen** (card-linen): every card, panel, input and chip.
- **Hairline** (hairline): borders and row dividers. **Stitch Grey** (stitch): dashed stitch rules, disabled buttons, scrollbar thumb. **Track** (track): the empty part of any meter or bar, and empty star pips.
- **Ink** (ink): text. **Mute** (mute): secondary text, table headers, section heads.

### Named Rules
**The Woad Is Pressable Rule.** Woad on a link, button, focus ring or sort arrow means "you can press this". As a mark (home side, default meter fill) it is data, never text that looks like a link.

**The One Thread Per Alliance Rule.** An alliance's colour comes only from the series helper: its id maps to one of seven wool series (`ally-c1` to `ally-c7`, setting `--ally`), so it looks the same on every page. Two alliances shown side by side never share a colour; the second steps to the next series. Never assign an alliance a hex by hand.

**The Fixed State Rule.** Madder is loss or enemy, sage is win or joined, weld is milestone, stale or live. These meanings do not move between pages, and weld is never an alliance's thread.

## Typography

**Display Font:** Readex Pro, self-hosted variable (weights 160 to 700), with system-ui, Segoe UI, Tahoma
**Body Font:** Readex Pro (same family)

**Character:** One geometric-humanist family covers Latin and Arabic, so a bilingual page keeps one voice. Weight does the ranking; the size ramp stays short (12, 15, 18, 24px).

### Hierarchy
- **Display** (700, 1.5rem rising to 1.75rem from 768px, 1.25): page titles only, balanced wrapping.
- **Headline** (700, 1.25rem rising to 1.5rem from 768px, 1.2, tabular): KvK totals, the one number a screen is about.
- **Title** (600, 1.125rem, 1.3): panel titles, admin group titles, stat values in stat strips.
- **Body** (400, 0.9375rem / 15px, 1.55): all running text and every data-table cell. Ledes and help text stop at 65ch; notices at 70ch.
- **Label** (600, 0.75rem, 0.1em tracking, uppercase in Latin scripts): section headings (h2) and the chronicle title, in mute. Chips and meta lines use the same 12px size without tracking or case.
- **Caption** (400, 0.75rem / 12px, 0.8125rem / 13px under `lang=ar`): data-status lines, home stat labels, the local time under the clock, the brand subline. 12px is the floor: nothing on the site is set smaller.

### Named Rules
**The One Size Table Rule.** Data tables are set at body size throughout. Headers are mute at 600, row headers 500, totals 700 over an ink rule, unavailable values mute at 400. Rank is shown by weight, never by a bigger font.

**The Tabular Numbers Rule.** Every number, time and table uses tabular figures so columns and live scores do not jitter.

**The Arabic Joining Rule.** Under `lang=ar`, tracked uppercase labels drop their letter-spacing and case. Never track or transform Arabic text.

## Layout

A single centred column, 1200px max, with a 16px gutter on phones that widens to 24px from 768px. The shell, chronicle band and page share that edge: the chronicle band runs full-bleed but pads its content to line up with the page column.

Phones get a fixed 64px indigo tab bar at the bottom (Home, Players, Alliances, KvK, More), padded for the safe area; the body reserves that space. From 768px the tab bar disappears and the same destinations become a top nav inside the 56px header. The home dashboard is one column on phones and two columns from 992px. Profile pages split into main plus a 19 to 25rem side column from 1024px. Multi-column grids collapse to one column below 576px.

Spacing runs on a 4px base: 4, 8, 12, 16, 24, with 20 and 28 for section breaks. Every interactive target is at least 44px tall; links that draw smaller (chips, links inside meta lines and ledes) extend their hit area invisibly.

Wide tables scroll inside their panel with a soft shadow at the end edge while columns are cut off. On phones, roster columns that would be cut fold into a second line under the main value instead, and a sort row keeps them sortable. Compare tables pin the first column.

### Named Rules
**The Logical Direction Rule.** Write every edge as inline/block start and end. Masks, scroll fades, chevrons, sticky-column hairlines and stitch animations each carry an explicit RTL variant.

**The Show The Age Rule.** Every data block ends with its data-status line (when it was updated, and a weld stale badge when old). Missing values render as a mute "Not available" (a dash with the words for screen readers in tables), never a zero.

## Elevation & Depth

Flat by default, layered by tone. Depth comes from linen-on-linen: card linen on the flax ground, with a hairline border. The page ground carries a faint 3px warp/weft texture; cards do not.

### Shadow Vocabulary
- **Raised** (`box-shadow: 0 6px 18px rgba(31, 45, 69, 0.18)`): only things that float above the page: dropdown menus, the sign-in card, the skip link.
- **Scroll edge** (a 14px gradient of rgba(31, 45, 69, 0.16) at the end edge): only on horizontally scrolling tables, and only while content is cut off.
- **Focus** (`outline: 2px solid` woad, 2px offset; weld on indigo): every focusable element. Form fields add a 0.2rem woad halo at 25%.

### Named Rules
**The Linen Not Shadow Rule.** Cards and panels never take a shadow. A shadow means the element floats over the page and will go away.

## Shapes

Gently rounded, never pill-shaped. Containers, buttons, inputs, notices and pager links use 8px; chips, badges, rank tags and prep badges use 4px; meters and day cells use 3px; colour swatches and tab markers use 2px. The colour swatch (a 10px square with 2px corners, or 0.7em inline next to a name) is the system's recurring mark: on chips, notices, admin states, alliance names and gear quality.

Lines come in two kinds. A solid 1px hairline separates rows and outlines surfaces. A 2px dashed stitch rule marks woven elements only. Star ratings are five 7px lozenges (squares turned 45 degrees), weld when earned, track when not.

### Named Rules
**The Stitch Is Woven Rule.** Dashed rules belong to the chronicle band, the KvK split bars, a newly arrived chip's outline, the in-progress prep day and the gift-code coupon (a code to cut out and use). Everything else uses a plain hairline. The disabled pager link is the one non-woven dash, marking an absent target.

## Components

### Buttons
Plain and confident: Bootstrap buttons restyled through tokens.
- **Shape:** gently rounded (8px), at least 44px tall, weight 500.
- **Primary:** woad fill, white text; hover and active go to pressed woad. Disabled turns stitch grey.
- **Outline:** woad text and border on transparent, filling woad on hover.
- **Text buttons:** sort controls in table heads are unstyled buttons with a two-arrow SVG; the active direction strokes woad, the other fades to 20%.

### Chips
- **Style:** card-linen fill, 1.5px border in the chip's state tone, 4px corners, 12px weight 500, 36px tall, with a leading 10px swatch and a mute date.
- **State:** tone set by kind (loss madder, win and join sage, milestone weld, info wool indigo). A chip that links underlines its text and brightens to white on hover.
- **New:** a dashed outline in the chip's tone stitches in from the start edge over 900ms (`cubic-bezier(0.16, 1, 0.3, 1)`), right-to-left in Arabic, and is absent under reduced motion.

### Cards / Containers
- **Corner Style:** 8px.
- **Background:** card linen on the flax ground.
- **Shadow Strategy:** none (see Elevation).
- **Border:** 1px hairline.
- **Internal Padding:** 12px on phones, 16px from 768px; KvK boards 16 to 20px. One panel per form or table; panels never nest.
- **Stat strip:** key numbers in a single bordered strip whose cells are divided by 1px hairline gaps, two across on phones and three to five across from 768px.

### Inputs / Fields
- **Style:** card-linen fill, hairline border, 8px corners, 44px tall.
- **Focus:** border turns woad with a 0.2rem woad halo at 25%.
- **Error:** madder border, madder-tint halo, and a 12px madder message under the field.

### Navigation
- **Header:** 56px shell indigo, brand at 18px 700 with an 11px subline (kingdom and tag), a UTC clock with local time, and a language select, all outlined in 40% undyed-linen lines.
- **Top nav (768px and up):** pale-woad links at 14px 500; a 4px bar at the bottom edge shows marker indigo on hover and weld on the current page.
- **Tab bar (phones):** five equal columns on shell indigo under a 3px weld rule. Each tab has a 22px marker bar above its label; the current tab's marker widens to 28px and turns weld, and its label turns white.
- **Owner tabs:** a 4-up grid with a 3px inset underline, woad when active.

### Chronicle Band (signature)
A full-bleed deep-linen strip under the header, bounded top and bottom by stitch rules. A tracked caption title sits above a single horizontally scrolling row of chips that snap to the start edge. The scrollbar is hidden; a 40px mask fade at the end edge says the row continues, mirrored in Arabic. Chips link into the event they record.

### Fill Meters (signature)
Capacity is always drawn as a fill against its hard limit, with the numbers in a caption above. A 14px track (10px for members) in track grey, hairline border, 3px corners. The fill is woad by default, weld when high, madder when full, teal for members. Fills stitch in from the start edge over 700ms. Alliance bars in compare tables use the same mechanism at 8px, coloured with the alliance's own thread.

### KvK Split and Head-to-Head
- **Split bar:** the home share in woad against the opponent in madder, a 10px band (6px per day) held between two stitch rules.
- **Head-to-head:** a centred label over a pair of 14px bars growing outward from the middle, home woad on the start side, opponent madder on the end side, values in 600 tabular at each end.
- **Prep days:** a Roman-numeral badge (40px, 4px corners) with the two scores and a mini split bar. On the home card the five days compress to a row of 3px-cornered cells.

### Notices
A card-linen row with a leading 10px tone swatch and text up to 70ch. Info sits on indigo tint, warning on weld tint, error on madder tint, waiting on plain card. They replace stock Bootstrap alerts for API problems and stale-data fallbacks.

## Do's and Don'ts

### Do:
- **Do** use woad (#2E5C8A) only for what can be pressed, plus the home side of a head-to-head and default meter fills.
- **Do** colour alliances only through the series helper (`ally-cN` setting `--ally`), and give a pair two different threads.
- **Do** keep data tables at body size (15px) and rank rows by weight; use tabular figures for every number and time.
- **Do** draw capacities as a fill against the hard limit, with the count and limit in the caption.
- **Do** end every data block with its age, and render missing values as "Not available", never 0.
- **Do** write layout in logical properties and give every directional mask, chevron and animation an RTL twin.
- **Do** keep every target at least 44px tall, and switch off tracking and uppercase under `lang=ar`.
- **Do** remove every stitch-in and draw animation under reduced motion.

### Don't:
- **Don't** use a cream or beige ground; the ground is cool flax linen (#E3E5E0) and warmth comes from the wool.
- **Don't** put shadows on cards or panels; reserve the raised shadow for things that float.
- **Don't** use dashed stitch rules outside woven elements; plain hairlines everywhere else.
- **Don't** use raw weld (#D1A72A) or raw sage for small text; use weld ink and sage ink.
- **Don't** imitate official Kingshot or Century Games branding, and don't drift into a dark-navy-and-gold game-panel look.
- **Don't** change a state colour's meaning between pages.
