# Q1 S4: Intel pages, change feeds, charts, targets and compare (2026-12-06)

**Status:** Draft for review
**Roadmap IDs:** A1, A2, A3, A4, A5, A6, A9, A11, A14, A16, A17, A19, A20, A23, A24 (My targets).
**Overhaul-plan sections:** §4.3 (player profile), §4.4 (alliance page), §4.5 (kingdom page), §4.6 (My targets), §4.7 (compare), §4.2 (what Intel links to), §6 (hardcoded values of Alliances, Kingdoms, History), §3 F4 (verdict lines are shown here).
**Depends on:**
- `2026-12-06-q1-s1-me-and-access-design.md`: `IMeAccessor` / `MeContext`, `IAccessService` and the audience grammar, `[Previewable]` and `PreviewContent`, `ISensitiveData` / `SensitiveGrants` / `ShieldState`, `IPlayerPrivacy`, `[ListsPlayers]`, feature keys `player.shield-burn`, `alliance.shield-burn`, `kingdom.view`, `intel.targets`, `alliance.officer-views` (the key table in S1 §6.3 also lists this spec's own keys), events `PlayerOptedOut`, `PlayerOptOutReverted`.
- `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: `IInsightEngine` (`PlayerAsync`, `AllianceAsync`, `KingdomAsync`, `Compare`), `ISettings` and the settings catalog, `IQuotaConsumer`, `IGameData`, feature keys `insights.*`.
- `2026-12-06-q1-s3-navigation-search-changelog-design.md`: routes `/intel`, `/intel/compare` (shell page), `/intel/suggest`, `Intel/_RowActions`, the pending redirect rows `/watchlist` and `/history/quiet`, `UnifiedSearch`.
- `2026-12-06-q1-s5-kvk-design.md`: `IKvkOpponent` (kingdom page link), `StoredResourceStore.GetManyAsync`.
- `2026-12-06-q1-s6-reach-notifications-design.md`: the copy-for-chat partial `K/_CopyForChat` (model `ChatShareRef(Kind, Key)`) and `IChatShareSource` (S6 §6.11), and S6's handler `NotifyOnTargetAlertRaised` for this spec's `TargetAlertRaised`.

> **Changed by the design critique fix plan** (`2026-12-06-design-critique-fix-plan.md`): (1) the player profile's hero lineup draws portraits and gear with the plan's `K/_GameArt` (DC-9; 64 px portraits, 32 px gear, monogram fallback, never an empty square), so **S4-d depends on DC-9**; power is shown once (§4.5 item 4 is the only power tile) and an all-"Not available" gear column collapses to one line. (2) The alliance page keeps DC-10's layout (one hero with flag, real `h1`, scoreboard row of power, members and 7-day change; roster directly under it; all members shown up to `alliance.roster_show_all_max`, default 150, with `alliance.roster_page_size` used only above it), adds the **pulse strip** (movers, stalling, growth) above the tabs, and carries the roster's `sort` and `dir` into the CSV, copy-summary and share links, so **S4-e depends on DC-10**. (3) The kingdom page shows the top-10 concentration as `K/_Ring` and the town-centre **division strip** (`K/_DivisionStrip`, created by S5-c; divisions from `alliance.tc_bucket_bounds`). (4) New PR **S4-l "New this week"** (fix plan §3.8). (5) The Intel page and tab are labelled **Scout** (S3, fix plan N4). Details: fix plan §3.3, §3.6 to §3.8 and §5.

**Used by:** S3 (`IMyTargets` for pinned targets, row actions, compare picker), S2 (`ITargetStats` for `QuotaFacts.TargetsTotal`), S6 (alert handler), S9 Home (alerts feed through `IMyTargets.AlertsAsync`, the `TargetAlert` record and `Intel/_ChangeRow`), S5 (the same board and composition partials).

---

## 1. Goal and success checks

When this ships a visitor can:

1. Open a **player**, read one to three verdict lines, see their kingdom rank beside each stat, see troop tier and Truegold badges, and, if the owner allows it, a shield / burn badge with "data as of".
2. See a **change feed** for a player (power moves, TC up, renames, alliance and kingdom moves) and for an alliance (joins, leaves, promotions, renames, power swings), built from our own snapshots.
3. Read **charts** with metric tabs and 7 / 30 / 90 / 365 day ranges on player, alliance and kingdom pages.
4. Use the **alliance page as a tool**: filter, sort, 7-day change column, troop tier, quiet and joined badges, select members to compare, export CSV, copy a summary. Five tabs: Roster, Changes, Quiet, Growth, History.
5. See **top alliances, top players, power composition and a health verdict** on the kingdom page, and **sort and filter the kingdom list**.
6. Open any leaderboard and see **what moved since the last capture**, search inside it, and filter it.
7. **Track** any player, alliance or kingdom (signed in) with a note, a group and alert settings, and get alerts on Home and through S6.
8. **Compare** up to 6 players or 4 alliances picked by name, with winners highlighted, trend lines overlaid and a verdict.

Success checks (measurable):
- Every entity page leads with verdict lines when `insights.verdicts` allows it (roadmap Q1 exit check).
- A player page makes no more MightPulse calls than today (the troop include is added to calls already made).
- A signed-out visitor on a shared player, alliance or kingdom link sees the preview from S1 with S4's content (section 4.9).
- An opted-out player is absent from every list in this spec (section 9).
- The roster tool filters and sorts a 100-member alliance in under 200 ms server time on the test database.

**Non-goals (decisions):** kingdom compare (A15, Q2); transfer centre and windows (A12/A13); event history tab on alliances (A8/C8 need event scores, Q2, so the tab registry leaves the slot out); hourly snapshots (J3, Q2); shield and burn alerts (they need hourly data; B10/J3); projections beyond what S2 returns (A7); share cards (S-owner of ShareCards).

---

## 2. Decisions made here (the owner delegated detail design)

| # | Decision |
|---|---|
| D1 | The change feed is stored (`change_events`), not computed on read, because alerts need stable ids to avoid double notifications. A job detects from snapshots with a watermark; it is idempotent. |
| D2 | Location moves are detected through a one-way hash of X/Y (`loc_hash`), never by storing coordinates in history. The event says "moved city" with no place, and is shown only to those allowed `player.location`. |
| D3 | Shield and burn are never stored in history and never in the feed. They are read from the latest stored player copy at view time, behind S1's keys, with "data as of". |
| D4 | The alliance roster tool is server-side (GET form, links). A small script submits the form after a pause and swaps the table. Without scripts it still works. |
| D5 | Troop counts are not shown. Only tier (1 to the game maximum) and Truegold level per type, as badges. |
| D6 | My targets are per user. The old global watchlist stays as **Featured** (owner only) and feeds signed-out Home. Both are snapshotted by the same job. |
| D7 | Board history is kept only for a capped set of kingdoms (home, targets, and the KvK opponent), because 26 boards of 100 rows per kingdom per day adds up. |
| D8 | A rank shown beside a stat comes from the player's own `ranks` block (already in the call). No extra call. |
| D9 | "Gear completion" is the share of a hero's gear slots at or above a setting (`profile.gear_full_enhancement`). Computed from fields already fetched. |
| D10 | Kingdom power composition is the share of the six parts' own sum, because the API does not say the parts add up to total power. The caption shows the parts' sum next to total power. |
| D11 | Every number below that looks like a rule is an admin setting (section 8). |

---

## 3. Current state

| Area | Files | What is wrong |
|---|---|---|
| Player profile | `Features/Players/Controllers/PlayersController.cs` (`Profile`), `PlayerService.cs`, `PlayerViewModels.cs`, `Views/Players/Profile.cshtml`, `_HeroCard.cshtml` | Stat tiles, a ranks table, gear and heroes in closed folds, history in a closed fold that loads only with `?open=history` (`Scout/_HistoryFold.cshtml`). No verdict, no trend, no percentile. `ShieldEndtime`, `BurnEndtime`, `Office`, `Language` (in `PlayerBaseDto`) and hero `Power`, `Quality` (in `HeroDto`) are fetched and never shown. Only location is gated, by hand. |
| Player history | `Features/History/HistoryService.cs` (`ForPlayerAsync`, constants `TrendDays = 90`), `Views/Shared/Components/History/*` | One power line of 100 by 32 units, name and alliance moves as lists. No kills, TC, ranges or events. `TrendDays`, `RosterDays`, `RankingSize`, `Windows` are constants. |
| Snapshots | `Data/Migrations/0025_history.sql`, `History/SnapshotRecorder.cs` | `player_snapshots(uid, day, governor_id, nick_name, kid, alliance_aid, alliance_tag, power, kills, tc_level, data_utc)`. No alliance rank, no location hash. `kingdom_snapshots(kid, day, power, player_count, alliance_count)`: no age, activity or growth. List pages (`kingdoms:{page}:{size}` copies) are not recorded. |
| Alliance page | `Alliances/Controllers/AlliancesController.cs` (`Details`), `AllianceService.cs`, `RosterPaging.cs`, `AllianceCompare.cs`, `Views/Alliances/Details.cshtml` | Roster sort and pager only: no filter, no change column, no troop tier, no compare selection, no export. Quiet members live on `/history/quiet`. TC buckets (`<=20, 21-24, 25-29, 30+`) and `PowerBandCount = 10` are constants. The roster is loaded as `include=info,roster` (light rows). |
| Kingdom page | `Kingdoms/Controllers/KingdomsController.cs`, `KingdomService.cs`, `BoardGroups.cs`, `Views/Kingdoms/Details.cshtml` | Top alliances and players are two clicks away. `KingdomDto` composition (`HeroPower`, `TroopPower`, `BuildingPower`, `ResearchPower`, `PetPower`, `MasterPower`) and `Active7d`, `Active30d`, `TcPushers7d`, `AgeDays`, `PowerGain7d` are fetched but the page shows only a few. `BoardLimit = 100`, `BoardGroups.All`, concentration cut-offs 1/10/20 are constants. |
| Kingdom list | `KingdomsController.Index`, `KingdomService.ListAsync` | One API page at a time in the API's order. No sort, no filter, no name search, and a separate "go to kingdom" form (`/kingdoms/go`, removed by S3). |
| Boards | `KingdomsController.Board`, `Views/Kingdoms/Leaderboard.cshtml`, `MightPulse/LeaderboardCatalog.cs` | A live read of 100 rows with a pager. No history, so no change column; no search. |
| Compare | `PlayersController.Compare` (up to 50 ids typed by hand, `PlayerService.CompareAsync` with `Base | Ranks`), `AlliancesController.Compare` (two sides typed as `kid:TAG`), `AllianceCompare.cs` | Raw-ID entry, no winners, no deltas, no trend, no verdict. |
| Watchlist | `History/WatchlistStore.cs` (`watchlist`: one global list), `WatchlistController`, `WatchButtonViewComponent` (owner only, `AdminAuth.HistoryManagerPolicy`), `Home/HomeFeedService.cs` | The Watch button is invisible to everyone but the owner. Alliances and players only (no kingdoms); no note, group or alert. |
| Troops | `MightPulse/Includes.cs` (`PlayerIncludes`: Base, Heroes, Ranks, GovGear), `ResilientMightPulseClient` (stored copies use `PlayerIncludes.All`) | `include=troops` is never requested. |
| Members full | `IMightPulseClient.GetAllianceMembersAsync`, `Crawler/CrawlerJob.cs` (uses it when `CrawlerPlayerDetails` and `CrawlerAllianceMembersFull`) | Works for the crawler only; no page shows what it stores (shield, heroes, troops). |

---

## 4. Design: pages and components

All user text goes through `L[...]` with English and Arabic keys added in the same PR. Layout uses logical CSS properties only. Numbers and tags are isolated (`dir="ltr"`, `bdi`). The house components are reused: `K/_PageHeader`, `K/_Stat`, `K/_Fold`, `K/_Notice`, `K/_Empty`, `K/_Tabs`, `K/_Sheet`, `k-table`, `k-sort-header`, `K/_Pager`, `K/_DataStatus`, `K/_ApiProblem`.

### 4.1 Shared components (new)

| Component | Purpose |
|---|---|
| `K/_VerdictLines` | Takes `IReadOnlyList<Verdict>` (S2). Renders up to `insights.max_verdicts` lines, each with a severity dot (Good, Neutral, Warn, Bad) and text built from the verdict's resource key and typed args. Hidden when the key `insights.verdicts` (S2) is not allowed or `Status` is `NoData`. States: `Thin` shows the one line "Not enough history yet ({days} days stored)". |
| `Intel/_StatTile` | `K/_Stat` plus a rank chip "#12 in K240" and an optional Δ chip. Rank chip is a link to the board when the slug is known. |
| `Intel/_Chart` | The chart (4.2). |
| `Intel/_ChangeFeed` | A timeline list of `change_events` (4.3), drawn as a list of `Intel/_ChangeRow`. |
| `Intel/_ChangeRow` | One row of the feed, reusable on its own (S9 Home's alert rows): model `ChangeRowVm(ChangeEventVm? Change, TargetAlert? Alert, bool LinkNames, bool ShowDay)`; draws the icon tile by tone, the `Change.*` sentence, linked names, tags and numbers `dir="ltr"` and the time at the inline end. Markup is the shared timeline component `.k-feed__row[data-tone]` (`wwwroot/css/v2/app/37-feed.css`, layer `k-components`), the same classes S9 uses. Created by whichever of S4-d (`_ChangeFeed`) or S4-k (alerts panel) lands first; S9-d only adds `.k-feed__since`. |
| `Intel/_TroopBadges` | Per type "Inf T11 · TG3" chips (4.4). |
| `Intel/_ShieldBadge` | Shield / burn chip with "as of" (4.5). |
| `Intel/_TrackButton` | Track / Tracking menu on player, alliance and kingdom pages (4.7). Replaces `WatchButton`. |
| `Intel/_RowActions` | The slot S3 reserved at the end of search result rows: Track and Compare icons (4.7). |
| `Intel/_ComparePicker` | Name picker with chips (4.8). |

### 4.2 Chart component (A5)

Server-drawn SVG, no chart library. One component for player, alliance, kingdom and compare.

- Size: viewBox 320 by 140 (design constant, like `TrendPath`), responsive width. Y axis shows min and max in compact numbers; X axis shows first, middle and last date.
- Metric tabs (links, `role="tablist"`): player Power, Kills, TC; alliance Power, Members; kingdom Power, Players. A tab with fewer than `insights.min_points` usable points is disabled with a tooltip "Not enough history yet".
- Range chips: values from `chart.ranges_days` (default `7,30,90,365`), limited to what `SnapshotRetentionDays` keeps (a chip beyond retention is hidden). Default `chart.default_range_days` = 90.
- Event markers: small dots on the line on days that have `change_events` of the shown entity (rename, alliance move, transfer, big power move). Tapping a dot opens its feed row.
- Point reduction: more than `chart.max_points` (120) usable points are reduced by bucketing days; each bucket keeps its minimum and maximum (so a crash is never smoothed away) and the last value. Marker days are always kept.
- Tooltip: an enhancement script shows day and exact value on hover, focus or tap. Without scripts the data table below carries every point.
- Accessibility: `role="img"` with an `aria-label` like "Power over 90 days, from 1.2B to 1.4B, up 16%"; a `<details>` "Show data table" holds a `k-table` of day and value.
- Switching: tabs and chips are plain links (`?chart=kills&range=30#history`). The script fetches the fragment `GET /players/{id}/chart?metric=&range=` (same for `/alliances/{kid}/{tag}/chart`, `/kingdoms/{kid}/chart`) and swaps it, keeping the URL. Fragments are `no-store` and use `stored-suggestions`-style per-IP limits (`EnableRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName)`).
- Compare uses the same component with every series indexed to 100 at the first common day, up to 6 lines with the series colours `--k-series-1..6`; line labels use name and tag, never colour alone.

States:

| State | Shows |
|---|---|
| Loading | Server rendered, none. Fragment swap shows `aria-busy` and keeps the old chart. |
| Fewer than 2 points | `K/_Empty`: "History starts when we first see this player. Check back tomorrow." |
| Gap in data | The line breaks (null values break the polyline, as in `TrendPath`). A note "No data for {n} days" under the chart when a gap is over `insights.anomaly_max_gap_days`. |
| Fragment error | Old chart stays, line: "Could not load the chart. Try again." with a Retry link. |
| No access | The `history.view` gate notice (`_FeatureGate`). |

### 4.3 Change feed (A3, A4)

`Intel/_ChangeFeed` lists events newest first, grouped by day ("Today", "Yesterday", then dates). Each row: icon by kind, one sentence, time-of-data "as of", and a link to the other entity (player, alliance). Shows `profile.changes_shown` (10) rows, then a "Show more" link (keyset by event id, fragment `GET /players/{id}/changes?before={id}`).

Player sentences (English; keys `Change.Player.*`):

| Kind | Sentence |
|---|---|
| `power_up` / `power_down` | "Power rose 6.2% (+84M) to 1.4B" / "Power fell 12% (-190M) to 1.4B". Anomaly severity (S2 thresholds) adds the S2 neutral cause hint text. |
| `kills_jump` | "Kills rose 14% (+3.1M)" |
| `tc_up` | "Town Center reached level 25" |
| `rename` | "Renamed from {old} to {new}" |
| `alliance_join` / `alliance_leave` / `alliance_move` | "Joined [TAG]" / "Left [TAG]" / "Moved from [A] to [B]" |
| `transfer` | "Moved to Kingdom 241" |
| `moved_city` | "Moved city" (only when `player.location` is allowed; otherwise the row is not drawn) |

Alliance sentences (`Change.Alliance.*`):

| Kind | Sentence |
|---|---|
| `member_joined` | "{name} joined" (link) |
| `member_left` | "{name} left" and, when the player's latest stored alliance is another tag, " for [TAG]" |
| `member_promoted` / `member_demoted` | "{name} went from R3 to R4" / "from R4 to R3" |
| `alliance_renamed` | "Tag changed from [A] to [B]" or "Name changed" |
| `power_swing` | "Alliance power rose 4.1% (+210M)" / "fell" |

States: empty "No changes recorded in the last {days} days." (the number is the window); loading none; error "Changes could not be loaded." and the rest of the page renders (the feed is extra, as the history component is today); no access: the `history.changes` gate notice. Removed players: rows about an opted-out player are not drawn.

### 4.4 Troops (A2)

`Intel/_TroopBadges` shows, per troop type from the stored player copy: type icon, tier, Truegold level. Example "Infantry T11 · TG3". Types and their order come from the setting `game.troop_types` (S2's Game data key, default `infantry,cavalry,archer`, the same key S7's sign-up troop question reads; labels are `Troop.<key>`). The tier ceiling for the "top tier" highlight is `game.troop_tier_max` (S2). Where the data is missing, the badge row is replaced by "Troop tiers not available yet" (never zero). Gated by feature key `player.troops` (new, default `signed-in`).

### 4.5 Player profile (A1, A6, A9, A11)

Route `GET /players/{id}` (existing). Desktop (at least 1024 px), top to bottom:

1. **Header** (`K/_PageHeader`): name, ID with copy button, kingdom chip, alliance chip with R-rank. Actions row: Track, Compare with me (when `MeContext` has a governor and it is not this player), Compare with... (opens the picker), Share card (existing `ShareCardUrls.Player`), Copy summary (S6 `K/_CopyForChat` with source kind `player-card`, section 6.9; text built by `PlayerSummaryBuilder`: "Name [TAG] K240 · Power 1.4B (#12 in K240) · TC 25 · Kills 210M").
2. **Verdict lines** (`K/_VerdictLines`) from `IInsightEngine.PlayerAsync`. Percentile line only when `insights.percentiles` is allowed, projection only with `insights.projections`, anomaly only with `insights.anomalies` (S2 keys). Beside them a trend label chip (Surging, Growing, Flat, Stalling, Dropping).
3. **Status badges row**, in this order: shield / burn (4.5.1), Office, Language, then the troop chips (4.4). At most 5 chips are drawn; the rest fold into a "+n" chip that opens the full list (`K/_Sheet` on phones). There is never an "Opted out" badge (opted-out players have no page).
4. **Stat tiles** (`Intel/_StatTile`): Power, Kills, Town Center, VIP. Each shows its kingdom rank chip from `Ranks` (slugs `personal_power`, `kills`, `town_center`) and a 7-day Δ chip from the insight series. Coordinates tile as today, behind `player.location`.
5. **Peers** (A6): "Players like you": up to `insights.neighbour_count` (2) on each side by power, as small rows with the rank gap ("3 places above"). Needs `insights.percentiles`. Opted-out players are never listed (S2 does it; the view trusts S2 but also runs `IPlayerPrivacy.FilterAsync` with surface `Profile`... no: surface `Board`, mask not allowed here, so the surface used is `Profile` which always drops).
6. **Heroes lineup** (A9, key `player.heroes-gear` as today): the top `profile.hero_lineup_count` (5) heroes by `HeroDto.Power` as a card row: 64 px portrait through `K/_GameArt` (fix plan §3.3: API icon, then the `heroes` game table, then a monogram), name, level, stars, power, quality chip, gear completion bar ("Gear 3/4 slots complete"). Tap a hero to open its existing detail card (`_HeroCard`) with gear folded inside. "All heroes" fold below keeps the rest. Hero power or quality null: the card shows "Not available", the sort puts it last.
7. **History** (open by default): the chart (4.2) then the **Changes** timeline (4.3).
8. **Ranks table** (existing) and **Governor gear** fold (existing, behind `player.heroes-gear`).
9. **Name history** (A11): a compact line "Also known as: Old1 (until 3 Dec), Old2" from the `rename` events and `HistoryMath.Renames` over the stored window; up to `profile.aka_shown` (5) names, then "and {n} more" opening the changes list. Names of opted-out players do not exist (the page is gone).

Phone (below 640 px): single column; the badges row scrolls horizontally; stat tiles are a 2 by 2 grid; the hero lineup is a horizontal scroll strip with snap; the action row collapses to Track plus a "More" menu (K/_Sheet) holding the rest; chart tabs and range chips scroll horizontally; the verdict lines stay above the fold.

#### 4.5.1 Shield and burn badge

Built in the controller before the view exists (the pattern `Profile` uses for location): `SensitiveGrants g = await sensitive.GrantsAsync("player.shield-burn")`, then `ISensitiveData.ShieldOf(base, g, now)`. The view receives only a `ShieldState` (kind and end time), never the raw fields.

| State | Badge |
|---|---|
| Not granted | none, no placeholder (the key is hidden from the audience) or, when the gate is `NeedsSignIn`/`NeedsVerification`/`NeedsPlan`, one muted chip "Shield status: sign in" linking to the gate action (so the feature is discoverable) |
| Shield active and data fresh | "Shield until 14:20 UTC" with a live local-time tooltip and "as of 12 min ago" |
| Burning, fresh | "Burning until 15:05 UTC" |
| None, fresh | "No shield" |
| Copy older than `sensitive.shield_max_age_minutes` (S1) | "Shield status may have changed" and the age |
| No stored copy or unreadable times | nothing |

The profile's live refresh button (`data.refresh`) is the way to get a fresher read; the badge never triggers a call by itself.

#### 4.5.2 Language and office

`Language` is shown as a chip with its native name when it matches a .NET culture name or two-letter code, else the upper-cased raw code. `Office` maps through the game table `kingdom-offices` (columns `id`, `name_<culture>`; created empty by this spec's migration through S2's `IGameData`, source and "checked on" shown by the page); an id with no row shows "Office {n}". No office id means no chip.

### 4.6 Alliance page (A19, A20)

Route `GET /alliances/{kid}/{tag}` (existing) with `?tab=roster|changes|quiet|growth|history` (default roster). Tabs are `K/_Tabs` links (full page loads; the active tab's data only is queried). Unknown tab value falls back to roster. Tab registry `AllianceTabs.All` is a list of `(key, labelKey, gateKey)`; a hidden gate removes the tab.

**Header (all tabs):** the DC-10 hero (fix plan §5.2: 56 px flag, the real `h1` with tag and name isolates, kingdom chip, leader, scoreboard row Power / Members / 7 days, one age line, one actions row), then the **pulse strip** (fix plan §3.6: movers, stalling, growth versus the kingdom), then the tabs. Actions: Track, Compare with..., Copy roster summary, and the verdict lines from `IInsightEngine.AllianceAsync` (growth versus the kingdom median, power share of the kingdom, active ratio, strongest and fastest-growing member). Stat tiles: Power (with power rank chip), Members, 7d Δ, Top-20 power (the figure the Alliance Championship counts; `alliance.top_n_power` = 20).

**Roster tab (the tool).** Filters row (GET form, `role="search"`):

| Control | Query | Meaning |
|---|---|---|
| Text | `q` | name contains (case and accent insensitive), max 40 chars |
| Rank chips | `r=4,5` | R1..R5 multi-select |
| TC | `tcMin`, `tcMax` | 1 to `game.tc_level_max` |
| Troops | `tier=11` | members whose best troop tier is at least this (needs `player.troops`) |
| Flags | `only=quiet\|joined\|new` | quiet per `HistoryMath.Quietness`; joined within `alliance.joined_badge_days` (7); "new" = first seen in the roster within that window |
| Sort | `sort=name\|rank\|power\|kills\|tc\|delta7\|tier`, `dir` | existing `RosterSort` plus `Delta7` and `Tier` |
| Page | `page` | every member is shown up to `alliance.roster_show_all_max` (150, fix plan §5.5); above it, pages of `alliance.roster_page_size` (50) |

Table columns: select checkbox, member (avatar, name, ID copy, badges Joined / Quiet / New), R-rank chip, Power with a bar scaled to the strongest member in the filtered set (that member's bar is full width; width = power / top power, so the bars stay readable in a 100-member roster where each share would be tiny) and a thin **median line** marker at the median's position on the same scale, 7d Δ (signed compact number and percent; "n/a" when no baseline), Kills, TC, Troops (best tier chip "T11", full badges on a tap), Shield (only with `alliance.shield-burn`; the "as of" shown in the column header tooltip). On phones the table becomes cards: name and badges line, then power bar, Δ, TC and tier in a 3-column strip; the filter form becomes a "Filters (n)" button opening a `K/_Sheet`.

Selection bar (sticky bottom when 1+ rows are selected): "{n} selected: Compare ({2 to 6}) · Track · Clear". Compare goes to `/intel/compare?type=players&ids=...`; selecting more than `compare.players_max` disables the button with "Pick at most 6". Track posts the ids to `POST /intel/targets/add-many` (existing limits apply).

Exports: "Download CSV" (`GET /alliances/{kid}/{tag}/roster.csv` with the same filters **and the same `sort` and `dir`**, so the file is in the order on screen; key `alliance.roster-export`, default `signed-in`; columns: governor id, name, rank, power, kills, TC, best troop tier, 7d Δ; never shield, burn or location; opted-out members dropped) and "Copy roster summary" (S6 `K/_CopyForChat`, source kind `alliance-roster`, section 6.9; text from `RosterSummaryBuilder`: header line, member count, total power, top 5 by power, quiet count).

**Changes tab:** `Intel/_ChangeFeed` for the alliance, window `changes.alliance_window_days` (30), filter chips: All, Joins and leaves, Promotions, Power. Gate `history.changes`.

**Quiet tab:** the target of DC-10's "Quiet: n" chip in the roster head row (fix plan §5.2). It absorbs `/history/quiet` through the existing `HistoryService.QuietMembersAsync` for this alliance (three groups: Quiet, Recent signals, Not enough data, each paged as today). Gate `history.quiet` (default `owner`; the owner may set it to `officer`, S1). The old selector of alliances disappears; `QuietMembersAnyAlliance` keeps its meaning for non-home alliances. `/history/quiet?a=K/TAG` redirects here (S3 row moved to Active in this PR).

**Growth tab:** gainers and stallers for each window of `history.windows_days` (7, 30), `history.ranking_size` (5) rows each (the existing `Rankings`), a **power pyramid** (members per power band, `alliance.power_band_count` bands) and **TC spread** drawn as the `K/_DivisionStrip` (fix plan §3.7; buckets from `alliance.tc_bucket_bounds`, 20,24,29), both reusing `AllianceCompare.Summarize` with settings in place of constants.

**History tab:** chart (Power, Members) and renames (`RenamedFrom`).

States: loading none (server rendered); roster empty "We have no roster for this alliance yet."; filters match nothing "No members match these filters" with a "Clear filters" link; API pending: existing `K/_ApiProblem`; partial roster (fewer rows than `MemberCount`) notice "Showing {n} of {total} members we could read"; removed players keep their row in totals but show "Hidden player" (`Privacy.HiddenPlayer`, surface `Roster` mask, S1) and are not selectable, exported or linked.

### 4.7 My targets (A24)

**Track button** (`Intel/_TrackButton`): on a player, alliance or kingdom page and in `Intel/_RowActions`. Signed out: button reads "Track" and leads to sign-in with return URL. Signed in: a menu with "Track", group choice, and for the owner an extra "Feature on Home" (the old global list, D6). Once tracked the button reads "Tracking" with a check; the menu offers "Edit" and "Stop tracking". Cap reached: "You track {n} of {max}. Remove one to add another." (a supporter plan raises the cap through `targets.max_per_user_by_plan`).

**Page** `GET /intel/targets` (S3 menu item `intel.targets`, key `intel.targets`, default `signed-in`; signed-out visitors see the standard sign-in). Layout:

- Header "My targets" with count "{n} of {max}", buttons "Add target" (opens the Intel search in a sheet) and "Groups".
- Group chips: All, then each of the user's groups with counts, and "Ungrouped". Suggested group names for new users come from `targets.suggested_groups` (default "KvK opponent, Recruit, Rival").
- A **table** (desktop) or **cards** (phone) per target: type icon, name and tag, kingdom, power, 7d Δ, trend chip, last change line ("Left [TAG] 2 days ago"), note (first 60 chars, tap to expand), alert chip (On with threshold, or Off), "as of" age, row menu (Edit, Move to group, Refresh now, Stop tracking). Sort: added, power, 7d Δ, name, last change. Filter: kind chips (Players, Alliances, Kingdoms).
- **Alerts panel** above the list: the unread alerts from `target_alerts` (newest 10) with "Mark all read".
- Edit sheet: note (max `targets.note_max_chars` = 300), group (pick or create, name max 40), alert switch, alert threshold percent, alert kinds (checkboxes per kind from section 6.3).

States: empty "You are not tracking anyone yet. Track a player, alliance or kingdom from its page or from search." with a button to `/intel`; loading none; error "Your targets could not be loaded. Try again." ; data missing for a target "We have not read this target yet. It is added to tonight's refresh." ; target removed by opt-out is gone silently; target alliance disbanded (no data for `targets.dead_after_days` = 30): chip "No data for 30 days" with "Stop tracking" offered, never auto-removed.

### 4.8 Compare (A23)

Route `GET /intel/compare?type=players|alliances` (S3 created the shell page; S4 fills it). Player ids: `ids=1,2,3` (also `a`, `b` read as the first two ids so S3's redirect rows work). Alliance sides: `a`, `b`, `c`, `d` each `kid:TAG` (existing syntax). Old `/players/compare?ids=` and `/alliances/compare?a=&b=` answer 302 to the new URL and stay valid.

**Picker** (`Intel/_ComparePicker`, top of page): type switch (Players / Alliances), up to `compare.players_max` (6) or `compare.alliances_max` (4) slots as removable chips, a name field using S3's `/intel/suggest?type=` combobox, and quick-add chips: "Me" (from `MeContext`), "My alliance" (adds the alliance, or in player mode adds its top `compare.alliance_top_add` (3) members), "From my targets" (opens a sheet with the user's targets of the right kind), and "Selected from roster" (arrives pre-filled by `ids`). Adding the same item twice is ignored.

**Players result:** columns are the players (sticky first column of row labels on phone with horizontal scroll). Rows: Power, Kills, TC, VIP, kingdom rank for power and kills, 7d power Δ, trend label, best troop tier (with `player.troops`), top-5 hero power sum and gear completion (with `player.heroes-gear`). For each numeric row the best value gets a "best" mark (text and icon, not colour alone) and every other cell shows the delta against the best ("-120M"). Ties get no mark. Null cells show "Not available" and are skipped when choosing the best. Below: the overlaid, indexed trend chart (4.2) and the summary text.

**Alliances result:** rows: power, power rank, members, active ratio, top-`compare.top_n_power` (20) power, average power, kills, TC spread (bucket counts), 7d growth. Above the table a **verdict** from `IInsightEngine.Compare` ("Even fight" within `insights.even_fight_percent`, else "[A] favoured by power and active members"). The verdict text says "by stored data" and shows the data age.

Actions: Copy summary (S6 `K/_CopyForChat`, source kind `compare`), Copy link, "Track all". States: fewer than 2 valid sides: picker only with "Pick at least 2 to compare."; id not found or pending (the existing `NotFound`, `Pending`, `Failed` notices are kept); API down with stored copies: shown with the stale notice; opted-out players are dropped from the list with the line "{n} players are hidden at their request."

### 4.9 Previews for signed-out visitors

S1 owns the frame and `PreviewContent`. S4 supplies the content (stored data only, no sensitive data, no roster rows, no coordinates):

| Page | Title / subtitle | Verdict lines | Panel text key |
|---|---|---|---|
| Player (`player.lookup`) | name, `[TAG]` · Kingdom · Power · TC | from `IInsightEngine.PlayerAsync` filtered by `insights.verdicts` audience for preview (default off for percentiles and anomalies) | `Preview.Panel.Player` |
| Alliance (`alliance.lookup`) | name, `[TAG]` · Kingdom · power · members | alliance verdicts | `Preview.Panel.Roster` |
| Kingdom (`kingdom.view`) | Kingdom N, name · power rank · players | kingdom verdicts and the top 3 alliances (names only) | `Preview.Panel.Kingdom` ("Sign in to see leaderboards, rosters and history.") |

A player not in our records shows `Preview.NotStored`. Compare, targets and boards are not previewable.

### 4.10 Kingdom page and list (A14, A16)

**Kingdom page** `GET /kingdoms/{kid}`, top to bottom:

1. Header: banner, "Kingdom 240", name, chips: age ("Day 412"), health (the API `Health` text), "KvK opponent: K241" (from `IKvkOpponent.ForAsync`, link to `/kvk/{kid}`; hidden when null), Track, Copy summary.
2. **Health verdict** lines from `IInsightEngine.KingdomAsync` (growth 7d, active ratio, TC pushers 7d, concentration).
3. Stat tiles: Power (+ rank), Players, Alliances, Active 7d / 30d, 7d power Δ.
4. **Top alliances** (5, `kingdom.top_alliances_shown`) and **Top players** (10, `kingdom.top_players_shown`): two lists side by side on desktop, stacked on phone. Rows: rank, avatar or flag, name, tag, score, Δ since the last capture (from board history, when present). "See all" links go to the boards. Player rows are masked per the `Board` surface for opted-out players.
5. **Power composition** bar: a stacked bar of hero, troop, building, research, pet and master power (D10), each segment with label, compact value and percent; below it a one-line caption "Parts total {x}; kingdom power {y}". A missing part is skipped and named in the caption ("Pet power not available").
6. **Concentration** (existing figures, new look): the top-`kingdom.concentration_ring_top` (10) share as `K/_Ring` with the top-1 and top-20 shares as chips (fix plan §3.7), cut-offs from `kingdom.concentration_cutoffs`; below it the town-centre **division strip** (`K/_DivisionStrip`) of the kingdom's stored players with its coverage line. Rank ranges such as "8-9" always carry their unit ("#8 to #9 by power").
6a. **New this week** (S4-l, fix plan §3.8): moved in, new strong alliances, new in the top 10, new gift codes.
7. **History**: chart (Power, Players) and, when the composition columns exist, a 30-day composition mini-trend.
8. **Boards**: the four groups from `kingdom.board_groups` (S2 setting, default the current four); boards in no group fall into "Other".
9. Facts fold (existing).

Data cost: none extra. The kingdom copy the page already reads (`kingdom:{kid}`, `KingdomResource`, always fetched with its boards) carries all 26 boards x 100 rows (fixture `kingdom_boards.json`), so top players and top alliances come from its `personal_power` and `alliance_power` boards. The concentration block switches to the same board and drops today's separate `GetRanksAsync(kid, "personal_power")` call in `KingdomService.GetAsync` (one call less per kingdom view).

**Kingdom list** `GET /kingdoms`:

| Control | Query | Meaning |
|---|---|---|
| Name or number | `q` | number prefix or name contains |
| Sort | `sort=power\|players\|age\|growth\|active\|rank`, `dir` | default `power` descending |
| Range filters | `powerMin`, `powerMax`, `playersMin`, `playersMax`, `ageMin`, `ageMax`, `activeMin` | power in compact units (accepts 1.5B), age in days, active as percent of players |
| Page | `page` | `ListPageSize` |

Rows: banner, "Kingdom 240", name, power and rank, players, alliances, age, 7d growth percent, active 30d percent, a chip "pairs with K241" while a KvK pairing exists (stored `kvk_matchups`, no call), Track. Phone: cards; filters in a sheet. The "go to kingdom" form is gone (S3); the search field handles numbers.

Data source: the stored `kingdom_snapshots` latest day per kingdom (columns added in section 5). Performance (review fix): the list model is built by one latest-per-kingdom query plus one query for the rows about 7 days earlier (for growth), kept in memory for `kingdoms.list_cache_seconds` (300) and rebuilt by the first request after it expires; every filter, sort and page is then done in C# on about 1,500 rows. No per-request latest-per-group query. When fewer than `kingdoms.list_min_rows` (default 20) kingdoms are stored (crawler off), the list falls back to the live API page (today's behaviour) with the notice "Sorting and filters need our stored data, which is still being built." States: empty filter result "No kingdom matches these filters." with Clear; stale data: `K/_DataStatus` shows the snapshot day.

### 4.11 Leaderboards (A17)

`GET /kingdoms/{kid}/boards/{slug}` keeps the picker and pager; adds:

- **Δ columns**: score Δ and rank Δ ("up 3", "down 1", "new") against the previous capture at least `boards.delta_min_hours` (20) older than the shown one. Header line "Compared with the capture of 3 Dec 04:10 UTC". No earlier capture: the columns are hidden and the line reads "Changes appear after the next daily capture."
- **Search in board** (`q`): name or tag contains, over all stored rows (up to 100), results keep their original rank.
- **Filters**: alliance tag (player boards), `movers=up|down|new`.
- Row masking for opted-out players (`Board` surface); removed rows keep rank and score.
- Boards for kingdoms outside the capture scope still render live as today, without Δ columns.

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is 0051). S4-d also adds `0077_kingdom_offices_table.sql`, which inserts the empty `kingdom-offices` game table (S2 `game_tables` row, columns `id`, `name_<culture>`) used by 4.5.2. S4-h's `0083_user_targets.sql` does **not** copy any audience (review fix): `history.watchlist` keeps its own meaning (the public Featured list, section 8.5) and `intel.targets` starts at S1's default. Any migration that writes `feature_access` must set `updated_utc` (the column is `NOT NULL` with no default). All tables use `utf8mb4` and `utf8mb4_0900_ai_ci` like `0025_history.sql`.

### 5.1 `0068_intel_snapshot_columns.sql` (S4-a)

```sql
ALTER TABLE player_snapshots
    ADD COLUMN alliance_rank TINYINT NULL AFTER alliance_tag,
    ADD COLUMN loc_hash INT UNSIGNED NULL AFTER tc_level,
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_player_snapshots_recorded (recorded_utc, uid, day),
    ALGORITHM=INPLACE, LOCK=NONE;
ALTER TABLE alliance_snapshots
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_alliance_snapshots_recorded (recorded_utc, aid, day);
ALTER TABLE alliance_roster_complete
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_alliance_roster_complete_recorded (recorded_utc, aid, day);
ALTER TABLE kingdom_snapshots
    ADD COLUMN name VARCHAR(100) NULL,
    ADD COLUMN age_days INT NULL,
    ADD COLUMN active_7d BIGINT NULL,
    ADD COLUMN active_30d BIGINT NULL,
    ADD COLUMN power_gain_7d BIGINT NULL,
    ADD COLUMN tc_pushers_7d BIGINT NULL,
    ADD COLUMN power_rank INT NULL,
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6);
```
**Why `recorded_utc` (review fix).** `data_utc` is the time the *data* was current (`StoredCopy.DataTime`), not the time we wrote the row. The crawler and batch reads often store copies whose data time is older than rows already written, so a watermark on `data_utc` would skip them for ever. `recorded_utc` is the server's write time; MySQL bumps it only when a column value really changes, so an older-data upsert that changes nothing does not re-trigger detection. Existing rows all get the migration time. The watermark starts empty, so the first runs walk the whole stored history in keyset chunks and **back-fill the change feed** (feeds and chart markers are full on day one). Back-filled events never alert: `TargetAlertMatcher` ignores events whose `day` is older than `targets.alert_max_age_days` (2), which also covers a detector that was switched off for a while. `player_snapshots` is the largest table: the column and index are added online (`ALGORITHM=INPLACE, LOCK=NONE`); the PR notes the row count and the measured migration time on the test copy of production data.

S2 adds the composition columns and `active_players`; S3 adds `ix_kingdom_snapshots_day_power`. `loc_hash` is `CRC32(CONCAT(x, ':', y))` computed in C# before the insert; coordinates never reach the table (D2). `SnapshotRecorder` fills `alliance_rank` from `RosterMemberDto.AllianceRank` and `PlayerAllianceDto.Rank`, and `loc_hash` from `PlayerBaseDto.X/Y`, with the same newer-data-wins guards. The recorder also learns the `kingdoms:{page}:{size}` copy (a `KingdomPage`) and upserts one `kingdom_snapshots` row per listed kingdom with the new columns. Existing rows stay null (shown "not available"). Retention is the existing `SnapshotRetentionDays` (default 365).

### 5.2 `0069_change_events.sql` (S4-a)

```sql
CREATE TABLE change_events (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    entity_kind ENUM('player','alliance') NOT NULL,
    entity_id BIGINT NOT NULL,            -- uid or aid
    subject_uid BIGINT NOT NULL DEFAULT 0, -- the member an alliance event is about; 0 for none
    kind VARCHAR(24) NOT NULL,
    day DATE NOT NULL,                    -- the snapshot day of the new value
    prev_day DATE NULL,
    kid INT NULL,
    severity TINYINT NOT NULL DEFAULT 0,  -- 0 info, 1 notable, 2 anomaly (S2 thresholds)
    value_from VARCHAR(100) NULL,
    value_to VARCHAR(100) NULL,
    delta BIGINT NULL,
    pct DECIMAL(8,2) NULL,
    detected_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_change_events (entity_kind, entity_id, kind, day, subject_uid),
    KEY ix_change_events_entity (entity_kind, entity_id, id),
    KEY ix_change_events_subject (subject_uid, id),
    KEY ix_change_events_day (day, id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```
Retention: `changes.keep_days` (default 400, so a 365-day chart can mark events). Deleted by the daily snapshot job's prune step in batches (`DELETE ... WHERE day < @cut ORDER BY day LIMIT 5000`, repeated until none left, on `ix_change_events_day`), so a large first prune never holds a long lock; `board_captures` and `target_alerts` are pruned the same way. Players who opt out: rows deleted by the `PlayerOptedOut` handler (section 9). Event rows hold names only as `value_from/value_to` for renames; they are deleted with the player.

### 5.3 `0073_player_troops.sql` (S4-c)

```sql
CREATE TABLE player_troops (
    uid BIGINT NOT NULL PRIMARY KEY,
    data_utc DATETIME(6) NOT NULL,
    infantry_tier TINYINT NULL, infantry_tg TINYINT NULL,
    cavalry_tier TINYINT NULL,  cavalry_tg TINYINT NULL,
    archer_tier TINYINT NULL,   archer_tg TINYINT NULL,
    best_tier TINYINT NULL,
    KEY ix_player_troops_alliance_tier (best_tier)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```
Latest values only (no history in Q1). Written by `SnapshotRecorder` whenever a stored player copy carries a troops block, newer data wins. If `game.troop_types` gains a type, a follow-up migration adds columns (the three-type shape is the Q1 game; a test fails if the setting lists a type the table lacks). The exact JSON shape of `include=troops` is not recorded in the repo yet: the mapper (`TroopsDto` with raw `JsonElement`, like `GovGearDto`) reads per-type objects by name and skips what it cannot read, and PR S4-d starts by saving one real response as a test fixture; mapping names are confirmed against it before merge.

### 5.4 `0083_user_targets.sql` (S4-h)

```sql
CREATE TABLE user_target_groups (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    name VARCHAR(40) NOT NULL,
    sort_order INT NOT NULL DEFAULT 0,
    UNIQUE KEY ux_utg_user_name (user_id, name),
    CONSTRAINT fk_utg_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE user_targets (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    kind ENUM('player','alliance','kingdom') NOT NULL,
    target_key VARCHAR(40) NOT NULL,          -- governor id | "kid/TAG" | kid
    governor_id VARCHAR(20) NULL, uid BIGINT NULL,   -- governor ids are strings, as in governor_links
    kid INT NULL, tag VARCHAR(20) COLLATE utf8mb4_bin NULL, aid BIGINT NULL,
    group_id BIGINT NULL,
    note VARCHAR(300) NULL,
    alert_enabled TINYINT(1) NOT NULL DEFAULT 1,
    alert_pct DECIMAL(5,2) NULL,              -- null = the site default
    alert_mask INT NOT NULL DEFAULT 0,        -- bit set of alert kinds; 0 = all kinds
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_user_targets (user_id, kind, target_key),
    KEY ix_user_targets_kind (kind, target_key),
    KEY ix_user_targets_uid (uid),
    KEY ix_user_targets_aid (aid),
    KEY ix_user_targets_kid (kind, kid),
    KEY ix_user_targets_group (user_id, group_id),
    CONSTRAINT fk_user_targets_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE,
    CONSTRAINT fk_user_targets_group FOREIGN KEY (group_id) REFERENCES user_target_groups (id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE target_alerts (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    target_id BIGINT NOT NULL,
    event_id BIGINT NULL,                     -- the change_events row; NULL for a kingdom power move (no event row)
    kingdom_day DATE NULL, pct DECIMAL(7,2) NULL, delta BIGINT NULL,   -- set only for a kingdom power move
    created_utc DATETIME(6) NOT NULL,
    read_utc DATETIME(6) NULL,
    UNIQUE KEY ux_target_alerts (target_id, event_id),
    UNIQUE KEY ux_target_alerts_kday (target_id, kingdom_day),   -- one kingdom move per target per day (NULLs do not clash)
    KEY ix_target_alerts_user (user_id, read_utc, id),
    CONSTRAINT fk_target_alerts_target FOREIGN KEY (target_id) REFERENCES user_targets (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```
Notes, groups and alerts are personal data: deleted with the account (cascade), listed on the privacy page (S8), and included in "my data" export (J10). Alerts older than `targets.alerts_keep_days` (30) are deleted by the daily prune. The old `watchlist` table is untouched and becomes **Featured**.

### 5.5 `0086_board_captures.sql` (S4-g)

```sql
CREATE TABLE board_captures (
    kid INT NOT NULL,
    slug VARCHAR(40) NOT NULL,
    day DATE NOT NULL,
    captured_utc DATETIME(6) NOT NULL,
    rows_json JSON NOT NULL,   -- [[rank, "governorId or aid", score, "name", "tag"], ...] up to 100
    PRIMARY KEY (kid, slug, day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```
One row per kingdom, board and day, written when a kingdom copy (all boards) or a single-board copy is stored for a kingdom in scope (passively on views, and by the snapshot job's kingdom step). About 3 KB each; with all 26 boards that is about 80 KB per kingdom per day, so 10 kingdoms for 30 days is about 24 MB. Which boards are kept is `boards.capture_slugs` (default all). Scope and retention are settings (`boards.capture_kingdoms_max` 10, `boards.keep_days` 30). Rows of opted-out players are scrubbed (id and name nulled) by the opt-out handler and masked at read time. The three tables are added to `Data/Reset/DataReset.cs` classification (history-like, cleared by a data reset; `user_*` tables kept) and to the privacy page list.

---

## 6. Services and logic

New folder structure under `Features/Intel/` (`Targets/`, `Changes/`, `Compare/`, `Boards/`) with the existing `Players`, `Alliances`, `Kingdoms`, `History` folders keeping their controllers. SQL stays in stores; controllers shape results.

### 6.1 Change detection (`ChangeDetector`, `ChangeDetectionJob`)

Job `ChangeDetectionJob` (leader only through `IJobLeadership`, tick `changes.job_minutes` = 30, can be switched off with `changes.enabled`; registered in `Jobs/JobStatus.cs` `JobNames` as `change-detection` so the admin Jobs page shows it and its stall state). Watermarks live in `crawl_state` (`changes.player.watermark`, `changes.alliance.watermark`), as `SnapshotJob` keeps its day. A watermark is a keyset position `(recorded_utc, uid, day)` (alliances: `(recorded_utc, aid, day)`) on the **write time** column `recorded_utc` (5.1), never on `data_utc`.

**Players.** Each tick reads rows whose `(recorded_utc, uid, day)` is after the watermark minus `changes.overlap_minutes` (5; rows written by a transaction that committed late are caught on the next tick, and re-reading is harmless because writes are idempotent), in keyset chunks of `changes.batch_rows` (2000) on `ix_player_snapshots_recorded`, at most `changes.max_chunks_per_tick` (50) chunks per tick. The previous row of each chunk row is found with one `LATERAL` join on the primary key (MySQL 8.0.14 or later, which production runs):

```sql
SELECT cur.*, prev.day AS prev_day, prev.nick_name AS prev_name, ... 
FROM (SELECT * FROM player_snapshots
      WHERE (recorded_utc, uid, day) > (@ts, @uid, @day) ORDER BY recorded_utc, uid, day LIMIT @take) cur
LEFT JOIN LATERAL (SELECT * FROM player_snapshots p
      WHERE p.uid = cur.uid AND p.day < cur.day AND p.day >= cur.day - INTERVAL @maxGap DAY
      ORDER BY p.day DESC LIMIT 1) prev ON TRUE;
```

This touches only the chunk and one primary-key probe per row; it never scans the table or uses a window function over it. For each pair (prev, cur), `gap = cur.day - prev.day` days, emit:

| Kind | Rule |
|---|---|
| `power_up`, `power_down` | gap at most `insights.anomaly_max_gap_days` (3); `abs(pct) >= changes.power_pct` (5) and `abs(delta) >= changes.power_min` (300,000). Severity 2 when the pair meets S2's anomaly drop or jump thresholds (`insights.anomaly_drop_percent`, `insights.anomaly_jump_percent` and their power floors; S2 `InsightMath` exposes the pair test as `InsightMath.IsAnomalyPair(prev, cur, gapDays, rules)`; the robust-z part needs a series and is left to the verdict lines), else 1 |
| `kills_jump` | `pct >= changes.kills_pct` (10) and `delta >= changes.kills_min` (100,000), gap at most 3 |
| `tc_up` | `cur.tc_level > prev.tc_level`, any gap up to `changes.max_gap_days` (7) |
| `rename` | `nick_name` differs, both non-empty |
| `alliance_join` / `alliance_leave` / `alliance_move` | `alliance_aid` differs: null to value = join; value to null = leave; value to value = move (`value_from` / `value_to` hold tags) |
| `transfer` | `kid` differs, both non-null |
| `moved_city` | `loc_hash` differs, both non-null |

A player's row with a gap above `changes.max_gap_days` produces no event of any kind (an old comparison would mislabel history). `pct = delta / prev * 100` to two decimals. The first row ever seen of a player produces nothing.

**Alliances.** Same watermark scheme on `alliance_roster_complete.recorded_utc` and `alliance_snapshots.recorded_utc` (5.1). From complete rosters (`alliance_roster_complete`): for each new or rewritten roster day with a previous complete roster within `changes.max_gap_days`, `HistoryMath.RosterDiff` gives `member_joined` / `member_left` events (`subject_uid`). From the member rows' `alliance_rank` on the two days: `member_promoted` / `member_demoted` for members present on both days. From `alliance_snapshots`: `alliance_renamed` when tag or name differs (aid is the key, as today), and `power_swing` when `abs(pct) >= changes.alliance_power_pct` (3) and `abs(delta) >= changes.alliance_power_min` (5,000,000) with gap at most 3 days.

Idempotence: `INSERT ... ON DUPLICATE KEY UPDATE` on `ux_change_events` rewrites the payload with the newest data, so a snapshot corrected later the same day changes the event and never duplicates it. New rows raise `ChangeEventRecorded(Id, EntityKind, EntityId, SubjectUid, Kind, Severity)` in batches (published after the commit; failures are logged and never block detection).

Opted-out players: the detector skips any uid on the removal list (`IPlayerPrivacy.OptedOutGovernorIdsAsync` plus uid check) and never writes events about them.

Cost: SQL only, no MightPulse calls. Work bound: rows recorded since the last tick. One alliance or kingdom-list copy writes up to 100 rows, so rows per day are a multiple of the call count; a tick handles at most `changes.batch_rows x changes.max_chunks_per_tick` rows (100,000 by default) and the next tick continues. The admin History page shows "Changes up to {time}" from the watermark.

### 6.2 Reading the feed (`IChangeFeed`)

```csharp
public sealed record ChangeEventVm(long Id, string EntityKind, long EntityId, long SubjectUid, string Kind,
    DateOnly Day, string? From, string? To, long? Delta, decimal? Pct, int Severity, int? Kid);
public interface IChangeFeed
{
    Task<IReadOnlyList<ChangeEventVm>> ForPlayerAsync(long uid, long? beforeId, int take, CancellationToken ct);
    Task<IReadOnlyList<ChangeEventVm>> ForAllianceAsync(long aid, long? beforeId, int take, ChangeFilter filter, CancellationToken ct);
    Task<IReadOnlyList<ChangeEventVm>> MarkersAsync(string entityKind, long entityId, DateOnly from, CancellationToken ct); // chart dots
    Task<ChangeEventVm?> ByIdAsync(long id, CancellationToken ct);   // one event, null when deleted or about an opted-out player (S6 alert text)
}
```
`ChangeFeed` carries `[ListsPlayers(PrivacySurface.Feed)]`, drops events whose subject or entity is opted out, drops `moved_city` unless `player.location` is allowed, and drops severity-2 power events when `insights.anomalies` is not allowed for the visitor (the dot stays a plain "power move" of severity 1 instead).

### 6.3 Targets (`IMyTargets`, `TargetStore`, `TargetAlertMatcher`)

```csharp
public enum TargetKind { Player, Alliance, Kingdom }
public sealed record TargetSummary(long Id, TargetKind Kind, string Key, string Title, string? Tag, int? Kid,
    long? Power, long? Delta7, string? TrendLabel, string? LastChangeKind, DateOnly? LastChangeDay,
    string? GroupName, string? Note, bool AlertEnabled, DateTimeOffset? DataTime);
public interface IMyTargets                          // used by S3 (pinned), Home (alerts), pages
{
    Task<IReadOnlyList<TargetSummary>> TopAsync(int count, CancellationToken ct = default);          // newest or most changed first
    Task<bool> IsTrackedAsync(TargetKind kind, string key, CancellationToken ct = default);
    Task<TargetResult> AddAsync(TargetRequest request, CancellationToken ct = default);               // limits, privacy, dedupe
    Task<IReadOnlyList<TargetAlert>> AlertsAsync(DateTimeOffset? since, int take, CancellationToken ct = default);
}
// One alert, as AlertsAsync returns it (S4-k; S9 Home renders it with Intel/_ChangeRow). Newest first; opted-out subjects dropped.
public sealed record TargetAlert(
    long Id, long TargetId, DateTimeOffset CreatedUtc, DateTimeOffset? ReadUtc,
    TargetKind EntityKind, string Key, string Title,   // the target as TargetSummary names it
    int AlertKind,                                     // the bit of the alert-kind table below
    ChangeEventVm? Change,                             // the change_events row it concerns; null for a kingdom power move
    decimal? Pct, long? Delta, int? Kid,               // kingdom power move only (from kingdom_snapshots)
    int Severity);                                     // Change.Severity, or 1 for a kingdom move; 2 = anomaly (S9's `target` card)
public interface ITargetStats                        // used by S2 QuotaFacts.TargetsTotal
{
    Task<TargetCounts> DistinctTrackedAsync(CancellationToken ct = default);   // distinct players, alliances, kingdoms; featured included
}
```
Rules:
- `AddAsync` requires `intel.targets` allowed and a signed-in user. It refuses a player on the removal list (same rule as `WatchlistStore.AddPlayerAsync`), a kind/key that does not validate (`IdParsing`), a duplicate (returns the existing target), and more than the user's cap: `targets.max_per_user`, or the larger value for the user's plan from `targets.max_per_user_by_plan` (a JSON map plan key to number). The note is trimmed, control characters stripped, HTML-encoded on output.
- Player targets store `governor_id` and, when known, `uid`; the uid is filled the first time a snapshot exists.
- `POST /intel/targets/add-many` (roster selection bar) takes at most `targets.add_many_max` (50) ids per post, validates each, adds until the user's cap and answers "Added {n}. {m} were already tracked. {k} did not fit under your limit."
- **Snapshotting** (`SnapshotJob` change): the tracked set is the union of what the job already covers (the home alliance, Featured entries, linked players when `SnapshotLinkedPlayers` is on, and members who left a tracked alliance within `DepartedTrackDays`) and the distinct user targets. Only user targets are capped. User targets are ordered by watcher count, then oldest snapshot, and cut at `targets.tracked_players_cap` (300), `targets.tracked_alliances_cap` (40) and `targets.tracked_kingdoms_cap` (20) distinct entities in total, so the daily call budget is bounded and visible in the quota planner. Targets beyond the cap still work from whatever the crawler or visitors stored; the page marks them "Not refreshed daily".
- **Kingdom step** (new in the job, after players): one `KingdomResource` refresh (`GET /kingdoms/{kid}?include=boards`, one call, all 26 boards) per scoped kingdom not yet recorded today: the home kingdom, the KvK opponent (`IKvkOpponent`), then kingdom targets by watcher count, up to `targets.tracked_kingdoms_cap`. The one copy feeds the kingdom snapshot (with S2's composition columns), the board captures (6.6) and the kingdom page's top lists, so there is no separate board call.
- **Alerts**: `TargetAlertMatcher` handles `ChangeEventRecorded`. It keeps an in-memory tracked set (uids, aids, kids that have at least one alert-enabled target), rebuilt on `TargetAdded` / `TargetRemoved` and at most every `targets.tracked_cache_seconds` (60), so the many events about untracked entities cost no query. The detection job publishes a chunk's events together and the matcher resolves the tracked ones with one query per chunk on the `uid` / `aid` / `kid` indexes (5.4). For each matching event it finds targets by entity (player: `uid`; alliance: `aid`; for `member_*` and `power_swing` alliance events, alliance targets; for `transfer`, kingdom targets of either side, and the player target) with `alert_enabled`, then applies the user's rules:

  | Alert kind (bit) | Matches |
  |---|---|
  | 1 Power move | `power_up` / `power_down` with `abs(pct) >= alert_pct` (default `targets.alert_pct_default` = 5) and `abs(delta) >= targets.alert_min_power` (500,000) |
  | 2 Alliance move | `alliance_join/leave/move` |
  | 4 Transfer | `transfer` |
  | 8 Rename | `rename`, `alliance_renamed` |
  | 16 Town Center | `tc_up` |
  | 32 Roster | `member_joined`, `member_left` (alliance targets; capped by `targets.alert_roster_max_per_day` = 10 rows per alliance per day, summarised as "and {n} more") |
  | 64 Power swing | alliance `power_swing`; kingdom power moves from kingdom snapshots (checked daily by the job: `abs(pct) >= alert_pct`) |

  Mask 0 means all kinds. One alert row per (target, event), unique. The matcher skips opted-out entities, then raises `TargetAlertRaised(UserId, TargetId, EventId, AlertKind, EntityKind, Key)` (resource keys and ids only, no text) for S6's notifier and inserts `target_alerts`. A per-user ceiling `targets.alerts_per_user_per_day` (30) stops floods; the overflow is kept on the page but not pushed.
- Kingdom targets: kingdom power move from `kingdom_snapshots` (daily), no event table row (the matcher computes it after the snapshot job's kingdom step); the alert row stores `event_id` NULL with `kingdom_day`, `pct` and `delta`, and `TargetAlertRaised.EventId` is null for it.
- Featured: the existing owner controls move to a "Feature on Home" menu item; `WatchlistController` keeps `add` and `remove` for the owner and `/watchlist` redirects to `/intel/targets` (S3 row moved to Active in this PR). `HomeFeedService.WatchRowsAsync` keeps reading Featured for signed-out visitors and reads `IMyTargets.AlertsAsync` for signed-in ones.

### 6.4 Roster tool (`RosterQuery`, `RosterTool`)

Pure and unit-tested `RosterQuery.Apply(roster, filters, extras)` runs on the in-memory roster (`AllianceDetailsVm.Roster`, at most the alliance cap) after `IPlayerPrivacy` masking, then sort, then paging. `extras` is a dictionary by governor id built with three set-based reads, no per-member queries:
1. 7d Δ and quiet flag: `HistoryStore.MemberPowerAsync(aid, from)` (existing) and `HistoryMath.Change` / `Quietness`.
2. Joined and new: the latest two complete rosters (`RosterDaysAsync`), and the first `day` of each uid in `player_snapshots` for this `alliance_aid`.
3. Troops, shield: `player_troops` by uid, and for shield only when `alliance.shield-burn` is allowed, the stored player copies via `StoredResourceStore.GetManyAsync` (S5) passed through `ISensitiveData.ShieldOf`. A missing copy means an empty cell.

Sort `delta7` and `tier` put nulls last in both directions (existing `RosterPaging` rule); ties break by governor id. `RosterPaging.cs` gains the two sort values; the constants in `AllianceCompare.cs` read settings through a `AllianceDisplaySettings` snapshot. The median line is the median of the filtered set's power, computed once.

### 6.5 Alliance compare, player compare (`CompareService`)

`PlayerCompare.Build(sides)` and `AllianceCompareBuilder.Build(sides)` are pure. Winner rule: for each numeric row the highest value wins (lowest for rank rows); fewer than 2 non-null values means no winner; equal top values mean no winner. The verdict comes from S2 `IInsightEngine.Compare`. Data (review fix): a batch copy is stored under the sorted id set (`players:{ids}`), so a new combination of players would always be a live call. Instead, players are read from their own stored copies (`player:governor:{id}` through `StoredResourceStore.GetManyAsync`, S5); only the ids with no copy or a copy older than the refresh policy go into one `PlayerBatch.RefreshAsync` call (at most 6 ids; the helper gains a `CallPriority` parameter, today it is fixed to `Background`, and compare passes `Interactive`), which saves one copy per player as it does today. Alliances by one `GetAllianceAsync` per side (existing), plus stored series from `HistoryStore.PowerOfAsync` for the trend overlay and `player_troops` for tiers. The `Compare` page of both kinds keeps the existing `NotFound`/`Pending`/`Failed` handling of `PlayerService.CompareAsync`.

### 6.6 Boards (`BoardCaptureService`, `BoardDelta`)

- Passive capture: when a `kingdom:{kid}` copy (all 26 boards) or a `ranks:{kid}:{slug}` copy is stored for a kingdom in scope, `SnapshotRecorder` (cases `kingdom` and new `ranks`) writes or overwrites that day's `board_captures` row of each board in `boards.capture_slugs` if its `captured_utc` is newer. Scope = home kingdom, the KvK opponent (`IKvkOpponent`), kingdoms with any target, up to `boards.capture_kingdoms_max`, ordered by that priority.
- Scheduled capture (review fix): no separate job and no per-board calls. The snapshot job's kingdom step (6.3) refreshes each scoped kingdom once a day with one `KingdomResource` call in the background lane (`CallPriority.Background`, source tag `ApiCallSource.Boards` = `"boards"`, nested inside the snapshot job and listed in `ApiCallSource.Background`; section 7), which captures every board at once. A kingdom already recorded today (a visitor opened it) costs nothing.
- `BoardDelta.Compute(current, previous)`: match rows by id (governor id or aid); `rankDelta = prev.rank - cur.rank`, `scoreDelta = cur.score - prev.score`; a row not in the previous capture is "new"; rows are compared only when `previous.captured_utc <= current.captured_utc - boards.delta_min_hours`.
- Reading for the kingdom page lists reuses the board copy the page already holds; Δ is looked up in one query for the two captures.

### 6.7 Verdicts and insights (consumption only)

S4 never computes trends, percentiles, projections or anomalies itself. Controllers call `IInsightEngine`, pass the result to the views, and gate parts by S2's keys (`insights.verdicts`, `insights.percentiles`, `insights.projections`, `insights.anomalies`). When `insights.enabled` is off or `Status` is `NoData`, pages simply omit the verdict block. S4 supplies S2 with nothing but `ITargetStats`. Peers, percentiles and every "versus the kingdom median" figure come from S2's per-kingdom sample: each player's latest `player_snapshots` row within `insights.percentile_sample_days` (7), read by `kid` through `ix_player_snapshots_kid_day` (S2 §5.4, §6.2). S4 never queries "the latest day" of `player_snapshots` for a kingdom: a partly crawled day would give a tiny, skewed sample. (The roster tool's median line is different: it is the median of the rows on screen.)

### 6.9 Copy-for-chat sources (S6 `IChatShareSource`)

S4 registers four sources; the buttons are S6's `K/_CopyForChat` partial with `ChatShareRef(Kind, Key)`:

| Kind | Key | Feature gate | Builder | Privacy |
|---|---|---|---|---|
| `player-card` | governor id | `player.lookup` | `PlayerSummaryBuilder` | opted-out player: `BuildAsync` returns null (no button) |
| `alliance-roster` | `kid/TAG` | `alliance.lookup` | `RosterSummaryBuilder` (top 5 names) | `[ListsPlayers(PrivacySurface.Export)]`, opted-out names dropped |
| `kingdom-card` | kid | `kingdom.view` | `KingdomSummaryBuilder` | no player names |
| `compare` | the compare query string | `player.compare` / `alliance.compare` | `CompareSummaryBuilder` | `[ListsPlayers(PrivacySurface.Export)]` |

All read stored data only (S6 runs them inside `StoredOnly`) and never carry shield, burn or location (`PublicPlayer.From`).

### 6.10 Domain events

| Event | Raised by | Handled by |
|---|---|---|
| `ChangeEventRecorded(Id, EntityKind, EntityId, SubjectUid, Kind, Severity)` | `ChangeDetectionJob` | `TargetAlertMatcher` (S6 ignores it: alerts go out only through `TargetAlertRaised`) |
| `TargetAlertRaised(UserId, TargetId, EventId, AlertKind, EntityKind, Key)` | `TargetAlertMatcher` | S6 `NotifyOnTargetAlertRaised` (type `target.alert`; reads the change through `IChangeFeed.ByIdAsync`), Home feed cache |
| `TargetAdded`, `TargetRemoved` (user, kind, key) | `TargetStore` | the snapshot job's tracked-set cache; S2 quota facts cache |
| `PlayerOptedOut` (S1) | `PlayerRemovals` | `IntelOptOutHandler`: deletes `change_events` for the uid (entity and subject), `player_troops`, the player's `user_targets` and `target_alerts`, scrubs `board_captures` rows, and drops chart caches |
| `PlayerOptOutReverted` (S1) | `PlayerRemovals` | nothing (deleted data is not restored) |

---

## 7. MightPulse usage and quota

Every line below has an `IQuotaConsumer` (S2 rule: an architecture test fails the build otherwise). Stale fields `online`, `last_active_at` and `last_login` are never read, stored or shown. Calls from jobs run in the background lane and are cut by `BackgroundMaxCallsPerDay`.

| Consumer (feature key) | Endpoint | Parameters | How often | Estimated calls per day |
|---|---|---|---|---|
| `intel.troops` (A2) | `GET /players/{id}`, `GET /players?ids=`, members_full answers | add `include=troops` to the includes already sent (`PlayerIncludes.Troops = 16`, part of `All`) | with every existing player read (visitors, crawler, snapshot job); no extra request | **0 extra** if the API does not charge more for the include. If the first PR's measurement (section 11, check 4) shows a surcharge, the planner line becomes `players read per day x surcharge` and `api.include_troops` lets the owner switch it off |
| `intel.targets-refresh` (A24) | `GET /players?ids=` (50 ids per call), `GET /alliances/{kid}/{tag}?include=info,roster`, `GET /kingdoms/{kid}` | `max_age` = `BackgroundMaxAgeMinutes`, background lane | once per UTC day by `SnapshotJob`, only for tracked entities not already recorded that day (passive visits count) | players: `ceil(P/50)` calls when the cost kind is per call, `P` when per id (S2 default `quota.cost.players` = `PerId`); alliances `A`; kingdoms `K`. With caps 300 / 40 / 20 the worst case is 360 calls a day (per-id cost). Typical early use: about 40 |
| `intel.members-full` (A19) | `GET /alliances/{kid}/{tag}?include=info,members_full` | background lane | every `alliance.members_full_hours` (24) at hour `alliance.members_full_hour_utc` (5), only for the home alliance and alliances with at least `alliance.members_full_min_watchers` (1) target watchers, at most `alliance.members_full_max_alliances` (5) | `trackedAlliances x 24 / hours` = 5 calls a day: the recorded answer (`AllianceMembersDto`, fixture `alliance_members_full.json`, checked live 2026-11-16) is **one request for the whole alliance** (S2 default `quota.cost.alliancefull` = `PerCall`). The planner's observed cost (S2 `quota.use_observed_cost`) replaces the assumption after 20 calls, so a future per-member charge shows up. Off by default (`alliance.members_full_enabled` = false) until the owner has seen the planner line |
| `kingdom.page-boards` (A14) | none new: the existing `GET /kingdoms/{kid}?include=boards` read | top lists and concentration read the boards inside the kingdom copy | on kingdom page views | **negative**: drops the existing `GET /kingdoms/{kid}/ranks?board=personal_power` call per kingdom view (about 0.4 per daily user today) |
| `boards.capture` (A17) | `GET /kingdoms/{kid}?include=boards` (`KingdomResource`) | background lane, one call per scoped kingdom | once a day, in the snapshot job's kingdom step, skipped when the kingdom was already recorded that day | at most `boards.capture_kingdoms_max` = **10** a day, covering all 26 boards; passive captures cost nothing |
| `kingdoms.list-record` (A16) | none | the recorder reads the `kingdoms:{page}:{size}` copies the crawler already stores | n/a | 0 |
| `intel.player-page` (existing) | `GET /players/{id}` | `include=base,heroes,ranks,gov_gear,troops` | per profile view on a miss | existing observed line; unchanged |

**Source tags, cost kinds and scenarios (S2 §6.3 rules).** Every job tag below is a public `ApiCallSource` constant (at most 20 characters) and is added to `ApiCallSource.Background`, so the existing background budget guard and the planner's background lane see it; each consumer lists its tags in `SourceTags`. Cost kinds are the resource-key prefixes that `api_calls.kind` stores. Each consumer's `Estimate` returns lines for both `QuotaScenario` values:

| Consumer | `SourceTags` | Cost kinds | `NormalDay` | `KvkPrepDay` |
|---|---|---|---|---|
| `intel.troops` | none of its own (the include rides on the callers' calls and tags) | `player`, `players`, `alliancefull` | 0 extra | 0 extra |
| `intel.targets-refresh` | `targets` (new `ApiCallSource.Targets`, set by the snapshot job's targets step) | `players`, `alliance`, `kingdom` | about 40 typical, 360 worst case | same (once a day; nothing speeds up on prep days) |
| `intel.members-full` | `allymembers` (new `ApiCallSource.AllianceMembers`, `AllianceMembersRefreshJob`) | `alliancefull` | 5 | 5 |
| `kingdom.page-boards` | `visitor` (existing) | `kingdom` | observed | observed (the planner uses the 7-day maximum, since visits rise on prep days) |
| `boards.capture` | `boards` (new `ApiCallSource.Boards`, the snapshot job's kingdom step) | `kingdom` | at most 10 | at most 10 |
| `kingdoms.list-record` | none | none | 0 | 0 |
| `intel.player-page` | `visitor` (existing) | `player` | observed | observed |

Site-only features (change detection, charts, roster tool, compare math, kingdom list, Δ columns) declare `CallsPerDay = 0`, `Cost = Free` so they show in the planner table. `QuotaFacts.TargetsTotal` comes from `ITargetStats.DistinctTrackedAsync`. When MightPulse is down, every page in this spec still renders from stored copies and snapshots with the standard stale notice; nothing here shows a fake zero.

---

## 8. Admin settings

All keys are registered in S2's settings catalog (`SettingsCatalog`, one static list in `Features/Intel/IntelSettings.cs`), each with English and Arabic label and help, a range and a default, and appear on **Admin > Site & security > All settings** and embedded on **Admin > Data sources > History** (existing page, gains an "Intel" section) and on a new **Admin > Community > Targets and feeds** page (`/admin/targets-feeds`, nav id `targetsfeeds`, label `Admin.Tab.TargetsFeeds`, S4-h; S8 §4.1 lists it) that embeds the groups `targets`, `changes`, `boards` and shows "N tracked, cap M".

### 8.1 Profile, charts, troops

| Key | Page | Type | Default | Meaning |
|---|---|---|---|---|
| `profile.hero_lineup_count` | History > Intel | int 1-12 | 5 | Heroes in the lineup card |
| `profile.gear_full_enhancement` | History > Intel | int 1-500 | 100 | Enhancement level at which a gear slot counts as complete (set to the game's maximum) |
| `profile.gear_slots_per_hero` | History > Intel | int 1-8 | 4 | Slots that make 100% gear completion |
| `profile.changes_shown` | History > Intel | int 3-50 | 10 | Feed rows before "Show more" |
| `profile.aka_shown` | History > Intel | int 0-20 | 5 | Former names listed (0 hides the line) |
| `chart.ranges_days` | History > Intel | int list | 7,30,90,365 | Range chips |
| `chart.default_range_days` | History > Intel | int | 90 | Range opened first (must be in the list) |
| `chart.max_points` | History > Intel | int 30-400 | 120 | Points drawn before bucketing |
| `chart.show_markers` | History > Intel | bool | true | Event dots on charts |
| `api.include_troops` | Data sources > API | bool | true | Add `include=troops` to player reads (off removes all troop badges) |
| `game.troop_types` | Game data | (S2 key) | | Defined by S2 §8.1; read here for badge order and table columns |
| `game.troop_tier_max`, `game.tc_level_max` | Game data | int | 11 / 30 | S2's keys; used for the top-tier highlight and the TC filter ceiling |
| `intel.office_table` | Game data | text | `kingdom-offices` | Slug of the table that names office ids |

### 8.2 Change feed

| Key | Page | Type | Default | Meaning |
|---|---|---|---|---|
| `changes.enabled` | Targets and feeds | bool | true | Run the detection job and show feeds |
| `changes.job_minutes` | Targets and feeds | int 5-1440 | 30 | Job interval |
| `changes.batch_rows` | Targets and feeds | int 200-20000 | 2000 | Snapshot rows per chunk |
| `changes.max_gap_days` | Targets and feeds | int 1-30 | 7 | Largest gap between two rows that may produce any event |
| `changes.power_pct` / `changes.power_min` | Targets and feeds | decimal 0.5-90 / int | 5 / 300000 | Smallest player power move that makes an event |
| `changes.kills_pct` / `changes.kills_min` | Targets and feeds | decimal / int | 10 / 100000 | Same for kills |
| `changes.alliance_power_pct` / `changes.alliance_power_min` | Targets and feeds | decimal / int | 3 / 5000000 | Alliance power swing |
| `changes.alliance_window_days` | Targets and feeds | int 7-365 | 30 | Alliance Changes tab window |
| `changes.keep_days` | Targets and feeds | int 30-1100 | 400 | Retention |
| `changes.overlap_minutes` | Targets and feeds | int 0-60 | 5 | Re-read window behind the watermark (late commits) |
| `changes.max_chunks_per_tick` | Targets and feeds | int 1-500 | 50 | Chunks per tick before the job yields |

### 8.3 Alliance, kingdom, boards

| Key | Page | Type | Default | Meaning |
|---|---|---|---|---|
| `alliance.roster_page_size` | History > Intel | int 10-200 | 50 | Roster rows per page, used only when the roster is larger than `alliance.roster_show_all_max` (fix plan §5.5) |
| `alliance.pulse.*` (`enabled`, `window_days` 7, `movers_shown` 3, `stall_percent` 0.5, `min_days` 3) | History > Intel | | | Pulse strip (fix plan §3.11) |
| `kingdom.concentration_ring_top` | History > Intel | int 5-50 | 10 | N for the concentration ring (fix plan §3.11) |
| `intel.new_week_enabled`, `intel.new_week_days` (7), `intel.new_week_rows` (5) | History > Intel | | | "New this week" (S4-l, fix plan §3.11) |
| `alliance.joined_badge_days` | History > Intel | int 1-60 | 7 | How long "Joined" and "New" show |
| `alliance.top_n_power` | History > Intel | int 5-100 | 20 | N for the top-N power figure (Alliance Championship counts 20) |
| `alliance.tc_bucket_bounds` | History > Intel | int list | 20,24,29 | Upper bounds of the TC buckets (labels derived); every `K/_DivisionStrip` on the site reads it (fix plan §3.7) |
| `alliance.power_band_count` | History > Intel | int 4-20 | 10 | Bands in the power pyramid |
| `alliance.members_full_enabled` | Data sources > API | bool | false | Scheduled members_full pulls |
| `alliance.members_full_hours` | Data sources > API | int 1-168 | 24 | Interval |
| `alliance.members_full_hour_utc` | Data sources > API | int 0-23 | 5 | Start hour (off-peak) |
| `alliance.members_full_max_alliances` / `alliance.members_full_min_watchers` | Data sources > API | int | 5 / 1 | Which alliances are pulled |
| `kingdom.top_alliances_shown` / `kingdom.top_players_shown` | History > Intel | int 3-25 | 5 / 10 | Lists on the kingdom page |
| `kingdom.composition_parts` | History > Intel | text list | hero,troop,building,research,pet,master | Parts in the composition bar |
| `kingdom.board_rows_shown`, `kingdom.board_groups`, `kingdom.concentration_cutoffs`, `ranking.power_board_slug` | (S2 sweep keys) | | | Read here, defined by S2 |
| `kingdoms.list_min_rows` | History > Intel | int 1-500 | 20 | Stored kingdoms needed before the list uses sorting |
| `kingdoms.growth_basis` | History > Intel | enum `snapshots`/`api` | snapshots | Where 7-day growth comes from when both exist |
| `kingdoms.list_cache_seconds` | History > Intel | int 30-3600 | 300 | How long the sortable kingdom list is kept in memory |
| `boards.capture_kingdoms_max` | Targets and feeds | int 0-50 | 10 | Kingdoms whose boards are kept daily (0 turns Δ columns off) |
| `boards.capture_slugs` | Targets and feeds | text list | all 26 slugs of `LeaderboardCatalog.All` | Boards whose daily capture is kept (all come in the one kingdom call) |
| `boards.delta_min_hours` | Targets and feeds | int 1-168 | 20 | Minimum age of the earlier capture used for Δ |
| `boards.keep_days` | Targets and feeds | int 2-365 | 30 | Retention |

### 8.4 Targets and compare

| Key | Page | Type | Default | Meaning |
|---|---|---|---|---|
| `targets.max_per_user` | Targets and feeds | int 1-1000 | 50 | Targets per user |
| `targets.max_per_user_by_plan` | Targets and feeds | json map | `{"supporter":200}` | Larger caps for a plan (tier-ready) |
| `targets.note_max_chars` | Targets and feeds | int 0-1000 | 300 | Note length (0 disables notes) |
| `targets.suggested_groups` | Targets and feeds | text list | KvK opponent, Recruit, Rival | Group names offered to new users (resource-key aware per language) |
| `targets.tracked_players_cap` / `targets.tracked_alliances_cap` / `targets.tracked_kingdoms_cap` | Targets and feeds | int | 300 / 40 / 20 | Distinct entities the daily job refreshes |
| `targets.alert_pct_default` / `targets.alert_min_power` | Targets and feeds | decimal / int | 5 / 500000 | Default alert threshold and floor |
| `targets.alert_roster_max_per_day` | Targets and feeds | int 1-100 | 10 | Roster alert rows per alliance per day |
| `targets.alerts_per_user_per_day` | Targets and feeds | int 1-500 | 30 | Pushed alerts per user per day |
| `targets.alerts_keep_days` | Targets and feeds | int 1-365 | 30 | Alert retention |
| `targets.alert_max_age_days` | Targets and feeds | int 1-14 | 2 | Events about older days never alert (back-fill, catch-up) |
| `targets.add_many_max` | Targets and feeds | int 1-200 | 50 | Most ids one "Track selected" post may add |
| `targets.tracked_cache_seconds` | Targets and feeds | int 10-3600 | 60 | Life of the alert matcher's tracked-entity set |
| `targets.dead_after_days` | Targets and feeds | int 7-365 | 30 | Days without data before "No data" chip |
| `compare.players_max` / `compare.alliances_max` | History > Intel | int 2-10 / 2-6 | 6 / 4 | Slots |
| `compare.alliance_top_add` | History > Intel | int 1-10 | 3 | Members added by the "My alliance" chip in player mode |
| `compare.top_n_power` | History > Intel | int 5-100 | 20 | Top-N row in alliance compare |

### 8.5 Feature keys (Admin > Members > Feature access)

| Key | Default | Notes |
|---|---|---|
| `player.troops` | signed-in | Troop badges and the roster Tier column; can be tier-assigned |
| `history.changes` | signed-in | Change feeds on player and alliance pages |
| `alliance.roster-export` | signed-in | CSV download |
| existing: `history.view`, `history.watchlist`, `history.quiet`, `player.heroes-gear`, `player.location`, `player.compare`, `alliance.compare`, `kingdom.browse-other` | unchanged | `history.watchlist` is **kept** (review fix) and now means "the Featured list": the Home feed source for signed-out visitors (`HomeFeedService`) and the read-only Featured list. It is not copied into `intel.targets`, which is a different, personal tool with its own default |
| from S1: `player.shield-burn`, `alliance.shield-burn`, `kingdom.view`, `intel.targets`, `alliance.officer-views` | S1 defaults | used as described |
| from S2: `insights.verdicts`, `insights.percentiles`, `insights.projections`, `insights.anomalies` | S2 defaults | used as described |

Each new key gets `Feature.<key>.Name` and `.Description` in English and Arabic. `FeatureDefinition` metadata (group Intel; none previewable; `player.troops` no sensitivity).

---

## 9. Access and privacy

| Thing | Rule |
|---|---|
| Opt-out (M3) | Every list in this spec carries `[ListsPlayers(...)]` and takes `IPlayerPrivacy`: `ChangeFeed` (Feed, drop), `RosterTool` (Roster, mask: row stays in totals, shows "Hidden player", cannot be selected, exported or linked), `RosterCsvExporter` (Export, drop), `KingdomPageService` top players (Board, mask), `BoardDeltaService` (Board, mask), `CompareService` (Compare, drop with the "{n} hidden" line), `TargetStore` (Target, drop), `ProfilePeers` (Profile, drop). S1's `PrivacyCoverageTests` must pass with these. The detector never writes events about an opted-out uid; the `PlayerOptedOut` handler deletes stored events, troops, targets, alerts and scrubs board captures. |
| Sensitive data | Shield and burn only through `ISensitiveData` with the key of the surface (`player.shield-burn` profile, `alliance.shield-burn` roster); the view model holds a `ShieldState`, never raw times. Location only behind `player.location`, including the `moved_city` event. Share cards, CSV, the copy summaries, alerts text, push and Discord output never carry shield, burn or location (the builders use `PublicPlayer.From`). |
| Preview | Section 4.9. No roster, feed, chart data, shield, troops or targets in a preview. Stored data only; no API call. |
| Targets | Private to the user. Notes are never shown to others. Featured entries are public by design (the owner chose them). Officer-shared target groups are Q2 (A25). |
| Anomaly wording | Neutral ("troops lost, or the account was reset"). Anomaly flags are gated by `insights.anomalies`. |
| Names in the feed | Former names appear only on the page of a player who has not opted out. |
| Data stored | New personal-ish stores: `change_events` (public game facts), `player_troops` (public game facts), `user_targets`, `user_target_groups`, `target_alerts` (personal, cascade-deleted with the account), `board_captures` (public rank facts). All listed for the privacy page (S8) and the data-reset classification. |
| Privacy catalog (S8 M2) | Each PR adds its `StoreDescriptor`s: S4-a `change_events` (Table, group players, retention `setting:changes.keep_days`); S4-c `player_troops` (players, until-removed); S4-g `board_captures` (players, `setting:boards.keep_days`); S4-h `user_targets`, `user_target_groups`, `target_alerts` (Table, group activity, SignedIn, retention account and `setting:targets.alerts_keep_days` for alerts, `UserClearable` true, `InExport` true) with one `IPrivacyStore` `TargetsPrivacyStore` that counts and clears all three for a user. The old `watchlist` table stays as the owner's Featured list (descriptor "not personal": the owner's own public picks). Stored user text: target notes and group names are the user's own text, not translated, so no `ILocalizedTextSource`; `targets.suggested_groups` uses resource keys. |
| Abuse | Add, edit and remove are POST with antiforgery, per-user limits (`RateKeys.For`), cap enforced server side, ids validated. CSV cells beginning with `=`, `+`, `-`, `@` are prefixed with `'` (formula injection). Fragments are rate limited. |

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down | All pages render from stored copies and snapshots with the stale notice; targets refresh and members_full skip and log; the live refresh button shows the existing error. |
| Troops block missing or unreadable | Badges show "Troop tiers not available yet"; the roster Tier column shows an empty cell; sorting puts them last; nothing is zero. |
| Shield data old | "May have changed" (S1 rule). Unreadable end time: no badge. |
| Snapshot gaps | Charts break the line; verdicts say "Not enough history yet"; the detector produces no event across a gap longer than `changes.max_gap_days`. |
| Player renamed | History is by `uid`; the feed shows the rename; name history lists former names; search and links use governor id. |
| Player transferred | `transfer` event; alliance membership events follow; charts continue (series by uid); S2 labels it "moved", not an anomaly. |
| Alliance renamed or tag reused | History is by `aid`; the feed shows `alliance_renamed`; a reused tag in another kingdom is a different `aid`. |
| Roster incomplete (short page) | No join or leave events are produced (existing rule); the roster tab shows the "{n} of {total}" notice. |
| Alliance with no stored history | Changes, Growth and History tabs show the empty state; Roster works from the live read. |
| Kingdom without a snapshot | Kingdom page works from the live read; chart empty state; list falls back to the API page. |
| Board capture missing | Δ columns hidden with the explanatory line. |
| Detection job behind | `changes.job_minutes` catch-up processes chunks until the watermark reaches now; the feed simply lags; status visible on Admin > History as "Changes up to {time}". |
| Corrected snapshot the same day | The event row is updated in place (unique key), no second alert (alerts keyed by event id). |
| Target deleted data (alliance disbanded, player gone) | Chip "No data for {n} days"; never auto-removed. |
| Cap lowered below a user's count | Existing targets stay; adding is blocked with the cap message. |
| Account deleted | Targets, groups, alerts cascade. |
| Tracked-set cap reached | Extra targets are marked "Not refreshed daily"; the admin Targets page shows "N tracked, cap M" in amber. |
| Very large alliance or many selected rows | Selection capped by the compare maximum; CSV streams rows (no full buffer). |
| Arabic digits in filters | Normalised to ASCII digits before parsing (same helper S3 uses). |
| Concurrent edits to a target | Last write wins per field; `updated_utc` shown; duplicate adds hit the unique key and return the existing target. |
| Wrong `tab` or chart parameters | Fall back to defaults; never an error page. |
| Old links | `/players/compare`, `/alliances/compare` 302 to `/intel/compare`; `/watchlist` and `/history/quiet` redirect (S3 rows); `?open=history` is ignored (history is open). |

---

## 11. Acceptance checks and test plan

### Acceptance (testable)

Profile and charts
1. A player with 30 days of snapshots shows one to three verdict lines, a trend chip, a kingdom rank beside Power, Kills and TC, and the chart on Power by default; Kills and TC tabs switch; a 365-day chip is hidden when retention is 90.
2. A series with 300 points draws at most `chart.max_points` points and keeps the minimum and maximum of every bucket.
3. A player with shield data and an audience that allows it sees "Shield until HH:MM UTC" with "as of"; a visitor below the audience sees no timestamp anywhere in the HTML (view source test); a copy older than `sensitive.shield_max_age_minutes` shows "may have changed".
4. Troop badges render from a recorded real `include=troops` fixture; with `api.include_troops` off no badge and no include is sent (fake client asserts the query string). **Measure**: a one-off test run against the live API records the call cost with and without the include; the result is written in the PR and, if different, in the quota consumer.
5. The hero lineup shows the top 5 by power, null power last, and gear completion "3/4 slots" for a fixture with three slots at or above `profile.gear_full_enhancement`.
6. A rename, an alliance move and a transfer in fixtures produce exactly one event each, once, and the profile feed lists them; `moved_city` is hidden without `player.location`.

Alliance
7. The roster tool filters by text, rank, TC and tier, sorts by every column with nulls last, pages, and returns the same rows with scripts off.
8. The 7d Δ column equals `HistoryMath.Change` of the member's power series; "n/a" without a baseline; the median line is the median of the filtered set.
9. Selecting 7 members disables Compare with the "Pick at most 6" text; Compare with 3 opens `/intel/compare` with the three ids.
10. CSV contains only the listed columns, no opted-out member, and neutralises `=cmd` cells.
11. The Quiet tab shows the same three groups the old page showed for the same alliance, and `/history/quiet?a=K/TAG` lands on it.
12. A complete roster diff gives `member_joined` and `member_left`; an incomplete one gives none; a rank 3 to 4 change gives `member_promoted`.

Kingdom, list, boards
13. The kingdom page shows 5 alliances and 10 players without opening a fold, the composition bar sums to 100% of the parts, a missing part is named, and the KvK opponent chip appears only with a pairing.
14. The kingdom list sorts and filters on stored rows, and falls back to the API page when fewer than `kingdoms.list_min_rows` kingdoms are stored.
15. After two captures 24 hours apart a board shows score and rank Δ and "new"; with one capture the columns are hidden.

Targets and compare
16. Anyone signed in can track a player, alliance and kingdom; a 51st target is refused with the cap message; a supporter plan user may add up to the plan cap; the owner sees "Feature on Home".
17. A `power_down` event of 8% on a tracked player with default settings creates one `target_alerts` row and one `TargetAlertRaised`; running the detector again creates none; a user threshold of 10 creates none; an opted-out player creates none.
18. Opting a player out deletes their events, troops, targets and alerts and scrubs captures (integration test).
19. Compare of 3 players marks the best value per row, no mark on ties, "Not available" cells are skipped; compare of 2 alliances shows the S2 verdict and "Even fight" within the band.
20. Previews: with the wall on and `player.lookup` at `preview`, an anonymous player, alliance and kingdom link returns 200 with the preview content and no roster, shield, troops or feed in the HTML.
21. Arabic keys exist for every new resource key; the roster, targets table and compare render RTL without clipped text at 390 px.

### Test plan

| Level | Tests |
|---|---|
| Unit | `ChangeDetector` rules (every kind, gaps, first row, thresholds), `RosterQuery` (filters, sorts, nulls, median), `BoardDelta`, `PlayerCompare` and `AllianceCompareBuilder` winners and ties, chart point reduction and SVG path, hero gear completion, composition shares, CSV escaping, alert matcher rules, `TroopsDto` mapper on fixtures, kingdom list parser (`1.5B` input), settings ranges |
| Integration (`SiteFactory`, kingshot_test database) | migrations; recorder writes `alliance_rank`, `loc_hash` (never coordinates), kingdom list rows and `player_troops`; detector idempotence and watermark; opt-out handler; targets CRUD, caps by plan, cascade; snapshot job tracked-set union and caps; board capture and Δ; gate matrix on every tab and fragment; preview pages with zero API calls (fake client counts); `/watchlist` and compare redirects |
| Architecture | `[ListsPlayers]` on every list class (S1 test); no view model of a public builder references `ISensitiveData`; quota consumers exist for every new endpoint use |
| Script tests (Node) | chart tooltip, roster form auto-submit and fragment swap, selection bar counts |
| Journeys (Playwright, phone and desktop, English and Arabic, test database) | open a profile and switch chart tab and range; filter a roster, select three members, compare them; track a player from search, edit its note, see an alert on the targets page; sort the kingdom list on phone through the filter sheet; open a shared link signed out and see the preview, sign in and land on the full page |
| Accessibility | chart `aria-label` and data table, tab roles, selection bar announced, 44 px targets, best-value mark is not colour-only |

Run with `--artifacts-path .testbuild` and `MaxParallelThreads=2` (project memory); no real-time sleeps (fake clock, `Eventually`).

---

## 12. Delivery: ordered PRs (one per feature; stacked where migrations chain)

Sizes: S up to 2 days, M up to a week, L up to 3 weeks. The owner merges; merging deploys. Each PR goes through the Codex review loop.

| # | PR | Size | Depends on | Contents |
|---|---|---|---|---|
| 1 | **S4-a: snapshot columns and change detection** (A3, A4 backend) | M | S2 settings catalog and insight math | migrations 5.1 and 5.2 (including the `recorded_utc` columns, measured on a production-size copy), recorder changes (alliance rank, location hash, kingdom list copies, kingdom columns), `ChangeDetector` with the keyset and `LATERAL` reads, job (in `JobNames`), `IChangeFeed`, opt-out handler (needs S1 PR 7 event), Admin > History status line, tests. Migration chain starts here |
| 2 | **S4-b: chart component** (A5) | M | PR 1 for markers (works without) | `Intel/_Chart`, fragments, settings, script, history tabs, replaces `HistoryViewComponent` charts on all three pages |
| 3 | **S4-c: troops** (A2) | S | S1 (key), PR 1 migration order | `PlayerIncludes.Troops`, `TroopsDto`, fixture capture and cost measurement, `player_troops` migration 5.3, badges, `api.include_troops`, quota consumer |
| 4 | **S4-d: player profile** (A1, A6, A9, A11) | L | S1 (sensitive, privacy, preview), S2 engine, PRs 1 to 3, **DC-9** (game art) | verdict block, rank chips, badges (shield, office, language, troops), peers, hero lineup and gear completion, history and changes sections, name history, actions row, preview content, `kingdom-offices` table, settings |
| 5 | **S4-e: alliance tabs and roster tool** (A19, A20) | L | PRs 1 to 3, 4 for shared parts, S2 engine, **DC-10** (hero and roster-first layout) | pulse strip (fix plan §3.6), sort carried into CSV and copy summary, tabs, roster query, columns, selection bar, CSV, copy summary, Quiet absorbed, Growth tab, settings for buckets, S3 redirect row `/history/quiet` moved to Active |
| 6 | **S4-f: kingdom page and list** (A14, A16) | L | PR 1 (columns), S2 engine, S5 `IKvkOpponent` (chip hidden until then) | top lists, composition bar, health verdict, chart, list from stored rows with fallback, filters, preview content |
| 6b | **S4-l: New this week** (fix plan §3.8) | S | PR 6, PR 1 (S4-g optional: the "new in the top 10" group shows once board captures exist) | kingdom page section, sources, opt-out, settings `intel.new_week_*`, tests; no migration, no API call. Can slip |
| 7 | **S4-g: boards with changes** (A17) | S | PR 6 | migration 5.5, capture from kingdom copies (passive) and the snapshot job's kingdom step for the home kingdom and KvK opponent (kingdom targets join with PR 8), Δ columns, search and filters in board, quota consumer |
| 8 | **S4-h: My targets** (A24) | M | S1 (`intel.targets`), PR 1, S3 shell | migration 5.4 (all three tables), store, `IMyTargets` (without alerts), `ITargetStats`, Track button and `_RowActions`, `/intel/targets` list, notes and groups, snapshot job union and caps (players, alliances, kingdoms), Featured menu item, S3 redirect row `/watchlist` moved to Active, quota consumer |
| 8b | **S4-k: target alerts** (A24, split out in review: PR 8 was too large for one review) | M | PR 8 | `TargetAlertMatcher` with the tracked set, `target_alerts` writes and prune, `TargetAlertRaised`, alert settings in the edit sheet, alerts panel, kingdom power alerts, `IMyTargets.AlertsAsync` returning the `TargetAlert` record (6.3), `Intel/_ChangeRow` if S4-d has not added it, Home alerts source |
| 9 | **S4-i: compare** (A23) | M | PRs 3, 5, 8 for chips; S5-c (`GetManyAsync`) | `/intel/compare` for players and alliances, picker, winners, overlay chart, redirects of the old compare routes |
| 10 | **S4-j: scheduled members_full** | S | PR 5 | `AllianceMembersRefreshJob`, settings, quota consumer; roster extras read the stored copies. Off by default |

Merge order: 1, then 2 and 3 in parallel, 4, 5, 6, 6b (S4-l, any time after 6), then 7 and 8 in parallel, 8b, 9, 10. These are S4-a to S4-l in the global order of `2026-12-06-q1-index.md` (S4-k is new from the review and has its index row after S4-h; S6's `NotifyOnTargetAlertRaised` is PR S6-10, which depends on S4-k, not S4-h). S4-k adds no migration. Migrations: S4-a 0068 and 0069, S4-c 0073, S4-d 0077, S4-h 0083, S4-g 0086 (S4-h is numbered before S4-g because it is ready first in the global order; renumber at merge only if the order changes).

---

## 12a. Changed by the design critique fix plan

| PR | Change |
|---|---|
| S4-d | portraits and gear through `K/_GameArt` (DC-9 dependency); power once; gear column collapses when all "Not available" |
| S4-e | DC-10 hero and roster-first layout kept (DC-10 dependency); pulse strip; sort carried into CSV, copy summary and share; Quiet tab is the target of the roster's "Quiet: n" chip; TC spread as `K/_DivisionStrip` |
| S4-f | concentration ring (`K/_Ring`), division strip, rank ranges with units |
| S4-l (new) | "New this week", S, Can slip, after S4-f |

## 13. Owner check

One item, and only because it is a game fact I cannot verify from the repo: **confirm the game's maximum hero-gear enhancement level and the troop tier maximum** (defaults 100 and 11). They only change how "gear complete" and "top tier" are drawn, both are settings, and a wrong value is visible and harmless, but the numbers in the first release should be right.

## Interfaces this spec provides or expects

| Interface | Provided by | Used by |
|---|---|---|
| `IMyTargets`, `TargetSummary`, `ITargetStats`, `TargetAlertRaised`, route `/intel/targets`, `Intel/_RowActions`, `Intel/_ComparePicker`, `/intel/compare` | S4 | S3 (Intel page, menu), S2 (quota facts), S6 (alert handler), Home (batch I) |
| `Intel/_Chart`, `Intel/_VerdictLines`, `Intel/_ChangeFeed`, composition bar partial, `BoardDelta` | S4 | S5 (dossier and prep boards may reuse) |
| `TargetAlert` (6.3), `Intel/_ChangeRow` and the `.k-feed` timeline classes (4.1) | S4 (S4-k; `_ChangeRow` from S4-d or S4-k) | S9 Home (S9-d alerts section) |
| `IChangeFeed` (incl. `ByIdAsync`), `ChangeEventRecorded` | S4 | S6 (alert text), S5 (dossier "recent changes", optional) |
| `IInsightEngine`, `InsightMath.IsAnomalyPair` (pair test of the drop/jump rule), `ISettings`, `IQuotaConsumer`, `IGameData` | S2 | S4 |
| `IMeAccessor`, `IAccessService`, `[Previewable]`, `PreviewContent`, `ISensitiveData`, `IPlayerPrivacy`, `[ListsPlayers]`, `PlayerOptedOut` | S1 | S4 |
| `UnifiedSearch` suggest endpoint, `/intel/compare` shell, redirect rows | S3 | S4 (moves rows `/watchlist`, `/history/quiet` to Active) |
| `IKvkOpponent`, `StoredResourceStore.GetManyAsync` | S5 | S4 |
| `K/_CopyForChat` (`ChatShareRef`), `IChatShareSource` (S4 registers `player-card`, `alliance-roster`, `kingdom-card`, `compare`), handler for `TargetAlertRaised` | S6 | S4 |
