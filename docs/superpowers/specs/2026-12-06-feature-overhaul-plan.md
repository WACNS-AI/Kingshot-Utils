# Feature overhaul plan: how every feature works (2026-12-06)

The v2 look stays. This plan is about **behaviour**: what each page does, how features connect, and what is
missing to be the best Kingshot tool. It covers every public feature, the admin area, and new features
taken from rival tools. It is the first quarter of the year-long `2026-12-06-one-year-roadmap.md`.

Inputs:
- A code audit of every feature on `origin/main` (0e66c441).
- A look at the live site: every page currently redirects to `/signin`.
- Competitor research: kingshotguide.org/.com, kingshotmastery.com, kingshotdata.com, outof.games,
  the Draeve, Kingshot Helper, kingshot-bot and Bear Trap Reminder bots, Whiteout Frost Command, ROKStats and Last War cpt-hedge.
- The ideas backlog (`2026-11-15-ideas-backlog.md`). This plan folds in its unbuilt items and does not
  replace it.

Each feature gets a verdict: **Keep** (polish only), **Rework** (same idea, new behaviour), **Merge** (folded
into another), **Remove**, or **New**.

---

## 1. Diagnosis: five root problems

1. **The site shows numbers, never answers.** Almost every page is stat tiles plus a table. No page says
   "this alliance is growing 4% a week, faster than yours", "you lost prep day 2", or "12 members have been
   quiet for 9 days". This is what "not attractive" really means: the reader has to do the analysis.
2. **There is no "me".** A signed-in user can link a governor, but sign-ups, Bear Hunt, events, the watchlist
   and KvK never use it. The governor ID is typed again on every sign-up. The watchlist is one global list that
   only the owner can edit (`AdminAuth.HistoryManagerPolicy`), so the Watch button is useless to everyone else.
3. **Nobody is ever told anything.** `EventStartingSoon` and `LineupPublished` are published, but nothing
   handles them (verified: the only handlers are gift-code auto-redeem, settings and removals). There is no
   reminder, alert, push, calendar export or bot. Rival Discord bots win on exactly this.
4. **Sprawl and duplicates.**
   - 8 ways to search: home forms, `/search`, spotlight, Scout tabs, `/players/search`, `/alliances/search`,
     `/alliances/lookup`, `/kingdoms/go`.
   - 6 "what's next" surfaces: war room, Events hub, sign-ups list, Bear Hunt card, game calendar, mood.
   - 2 calendars: the API events and the owner's event types.
   - 2 attendance stores: sign-up attendance and Bear Hunt entries.
   - 2 gift-code eligibility rules: `/me` needs a linked ID, Home's "claim all" needs an approved claim.
   - Hub pages hold nothing but links: Scout and the Events hub.
5. **Officers do everything by hand.** They type Bear Hunt results, mark attendance one member at a time,
   move lineup players with one `<select>`+POST per player, review claim screenshots, and keep the Advisor's
   cost tables up to date in C#.

Also found:
- Rich API data is fetched but never shown: player shield/burn end times, office, language and coordinates;
  kingdom hero/troop/building/research/pet/master power; alliance `members_full`; hero power and quality;
  the KvK previous season.
- Many values are still hardcoded against the "everything configurable" rule (list in §6).
- The page title reads "Kingshot Command", which is neither the old name nor "Kingdom Command".

---

## 2. New structure (navigation)

Five bottom tabs. They are rebuilt around jobs instead of data sources.

| Tab | Holds | Replaces |
|---|---|---|
| **Home**: "My Command" | Personal briefing: my next actions, my alliance pulse, KvK now, codes, alerts | Home + Events hub tiles + parts of Account |
| **Intel** | One search; player, alliance and kingdom pages; compare; rankings; my targets | Scout hub, Players/Alliances/Kingdoms indexes, all search pages, Watchlist |
| **KvK** | Live matchup, opponent dossier, prep-day planner, season history, all pairings | KvK + KvK matchups |
| **Alliance** | My alliance's ops: roster health, sign-ups and lineups, Bear Hunt, attendance, announcements | Sign-ups, Bear Hunt, Quiet members, alliance roster tools |
| **Tools** | Schedule (unified calendar), gift codes, Advisor, calculators, game data | Events, gift codes, Advisor (now visible), Plans (hidden), new calculators |

Account, Privacy, Appearance and Admin move to the avatar menu and the footer. Plans leaves the menu (§4.17).

**Pages removed or merged:** `/scout` (it becomes `/intel`), `/events` hub, `/players/search`,
`/alliances/search`, `/alliances/lookup`, `/kingdoms/go`, `/events/go`, `/history/quiet` (it becomes a roster
tab), `/watchlist` (it becomes "My targets"), and the 3-form unconfigured home. Old URLs get 301s.

---

## 3. Foundations: build these first, every feature uses them

### F1. Personal spine ("Me")
- One `MeContext` per request: signed-in user, linked governor, home kingdom, home alliance, role in the
  alliance (R1–R5 from the roster rank), and preferred language and timezone.
- Every form prefills from it: sign-ups, Bear Hunt "my results", Advisor, compare ("add me").
- **Verification ladder, explained in one place:** Linked (unverified) → Verified (claim approved). The
  account page shows exactly what each step unlocks. One rule for gift codes: a linked ID can register and
  redeem, and a verified ID adds "claim all" and auto-redeem. The Home card and `/me` must agree.
- **Faster verification (Rework claims):** keep the screenshot route, and add an automatic check. The user
  temporarily renames their in-game city or alliance note to a code we show, and the next stored or live read
  confirms it. Screenshots fall back to owner review. The method and the timeout are admin settings.
- Signed-out visitors keep a device-local "me": a governor ID in localStorage, used for prefill only, with a
  "save to account" nudge.

### F2. Notifications layer
One `Notifier` with channels, all owner-switchable and each user opting in:
1. **Web push** (PWA service worker + manifest; installable "Add to Home screen"). This is the core channel,
   because the audience avoids Discord.
2. **Discord webhook per alliance**: the owner or an R4/R5 pastes a webhook URL, and the posts are code drops,
   reminders, lineups and KvK day results.
3. **Telegram bot** (optional, later).
4. **Email digest**, weekly (optional).

Wire these existing and new events to it:
- `GiftCodePublished`
- `EventStartingSoon`
- `LineupPublished`
- Bear Hunt starting
- KvK day ended (won/lost)
- watched target moved more than X%
- claim approved
- auto-redeem result

A "Notifications" page sets per-event toggles and quiet hours in the user's timezone. Also: `.ics` export per
event and a personal calendar feed URL (`/me/calendar.ics`).

### F3. One schedule model
- One `ScheduleItem` source merges four kinds of item: API kingdom events, owner event types and instances,
  Bear Hunts and KvK days. Each item has a kind, start, end, a sign-up link if any, and a live/next/ended state.
- Every "what's next" surface reads from it: the Home briefing, the Schedule page, the War Room and Mood.
- The API events gain a "matches event type" mapping in admin. Example: an API "Bear Hunt" automatically
  creates the sign-up event and the Hunt record.

### F4. Insight engine
- A small library that turns numbers into verdict lines.
- Inputs: snapshots (power, kills, TC, member count) and kingdom/alliance medians.
- Outputs: growth rate per week, percentile in kingdom and in alliance, trend label (surging / growing /
  flat / stalling / dropping), "faster/slower than X", projections ("at this pace passes [TAG] in ~11 days")
  and anomaly flags (a sudden −10% means troops lost or the player moved).
- Every entity page leads with 1–3 verdict lines and sparklines. Raw tables move below.
- Every threshold is an admin setting.

### F5. Unified search
- One endpoint and one page (`/intel`) with type chips: All, Players, Alliances, Kingdoms.
- Filters: kingdom, alliance, power range, TC.
- Recent searches and pinned targets.
- Live suggestions everywhere, through the spotlight.
- A player the site has never stored: if the query is all digits, offer a live ID lookup ("Not in our
  records yet, look up ID 12345678 live").
- Kingdom results show a preview (power rank, players, KvK opponent).

### F6. Game-data tables (admin-editable)
- One admin area, "Game data", for the static tables that calculators and the Advisor need: building costs,
  Truegold, research, troop training, hero gear, charms, pets and KvK day activities.
- Each table stores its source and "checked on", and the page shows both.
- The tables start empty or seeded from the current C# Advisor catalog, which is then deleted from code.
- Import and export as CSV. The licensing rules of the 2026-11-15 backlog still apply.

### F7. Access model fix
- The live site forces sign-in everywhere (`RequireSignIn`), which breaks "phone first, link first". Proposal:
  - Keep sign-in required for personal and live-refresh features.
  - Let **shared links render a read-only preview for signed-out visitors**: profile header, verdict lines
    and share card, with a "Sign in to see the full roster" panel.
  - It is an admin switch per feature key (the audience setting gains "preview").
- Give `FeatureCatalog` keys to the Advisor, calculators, schedule, notifications, the claim card and Intel
  compare, so nothing is ungated.
- Rate limits: key signed-in users by user ID instead of IP, so a whole alliance on one carrier is not
  throttled together.

---

## 4. Feature by feature

### 4.1 Home → "My Command": **Rework**
**Today:** War Room tiles, gift card, "your player", a feed driven by the global watchlist, tool tiles,
kingdom fold, and a find-player box. Unconfigured visitors get three search forms.
**Plan:**
1. **Briefing strip (top):** up to 4 ranked action cards from F3/F1, for example "Bear Hunt in 2h, you're on
   Team B row 3", "2 new codes, claim all", "KvK prep day 3 (Research): we lead by 4%", "Sign-ups close in
   5h". Every card is one tap away from its action.
2. **My player card:** power, 7d/30d trend sparkline, kingdom percentile, alliance rank (#7 of 98), and the
   Advisor's next action.
3. **Alliance pulse:** member count, 7d power change vs the kingdom median, top 3 gainers, quiet count,
   joins and leaves this week. Each item links into the Alliance tab.
4. **KvK now:** score, today's day type, and the verdict line.
5. **Alerts feed:** from *my* targets (F2/§4.6), not the global list, plus "since your last visit".
6. **First-run:** one field ("Your governor ID or name") instead of three forms. It sets me, my alliance and
   my kingdom in one step.
- Signed-out with a home kingdom set: the kingdom briefing plus a "make this yours" prompt.
- Move `MemberCap`, the event take count and the War Room mode thresholds to settings.

### 4.2 Intel (was Scout + search pages): **Rework / Merge**
- `/intel` is the search (F5), with **My targets** (§4.6), **Recent**, and quick chips: My alliance, My
  kingdom, KvK opponent, Opponent's top alliance.
- Delete `/scout`, `/players/search`, `/alliances/search`, `/alliances/lookup` and `/kingdoms/go`. Redirect each.

### 4.3 Player profile: **Rework**
- **Header verdict:** trend label, percentile in the kingdom, rank in the alliance, and "≈ like [player] in
  power" neighbours.
- **New status badges:** **Shield up until 14:20 UTC / no shield**, **Burning**, Office, Language. These come
  from `ShieldEndtime`, `BurnEndtime`, `Office` and `Language`, which are fetched today and never shown.
  The badges are gated by a feature key, because they are sensitive scouting data.
- History opens by default. Charts get tabs: Power, Kills, TC (data already in `player_snapshots`), plus an
  event timeline of alliance moves, renames and kingdom transfers.
- **Heroes:** a lineup view (top 5 by power), hero power and quality shown, and gear folded per hero.
  Add a "gear completion" score.
- Actions row: Track, Compare with me, Compare with…, Share card, Copy summary for chat.
- `/players/removed` stays.

### 4.4 Alliance page: **Rework**
- **Header verdict:** growth vs the kingdom median, power share of the kingdom, active ratio, and
  "Strongest: X; fastest-growing: Y".
- **Roster becomes a tool:** text filter, rank (R1–R5) and TC filters, a sort on any column, a **7d Δ
  column**, and joined/left/quiet badges per row. Add power share bars and a median line.
  Row checkboxes lead to **Compare selected**.
- **Tabs:** Roster · Changes (joins/leaves/renames, 30d) · Quiet (absorbs `/history/quiet`) · Growth
  (gainers/stallers, from the existing `ForAllianceAsync` data) · History.
- Request `members_full` when the plan allows. Its source switch is an admin setting.
- Exports: CSV, and "Copy roster summary for chat".
- Move the hardcoded TC buckets, power bands and member cap to settings.

### 4.5 Kingdom page: **Rework**
- Lead with **Top alliances (5)** and **Top players (10)** inline. Today they are two clicks away.
- **Power composition bar:** hero, troop, building, research, pet and master power from `KingdomDto`
  (unused today).
- **Health verdict:** growth 7d, active 7d/30d, TC pushers and age. These come out of the closed fold.
- "KvK opponent this season" link, and a **Kingdom compare** of up to 4 kingdoms (kingshotguide charges for 4).
- **Boards:** add a Δ-since-last-capture column (from snapshots), filters, and a search within the board.
  `BoardGroups`, `BoardLimit` and the concentration cut-offs become settings.
- `/kingdoms` list: sorting (power, players, age, growth), a name search, and "pairs with" in KvK season.

### 4.6 Watchlist → "My targets": **Rework**
- Per user instead of global. Anyone signed in can Track a player, alliance or kingdom. Each target can
  have a note, a group ("KvK opponent", "recruit", "rival") and an alert threshold.
- Alerts flow to F2 and the Home feed.
- The owner's global list remains as "Featured" (an admin setting) for signed-out home feeds.
- Officers can share a target group as a link with their alliance.

### 4.7 Compare (players and alliances): **Rework**
- Pick by name using the F5 picker. Add chips for me, my alliance, and roster or search "compare selected".
  Raw-ID typing is no longer the main way in.
- Players: up to 6, with winner highlights per row, delta columns, a hero and gear comparison, and trend lines
  overlaid.
- Alliances: a **verdict** ("Even fight / [A] favoured, by power and active members"), kills, active members,
  top-20 power (the number that counts in Championship), TC spread and growth. Shareable card.

### 4.8 KvK: **Rework**
- **Verdict line:** "Prep: we lead 3–1 · today is Research day · need +2.1M points to win today" (estimate,
  marked "experimental" when it uses formulas).
- **Opponent dossier:** their top alliances, top players with shield status, power composition, 30d growth
  vs ours, and a "who to hit" list (strong targets *without* shields, from §4.3 data, gated).
- **Prep-day planner:** each day's type, what scores (from F6 tables), and the member checklist. This feeds
  the Advisor.
- **Season history:** fetch `PreviousSeason`, then keep our own record of past results per kingdom.
- **Pairings:** de-duplicate the pairs (today each pair is listed twice), and add power and rank per side plus
  an "expected favourite".
- Matchup share card. Make the 300 s live refresh and the head-to-head metric list admin settings.

### 4.9 Schedule (replaces Events hub + `/events/{kid}` + game calendar): **Rework / Merge**
- One page built on F3: **Now / Today / This week**, live countdowns in local time and UTC, and filter chips
  (KvK, Bear, Alliance, Kingdom events, Mine).
- Each item gets "Remind me" (F2), "Add to calendar" (.ics), and "Sign up" when it has one.
- Admin maps API event names to event types (F3), so recurring events need no hand-building.
- Delete the Events hub tile page and the separate API list page.

### 4.10 Sign-ups and lineups: **Rework**
- **One-tap sign-up for linked users:** "I'm in", with the hours prefilled from last time. The governor ID
  is typed only by people who aren't linked.
- **Availability:** pick from preset ranges ("Evening 18–23 my time") and a grid in local time with UTC shown
  underneath, grouped in 4×6. Not 24 bare UTC boxes.
- **Waitlist** when full, with automatic promotion on withdraw and a notification.
- **"My sign-ups"** across all events (account-bound, so a cleared cookie no longer loses edit rights).
- **Smarter lineup builder:** weigh availability for the event hour, troop type and tier per row,
  reliability (no-show history), and captains. Every weight is an admin setting per event type. Show why
  each player was placed.
- **Lineup editor for phones:** drag-and-drop or tap-to-swap with no page reload, and a "lock" per slot.
- On publish: notify every member with their slot (F2), and show "You're in Team B, row 3" on their sign-up
  page and on Home.
- **Attendance:** bulk-mark from the lineup ("everyone present except…"), or import from the Bear Hunt
  result. One attendance store (§4.11).
- Admin texts in both languages: warn when one language is empty.

### 4.11 Bear Hunt: **Rework**
- Link each Hunt to its schedule item and sign-up event (F3). Attendance is then a single store shared with
  sign-ups.
- **Results input:** keep the CSV/XLSX import, and add **screenshot OCR import** of the in-game damage
  ranking. ROK tools do this; the Unity/RokTracker style is a strong differentiator. The owner confirms the
  parsed rows before saving. Plus a fast phone entry grid.
- **"My hunts"** for each member: my damage trend, my rank in the alliance, and my attendance.
- **Privacy:** "Unreliable" and "Promotion candidates" move to an officer-only view (R4/R5 or the owner).
  Today they name players publicly.
- Better promotion rule: the rolling median over the last N hunts vs the row threshold, with N and the
  thresholds configurable.
- **Rally helper (New):** troop ratio and joiner-hero helper (backlog #7, MIT source available with credit),
  with numbers from F6 tables.

### 4.12 Gift codes: **Rework / Merge**
- **One page.** The public list shows per-code *my* status when the visitor is linked: claimed / pending /
  failed, plus "Claim all" and "Copy all". `/gift-codes/me` merges into it; its registration becomes a panel.
- One eligibility rule (F1). Explain inline why a button is disabled.
- **Alliance redeem (New):** an R4/R5 runs a claim for every registered member of the alliance and gets a
  per-member result table with a retry for failures. This matches kingshot-bot and Orbio.
- Notifications on new codes (F2). Show "expires in 3h" on every code, and "claimed by N members here".
- **Configurable parsers:** a generic "CSS selector / regex" source type in admin, so a new site needs no
  code.
- Expired archive with search.

### 4.13 Advisor: **Rework**
- Make it visible: in the Tools tab, a Home card ("your next upgrade"), and a teaser for signed-out visitors.
  Give it a feature key.
- Move every cost table to F6 and delete `AdvisorUpgradeCatalog.cs`.
- **Progressive input:** start from what the API knows (TC, heroes, gear). Ask only the 3–5 questions the
  current goal needs, with steppers and presets, never a 160-field form.
- **Output** is a week-by-week plan and checklist the user can tick, plus "Next 5 upgrades" ranked by
  value. Both patterns come from kingshotmastery and kingshotguide.
- KvK prep tie-in: "save these speedups for day 2".
- Officer view: alliance readiness ("18 members ready for T11"), opt-in per member.

### 4.14 Calculators (**New**, Tools tab)
These run on F6 tables, with no sign-in needed and results kept on the device.
- First set, ranked by demand: **Truegold / War Academy weekly planner**, building upgrade, troop training
  and promotion, hero gear (12-piece), governor gear and charms, speedup converter, KvK event-points
  calculator, healing.
- Each calculator gets −/+ steppers, Need/Have cards and "Copy summary". Each links to the related guide or
  Advisor step.

### 4.15 Alliance tab extras (**New**)
- **Alliance Championship lane planner:** 60 players into 3 lanes, where the top 20 count (backlog #4), with
  power from the roster.
- **Swordland / Castle / Vikings schedulers:** rotas built on the sign-ups engine, as new event types.
- **R4 duty rota and announcements:** pinned notices in both languages, pushed via F2.
- **Transfer scout:** recruit list from rankings by power band and kingdom, with notes (backlog #6).

### 4.16 Map (**New**, later)
- Members plotted from player X/Y (already fetched): an alliance cluster view and "who is far from the hive".
- A territory planner comes later (Traplace MIT); it is large.

### 4.17 Plans: **Remove from the menu**
- Hide the page until there is a real way to get a plan. Assignment by the owner stays in admin.
- Later, a "Request upgrade" form can bring the page back.

### 4.18 Account: **Rework**
- A checklist at the top: Link player → Verify → Turn on notifications → Register for codes.
- Sections become sub-pages: Profile, Verification, Notifications, Connected logins, Privacy & data.
- Add an email magic-link sign-in, because the audience avoids Discord, and some players avoid Google too.

### 4.19 Theming / Mood: **Keep + small rework**
- Mood keeps tinting, and also shows a tiny "why" chip in the header ("KvK battle day", "New code"). Tapping
  the chip opens the item.
- Compute mood from *my* kingdom when known.

### 4.20 Share cards: **Rework**
- New cards: KvK matchup, alliance vs alliance, kingdom, and the "my week" summary.
- Richer stats: verdict line, trend and rank.
- Fall back to a live read, not the default image, when the entity is not in the index.

### 4.21 Refresh: **Keep + clarify**
- Show "Data from 42 min ago · Refresh (3 left this hour)".
- Officer bulk action: "Refresh my alliance roster" (quota-aware, queued).

### 4.22 Privacy / site pages: **Keep + fixes**
- Removal requests get a status link and a receipt.
- The privacy page lists everything stored: sign-up data, redeem registrations, notification tokens and
  webhooks.
- Rename the page title to "Kingdom Command" everywhere. The stored site name is an admin setting.

---

## 5. Admin restructure

Admin has 30 tabs today. The rework adds the new features' screens and keeps the menu shallow:
- **Overview:** add a "needs you" queue (claims to review, removals, failed redeems, unmapped API events,
  empty translations).
- **Community:** Events & types, Schedule mapping (F3), Bear Hunt, Lineup weights, Announcements.
- **Gift codes:** codes, sources (generic parser), redeem (split the 761-line page into Queue, Proxies, Exits
  and Limits sub-pages).
- **Members:** users, claims (with auto-verify results), access/feature keys (with "preview" audience), plans,
  providers, removals.
- **Game data (New, F6):** tables, import/export, source and checked-on.
- **Notifications (New, F2):** channels on/off, VAPID keys, Discord webhooks per alliance, templates in
  EN/AR, send log.
- **Data sources / Site & security:** unchanged, plus the new settings from §6.
- Wire the alliance accents page and the style guide into the menu. Neither has a menu entry today.

---

## 6. Hardcoded values to move to settings

- Home: `MemberCap=100`, upcoming event take of 5, War Room mode logic.
- Alliances: TC buckets ≤20/21–24/25–29/30+, 10 power bands, `ColourIndex` 1..7.
- Kingdoms: `BoardLimit=100`, `BoardGroups`, concentration cut-offs 1/10/20.
- History: `TrendDays=90`, `RosterDays=30`, `RankingSize=5`, `Windows=[7,30]`.
- KvK: `LiveSeconds=300`, the head-to-head metric list, the prep-day count.
- Events: calendar `MaxItems=30`, the sign-up horizon of 60 days, the calendar clamp 1–60, `TroopTypes`, the
  24-hour grid.
- Advisor: every cost table, KvK day activities, tier ranges (moves to F6).
- Gift codes: parser kinds (generic parser).
- Scout: the fixed `personal_power` board.

---

## 7. Delivery: batches of stacked PRs (one PR per feature)

| Batch | PRs | Why first |
|---|---|---|
| **A. Foundations** | F1 Me context + one eligibility rule · F3 schedule model · F4 insight engine · F5 unified search · §6 settings sweep · F7 preview audience + per-user rate keys | Everything below depends on these |
| **B. Navigation** | New 5 tabs, redirects, removals (Scout, Events hub, search pages, Plans in menu) | Cheap, visible, unblocks the new homes |
| **C. Intel** | Player profile · Alliance page + roster tool · Kingdom page · My targets · Compare | Core purpose, data is already there |
| **D. KvK** | Verdict + opponent dossier + shield status · pairings fix · season history · share card | Peak-usage feature |
| **E. Notifications** | PWA + web push · Discord webhooks · .ics/feeds · handlers for all events | Biggest gap vs bots |
| **F. Alliance ops** | Sign-up one-tap + waitlist + my sign-ups · lineup builder + phone editor · single attendance · Bear Hunt rework + OCR import · officer-only views | Kills manual officer work |
| **G. Gift codes** | One page · alliance redeem · generic parser · archive | Highest-traffic member feature |
| **H. Tools** | F6 game-data admin · Advisor rework · calculators (Truegold first) | Long-tail traffic, SEO |
| **I. Home** | "My Command" briefing (needs A, C, E, F) | Lands once its parts exist |
| **J. Extras** | Championship lanes, rotas, announcements, transfer scout, map, email sign-in, auto-verify claims | Differentiators |

Following the house rules: subagents build per the model split, each PR runs the Codex review loop, and the
owner merges.

---

## 8. Why this makes us #1

| We'd be the only tool that… | Rivals today |
|---|---|
| Combines live data, our own history, and alliance ops in one web app | kingshotguide: calculators + boards; bots: ops only |
| Gives verdicts and trends instead of tables | Nobody |
| Shows shield/burn status and a "who to hit" list in the KvK dossier | Nobody seen |
| Pushes reminders without Discord (web push), and *also* posts to Discord | Bots: Discord only |
| Runs sign-ups → smart lineup → attendance → Bear Hunt results as one loop | Pieces scattered across bots and sheets |
| Offers full Arabic RTL | Nobody |
| Shows the source and date of every game-data table | Nobody |

---

## 9. Owner decisions (answered 2026-12-06)

1. **Sign-in wall:** keep `RequireSignIn`, and add the read-only **preview** for shared links (F7).
2. **Shield/burn status:** visibility is a **configurable access level** per feature key, set in admin like every
   other gated feature (M4). It must be able to sit behind a future **subscription tier** (L1). Until a tier
   exists, admin picks the audience (all signed in / verified / officers).
3. **Screenshot OCR:** **yes, server-side.** Screenshots are read on our server and deleted after reading. The
   retention time is set in admin.
4. **Email sign-in:** add **both** a passwordless magic link **and** email + password (hashed with reset and
   verify flows). The email provider, its key and the sender identity are set in admin, never committed.

Detail design calls (sizes, wording, thresholds) are made during build and logged in `decisions.md`.
