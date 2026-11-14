# Ideas backlog from community tools (2026-11-15)

Research of ~150 public Kingshot repos and tool sites, read-only. Ranked by value to officers and members on phones.
Items marked **→ folded** were added to a pipeline step (see `2026-11-15-pipeline-design.md` §3B); the rest wait
here for the owner. The Fandom wiki could not be read during research, and no tool's numbers were verified.

| # | Idea | Seen at | Data | Size | Status |
|---|---|---|---|---|---|
| 1 | Availability heatmap (UTC hours) and troop-tier / Truegold grid on sign-ups, filter and CSV export | kingshotguide.org/tools/kvk-battle-registry | member-entered | S | **→ folded into step 3** |
| 2 | Attendance and no-show record per event, reliability per member | kingshot-project/Kingshot-Discord-Bot (non-open licence: ideas only) | owner-entered | M | **→ folded into step 3** (marking), trends in step 5 |
| 3 | Game event calendar with live countdowns: daily reset, today's events, next KvK / transfer window | kingshot.net, kingshotmastery.com/tools | owner-entered, repeat rules | S–M | **→ folded into step 3** |
| 4 | Alliance Championship lane planner: 60 players into 3 lanes (top 20 count), win-2-of-3 split, round log | kingshotmastery.com, kingshotguide.com | MightPulse power + owner-entered | M | backlog |
| 5 | Kingdom age and unlock timeline (hero generations, Truegold stages) | kingshot.net, kingshotmastery | MightPulse if available, else owner-entered | S–M | backlog |
| 6 | Transfer planner: recruit list, power caps per window, kingdom comparison | kingshot.net, ks-atlas.com | MightPulse + owner-entered | M | backlog |
| 7 | Bear Trap troop-ratio and joiner-hero helper | blackillzone.github.io/kingshot-companion (MIT, credit Frakinator) | owner-editable values | M | backlog, candidate for step 5 |
| 8 | March / formation allocator, "copy summary for chat" | Daneisra/Kingshot-Vikings-Planner | member-entered | M | backlog |
| 9 | Vikings Vengeance planner: 7-player reinforcement groups, HQ waves 10/20, weekly score archive | Daneisra/Kingshot-Vikings-Planner (no licence), kingshottoolbox.com | owner/member-entered | M–L | backlog (an event type in step 3 + grouping) |
| 10 | Upgrade cost calculators (buildings/Truegold, gear, charms, pets, research, War Academy, training, VIP) | kingshot.net, kingshotmastery, kingshottoolbox, kingshotguide | owner-editable tables | S each, L all | backlog; tables start empty, never copied |
| 11 | Event overlap planner: actions that score in several running events | kingshotmastery.com/tools | owner-entered | S–M | backlog |
| 12 | Healing batch calculator for alliance help | kingshot.net | owner-set coefficients | S | backlog |
| 13 | Pack / shop value calculator | kingshotguide.org, kingshottoolbox.com | owner-entered | S–M | backlog (prices go stale) |
| 14 | "Quiet members" review list with honest wording ("signals, not login times"), needs ≥ 7 days | kingshotguide.org/tools/alliance-activity-tracker | MightPulse via History | S | **→ folded into step 4** |
| 15 | City / territory placement planner (diamond grid) | SangwoonYun/Traplace (MIT) | owner-drawn | L | backlog |

Skipped: chat text art, fishing / Finder's Fortune guides, auto-play bots (game ToS).

## Static game data: rules for any calculator
- Tables start **empty and owner-editable**, filled from in-game screens, Fandom (CC BY-SA if its notice confirms it,
  with attribution) or a source that gives written permission. Each table stores "source" and "checked on" and the
  page shows them (data age is a product principle; other tools don't show it).
- Do not copy kingshot.net, kingshotdata.com, kingshottoolbox (Aistra91-KS/Kingshot_Toolbox) or g2384/Kingshot-Data
  tables: no licence or "all rights reserved". Ask authors first.
- MIT code usable with credit: blackillzone/kingshot-companion, Traplace. nog3/kingshotmap is GPL-3: do not use.
- No official combat formula exists; label any estimate "experimental", or drop it (pipeline §3A).

## Phone UX patterns worth copying
- −/+ steppers and preset buttons instead of typing numbers; Need / Have result cards.
- No account needed, inputs kept on the device; **"copy your edit link"** so a sign-up survives a phone change.
- Daily-reset countdown in the header (UTC).
- "Copy summary for chat" and CSV export on every planner.
- Honest labels ("experimental", "signals, not login times"). Arabic is offered by almost no other tool.
