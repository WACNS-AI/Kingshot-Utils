# Q1 S5: KvK — verdict and day bars, live prep boards, opponent dossier, pairings (2026-12-06)

**Status:** Draft for review
**Roadmap IDs covered:** B1 (verdict line and day-by-day bar), B2 (live prep leaderboards from `kvk/ranks`), B9 (opponent dossier), B15 (pairings page). Also provides `IKvkOpponent` for S3.
**Overhaul plan sections covered:** §4.8 (KvK: verdict line, opponent dossier, pairings, "make the 300 s live refresh and the head-to-head metric list admin settings" is owned by S2's sweep; this spec only reads those keys). Not covered here: prep-day planner (B4, Q2), season history (B5, Q2), member contribution (B3, Q2), Elo rating (B6, Q4), share cards (B16, Q2), battle-day tools (B10 to B13, Q2/Q4).
**Depends on (sibling specs, in this folder):**
- `2026-12-06-q1-s1-me-and-access-design.md`: `IMeAccessor` and `MeContext`, the audience grammar and `FeatureGate`, `[Previewable]` and `PreviewContent`, `ISensitiveData` (`SensitiveGrants`, `ShieldState`), `IPlayerPrivacy` and `[ListsPlayers]`, the feature keys `kvk.prep-board`, `kvk.dossier`, `kvk.shield-status`, `kvk.matchups` (key table: S1 §6.3).
- `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: `IInsightEngine` (kingdom and alliance growth series), `InsightMath` (`Lead`, `PointsToWin`, `PaceProjection`), `Verdict` and `VerdictFactory`, `IQuotaConsumer` and `IQuotaGate`, the settings catalog (`ISettings`, `SettingDef`), `IGameData` (table `kvk-prep-days`), the domain event `KvkDayEnded`, and the feature key `insights.verdicts` (owned by S2, listed in S1's key table).
- `2026-12-06-q1-s3-navigation-search-changelog-design.md`: the KvK tab and its menu rows; this spec supplies `IKvkOpponent` and the three rows.

> **Changed by the design critique fix plan** (`2026-12-06-design-critique-fix-plan.md`, §3.2 to §3.5, §3.7): (1) **S5-b grows from S to M**: day badges are numbered shield badges ("1" to "5", Latin digits, `K/_ShieldBadge`) instead of roman numerals; a scoreboard head (both totals as scoreboard numerals, the centre "VS" shield seal, the tally) sits above the day rows; `_HeadToHead` becomes a **mirrored** head-to-head (us at the inline start, them at the inline end, bars growing outward from the centre), which the dossier reuses. (2) New PR **S5-b2 "War room"** (S, after S5-b and DC-6): `/kvk` opens the visitor's kingdom with no input (through the fix plan's `IEntryContext`: user, remembered `kc_last`, site), and `/kvk/{kid}` during a pairing is the war room: a war band with the phase bar, the phase countdown and a Live pill, the page's own kingdom phase setting the mood for that response, and the live edge light on the top and tab bars. (3) **S5-c creates `K/_DivisionStrip`** (the dossier's town-centre levels become division strips for both kingdoms, divisions from `alliance.tc_bucket_bounds`) and shows the top-10 concentration as `K/_Ring` for both kingdoms (`K/_Ring` from whichever of S5-c and S9-a lands first). (4) The KvK tab's first item is "War room" (`kvk.warroom`, was `kvk.matchup`).

Names marked "(from S2)" or "(from S1)" are those siblings' real names and signatures (`VerdictFactory` is defined in S2 §6.2).

---

## 1. Goal and success checks

A kingdom's leaders and members can answer, in one glance and without leaving the site, "Are we winning prep, what scores today, and who are we fighting?"

When this ships a visitor can:

1. Open `/kvk/{kid}` and read one sentence: *"Prep: we lead 3–1 · today is Research day · need +2.1M points to win today"*, with the estimate part clearly marked, followed by a day-by-day bar chart that shows **both** kingdoms' score on every prep day.
2. Open `/kvk/{kid}/prep` and see the live top-100 prep boards for each day, for players and for alliances, for both kingdoms of the pair side by side (or one at a time on a phone), with their own row highlighted.
3. Open `/kvk/{kid}/opponent` (signed in) and read a dossier on the opposing kingdom: top alliances, top players, power composition, 30-day growth against ours, and (with the shield/burn grant) a "who to hit" list of strong players with no shield.
4. Open `/kvk/matchups` and see each pairing **once**, with both kingdoms' power and power rank and an "expected favourite" chip.
5. Use `IKvkOpponent` (S3 quick chips "KvK opponent" and "Opponent's top alliance" start working).

Success checks (also in section 11):

- The pairings list shows N/2 rows for N kingdoms, not N.
- With scores stored, the verdict line appears with no new API call. With `kvk.ranks_enabled` on and the quota check accepted, the prep boards fill in on a schedule that costs 116 charged calls on a live prep day and 0 on other days (section 7).
- A signed-out visitor never sees shield status; a signed-in visitor sees it only if the audience on `kvk.shield-status` allows it.
- An opted-out player appears nowhere on the prep boards, dossier or who-to-hit list with a name.

---

## 2. Current state (what is wrong)

| What | Where | Problem |
|---|---|---|
| Verdict | `Features/Kvk/Views/Kvk/_Matchup.cshtml` around line 93 (`<p class="k-kvk-verdict" data-kvk-verdict>`), strings `Kvk.Tally` ("Won {0} of {1} prep days"), `Kvk.Ahead`/`Kvk.Behind`/`Kvk.Level` | Only two facts: days won and total lead. No day theme, no "points to win today", no estimate, not a sentence. `KvkVm.DaysWon`, `DaysEnded`, `Lead` are the inputs. |
| Day list | same file lines 157–209 (`<ol class="k-kvk-days">`), `KvkViewModels.cs` (`PrepDays.Build`, `KvkDayVm`) | Each day shows both numbers as plain text and a tiny share bar. The bar has no numbers beside it and does not read as a chart. No day theme (what scores that day). |
| Live refresh | `KvkRefresh.LiveSeconds = 300` in `KvkViewModels.cs:233` | Hardcoded. S2's sweep moves it to `kvk.live_refresh_seconds`. This spec reads the key. |
| Head-to-head | `HeadToHead.Metrics` in `KvkViewModels.cs:136`, `_HeadToHead.cshtml` | Hardcoded metric list. S2 moves it to `kvk.head_to_head_metrics`. Reused by the dossier. |
| Prep boards | none | `GET /kingdoms/{kid}/kvk/ranks` is never called. `RanksResource` and `LeaderboardCatalog` cover only `/kingdoms/{kid}/ranks` (the 26 all-time boards). |
| Opponent | `KvkService.GetAsync` fetches the opponent's `KingdomDto` for the head-to-head only | No view of the opponent's alliances, players, shields, composition or growth. The kingdom copy already carries the 26 boards x 100 rows (memory note `mightpulse-quota-facts`), so the data is mostly already stored. |
| Pairings | `KvkMatchupIndex` (`kvk_matchups`, migration `0044_kvk_matchups.sql`), `Views/Kvk/Matchups.cshtml` | `Rows()` writes one row per kingdom, so a pair K1/K2 is stored and listed twice ("each pair is listed twice", overhaul §4.8). Columns are names only: no power, no rank, no favourite. The "Pair" count chip is therefore double. |
| Home kingdom | `KvkController.Index` uses `HomeKingdomResolver` | S1 replaces this with `IMeAccessor` (`MeContext.Kingdom.Kid`). |
| Access | `FeatureCatalog` has only `kvk.matchups` (`everyone`) | New keys come from S1 (section 9). |
| Navigation | `SiteNavigation.cs` has one KvK item | S3 builds the five-tab menu and asks this spec for three rows. |
| Day themes | S2 seeds the game table `kvk-prep-days` from `AdvisorStrategy.KvkActivities` and `Advisor.KvkStage.1–5` | Not shown on the KvK page today. |

What is already good and must stay: `KvkService.GetAsync` (matchup first, then scores and both kingdoms together, one wait budget), `PageResult`/`DataStatus`/`SecondaryFetching` states, `BrowseOtherGate`, the countdown partial, `K/_PhaseBar`, `Kvk.*` resource keys, bye handling, `KvkEmptyFacts`.

---

## 3. Design overview

| Piece | Route | Feature key | Data source | Per-view API calls |
|---|---|---|---|---|
| Verdict + day bars (B1) | `/kvk/{kid}` (existing) | none (page gate `BrowseOtherGate`); verdict text switch `insights.verdicts` | stored scores copy, `IGameData`, `InsightMath` | 0 beyond today |
| Prep boards (B2) | `/kvk/{kid}/prep` | `kvk.prep-board` | table `kvk_prep_ranks`, filled by `KvkRanksJob` | 0 |
| Opponent dossier (B9) | `/kvk/{kid}/opponent` | `kvk.dossier`; shield column and who-to-hit need `kvk.shield-status` | kingdom copy, snapshots, stored player copies, `IInsightEngine` | same as today's matchup page (the opponent kingdom is already fetched there and cached) |
| Pairings (B15) | `/kvk/matchups` (existing) | `kvk.matchups` | `kvk_matchups`, `kingdom_snapshots` | same as today |

Decisions:

- **D1.** Pages read stored data. New calls come only from background jobs and one capped, optional "Refresh shields" button. The one exception is not new: the dossier reads the opponent kingdom through `GetKingdomAsync(opp)` exactly as the matchup page already does (a cache hit after a matchup view, else the same single visitor-lane call). Preview and signed-out paths stay free (S1 `StoredOnly`).
- **D2.** `kvk.prep-board` is `everyone`, `kvk.dossier` is `signed-in`, `kvk.shield-status` is `signed-in` (S1 defaults). None is `Previewable` except the existing `kvk.matchups`. The owner can change any of them in Feature access.
- **D3.** No new feature keys. The refresh button rides on `kvk.dossier`.
- **D4.** In Q1 "rating" in the pairings list means **power rank**. A real rating (Elo, B6, Q4) plugs into the same column and the favourite rule through `IKvkStrength` (section 6.6). The page text says "Power rank", not "Rating", until B6 exists.
- **D5.** Menu rows for S3: `kvk.opponent` (label "Opponent", gate `kvk.dossier`) and `kvk.prep` (label "Prep", gate `kvk.prep-board`). `kvk.history` is **not** added in Q1 (B5 is Q2). The page `/kvk/{kid}/prep` is the home of the Q2 prep coach (B4) as well, which is why the label is "Prep" and not "Boards".
- **D6.** "Our kingdom" is `MeContext.Kingdom.Kid` (S1). A page for `/kvk/{kid}` treats `kid` as the "us" side, whoever the visitor is.

---

## 4. User-facing design

### 4.1 `/kvk/{kid}`: verdict line and day bars (B1)

#### 4.1.1 The verdict line

Replaces the `data-kvk-verdict` paragraph. It is a sentence of up to four parts joined with " · ". Each part is one S2 `Verdict` (id, severity, text key, args), built by `KvkVerdictBuilder` (section 6.1).

Examples (English):

| Situation | Line |
|---|---|
| Day III live, we lead 2–0 on ended days, behind today | **Prep: we lead 2–0 · today is Research day · need +2.1M points to win today** |
| Same, plus pace estimate disagrees with the current lead | …… · `Estimate` on pace to finish 0.4M short |
| Day III live, we lead today | Prep: we lead 2–0 · today is Research day · leading today by 1.2M |
| Two days ended, 1–1 | Prep: level at 1–1 · today is Training day · need +0.3M points to win today |
| Day I live, nothing ended | Prep has started · today is Building day · need +0.6M points to win today |
| Between days | Prep: we trail 1–2 · next is Day IV, Hero day, starts in 5 h |
| All days ended, we won 3–2 | Prep finished: we won 3–2 |
| All days ended, lost | Prep finished: we lost 2–3 |
| Bye | No line (the bye note stays) |
| Scores not published | No line (the existing "scores not published" note stays) |

Parts:

1. **Tally** (always when any day has ended): `Kvk.Verdict.Lead` "we lead {w}–{l}", `Kvk.Verdict.Trail` "we trail {w}–{l}", `Kvk.Verdict.Level` "level at {w}–{l}". Ties on a day count for neither side. "Prep:" is the label prefix (`Kvk.Verdict.Prefix`). No ended day: `Kvk.Verdict.Started` "Prep has started" (a day is live) or `Kvk.Verdict.NotStarted` "Prep starts in {when}" (the countdown partial supplies the live number).
2. **Day theme** (setting `kvk.verdict.show_theme`, default on): `Kvk.Verdict.Theme` "today is {theme} day", where `{theme}` is the text of the row's `theme_name_key` from `IGameData.RowAsync("kvk-prep-days", "day:{n}")` (S2: short names `Kvk.Theme.Building` "Construction", `Kvk.Theme.Research` "Research", and so on). The row's `advice_key` (`Advisor.KvkStage.N`) is a full advice sentence and is never put in this line. If the row or its name key is missing, this part is left out; nothing is invented. Between days: `Kvk.Verdict.Next` "next is Day {numeral}, {theme} day, starts in {when}".
3. **Points to win today** (only while a day is live): `need = InsightMath.PointsToWin(homeDayScore, oppDayScore)` (S2 §5.8) = `max(0, opp − home + 1)`. If `need > 0`: `Kvk.Verdict.Need` "need +{points} points to win today". If we lead: `Kvk.Verdict.LeadingToday` "leading today by {points}". Points use the compact number formatter (`Html.CompactNumber`). This part is a plain difference of two published numbers, so it is **not** marked experimental.
4. **Pace estimate** (setting `kvk.verdict.show_pace`, default on): `InsightMath.PaceProjection(score, elapsedFraction, dayLength)` (S2 §5.8) for both sides. Shown only if (a) it returned a value (`elapsedFraction ≥ insights.kvk_min_elapsed_percent`, S2 default 15%), (b) the stored scores are no older than `kvk.verdict.stale_minutes`, and (c) the projected winner differs from today's current leader (if they agree the part adds nothing). Text: `Kvk.Verdict.Pace.Short` "on pace to finish {points} short" or `Kvk.Verdict.Pace.Ahead` "on pace to finish {points} ahead". It carries an `Estimate` chip (`Kvk.Verdict.Estimate`, tooltip `Kvk.Verdict.Estimate.Help`: "Based on today's pace so far. Scoring is not even through the day, so this can be wrong."). The chip is the "experimental" mark required by overhaul §4.8; S2 already forces `Experimental = true` on this value.

Severity (for colour and icon; never colour alone, each severity has an icon and the words carry the meaning): tally Lead = Good, Trail = Warn (Bad when the trail is larger than the days left), Level = Neutral; need-to-win = Warn, leading today = Good; pace short = Warn.

Rules:

- If the `insights.verdicts` key is not allowed for the visitor (owner switched verdicts off), the page falls back to today's two plain facts ("Won {0} of {1} prep days", "Ahead by …"). Those are facts, not estimates, and stay.
- If the stored scores are older than `kvk.verdict.stale_minutes` (default 30) while a day is live, the line gets a suffix `Kvk.Verdict.AsOf` "(scores as of {time})" in the visitor's local time, and the pace part is dropped.
- The line is inside the existing hero card (`k-kvk-board`), directly under the two big scores. It is a real `<p>` with `aria-live="polite"` so screen readers hear changes after a reload (the page reloads itself while live, see 4.1.3).
- Phone: the sentence wraps; parts stay in one paragraph, the `Estimate` chip stays inline after its part. No truncation.

#### 4.1.2 The day-by-day bar

Replaces the `<ol class="k-kvk-days">` list (same section id `prep-title`, heading `Kvk.PrepDays` "Prep days"). A new partial `Features/Kvk/Views/Kvk/_DayBars.cshtml` renders one row per day.

Each row (desktop, at least 720 px):

```
 [II]  Research day          ● Live · ends in 3 h 12 m
 4.2M  ██████████████▌░░░░░░░░░░░░░░░░░░░░░  3.9M     +0.3M us
```

- Left: day badge (a numbered shield badge "1" to "5", Latin digits, `K/_ShieldBadge` with its state icon in the corner; fix plan §3.4; it replaces the roman numeral of `k-kvk-day__badge`), then the theme text from `kvk-prep-days` (omitted if missing), then a status chip (`Soon`, `Live`, `Ended`; existing keys `Kvk.Day.*`) and, when ended, a result chip `Won` / `Lost` / `Tied` (existing `Kvk.Result.*`).
- The **bar** is a mirrored two-part bar: our score on the inline-start (`--k-series-1`), theirs on the inline-end (`--k-series-2`). These are the v2 chart-series tokens; v2's default theme (Night: true black with a violet-to-cyan accent) has no gold, and the old `--us`/`--them` colours are not used. Bar fill is each side's share of the two day scores (`home / (home + opp)`, same maths as today's `PrepDays`). Both scores are printed at the two ends of the bar, in `dir="ltr"` numerals with the compact formatter; the exact figure is in the `title` (and `aria-label`).
- Right: the signed margin for the day (`+0.3M` for us, `−0.5M` when behind; `Kvk.Day.Margin`). Winner's score is bold and carries a check mark icon (shape plus weight, not colour alone).
- A live day has a pulsing "Live" dot (existing `k-kvk-live`) and, when the pace part is shown, a thin tick on the bar at the projected share (`title` "Projected finish, estimate").
- A day not yet started (`Soon`): a dashed empty track and the text `Kvk.Day.StartsIn` "Starts in {when}" (begin time local, UTC in tooltip, existing `Html.LocalTime`).
- A day whose scores are missing though it has ended (partial data): track with "No score published" (`Kvk.Day.NoScore`).
- Last row: **Total** row with the same bar over the season totals (`HomeScore`, `OpponentScore`) and the days tally `3–1` as a chip.

Phone (below 720 px): each row becomes a card: first line badge + theme + chips; second line the bar full width (12 px tall); third line two scores left and right under the bar ends, the margin centred. Rows stay 72 px or more tall so the targets are not cramped. The bar uses logical properties, so in Arabic the "us" side is on the right (inline-start) and the layout mirrors; numerals stay `dir="ltr"`.

Data attributes keep today's test hooks (`data-prep-day`, `data-outcome`, `data-status`).

Accessibility: each bar has `role="img"` and an `aria-label` such as "Day II, Research day: Kingdom 240 4.2M, Kingdom 241 3.9M, Kingdom 240 won by 0.3M". The tallies are text, so no information is colour-only.

#### 4.1.3 Page states

| State | What shows |
|---|---|
| Loading (scores being fetched in the background) | Existing `SecondaryFetching` note where scores belong; day bars are skeleton rows (5 grey tracks) |
| Scores not published | Existing note `Kvk.ScoresNotPublished`; no verdict; no bars |
| Bye | Existing bye block; no verdict, bars or dossier link; the Prep link is hidden |
| API problem (matchup failed) | Existing `_ApiProblem` partial |
| Scores older than `kvk.verdict.stale_minutes` during a live day | Verdict suffix "(scores as of {time})"; the page-level `DataStatus` banner stays |
| No access / signed out | `/kvk/{kid}` is open to everyone today (subject to the site wall and `BrowseOtherGate`). Unchanged. |
| Preview (signed-out, wall on) | `/kvk/{kid}` is not `Previewable` in Q1; the wall behaves as today |

Below the hero and bars, a **link row** (existing `K/_Row` partials): "Opponent dossier" (if `kvk.dossier` is not Hidden and there is an opponent), "Prep boards" (if `kvk.prep-board` is not Hidden), "All pairings" (existing). A link whose gate is `NeedsSignIn` is still shown, with a lock icon; it leads to the standard gate notice (S1 §4.4).

Auto-reload keeps working: `KvkRefresh.Seconds` now returns `kvk.live_refresh_seconds` (S2) instead of the constant.

### 4.2 `/kvk/{kid}/prep`: live prep boards (B2)

Header (`K/_PageHeader`): title "Prep boards", lede "The top 100 players and alliances for each prep day, for both kingdoms." (`Kvk.Prep.Title`, `Kvk.Prep.Lede`).

Controls (a `GET` form, no JavaScript needed; chips are links):

1. **Day tabs**: `I II III IV V` (count from the stored scores copy; numerals as in the bars). Each tab shows a state mark: live dot, check (ended and captured), dash (soon). Default tab: the live day, else the latest ended day, else Day I. Query `?day=3`.
2. **Kind**: `Players` | `Alliances`. Query `?kind=players|alliances`. Default `players`.
3. **Scope** (desktop shows both columns, so this is mainly for phone): `Both` | `{us}` | `{them}`. Query `?scope=pair|us|them`. Desktop default `pair`; phone default `us` (the page picks by the `Sec-CH-UA-Mobile` hint or a viewport-based CSS layout; the server renders both columns and CSS hides the second below 720 px unless `scope=pair` was chosen explicitly, so no sniffing is needed).

Freshness strip under the controls:

> **Live** · Updated 12:35 (4 min ago) · next update about 12:55

`next update` is computed from the job schedule (section 6.2), shown only for a live day and only if `kvk.ranks_enabled` is on. For an ended day: "Final standings, captured 00:11". `Kvk.Prep.Updated`, `Kvk.Prep.Next`, `Kvk.Prep.Final`.

**Me card** (setting `kvk.prep.show_me_card`, default on) above the tables, only for a signed-in linked visitor whose governor is in the shown rows: "Your rank on Day III: #14 · 310K points". If the visitor's alliance is in the alliance board: "Your alliance: #3 · 12.4M". If not present: "You are not in the top 100 for this day." (never a guess at a lower rank). Opted-out visitors: card is omitted.

**Tables** (existing `k-table`), one per kingdom, each headed by the kingdom ("Kingdom 240" + name) and the **top-100 total** ("Top 100 total: 18.2M"):

| Players table | Alliances table |
|---|---|
| Rank · Player (name, link to `/players/{governorId}`, alliance tag chip) · Points | Rank · Alliance (tag chip + name, link to `/alliances/{kid}/{tag}`) · Members (if the board carries it) · Points |

- Rows shown: `kvk.prep.rows_shown` (default 25) with a "Show all 100" link (`?rows=all`). The row of the viewer's governor and the viewer's alliance tag are highlighted (`aria-current="true"` plus a left bar).
- Each row has a thin bar under the points showing points relative to the table's rank 1 (so the decline is visible).
- Rank gaps: ranks are the API's; if two rows tie, both keep the API rank.
- Masked rows (opted-out player): name shows "Hidden player" (S1 `Privacy.HiddenPlayer`), no link, rank and points stay (S1 surface `Board` = mask).
- On a phone the two tables stack (selected scope first); rows are 56 px, two lines (name over alliance tag, points right).

Footer: "Boards show the top 100 only. Points are as the game reports them." (`Kvk.Prep.Footer`) and a link back to the verdict page.

States:

| State | Text |
|---|---|
| Collection switched off (`kvk.ranks_enabled` off) | "Live prep boards are not being collected yet." Visitors see no more. The owner sees a second line "Switch them on in Settings, KvK. The quota check shows what it costs." with the admin link. |
| Kingdom not tracked | "We collect prep boards for Kingdom {home} and its opponent. Kingdom {kid} is not tracked." (When `kid` is not the home kingdom, an extra kingdom, or its opponent.) |
| Day not started | "Day {numeral} starts in {when}. The board fills in once it starts." |
| Live day, first capture not yet done | "Waiting for the first update (about {minutes} minutes after the day starts)." |
| Live day, data older than `kvk.ranks_stale_minutes` (default 90) | The page shows the last data with a yellow strip: "The last update was {age} ago. We keep trying." (no self-pausing: failures go to logs) |
| Ended day with no capture (job was off) | "We did not capture this day." |
| No Mighty key (API refused the endpoint) | Visitors see the "stale" or "not yet" text above; the owner sees "The key pool has no Mighty key for this call." in admin only |
| Opponent has no board rows yet (we have ours) | The column shows "No data for Kingdom {kid} yet." |
| API disabled (`MightPulseApiEnabled` off) | Same as "not collected" |
| Gate: audience set to `signed-in` or stricter | S1 gate notice (sign in / link / verify) |
| Bye | "Kingdom {kid} has no opponent this season, so there are no prep boards." |

### 4.3 `/kvk/{kid}/opponent`: opponent dossier (B9)

Requires `kvk.dossier` (default `signed-in`). `{kid}` is "us". The opponent is the other side of `{kid}`'s pairing. If `{kid}` is itself listed as the opponent of someone, that someone is shown (a pair works from either side). Not previewable: a signed-out visitor sees the standard sign-in notice with the text "Sign in to see the opponent dossier." (`Gate.Kvk.Dossier`).

Header card: "Dossier: Kingdom {opp}" and the opponent's name; chips for the season, the stage, "Power #{rank}" and the as-of time of the kingdom copy ("Data as of 3 Dec 14:00"). A switch link "Prep boards" and "Back to matchup".

Sections, top to bottom (desktop is a two-column grid at 1024 px and above; phone is one column with each section a collapsible `K/_Fold`, the first two open):

1. **Head-to-head** (the mirrored `_HeadToHead` from S5-b, fix plan §3.4; metrics from `kvk.head_to_head_metrics`).
2. **Growth, last {kvk.dossier.growth_days} days** (default 30): two lines overlaid in the existing server-drawn trend path (100x32 viewBox; us `--k-series-1`, them `--k-series-2`, the same tokens as the day bars), with the percent change for each ("They: +4.1% · We: +2.3%") and a one-line comparison "They are growing faster than us" / "We are growing faster" / "Growing at a similar pace" (within `kvk.dossier.growth_similar_points`, default 1 percentage point). Source: `IInsightEngine.KingdomAsync(kid)` for both (S2: `SeriesInsight.GrowthPctWeek`, `Delta30`). Fewer than 7 stored days: "Not enough history yet ({days} days stored)" (`Insight.Trend.Unknown`).
3. **Top alliances** (top `kvk.dossier.alliances_shown`, default 5): table with rank, tag + name (link), power, members, power as a share of the kingdom, growth over the growth window (from `IInsightEngine.AllianceAsync(kid, tag)`), and the `alliance_kills` rank when present. Source: the stored kingdom copy boards `alliance_power` and `alliance_kills`.
4. **Top players** (top `kvk.dossier.players_shown`, default 20): rank, name (link), alliance tag, power, town center level (when a stored player copy has it; else `–`), and, **only when the visitor has the shield grant** (see 4.3.1), a "Shield" column. Source: the kingdom copy `personal_power` board; extra fields from stored player copies (stored only).
5. **Composition** (opponent and us in parallel bars):
   - *Power concentration* (drawn as `K/_Ring` for each kingdom, fix plan §3.7): share of the kingdom's governor power held by the top 10 and top 50 players (`kvk.dossier.concentration_tops`, default `10,50`): `sum(board rows 1..n) / KingdomDto.GovPower`. A kingdom with a few huge players reads differently from a wide one.
   - *Alliance spread*: share of kingdom power in the top 3 alliances (`sum(top alliance power) / kingdom power`).
   - *Town center divisions*: a `K/_DivisionStrip` per kingdom (us first; this PR creates the partial, fix plan §3.7) with divisions from `alliance.tc_bucket_bounds`, plus a list of the `kvk.dossier.tc_levels_shown` (default 6) most common levels among stored players of that kingdom (latest `player_snapshots` day, opted-out excluded), with a coverage line "Based on {n} of {total} players we track." (S2 wording `Insight.Pct.Basis`).
6. **Who to hit** (gated by `kvk.shield-status`, see 4.3.1).

Every section shows its own "as of" time and works if the others are empty.

#### 4.3.1 Shield status and "Who to hit"

Shield and burn are sensitive (S1 §6.7). The dossier asks `ISensitiveData.GrantsAsync("kvk.shield-status")`. Three outcomes:

| Visitor | Top players table | Who to hit |
|---|---|---|
| Grant true | Shield column shown | List shown |
| Grant false, because the audience needs sign-in, link, verification or a plan | No Shield column at all (not blurred, not hinted per row) | A locked panel: title "Who to hit is locked", and the S1 gate sentence (`NeedsVerification` → "Verify your account to see shield status." and so on, with "Or get the {plan} plan." when `AlsoPlanName` is set) |
| Audience is `off` or `owner` and the visitor is not the owner | Same as above, but the panel is not drawn (`Hidden`) | Not drawn |

Shield state per row is `ISensitiveData.ShieldOf(player, grants, now)` (S1) from the stored player copy: `None`, `Shield` (ends at), `Burn` (ends at), with the copy's `DataTime`. Display:

| State | Chip |
|---|---|
| `Shield`, copy fresh (`sensitive.shield_max_age_minutes`, S1 default 60) | "Shield · ends in 3 h" (`Kvk.Shield.Active`) |
| `Shield`, copy older | "May have shield · as of 09:10" (`Kvk.Shield.Maybe`) |
| `Burn`, fresh | "Burning · 40 min left" (`Kvk.Shield.Burning`), flame icon |
| `None`, fresh | "No shield" (`Kvk.Shield.None`) |
| `None`, older | "No shield as of 09:10" (`Kvk.Shield.NoneOld`) |
| No stored player copy | "Unknown" with a dash (`Kvk.Shield.Unknown`) |

**Who to hit** rules (all numbers are settings, section 8):

1. Pool = the first `kvk.dossier.target_pool` (default 100) rows of the opponent's `personal_power` board.
2. Remove opted-out players (S1 surface `Target` = drop: they vanish, not masked).
3. Remove players with power below `kvk.dossier.target_min_power` (default 0, so none).
4. Keep players whose stored copy is **fresh enough**: copy age at most `kvk.dossier.target_max_age_minutes` (default 240) **and** `ShieldOf` is `None` or `Burn`. These are the confirmed targets.
5. Players with older copies, or no copy, go to a collapsed group "Unconfirmed ({n}): data older than {hours} h" and are never ranked as targets. A player with `Shield` fresh is excluded (not shown).
6. Order confirmed targets by power, highest first (ties by alliance tag then name). Show `kvk.dossier.targets_shown` (default 15).
7. A burning player stays in the list with a flame chip (`kvk.dossier.show_burning`, default on; off drops them).

Row: rank in kingdom, name (link), alliance tag, power, shield chip, and "as of" age. Header note: "Based on stored data as of {time}. Shields change fast, so refresh before you attack." (`Kvk.Targets.Note`).

**Refresh shields** button (setting `kvk.dossier.refresh_enabled`, default on; needs the shield grant): fetches `GET /players?ids=` for the first `kvk.dossier.refresh_players` (default 25) candidates of the pool (confirmed first, then unconfirmed), one batch call, through `PlayerBatch.RefreshAsync` (source tag `refresh`). The call sends `max_age=60` (the API minimum, `MightPulseHttpClient.MinMaxAgeSeconds`) and `wait=kvk.dossier.refresh_wait_seconds` (default 15, at most 60): without them MightPulse may answer from its own copy up to an hour old (its default `max_age` is 3600 s), and a "refresh" would show stale shields. `PlayerBatch.RefreshAsync` has no such parameters today; S5-d adds optional `maxAgeSeconds` and `waitSeconds` and passes them through the refresher. A player that still comes back `fresh: false` keeps its old chip with "updating…"; the follow-up read within 10 minutes is free (`X-Free-Followup`), so the next page view picks it up. Limits: one refresh per opponent kingdom per `kvk.dossier.refresh_cooldown_minutes` (default 15) for **everyone** (a shared cooldown, so ten users cannot spend ten batches); a site-wide cap of `kvk.dossier.refresh_daily_cap` (default 12) refreshes a day; each signed-in user at most `kvk.dossier.refresh_user_daily` (default 3). When blocked the button is disabled with the reason: "Refreshed 4 min ago. Try again in 11 min." or "Today's refreshes are used up." (`Kvk.Refresh.Cooldown`, `Kvk.Refresh.CapReached`). The POST is rate limited by `RateKeys.For` (S1). Opted-out ids are removed before the call. After the call the page reloads with the new copies.

Phone: who-to-hit rows are 64 px cards (name and tag over power; chip and age under). The refresh button is a full-width bar that sticks to the bottom of the who-to-hit fold (above the tab bar while the fold is in view; it scrolls away with the fold).

**Phone fold order (from the mockups).** Below 1024 px the sections are not in the desktop order; the folds run: **verdict** (the growth comparison line "They are growing faster than us" with its chart, section 2), **who to hit**, **top players**, **top alliances**, **composition**, **head to head**. The first two are open. Without the shield grant the who-to-hit fold is the locked panel (or not drawn when `Hidden`), and top players moves up to second.

#### 4.3.2 Dossier states

| State | Text |
|---|---|
| No opponent (bye) | "Kingdom {kid} has no opponent this season." |
| Kingdom not in the draw | The existing empty facts text (`Kvk.Empty.NotDrawn`) |
| Opponent kingdom call fails or pending | Existing `_ApiProblem` / fetching note at the top; sections that need the copy say "Not loaded yet"; stored sections (growth, composition from snapshots) still show |
| No stored player copies for the opponent | Top players table without TC level; shield chips all "Unknown"; who to hit leads with the button, not the gap: a panel "Check their top {n} now" with the Refresh shields button as its main action, and the small line "No confirmed targets yet: our data on their players is older than {hours} h." (This is the usual first view while `kvk.opponent_refresh_enabled` is off, so it must invite the action.) |
| Opponent is also the visitor's kingdom (same kid) | Not possible; page returns 404 |
| Signed out | Sign-in gate notice |
| Signed in, no shield grant | Everything except shield column and who to hit |

### 4.4 `/kvk/matchups`: pairings (B15)

Page title unchanged ("KvK pairings"). Changes:

1. **One row per pair.** The list no longer shows both K1/K2 and K2/K1. The count chip says "{n} pairings" with the true number (`Kvk.PairingCount`, now deduplicated). A bye shows as a one-sided row.
2. **Columns** (desktop table): `Kingdom` (number, name) · `Power` · `Power rank` · `vs` · `Opponent` (number, name) · `Power` · `Power rank` · `Favourite`.
3. **Favourite chip** (rule in 6.6): "Even fight", "{K} slight favourite", "{K} clear favourite", or "No data" (a dash with a tooltip). The chip has an icon and words, never colour only. Under the table: "Favourite is by power only. Activity and prep scores are not counted." (`Kvk.Pairings.FavouriteNote`).
4. **Your pairing** card above the table when `MeContext.Kingdom` appears in a pair (replaces the small "Home" chip; the row keeps a highlight). The card links to `/kvk/{kid}`, `/kvk/{kid}/opponent` and `/kvk/{kid}/prep` (each hidden if its key is Hidden).
5. **Sort** (links): "Kingdom number" (default `kvk.pairings.default_sort`), "Combined power", "Closest fights" (smallest power gap first). Query `?sort=kid|power|close`. Paging stays server-side, size `ListPageSize` (existing).
6. **Filter** by kingdom (existing form) now matches either side and still shows the pair once.

Phone: each pair is a card: top line `K240 vs K241`, then two columns (power and rank for each), then the favourite chip full width. Cards are 96 px tall, whole card is the tap target to `/kvk/{kid}`.

States:

| State | Text |
|---|---|
| Season not published / API problem | Existing season problem partial; no rows |
| Empty table | `Kvk.NoMatchups` (existing) |
| Filter has no pair | `Kvk.NoMatchupsFor` (existing) |
| Power missing for one side | Power shown as "–", favourite "No data" |
| Snapshot old (more than `kvk.pairings.power_max_age_days`, default 7) | Power shown with "as of {date}" in a tooltip, favourite still computed |
| Signed-out preview (`kvk.matchups` is `Previewable`, audience `preview`) | See 4.4.1 |
| No access | S1 gate notice |

#### 4.4.1 Pairings preview (signed-out)

The action builds `PreviewContent` (S1 §4.3, §6.4): `Title` "KvK pairings, season {n}", `Subtitle` "{count} pairings", `ShareCardUrl` null (no pairings card in Q1), `VerdictLines` up to `preview.max_verdicts` lines of the closest fights, each "K{a} vs K{b}: even fight", `PanelTextKey` `Preview.Panel.Pairings` ("Sign in to see every pairing."), `NotStored` true when `kvk_matchups` is empty. The model comes from the table only; the action runs inside `StoredOnly.Use()` (S1 middleware) so no call is made.

### 4.5 Key English text

All text is a resource key in `SharedResource.resx` and `.ar.resx` (existing mechanism), formatted by culture. The new keys (Arabic written in the same PR as each page):

| Key | English |
|---|---|
| `Kvk.Verdict.Prefix` | Prep: |
| `Kvk.Verdict.Lead` | we lead {0}–{1} |
| `Kvk.Verdict.Trail` | we trail {0}–{1} |
| `Kvk.Verdict.Level` | level at {0}–{1} |
| `Kvk.Verdict.Started` | Prep has started |
| `Kvk.Verdict.NotStarted` | Prep starts in {0} |
| `Kvk.Verdict.Finished.Won` | Prep finished: we won {0}–{1} |
| `Kvk.Verdict.Finished.Lost` | Prep finished: we lost {0}–{1} |
| `Kvk.Verdict.Finished.Tied` | Prep finished: level at {0}–{1} |
| `Kvk.Verdict.Theme` | today is {0} day |
| `Kvk.Verdict.Next` | next is Day {0}, {1} day, starts in {2} |
| `Kvk.Verdict.Need` | need +{0} points to win today |
| `Kvk.Verdict.LeadingToday` | leading today by {0} |
| `Kvk.Verdict.Pace.Short` | on pace to finish {0} short |
| `Kvk.Verdict.Pace.Ahead` | on pace to finish {0} ahead |
| `Kvk.Verdict.Estimate` | Estimate |
| `Kvk.Verdict.Estimate.Help` | Based on today's pace so far. Scoring is not even through the day, so this can be wrong. |
| `Kvk.Verdict.AsOf` | (scores as of {0}) |
| `Kvk.Day.Margin` | {0} |
| `Kvk.Day.StartsIn` | Starts in {0} |
| `Kvk.Day.NoScore` | No score published |
| `Kvk.Prep.Title` | Prep boards |
| `Kvk.Prep.Lede` | The top 100 players and alliances for each prep day, for both kingdoms. |
| `Kvk.Prep.Updated` | Updated {0} ({1} ago) |
| `Kvk.Prep.Next` | next update about {0} |
| `Kvk.Prep.Final` | Final standings, captured {0} |
| `Kvk.Prep.Me` | Your rank on Day {0}: #{1} · {2} points |
| `Kvk.Prep.MeAlliance` | Your alliance: #{0} · {1} |
| `Kvk.Prep.MeNone` | You are not in the top 100 for this day. |
| `Kvk.Prep.Total` | Top 100 total: {0} |
| `Kvk.Prep.NotCollected` | Live prep boards are not being collected yet. |
| `Kvk.Prep.NotTracked` | We collect prep boards for Kingdom {0} and its opponent. Kingdom {1} is not tracked. |
| `Kvk.Prep.Waiting` | Waiting for the first update (about {0} minutes after the day starts). |
| `Kvk.Prep.Stale` | The last update was {0} ago. We keep trying. |
| `Kvk.Prep.NoCapture` | We did not capture this day. |
| `Kvk.Prep.Footer` | Boards show the top 100 only. Points are as the game reports them. |
| `Kvk.Dossier.Title` | Dossier: Kingdom {0} |
| `Kvk.Dossier.Growth` | Growth, last {0} days |
| `Kvk.Dossier.Growth.They` | They are growing faster than us |
| `Kvk.Dossier.Growth.We` | We are growing faster than them |
| `Kvk.Dossier.Growth.Same` | Growing at a similar pace |
| `Kvk.Dossier.Alliances` | Top alliances |
| `Kvk.Dossier.Players` | Top players |
| `Kvk.Dossier.Composition` | Composition |
| `Kvk.Dossier.Concentration` | Top {0} players hold {1}% of the kingdom's power |
| `Kvk.Dossier.Spread` | Top 3 alliances hold {0}% of the kingdom's power |
| `Kvk.Targets.Title` | Who to hit |
| `Kvk.Targets.Locked` | Who to hit is locked |
| `Kvk.Targets.Note` | Based on stored data as of {0}. Shields change fast, so refresh before you attack. |
| `Kvk.Targets.Unconfirmed` | Unconfirmed ({0}): data older than {1} h |
| `Kvk.Targets.None` | No confirmed targets yet: our data on their players is older than {0} h. |
| `Kvk.Targets.CheckNow` | Check their top {0} now |
| `Kvk.Shield.Updating` | updating… |
| `Kvk.Refresh.Button` | Refresh shields |
| `Kvk.Refresh.Cooldown` | Refreshed {0} ago. Try again in {1}. |
| `Kvk.Refresh.CapReached` | Today's refreshes are used up. |
| `Kvk.Shield.Active` / `.Maybe` / `.Burning` / `.None` / `.NoneOld` / `.Unknown` | as in 4.3.1 |
| `Kvk.Pairings.FavouriteNote` | Favourite is by power only. Activity and prep scores are not counted. |
| `Kvk.Favourite.Even` / `.Slight` / `.Clear` / `.NoData` | Even fight / {0} slight favourite / {0} clear favourite / No data |
| `Kvk.Pairings.Mine` | Your pairing |
| `Kvk.Pairings.Sort.*` | Kingdom number / Combined power / Closest fights |
| `Preview.Panel.Pairings` | Sign in to see every pairing. |
| `Gate.Kvk.Dossier` | Sign in to see the opponent dossier. |
| `Nav.Kvk.Opponent` / `Nav.Kvk.Prep` | Opponent / Prep |
| `Feature.kvk.prep-board.Name` etc. | Names and descriptions for the three keys (S1 requires EN and AR for every key) |

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is 0051): S5-d `0078`, S5-e `0084`.

### 5.1 `0084_kvk_prep_ranks.sql` (PR S5-e)

```sql
-- Latest board per (season, day, kind, board kingdom): replaced whole on each capture.
CREATE TABLE kvk_prep_ranks (
    season INT NOT NULL,
    day TINYINT NOT NULL,
    kind ENUM('player','alliance') NOT NULL,
    kid INT NOT NULL,                          -- the kingdom the row belongs to
    position SMALLINT NOT NULL,                -- 1-based order of the row in the API response (ties share a rank, never a position)
    `rank` INT NOT NULL,                       -- the API's rank, stored as given (ties allowed)
    uid BIGINT NULL,
    governor_id VARCHAR(20) NULL,              -- governor ids are strings, as in governor_links
    aid BIGINT NULL,
    name VARCHAR(100) NULL,
    tag VARCHAR(20) COLLATE utf8mb4_bin NULL,  -- alliance tag (player rows: their alliance tag)
    member_count INT NULL,
    score BIGINT NOT NULL,
    hidden TINYINT(1) NOT NULL DEFAULT 0,      -- opted-out: identity cleared, rank and score kept
    PRIMARY KEY (season, day, kind, kid, position),
    KEY ix_kvk_prep_ranks_uid (uid),
    KEY ix_kvk_prep_ranks_gid (governor_id),
    KEY ix_kvk_prep_ranks_aid (aid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- One row per capture target: drives scheduling and the "updated" strip.
CREATE TABLE kvk_rank_captures (
    subject_kid INT NOT NULL,                  -- the kingdom the job asked about (the "us" side)
    season INT NOT NULL,
    day TINYINT NOT NULL,
    kind ENUM('player','alliance') NOT NULL,
    captured_utc DATETIME(6) NOT NULL,         -- when we fetched it
    source_time DATETIME(6) NULL,              -- the API's own capture time, if given
    is_final TINYINT(1) NOT NULL DEFAULT 0,    -- captured after the day ended
    row_count INT NOT NULL,
    PRIMARY KEY (subject_kid, season, day, kind)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Why "latest only" and not every sample: the page needs the current board, and B3 (Q2: member contribution, MVPs, zero-pointers) needs the **final** board of each day, which the table keeps for every day of a season. A sample series for charts is not needed (the scores copy already updates every 5 minutes for totals).

Size: 2 kingdoms x 2 kinds x 5 days x 100 rows = 2,000 rows per season.

Retention: `kvk.ranks_keep_seasons` (default 3). `KvkRetentionJob` (daily, leader only) deletes rows of older seasons from both tables.

### 5.2 `0078_kvk_dossier_refresh_log.sql` (PR S5-d)

```sql
CREATE TABLE kvk_dossier_refreshes (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    kid INT NOT NULL,                          -- the opponent kingdom
    requested_utc DATETIME(6) NOT NULL,
    user_id BIGINT NULL,
    player_count INT NOT NULL,
    charged INT NULL,                          -- from the API call log when known
    KEY ix_kvk_dossier_refreshes_kid (kid, requested_utc),
    KEY ix_kvk_dossier_refreshes_user (user_id, requested_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Used for the shared cooldown, the site cap and the per-user cap. Retention `kvk.dossier.refresh_log_keep_days` (default 30), same retention job.

### 5.3 No migration for B1 and B15

- B1 reads the stored `kvkscores:{kid}` copy and the game table `kvk-prep-days` (S2).
- B15 reads `kvk_matchups` (exists) and the latest `kingdom_snapshots` row per kingdom (exists, S3 adds an index `ix_kingdom_snapshots_day_power` for rank; this spec reuses it). Deduplication is a query, not a data change, so old data stays valid.

### 5.4 Stored resource and DTO (PR S5-e)

- New resource `KvkRanksResource(int Kid, int Day, KvkRankKind Kind)`, key `kvkranks:{kid}:{day}:{players|alliances}`, added to `MightPulseResource.Parse` and the stored resource kinds. It holds the raw response copy (like other stored copies, so the admin stored-data page lists it and "Refresh" works); the parsed rows go to `kvk_prep_ranks`.
- New DTO `KvkRanksDto` in `MightPulse/Dtos/KvkDtos.cs`. **First task of PR S5-e: record one real response** (players and alliances, a live day and an ended day) into `Kingshot-Utils.Tests/Fixtures/kvk_ranks_*.json` and write the DTO against it. The endpoint is documented as "players and alliances, per day, our kingdom or the pair" (roadmap, unused-API table); this spec uses these logical parameters: `day` (1-based), `kind` (`players` or `alliances`), `scope` (`pair` or `home`), `limit` (100). The exact parameter and field names are taken from the fixture, not from this spec. The row shape is expected to reuse `RankRowDto` (`uid`, `governor_id`, `nick_name`, `alliance_abbr`, `aid`, `abbr`, `name`, `score`, `rank`, `kid`) as `/ranks` does; any field the fixture lacks is simply left null and the matching UI part is hidden.
- Client: `IMightPulseClient.GetKvkRanksAsync(int kid, int day, KvkRankKind kind, KvkRankScope scope, CallPriority priority, CancellationToken ct)`, implemented in `MightPulseHttpClient` and `ResilientMightPulseClient` the same way `GetKvkScoresAsync` is (same cache, breaker, key pool and `mighty_required` skip logic already in `ApiKeyPool`).

---

## 6. Services and logic

### 6.1 Verdict (B1)

```csharp
// Features/Kvk/KvkVerdictBuilder.cs   (pure, static, no I/O)
public sealed record KvkVerdictVm(IReadOnlyList<Verdict> Parts, bool HasEstimate, DateTimeOffset? ScoresAsOf);

public static class KvkVerdictBuilder
{
    public static KvkVerdictVm Build(
        KvkVm kvk,                                   // existing: Days, HomeScore, OpponentScore, UpdatedAt, DaysWon...
        DateTimeOffset now,
        Func<int, string?> themeOfDay,               // from IGameData "kvk-prep-days", day number to its theme_name_key (Kvk.Theme.*)
        KvkVerdictSettings s);                       // show_theme, show_pace, stale_minutes, min_elapsed_percent
}
```

`KvkService.GetAsync` gains one step after the model is built: load the theme table once (`IGameData.GetAsync("kvk-prep-days")`, cached by S2), call `KvkVerdictBuilder.Build`, store `Verdict` on `KvkVm` (new property `Verdict`). Parts are made with `VerdictFactory.Create(id, severity, textKey, args, priority, metric)` (S2 §6.2); ids are `kvk.tally`, `kvk.theme`, `kvk.need`, `kvk.pace`.

**Stored-only mode (S9 Home).** `KvkVm.Verdict` must be filled when `KvkService.GetAsync` runs inside `StoredOnly.Use()` (`MightPulse/StoredOnly.cs`), as Home builds every section that way. The step above reads only the stored `kvkscores:{kid}` copy and the cached theme table, so it needs no call; when a stored-only look-up of the scores copy answers `Unavailable` (`StoredOnly.Code`), `Verdict` is the empty list and the view shows the "not collected" state, never an exception. The "(scores as of {time})" and "Estimate" rules apply unchanged to the stored copy's age. A test builds the model under `StoredOnly.Use()` with a fake client that fails on any call and checks the same sentence as the normal path.

Algorithm:

```
ended   = days with Status == Ended
won     = ended with HomeScore > OpponentScore ; lost = ended with HomeScore < OpponentScore
tally   = InsightMath.Lead(won, lost)                        // S2 §5.8
live    = the day with Status == InProgress (first if several)
if no days: return empty
if all days ended: Finished.{Won|Lost|Tied}
elif ended.Count == 0 and live != null: Started
elif ended.Count == 0: NotStarted(countdown to next BeginTs)
else Lead|Trail|Level by (won, lost)
theme   = themeOfDay(live.Day) ?? (live == null ? themeOfDay(next.Day) : null)
need    = live and both scores known: InsightMath.PointsToWin(live.HomeScore, live.OpponentScore)
pace    = show_pace and live and scoresFresh and (elapsedFraction >= insights.kvk_min_elapsed_percent/100):
          homeFinal = PaceProjection(live.HomeScore, f, len); oppFinal = PaceProjection(live.OpponentScore, f, len)
          include only if sign(homeFinal - oppFinal) != sign(live.HomeScore - live.OpponentScore)
elapsedFraction = clamp((now - BeginTs) / (EndTs - BeginTs), 0, 1)     // from the day's own begin and end
scoresFresh     = UpdatedAt >= now - stale_minutes
```

Severity: see 4.1.1. Order of parts: tally, theme, need or leading-today, pace. If `insights.verdicts` is not allowed for the visitor the controller passes a flag and the view draws the old two facts instead.

The day bar view model gets two new fields on `KvkDayVm`: `ThemeKey` (string?) and `Margin` (`HomeScore − OpponentScore`, null if either null). `PrepDays.Build` takes the theme lookup. Existing fields and tests stay.

### 6.2 Prep boards: capture job (B2)

`KvkRanksJob : BackgroundService` (new, `Features/Kvk/KvkRanksJob.cs`), built like `HomeRefreshJob`: `JobLoop.RunAsync("kvk-ranks", Tick = 1 minute, …)`, leader only (`IJobLeadership`), source tag `ApiCallSource.Use(ApiCallSource.KvkRanks)` (new constant `"kvkranks"`, 8 characters; `api_calls.source` allows 20), `CallPriority.Background`. Per S2 §6.3 the new constant is added to `ApiCallSource.Background`; without that the background budget guard in step 5 would not count these calls at all (today the array is only `auto`, `home`, `snapshot`).

Tracked subjects: the site home kingdom (`SiteSettings.HomeKingdomId`) plus `kvk.ranks_extra_kingdoms` (default none, at most 5). With scope `pair` one call per lane returns both kingdoms of the subject's pairing. With scope `home` (setting `kvk.ranks_scope`) the call returns the subject only; the job then also asks for the opponent as a second subject, which doubles the calls (the quota consumer reads the same setting).

Per tick, per subject:

1. If `kvk.ranks_enabled` is off, or the API is disabled, return.
2. Read the stored `kvkscores:{kid}` copy: `season` and each day's `BeginTs`, `EndTs`. No copy: nothing to do (the Home refresh job creates it).
3. For each day and each lane (`players`, `alliances`):
   - **Soon** (now before begin + `kvk.ranks_start_delay_minutes`): skip.
   - **Live** (begin + start delay ≤ now ≤ end): interval = `kvk.ranks_sprint_refresh_minutes` (default 10) when `end − now ≤ kvk.ranks_sprint_minutes` (default 120), else `kvk.ranks_refresh_minutes` (default 30). Due when there is no capture row or `now − captured_utc ≥ interval`.
   - **Ended** (now ≥ end + `kvk.ranks_final_delay_minutes`, default 10): due when no capture row has `is_final = 1` and `now − end ≤ kvk.ranks_backfill_days` (default 7) days. This is the "final standings" capture and also the catch-up for days that finished while the job was off. It happens once per day and lane, then the day is frozen.
4. A retry guard: after any failed attempt for the same (season, day, kind), wait `kvk.ranks_retry_minutes` (default 5) before trying again (in-memory `_attempts`, like `HomeRefreshJob`).
5. Budget guards, checked before each call: `ApiCallLog.CallsTodayAsync(ApiCallSource.Background) < BackgroundMaxCallsPerDay` (existing) and the job's own `kvk.ranks_daily_cap` (default 400 calls a day, counted from `api_calls` with source `kvkranks`). When a guard stops the job it logs once an hour ("KvK ranks: daily budget reached") and resumes the next UTC day. It **never switches itself off** (owner rule: no self-pausing of sources); it only waits.
6. The call: `GetKvkRanksAsync(kid, day, kind, scope, CallPriority.Background)`. On `Ok`: parse, drop rows beyond `limit`, resolve opt-out (below), then in one transaction delete the board's rows for `(season, day, kind, kid)` and insert the new ones; upsert `kvk_rank_captures` (`is_final` true when `now ≥ day end`). Raise `KvkRanksCaptured`. On any other status: log (existing logger), keep the old rows, set the attempt time. A `Forbidden` with `mighty_required` is already handled by `ApiKeyPool` (it tries a Mighty key, or the call fails and is logged).
7. Rows carrying a player who is opted out (`IPlayerPrivacy.OptedOutGovernorIdsAsync`, S1) are stored with `uid`, `governor_id` and `name` null and `hidden = 1`, so rank and totals stay correct (S1 surface `Board` = mask) and the opted-out player is never stored by name.

Pure scheduling logic lives in `KvkRanksSchedule.Due(day, lane, captureRow, now, settings) -> DueKind` (`None`, `Live`, `Final`) so it is table-tested without a database. The same function drives the "next update about HH:MM" text on the page.

Handlers:

- `KvkRanksCaptured(SubjectKid, Season, Day, Kind, Final, OccurredUtc)` (new domain event, in `Features/Kvk/KvkEvents.cs`). Handled by S6 if it wants a "final standings are in" notification; this spec adds no handler of its own.
- `PlayerOptedOut(GovernorId, Source)` (S1): `KvkPrepRanksOptOutHandler` runs `UPDATE kvk_prep_ranks SET uid = NULL, governor_id = NULL, name = NULL, hidden = 1 WHERE governor_id = @g` (and by uid if known). `PlayerOptOutReverted` does nothing (deleted data is not restored, S1 rule).
- `KvkDayEnded` (S2): not handled; the job's own schedule already catches the final capture.

### 6.3 Prep boards: read side

`KvkPrepBoardService.GetAsync(int kid, int? day, KvkRankKind kind, ...)` returns `KvkPrepBoardVm`:

```csharp
public sealed record KvkPrepBoardVm(
    int Kid, int? OpponentKid, int Season, int Day, IReadOnlyList<KvkDayVm> Days,
    KvkRankKind Kind, KvkBoardSide Us, KvkBoardSide? Them,
    DateTimeOffset? CapturedUtc, DateTimeOffset? NextExpectedUtc, bool Final, bool Stale,
    KvkPrepState State);                    // Ok | NotCollected | NotTracked | NotStarted | Waiting | NoCapture | Bye | NoData
public sealed record KvkBoardSide(int Kid, string? Name, long Total, IReadOnlyList<KvkBoardRowVm> Rows);
public sealed record KvkBoardRowVm(int Rank, string? Name, string? Tag, string? GovernorId, long? Aid, long Score,
    double BarFill, bool Hidden, bool IsMe, bool IsMyAlliance);
```

Reads `kvk_prep_ranks` and `kvk_rank_captures` (SQL only), the stored scores copy for the day list, and `MeContext` for the highlight. `Total` is the sum of the stored rows (top 100) and is labelled so. The service class carries `[ListsPlayers(PrivacySurface.Board)]` and takes `IPlayerPrivacy`; it passes player rows through `FilterAsync` again at read time (a cheap safety net if a row was stored before an opt-out and the handler lagged). `BarFill = score / rank-1 score of the same table`.

The controller (`KvkController.Prep`) is `[RequireFeature("kvk.prep-board")]`, `[HttpGet("{kid:int}/prep")]`, validates `kid` (`IdParsing`), runs `BrowseOtherGate` like `Details`, and sets `Retry-After` meta to `kvk.live_refresh_seconds` while the shown day is live.

### 6.4 Opponent dossier

```csharp
public interface IKvkOpponent                   // S3 uses this for quick chips; stored data only, no API call
{
    Task<KvkOpponentInfo?> ForAsync(int kid, CancellationToken ct = default);
}
public sealed record KvkOpponentInfo(
    int Kid, string? Name, int OpponentKid, string? OpponentName,
    int? Season, string? Stage,
    KvkOpponentAlliance? TopAlliance,            // null when no stored kingdom copy of the opponent
    DateTimeOffset? DataTime);
public sealed record KvkOpponentAlliance(long? Aid, string Tag, string? Name, long? Power);
```

Implementation `KvkOpponentService`: `KvkMatchupIndex.FindAsync(kid)` (existing) gives the pair (either side); the stored `kingdom:{opp}` copy gives the first row of its `alliance_power` board. Returns null when the kingdom has no pairing, is on a bye, or the table is empty. Opted-out players are never in this result (alliances only).

`KvkDossierService.GetAsync(kid, ct)` builds `KvkDossierVm`:

1. Opponent resolution as above. The opponent's `KingdomDto` and boards come from `IMightPulseClient.GetKingdomAsync(opp)` exactly as `KvkService.GetAsync` calls it today (cached by the resilient client: if the matchup page was viewed, this is a cache hit and costs nothing; if not, it is the same single call the matchup page would make).
2. Alliances: top N rows of `alliance_power`; per tag, `IInsightEngine.AllianceAsync(kid, tag)` for growth (reads `alliance_snapshots`, stored). Power share = alliance power / kingdom power.
3. Players: top M rows of `personal_power`. Stored player copies via a new `StoredResourceStore.GetManyAsync(IEnumerable<string> keys)` (one `IN` query, up to 100 keys; added if not present; S4-i compare also uses it to read each side's `player:governor:{id}` copy, which is why S4-i depends on S5-c) for TC level, shield and burn fields. The class carries `[ListsPlayers(PrivacySurface.Board)]`; players pass through `IPlayerPrivacy.FilterAsync`. The "who to hit" part uses surface `Target` (drop).
4. Composition: concentration and spread from the boards and kingdom power; TC counts from each player's latest `player_snapshots` row within `insights.percentile_sample_days` (S2, default 7) whose `kid` is that kingdom (index `ix_player_snapshots_kid_day`, S2-3), then `tc_level` counted in C#, excluding opted-out via the existing guard (`NOT EXISTS … player_removals`). One single day would cover only the players fetched that day.
5. Growth: `IInsightEngine.KingdomAsync(opp)` and `KingdomAsync(kid)`; compare `Delta30`-based percent over `kvk.dossier.growth_days` (S2 series, window parameter `insights.*`; if the engine only exposes 7 and 30, the nearest available window is used and the heading shows the real number of days).
6. Shield: `grants = await sensitive.GrantsAsync("kvk.shield-status")`; if `grants.ShieldBurn` is false, `ShieldOf` is never called and the shield fields are not put in the view model at all (S1 rule 2: redact in the model builder, before the view exists).

Who-to-hit selection is a pure function `KvkTargets.Select(IReadOnlyList<DossierPlayer>, TargetRules, DateTimeOffset now) -> (Confirmed, Unconfirmed)` implementing the seven rules in 4.3.1, unit tested.

Refresh action (`POST /kvk/{kid}/opponent/refresh`, `[RequireFeature("kvk.dossier")]`, antiforgery, `[EnableRateLimiting]` with `RateKeys.For`): re-checks the shield grant server side; checks cooldown, daily cap and per-user cap from `kvk_dossier_refreshes`; builds the id list (opted-out removed), calls `PlayerBatch.RefreshAsync` under `ApiCallSource.RefreshButton`; writes a log row; redirects back (PRG) with a one-time notice (TempData). Any failure shows "Could not refresh now. Showing stored data." and writes to the log; the button stays enabled after the cooldown.

Background refresh for the dossier (all optional switches, section 7): `KvkOpponentRefreshJob` (leader only, tick 1 min) refreshes, only when the home kingdom has an opponent and `kvk.opponent_refresh_enabled` is on:

- the opponent `KingdomResource`, every `kvk.opponent_refresh_minutes` (default 120);
- the opponent's top `kvk.dossier.alliance_refresh_count` (default 3) alliances `AllianceResource`, every `kvk.opponent_alliance_refresh_hours` (default 12);
- a `PlayersBatchResource` of the opponent's top `kvk.dossier.watch_players` (default 30; 0 turns it off) by power, every `kvk.dossier.player_refresh_minutes` (default 360).

All three use `CallPriority.Background`, source tag `ApiCallSource.KvkOpponent` (new constant `"kvkopp"`, added to `ApiCallSource.Background` so the existing background budget guard counts it), and the retry guard; failures are logged and never pause the job.

### 6.5 Pairings

`KvkMatchupIndex` gains deduplicated queries (the old `PageSql` stays for any other caller; `PageForKingdomSql` is replaced by the new filter query). One row per pair, with the lower kingdom number first:

```sql
-- dedup condition (used by page and count)
WHERE m.opponent_kid IS NULL
   OR m.kid < m.opponent_kid
   OR NOT EXISTS (SELECT 1 FROM kvk_matchups r WHERE r.kid = m.opponent_kid AND r.opponent_kid = m.kid)
-- kingdom filter adds:  AND (m.kid = @Kid OR m.opponent_kid = @Kid)
```

The third clause keeps a pair whose reverse row is missing (bad data) so it is never lost. `kvk.pairings.dedupe` (default on) switches the condition off (admin escape hatch; with it off the old double listing returns).

Strength columns come from `IKvkStrength`:

```csharp
public sealed record KingdomStrength(int Kid, long? Power, int? PowerRank, long? PlayerCount,
    DateOnly? Day, double? Rating /* null until B6 */);
public interface IKvkStrength
{
    Task<IReadOnlyDictionary<int, KingdomStrength>> GetManyAsync(IReadOnlyCollection<int> kids, CancellationToken ct = default);
}
```

`PowerRankStrength` (the Q1 implementation) reads, for the page's kingdoms only (at most `2 x page size`), the latest `kingdom_snapshots` row per kingdom (`WHERE (kid, day) IN (SELECT kid, MAX(day) …)`). Rank: the stored `power_rank` column (the API's own rank, recorded from kingdom list pages by S4-a) when present; else `1 + COUNT(rows of the same day with higher power)` (S3's formula and index), shown with the tooltip "Rank among the kingdoms we track", because it only counts kingdoms we have stored. One query for powers and stored ranks, one for computed ranks. B6 later registers a second implementation that fills `Rating`; the page needs no change.

Coverage: today `kingdom_snapshots` is written only from `kingdom:{kid}` detail copies (`SnapshotRecorder.KingdomAsync`), so most of the roughly 1,000 paired kingdoms have no power row. S4-a teaches the recorder the `kingdoms:{page}:{size}` list copies, which fills power and `power_rank` for every listed kingdom. S5-a therefore lands after S4-a (global order already has it later); before that the columns show "–" and "No data".

Sorting: `kid` = `ORDER BY LEAST(kid, opponent_kid)`; `power` and `close` need strengths for every row, so they run on the full deduplicated set in two steps: SQL returns the pair list (about 1,000 rows at most; the table is replaced whole and tiny) with a join to the latest power per kingdom, sorting is done in SQL by `power_a + power_b DESC` or `ABS(power_a - power_b) / LEAST(power_a, power_b) ASC` (nulls last), then `LIMIT/OFFSET`. Rank is added after paging.

Favourite rule (`KvkFavourite.Of(powerA, powerB, settings)`, pure):

```
if either power is null or <= 0:     NoData
gap = |A - B| / min(A, B)            // relative to the smaller side
if gap <= kvk.favourite_even_percent / 100:     Even                    (default 5%)
else the larger side is the favourite:
     gap >= kvk.favourite_clear_percent / 100:   Clear                  (default 25%)
     else                                        Slight
```

When `Rating` is present (B6) the same rule is applied to ratings with its own thresholds (`kvk.favourite_rating_even_points`, added in B6). `IKvkStrength` is the only extension point.

`KvkService.GetMatchupsPageAsync` keeps calling `GetKvkMatchupsAsync` (resilient client, cached) and `SyncAsync`; its result types change: `KvkMatchupRowVm` gains `OpponentPower`, ranks, `Favourite`; a new record `KvkPairRowVm` is used by the page. `KvkMatchupIndex.Rows` is unchanged (storage stays one row per kingdom, so `FindAsync` and the search quick chips keep working).

### 6.6 Domain events and handlers summary

| Event | Raised by | Handled by |
|---|---|---|
| `KvkRanksCaptured` (new) | `KvkRanksJob` | S6 (optional notification), no S5 handler |
| `PlayerOptedOut` (S1) | S1 | `KvkPrepRanksOptOutHandler` (scrub) |
| `KvkDayEnded` (S2) | S2 | none in S5 |
| `SettingChanged` (S2) | settings | caches of the schedule and verdict settings |

---

## 7. MightPulse usage and quota

Everything below is registered with S2's planner: one `IQuotaConsumer` per feature, in `Features/Kvk/`. Each `QuotaLine` names the endpoint, parameters, frequency, cost kind and burst. Every switch has the owner on/off control and a failure goes to logs (house rule: no self-pausing). Stale fields `online`, `last_active_at`, `last_login` are never read.

| Consumer (`FeatureKey`) | Endpoint | Parameters | Runs | Est. calls per day at defaults | Cost kind | Switch |
|---|---|---|---|---|---|---|
| `kvk.live-ranks` | `GET /kingdoms/{kid}/kvk/ranks` (Mighty key) | `day`, `kind` in {players, alliances}, `scope=pair`, `limit=100` | Only while a prep day is live, plus one final capture per day; every 30 min, every 10 min in the last 2 h | **about 116 on a 24 h prep day (up to about 154 on a longer final day), 0 on other days** (formula below); planner scenario `KvkPrepDay` | `kvkranks`, Charged, `MightyOnly` | `kvk.ranks_enabled` (default **off**) |
| `kvk.opponent-refresh` (kingdom) | `GET /kingdoms/{opp}` (with boards) | defaults | every 120 min | 12 | `kingdom`, Charged | `kvk.opponent_refresh_enabled` (default **off**) |
| `kvk.opponent-refresh` (alliances) | `GET /alliances/{opp}/{tag}` | defaults | 3 alliances every 12 h | 6 | `alliance`, Charged | same switch |
| `kvk.opponent-refresh` (players) | `GET /players?ids=` | up to 30 ids | every 360 min | 4 if a batch is one call; 120 if the planner's cost for `players` is `PerId` (S2 default is `PerId` until measured, so the planner shows 120) | `players` | same switch, and `kvk.dossier.watch_players` > 0 |
| `kvk.dossier-refresh` (button) | `GET /players?ids=` | up to 25 ids, `max_age=60`, `wait` | on demand, capped | up to 12 (cap) if one call; up to 300 if `PerId` | `players` | `kvk.dossier.refresh_enabled` (default on), with the caps above |

Source tags (S2 §6.3): `kvk.live-ranks` claims `kvkranks`, `kvk.opponent-refresh` claims `kvkopp`, both in `ApiCallSource.Background`; the button runs under the existing `refresh` tag (visitor-initiated, capped by its own limits).
| Verdict and day bars (B1) | none (reads the stored `kvkscores` copy, which Home refresh already updates every 5 min in a battle day) | n/a | per view | 0 extra | n/a (Free line) | n/a |
| Pairings (B15) | none new: `GET /kvk/matchups` as today, cached by the resilient client, parsed into `kvk_matchups` | n/a | per view, cached | 0 extra (existing line) | n/a | n/a |
| `previous_season` | field of `GET /kingdoms/{kid}/kvk`, already fetched | n/a | n/a | 0; not shown in Q1 (B5 is Q2) | n/a | n/a |

**Formula for `kvk.live-ranks` (what the planner computes):**

```
lanes        = 2                                         // players, alliances
subjectsx    = 1 + count(kvk.ranks_extra_kingdoms)
scopeFactor  = scope == pair ? 1 : 2                     // 'home' needs a second call for the opponent
dayMinutes   = QuotaFacts.KvkPrepDayMinutes (average prep-day length from the stored scores copy; 1440 if none)
base         = (dayMinutes - kvk.ranks_sprint_minutes) / kvk.ranks_refresh_minutes   // (1440 - 120) / 30 = 44
sprint       = kvk.ranks_sprint_minutes / kvk.ranks_sprint_refresh_minutes         // 120 / 10 = 12
perLane      = base + sprint + 1 (final capture) + 1 (slack for retries)           // 58
callsOnLiveDay = perLane x lanes x subjects x scopeFactor                          // 58 x 2 = 116
```

The first live capture (5 minutes after the start) is part of `base`, so there is no separate start capture; the "+1 slack" keeps the estimate on the safe side (a simulated day makes 57 per lane, 114). The recorded fixture `kvk_scores.json` shows that the last prep day can be longer (day V runs 34 h there): (2040 − 120) / 30 + 12 + 2 = 78 per lane, about 156 that day. The planner uses the real day lengths, so it shows the higher figure when the stored copy has one.

Planner presentation: `CallsPerDay = 116` in the `KvkPrepDay` scenario and 0 in `NormalDay`, with the frequency text "while a prep day is live; 0 on other days". `BurstCalls = 2` (the two lanes fire together). `Cost = Charged`, `MightyOnly = true` (checked against Mighty-key capacity, S2 §6.3). Across a season with five live days that is about 620 calls plus up to 10 backfill calls, which is about 1.2% of one Mighty key's daily limit (10,000) on a live day. If `scope=pair` turns out to return only one kingdom, the setting `kvk.ranks_scope=home` doubles it to 232. The check text from S2 §4.2 is produced by `IQuotaGate` from this consumer (S2's example panel quotes these 116 calls).

Default totals with all three switches on: **about 138 calls on a live prep day** (116 + 12 + 6 + 4), up to **about 254** if batches are charged per id (116 + 12 + 6 + 120), plus at most 12 button refreshes (12, or 300 if per id). Outside prep days: 22 to 138 a day (the opponent refresh only).

Priority and budgets: all jobs are `CallPriority.Background`, share `BackgroundMaxCallsPerDay`, and keep the interactive reserve free (S2 note). The job has its own cap `kvk.ranks_daily_cap` (400).

---

## 8. Admin settings

All keys are registered in the S2 settings catalog (`SettingDef`), group **KvK**, shown at `/admin/settings/all` under "KvK". There is no KvK admin page (S8 §4.1 confirms); switching `kvk.ranks_enabled` or `kvk.opponent_refresh_enabled` on from All settings shows S2's quota check panel. Each key has an English and an Arabic label and help text. Reused keys owned by S2 are listed in the last table (not redefined).

**Verdict and day bars**

| Key | Type | Default | Meaning |
|---|---|---|---|
| `kvk.verdict.show_theme` | bool | on | Show "today is {theme} day" from the `kvk-prep-days` game table |
| `kvk.verdict.show_pace` | bool | on | Show the pace estimate part (marked "Estimate") |
| `kvk.verdict.stale_minutes` | int 5–720 | 30 | Scores older than this during a live day get "(scores as of …)" and no pace estimate |

**Prep boards**

| Key | Type | Default | Meaning |
|---|---|---|---|
| `kvk.ranks_enabled` | bool | **off** | Collect `kvk/ranks` boards. Switching on shows the quota check panel (S2 §4.2) |
| `kvk.ranks_scope` | enum `pair`, `home` | pair | `pair`: one call per lane returns both kingdoms; `home`: our kingdom only (double calls to cover the opponent) |
| `kvk.ranks_refresh_minutes` | int 5–360 | 30 | Interval while a day is live (name chosen by S2's estimate table) |
| `kvk.ranks_sprint_minutes` | int 0–720 | 120 | Last part of a live day that uses the shorter interval (0 = no sprint) |
| `kvk.ranks_sprint_refresh_minutes` | int 5–120 | 10 | Interval during the sprint |
| `kvk.ranks_start_delay_minutes` | int 0–120 | 5 | Wait after a day starts before the first capture |
| `kvk.ranks_final_delay_minutes` | int 0–120 | 10 | Wait after a day ends before the final capture |
| `kvk.ranks_backfill_days` | int 0–30 | 7 | Capture the final board of a day that ended up to this many days ago (0 = never) |
| `kvk.ranks_retry_minutes` | int 1–120 | 5 | Wait before retrying a failed capture |
| `kvk.ranks_daily_cap` | int 10–5000 | 400 | Most calls this job makes in a UTC day; it waits, never switches off |
| `kvk.ranks_extra_kingdoms` | int list, max 5 | empty | Other kingdoms (besides the home kingdom) to collect boards for |
| `kvk.ranks_keep_seasons` | int 1–20 | 3 | Seasons of boards kept |
| `kvk.ranks_stale_minutes` | int 10–1440 | 90 | A live board older than this shows the "last update was … ago" strip |
| `kvk.prep.rows_shown` | int 10–100 | 25 | Rows shown before "Show all" |
| `kvk.prep.show_me_card` | bool | on | Show the "your rank" card |

**Opponent dossier**

| Key | Type | Default | Meaning |
|---|---|---|---|
| `kvk.opponent_refresh_enabled` | bool | **off** | Background refresh of the opponent's kingdom, top alliances and top players. Switching on shows the quota check |
| `kvk.opponent_refresh_minutes` | int 30–1440 | 120 | Opponent kingdom refresh interval |
| `kvk.opponent_alliance_refresh_hours` | int 1–72 | 12 | Top alliance refresh interval |
| `kvk.dossier.alliance_refresh_count` | int 0–10 | 3 | How many top alliances the job refreshes |
| `kvk.dossier.watch_players` | int 0–50 | 30 | How many top players the job refreshes in one batch (0 = off) |
| `kvk.dossier.player_refresh_minutes` | int 60–1440 | 360 | Player batch refresh interval |
| `kvk.dossier.alliances_shown` | int 1–20 | 5 | Rows in "Top alliances" |
| `kvk.dossier.players_shown` | int 5–100 | 20 | Rows in "Top players" |
| `kvk.dossier.growth_days` | int 7–90 | 30 | Growth window |
| `kvk.dossier.growth_similar_points` | decimal 0–10 | 1 | Growth gap (percentage points) below which the text says "similar pace" |
| `kvk.dossier.concentration_tops` | int list | 10, 50 | Top-N cut-offs for power concentration |
| `kvk.dossier.tc_levels_shown` | int 3–12 | 6 | Town center levels listed |
| `kvk.dossier.target_pool` | int 20–100 | 100 | Top players (by power) searched for targets |
| `kvk.dossier.target_min_power` | long 0 and up | 0 | Lowest power considered a target |
| `kvk.dossier.target_max_age_minutes` | int 5–2880 | 240 | Oldest stored copy that can confirm "no shield" |
| `kvk.dossier.targets_shown` | int 5–50 | 15 | Rows in "Who to hit" |
| `kvk.dossier.show_burning` | bool | on | Keep burning players in the list |
| `kvk.dossier.refresh_enabled` | bool | on | Show the "Refresh shields" button |
| `kvk.dossier.refresh_players` | int 5–50 | 25 | Players per button refresh |
| `kvk.dossier.refresh_wait_seconds` | int 0–60 | 15 | How long the button's call lets MightPulse finish a fresh read (`wait`) |
| `kvk.dossier.refresh_cooldown_minutes` | int 1–240 | 15 | Shared cooldown per opponent kingdom |
| `kvk.dossier.refresh_daily_cap` | int 0–200 | 12 | Site-wide button refreshes a day (0 = button off) |
| `kvk.dossier.refresh_user_daily` | int 0–50 | 3 | Button refreshes per user per day |
| `kvk.dossier.refresh_log_keep_days` | int 1–365 | 30 | Days the refresh log is kept |

**Pairings**

| Key | Type | Default | Meaning |
|---|---|---|---|
| `kvk.pairings.dedupe` | bool | on | One row per pair (off restores the double listing) |
| `kvk.pairings.default_sort` | enum `kid`, `power`, `close` | kid | Default sort |
| `kvk.pairings.show_strength` | bool | on | Show power, rank and favourite columns |
| `kvk.pairings.power_max_age_days` | int 1–60 | 7 | A power figure older than this gets an "as of" tooltip |
| `kvk.favourite_even_percent` | decimal 0–50 | 5 | Power gap at or below which a fight is "even" |
| `kvk.favourite_clear_percent` | decimal 1–500 | 25 | Power gap at or above which a favourite is "clear" |

**Owned by S2 and read here (not redefined):** `kvk.live_refresh_seconds` (300, replaces `KvkRefresh.LiveSeconds`), `kvk.head_to_head_metrics`, `insights.kvk_min_elapsed_percent` (15), `insights.max_verdicts`, `insights.percentile_sample_days` (7, for the TC counts). **Owned by S1 and read here:** the audience of `kvk.prep-board`, `kvk.dossier`, `kvk.shield-status`, `kvk.matchups` (and S2's `insights.verdicts`); `sensitive.shield_max_age_minutes`; `privacy.surface.board` and `privacy.surface.target`; `preview.max_verdicts`.

**Admin pages:** no new page. The group "KvK" appears in All settings; the quota panel (S2) lists the two consumers; Feature access (S1) lists the three keys. The Admin → Stored data page (existing) lists the new `kvkranks:*` copies.

---

## 9. Access and privacy

| Feature key | Default audience (S1) | Previewable | Covers |
|---|---|---|---|
| `kvk.matchups` | everyone | yes (existing) | Pairings page, with the preview in 4.4.1 |
| `kvk.prep-board` | everyone | no | `/kvk/{kid}/prep` |
| `kvk.dossier` | signed-in | no | `/kvk/{kid}/opponent` and its refresh POST |
| `kvk.shield-status` | signed-in (sensitivity ShieldBurn) | no | Shield column, Who to hit, the refresh button |
| `insights.verdicts` | everyone | no | The verdict sentence (fallback to plain facts when off) |

- **Audiences.** Evaluated by S1's grammar (`everyone`, `preview`, `signed-in`, `verified`, `officer`, `owner`, `off`, with `|plan:<key>`). The owner can set `kvk.shield-status` to `verified|plan:supporter` in one edit and the tier gate works with no code change (owner decision: gated features assignable to a tier). The locked panel shows "Or get the {plan} plan." from `AlsoPlanName`.
- **Sensitive data.** The shield and burn fields are read only through `ISensitiveData` and only after `GrantsAsync("kvk.shield-status")`. Without the grant they are not placed in the view model. Shield data is never put in: the page's `og:` tags, any share card, the `Retry-After` path, a cache keyed without the grant (the dossier model cache, if any, is keyed per grant), or logs. The dossier is never indexed (`X-Robots-Tag: noindex` on every page of this spec's dossier and prep routes unless `preview.indexable`, S1).
- **"As of" always.** Any shield chip carries the stored copy's age (S1 rule 5).
- **Opt-out (M3).** Surfaces: prep boards (`Board`, mask, rank and totals stay true), dossier top players (`Board`, mask), who to hit (`Target`, drop), refresh batch ids (removed before the call), `IKvkOpponent` (alliance level, no players). `KvkPrepBoardService` and `KvkDossierService` carry `[ListsPlayers]` and take `IPlayerPrivacy`, so S1's `PrivacyCoverageTests` fails the build if they do not. Stored board rows of an opted-out player are scrubbed by the event handler and never stored by name afterwards.
- **No user data stored by S5** except the refresh log (user id, kingdom, time). It is deleted with the user's data (S1 data-reset and export classification: category "account activity", exported and removed with the account).
- **Privacy catalog (S8 M2).** S5-d adds the `StoreDescriptor` `kvk_dossier_refreshes` (Table, group activity, retention `setting:kvk.dossier.refresh_log_keep_days`, not user-clearable, `IPrivacyStore` counts rows). S5-e adds `kvk_prep_ranks` (players, retention `setting:kvk.ranks_keep_seasons` seasons) and `kvk_rank_captures` (not personal). No stored per-language text.
- **Public repo.** No keys or private data in this document. API keys stay in the existing encrypted key ring.
- **Rate limits.** Page routes use the existing `live-api` policy and `RateKeys.For` (S1); the refresh POST uses a dedicated policy `kvk-refresh` at `kvk.dossier.refresh_user_daily` per user per day plus the shared cooldown.
- **Signed-out visitors** see the verdict, day bars, prep boards (audience `everyone`) and the pairings (with preview when the wall requires sign-in). They get the sign-in notice for the dossier.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down, scores copy exists | Verdict and bars from the stored copy; `DataStatus` banner shows its age; pace dropped when older than `kvk.verdict.stale_minutes` |
| Ranks call fails or is `mighty_required` | Old rows stay; retry after `kvk.ranks_retry_minutes`; one log line per failure; the page shows the "last update was … ago" strip once older than `kvk.ranks_stale_minutes`; the job never turns itself off |
| Ranks endpoint returns fewer than 100 rows, or one side missing | Stored as is; missing side shows "No data for Kingdom {kid} yet" |
| Repeated rank (a tie) | Both rows kept with the API rank; `position` keeps them apart |
| The same player or alliance twice in one board | Keep the first by `position`; later duplicates are skipped and logged once |
| Rank missing in a row | Row skipped (logged once per capture) |
| Day number outside the scores copy (1 to day count) | Capture refused, logged |
| Season changes mid-job | Rows are keyed by `season`; the new season starts empty; pages pick the season of the stored scores copy; old seasons age out after `kvk.ranks_keep_seasons` |
| Job was off for days | `kvk.ranks_backfill_days` captures each ended day once (at most 5 days x 2 lanes = 10 calls). Days older than the window show "We did not capture this day." |
| Day end time moves (event extended) | The schedule reads `BeginTs`/`EndTs` from the latest scores copy on every tick; a day that "ended" and then returns to live is captured as live again and `is_final` is cleared on the next live capture |
| Clock skew | `now` is UTC from `TimeProvider`; all comparisons are in UTC; the page shows local time with the UTC value in a tooltip |
| Two nodes | Jobs run on the leader only (`IJobLeadership`); capture writes are transactional per board; the unique key makes a double write harmless |
| Alliance renamed or retagged | Rank rows keep `aid` and the tag as captured that day; the dossier looks alliances up by `aid` where known, snapshots are keyed by `aid` (existing design), links use the current tag from the stored kingdom copy |
| Kingdom transfer (player moves kingdom) | A board row belongs to the kingdom it was captured under; the dossier lists only players currently on the opponent's board; TC counts use the latest snapshot day for the kingdom, so a moved player appears in one place only |
| Bye, or kingdom not in the draw | Prep and dossier pages show the specific empty text (4.2, 4.3.2); no jobs run for it |
| Opponent not yet announced (no matchups document) | `IKvkOpponent` returns null; S3 hides the chips; dossier shows "No opponent yet" |
| Upstream lists a kingdom twice (bad data) | `kvk_matchups.kid` is the primary key and `KvkMatchupIndex.Rows` keeps the first per kingdom, so a pair is stored at most twice (once per side) and the dedup clause shows it once |
| Shield timestamps | Unit (seconds or milliseconds) and the future-days cap come from `ISensitiveData` (S1 rule 4); a bad value reads as "Unknown", not "No shield" |
| Player copy missing or old | "Unknown" or "may have changed"; never shown as a confirmed target |
| Button pressed during cooldown or at the cap | Disabled with the reason; a forged POST returns the same message with HTTP 429 and spends no call |
| Large boards | 100 rows per board, 400 rows per page at most; no paging needed; SQL is by primary key |
| Arabic and RTL | Layout uses logical properties; bars mirror (us on the inline-start); numbers, tags and kingdom numbers are `dir="ltr"` islands; game names use `Html.GameName` with `dir="auto"` |
| Very long names | Truncate with ellipsis at 24 characters on phone, full text in `title` |
| JavaScript off | Everything works (links, GET forms, meta refresh) |

---

## 11. Acceptance checks and test plan

### Acceptance (testable)

B1:
- With stored scores for 5 days (3 ended, 1 live, 1 soon) and a theme table, the verdict reads "Prep: we lead 2–1 · today is {theme} day · need +N points to win today" with N equal to `opp − home + 1` for the live day (or "leading today by …" when ahead).
- Zero ended days and a live day: "Prep has started …". All days ended: "Prep finished: we won/lost/level …".
- Theme part is omitted when the `kvk-prep-days` row is missing; no other text changes.
- The pace part appears only when elapsed time is at least `insights.kvk_min_elapsed_percent`, the scores are fresh, and the projected winner differs from the current leader; it always carries the `Estimate` chip.
- With `insights.verdicts` off the page shows the old two facts and no estimate.
- The day bars show both scores for every day with scores, a margin, a winner mark, and empty tracks for days not started; the Total row equals the sum shown in the hero.
- No MightPulse call is made by the verdict or the bars.

B2:
- With `kvk.ranks_enabled` off the page says boards are not collected and the job makes no calls.
- With it on and a live day, the job makes its first capture 5 minutes after the day starts, then every 30 minutes, then every 10 minutes in the last 120 minutes, then one final capture 10 minutes after the day ends; two calls (players, alliances) each time.
- A day that ended while the job was off is captured once if within 7 days.
- The planner shows `kvk.live-ranks` at 116 calls on a live day (defaults) and the switch-on panel appears when the owner enables it.
- An opted-out player's row shows "Hidden player", keeps its rank, and the player's name is nowhere in `kvk_prep_ranks`.
- Two rows tied on rank are both stored and shown with the same rank.
- `kvkranks` calls count against `BackgroundMaxCallsPerDay` (the tag is in `ApiCallSource.Background`).
- The viewer's own governor and alliance rows are highlighted; "not in the top 100" shows when absent.
- Failures keep old rows, log, and never change `kvk.ranks_enabled`.

B9:
- Signed out: sign-in notice. Signed in without the shield grant: no Shield column, a locked "Who to hit" panel, everything else present.
- With the grant: shield chips per the table in 4.3.1, and "Who to hit" lists only players with a fresh copy and no shield (burning ones flagged), ordered by power, at most `kvk.dossier.targets_shown`.
- No stored copy: "Unknown" and the "No confirmed targets" text.
- Refresh button obeys the shared cooldown, the daily cap and the per-user cap, removes opted-out ids, and sends `max_age=60` and `wait` (fake client asserts the query).
- Composition and growth sections show their coverage and "as of" lines; growth uses S2's engine and shows "Not enough history" under 7 stored days.
- `IKvkOpponent.ForAsync(kid)` returns the opponent and its top alliance from stored data, and null for a bye.

B15:
- 2N-row table (N pairs) displays N rows; the count chip shows N; a pair whose reverse row is missing still shows once.
- Each row shows power and power rank for both sides, and the favourite chip: gap at most 5% is "Even fight", between 5% and 25% "slight favourite", 25% and above "clear favourite", missing power "No data".
- Sort links work; filtering by a kingdom shows its single pairing; the page size is `ListPageSize`.
- Signed-out preview (when the audience is `preview`) shows only stored data and the sign-in panel, no API call.

General:
- All new text exists in English and Arabic; pages render mirrored in Arabic; no horizontal scroll at 360 px.
- Every new setting in section 8 exists in the catalog with a default inside its range and EN/AR label and help (S2's catalog test).

### Test plan

**Unit** (`Kingshot-Utils.Tests`):
- `KvkVerdictBuilder`: table of states (none ended; mixed; all ended; tie day; live ahead/behind/level; theme missing; stale scores; pace on/off; bye).
- `PointsToWin` boundary (equal scores need +1).
- `KvkRanksSchedule.Due`: table over (soon, live early, live sprint, ended with and without final row, backfill window edge, retry guard).
- `KvkTargets.Select`: opted-out dropped, min power, stale copy to unconfirmed, burning flag, ordering and ties, limit.
- `KvkFavourite.Of`: both thresholds, equal powers, zero or null power, `Even` at exactly 5.00%.
- Dedup SQL and the sort expressions against the test MySQL schema (integration-style but run in the Tests project like `KvkMatchupIndex` tests).
- DTO parsing against the recorded `kvk_ranks_*.json` fixtures; opt-out scrub handler; refresh limits (cooldown, daily cap, per-user cap).
- Quota consumer: estimate = 116 at defaults; changes with each of `kvk.ranks_refresh_minutes`, sprint settings, scope, extra kingdoms.
- Settings catalog test (defaults in range, labels exist) covers the new keys.
- Architecture tests: `KvkPrepBoardService` and `KvkDossierService` carry `[ListsPlayers]` and take `IPlayerPrivacy`; no class outside `ISensitiveData` reads `ShieldEndtime`/`BurnEndtime` in `Features/Kvk`; every class that calls `GetKvkRanksAsync` has a quota consumer (S2's architecture test).

**Integration** (WebApplicationFactory, existing helpers):
- `/kvk/{kid}` shows the verdict; with API client faked to fail, still shows stored values.
- `/kvk/{kid}/prep` in each state of the table in 4.2 (seed rows and capture rows).
- `/kvk/{kid}/opponent` for anonymous, signed-in, and signed-in with grant (audience changed in the test store); verifies shield strings are absent from the HTML when not granted.
- `POST …/refresh`: success, cooldown (429), cap, forged without grant.
- `/kvk/matchups` page contents, sort, filter, preview mode (asserts no outgoing API call).
- `KvkRanksJob.RunOnceAsync(now)` with a fake clock and a fake client: call counts across a simulated 24 h live day are 114 (57 per lane) and never above the planner's 116; a 34 h day stays at or under 156.

**Journey tests** (`Kingshot-Utils.Journeys`, desktop 1280 and phone 390 viewports, English and Arabic):
1. Signed-out visitor opens a shared `/kvk/{kid}` link: sees verdict and bars; the opponent link leads to sign-in.
2. Signed-in user opens the opponent dossier, sees no shield column; owner flips `kvk.shield-status` to `signed-in` and the column and list appear (and the reverse).
3. Member on a phone opens Prep, switches Day and kind, finds their row highlighted.
4. Pairings: filter by own kingdom, the "Your pairing" card appears once; check the pair count.
5. Screenshot checks for the bars in RTL (us on the right).

Tests run with the repo's rules (`--artifacts-path .testbuild`, `MaxParallelThreads=2`).

---

## 12. Delivery: ordered PRs (one per feature; stacked where migrations chain)

None of these is merged by an agent (merge deploys). Each goes through the Codex review loop. Settings for each PR are registered in the PR that uses them.

| # | PR | Size | Depends on | Migration | Contents |
|---|---|---|---|---|---|
| 1 | **S5-a: Pairings (B15)** | S | S2-1 settings catalog, S1 `kvk.matchups` preview, S4-a (kingdom list pages recorded into `kingdom_snapshots`, `power_rank`; without it most rows show "No data") | none | Dedup queries, `IKvkStrength` + `PowerRankStrength`, `KvkFavourite`, sort and "Your pairing" card, preview content, EN/AR text, tests. Also the KvK menu row `kvk.pairings` unchanged. |
| 2 | **S5-b: Verdict and day bars (B1)**, with the fix plan's scoreboard head, numbered shield badges and mirrored head-to-head | M (was S) | S2-3 insight engine and `InsightMath` helpers; S2-7 game data read side for `Kvk.Theme.*` names (the theme part is simply absent until that PR lands; S2-7b is not needed); S2-2 for `kvk.live_refresh_seconds` | none | `KvkVerdictBuilder`, `_DayBars` partial, `KvkVm.Verdict` (also filled under `StoredOnly`, for S9 Home), `insights.verdicts` fallback, text, tests |
| 3 | **S5-c: Opponent dossier core (B9, without shield data)** | M | PR 2 not needed; S1 (`IPlayerPrivacy`, keys `kvk.dossier`), S2 insight engine | none | `IKvkOpponent`, `KvkDossierService`, `/kvk/{kid}/opponent`, head-to-head, growth, alliances, players (no shield), composition, menu rows `kvk.opponent` and `kvk.prep` (prep row hidden until PR 6), `StoredResourceStore.GetManyAsync`, tests. S3 quick chips work after this PR. |
| 4 | **S5-d: Shield status and Who to hit** | M | PR 3, S1 `ISensitiveData` and `kvk.shield-status` | `0078_kvk_dossier_refresh_log.sql` | Shield chips, `KvkTargets`, locked panel, refresh POST and limits, `maxAgeSeconds`/`waitSeconds` on `PlayerBatch.RefreshAsync`, `kvk-refresh` rate policy, `KvkOpponentRefreshJob` and the `ApiCallSource.KvkOpponent` constant (in `Background`), quota consumers `kvk.opponent-refresh` and `kvk.dossier-refresh` (needs S2-6; the switch-on panel needs S2-6b), tests |
| 5 | **S5-e: Prep ranks collection (B2, data side)** | M | S2-6 quota planner, S2-6b switch-on gate, S2-1 settings catalog; PR 4 only for migration order | `0084_kvk_prep_ranks.sql` (stacked after PR 4) | Fixture recording, `KvkRanksDto`, client method, `KvkRanksResource`, store, `KvkRanksJob`, the `ApiCallSource.KvkRanks` constant (in `Background`), `KvkRanksSchedule`, opt-out handler, retention job, `kvk.live-ranks` quota consumer, event `KvkRanksCaptured`, tests. Ships switched **off**. |
| 6 | **S5-f: Prep boards page (B2, UI)** | M | PR 5 | none | `KvkPrepBoardService`, `/kvk/{kid}/prep`, tables, me card, states, text, journey tests, menu row visible |

| 2b | **S5-b2: War room** (fix plan §3.5) | S | PR 2; DC-6 (`IEntryContext`) | none | war band (phase bar, phase countdown, Live pill), page mood from the kingdom's phase, chrome edge light, `/kvk` with no input, states, settings `kvk.warroom.*`, tests |

Order: 1 and 2 are independent and can run in parallel; 2b follows 2; 3 then 4 (stacked); 5 stacks on 4 so migration numbers stay in order; 6 on 5. Total: 7 PRs, 2 x S (S5-a, S5-b2) and 5 x M (S5-b grew from S to M). These are S5-a to S5-f and S5-b2 in the global order of `2026-12-06-q1-index.md`.

---

## 13. Owner check

One item, and it is a switch rather than a design question: after PRs 4 and 5 are merged, the two collection switches (`kvk.ranks_enabled`, `kvk.opponent_refresh_enabled`) ship **off**, as the quota rule requires. Turning them on is the owner's call after reading the quota panel: about 116 charged calls on a live prep day for the prep boards (Mighty keys only) and about 22 more a day for the opponent refresh (up to about 138 if player batches are charged per id). Everything else in this spec works from stored data without them.

---

## Interfaces this spec provides and expects

| Provides | To |
|---|---|
| `IKvkOpponent`, `KvkOpponentInfo` | S3 (quick chips "KvK opponent" and "Opponent's top alliance") |
| Menu rows `kvk.opponent` (`/kvk/{kid}/opponent`, gate `kvk.dossier`), `kvk.prep` (`/kvk/{kid}/prep`, gate `kvk.prep-board`); no `kvk.history` row in Q1 | S3 |
| `KvkRanksCaptured` event; table `kvk_prep_ranks` (final board per day kept for 3 seasons) | S6 (optional notification), Q2 B3 (member contribution), B4 (prep coach) |
| `IKvkStrength` (Q1 power rank; B6 adds rating) | Q4 B6, S3 search kingdom preview (may reuse) |
| `IQuotaConsumer`s `kvk.live-ranks`, `kvk.opponent-refresh`, `kvk.dossier-refresh` | S2 planner |

| Expects | From |
|---|---|
| `IMeAccessor`/`MeContext` (kingdom, governor, alliance), `IPlayerPrivacy`, `[ListsPlayers]`, `ISensitiveData`, `FeatureGate`, `[Previewable]`, `PreviewContent`, feature keys `kvk.prep-board`, `kvk.dossier`, `kvk.shield-status`, `RateKeys.For` | S1 |
| `IInsightEngine.KingdomAsync/AllianceAsync`, `InsightMath.Lead/PointsToWin/PaceProjection`, `VerdictFactory` (S2 §6.2), `IGameData` table `kvk-prep-days` with rows `day:{n}` carrying `theme_name_key` (`Kvk.Theme.*` short names, added by S2-7) and `advice_key`, `ApiCallSource.Background` rule and resource-key cost kinds (S2 §6.3), settings catalog, `IQuotaConsumer`/`IQuotaGate`, settings `kvk.live_refresh_seconds` and `kvk.head_to_head_metrics`, feature key `insights.verdicts` | S2 |
| Five-tab menu with the KvK tab accepting the rows above; PR template line for `[ListsPlayers]` | S3 |
