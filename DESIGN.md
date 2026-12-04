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
  text-faint: "#968F80"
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
    rounded: "{rounded.lg}"
    height: "44px"
  button-primary-hover:
    backgroundColor: "{colors.gold-bright}"
  button-secondary:
    backgroundColor: "{colors.panel-raised}"
    textColor: "{colors.text}"
    rounded: "{rounded.lg}"
    height: "44px"
  button-small:
    rounded: "{rounded.md}"
    height: "36px"
    target: "44px"
  button-outline:
    backgroundColor: "transparent"
    textColor: "{colors.gold}"
    rounded: "{rounded.lg}"
    height: "44px"
  input:
    backgroundColor: "{colors.bg}"
    textColor: "{colors.text}"
    rounded: "{rounded.md}"
    height: "44px"
  panel:
    backgroundColor: "{colors.panel}"
    rounded: "{rounded.xl}"
    padding: "14px"
  hero-panel:
    backgroundColor: "{colors.panel}"
    rounded: "{rounded.xl}"
    padding: "18px"
  chip:
    backgroundColor: "tint of its tone"
    textColor: "{colors.gold-bright}"
    rounded: "999px"
    padding: "4px 10px"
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
    rounded: "{rounded.lg}"
    padding: "12px 14px"
  page-title:
    typography: "{typography.display}"
  empty-state:
    textColor: "{colors.text}"
    rounded: "{rounded.lg}"
    padding: "32px 16px"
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
- **Text** (`text`, `#F1EBDD`): all running text and headings. **Text Mute** (`text-mute`, `#BDB4A1`): secondary text, table headers, labels. **Text Faint** (`text-faint`, `#968F80`): decorative or tertiary text only, never small body copy. It holds 4.5:1 on the ground, the panel and the raised panel.
- All text pairs on the panel meet WCAG AA (4.5:1 for body, 3:1 for 24px and up).

### Neutral
- **Ground** (`bg`, `#0E0F14`) with a warm glow (`bg-glow`, `#2A1F12`) at the top edge.
- **Panel** (`panel`, `#171922`) for cards, inputs and chips; **Raised Panel** (`panel-raised`, `#1E2130`) for hover and the chronicle band.
- **Line** (`line`, `#2C2E3A`): hairlines, row dividers and the track of every meter. **Gold Line** (`line-gold`, 40% gold): the header and framed-panel edges. **Control Line** (`line-input`, faint text mixed into the panel): the edge of every field, select, check box and the header's language select, so a control holds 3:1 against what it sits on (a hairline would not).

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
- **Caption** (Readex Pro, 400, 0.75rem / 12px; 13px in Arabic): data-status lines, stat labels, the local time under the clock. 12px is the floor in Latin and **13px in Arabic** (joined letters lose detail first): one caption token, `--ks-text-xs`, which is 13px under `lang=ar`; sizes that are a fraction of their parent (small print, form hints, badges) are held at 13px too. Only Latin codes are exempt.
- **Code** (JetBrains Mono, 600, 1.5rem, 0.04em tracking): gift codes and the copy target. Always LTR.

### Named Rules

**The One Size Table Rule.** Data tables are set at body size throughout. Headers are mute at 600, row headers 500, totals 700 over a rule, unavailable values mute at 400. Rank is shown by weight, never by a bigger font.

**The Tabular Numbers Rule.** Every number, time and table uses tabular figures so columns and live timers do not jitter.

**The Arabic Joining Rule.** Under `lang=ar`, every rule that sets letter-spacing is reset (one list at the end of the overrides layer) and labels drop their case. Never track or transform Arabic text; only Latin codes (gift and claim codes) keep their tracking, marked `/* Latin code */` in the source. The mono face has no Arabic, so under `lang=ar` every mono element that can hold an Arabic word (a unit word after a number, a countdown's fallback text, a plan limit, an alliance tag) reads in the body face with tabular figures; only Latin codes stay mono. Reem Kufi stops at 700, so Arabic display text is never set heavier (the browser would fake the weight and smear the joins), and Arabic section titles are 20px where Latin ones are 16px.

## Layout

A single centred column, 1200px max (wider on big monitors: 1520px from 1600, 1800px from 1920), with a 16px gutter on phones that widens to 24px from 768px. The header and any band share that edge.

**Two page widths.** A data page (lists, profiles, boards, the dashboard) uses the content maximum. A reading page (sign-in, account, claim, plans, privacy, status and error pages, the feature gate) sits in a 48rem column (`--ks-reading-max`), centred: the view sets `ViewData[PageWidth.Key] = PageWidth.Reading` and the layout adds `page--reading` to `main`. The advisor mixes the two: its plan and events use the content width (side by side from 1024px) and its long form keeps the 48rem column, with a list of the form's sections beside it from 1280px.

**Breakpoints.** 390px is the phone everything is checked at; 768px widens the gutter and puts page-header actions beside the title; 900px splits the home dashboard; **1024px** moves the five destinations into the header (tablets held sideways get the top nav); 1280px brings back the header's secondary pieces; 1600px and up widen the column.

Below 1024px a fixed 72px tab bar sits at the bottom with the five destinations (Home, Scout, KvK, Events, More), padded for the safe area; the body reserves that space. From 1024px the same five destinations become a top nav inside the 56px header, with Scout, Events and More as popover menus. Between 1024 and 1279px the header keeps one row in both languages by dropping its secondary pieces: the site name (the crest still links home and keeps the name for screen readers), the kingdom's tag and the local-time line. The home dashboard is one column on phones and two columns from 900px. Profile pages split into main plus a side column from 1024px.

Spacing runs on a 4px base: 4, 8, 12, 16, 24. Every interactive target is at least 44px tall; links that draw smaller extend their hit area invisibly.

Wide tables scroll inside their panel with an edge fade while columns are cut off. On phones, roster columns that would be cut fold into a second line under the main value.

### Named Rules

**The Logical Direction Rule.** Write every edge as inline/block start and end. Masks, scroll fades, chevrons and animations each carry an explicit RTL variant. Numbers, codes and split bars stay LTR (`direction: ltr`).

**The Show The Age Rule.** Every data block ends with its data-status line (when it was updated, and an ember stale badge when old). Missing values render as a mute "Not available", never a zero.

## Elevation & Depth

Flat by default, layered by tone. Depth comes from a lighter panel on the near-black ground, with a 1px hairline border. The gold glow at the top of the page is the only ambient light.

### Shadow Vocabulary
- **Raised** (`0 6px 18px` at 45% black): only things that float above the page, such as the More sheet and the popover menus.
- **Focus** (a 2px gold outline with a 2px offset; bright gold on dark): every focusable element.

### Named Rules

**The Panel Not Shadow Rule.** Cards and panels never take a shadow, the gold panel included. Lift comes from tone and the hairline, not from a glow. The edge under a pressable button is a solid face that collapses when pressed, not a shadow.

## Shapes

Gently rounded; the chip is the only pill. `kc-` panels and hero panels use 16px (the older `.panel` 12px); buttons and notices 12px; inputs, selects, small buttons and segmented options 8px; badges, check boxes and skeleton bars 4px; meters 3px. The radius tokens are `--ks-radius-sm` 4, `--ks-radius-md` 8, `--ks-radius` 12 and `--ks-radius-lg` 16. The status swatch (a 10px square with 2px corners) is the system's recurring mark: on chips, notices, admin states and alliance names.

Lines come in two kinds: a 1px hairline separates rows and outlines surfaces, and a 4px gold rule (`--ks-rule`) marks the header edge and the tab bar's top edge.

## Components

Every page builds from one set of components, each with one markup shape, shown in its states in both languages on the owner's style guide (`/admin/style`). Buttons, fields, check boxes and the confirm are tag helpers (they take attributes and wire the accessibility for you); the page header, empty state, notice, fold head, stat, segmented control and skeleton are partials under `Views/Shared/Kc/`; panels, chips and tables are plain markup with `kc-` classes, because a wrapper would add nothing. The new rules live in `wwwroot/css/src/04-components.css` (the components layer); the older `kc-` button, panel, chip, fold and pager rules stay in the pages layer until the pages they are mixed with move over. Every target is at least 44px tall, every focus is a 2px gold ring, and every edge is written in logical properties.

Where a component replaces an older pattern (`kc-table` for `.data-table`, `kc-input` for `.form-control`, `kc-check` for `.form-check`), the old class keeps working until its page moves.

### Page header
The top of every page and the home of its single `h1`. An optional line above the title (a way back up, a live state or a status code), an optional eyebrow (where you are: label style with a gold status swatch), the title (display face, 24px rising to 28px from 768px), an optional lede (mute, 65ch), lines under it (meta, chips, a switch), up to two actions on the end side, and the data-age line on a page that shows game data. A page about one player, alliance or kingdom puts its picture at the start, beside the title. One column on phones; from 768px the actions sit beside the title. A hairline closes it off from the page.

**One rule for heroes:** the page header holds the h1 where the h1 was. A hero that framed the page's title gets the page header as its first child (inside a hero the header drops its hairline; the hero is the frame); a hero that shows content below the title (the KvK pick form, the event calendar) stays below the page header. Every public page follows it; the owner's admin pages keep the admin shell's own head until they move. The chronicle strip, when a page has one, is drawn right after the page header, so its heading never comes before the h1.

`<partial name="Kc/_PageHeader" model='new PageHeaderVm(title) { Above = …, Eyebrow = …, TitleContent = …, Lede = …, Below = …, Media = …, Actions = …, Status = data.DataStatus }' />` (the `IHtmlContent` slots take Razor templates).

### Buttons
- **Shape:** 12px corners, at least 44px tall, weight 700. Tag helper: `<button kc-button="primary|secondary|ghost|danger" kc-size="sm">` (also on `a` and `summary`), writing `kc-btn` and its modifiers.
- **Primary (`kc-btn`, `.btn-primary`):** gold gradient with a 4px deeper gold edge and dark ink text; pressing drops the edge. The one action a screen is about.
- **Secondary (`kc-btn--secondary`):** raised panel, control edge, text colour and a 2px line-coloured edge; the edge turns gold on hover. Cancel, back, export: the quiet companion of a gold button.
- **Ghost (`kc-btn--ghost`):** bright gold text and a gold-line border on transparent, tinting gold on hover. For actions on busy surfaces (a panel head, a notice).
- **Danger (`kc-btn--danger`):** flat madder fill with dark ink that passes AA on it, and a crimson edge. Removal only, and usually behind a confirm.
- **Small (`kc-btn--sm`):** drawn 36px tall at 13px with 8px corners; an invisible reach of 4px above and below keeps the target at 44px.
- **Disabled (`kc-disabled="true"`):** flat raised panel, a dashed edge and muted text at full opacity, no press. A disabled link loses its `href` and says `aria-disabled`.
- **Outline (`.btn-outline-primary`):** the older gold text-and-border button; a disabled one keeps muted text at full opacity (the "coming soon" plan button).

### Field
A label, the control, the error and the hint, in that order. The label is text weight 600; a required control shows the word "Required" in mute beside it (hidden from screen readers, which hear the control's own `required`). Controls (`kc-input`, `kc-select`, textareas) are dark wells on the ground colour with a control edge (`--ks-line-input`, faint text mixed into the panel, 3:1 on the ground and on both panels), 8px corners and 44px tall; focus turns the edge gold with a gold ring and a 25% halo. An error turns the edge enemy and shows a 12px enemy-text line with a small enemy swatch; a disabled control has a dashed edge on the raised panel. The select's chevron is drawn in tokens and moves to the left edge right to left.

`<kc-field label="…" hint="…" error="@errorOrNull"><input name="X" required /></kc-field>`: the control gets an id (from its name when it has none), `aria-describedby` naming the error then the hint, and `aria-invalid="true"` with an error. The error is the page's own message (the admin forms' error codes) or, failing that, the first model-state error for the control's name.

### Check box, radio and switch
One 44px row: a 22px box (or a 44 x 24 switch track) on the start side and the label beside it; the label spans the whole row, so all of it is the target. Checked is gold with a dark ink tick, dot or knob; the switch knob slides to the end side and mirrors right to left. A hint sits under the label and is named by `aria-describedby`. Disabled stays readable: muted text, a dashed raised box. Group radios or check boxes in `fieldset.kc-choices` under a legend.

`<kc-check kind="checkbox|radio|switch" id="…" name="…" value="…" label="…" hint="…" checked="@on" />` (a switch is a check box with `role="switch"`, so it posts like one).

### Segmented control
A short set of exclusive choices (day, week, month) drawn as one row on the ground colour. The chosen option is the current place, so it is gold: a gold tint, gold-line edge and bright gold text. An unavailable option is faint. It is a radio group under a legend, so it works without script and posts like one.

`<partial name="Kc/_Segmented" model='new SegmentedVm(name, legend, options, selected)' />`

### Table
Set at body size throughout (The One Size Table Rule): head cells mute at 600 over a gold-line rule, row headers 500, totals 700 over a text-coloured rule, a missing value in mute words. Numbers end-align in tabular figures (`kc-num`), so they line up on the right in English and on the left in Arabic. The wrap (`kc-table-wrap`, a labelled, focusable region) scrolls inside its own frame, so on a long table the head stays in view (sticky). A sortable column head is `<th kc-sort="num|text">`, which writes the button and two-arrow icon the sort script reads; the active direction strokes gold.

Below 640px every row becomes a card: each cell shows its column name from its `data-label` at the start and its value at the end, the row header is the card's title, and a sortable head becomes a row of sort buttons. Every body cell carries a `data-label`.

### Panels
- **`kc-panel`:** panel fill, a 1px hairline, 16px corners, 14px padding. One panel per form or table; panels never nest.
- **`kc-panel--gold`:** the one thing on a page that matters most: a gold-line edge over a faint gold wash. No shadow (The Panel Not Shadow Rule).
- **Panel head (`kc-panel-head`, `kc-panel-title`):** the panel's title (18px, 600) on the start side and one or two small ghost actions on the end side.
- **Hero (`kc-hero`):** the war-room hero: gold border, gradient, a sheen and embers behind the content, 18px padding.
- The older `.panel` (12px corners, 16px padding) stays until its pages move.

### Stats
A label in 12px mute, the one number (20px rising to 24px from 768px, 700, tabular, LTR) and an optional note; a rising note reads in win, a falling one in enemy text. A missing value reads "Not available" in mute, never 0. Tiles sit in a `dl.kc-stats` grid that fills the row.

`<partial name="Kc/_Stat" model='new StatVm(label, valueOrNull) { Note = …, Trend = StatTrend.Up }' />`

### Chips
- **Style:** a pill, the one fully rounded shape: a 14% tint of the chip's tone, a border in the tone at 45%, 12px weight 600 text in the tone.
- **Tones (`kc-chip--…`):** gold by default (milestone), `win` (win, joined), `info`, `ember` (stale), `enemy` (loss, enemy text on the tint), `mute` (neutral: paused, off).
- `kc-live` (a pulsing dot and tracked gold text) and `kc-code` (a gift code in the mono face, always LTR) sit beside them.

### Notices
A panel-coloured row with a leading 10px tone swatch, 12px corners and text up to 70ch, with an optional small ghost action at its end. Info uses an info tint, warning an ember tint, error an enemy tint, waiting the plain panel. An error notice is an alert (read out at once); the others are status messages. They replace stock alerts for API problems and stale-data fallbacks.

`<partial name="Kc/_Notice" model='new NoticeVm(NoticeTone.Warn, text) { ActionText = …, ActionHref = … }' />`

### Empty state
An empty slot, not an error: a dashed control edge around a quiet 48px icon on the raised panel, one centred line that says what is missing (and, where it helps, what to do), and at most one action, a small secondary button. Icons: list, search, calendar, inbox.

`<partial name="Kc/_EmptyState" model='new EmptyStateVm(text) { Icon = EmptyIcon.Search, ActionText = …, ActionHref = … }' />`

### Confirm
An "are you sure" without script. A `details` whose summary is the button; opening it shows the question above the real action (the content: a form with its own button). A danger confirm asks on the enemy tint; any other on the raised panel with a gold-line edge. Pressing the button again backs out.

`<kc-confirm trigger="…" question="…" variant="danger"><form …>…</form></kc-confirm>`

### Fold
A collapsible panel: native `details.kc-panel.kc-fold`, the head (`Kc/_FoldHead`: title in the display face, an optional count chip, a chevron that turns as it opens and mirrors right to left) and a `kc-fold-body`. A heavy section that starts closed renders a link that reloads the page with it open, instead of its rows.

### Pager
A row summary ("Rows 26–50 of 312") above 44px square page links in the mono face; the current page is dark ink on deep gold. Each list on a page pages by its own parameter and keeps the other query values. `<partial name="_Pager" model='PagerVm.For(page, "param")' />`

### Skeleton
Bars in the line colour where content will be, one soft band sweeping across them by transform (mirrored right to left; it stops under reduced motion). The bars are hidden from screen readers; a status line says "Loading…". `<partial name="Kc/_Skeleton" model="3" />`

### kc- Vocabulary (Kingdom Command pieces)
- **Surfaces:** `kc-hero`, `kc-tiles` and `kc-tile` (category tile grid), `kc-tile-icon` with `--gold`, `--ember`, `--sage`, `--crimson`, `--violet`, `--teal`.
- **Feed:** `kc-feed`, `kc-feed-row` (the whole row is a link), `kc-feed-icon` with `--gold`, `--ember`, `--enemy`, `--info`, `--win`, `kc-feed-title`, `kc-feed-meta`.
- **Numbers:** `kc-count`, `kc-count-label`, `kc-count-value` (countdown tile), `kc-section-title`, `kc-code` (gift code).
- **Split:** `kc-split`, `kc-split-us`, `kc-split-them` (the us-versus-them bar; `direction: ltr`, so us is always the left segment and them the right, in both languages).
- **More sheet:** `kc-more`, `kc-more-sheet`, `kc-more-heading`, `kc-more-list`, `kc-more-link`.
- **Motion:** `kc-rise`, `kc-slide` (feed rows, mirrored in Arabic), `kc-sheen` (across the hero), `kc-ember` in `kc-ember-field` (decorative), `kc-pulse`, `kc-bob`, `kc-glint` (over `kc-btn`), `kc-shimmer` (the skeleton).

### Navigation
- **Header:** 56px near-black ground over a gold hairline; the crest and name at the start edge, the top nav (from 1024px), then on the end side the kingdom chip, the clock (UTC, with local time), the language select and the account button or sign-in link. Chip and clock are outlined in gold line; the language select, a control, in the control line. Spacing runs 12px between groups, 8px between tools.
- **Two navigation landmarks, two names:** the header's is "Main menu" ("القائمة الرئيسية"), the bottom bar's "Tab bar" ("شريط التنقل السفلي").
- **Tab bar (below 1024px):** five equal columns on the panel colour under a gold top rule. The current tab's marker is gold and its label turns bright.
- **Top nav (1024px and up):** the five destinations in mute on one row; the current one in bright gold with a 3px gold underline sitting on the header's hairline; hover and an open menu show a gold-line underline. Scout, Events and More (any tab with several pages) are buttons that open a **popover** (`popover` + `popovertarget`): a raised sheet (panel, gold-line edge, 12px corners, raised shadow) under its button, on the button's start edge in both directions. Escape and a click outside close it and only one is open at a time (the browser does that); Tab leaving it closes it too. The button is a disclosure button: `aria-controls` names its popover and `aria-expanded` follows it (core.js, on `toggle`). CSS anchor positioning places it; where a browser has none, core.js places it; with neither it opens under the header at the end side. The current page's link carries the gold tint and a gold bar on its start edge.
- **Account menu:** the avatar button opens the same kind of popover, hanging from the button's end edge: the name, then Account, Advisor, Admin (owner) and Sign out, each a 44px row.
- **More sheet:** the links of any tab with more than one visible link are grouped under headings, above More's own links, and for a signed-in visitor an "Account menu" group (Advisor, Sign out; Account and Admin are already in More's list). It is also the fallback: every popover link is reachable there, and a browser without popovers keeps the tab bar at every width.
- **Canonical address:** every page names its own address (`<link rel="canonical">`): scheme, host, path and query as the visitor asked for them (after the proxy's forwarded headers). The query stays because it picks what a page shows; tracking tags (`utm_*`, `fbclid`, `gclid`), the culture and the one-time `refreshed` flag are dropped, and the rest is sorted so one page always names one address.

### Chronicle Band
A horizontal band of recent events under the page header (after the h1 in reading order), with a horizontally scrolling row of chips, edge-faded at the end. It keeps its layout in both directions and links each chip to its event.

### Fill Meters
Capacity is drawn as a fill against its hard limit, with the numbers in a caption above. A 14px track in the line colour, 3px corners. The fill is gold by default, ember when high and enemy when full. Fills grow from the start edge over 700ms.

### KvK Split and Head-to-Head
- **Split bar (`kc-split`):** the home share in gold against the opponent in enemy red, a 10px band, LTR in both languages.
- **Head-to-head:** a centred label over a pair of 14px bars growing outward from the middle, home gold, opponent enemy.

## Motion rules

- Motion is decoration. Every animation is off under `prefers-reduced-motion: reduce`, and the content is readable before any animation finishes.
- Rise-in on cards (staggered by `--kc-delay`), slide-in on feed rows (mirrored in Arabic), sheen across the hero, ember particles (3 to 5, decorative), a pulse on live dots, the split bar growing on load, a glint across the primary button, and a press-down on buttons.
- The sheen and the embers are invisible at rest (`opacity: 0`) and only the animation raises them, so with animations off nothing is left on the page as a static band or dot.
- The hero's content sits above the sheen and the embers (`z-index`), so the sheen never paints over text.
- `kc-sheen` is a band 30% of the hero wide that sweeps fully across it and fades in and out, starting and ending outside the hero. It mirrors in Arabic: `[dir="rtl"] .kc-hero` sets `--kc-sheen-dir: -1`, which flips the direction of the keyframes (as `--kc-slide-x` does for `kc-slide`). `kc-glint` mirrors the same way with `--kc-glint-dir`.
- Use transform and opacity only for motion; never animate layout.

## Voice

The site talks like an officer who knows the numbers: short, plain and calm, in both languages. It never sells, never jokes at the player's expense, and never pretends to be the game.

- **Plain and short.** One idea per sentence; the word a player uses in the game (governor, alliance, kingdom, KvK, Bear Hunt), not an engineer's word. A page lede is one or two sentences; a hint is one line.
- **Arabic is written, not translated.** Formal, short Modern Standard Arabic, the same length as the English or shorter; game terms the players use in Latin (KvK, R4, UTC) stay in Latin. Numbers, codes and signed changes are isolated left to right inside Arabic text (`+4.2%` keeps its sign in front).
- **Buttons say what happens.** A verb and its object ("Remove alliance", "Find a player", "Load this section"); the confirm repeats it ("Yes, remove"). Never "OK", "Submit" or "Click here".
- **Show what is true, and how old it is.** Every data block says when it was updated; old data is marked; a missing value is "Not available", never a zero or a guess (Show The Age).
- **Errors say what to do.** Name the field and the fix ("Enter a whole number from 1 to 9999"), not the fault ("Invalid input"). A bad day for the game API is a notice that says what the page shows instead, never a dead end.
- **Empty is not broken.** An empty state says what is missing and, where there is one, the next step ("No one is on your watchlist yet." with "Find a player").
- **Unofficial, always.** Never imitate Century Games or the game's own panels; anything shared outside the site carries "Unofficial fan tool · not affiliated with Century Games". No invented testimonials, usage numbers or player counts.
- **Times in both clocks.** The game runs on UTC: show UTC and the reader's local time.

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
