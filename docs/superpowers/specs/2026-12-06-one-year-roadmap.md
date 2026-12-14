# One-year roadmap: December 2026 to November 2027

> Q1 detailed specs: see the Q1 index, [`2026-12-06-q1-index.md`](2026-12-06-q1-index.md) (nine specs, interfaces, events, global build order).
>
> Design critique fix plan (2026-12-06, score 22/40): [`2026-12-06-design-critique-fix-plan.md`](2026-12-06-design-critique-fix-plan.md). Ten small ship-now PRs (Aurora first, Arabic hotfixes, menu by job, remembered kingdom, saved-copy fallback, alliance page) run ahead of Q1; three more join the Q1 order.

This is the long view. `2026-12-06-feature-overhaul-plan.md` is the first quarter in detail, and this document
is the whole year around it: every idea we have, grouped, sized, and placed in a stage (section 5; stages replaced
the quarter timeline on 2026-12-09).
`docs/advisor-roadmap.md` stays the detailed Advisor plan; its items appear here as E13.

Inputs:
- The overhaul plan's code audit.
- A hands-on look at **mightpulse.com** (our data source, including its API docs) and **kingshotoptimizer.com**
  (the strongest calculator site), both read on 2026-12-06.
- The earlier research: kingshotguide, kingshotmastery, kingshotdata, the bots, and Whiteout, ROK and Last War
  tools.
- The ideas backlog of 2026-11-15.

Sizes: **S** is up to 2 days, **M** up to a week, **L** up to 3 weeks, **XL** is more and gets split into
several PRs. Every idea has an ID so PRs and `decisions.md` can refer to it.

---

## 1. North star

**"The one link an alliance needs."** A member opens one link on their phone, in their language, and gets the
answer: what to do today, how they and their alliance stand, who the enemy is, and what the game will throw at
them next. Officers run the whole alliance from it instead of from Discord, sheets and screenshots.

We aim to be #1 on five fronts:
1. **Intel.** Deepest player, alliance and kingdom insight, with history nobody else keeps.
2. **War.** The best KvK and event command centre.
3. **Alliance ops.** Sign-ups, lineups, attendance, Bear Hunt, rotas: the whole loop.
4. **Personal growth.** One loadout feeds every calculator, simulator and the Advisor.
5. **Reach.** Push without Discord, *and* a Discord/Telegram bot. Arabic first, then more languages.

What stays true while we chase this:
- Honest data, always dated.
- Phone first.
- Everything configurable in admin.
- The core is free.
- An unofficial fan tool.
- No auto-play and nothing against the game's terms.

---

## 2. What the two sites taught us

### mightpulse.com (our own data source)

| They have | We have | Take-away |
|---|---|---|
| Player **Record**: a timeline of every change (power ±, kills ±, location moves, alliance changes, Mystic Trial steps, "heroes/gear changed") | Daily power snapshots in a closed fold | Build a **change feed** per player and alliance from our snapshots, hourly for tracked entities (A3, A4, J3) |
| Player **Event Scores**: KvK prep rank and score, Officer Project, All Out, Strongest Governor, Armament | Nothing | Unused API: `/players/{id}/event-scores` (A8) |
| Shield and Burn status, TC with Truegold tier ("70 (TG8)"), equipped skins | Not shown | Fields we already fetch (A1) and `include=troops` (A2) |
| Every stat shows its **kingdom rank** ("#3 in Kingdom 240") | Separate ranks table | Show the rank inline on every stat (A1) |
| Kingdom **KvK history** (opponent, prep result with both scores, castle result, King, season) | Current matchup only | Store each season; win/loss records (B5) |
| **Momentum**: live KvK prep top-100 across both kingdoms, by day and by kingdom | Totals only | Unused API: `/kvk/ranks` players and alliances by day (B2) |
| **Castle Battle history** and King appointments | Nothing | Kingdom "throne" history (B7) |
| **Transfer** flows: in/out per window, net power, who moved and from where | Nothing | Detect transfers from snapshots (`kid` change) (A12) |
| Live kingdom calendar with Running/Upcoming/Ended | A flat list | The unified schedule (C1) |
| **Live map** with cities, troop camps and resource tiles (paid) | Nothing | Our map from X/Y plus outposts (B8, D14) |
| **Blog**: KvK season and transfer recaps | Nothing | **Auto-generated recaps** (H1) |
| **Outposts API**: 74 outposts with owner, protected/vulnerable state, timer and buff | Unused | Outpost tracker and alerts (B8) |

### kingshotoptimizer.com

| They have | Take-away |
|---|---|
| **My Loadout**: fill in your account once and every tool opens pre-filled | Our **Loadout** spine for all tools and the Advisor (E1) |
| **Scan screenshots** of the backpack to fill resources | Screenshot import for inventory (E3) and Bear Hunt (D9) |
| **Simulators**: Conquest best squad with win chance; Mystic Trials troop split | Simulators are a big draw, though risky without formulas. Later, labelled "experimental" (E14) |
| Optimizers that rank "best upgrade per resource" (hero gear, governor gear, charms) | The Advisor's "next 5 upgrades" (E7, E8, E13) |
| **KvK Navigator**: which tools to use on each prep day | KvK Prep Coach per day (B4) |
| **KvK rankings** with record, win %, rating and time decay for 2,000+ kingdoms | Kingdom KvK ratings (B6) |
| **Transfer planner**: transfer groups, eligible kingdoms, predicted windows | Transfer centre (A13) |
| **Kingdom calendar** predicted about 6 months ahead (solid vs dashed bars) | Predicted schedule (C3) |
| **Kingdom timeline**: hero generations, Truegold, pets, Masters by server age | Kingdom timeline (C4) |
| Hero tier list by role (arena, rally, garrison, bear) and a Masters database | Game database (H4) |
| Guides with videos, linked from each tool | Tool ↔ guide links (H3) |

### Where nobody is strong (our openings)
- Nobody combines live data, owned history *and* alliance operations.
- Nobody gives verdicts or forecasts.
- Nobody does Arabic, or right-to-left text.
- Nobody pushes to the phone without Discord.
- Nobody runs the sign-up → lineup → attendance → results loop.
- Nobody shows the source and date of game-data tables.

---

## 3. Data we are not using yet (free wins)

From the API docs (api.mightpulse.com), none of these is called by our code today (checked with grep on
`MightPulse/`):

| Capability | Cost | Unlocks |
|---|---|---|
| `include=troops`: tier 1–11 and Truegold level per troop type | per player | Troop tier badges, the "who has T11" roster column, lineup by tier, Advisor input |
| `/players/{id}/event-scores` | 1 request | Event history per player and "best event" badges |
| `/kingdoms/{kid}/event-scores` and `/alliances/{aid}/event-scores/...` | 1 request | Event leaderboards, alliance contribution per event, "MVP of Officer Project" |
| `/kingdoms/{kid}/kvk/ranks` (players and alliances, per day, kingdom or pair) | Mighty | Live prep leaderboards, per-member prep contribution, day MVPs, zero-pointers |
| `/kingdoms/{kid}/outposts` (state, timer, owner, buff) | 1 request | Outpost tracker, "vulnerable in 10 min" alerts |
| `previous_season` on KvK | Mighty | Season history |
| `members_full` / `members_base` | 1 request per member, uses up the minute | Full roster refresh, scheduled off-peak |
| `/players?ids=` (50 at a time) | per ID | Cheap watch-group refresh |
| `id_type=uid` | — | Links from event and KvK boards whose rows carry only a `uid` |
| `X-Free-Followup` and `max_age` | — | Quota tuning: a fresh pull costs one request |

Quota guard: plan every new pull in the admin quota planner (J5) before switching it on. The owner keeps
on/off control, and failures go to logs (house rule). The docs mark `online`, `last_active_at` and
`last_login` as stale, so never use them.

---

## 4. Idea bank (every idea, by theme)

Column Q is the quarter each idea was first planned for (Q1 = Dec–Feb, Q2 = Mar–May, Q3 = Jun–Aug, Q4 = Sep–Nov,
"→" = after this year). It is kept as history. Where an idea is built now is set by the stages in section 5.

### A. Intel: players, alliances, kingdoms
| ID | Idea | Size | Q |
|---|---|---|---|
| A1 | Player header verdict, kingdom rank on every stat, shield/burn/office/language badges | M | Q1 |
| A2 | Troop tiers and Truegold badges (`include=troops`) on profiles and rosters | S | Q1 |
| A3 | **Player change feed** ("Record"): power/kills/TC/alliance/location/name events from snapshots | M | Q1 |
| A4 | Alliance change feed: joins, leaves, rank changes, renames, big power swings | M | Q1 |
| A5 | Charts with tabs: power, kills, TC, member count; 7/30/90/365-day ranges | M | Q1 |
| A6 | Percentiles and peers: "top 4% of kingdom", "players like you" | S | Q1 |
| A7 | Growth projections: "passes [TAG] in about 11 days", "reaches TC 30 around …" | S | Q2 |
| A8 | Player event history (event-scores): best ranks, trend per event | M | Q2 |
| A9 | Hero lineup card: top 5 by power, gear completion %, widget levels | M | Q1 |
| A10 | Gear and charm completion score vs the kingdom median | S | Q2 |
| A11 | Name history and "also known as" (renames) | S | Q1 |
| A12 | **Transfer detection**: a player or alliance changed kingdom; in/out per window per kingdom | M | Q2 |
| A13 | **Transfer centre**: windows, transfer groups, eligible kingdoms, power caps, who moved | L | Q3 |
| A14 | Kingdom page: top alliances and players inline, power composition, health verdict | M | Q1 |
| A15 | Kingdom compare (2–4) | M | Q2 |
| A16 | Kingdom list: sort and filter by power, players, age, 7d growth, active; range search | S | Q1 |
| A17 | Leaderboards: all 26 boards with Δ since the last capture, filters, search in board | M | Q1 |
| A18 | Cross-kingdom "global" top lists from stored data (top players or alliances across tracked kingdoms) | M | Q4 |
| A19 | Roster tool: filters, 7d Δ, R-rank, troop tier, quiet badges, compare selected, CSV | M | Q1 |
| A20 | Alliance tabs: Roster, Changes, Quiet, Growth, Events, History | M | Q1 |
| A21 | Alliance "power pyramid": member distribution by power band and TC, vs a rival | S | Q2 |
| A22 | Alliance strength index (top-20 power, active ratio, T11 count): one comparable number | M | Q2 |
| A23 | Compare by name picker: players up to 6, alliances up to 4, with winners highlighted | M | Q1 |
| A24 | **My targets**: per-user tracking with notes, groups and alert thresholds | M | Q1 |
| A25 | Shareable target groups ("KvK S25 enemies") | S | Q2 |
| A26 | Anomaly flags: sudden power drop (troops lost or zeroed), big jump (pack spend) | S | Q2 |
| A27 | "Possible farm account" heuristic, labelled as a guess | S | → |
| A28 | Unified search with filters, recents, live ID lookup, kingdom previews | M | Q1 |
| A29 | Saved searches and filters ("TC 25+ not in an alliance in K240") as recruit lists | S | Q3 |
| A30 | Player "card" export (image) for recruiting or bragging | S | Q2 |

### B. War: KvK, outposts, castle
| ID | Idea | Size | Q |
|---|---|---|---|
| B1 | KvK verdict line and the day-by-day bar with both scores | S | Q1 |
| B2 | **Live prep leaderboards** (`kvk/ranks`): players and alliances, per day, our kingdom or the pair | M | Q1 |
| B3 | **Member prep contribution**: each member's points per day; MVPs; zero-pointers list (officer-only) | M | Q2 |
| B4 | **KvK Prep Coach**: each day's theme, what scores, what to save, a member checklist, linked calculators | M | Q2 |
| B5 | Season history: opponent, prep result and scores, castle result, record, streaks | M | Q2 |
| B6 | Kingdom KvK rating (Elo with time decay), win %, "favourite" on every pairing | M | Q4 |
| B7 | Castle and King history per kingdom (who held the throne, terms) | S | Q4 |
| B8 | **Outpost tracker**: list and map, owner, protected/vulnerable timer, buffs; alert "Lv4 Armory vulnerable in 10m" | M | Q2 |
| B9 | Opponent dossier: top alliances and players with shield status, composition, growth, "who to hit" | M | Q1 |
| B10 | "Who to hit" refresh near the battle window (watch-group burst refresh, quota-planned) | S | Q2 |
| B11 | Battle day board: our tracked enemies, shields dropping, burns (manual refresh with a timer) | M | Q4 |
| B12 | Rally planner: rally leaders, joiners, timings, a copy-to-chat order | M | Q4 |
| B13 | Garrison planner: who garrisons where, by troop tier | M | Q4 |
| B14 | Points-to-win estimator per prep day (experimental) | S | Q2 |
| B15 | Pairings page: deduplicated, with power, rating and favourite | S | Q1 |
| B16 | KvK share cards (matchup, day result, MVPs) | S | Q2 |
| B17 | Post-KvK report, auto-generated: what went well, MVPs, losses (power drops) | M | Q4 |
| B18 | Swordland and Tri-Alliance planners (lanes, rotas) on the sign-ups engine | M | Q4 |
| B19 | Alliance Championship lane planner (60 into 3 lanes; top 20 count) | M | Q2 |
| B20 | Sanctuary battle and minister/appointment scheduler (who holds which buff when) | M | Q4 |

### C. Events and schedule
| ID | Idea | Size | Q |
|---|---|---|---|
| C1 | **Unified schedule**: API events, owner events, hunts and KvK days; Now/Today/Week | M | Q1 |
| C2 | Remind me / add to calendar (.ics) / personal calendar feed | S | Q1 |
| C3 | **Predicted calendar** about 6 months ahead from repeat patterns (solid = confirmed, dashed = predicted) | L | Q2 |
| C4 | **Kingdom timeline**: hero generations, Truegold stages, pet generations, by server age (owner tables) | M | Q2 |
| C5 | Daily reset and "today's events" strip in the header | S | Q1 |
| C6 | Event scoring guide: what scores in Strongest Governor, KoP, Armament, Officer Project (game-data tables) | M | Q2 |
| C7 | **Event overlap planner**: actions that score in several running events at once | M | Q3 |
| C8 | Event leaderboards from event-scores: kingdom and alliance, rank cut-off, our members' places | M | Q3 |
| C9 | Event recap per event: top 10, our alliance's share, personal best | S | Q3 |
| C10 | API event → event type mapping, so sign-ups and hunts create themselves | S | Q1 |
| C11 | Countdown widgets for the home screen (PWA) and an embeddable widget for alliance sites | S | Q3 |

### D. Alliance operations
| ID | Idea | Size | Q |
|---|---|---|---|
| D1 | One-tap sign-up for linked users, prefilled hours, local-time grid | M | Q1 |
| D2 | Waitlist with auto-promotion and a notification | S | Q1 |
| D3 | My sign-ups, account-bound | S | Q1 |
| D4 | Smart lineup builder (availability, troop tier, reliability, captains; weights per event type) | L | Q2 |
| D5 | Phone lineup editor (tap-to-swap, drag, lock, undo) | M | Q2 |
| D6 | Lineup published → each member notified with their slot | S | Q2 |
| D7 | One attendance store; bulk marking; reliability score | M | Q2 |
| D8 | Bear Hunt linked to schedule and sign-ups; "my hunts" | M | Q2 |
| D9 | **Screenshot import** for Bear Hunt damage boards (OCR, confirm before save) | L | Q3 |
| D10 | Officer-only views (unreliable, promotion candidates, zero-pointers) by alliance role | S | Q1 |
| D11 | **Alliance workspace**: an R4/R5 claims an alliance → officer roles, settings, webhooks | L | Q2 |
| D12 | Announcements: pinned, bilingual, pushed, with read receipts (members who opened) | M | Q2 |
| D13 | Duty rota: R4 duties, gift giving, rally leaders; rotation and reminders | M | Q3 |
| D14 | **Alliance map**: members from X/Y, cluster centre, "far from the hive", outposts overlaid | L | Q3 |
| D15 | Territory and placement planner (diamond grid; MIT Traplace idea) | XL | → |
| D16 | Recruitment board: alliances post openings (power, TC, language), players apply via a link | L | Q4 |
| D17 | Member onboarding checklist for new joiners (rules, links, sign-ups) | S | Q3 |
| D18 | Alliance rules and wiki page (bilingual, officer-edited) | M | Q3 |
| D19 | Activity score per member (sign-ups, attendance, prep points, growth) on one officer page | M | Q3 |
| D20 | Inactive-member workflow: quiet → message drafted → kick list (officer notes, never automatic) | S | Q3 |
| D21 | Alliance weekly report, auto-generated (growth, joins and leaves, events, MVPs) and pushed to Discord | M | Q3 |
| D22 | Multi-alliance (academy/farm alliances) under one workspace | M | Q4 |
| D23 | Polls: when to run the hunt, which lane, who leads; one tap to vote | S | Q3 |

### E. Personal progression (Loadout, Advisor, calculators, simulators)
| ID | Idea | Size | Q |
|---|---|---|---|
| E1 | **Loadout**: one account profile (heroes, gear, charms, backpack, speedups, troops); API-prefilled; feeds every tool | L | Q2 |
| E2 | Loadout in the browser without sign-in; sync when signed in; import/export | S | Q2 |
| E3 | **Backpack screenshot scan** (resources, speedups) to fill the Loadout | L | Q3 |
| E4 | Game-data tables in admin (source, checked-on, CSV) | L | Q1–Q2 |
| E5 | Building and Truegold calculator + weekly planner | M | Q2 |
| E6 | Research and War Academy / Advanced Truegold calculator (tree view) | L | Q2 |
| E7 | Hero gear optimizer (XP, Forgehammers, Mythic, Mithril → best upgrades) | L | Q3 |
| E8 | Governor gear and charms optimizer | M | Q3 |
| E9 | Troop training and promotion calculator (time, resources, KvK points) | S | Q2 |
| E10 | Speedup converter and "how far does my backpack go" | S | Q2 |
| E11 | Pet advancement, hero shards and widgets calculators | M | Q3 |
| E12 | VIP, healing batch and pack value calculators | S | Q3 |
| E13 | Advisor rework: progressive questions, week-by-week plan, tickable checklist, "next 5 upgrades" | L | Q2 |
| E14 | Simulators (Conquest squad, Mystic Trials split), labelled "experimental", only with a credible formula source | XL | Q4 |
| E15 | Goal tracker: "TC 30 by March"; progress from snapshots; nudges | M | Q3 |
| E16 | Personal milestones and achievements, private by default ("first T11", "+1B power") | S | Q4 |
| E17 | Account comparison "me vs top 10 of my kingdom" by category, showing where I'm behind | M | Q3 |
| E18 | Multiple accounts per user (main + farms) in one dashboard | M | Q2 |

### F. Gift codes and rewards
| ID | Idea | Size | Q |
|---|---|---|---|
| F1 | One page: my status per code, claim all, copy all, expiry on every code | M | Q1 |
| F2 | One eligibility rule; inline reasons | S | Q1 |
| F3 | Alliance redeem by an officer, with per-member results and retry | M | Q2 |
| F4 | Push and Discord on new codes; "auto-claimed for you" receipts | S | Q1 |
| F5 | Generic source parser (selector/regex) in admin | M | Q2 |
| F6 | Expired archive with search; reward contents per code | S | Q2 |
| F7 | Multi-account redeem (main + farms) | S | Q2 |
| F8 | Community code submissions (owner approves), faster than scraping | S | Q3 |

### G. Reach: notifications and integrations
| ID | Idea | Size | Q |
|---|---|---|---|
| G1 | PWA: install, offline shell, app icon, fast repeat visits | M | Q1 |
| G2 | Web push with per-event toggles and quiet hours | M | Q1 |
| G3 | Discord webhooks per alliance (codes, reminders, lineups, KvK results, reports) | M | Q1 |
| G4 | **Discord bot** (own bot and webhooks side by side, each toggled per server in admin; the bot can post through a webhook): `/player`, `/alliance`, `/kvk`, `/codes`, `/next`, `/signup`, with replies linking to the site | L | Q3 |
| G5 | Telegram bot (same commands; popular with players who avoid Discord) | M | Q3 |
| G6 | Email: magic-link sign-in, email + password sign-in (reset/verify), and a weekly digest | M | Q2 |
| G7 | Share helpers: "copy for chat" everywhere, formatted for WhatsApp/LINE/KakaoTalk | S | Q1 |
| G8 | Public read API **foundation, built but disabled**: versioned read endpoints, API keys issued in admin, per-key rate limits and quotas, attribution field, request logging, and only data we are allowed to share. A master switch in admin is **off by default**, so every request is refused until the owner turns it on | L | Q4 |
| G9 | Calendar subscriptions per alliance | S | Q2 |

### H. Content, database and SEO
| ID | Idea | Size | Q |
|---|---|---|---|
| H1 | **Auto-generated recaps**: KvK season, transfer window, events (from our data); EN+AR | M | Q2 |
| H2 | Kingdom pages as SEO landing pages ("Kingdom 240 stats, KvK record") with share cards | S | Q2 |
| H3 | Guides (bilingual) linked to tools and to each KvK day | M | Q3 |
| H4 | Game database: heroes (role ratings: arena, rally, garrison, bear), Masters, pets, buildings, troops | L | Q3 |
| H5 | Glossary EN↔AR of game terms (players read Arabic) | S | Q2 |
| H6 | Changelog page ("what's new") and in-app "new" dots | S | Q1 |
| H7 | Patch-note tracker: what changed in the game data (owner-entered) | S | Q4 |
| H8 | Sitemap, structured data and fast pages for search | S | Q2 |

### I. Languages and access
| ID | Idea | Size | Q |
|---|---|---|---|
| I1 | Arabic polish: number formats, admin "both languages filled" checks | S | Q1 |
| I2 | **Every language**: any locale can be added in admin; a public **"Help localize in your language"** page where players suggest translations, which go live after admin review | L | Q3–Q4 |
| I3 | Translation dashboard in admin (missing keys per language, coverage %) | M | Q3 |
| I4 | Read-only preview for shared links when sign-in is required | M | Q1 |
| I5 | Accessibility audit pass (WCAG 2.2 AA) | M | Q2 |
| I6 | Low-data mode (no images, smaller pages) for cheap phones | S | Q3 |

### J. Platform and data
| ID | Idea | Size | Q |
|---|---|---|---|
| J1 | Me context and unified schedule model (foundation) | L | Q1 |
| J2 | Insight engine (verdicts, trends, projections, anomalies) | M | Q1 |
| J3 | Hourly snapshots for tracked entities (targets, home alliance), daily for the rest | M | Q2 |
| J4 | Snapshot archive and downsampling (keep a year cheaply) | M | Q2 |
| J5 | **Quota planner** in admin: projected daily calls per feature, before switching anything on | M | Q1 |
| J6 | Background refresh scheduler (off-peak roster pulls, burst before KvK battle) | M | Q2 |
| J7 | Settings sweep: every hardcoded value into admin | M | Q1 |
| J8 | Performance budget, Core Web Vitals dashboard | S | Q2 |
| J9 | Second data source fallback (owner-entered or community) if MightPulse is down | L | → |
| J10 | Data export for users (my data) | S | Q2 |
| J11 | Re-enable the CI test job once v2 is stable (`RUN_TESTS`) | S | Q1 |

### K. Admin and operations
| ID | Idea | Size | Q |
|---|---|---|---|
| K1 | "Needs you" queue on overview | S | Q1 |
| K2 | Admin restructure (game data, notifications, community) | M | Q1 |
| K3 | Split the gift-redeem admin page | S | Q1 |
| K4 | Usage analytics: which features are used, by whom (role, language), funnel per feature | M | Q2 |
| K5 | Feature flags with % rollout and "beta testers" audience | S | Q2 |
| K6 | Delegated admin: alliance officers manage their workspace without owner rights | M | Q2 |
| K7 | Moderation for user content (announcements, recruit posts, code submissions) | S | Q3 |
| K8 | Backup and restore drill twice a year (existing docs) | S | Q2, Q4 |

### L. Sustainability (optional, owner's call)
| ID | Idea | Size | Q |
|---|---|---|---|
| L1 | Supporter tier via **Ko-fi/Patreon** (approved, later): cosmetic badge, higher refresh limits, more targets; any gated feature (e.g. shield status) can be assigned to the tier in admin. The core stays free | M | Q3 |
| L2 | Alliance tier: more webhooks, hourly roster snapshots, bigger history | M | Q4 |
| L3 | Honest plans page, back once L1 exists | S | Q3 |

### M. Trust, safety, privacy
| ID | Idea | Size | Q |
|---|---|---|---|
| M1 | Faster governor verification (rename-code check), screenshot fallback | M | Q1 |
| M2 | Privacy page lists every store; removal receipts and status | S | Q1 |
| M3 | Player opt-out honoured everywhere (search, boards, recaps, bot) | S | Q1 |
| M4 | Sensitive-data gates (shield/burn, location) by feature key | S | Q1 |
| M5 | Abuse controls for bots and webhooks (rate, revoke, audit) | S | Q3 |

That is **150+ ideas**. Not all will ship: the stages below pick the ones that compound, and each stage's exit
check (with the usage counts) decides what to cut.

---

## 5. Stages

This section replaced "Quarter by quarter" on 2026-12-09 (owner decision, logged in `decisions.md`; the reasoning is in
`2026-12-09-roadmap-and-overhaul-review.md`). Building outran the quarters in three days, so the plan now moves in
stages. A stage ends when its exit check is met **on the live site**, however long that takes.

Two rules hold across stages:

- Nothing in stages 2 to 4 starts until stage 0 is accepted and stage 1's exit check is met. Platform work and fixes go
  on at any time.
- Inside a stage, ideas built on snapshots the site already keeps come first; they cost no API quota. An idea that
  needs steady new pulls names its daily cost from the quota planner (J5) before it is built.

**What "done" means.** Merged is not done. An item is done when it is on the live site and switched on, accepted by the
owner on a phone in English and Arabic, counted in the usage counts, in the privacy catalog if it stores anything about
a person, and configurable in admin. The Q1 index tracks this in its "Live and accepted" column.

### Stage 0: "Finish what is visible"
- The 14 Essential Q1 items still unbuilt on 2026-12-09, in this order: S8-e privacy catalog; S9-a Home frame, then
  S9-b briefing cards; S4-d player profile, then S4-e alliance tabs; S7-a schedule page, then S7-b header strip; S4-h
  My targets, then S4-k target alerts; S6-4 web push; then S9-c, S9-d, S4-f, S5-b2.
- The preview's verdict lines (the S1-8 follow-up), so a shared link shows the best line.
- Copy for chat (G7 / S6-8), formatted for WhatsApp and Telegram.

Exit check: the owner opens Home, a player, an alliance, the schedule and a shared-link preview on a phone, in both
languages, and each leads with an answer. A new gift code reaches a phone by push.

### Stage 1: "Prove it ourselves"
*(Changed 2026-12-13, owner decision in `decisions.md`: no outside users until the site has passed load and full
functional testing. The three alliances moved to the start of stage 2.)* Almost nothing new; the site is proven on the
staging copy before anyone else uses it:
- Usage counts per feature, per week, by language and role, with no personal data (the first part of K4).
- A feedback button, "Was this useful?" on verdict lines (N2), the switch-on ledger (N1), and the data source status
  line (N6). The status line never names where the data comes from: it says only that live updates are paused and
  how old the saved copy is.
- A load test on the staging site (which makes no outside calls): a few hundred visitors at once on the busiest pages,
  signed in and signed out, in both languages. The pass marks (errors, response time for pages that read stored data,
  server memory and processor) are set when the test is written and logged in `decisions.md`.
- A full functional test pass on staging: the browser journeys cover every stage 0 page at phone and desktop widths in
  both languages, and a written checklist per feature covers what to click and what to see, including empty and error
  states.
- Fixes for whatever the tests find.
- Platform work: the Oracle account upgrade (P0, the owner), the staging site (P2), MySQL 8.4 (P1), deploy secrets in
  a protected environment (P3), server alarms (P9), the rule that tests share a site (P4), the flaky test list (P5),
  branch clean-up (P6), migration numbers given at merge (P7), the data source's cost in admin (P8), a monthly restore
  drill (K8, done by the staging site's weekly refresh), low-data mode and a performance budget (I6, J8).
  Plans name a migration as `NNNN_slug`; its number is fixed when it merges (P7), so plan text never reserves one.

Exit check: the load test meets its pass marks, the functional pass is all green, and the owner has accepted every
stage 0 feature on the switch-on ledger.

### Stage 2: "Run the alliance"
- First, three alliances besides the owner's use the site for two weeks; the baseline for every number in section 6
  is measured then, and nothing else in this stage is built before they start.
- Alliance workspace (D11, K6), the lineup builder and phone editor (D4–D6), one attendance store (D7), Bear Hunt
  linked (D8), announcements (D12), feature flags (K5).
- What the old Q1 list still has unbuilt by then: sign-ups (D1–D3, D10), gift codes (F1, F2, F4), Discord webhooks
  (G3), .ics feeds (C2), schedule (C1, C5, C10), admin (K1–K3), verification (M1), Arabic polish (I1).
- One chat bot: the one those three alliances use (G5 Telegram or G4 Discord). The other comes in stage 4.
- The alliance invite kit (N4) and one daily briefing push (N5).

Exit check: an officer runs one event from sign-up to results without leaving the site.

### Stage 3: "War desk"
- Member prep contribution (B3), the Prep Coach (B4), season history (B5), the outpost tracker (B8), the who-to-hit
  refresh (B10), points-to-win (B14), Championship lanes (B19).
- Built on stored data, so cheap to run: KvK share cards (B16), recaps as images (H1), transfer detection (A12), event
  history (A8), predicted calendar and kingdom timeline (C3, C4), event scoring guide (C6).

Exit check: every KvK prep day has a coach page, and the quota planner shows the season fits the daily allowance.

### Stage 4: "Personal growth and reach"
The pool below is ranked from the usage counts once the three alliances have had their two weeks, and again at the end of each later stage.
- Personal: the Loadout spine (E1, E2), game data finished (E4) with a "Help fill the tables" page (N7), calculators
  (E5, E6, E9, E10, then E7, E8, E11, E12), the Advisor rework (E13), goal tracker and me-vs-top-10 (E15, E17),
  achievements (E16), multi-account (E18, F7).
- Gift codes: alliance redeem (F3), generic parser (F5), archive (F6), code submissions (F8).
- Reach: the second chat bot, abuse controls (M5), magic-link email (G6), alliance calendars (G9), SEO pages (H2, H8)
  (owner 2026-12-13: the paid Premium API covers showing the data; no written terms needed), glossary (H5), guides (H3), the game database (H4), countdown widgets (C11).
- Alliance extras: weekly report (D21), polls (D23), activity score (D19), inactive workflow (D20), onboarding and
  rules (D17, D18), rota (D13), Bear Hunt screenshot reading (D9), backpack scan (E3), the alliance map (D14).
- Intel and war extras: the transfer centre (A13), event overlap and leaderboards (C7, C8, C9), saved searches (A29),
  projections and compare extras (A7, A10, A15, A21, A22, A25, A26, A30), castle history (B7), the post-KvK report
  (B17), the battle day board (B11), rally and garrison planners (B12, B13), Swordland and Sanctuary planners (B18,
  B20), the patch-note tracker (H7).
- Platform: hourly snapshots and archive (J3, J4, J6), full analytics (K4), accessibility pass (I5), data export
  (J10), moderation (K7).
- Languages: the "Help localize" page and open locales (I2), the translation dashboard (I3), then more languages.
- Sustainability: the supporter tier (L1, L3), if still wanted.
- Owner pick: a "What should we build next?" page (N3) lets signed-in users vote on a short list from this pool.

Exit check: set from the usage counts once the three alliances have had their two weeks.

### Pushed out
Revisit each when its reason no longer holds.

| ID | Idea | Why |
|---|---|---|
| G8 | Public API foundation | On hold (decision 2026-12-09): build it when someone asks |
| D16 | Recruitment board | Brings moderation work (K7) for one maintainer |
| E14 | Simulators | No credible formula source exists |
| B6, A18 | Kingdom ratings, global top lists | Wide data means wide pulls; revisit when the quota allows |
| D22, L2 | Multi-alliance, alliance tier | Wait until workspaces have users |
| D15, J9, A27 | Territory planner, fallback source, year two items | Year two, as before |

---

## 6. How we know it works (targets per stage)

Counted with the usage counts built in stage 1 (privacy-safe, aggregated); the baseline comes from the three alliances' first two weeks at the start of stage 2. The columns
were quarters until 2026-12-09; the numbers are unchanged and now apply at the end of each stage.

| Metric | Stage 1 | Stage 2 | Stage 3 | Stage 4 |
|---|---|---|---|---|
| Weekly active governors (linked) | baseline | ×2 | ×4 | ×6 |
| Alliances with a workspace | — | 10 | 40 | 100 |
| Push subscribers | 200 | 1,000 | 3,000 | 6,000 |
| Discord/Telegram servers with the bot | — | — | 50 | 200 |
| Events run end-to-end on the site | 5 | 40 | 150 | 400 |
| Search → profile success (no dead end) | 90% | 95% | 95% | 97% |
| Pages with a verdict line | all entity pages | + KvK, events | + tools | all |
| Median page load (3G phone) | < 2.5s | < 2s | < 2s | < 2s |

The numbers are targets to steer by, not promises. The baseline is measured in the three alliances' first two weeks (start of stage 2); the "Stage 1" column applies then.

---

## 7. Dependencies and risks

| Risk | Mitigation |
|---|---|
| **API quota.** Every new pull costs requests; `members_full` costs one per member and uses up the minute | J5 quota planner before switch-on; `max_age` and free follow-ups; off-peak scheduler; owner on/off |
| **Mighty-only endpoints** (events, KvK, KvK ranks) depend on keeping the paid tier | Graceful "not available" state, never a fake zero; budget line in admin |
| **Data gaps** (MightPulse notes missing boards; stale activity fields) | Show the source's own notes; never use `online`/`last_active_at`/`last_login` |
| **Game-data tables** licensing | Owner-entered or permission only; source and checked-on shown (backlog rules) |
| **Simulators** without an official formula | Ship only labelled "experimental", or not at all |
| **OCR** accuracy | Always a confirm-before-save step; manual edit |
| **Bots** on Discord/Telegram need hosting and moderation | Run on the same Oracle box; per-server rate limits; revoke and audit (M5) |
| **Scope.** 150 ideas for one maintainer and agents | Stage exit checks on the live site; cut by the usage counts at the end of each stage |
| **The server is reclaimed.** An idle Always Free Oracle server can be taken back after the free trial | An `idle-floor` container keeps memory at about 25%, above the 20% idle line (decision 2026-12-09; Pay As You Go is not possible); nightly backups to R2 are the recovery path |
| **Sign-in wall** hurts sharing and SEO | I4 preview audience; SEO pages public by default (owner switch) |
| **Game terms of service** | No automation of gameplay. Gift-code redeem stays as today: the official endpoint, at a human pace |

---

## 8. Owner decisions (answered 2026-12-06)

The overhaul plan's four answers are in its §9.

1. **Alliance workspaces (D11):** any **verified R4/R5** claims their alliance right away; admin can revoke.
2. **Bots (G4/G5):** support **both** our own Discord/Telegram bots **and** plain webhooks. Each is toggled in admin
   and per server, and they work together (for example, bot commands plus webhook alerts in the same server).
3. **Languages (I2):** **all languages.** Locales are added in admin, and a public "Help localize in your language"
   page collects community translations for admin review.
4. **Supporter tier (L1):** **yes, later, via Ko-fi/Patreon.** Gated features (shield status first) can be
   assigned to the tier in admin.
5. **Public API (G8):** *(changed 2026-12-09: on hold, not built, until someone asks and MightPulse's terms allow
   it; see `decisions.md`.)* **Closed for now, but build the foundation.** Endpoints, keys, rate limits and logging are
   built behind an admin master switch that is **off by default**. Opening it later is a setting, not a project.
   Check MightPulse's terms before switching it on.
6. **Recaps (H1):** **public** as SEO pages, with an admin toggle per recap type.

7. **Answered 2026-12-09** (the roadmap review's eleven questions, logged in `decisions.md`): stages replace quarters;
   stages 2 to 4 wait for stage 0 and two weeks of stage 1; "done" means live and accepted; the owner picks three
   stage-1 alliances; a staging site and MySQL 8.4 in stage 1; the bot the alliances use comes first; G8 on hold;
   ask MightPulse for written terms now; deploy secrets protected and server alarms added; the Oracle account
   kept above Oracle's idle line by a memory holder (Pay As You Go is not possible).

8. **Answered 2026-12-13** (logged in `decisions.md`): stage 1 proves the site ourselves (a load test and a full
   functional pass on staging, then the owner's acceptance) instead of three alliances; the alliances and the usage
   baseline move to the start of stage 2. No written terms from MightPulse (N8 dropped): the paid Premium API covers
   showing the data. Text visitors see never names where the data comes from.

Design detail is decided during build and logged in `decisions.md`, per the standing rule.
