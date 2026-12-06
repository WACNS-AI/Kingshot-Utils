# Q1 S2: Schedule model, insight engine, quota planner, settings sweep, game-data tables

- Date: 2026-12-06
- Status: Draft for review
- Roadmap IDs: J1 (schedule half), J2, J5, J7, E4 (start), C10 (mapping data and job), A6/A7/A26 (math only)
- Overhaul plan sections: §3 F3, F4, F6, §6; touches §4.9 and §4.13 as data providers only
- Depends on: `2026-12-06-q1-s1-me-and-access-design.md` (Me context, opt-out filter, feature keys, access levels)
- Used by: S9 Home (`SeriesInsight` kingdom comparison, schedule, settings; retires `home.war_room.*` by the §6.4 retired-key rule), S3 (search reads settings), S4 (insights, quota consumers, game data), S5 (insights, schedule KvK days, quota), S6 (schedule domain events), S7 (schedule pages read `IScheduleService`), S8 (needs-you queue reads unmapped events and quota status)

This spec is the foundation under four later specs. It builds engines and data, not pages. The only new
pages are admin pages (quota planner, all settings, game data, schedule mapping).

---

## 1. Goal and success checks

When this ships:

1. Any code can ask one service, `IScheduleService`, "what is on, and what is next" and get API events, owner
   events, Bear Hunts, KvK days and the daily reset in one sorted list, with time zones and recurrence handled.
2. An API event named "Bear Hunt" can be mapped in admin to the Bear Hunt event type, and its sign-up event
   and Hunt record then create themselves.
3. Any page can ask `IInsightEngine` for 1 to 3 verdict lines, sparklines, a percentile, a projection and
   anomaly flags for a player, alliance or kingdom. Every threshold is an admin setting.
4. The owner opens Admin → Quota planner and sees, per feature, the endpoint, parameters, frequency and
   estimated daily calls, against the real key capacity. Turning a feature on first shows the check. The
   planner never switches anything off by itself.
5. Every hardcoded value in §6 of the overhaul plan, plus the extras found by grep, is a setting with a key
   and a default. The owner finds any setting from one searchable page.
6. The Advisor cost tables live in the database as admin-editable game-data tables, with source and
   "checked on". `AdvisorUpgradeCatalog.cs` is deleted.

Success checks (testable, repeated in §11): the unit tests for formulas pass; with a stored fixture the
schedule list equals a golden file; the quota page total equals the sum of its lines; no `const` from the §6
list remains in code (an architecture test greps for the listed names).

---

## 2. Current state (what is wrong)

### 2.1 Schedule
| Where | What it does | Problem |
|---|---|---|
| `Features/Events/GameCalendarService.cs` | Merges owner events and repeat-rule starts into `CalendarItem` | Owner events only; `MaxItems = 30` and a 1–60 day clamp hardcoded |
| `Features/Events/EventsService.cs`, `Views/Events/*` | Lists API events by category | A separate list; never merged |
| `Features/Home/WarRoom.cs` (`WarRoomBuilder`) | Merges calendar and API events for Home tiles | Own merge logic; mode and tile rules hardcoded |
| `Features/Home/HomeViewModels.cs` (`UpcomingEvents`) | Picks next 5 API events | Own merge; `Take = 5` |
| `Features/Mood/SiteMood.cs` (`IMoodSources.EventOpenAsync`) | Is an owner event open | Own check |
| `Features/Events/EventType.cs` (`RepeatRule`) | Every N days at the UTC time of `FirstUtc` | UTC only: an alliance that meets "Saturday 20:00 Riyadh" drifts when its zone changes; no weekdays |
| `Features/Events/EventScheduleJob.cs` | Creates events from rules, raises `EventStartingSoon` | Only owner events get reminders; nothing handles the event |
| `Features/BearHunt/*` (`bear_hunts.event_id`) | Hunt may link to an event | The link is manual |
| `MightPulse/Dtos/KvkDtos.cs` (`KvkDayScoreDto`) | KvK days with `BeginTs`/`EndTs` | Used by `KvkService` and `HomeRefreshJob.KvkRunning` only |

There is no mapping from an API event to an event type, so an owner builds every sign-up by hand.

### 2.2 Insights
`Features/History/HistoryMath.cs` has `Change`, `Baseline`, `PossiblyInactive`, `Quietness`, `Renames`.
`HistoryService` builds `PlayerHistoryVm` / `AllianceHistoryVm` / `KingdomHistoryVm` with 7 and 30 day changes and
`Windows`, `TrendDays`, `RankingSize` as consts. There are no growth rates, labels, percentiles,
projections, anomaly flags or verdict text. `kingdom_snapshots` holds only power, player and alliance
counts. Pages show numbers; the reader does the analysis (overhaul §1, problem 1).

### 2.3 Quota
`MightPulse/QuotaGovernor.cs` and `ApiKeyPool` spend calls safely at run time. `ApiCallLog` records every
call with source, kind, key and `remaining_day`. `Features/AdminData/QuotaForm.cs` and the API usage page edit
reserves and caps. Nothing projects the cost of a feature before it is on. Roadmap §3 says plan new pulls
in J5 first; J5 does not exist.

### 2.4 Settings
`Settings/SiteSettings.cs` is one 856-line record stored as one JSON row (`site_settings`, id 1) by
`SiteSettingsService`. Each page has a hand-written form and validation (`AdminController.SaveSettings` has
about 100 lines of range checks). Problems:
- Saving writes the whole blob, so two admin tabs saving at once can overwrite each other.
- Adding a setting needs a record property, a form field, a validation line and a view row.
- Many rules are still constants: see §8.2 for the full list with file references.

### 2.5 Game data
`Features/Advisor/AdvisorUpgradeCatalog.cs` (138 lines) holds Town Center 25–30, Embassy, Academy and
training-building cost tables, checked 2026-11-27 from kingshotdata.com. `AdvisorPlan.cs` lines 74–77 hold
the 100,000,000 / 21,000,000 / 5,200,000 Town Center 26 gap (line 54 holds `KvkStages = 5`). `AdvisorStrategy.KvkActivities` and the
`Advisor.KvkStage.1–5` strings hold KvK day themes. `AdvisorAccount.Troops` is `Range(1, 11)`. Updating any
number needs a code change and deploy.

---

## 3. Design overview

```
                +-------------------------+
 Settings ----> | ISettings + Catalog     |  (§8) every threshold below
                +-------------------------+
 stored copies, snapshots (no API calls)
        |                   |                    |
        v                   v                    v
+---------------+   +----------------+   +--------------------+
| IScheduleService| | IInsightEngine |   | Quota planner      |
| (§4,§6.1)      |  | (§5,§6.2)      |   | (§7)               |
+---------------+   +----------------+   +--------------------+
        |                   |                    |
  S7 pages, Home,     S4/S5 pages,        Admin switch-on checks
  S6 reminders        Home cards          and every new API call
```

Rules for all three engines:
- Read stored data only. They never call MightPulse. Zero API cost (§7 states this per call site).
- Never use `online`, `last_active_at`, `last_login`.
- Honour player opt-out through S1's opt-out filter (§9).
- Return "not available" (null or an explicit status), never 0, for missing data (house rule in `HistoryMath`).
- No user text is built in code. Engines return resource keys and typed arguments; views format them in the
  visitor's culture (English and Arabic now, any language later, RTL aware).

---

## 4. User-facing surface

This spec adds no public page. It adds four admin pages and one admin fragment.

### 4.1 Admin → Data sources → Quota planner (`/admin/quota`)
Desktop layout, top to bottom:
1. **Capacity strip.** Keys in the pool (count, Mighty or free), per-minute capacity, daily capacity, and
   today's use. Source: `ApiKeyUsageService` (`/v1/usage`, free).
2. **Budget bar.** One stacked bar for 24 hours: visitors (observed), background, crawler, planned features.
   A marker at the headroom limit (setting `quota.headroom_percent`).
3. **Plan table.** One row per feature consumer.

| Column | Content |
|---|---|
| Feature | Name (resource), switch state |
| Calls | Endpoint and parameters, for example `GET /kingdoms/{kid}/kvk/scores` |
| Runs | "every 5 min while a battle day runs, every 6 h otherwise" |
| Est. per day | Two numbers, "normal day" and "KvK prep day", with "observed 7 d: 188" beside them |
| Cost | Charged, Free, or Free follow-up |
| Share | % of daily capacity |

4. **What-if.** Tick or untick features and press "Recalculate". Nothing is saved. The bar and the verdict
   update (server rendered).
5. **History.** A small table, last 14 days: planned vs observed per day (from `quota_plan_days`).

Phone: the table becomes cards (feature name, est. per day, share bar). The capacity strip stacks.

States:
| State | Text |
|---|---|
| Loading usage | "Reading key limits…" |
| Usage check failed | "Could not read key limits. Showing the last known capacity from {time}." |
| No keys | "No active API key. Estimates are shown, but nothing can be checked against capacity." |
| API disabled (`MightPulseApiEnabled` off) | "The MightPulse API is switched off. Planned calls are not being spent." |
| Plan fits | "Plan fits: {planned} of {capacity} calls a day ({percent}%)." |
| Tight | "Tight: {percent}% of capacity. Visitors keep {reserve} calls." |
| Over | "Over budget by {n} calls a day. You can still switch it on; this is recorded." |

### 4.2 Switch-on check (fragment on every feature toggle that has a consumer)
When the owner turns on a feature (or lowers an interval) the form first shows a panel before saving:

> **Quota check for "Live KvK prep boards"**
> Adds about **116 calls on a live prep day, 0 on other days** (`GET /kingdoms/{kid}/kvk/ranks`, two lanes, every
> 30 minutes and every 10 minutes in the last 2 hours of a prep day; S5 consumer `kvk.live-ranks`).
> Plan after: **49%** of capacity (was 48%). [Switch on] [Cancel]

If the result is Over, the button reads "Switch on anyway" and a note says it will be written to the audit
log. The panel is `Views/Shared/_QuotaCheck.cshtml`, filled by `IQuotaGate` (§6.3).

### 4.3 Admin → Site & security → All settings (`/admin/settings/all`)
- A search box (matches key, label, help, in EN and AR). It covers catalog keys and the legacy `SiteSettings`
  properties (§6.4 "Two stores, one rule"); a legacy row is read-only and shows "Edit on {page}".
- Groups (Home, Alliances, Kingdoms, History, KvK, Schedule, Events, Insights, Quota, Game, API, Admin lists…)
  as folds.
- Each row: label, key (small, monospace), input by type, default beside it, "modified" dot, "Reset to
  default" link, last changed by and when.
- A "Modified only" toggle, "Export modified (JSON)" and "Import" (shows a diff before applying).
- Feature pages embed their group with a tag helper `<settings-group name="insights" />`, so owners edit
  settings where they belong. S8 places this page in the admin menu.

States: loading is server rendered (no spinner). Empty search: "No setting matches '{q}'." Validation error:
the field shows "Must be between {min} and {max}" and nothing in the form is saved. No access: the admin
login page, as for every admin page.

### 4.4 Admin → Community → Schedule mapping (`/admin/schedule-mapping`)
- Table of mappings: pattern, match kind, category, event type, "create sign-up event", "create Hunt",
  lead minutes, enabled, up/down order.
- "Unmapped API events" fold: every API event name seen in the last 30 days that no mapping matches, with
  count and last seen, and an "Add mapping" button that pre-fills the pattern.
- "Test": type an event name, see which mapping matches.

Empty states: "No mappings yet. Unmapped events are listed below." / "Every API event seen is mapped."
Wording of the help text: "A mapping turns an event from the game's calendar into one of your event
types, so its sign-up page and its Hunt record are created for you."

### 4.5 Admin → Game data (`/admin/game-data`), first version
- List of tables: name, rows, source, "checked on", status (Ok, Never checked, Older than {N} days).
- Table page: editable grid (inline add row, edit, delete), "Source" and "Checked on" fields above the grid,
  "Import CSV", "Export CSV", "History" (last 20 changes).
- Warning banner when "checked on" is older than `gamedata.stale_after_days`.
- Empty table: "This table has no rows. Import a CSV or add rows by hand."

Public display of source and checked-on is done by the pages that show the data (S4 calculators, Advisor):
they call `IGameData.SourceOf(table)`, which returns the strings.

---

## 5. Insight engine: formulas and thresholds

All numbers in `[brackets]` are admin settings (§8.1 lists key, default and range). Defaults here are decisions.

### 5.1 Inputs
- Player series: `player_snapshots` (power, kills, tc_level by `uid` and `day`).
- Alliance series: `alliance_snapshots` (power, member_count) and `alliance_roster_days`.
- Kingdom series: `kingdom_snapshots` (power, player_count, alliance_count), extended (§9 of data model, 6.2)
  with composition columns.
- "Today" is the UTC date. A point is usable only if non-null. The tolerance is the existing
  `history.baseline_tolerance_days` (`SiteSettings.HistoryBaselineToleranceDays`, default 3).
- Quality gate: an entity needs at least `[insights.min_points]` = 4 usable points spanning at least
  `[insights.min_span_days]` = 7 days, else its trend is `Unknown` and the verdict says "Not enough history
  yet ({days} days stored)".

### 5.2 Growth
For a metric series, window `w` days, using `HistoryMath.Baseline` and the latest usable point:

- `cur` = latest point, `base` = baseline point, `gap` = `cur.Day − base.Day` in days (real gap, not `w`).
- `delta = cur − base`.
- `growth_pct_week = ((cur / base) ^ (7 / gap) − 1) × 100` when `base > 0` and `gap ≥ 1`; else null.

Compound weekly rate is used for every window so 7 d and 30 d numbers compare. For `gap = 7` it equals the
simple percentage.

### 5.3 Trend label
Let `g` = `growth_pct_week` over `[insights.trend_window_days]` = 14 (falls back to 7 if only 7 days exist).
Let `g_prior` = the same over the window just before (days 14–28 ago; null if missing).
Thresholds depend on entity kind (rows `player`, `alliance`, `kingdom`), all in percent per week:

| Kind | surge | grow | drop | Why |
|---|---|---|---|---|
| player | 4.0 | 1.0 | −2.0 | Single accounts move fast |
| alliance | 2.5 | 0.5 | −1.5 | Averages out members |
| kingdom | 1.5 | 0.3 | −1.0 | Slow aggregate |

Label rules, first match wins:
1. `Dropping` if `g ≤ drop`.
2. `Surging` if `g ≥ surge`.
3. `Stalling` if `g_prior ≥ grow` and `g < grow` and `g > drop` (it was growing, it no longer is).
4. `Growing` if `g ≥ grow`.
5. `Flat` otherwise.
6. `Unknown` when the quality gate fails.

Relative framing (player, alliance and kingdom; players added for S9 Home): when the baseline table has a median for the same kingdom,
entity kind and metric (`insight_baselines`, §6.2), add a comparison: `rel = g − median_g`. The same rule runs for the 7-day and the
30-day window (`g` and `median_g` both over that window, `window_days` 7 or 30) and is exposed on `SeriesInsight` (§6.2). Wording: "faster than the kingdom
median (+1.4 points)" when `rel ≥ [insights.relative_margin_points]` = 0.5; "slower…" when `rel ≤ −margin`;
"in line with the kingdom" otherwise. A median is used only when its `sample_count ≥ [insights.median_min_samples]` = 5.

### 5.4 Percentile in kingdom
Goal: "top 4% of Kingdom 240 by power".

Source order (first that qualifies; the chosen one is returned as `Basis`):
1. **Snapshots.** `insight_baselines.value_quantiles` (101 numbers, q0..q100) for `(kid, 'player', metric, latest day)`,
   valid when its `coverage = sample_count / kingdom player_count ≥ [insights.percentile_min_coverage]` = 0.6
   and the baseline day is at most `[insights.percentile_max_age_days]` = 3 old. The sample is each player's latest
   `player_snapshots` row within the last `[insights.percentile_sample_days]` = 7 days whose `kid` is this kingdom
   (not one single day: the snapshot job only covers the home and watched alliances, and the crawler spreads a kingdom
   over several days, so one day alone would almost never reach the coverage bar). Opted-out players are left out.
   `pct` = linear interpolation of the entity's value in the quantile array (0 to 100).
2. **Board.** The kingdom's stored `personal_power` board (setting `ranking.power_board_slug`) holds the top
   100. If the player is on it at rank `r` and `N = player_count`: `pct = 100 × (1 − (r − 0.5) / N)` (mid-rank).
   If not on it: `Basis = Board`, `pct = null`, flag `OutsideTop100`.
3. **None.** `pct = null`.

Display: `top = max(1, ceil(100 − pct))`. Show "Top {top}%" when `top ≤ [insights.percentile_top_cutoff]` = 50,
otherwise "Above {floor(pct)}% of players" (never "bottom X%", a house wording decision: no shaming). The
basis note reads "Based on {n} of {N} players we track."

Percentile in alliance is a rank: `rank = 1 + count(members with value > own)`; text "#7 of 98".

Neighbours ("players like you", A6): in the same kingdom snapshot day, the nearest `[insights.neighbour_count]` = 2
players by power on each side that are not opted out. Returned with name, power, rank gap. Not shown when the
snapshot basis is unavailable.

### 5.5 Projection ("passes [TAG] in about 11 days")
Linear model on the last `[insights.projection_window_days]` = 14 days:
- `slope = (cur − base) / gap` per day, for the entity (`a`) and for the target (`b`).
- The target is the next entity above in the same ranking (player: next in alliance, then kingdom; alliance:
  next in kingdom) or a caller-given target.
- `t = (b_cur − a_cur) / (slope_a − slope_b)` days, only if `a_cur < b_cur` and `slope_a > slope_b`.
- Stability test: the same inequality `slope_a > slope_b` must hold for both half windows (days 0–7 and 7–14).
- Shown only if `0 < t ≤ [insights.projection_max_days]` = 60. `days = ceil(t)`. Wording uses "about" and the
  date; a projection is always labelled "if the current pace holds".
- Generic helper `ProjectToValue(series, target)`: `t = (target − cur) / slope`, same checks (for "reaches TC 30",
  A7, built in Q2 on this math).

### 5.6 Anomaly flags
For each pair of consecutive usable points with gap `g ≤ [insights.anomaly_max_gap_days]` = 3:
- `pct = (v_t − v_prev) / v_prev × 100`.
- **Drop** when `pct ≤ −[insights.anomaly_drop_percent]` = 10 and `|v_t − v_prev| ≥ [insights.anomaly_min_power]` = 500,000.
- **Jump** when `pct ≥ [insights.anomaly_jump_percent]` = 15 and the absolute change ≥ `[insights.anomaly_min_power_jump]` = 1,000,000.
- If the entity has at least 10 earlier daily changes, also require a robust z-score:
  `z = (Δ − median(Δ)) / (1.4826 × MAD(Δ)) `, `|z| ≥ [insights.anomaly_min_z]` = 3. With too little history, the
  percentage rule alone applies.
- Cause hint: if `kid` changed that day → `Transfer`; if `alliance_aid` changed → `AllianceMove`; else `Unknown`.
  (`HistoryStore.PlayerAsync` does not read `kid` today; S2-3 adds `kid AS Kid` to its query and a `Kid` member to
  `PlayerDay`.)
  A transfer is returned as a "moved kingdom" event, not as an anomaly.
- Only the newest anomaly within `[insights.anomaly_show_days]` = 14 days is returned, newest first.
- The pair test is public so S4's change detection uses the same rule: `InsightMath.IsAnomalyPair(prev, cur, gapDays, rules)`
  returns `Drop`, `Jump` or `None` for one pair (the gap, percentage and absolute-size checks above; the robust z
  check needs the series and stays inside the engine). `rules` is an `AnomalyRules` record read from the settings above.
- Alliance power swings: flag when `|pct| ≥ [insights.anomaly_alliance_percent]` = 8 and member count changed by
  at least 10% the same day, cause `MembershipChange`.

Wording is neutral: "Power fell 12% on 3 Dec (troops lost, or the account was reset)". No accusation.

### 5.7 Verdict composition
Each builder makes candidate verdicts with a priority; the top `[insights.max_verdicts]` = 3 are returned,
sorted by priority then stable id.

Player candidates (priority, higher first): anomaly (90), trend (80), percentile (70), alliance rank (60),
projection (50), neighbours (30).
Alliance: anomaly (90), growth vs kingdom median (80), power share of kingdom (70), active ratio (60),
strongest and fastest-growing member (50).
Kingdom: growth (80), active ratio (70), TC pushers (60), concentration (40).

Alliance active ratio: members who are not `Quiet` per `HistoryMath.Quietness` over `[history.quiet_days]`
(existing `QuietMembersDays`) divided by the roster size; shown only when the roster is complete for the
latest day. It is built from snapshot movement, not logins.

Kingdom active ratio: `KingdomDto.ActivePlayers / player_count` from the kingdom copy (this is a kingdom
statistic, not one of the stale per-player fields). The data source computes it, so the verdict text names it as
the source's figure ("{n} active players by MightPulse's count"), never as our own judgement.

Kingdom candidates that need columns S4-a records (`tc_pushers_7d`, list-page rows) are skipped while those values
are null; they appear without code change once S4-a lands.

Verdict record: `{ Id, Severity (Good|Neutral|Warn|Bad), TextKey, Args, Priority, Metric }`. `Args` are
typed values (numbers, dates, names, tags) so the view formats them per culture.

Resource keys (English text, Arabic added in the same PR):

| Key | English |
|---|---|
| `Insight.Trend.Surging` | "Surging: +{pct}% a week" |
| `Insight.Trend.Growing` | "Growing: +{pct}% a week" |
| `Insight.Trend.Flat` | "Flat over the last {days} days" |
| `Insight.Trend.Stalling` | "Stalling: growth fell from +{prior}% to +{pct}% a week" |
| `Insight.Trend.Dropping` | "Dropping: {pct}% a week" |
| `Insight.Trend.Unknown` | "Not enough history yet ({days} days stored)" |
| `Insight.Rel.Faster` | "faster than the kingdom median (+{pts} points)" |
| `Insight.Rel.Slower` | "slower than the kingdom median ({pts} points)" |
| `Insight.Rel.Inline` | "in line with the kingdom" |
| `Insight.Pct.Top` | "Top {top}% of Kingdom {kid} by {metric}" |
| `Insight.Pct.Above` | "Above {pct}% of players in Kingdom {kid}" |
| `Insight.Pct.Outside` | "Outside the top 100 of Kingdom {kid}" |
| `Insight.Pct.Basis` | "Based on {n} of {total} players we track." |
| `Insight.Rank.Alliance` | "#{rank} of {count} in {tag}" |
| `Insight.Project.Pass` | "At this pace passes {tag} in about {days} days" |
| `Insight.Project.Note` | "If the current pace holds" |
| `Insight.Anomaly.Drop` | "Power fell {pct}% on {date} (troops lost, or the account was reset)" |
| `Insight.Anomaly.Jump` | "Power rose {pct}% on {date} (a large spend or a merge)" |
| `Insight.Anomaly.Transfer` | "Moved to Kingdom {kid} on {date}" |
| `Insight.Anomaly.Alliance` | "Power swung {pct}% on {date} as members came or went" |
| `Insight.Neighbours` | "Close in power to {a} and {b}" |
| `Insight.Share` | "{pct}% of Kingdom {kid}'s power" |
| `Insight.Active` | "{n} of {count} members changed something in {days} days" |

### 5.8 KvK helpers (called by S5)
Pure functions in `InsightMath`, S5 builds the sentence with `VerdictFactory`:
- `Lead(homeWins, oppWins)` → "we lead 3–1".
- `PointsToWin(home, opp) = max(0, opp − home + 1)`.
- `PaceProjection(score, elapsedFraction, dayLength)`: `projected_final = score / elapsedFraction`; returned
  only when `elapsedFraction ≥ [insights.kvk_min_elapsed_percent]/100` = 0.15. Always `Experimental = true`.

### 5.9 Compare
`Compare(sides)` (pure) takes 2–6 sides with the same metric set, returns per-row winner, delta, and for two
alliances a verdict: "Even fight" when the larger side's top-20 power is within `[insights.even_fight_percent]` = 5%
of the smaller; "{A} favoured by power and active members" otherwise. S4 supplies the metrics.

---

## 6. Data model and services

### 6.1 Schedule

#### Types (`Features/Schedule/`)
```csharp
public enum ScheduleKind { ApiEvent, OwnerEvent, BearHunt, KvkDay, DailyReset }
public enum ScheduleState { Upcoming, Live, Ended, Cancelled }
public enum ScheduleConfidence { Confirmed, Predicted }   // Predicted is used by C3 in Q2

public sealed record ScheduleItem(
    string Key,                 // stable: "api:{kid}:{normalizedName}:{startUnix}", "evt:{eventId}", "hunt:{id}", "kvk:{kid}:{season}:{day}", "reset:{yyyyMMdd}"
    ScheduleKind Kind,
    IReadOnlyList<ScheduleKind> AlsoFrom,   // other sources merged into this item
    string Title,                           // already localized (owner type names use LocalizedText)
    string? TitleKey,                       // resource key for system items (reset, KvK day)
    string? Category,
    DateTime StartsUtc,
    DateTime? EndsUtc,
    ScheduleState State,
    ScheduleConfidence Confidence,
    int? Kid,
    long? Aid,
    long? EventId, string? SignupCode, bool SignupOpen,
    long? HuntId,
    long? EventTypeId);

public sealed record ScheduleQuery(
    DateTime FromUtc, DateTime ToUtc, IReadOnlySet<ScheduleKind>? Kinds = null,
    int? Kid = null, long? Aid = null,
    string? GovernorId = null /* "Mine" filter: items with a sign-up of this governor (ids are strings, as in governor_links) */,
    int? Limit = null, bool IncludeEnded = false);

public sealed record ScheduleResult(
    IReadOnlyList<ScheduleItem> Items,
    bool Partial,                                                   // at least one source failed; Items holds the rest
    IReadOnlyDictionary<ScheduleKind, DateTimeOffset?> SourceAges); // data time of the stored copy behind each source

public interface IScheduleService
{
    Task<ScheduleResult> GetAsync(ScheduleQuery q, CancellationToken ct);
    Task<ScheduleItem?> FindAsync(string itemKey, CancellationToken ct);   // one item by its stable Key, or null (gone, unknown)
    Task<ScheduleItem?> NextAsync(ScheduleKind? kind, int? kid, CancellationToken ct);
    Task<ScheduleItem?> LiveNowAsync(int? kid, CancellationToken ct);
}

public interface IScheduleSource   // one per kind
{
    ScheduleKind Kind { get; }
    Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct);
}
```
The service takes all `IScheduleSource`s from DI, runs them in parallel, merges, sorts and applies state. A source that
throws is logged and left out, and `ScheduleResult.Partial` is set (pages never fail because one source did).
`FindAsync` parses the key's kind and time from the key itself (`api:`, `evt:`, `hunt:`, `kvk:`, `reset:`) and asks only
that source for a one-day window around it; S6 uses it to re-check a reminder before sending.

#### Sources
| Source | Reads | Notes |
|---|---|---|
| `ApiEventsSource` | Stored `EventsResource` copy of the kingdom through `StoredOnly` (no API call), `begin_ts`/`end_ts` | Items without start times are skipped (as `UpcomingEvents` does today). Kingdom = query kid, else the home kingdom |
| `OwnerEventsSource` | `events` rows plus virtual starts from `Recurrence` (§ below) | Replaces `GameCalendarService` logic; virtual starts have `EventId = null` |
| `BearHuntSource` | `bear_hunts` where `event_id IS NULL` (linked hunts are folded into the event item as `HuntId`) | Past hunts only if `IncludeEnded` |
| `KvkDaysSource` | Stored `KvkScoresResource` copy: `Days[].Day, Name, Status, BeginTs, EndTs` | Title key `Kvk.Day.Item` ("KvK prep day {numeral}") |
| `DailyResetSource` | `GameDailyResetUtc` (existing setting) | Next `[schedule.reset_items]` resets (default 2) |

#### State
`Cancelled` if the event row is cancelled; `Live` if `Starts ≤ now < Ends` (`Ends` missing means
`Starts + [schedule.default_duration_minutes]`, 60); `Ended` if `now ≥ Ends`; else `Upcoming`. The clock is
`TimeProvider`.

#### Merge and dedupe
Two items merge when they map to the same event type (via a mapping or the owner event's type) and
`|start_a − start_b| ≤ [schedule.dedupe_tolerance_minutes]` = 5. The owner item wins title, sign-up link and
`EventId`; the API item supplies times when `[schedule.api_time_wins]` = true (default true), because the game's
calendar is the truth. `AlsoFrom` lists the other source. Items are sorted by `StartsUtc`, then kind order
`[schedule.kind_order]` (default `kvk,api,owner,hunt,reset`), then `Key`.

#### Recurrence with time zones
New value type `Recurrence` replaces `RepeatRule` (kept as an adapter until all callers move):
```csharp
public sealed record Recurrence(
    RecurrenceKind Kind,        // EveryNDays | Weekly | Monthly
    int Every,                  // N days, or N weeks for Weekly
    byte DaysOfWeek,            // bit mask, Monday = bit 0, Weekly only
    int? DayOfMonth,            // Monthly only (1-28; "last day" = 0)
    TimeOnly LocalTime,         // wall-clock time in ZoneId
    string ZoneId,              // IANA id, "UTC" by default
    DateOnly StartDate,
    DateOnly? EndDate);
IEnumerable<DateTime> Occurrences(DateTime fromUtc, DateTime toUtc);   // returns UTC instants
```
Algorithm: iterate local dates from `max(StartDate, local(from))`; pick dates matching the rule; combine with
`LocalTime`; convert with `TimeZoneInfo`. DST: a local time that does not exist is moved forward to the first
valid minute; an ambiguous local time uses the first (earlier) instant. A zone id that is not found falls back
to UTC and logs a warning (never throws on a page). Existing rows convert as
`EveryNDays`, `Every = repeat_every_days`, `LocalTime = time(repeat_first_utc)`, `ZoneId = "UTC"`,
`StartDate = date(repeat_first_utc)`, so behaviour is identical.

**Admin editor (in S2-4).** No sibling builds a UI for the new fields, so S2-4 replaces the two repeat fields of the
existing event-type form (`AdminEventTypesViewModels`, Admin → Community → Event types) with a recurrence block:
"Repeats" (Never / Every N days / Weekly / Monthly), "Every" (number), weekday chips (Weekly), day of month with a
"Last day" choice (Monthly), local time, time zone (a searchable list of IANA ids, default UTC),
start and end date. Under it a live preview lists the next 5 starts in the chosen zone and in UTC, server rendered on
"Preview". Validation: Weekly needs at least one weekday; day of month 0–28; an unknown zone is refused on save (the
runtime UTC fallback is only for zones that disappear later). Wording: "Repeats every week on Saturday at 20:00
(Asia/Riyadh). Next: Sat 13 Dec, 17:00 UTC."

#### Tables (global numbers from `2026-12-06-q1-index.md`: the `ALTER TABLE events` and `event_types` part is `0057_schedule_recurrence.sql` in S2-4; the three new tables are `0063_schedule_mapping.sql` in S2-5)
```sql
-- API event name -> owner event type
CREATE TABLE schedule_mappings (
  id BIGINT AUTO_INCREMENT PRIMARY KEY,
  match_kind ENUM('exact','contains','regex') NOT NULL DEFAULT 'exact',
  pattern VARCHAR(200) NOT NULL,
  category VARCHAR(80) NULL,                 -- optional API category filter
  event_type_id BIGINT NOT NULL,
  create_event BOOLEAN NOT NULL DEFAULT TRUE,
  create_hunt BOOLEAN NOT NULL DEFAULT FALSE,
  lead_minutes INT NULL,                     -- overrides events.reminder_minutes for these
  enabled BOOLEAN NOT NULL DEFAULT TRUE,
  sort_order INT NOT NULL DEFAULT 0,
  created_utc DATETIME(6) NOT NULL, updated_utc DATETIME(6) NOT NULL,
  CONSTRAINT fk_schedule_map_type FOREIGN KEY (event_type_id) REFERENCES event_types(id)
);
-- API event names that matched no mapping (feeds the "Needs you" queue)
CREATE TABLE schedule_unmapped (
  name_key VARCHAR(160) COLLATE utf8mb4_bin NOT NULL,   -- lower-cased, trimmed
  kid INT NOT NULL,
  first_seen_utc DATETIME(6) NOT NULL,
  last_seen_utc DATETIME(6) NOT NULL,
  seen_count INT NOT NULL DEFAULT 1,
  dismissed BOOLEAN NOT NULL DEFAULT FALSE,
  PRIMARY KEY (name_key, kid)
);
-- reminder bookkeeping for items that are not owner events (also the once-only marker of KvkDayEnded)
CREATE TABLE schedule_reminders_sent (
  item_key VARCHAR(255) NOT NULL, lead_minutes INT NOT NULL, sent_utc DATETIME(6) NOT NULL,
  PRIMARY KEY (item_key, lead_minutes), KEY ix_sched_rem_sent (sent_utc));
-- changes to existing tables
ALTER TABLE events
  ADD COLUMN origin ENUM('owner','rule','api') NOT NULL DEFAULT 'owner' AFTER from_rule,
  ADD COLUMN api_name_key VARCHAR(160) NULL,
  ADD COLUMN api_kid INT NULL,
  ADD COLUMN reminder_minutes INT NULL,          -- per-event lead; NULL = SiteSettings.EventReminderMinutes (as today)
  ADD KEY ix_events_api (api_kid, api_name_key, starts_utc);
UPDATE events SET origin = 'rule' WHERE from_rule = TRUE;
ALTER TABLE event_types
  ADD COLUMN recur_kind ENUM('none','every_n_days','weekly','monthly') NOT NULL DEFAULT 'none',
  ADD COLUMN recur_every INT NULL, ADD COLUMN recur_dow TINYINT UNSIGNED NULL, ADD COLUMN recur_dom TINYINT NULL,
  ADD COLUMN recur_local_time TIME NULL, ADD COLUMN recur_zone VARCHAR(64) NOT NULL DEFAULT 'UTC',
  ADD COLUMN recur_start DATE NULL, ADD COLUMN recur_end DATE NULL;
UPDATE event_types SET recur_kind='every_n_days', recur_every=repeat_every_days,
  recur_local_time=TIME(repeat_first_utc), recur_start=DATE(repeat_first_utc)
  WHERE repeat_every_days IS NOT NULL;
-- repeat_every_days / repeat_first_utc are dropped in a later migration, one release after.
```
Retention: `schedule_unmapped` rows not seen for `[schedule.unmapped_keep_days]` = 90 days are deleted by the
daily prune; `schedule_reminders_sent` rows older than 7 days are deleted.

#### API-event mapping job (`ScheduleMappingJob`)
Leader node only (`IJobLeadership`), registered in `JobNames` so it shows on the Overview jobs panel and the
owner can pause it. Tick every `[schedule.mapping_tick_minutes]` = 5 (min 1).
1. For each kingdom in `[schedule.mapped_kingdoms]` (default: the home kingdom only; a list of kids), read the
   stored events copy (`StoredOnly`; no call).
2. For each API event with a start time in the next `[schedule.mapping_ahead_days]` = 14 days: find the first
   enabled mapping (ordered by `sort_order`) that matches; none → upsert `schedule_unmapped` (or bump
   `last_seen_utc`, `seen_count`) and continue.
3. Mapped and `create_event`: first look for an event to **adopt**: any non-cancelled event of the same type
   whose start is within `[schedule.dedupe_tolerance_minutes]` of the API start (typically one the repeat rule
   already made). If found, set its `api_name_key` and `api_kid` (origin unchanged) and create nothing, so members
   never see two sign-up pages for one game event. Otherwise
   `EventStore.CreateAsync(type, start, note, origin: Api, apiNameKey, apiKid, reminderMinutes: mapping.lead_minutes)`.
   Idempotent through the existing unique key `ux_events_type_start (type_id, starts_utc)`. The event's deadline and
   end come from the type (`deadline_minutes`, `duration_minutes`), or the API `end_ts` when `[schedule.api_time_wins]`.
4. Mapped and `create_hunt`: create `bear_hunts` (`hunt_utc` = start, `event_id` set) if none exists for that event.
5. **Moved starts.** API events carry no id, so an API occurrence is matched to an existing `origin = 'api'` event by
   the same `(api_kid, api_name_key)` and the nearest `starts_utc` within `[schedule.reschedule_match_hours]` = 12
   that no other occurrence of this tick has claimed (index `ix_events_api`). If the start differs: update
   `starts_utc`, `deadline_utc`, `ends_utc`, clear `reminded_utc`, raise `EventRescheduled`. If another event of the
   same type already sits on the new start (`ux_events_type_start` would fail), the move is skipped and logged once;
   the owner resolves it. A manual edit by the owner sets `origin = 'owner'`, which stops the job from changing it.
6. An API event that disappears from the copy: no deletion (the game may just have rotated it out); the event
   stays. Owner can cancel it.

The Bear Hunt event type is recognised by the mapping's `create_hunt` flag, not by a hardcoded slug.

#### Domain events (in `Features/Schedule/ScheduleEvents.cs`)
| Event | Raised by | Handled by |
|---|---|---|
| `EventStartingSoon` (existing) | `EventScheduleJob` (unchanged) | S6 |
| `ScheduleItemStartingSoon(ItemKey, Kind, Title, StartsUtc, LeadMinutes, EventTypeId?, OccurredUtc)` | `ScheduleReminderJob` for API events and KvK days (owner events keep `EventStartingSoon`) | S6 |
| `EventRescheduled(EventId, Code, OldStartsUtc, NewStartsUtc, OccurredUtc)` | `ScheduleMappingJob`, and owner edits of start time | S6 (notify sign-ups) |
| `KvkDayEnded(Kid, Season, Day, Outcome, HomeScore, OpponentScore, OccurredUtc)` | `ScheduleReminderJob`, the first tick that sees a day `Ended` in the stored scores copy (within 24 h of its `end_ts`) with no marker row `kvkend:{kid}:{season}:{day}` (lead 0) in `schedule_reminders_sent`; the marker is written in the same step, so restarts neither lose nor repeat it | S6 (F2 "KvK day ended"); S5 may add detail |
| `UnmappedApiEventSeen(NameKey, Kid, OccurredUtc)` | `ScheduleMappingJob`, first time only | S8 queue (also readable through `IScheduleMappingQueue`) |

`ScheduleReminderJob` (leader only, tick 1 minute, same pattern as `EventScheduleJob`) raises
`ScheduleItemStartingSoon` once per `(item_key, lead)` using `schedule_reminders_sent`. Lead minutes come from
`[schedule.reminder_minutes.api]` = 30, `[schedule.reminder_minutes.kvk_day]` = 60, or the mapping's override.
Owner events keep `EventScheduleJob`; its `EventStore.DueForReminderAsync` now uses
`COALESCE(events.reminder_minutes, SiteSettings.EventReminderMinutes)` so a mapping's `lead_minutes` reaches the
events it created. In item keys the name part is cut to 120 characters, so a key always fits `VARCHAR(255)`.
Each job failure goes to the log; none of these jobs pauses itself.

Queue interface (S2-5), read by S7's owner hint and S8's "Needs you" source:
```csharp
public sealed record UnmappedEvent(string NameKey, int Kid, DateTime FirstSeenUtc, DateTime LastSeenUtc, int SeenCount);
public interface IScheduleMappingQueue
{
    Task<int> CountUnmappedAsync(CancellationToken ct);                                   // not dismissed, seen in the last 30 days
    Task<Paged<UnmappedEvent>> ListUnmappedAsync(PageRequest page, CancellationToken ct);
}
```

Internal events of this spec (no notification): `SettingChanged(Key, Old, New)` (§6.4, settings caches; S5 verdict cache) and
`GameTableChanged(Slug)` (§6.5, game-data cache). Both are on S6's ignore list.

#### Migration of existing callers (in the S2 schedule PR, no visible change)
`GameCalendarService.GetAsync` is rewritten to call `IScheduleService` and keep its `GameCalendarVm` shape;
`WarRoomBuilder`, `UpcomingEvents` and `IMoodSources.EventOpenAsync` read through it. This removes three merge
implementations before S7 builds pages. `EventsService` (API event list page) stays until S7 deletes it.

### 6.2 Insight engine

#### Types (`Features/Insights/`)
```csharp
public interface IInsightEngine
{
    Task<PlayerInsight>   PlayerAsync(PlayerInsightRequest r, CancellationToken ct);   // uid or governorId, kid hint
    Task<AllianceInsight> AllianceAsync(int kid, string tag, CancellationToken ct);
    Task<KingdomInsight>  KingdomAsync(int kid, CancellationToken ct);
    CompareInsight        Compare(IReadOnlyList<CompareSide> sides);
}
public sealed record PlayerInsight(
    InsightStatus Status,                  // Ok | Thin | Removed | NoData
    IReadOnlyList<Verdict> Verdicts,       // at most insights.max_verdicts
    IReadOnlyList<SeriesInsight> Series,   // power, kills, tc_level
    PercentileInsight? Percentile,
    AllianceRankInsight? AllianceRank,
    IReadOnlyList<Neighbour> Neighbours,
    ProjectionInsight? Projection,
    AnomalyInsight? Anomaly,
    DataCoverage Coverage);                // first day, last day, points, age of newest point
public sealed record SeriesInsight(string Metric, long? Latest, long? Delta7, long? Delta30,
    double? GrowthPctWeek, TrendLabel Trend, IReadOnlyList<Point> Spark,
    KingdomRelative? Rel7 = null, KingdomRelative? Rel30 = null);   // added for S9 Home; null when no usable median
public enum RelLabel { Faster, Slower, Inline }
public sealed record KingdomRelative(int WindowDays,              // 7 or 30
    double GrowthPctWeek,                                         // this entity, compound weekly rate over the window (§5.2)
    double KingdomMedianPctWeek,                                  // insight_baselines.median_growth_pct, same kid, kind, metric, window
    double RelPoints, RelLabel Label);                           // rel = growth − median; label by insights.relative_margin_points (§5.3)
public sealed record Verdict(string Id, VerdictSeverity Severity, string TextKey,
    IReadOnlyDictionary<string, object?> Args, int Priority, string? Metric);
```
`Spark` reuses `HistoryMath.Point` and the server-drawn `TrendPath` (100×32 viewBox, a design constant).

Verdicts are made through one factory, so every builder (this engine, S5's `KvkVerdictBuilder`) produces the same shape:
```csharp
public enum VerdictSeverity { Good, Neutral, Warn, Bad }
public static class VerdictFactory
{
    // textKey is a resource key; args are typed values formatted by the view in the visitor's culture.
    public static Verdict Create(string id, VerdictSeverity severity, string textKey,
        IReadOnlyDictionary<string, object?>? args = null, int priority = 50, string? metric = null);
}
```
`args` null becomes an empty dictionary; `id` must be unique within one list (used as the stable sort tie-break).
`AllianceInsight` and `KingdomInsight` carry the same members that apply to them.

**Kingdom comparison on every series (S9 Home asks for it).** `Rel7` and `Rel30` are filled for players, alliances
and kingdoms alike, for the metrics that have baseline rows (`power`, `kills`). The baseline job therefore writes the
`player` rows as well as the `alliance` and `kingdom` rows, for `window_days` 7 and 30 (14 stays for the trend label).
A side is null when the entity's own growth for that window is null or the median row fails
`insights.median_min_samples`; consumers then leave the comparison out (Home's "in the last 30 days" line, its median
tile). The verdict wording of §5.3 uses the same values, so a page and Home never disagree.

Layers:
- `InsightMath` (static, pure): growth, label, quantile lookup, projection, anomaly (including the public pair test
  `IsAnomalyPair(prev, cur, gapDays, rules)` that S4 reuses, §5.6), robust z. Fully unit tested.
- `InsightSeriesLoader`: reads `HistoryStore` (`PlayerAsync`, `AllianceAsync`, `KingdomAsync`, `MemberPowerAsync`…).
  It excludes opted-out players from every list and aggregate (§9).
- `InsightEngine`: composes, applies settings, builds verdicts. Result cache: `IMemoryCache`, key
  `kind|id|utcDay`, lifetime `[insights.cache_minutes]` = 10.

#### Baseline job (`InsightBaselineJob`)
Runs after the snapshot job: once per UTC day, from `[insights.baseline_hour_utc]` = 3, leader only, marks the
day done in `crawl_state` like `SnapshotJob`. For each kingdom that has at least one stored snapshot day in the
last 3 days it computes and upserts:
```sql
CREATE TABLE insight_baselines (
  kid INT NOT NULL,
  entity_kind ENUM('player','alliance','kingdom') NOT NULL,
  metric VARCHAR(20) NOT NULL,            -- power, kills
  day DATE NOT NULL,
  window_days INT NOT NULL,               -- 7, 14, 30
  sample_count INT NOT NULL,
  player_count BIGINT NULL,               -- kingdom total at that day, for coverage
  median_growth_pct DOUBLE NULL,
  p10_growth_pct DOUBLE NULL, p90_growth_pct DOUBLE NULL,
  value_quantiles JSON NULL,              -- 101 numbers q0..q100 of the latest values
  computed_utc DATETIME(6) NOT NULL,
  PRIMARY KEY (kid, entity_kind, metric, day, window_days),
  KEY ix_insight_baselines_day (day)
);
-- per-kingdom player samples (percentiles, medians, S5 TC counts) read by kid; today only uid and day are indexed
ALTER TABLE player_snapshots ADD KEY ix_player_snapshots_kid_day (kid, day);
-- the kingdom page needs composition and activity history
ALTER TABLE kingdom_snapshots
  ADD COLUMN hero_power BIGINT NULL, ADD COLUMN troop_power BIGINT NULL, ADD COLUMN building_power BIGINT NULL,
  ADD COLUMN research_power BIGINT NULL, ADD COLUMN pet_power BIGINT NULL, ADD COLUMN master_power BIGINT NULL,
  ADD COLUMN active_players BIGINT NULL;
```
Migration `0056_insight_baselines.sql` (S2-3). `SnapshotRecorder` records the new kingdom columns from `KingdomDto`
(`HeroPower`, `TroopPower`, `BuildingPower`, `ResearchPower`, `PetPower`, `MasterPower`, `ActivePlayers`).
Cost of the job: SQL only, no API calls. Work bound: one kingdom at a time; for each, one query reads each
player's latest row in the sample window (`WHERE kid = @kid AND day >= @from`, index `ix_player_snapshots_kid_day`,
newest row per `uid`), opted-out players removed, and the 101 quantiles, medians and p10/p90 are computed in C#
(a kingdom is at most a few thousand rows). Kingdoms with fewer than `[insights.median_min_samples]` sampled players
are skipped. Retention of
`insight_baselines`: `[insights.baseline_keep_days]` = 120 days.

Percentile stays honest when the crawler only knows part of a kingdom: below the coverage threshold the
engine does not show a snapshot percentile (§5.4).

### 6.3 Quota planner services

```csharp
public interface IQuotaConsumer                    // one per feature; implemented in the feature's own folder
{
    string FeatureKey { get; }                     // consumer id, e.g. "kvk.live-ranks": unique among consumers, at most 60 chars
                                                   // (quota_plan_days.consumer_key); equals a FeatureCatalog key only when one exists
    string LabelKey { get; }                       // resource key, EN + AR
    string EnabledSettingKey { get; }              // the switch the owner flips: a catalog key, or "site.<Property>" for a legacy SiteSettings switch (§6.4)
    IReadOnlyList<string> SourceTags { get; }      // ApiCallSource values its calls run under (observed calls, background lane)
    IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx);   // pure, no I/O; called once per scenario
}
public sealed record QuotaLine(
    string Endpoint,            // "GET /kingdoms/{kid}/kvk/ranks"
    string Parameters,          // "board=players_day, limit=100"
    string Frequency,           // resource key + args, shown as text
    double CallsPerDay,
    CostClass Cost,             // Charged | Free | FreeFollowUp
    int BurstCalls,             // calls fired together (checked against per-minute capacity)
    bool MightyOnly,
    string CostKind);           // the resource-key prefix, exactly as api_calls.kind stores it (table below)
public enum QuotaScenario { NormalDay, KvkPrepDay }   // a KvK prep day is the peak: several jobs speed up on it
public sealed record QuotaContext(SiteSettings Site, ISettingsView Settings, QuotaFacts Facts, QuotaScenario Scenario);
public sealed record QuotaFacts(
    int HomeAllianceMembers, int WatchedAlliances, int WatchedPlayers, int LinkedPlayers, int DepartedTracked,
    int CrawlerKingdoms, int TargetsTotal /* from S4 */, int ActiveKeys, int MightyKeys,
    int PerMinuteCapacity, int DailyCapacity, int BackgroundDailyCapacity, int MightyBackgroundDailyCapacity,
    double KvkPrepDayMinutes /* average prep-day length from the stored scores copy; 1440 if none */,
    IReadOnlyDictionary<string, ObservedCost> Observed /* by CostKind: calls, cost factor, site-source hit ratio, 7-day avg and max */);

public interface IQuotaPlanner
{
    Task<QuotaPlan> BuildAsync(IReadOnlyDictionary<string,bool>? whatIf, CancellationToken ct);
}
public interface IQuotaGate
{
    Task<QuotaCheck> CheckSwitchAsync(string featureKey, bool turnOn, SettingsChange pending, CancellationToken ct);
}
```
`QuotaFacts` is loaded once and cached `[quota.facts_cache_minutes]` = 5.

**Rule for every feature:** a feature that adds a MightPulse call must ship an `IQuotaConsumer`. Free reads
(stored copies only) declare `CallsPerDay = 0` and `Cost = Free` so they show in the table.

**Rule for every job (source tags).** A job wraps its calls in `ApiCallSource.Use(tag)`. Every tag is a constant in
`ApiCallSource` (at most 20 characters, the width of `api_calls.source`), and every job tag is added to
`ApiCallSource.Background`. Today that array is `[auto, home, snapshot]`; a tag outside it is invisible to the
existing background budget guard (`CallsTodayAsync(ApiCallSource.Background) < BackgroundMaxCallsPerDay`) and to the
planner's background lane. A job that must not share the background budget (the crawler is the only one today)
says so in its consumer and has its own cap setting.

**Architecture test (buildable form).** (1) Every `MightPulseResource` subclass's key prefix has a `quota.cost.<kind>`
setting and at least one consumer line with that `CostKind`. (2) Every public constant of `ApiCallSource` other than
`visitor`, `refresh`, `admin` is listed in some consumer's `SourceTags`. (3) Every tag in `SourceTags` used by a
`BackgroundService` is in `ApiCallSource.Background` unless the consumer is marked `OwnBudget`.

**Cost kinds (decision).** `CostKind` is the resource-key prefix, which is what `api_calls.kind` stores
(`ApiCall.Kind => ResourceKey.Split(':')[0]`), so observed costs join without a mapping table:

| Kind | Resource | Default `quota.cost.<kind>` |
|---|---|---|
| `player` | `PlayerResource` | `PerCall` |
| `players` | `PlayersBatchResource` (≤ 50 ids) | `PerId` |
| `alliance` | `AllianceResource` | `PerCall` |
| `alliancefull` | `AllianceMembersResource` (`members_full`) | `PerCall` |
| `kingdom` | `KingdomResource` (26 boards inside) | `PerCall` |
| `kingdoms` | kingdom list pages | `PerCall` |
| `ranks` | `RanksResource` | `PerCall` |
| `events` | `EventsResource` | `PerCall` |
| `kvk`, `kvkscores`, `kvkmatchups` | KvK resources | `PerCall` |
| `kvkranks` | S5 `KvkRanksResource` (added by S5-e) | `PerCall` |
| `eventscores`, `outposts` | Q2 | `PerCall` |

The website source uses its own kind names (`SiteSettings.SiteSourceKinds` = `player`, `alliance`, `kvk_scores`);
the planner maps `kvk_scores` → `kvkscores` when it applies the free-site discount.

**Cost model (decision).** The sources disagree on the cost of `members_full` (the roadmap says one request per
member; the live check on 2026-11-16 says one request for the whole alliance), and nothing in the repo has measured
whether a batch is charged per id. So the planner never hardcodes it: per kind setting `[quota.cost.<kind>]` =
`PerCall` | `PerId` | `PerMember`, defaulting to the table above (`players` = `PerId` is the safe assumption until
measured, not a measurement), and `[quota.use_observed_cost]` = true replaces the default with the observed factor
once a kind has at least `[quota.observed_min_calls]` = 20 calls in 7 days.

The observed factor is **not** today's "Charged" column: `ApiCallLog.WithCharged` gives each call 0 or 1 (whether
`remaining_day` dropped at all), so it can never show that one batch cost 50. S2-6 adds a second expression next
to it, `spent = GREATEST(0, LAG(remaining_day) OVER (PARTITION BY key_id, DATE(utc) ORDER BY id) − remaining_day)`,
and the factor is `Σ spent / calls` per kind. Calls that run in parallel on one key can shift a few units of spend
between neighbouring rows, so the page labels it "observed (approximate)" and also shows the assumed figure.

**Free-site discount.** For kinds served by the website source the line is multiplied by `(1 − hit)`, where `hit`
is the observed website-source hit ratio for that kind over 7 days when the sample is at least 50 requests (from
`api_calls` rows with `key_id IS NULL AND error LIKE 'site%'`, the rows `ApiCallLog.SiteCallsTodayAsync` counts),
else `[quota.assume_site_hit_percent]` = 0 (no discount until measured, the safe default).

**Scenarios.** Every consumer is estimated twice: `NormalDay` and `KvkPrepDay`. The KvK peak is real and large:
`HomeRefreshJob.KvkRunning` treats each stored prep-day window (24 h each, widened by `KvkGraceMinutes`) as running,
so the home KvK scores refresh every `HomeScoresRefreshMinutes` (5) all day on a prep day, and S5's boards only run
then. The page shows both columns; the verdict uses the worse one.

**Totals (per scenario).**
```
planned_features   = Σ enabled consumers, Σ lines CallsPerDay × costFactor × (1 − hit) over Cost = Charged
visitors_expected  = max(avg7(visitor + refresh), [quota.visitor_floor]) , floor default 500
background_cap     = SiteSettings.BackgroundMaxCallsPerDay
crawler_cap        = CrawlerEnabled ? CrawlerMaxCallsPerDay (or the auto-scale figure) : 0
planned_total      = visitors_expected + min(background_planned, background_cap) + crawler + planned_features_not_in_background
capacity           = Σ DailyLimit of enabled keys (from /v1/usage), 0 if unknown
background_capacity= Σ over keys of max(0, DailyLimit_k − InteractiveDailyReserve)   // QuotaGovernor keeps the reserve per key
mighty_capacity    = the same sum over Mighty keys only
```
Features that run as background jobs are counted inside the background lane (and cut by its cap), so they
are not counted twice. The planner shows both the line estimate and "limited by the background cap of {n}"
when the cap bites.

**Verdict:** `percent = planned_total / capacity × 100`. `Fits` if `percent ≤ [quota.warn_percent]` = 70;
`Tight` if `≤ [quota.headroom_percent]` = 85; `Over` above that. Two more checks can only make it worse:
background lines against `background_capacity` (same thresholds), and `MightyOnly` lines against `mighty_capacity`
(a free key cannot serve them; no Mighty key at all makes any enabled Mighty-only line `Over`, with the text "Needs a
Mighty key"). The same rule on the burst: `Tight` if a consumer's `BurstCalls > PerMinuteCapacity ×
[quota.burst_share_percent]/100` (default 50%).

**Gate.** `CheckSwitchAsync` rebuilds the plan with the change applied and returns `Before`, `After`, the
added lines and the verdict. Controllers that save a switch call it; on `Over` without the
`overrideQuota=1` field they return the check panel instead of saving. An override writes an audit entry
(`AuditLog`, action `quota.override`, feature key, percent). The gate never saves or disables anything on its own
(owner rule: no self-pausing of sources).

**Daily plan record.** `QuotaPlanJob` (leader only, at 00:10 UTC) writes yesterday's row per consumer:
```sql
CREATE TABLE quota_plan_days (
  day DATE NOT NULL, consumer_key VARCHAR(60) NOT NULL,
  planned_calls DOUBLE NOT NULL, observed_calls INT NULL, observed_charged INT NULL,
  PRIMARY KEY (day, consumer_key));
```
`observed_*` come from `api_calls` grouped by the consumer's `ApiCallSource` values. Needs a source tag per
consumer: the call site wraps its work in `ApiCallSource.Use("<feature key prefix>")`, as `SnapshotJob` and
`HomeRefreshJob` do today. `api_calls.source` is `VARCHAR(20)`, so consumer source tags are at most 20 chars.
Retention `[quota.plan_keep_days]` = 180. Migration `0058_quota_plan_days.sql` (S2-6).

### 6.4 Settings mechanism

**Decision.** Add a key-value store and a catalog, and use it for every setting added from now on and every
value swept out of code. The 150-odd existing `SiteSettings` properties stay where they are (no mass
migration, no JSON key changes). Reasons: no whole-blob overwrite races, per-key audit and reset, no schema
change per setting, one generic admin form, import and export.

```sql
CREATE TABLE app_settings (
  setting_key VARCHAR(80) NOT NULL PRIMARY KEY,
  value_json  JSON NOT NULL,
  updated_utc DATETIME(6) NOT NULL,
  updated_by  VARCHAR(60) NULL
);   -- migration 0053_app_settings.sql (S2-1)
```
Only overridden keys have a row. "Reset to default" deletes the row; changing a default in code reaches every
key that was never overridden.

```csharp
public enum SettingType { Int, Decimal, Bool, Text, TextList, IntList, Enum, TimeOfDay, Json }
public sealed record SettingDef(
    string Key, SettingType Type, object Default, string Group,
    string LabelKey, string HelpKey, double? Min = null, double? Max = null,
    IReadOnlyList<string>? Allowed = null, string? Unit = null, bool Sensitive = false,
    Func<object, string?>? Validate = null);              // extra rule, returns an error key or null
public static class SettingsCatalog { public static IReadOnlyList<SettingDef> All; public static SettingDef Find(string key); }

public interface ISettings
{
    Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default);
    T Current<T>(SettingKey<T> key);                       // sync, from the snapshot (never waits on the database)
    Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default);
    Task ResetAsync(string key, string? by, CancellationToken ct = default);
    Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default);
}
```
- `SettingKey<T>` constants live next to their feature (`InsightSettings.TrendSurgePlayer`), and each is
  registered in the catalog from one static list per feature (`IEnumerable<SettingDef>` via DI), so features
  add settings without touching a central file.
- Reads are cached `15 s` like `SiteSettingsService` and refreshed on `SettingChanged(key, old, new)` (a domain
  event), with a sync snapshot like `SettingsSnapshot` for request paths.
- Validation lives in the catalog: type, min, max, allowed values, and extra rules. One generic form posts
  all changes of a group and returns every error at once; nothing is saved if any field is invalid.
- A test iterates the catalog: each default is inside its range; each key has an English and an Arabic label
  and help; keys are unique, lower-case, dotted; `Sensitive` keys are never exported or written to the audit
  value (the audit stores "changed").
- The repo is public: defaults carry no secrets. A `Sensitive` value is encrypted with `SecretPurposes` before
  it is written, so `value_json` holds `{"enc": "<ciphertext>"}`, never the plain value.
- Siblings S3–S8 register their keys with this mechanism. They may keep a few legacy `SiteSettings` properties
  for existing pages; new keys go through the catalog.

**Two stores, one rule (decision).** After S2-1 the site has two settings stores side by side. To keep them from
being confused:

| | Legacy store | New store |
|---|---|---|
| Table | `site_settings` (one JSON row, id 1) | `app_settings` (one row per overridden key) |
| Code | `SiteSettings` record, `ISiteSettingsService`, `SettingsSnapshot` | `SettingKey<T>`, `ISettings`, `SettingsCatalog` |
| Change event | `SiteSettingsChanged` | `SettingChanged(Key, Old, New)` |
| Key in admin, audit, quota consumers | `site.<PropertyName>` (for example `site.HomeDataRefreshMinutes`) | dotted lower case (for example `insights.min_points`) |
| Edited on | its own admin page, as today | the generic group form, embedded on its page, and All settings |

Rules: (1) A value lives in exactly one store. A new value never gets a `SiteSettings` property; a swept constant
never gets one either. (2) All settings lists **both**: catalog keys are editable in place; legacy properties are
listed read-only by reflection over `SiteSettings` (label from the existing admin label key when there is one,
else the property name; `Sensitive` ones masked), with "Edit on {page}" linking to the page that owns them. So the
owner finds any setting from one page (goal 5) without a mass migration. (3) A test fails if a catalog key's
`site.`-stripped name equals a `SiteSettings` property, or a catalog key starts with `site.`. (4) Moving a legacy
property into the catalog later is one PR that copies the stored value into `app_settings`, deletes the property,
and keeps the old JSON key ignored on read. (5) Code that needs both (for example `QuotaContext`) receives both
objects; nothing reads `site_settings` JSON directly.

**Retired keys (one rule for every spec).** A catalog key is never deleted in the PR that stops using it, because
`ResetAsync` and the purge below need its `SettingDef`. Instead:
1. The PR that stops using a key marks its entry retired: `SettingDef` gains `bool Retired = false`, set to `true`.
2. A retired key is hidden from All settings, the group forms, export and import (an imported value for it is ignored
   and listed as "retired" in the diff); `SetAsync` refuses it; `GetAsync`/`Current` still return the default.
3. A startup sweep, `RetiredSettingsSweep` (part of S2-1, idempotent, runs once per start, no migration number), deletes
   the `app_settings` row of every retired key through `ResetAsync(key, "system:retired")`, so the audit shows the purge.
4. The entry is removed from the catalog one release later (the next PR that touches that feature's settings, or a
   clean-up PR), once every server has run the sweep. A catalog test fails if a retired key is still read by code
   (no `SettingKey<T>` for it outside the catalog list).
S9-c uses this rule for `home.war_room.mode_order`, `home.war_room.tile_order` and `home.war_room.kvk_soon_hours`.

### 6.5 Game-data tables (start of E4/F6)

#### Model
```sql
CREATE TABLE game_tables (
  id INT AUTO_INCREMENT PRIMARY KEY,
  slug VARCHAR(60) NOT NULL UNIQUE,         -- 'building-costs', 'kvk-prep-days'
  names JSON NOT NULL,                      -- per language
  descriptions JSON NULL,
  columns_json JSON NOT NULL,               -- [{key, type: int|long|text|bool|seconds, labelKeys, unit?, required}]
  source_text VARCHAR(300) NULL,            -- "Kingshot Database building tables"
  source_url VARCHAR(300) NULL,
  checked_on DATE NULL,
  license_note VARCHAR(300) NULL,           -- owner-entered or permission only (backlog rule)
  sort_order INT NOT NULL DEFAULT 0,
  updated_utc DATETIME(6) NOT NULL, updated_by VARCHAR(60) NULL);
CREATE TABLE game_rows (
  table_id INT NOT NULL,
  row_key VARCHAR(80) NOT NULL,             -- natural key, e.g. 'townCenter:26' or 'day:3'
  position INT NOT NULL DEFAULT 0,
  data_json JSON NOT NULL,                  -- {bread, wood, stone, iron, seconds}
  PRIMARY KEY (table_id, row_key),
  CONSTRAINT fk_game_rows_table FOREIGN KEY (table_id) REFERENCES game_tables(id) ON DELETE CASCADE);
CREATE TABLE game_row_history (
  id BIGINT AUTO_INCREMENT PRIMARY KEY, table_id INT NOT NULL, row_key VARCHAR(80) NOT NULL,
  old_json JSON NULL, new_json JSON NULL, changed_utc DATETIME(6) NOT NULL, changed_by VARCHAR(60) NULL,
  KEY ix_game_row_history (table_id, id));
```
Migration `0059_game_data.sql` (S2-7) creates the tables and **seeds** them from the current C# catalog: tables
`building-costs` (row keys `{building}:{level}`, columns bread, wood, stone, iron, seconds; from
`AdvisorUpgradeCatalog`), `town-center-prerequisites` (level → required building; from
`TownCenterPrerequisite`), `kvk-prep-days` (row keys `day:{n}`; columns `day`, `activity` (from `KvkActivities`:
`Building`, `Research`, `HeroesAndPets`, `Training`, `Gear`), `theme_name_key` and `advice_key`). The existing
`Advisor.KvkStage.1–5` strings are full advice sentences ("Construction — compare build speedups…"), so they become
`advice_key` only. `theme_name_key` points at new short names `Kvk.Theme.Building` "Construction",
`Kvk.Theme.Research` "Research", `Kvk.Theme.HeroesAndPets` "Heroes and pets", `Kvk.Theme.Training` "Training",
`Kvk.Theme.Gear` "Gear" (EN + AR added in S2-7), which S5 uses in "today is {theme} day". Source text and `checked_on = 2026-11-27` are copied from the code comment, so the
seeded tables carry the same source they have today. The seed runs as C# (`GameDataSeeder`, run once, guarded by
a `crawl_state` flag) so the rows are generated from the catalog and compared by a test, instead of a
hand-typed SQL copy.

Retention: `game_row_history` keeps `[gamedata.history_keep_days]` = 730 days.

#### Service
```csharp
public interface IGameData
{
    Task<GameTable?> GetAsync(string slug, CancellationToken ct);
    Task<GameRow?> RowAsync(string slug, string rowKey, CancellationToken ct);
    Task<(string? Text, string? Url, DateOnly? CheckedOn)> SourceOfAsync(string slug, CancellationToken ct);
}
```
Cached in memory per table (invalidated by `GameTableChanged(slug)`). `Advisor*` classes read
`AdvisorUpgradeRule` from `IGameData.RowAsync("building-costs", "townCenter:26")`; missing rows return "not
available", and the Advisor shows "No cost data for this level" instead of a number. The Town Center 26 gap in
`AdvisorPlan.cs` (100,000,000 bread and wood, 21,000,000 stone, 5,200,000 iron) reads the same table. The
checklist range (`TownCenter is < 24 or > 26`) becomes the lowest and highest Town Center level present in the
table. After the PR, `AdvisorUpgradeCatalog.cs` is deleted, and a test asserts the seeded rows equal the old
values (run once with the old file in the PR, then the file goes).

#### Import and export
CSV with a header row equal to the column keys, UTF-8. Import is a two-step: upload, preview with counts of
added, changed, unchanged, invalid rows, then Apply. Limits: `[gamedata.import_max_rows]` = 5000,
`[gamedata.import_max_kb]` = 1024. Every applied change writes `game_row_history`. Export is the same CSV.
A table is never deleted from the UI while a calculator references its slug (a registry of used slugs).

---

## 7. MightPulse usage and quota

**This spec's own services make zero MightPulse calls.** Schedule, insights, planner and settings read stored
copies and SQL only. The planner reads `/v1/usage` through the existing `ApiKeyUsageService` (free).

Existing calls re-described as consumers (so the planner is useful on day one). Frequencies use defaults:

| Consumer | Endpoint | Parameters | Runs | Est. calls/day (default settings) |
|---|---|---|---|---|
| Home refresh | `/kingdoms/{kid}`, `/alliances/{kid}/{tag}`, `/kingdoms/{kid}/kvk`, `/kingdoms/{kid}/events` | defaults | every `HomeDataRefreshMinutes` (60) | `4 × 1440/60 = 96` (3 × 24 = 72 without a home tag) |
| Home KvK scores | `/kingdoms/{kid}/kvk/scores` | none | every `HomeScoresRefreshMinutes` (5) while a stored prep-day window ± `KvkGraceMinutes` (60) covers now, else every `HomeScoresIdleMinutes` (360) | Normal day `1440/360 = 4`; KvK prep day `1440/5 = 288` (plus up to 12 more on the first and last day from the grace) |
| Snapshot job | `/alliances/...`, `/players?ids=` | batches of 50 | once a day | `A + ceil(P/50)` calls, `P` ids if batch cost is `PerId` |
| Roster sync | `/alliances/...` | `include=info,roster` | every `GiftRedeemSyncHours` (24) | `syncedAlliances × 24/h` |
| Refresh on view | players, alliances | `max_age=BackgroundMaxAgeMinutes` | on views | observed, cap `BackgroundMaxCallsPerDay` |
| Crawler | all | | cap `CrawlerMaxCallsPerDay` | cap or auto-scale figure |

New calls other specs add, with the cost formulas they must use in their `IQuotaConsumer` (from the roadmap's
unused-API table; each owning spec states endpoint, parameters and frequency itself):

| Unused capability | Owner | Endpoint and parameters | Suggested frequency | Estimate formula |
|---|---|---|---|---|
| Troop tiers | S4 (A2) | `include=troops` on players and alliance members | with existing player and roster reads, no extra calls when the include is added to calls already made | `0` extra if folded into existing calls, else `players × refreshes/day` |
| KvK ranks | S5 (B2) | `/kingdoms/{kid}/kvk/ranks` (players and alliances, per day) | while a prep day is live: every `[kvk.ranks_refresh_minutes]` (30), every `[kvk.ranks_sprint_refresh_minutes]` (10) in the last `[kvk.ranks_sprint_minutes]` (120), plus a start and a final capture | S5 §7 formula, consumer `kvk.live-ranks`: 116 on a live prep day at defaults, 0 on other days |
| `previous_season` | S5 | `/kingdoms/{kid}/kvk` field | already inside the KvK call | 0 |
| Kingdom/player event scores | Q2 | `/players/{id}/event-scores` | on view | observed |
| Outposts | Q2 | `/kingdoms/{kid}/outposts` | every 5–10 min if on | `1440/interval` |
| `members_full` | S4 (A19) | `include=info,members_full` | scheduled off-peak, `[alliance.members_full_hours]` | `trackedAlliances × 24/hours × costFactor(members)` |
| `/players?ids=` | S4 (A24) | 50 ids per call | targets refresh | `ceil(targets/50) × refreshesPerDay` (per id if cost is `PerId`) |
| `id_type=uid` | S4/S5 | param on player calls | n/a | 0 (saves a lookup) |
| `X-Free-Followup`, `max_age` | all | headers and params | n/a | already used by the crawler; planner shows `FreeFollowUp` lines at 0 charged |

Priority: calls from jobs stay `CallPriority.Background`; the planner assumes the existing reserve
`InteractiveDailyReserve` is never planned away. The reserve is kept **per key** by `QuotaGovernor`, so background
lines are compared with `background_capacity` (§6.3), written as a note on the page ("3 keys keep 3,000 each for
visitors").

Note on the numbers: cost kinds below are the resource-key prefixes of §6.3. Sibling specs that still write
`players_batch`, `alliance_members_full`, `kvk_ranks` or `kvk_scores` mean `players`, `alliancefull`, `kvkranks` and
`kvkscores`.

**Every Q1 consumer (the planner's list on day one).** Each spec ships its own `IQuotaConsumer`; this table is the
cross-check (the architecture test above enforces it in code):

| Consumer id | Spec, PR | Endpoint | Est. calls/day at defaults | Switch |
|---|---|---|---|---|
| `home.refresh`, `home.kvk-scores`, `snapshot.job`, `roster.sync`, `refresh.on-view`, `crawler` | S2-6 (existing calls above) | as above | as above (`home.kvk-scores`: 4 normal, 288 on a prep day) | existing settings (`site.<Property>` keys) |
| `me.freshness` | S1 (line inside `snapshot.job`) | `GET /players/{id}` (batched by the snapshot job) | about 1 per linked account | none (part of the snapshot job) |
| `search.live-lookup` | S3-c | `GET /players/{id}` on a user's tap | about 0.15 per daily user (45 at 300 users) | `search.live_lookup_enabled` |
| `intel.player-page` | S4 (existing line) | `GET /players/{id}` with `troops` added | observed | n/a |
| `intel.troops` | S4-c | `include=troops` on existing reads | 0 extra unless the include is charged | `api.include_troops` |
| `intel.targets-refresh` | S4-h | `GET /players?ids=`, alliances, kingdoms | about 40 typical, 360 worst case (per-id) | `targets.tracked_*_cap` |
| `intel.members-full` | S4-j | `GET /alliances/{kid}/{tag}?include=info,members_full` | 5 (one request per alliance, as recorded on 2026-11-16; the observed cost guards it) | `alliance.members_full_enabled` (off) |
| `kingdom.page-boards` | S4-f | `GET /kingdoms/{kid}/ranks?board=alliance_power` | observed, about 120 at 300 users | n/a |
| `boards.capture` | S4-g | `GET /kingdoms/{kid}/ranks?board={slug}` | 30 | `boards.capture_kingdoms_max` |
| `kingdoms.list-record` | S4-a | none (stored copies) | 0 | n/a |
| `kvk.live-ranks` | S5-e | `GET /kingdoms/{kid}/kvk/ranks` | 116 on a live prep day, 0 otherwise | `kvk.ranks_enabled` (off) |
| `kvk.opponent-refresh` | S5-d | `GET /kingdoms/{opp}`, `/alliances/...`, `/players?ids=` | 22 (138 if batches are per id) | `kvk.opponent_refresh_enabled` (off) |
| `kvk.dossier-refresh` | S5-d | `GET /players?ids=` on a button | up to 12 (300 per id) | `kvk.dossier.refresh_enabled` |
| `signups.typed-lookup` | S7-d | `GET /players/{id}` for typed IDs | about 60 | n/a |
| `giftcodes.register-lookup` | S7-h | `GET /players/{id}` when no stored copy | about 20 | n/a |
| `schedule.other-kingdom-fetch` | S7-a | `GET /kingdoms/{kid}/events` on a button | about 40, cap 300 | `schedule.fetch_enabled` |
| `verify.rename` | S8-d | `GET /players/{id}?max_age=60`, calls tagged with the new source `verify` (`ApiCallSource.Verify`) | 80 | `verify.rename.enabled` |

Free stored-data features (insights, schedule, search suggestions, notifications, calendar, copy for chat) declare
`CallsPerDay = 0` lines only where a spec says so; S6 adds no MightPulse call at all.

---

## 8. Admin settings

### 8.1 New settings in this spec (all through the catalog; page = group on `/admin/settings/all`, also embedded on the named admin page)

**Schedule** (page: Schedule mapping)
| Key | Type | Default | Meaning |
|---|---|---|---|
| `schedule.max_items` | int 5–200 | 30 | Most items one schedule query returns by default (was `GameCalendarService.MaxItems`) |
| `schedule.window_days_max` | int 1–120 | 60 | Widest window a caller may ask for (was clamp 1–60) |
| `schedule.default_duration_minutes` | int 5–1440 | 60 | Length of an item with no end time |
| `schedule.dedupe_tolerance_minutes` | int 0–120 | 5 | Same type within this gap is one item |
| `schedule.api_time_wins` | bool | true | API times override owner event times for mapped items |
| `schedule.kind_order` | text list | kvk,api,owner,hunt,reset | Tie-break order of kinds |
| `schedule.reset_items` | int 0–7 | 2 | Daily reset items listed |
| `schedule.mapped_kingdoms` | int list | (home kingdom) | Kingdoms whose API events are mapped |
| `schedule.mapping_tick_minutes` | int 1–60 | 5 | Mapping job interval |
| `schedule.mapping_ahead_days` | int 1–60 | 14 | How far ahead API events are mapped |
| `schedule.reminder_minutes.api` | int 1–1440 | 30 | Lead for `ScheduleItemStartingSoon` on API events |
| `schedule.reminder_minutes.kvk_day` | int 1–1440 | 60 | Lead for KvK days |
| `schedule.unmapped_keep_days` | int 7–365 | 90 | Keep unmapped names this long |
| `schedule.reschedule_match_hours` | int 1–72 | 12 | How far an API start may move and still be the same event |

**Insights** (group "Insights" on All settings, embedded on Data sources → History; no page of its own)
| Key | Type | Default | Meaning |
|---|---|---|---|
| `insights.enabled` | bool | true | Master switch; off returns `NoData` (pages hide verdicts) |
| `insights.min_points` | int 2–30 | 4 | Points needed for a trend |
| `insights.min_span_days` | int 2–60 | 7 | Days the points must span |
| `insights.trend_window_days` | int 7–60 | 14 | Window for the trend rate |
| `insights.trend.player.surge`, `insights.trend.player.grow`, `insights.trend.player.drop` | decimal −50–50 | 4.0, 1.0, −2.0 | Percent per week thresholds (§5.3); a catalog rule requires drop < grow ≤ surge |
| `insights.trend.alliance.surge`, `insights.trend.alliance.grow`, `insights.trend.alliance.drop` | decimal −50–50 | 2.5, 0.5, −1.5 | Same, alliances |
| `insights.trend.kingdom.surge`, `insights.trend.kingdom.grow`, `insights.trend.kingdom.drop` | decimal −50–50 | 1.5, 0.3, −1.0 | Same, kingdoms |
| `insights.percentile_sample_days` | int 1–30 | 7 | Each player's latest snapshot within this many days forms the kingdom sample (§5.4) |
| `insights.relative_margin_points` | decimal 0–10 | 0.5 | "Faster/slower than median" margin |
| `insights.median_min_samples` | int 2–100 | 5 | Entities needed for a median |
| `insights.percentile_min_coverage` | decimal 0.1–1 | 0.6 | Share of kingdom players we must track |
| `insights.percentile_max_age_days` | int 1–30 | 3 | Oldest baseline accepted |
| `insights.percentile_top_cutoff` | int 1–100 | 50 | Show "Top X%" up to this X |
| `insights.neighbour_count` | int 0–5 | 2 | Neighbours per side |
| `insights.projection_window_days` | int 7–60 | 14 | Slope window |
| `insights.projection_max_days` | int 3–365 | 60 | Longest projection shown |
| `insights.anomaly_drop_percent` | decimal 1–90 | 10 | Single-step drop to flag |
| `insights.anomaly_jump_percent` | decimal 1–500 | 15 | Single-step jump to flag |
| `insights.anomaly_min_power` | int 0–1e9 | 500000 | Smallest absolute drop flagged |
| `insights.anomaly_min_power_jump` | int 0–1e9 | 1000000 | Smallest absolute jump flagged |
| `insights.anomaly_min_z` | decimal 0–20 | 3 | Robust z when ≥10 earlier changes |
| `insights.anomaly_max_gap_days` | int 1–14 | 3 | Largest gap between compared points |
| `insights.anomaly_show_days` | int 1–60 | 14 | How long an anomaly stays |
| `insights.anomaly_alliance_percent` | decimal 1–90 | 8 | Alliance power swing to flag |
| `insights.max_verdicts` | int 1–6 | 3 | Lines per entity |
| `insights.cache_minutes` | int 0–120 | 10 | Result cache |
| `insights.baseline_hour_utc` | int 0–23 | 3 | Baseline job start |
| `insights.baseline_keep_days` | int 14–730 | 120 | Baseline retention |
| `insights.kvk_min_elapsed_percent` | int 1–90 | 15 | Pace projection needs this much of the day gone |
| `insights.even_fight_percent` | decimal 0–50 | 5 | Alliance compare "even" band |

**Quota** (page: Quota planner)
| Key | Type | Default | Meaning |
|---|---|---|---|
| `quota.warn_percent` | int 10–100 | 70 | Above this is Tight |
| `quota.headroom_percent` | int 10–100 | 85 | Above this is Over |
| `quota.burst_share_percent` | int 5–100 | 50 | Burst of one feature vs per-minute capacity |
| `quota.visitor_floor` | int 0–1e6 | 500 | Minimum planned visitor calls per day |
| `quota.use_observed_cost` | bool | true | Replace assumed costs with observed |
| `quota.observed_min_calls` | int 1–1000 | 20 | Samples before observed cost is used |
| `quota.assume_site_hit_percent` | int 0–100 | 0 | Free-website hit ratio assumed until measured |
| `quota.cost.<kind>` (one per kind in §6.3: `player`, `players`, `alliance`, `alliancefull`, `kingdom`, `kingdoms`, `ranks`, `events`, `kvk`, `kvkscores`, `kvkmatchups`, `kvkranks`; Q2 adds its own) | enum `PerCall`, `PerId`, `PerMember` | `PerCall` (`players` = `PerId`) | How many calls one request counts as |
| `quota.facts_cache_minutes` | int 0–60 | 5 | Planner input cache |
| `quota.plan_keep_days` | int 14–730 | 180 | Plan history retention |

**Game data**
| Key | Type | Default | Meaning |
|---|---|---|---|
| `gamedata.stale_after_days` | int 7–730 | 90 | "Checked on" older than this shows a warning |
| `gamedata.import_max_rows` | int 10–50000 | 5000 | CSV rows |
| `gamedata.import_max_kb` | int 16–10240 | 1024 | CSV size |
| `gamedata.history_keep_days` | int 30–3650 | 730 | Change history retention |
| `game.troop_tier_max` | int 1–30 | 11 | Highest troop tier (was `Range(1, 11)` in `AdvisorAccount`) |
| `game.tc_level_max` | int 1–60 | 30 | Highest Town Center level in forms |
| `game.troop_types` | text list | infantry,cavalry,archer | Troop types in order: sign-up troop question (S7) and troop badges and table columns (S4). Replaces `SignupService.TroopTypes` |

### 8.2 The sweep: every hardcoded value found

Rule used (decision): **values and rules move; guard rails stay.** A guard rail is a hard limit that protects
the code, the database or the API (min/max constants, column widths, the API's own maximum). A rule is
anything a product owner could reasonably want different.

**A. From overhaul §6**
| Current (file) | New key | Default | Notes |
|---|---|---|---|
| `AllianceSummaryVm.MemberCap = 100` (`Features/Home/HomeViewModels.cs:28`, `_KingdomBody.cshtml:51`) | `home.alliance_member_cap` | 100 (10–500) | |
| `UpcomingEvents.Take = 5` (`HomeViewModels.cs:147`) | `home.upcoming_events_shown` | 5 (1–20) | |
| War Room mode logic (`WarRoom.cs`: KvK live, else next event, else quiet; tiles reset, next, KvK day or "then") | `home.war_room.mode_order` (list: `kvk,event,quiet`); `home.war_room.tile_order` (`reset,next,then`); `home.war_room.kvk_soon_hours` (0 = no limit) | as listed | KvK soon day takes tile 3 only within this many hours. Retired by S9-c with the War Room (§6.4 retired keys) |
| TC buckets ≤20/21–24/25–29/30+ (`AllianceCompare.cs:5–12`) | `alliance.tc_bucket_bounds` (int list) | 20,24,29 | Labels derived from bounds ("≤20", "21–24", "25–29", "30+") |
| `PowerBandCount = 10` (`AllianceCompare.cs:14`) | `alliance.power_band_count` | 10 (4–20) | |
| `ColourIndex` 1..7, `AllianceColour.SeriesCount = 6` | kept in code | 6 | Equals the CSS tokens `--series-1..6`; a design constant, not a rule |
| `KingdomService.BoardLimit = 100` (`:17`) | `kingdom.board_rows_shown` | 100 (10–100) | Fetch limit `RanksLimit = 100` is the API maximum: guard rail |
| `BoardGroups.All` (`Features/Kingdoms/BoardGroups.cs`) | `kingdom.board_groups` (json: id, title key, tile, open by default, slugs) | the current four groups | Slugs checked against `LeaderboardCatalog`; boards in no group fall into an automatic "Other" group |
| Concentration cut-offs 1/10/20 (`PowerConcentration`, `KingdomService.cs:18`) | `kingdom.concentration_cutoffs` (int list), `ranking.power_board_slug` | 1,10,20; `personal_power` | Also used by `HomeViewModels.cs:56`, `PlayerService.cs:98` |
| `HistoryService.TrendDays = 90` | `history.trend_days` | 90 (7–730) | Capped by retention |
| `RosterDays = 30` | `history.roster_days` | 30 (7–365) | |
| `RankingSize = 5` | `history.ranking_size` | 5 (1–25) | |
| `Windows = [7, 30]` | `history.windows_days` (int list) | 7,30 | 1–3 values |
| `KvkRefresh.LiveSeconds = 300` (`KvkViewModels.cs:233`) | `kvk.live_refresh_seconds` | 300 (30–3600) | |
| `HeadToHead.Metrics` (`KvkViewModels.cs:136`) | `kvk.head_to_head_metrics` (list) | `active_players, gov_power, kills, troop_power, migrant_score, mystic_trial` | Allowed values = numeric `KingdomDto` fields in a registry |
| Prep-day count (`AdvisorPlan.KvkStages = 5`, `KvkActivities`) | derived | row count of game table `kvk-prep-days` | No separate key |
| `GameCalendarService.MaxItems = 30`, clamp 1–60 | `schedule.max_items`, `schedule.window_days_max` | 30, 60 | §8.1 |
| Sign-up horizon 60 days (`SignupsController.cs:60,112`) | `events.signup_horizon_days` | 60 (7–365) | |
| `SignupService.TroopTypes` (`:95`) | `game.troop_types` (list, group Game data, §8.1) | infantry,cavalry,archer | One key for sign-ups (S7) and troop badges (S4). Each needs `Troop.<key>` text in all enabled languages (admin check) |
| 24-hour grid (`SignupReports.cs:17`, views) | kept: 24 | | Hours in a day; the availability mask is 24 bits. Grouping is S7's `events.availability_group_hours` (4) |
| Advisor cost tables, KvK day activities, tier ranges | game-data tables, `game.troop_tier_max`, `game.tc_level_max` | §6.5 | |
| Gift-code parser kinds | deferred to F5 (Q2) | | Not in Q1 scope; no value moved |
| Scout fixed `personal_power` board | `ranking.power_board_slug` | `personal_power` | |

**B. Found by grep (not in §6)**
| Current (file) | New key | Default | |
|---|---|---|---|
| `FeedAge.For` 1 min / 60 min / 48 h (`Home/HomeFeed.cs:40–44`) | `ui.age.minutes_until`, `ui.age.hours_until`, `ui.age.days_after_hours` | 1, 60, 48 | |
| `ResilientMightPulseClient.NegativeTtl` 5 min (`:73`) | `api.not_found_memory_minutes` | 5 (1–60) | |
| `MaxAttempts = 3` (`:62`) | `api.max_attempts` | 3 (1–6) | |
| `MightPulseOptions.Timeout` 75 s | `api.timeout_seconds` | 75 (10–180) | |
| `CircuitBreaker` cool-down 2 min | `api.circuit_cooldown_seconds` | 120 (10–900) | |
| `ApiKeyPool.StickyFor` 10 min, `DefaultBlock` 60 s | `api.key_sticky_minutes`, `api.key_block_seconds` | 10, 60 | |
| `MightPulseCache.StaleRetention` 24 h | `api.stale_keep_hours` | 24 (1–168) | |
| `BackgroundRefreshQueue.Capacity = 500` | `api.refresh_queue_capacity` | 500 (50–5000) | |
| `ResourceViews.Keep` 91 days | `views.keep_days` | 91 (7–365) | |
| `RecaptchaValidator` 10 s | `recaptcha.timeout_seconds` | 10 (2–30) | |
| `HealthEndpoint.DbLimit` 3 s | `health.db_timeout_seconds` | 3 (1–30) | |
| `RequestDeadline.RetryAfterSeconds = 5` | `site.retry_after_seconds` | 5 (1–60) | |
| `LoginThrottle.LockDuration` 5 min | `admin.login_lock_minutes` | 5 (1–120) | |
| `SecurityStampValidator.Interval` 5 min | `accounts.stamp_check_minutes` | 5 (1–60) | |
| `PlayerRemovals.CacheLifetime` 60 s | `privacy.removal_cache_seconds` | 60 (0–600) | |
| `ImageStore.RetryFailedAfter` 1 h, fetch timeout 15 s (`ImageStore.cs:34,246`) | `images.retry_failed_hours`, `images.fetch_timeout_seconds` | 1, 15 | |
| Sign-up cookie `ev.EndsUtc.AddDays(30)` (`SignupsController.cs:335`) | `events.edit_cookie_keep_days` | 30 (1–365) | |
| `GovernorClaims.CodeLength = 6` (`:78`) | `claims.code_length` | 6 (4–12) | |
| `TrafficStats.TopCount = 10`, `HourlyUpTo` 3 d | `traffic.top_count`, `traffic.hourly_up_to_days` | 10, 3 | |
| `AdminClaimsController.DecidedShown = 20`; `AdminGiftCodesController.RunsShown`, `InactiveShown = 20`; `AdminBearHuntController.ListShown = 50`, `PreviewShown = 100`; `AdminEventsController.ListShown = 50`; `UserDirectory.PageSize = 50` | `admin.claims_decided_shown`, `admin.runs_shown`, `admin.inactive_shown`, `admin.import_preview_rows`; the three `= 50` lists read the existing `AdminListPageSize` | 20, 20, 20, 100 | |
| `SearchIndex.DefaultRebuildBatch = 200` | `search.rebuild_batch` | 200 (20–2000) | |
| `RedeemEstimate.DefaultCallSeconds = 5` | `giftredeem.assumed_call_seconds` | 5 (1–60) | Estimate only |

**C. Kept in code, with the reason** (guard rails and non-rules): `RanksLimit`, `PlayerBatchSize = 50`,
`IdParsing.MaxCompareIds` (API limits); event code length and alphabet, claim alphabet (URL safety);
`MaxNote` and other VARCHAR widths (schema); `Min*`/`Max*` constants of existing settings (validation bounds);
`ResetPeriodSeconds = 86400`; `TrendPath` 100×32 (SVG viewBox); share-card 1200 px width (OG standard); queue
flush intervals and log queue capacities (internal tuning, no user effect); `RedeemExits` smoothing 0.2;
Kestrel limits (deployment config in `appsettings`).

A test (`NoSweptConstantsTests`) searches the source for each swept constant name and fails if one reappears.

### 8.3 New admin pages
`/admin/quota`, `/admin/settings/all`, `/admin/schedule-mapping`, `/admin/game-data` (§4). Menu entries (final
places from S8 §4.1): Data sources → Quota planner (`quota`); Site & security → All settings (`settingsall`);
Community → Schedule mapping (`schedulemapping`); the new category Game data → Tables (`gamedata`). If S8-a has not
merged yet, the PR adds its line to the nearest existing category and S8-a moves it. Each gets an `AdminSection` id and
an `Admin.Tab.*` label in EN and AR. The Insights, Quota and Game data setting groups are also embedded on their pages
(Insights on Data sources → History).

---

## 9. Access and privacy

| Feature key (added to `FeatureCatalog`, defaults) | Default audience | Use |
|---|---|---|
| `insights.verdicts` | everyone | Verdict lines and sparklines on entity pages (S4/S5 gate on it) |
| `insights.percentiles` | signed-in | Percentile and neighbours |
| `insights.projections` | everyone | Projections |
| `insights.anomalies` | signed-in | Anomaly flags (can embarrass a player) |
| `schedule.view` | everyone | Reading the schedule (S7 pages) |

Audiences follow S1's model, including "preview" for signed-out shared links, and each key can be assigned to
a tier. The admin pages need the owner login only.

Privacy rules:
- **Opt-out (M3).** The loader asks S1's opt-out filter (`IPlayerPrivacy`; `InsightSeriesLoader` carries `[ListsPlayers(PrivacySurface.Board)]`) and
  excludes hidden players from neighbours, "strongest member", top gainers, quantile inputs and medians. A hidden
  player's own insight returns `Status = Removed` with no numbers. Existing `PlayerRemovals` is the source until
  S1 lands.
- **Sensitive data.** Insights never include shield, burn or location. Anomaly text avoids naming a cause as
  fact.
- **Schedule.** Alliance and owner events list only the title, time and sign-up link; no sign-up names.
- **Quota and settings pages** show no key values. `Sensitive` settings are never exported.
- Game data is owner-entered; `license_note` is shown to the owner and the source is shown to users.
- **Privacy catalog (S8 M2).** Each PR adds its `StoreDescriptor`s: `app_settings`, `insight_baselines`,
  `quota_plan_days`, `schedule_mappings`, `schedule_unmapped`, `schedule_reminders_sent`, `game_tables`, `game_rows`,
  `game_row_history` are "not personal" (site setup or public game facts; `game_row_history.changed_by` is the owner's
  admin name). Game tables with per-language names (`names`, `descriptions`) register an `ILocalizedTextSource`
  (`gamedata`) so S8's Languages page lists missing translations.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| API down, no stored events copy | `ApiEventsSource` returns no items; other kinds still show; the service sets `Partial = true` so S7 can say "Game calendar not available right now" |
| Stored copy is stale | Items carry no staleness; S7 shows "from the game calendar, {age} ago" using the copy's data time (returned in `ScheduleResult.SourceAges`) |
| API event renamed by the game | Unmapped until the owner adds a pattern; appears in the unmapped list; existing events stay |
| API shifts a start time | Mapped event moves, `EventRescheduled` raised once; owner-edited events never move |
| Two kingdoms list the same event | Keyed by kid; each item has its own `Kid` |
| Zone id invalid | UTC and a warning in the app log |
| DST gap or overlap | §6.1 rules, tested for Europe/London, America/New_York, Asia/Riyadh (no DST), Australia/Lord_Howe (30 minute shift) |
| Snapshots missing days | `HistoryMath` tolerance applies; below `min_points` the verdict is "Not enough history" |
| Player transferred or renamed | Series is by `uid`, so it follows; a kingdom change is reported as "Moved to Kingdom X", not as an anomaly |
| Percentile coverage low | Falls back to the board, then to nothing |
| Alliance renamed | Series by `aid`; `RenamedFrom` kept |
| Baseline job did not run | Engine uses the last baseline up to `percentile_max_age_days`; older means no percentile; job failure goes to the log (no self-pausing) |
| Opted-out player appears in a roster | Excluded from aggregates; roster size uses the visible count and the text says so only when the difference is above 0 |
| Settings database read fails | Last cached values remain; `FailureMemory` pattern as in `SiteSettingsService` |
| Invalid imported setting | Whole import refused with a per-key error list |
| Quota usage endpoint fails | Uses the last capacity; page shows the failed-check notice; the gate still works with the stale capacity |
| Capacity is 0 or unknown | Verdict is `Unknown` (never "fits"); the switch-on panel says "Cannot compare: no key limits known" and allows switching on |
| Game table missing a row | "Not available" in the Advisor, never zero |
| Two admins save settings together | Per-key rows: no overwrite of the other's keys |

---

## 11. Acceptance checks and test plan

### Acceptance (testable)
Schedule
- With stored events, an owner event, a Hunt and KvK days, `GetAsync` returns them sorted, with correct state at
  a fixed clock.
- A mapped API event "Bear Hunt" at T creates one event (origin `api`) and one Hunt; running the job twice
  creates no second one.
- When the repeat rule already made an event of that type at T + 3 minutes, the mapping adopts it (sets
  `api_name_key`) and creates nothing.
- An API start that moves by 2 hours moves the matched event once and raises one `EventRescheduled`; a move onto a
  start already taken by the same type is skipped and logged.
- A mapping with `lead_minutes` 15 makes `EventStartingSoon` fire 15 minutes before its events.
- The event-type form saves a Weekly Saturday 20:00 Asia/Riyadh rule and previews the next 5 starts.
- An API item and an owner item of the same type within 5 minutes become one item with `AlsoFrom` set.
- A weekly 20:00 `Asia/Riyadh` recurrence yields 17:00 UTC all year; a 20:00 `Europe/London` one yields 20:00
  UTC in winter and 19:00 UTC in summer; the spring-forward gap time is moved forward.
- Converted legacy rules give identical starts to the old `RepeatRule`.
- Unmapped names appear in `schedule_unmapped` once with a growing `seen_count`.
- `ScheduleItemStartingSoon` is raised once per item and lead.

Insights
- A fixture series of +8% over 7 days for a player gives `Surging`; −3%/week gives `Dropping`; growth 2% then
  0.2% gives `Stalling`.
- Fewer than 4 points gives `Unknown` and "Not enough history yet (n days stored)".
- Percentile from a 101-value quantile array equals the interpolated value; coverage 0.5 falls back to the board.
- Projection: a at 90 (+2/day) and b at 100 (+1/day) gives `ceil(10) = 10 days`; equal slopes give none.
- A −12% single-day drop of 2,000,000 power is flagged; −12% of 300,000 power is not.
- A hidden player never appears in neighbours, medians or lists.
- Verdict count never exceeds `insights.max_verdicts`.

Quota
- Planned total equals the sum of line estimates after caps; a feature in the background lane is not counted twice.
- Switch-on of a feature that pushes the plan over `headroom_percent` returns the check panel and does not save
  until `overrideQuota=1`; the override writes an audit row.
- Observed cost replaces assumed cost only after 20 calls, and a fixture where one `players` call lowers
  `remaining_day` by 50 yields a factor near 50 (not 1).
- With a stored scores copy whose prep day covers now, `home.kvk-scores` estimates 288 in the KvK scenario and 4 in
  the normal one; the verdict uses the worse scenario.
- With 3 keys of 10,000 and `InteractiveDailyReserve` 3,000, `background_capacity` is 21,000.
- An enabled Mighty-only line with no Mighty key gives `Over` and "Needs a Mighty key".
- The architecture test fails when a new job tag is missing from `ApiCallSource.Background` or a resource kind has
  no `quota.cost.*` setting.
- Nothing in the planner changes a setting by itself.
- A new class that calls an unregistered endpoint fails the architecture test.

Settings
- Every catalog default is in range and has EN and AR text.
- All settings finds a legacy property (for example "HomeDataRefreshMinutes") as a read-only row linking to its page.
- A `Sensitive` key's row in `app_settings` holds only ciphertext.
- Overriding then resetting a key restores the default; changing the default in code changes un-overridden keys.
- Two concurrent saves of different keys both persist.
- The swept constant names no longer appear in the source.

Game data
- Seeded `building-costs` equals the old `AdvisorUpgradeCatalog` rows exactly (once, in the PR).
- A CSV import preview counts match; apply writes history rows; an invalid row blocks nothing else but is listed.
- The Advisor produces the same plan as before for the existing test accounts.

### Tests
- **Unit:** `InsightMath` (growth, labels, quantile lookup, projection, anomaly, MAD), `Recurrence` (DST cases),
  schedule merge and state, quota arithmetic and verdicts, catalog validation, CSV import parsing.
- **Integration (MySQL test schema `kingshot_test`, via the usual tunnel, never the live schema):** mapping job
  idempotency, baseline job SQL (quantiles and coverage), settings store concurrency, game-data seed equality,
  migration up from the current schema with existing event types converted.
- **Journey (browser):** owner adds a mapping from the unmapped list; owner turns on a feature and sees the quota
  check; owner edits a setting, sees it in the modified list, resets it; owner imports a game-data CSV.
- Tests run with `--artifacts-path .testbuild` and `MaxParallelThreads=2`, per the repo's test notes.

---

## 12. Delivery: PRs (one per feature, stacked where migrations chain)

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
The first draft had seven PRs, three of them L with four or five features each. S2-1 blocks every sibling spec, so
its size slowed all of Q1. Review decision: split the big ones so the part others wait on lands first and small.

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
| 1 | **S2-1 Settings store and catalog** (`ISettings`, `SettingKey<T>`, `SettingDef`, `SettingsCatalog`, `app_settings`, cache and `SettingChanged`, sensitive encryption, the generic group form and `<settings-group>` tag helper, catalog tests) | M | none | 0053 |
| 2 | **S2-1b All settings page** (`/admin/settings/all`: search, legacy read-only rows, modified filter, reset, export/import with diff) | M | 1 | none |
| 3 | **S2-2 Settings sweep, overhaul §6 list** (§8.2 A) | M | 1 | none |
| 4 | **S2-2b Settings sweep, grep list** (§8.2 B, mostly `MightPulse/` and admin lists; `NoSweptConstantsTests`) | M | 1 | none |
| 5 | **S2-3 Insight engine** (math, loader, engine, baseline job, kingdom snapshot columns, `kid` index, verdict resource keys EN+AR) | L | 1 | 0056 |
| 6 | **S2-4 Schedule model** (types, sources, service, `Recurrence`, event-type recurrence editor, adapters for calendar, War Room, mood) | L | 1 | 0057 (`schedule_recurrence`: event_types, events columns incl. `reminder_minutes`) |
| 7 | **S2-5 Schedule mapping and reminders** (mapping tables, job, admin page, domain events) | M | 6 | 0063 (`schedule_mapping`) |
| 8 | **S2-6 Quota planner** (`IQuotaConsumer`, consumers for existing calls, cost kinds, observed spend, scenarios, planner page, plan record job, `ApiCallSource.Background` rule, architecture test) | M | 1 | 0058 |
| 9 | **S2-6b Switch-on gate** (`IQuotaGate`, `_QuotaCheck` panel wired into the generic group form and legacy switch forms, override audit) | S | 8 | none |
| 10 | **S2-7 Game-data tables, read side** (tables, seeder, `IGameData`, `Kvk.Theme.*` names, Advisor switched over, `AdvisorUpgradeCatalog.cs` deleted) | M | 1 | 0059 |
| 11 | **S2-7b Game-data admin** (`/admin/game-data` grid, CSV import/export with preview, history view) | M | 10 | none |

Order: 1 first, then everything else can run in parallel as stacked PRs where migrations chain (6 → 7).
S3–S8 depend on PR 1 for their settings and on PRs 5, 6, 8 for their engines; only features with a switch need 9;
S4-d and S5-b need 10, not 11. The global order in `2026-12-06-q1-index.md` now carries S2-1b, S2-2b, S2-6b and S2-7b
(none adds a migration, so no migration number moved). Each PR goes through the Codex review loop, none is merged
by an agent (merge deploys).

---

## 13. Owner check

None. Decisions made here that the owner may want to veto later: the default trend thresholds (§5.3), the
anomaly sizes (§5.6), and "no free-website discount until measured" in the quota planner.

## Interfaces this spec expects from siblings
- S1: the opt-out filter (`IPlayerPrivacy`), `MeContext` for the "Mine" schedule filter, feature-key
  audiences including "preview".
- S4: counts of targets for `QuotaFacts.TargetsTotal`, and the quota consumers for troops, targets refresh and
  `members_full`.
- S5: the KvK quota consumers (`kvk.live-ranks` replaces the old "288 a day" example), and S5 builds the KvK sentence
  with `VerdictFactory` (defined in §6.2).
- S6: handlers for `ScheduleItemStartingSoon`, `EventRescheduled`, `KvkDayEnded`; S6 uses `IScheduleService.FindAsync`
  for reminders and `GetAsync(...).Items` for the calendar feed.
- S7: pages on `IScheduleService`; deletes `EventsService` and the Events hub; `events.availability_group_hours`;
  reads `ScheduleResult.Partial` and `SourceAges` for its notices.
- S8: admin menu placement, the "Needs you" queue reading `IScheduleMappingQueue` and the quota verdict.
- S9: nothing new; S9 reads `SeriesInsight.Rel7`/`Rel30` (§6.2) and retires the `home.war_room.*` keys by §6.4.
