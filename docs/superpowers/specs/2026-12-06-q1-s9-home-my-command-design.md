# Q1 S9: Home "My Command" (2026-12-06)

- **Status:** Draft for review
- **Roadmap IDs covered:** the Home part of J1 (the personal briefing every member lands on); Home's share of J7 (Home's hardcoded values); consumer of A24 (target alerts), B1 (KvK verdict), C5 (header strip), F1/F2 (gift-code card), G2 (push prompt).
- **Overhaul-plan sections covered:** §4.1 in full (briefing strip, my player card, alliance pulse, KvK now, alerts feed, first run, signed-out kingdom briefing, the three Home settings); §2 (Home tab content); §6 Home row; §7 batch I.
- **Approved mockup:** `docs/superpowers/mockups/q1/home-my-command.html` with `mock.css` (proposed `kx-` components). This spec matches it; section 4.9 maps every `kx-` class to a real v2 component.
- **Depends on (sibling specs, used as they define them; nothing here redefines them):**
  - `2026-12-06-q1-s1-me-and-access-design.md`: `IMeAccessor`, `MeContext`, `IAccessService.GateAsync`/`CanOpenAsync`, `FeatureGate`, `IEligibility` (`GiftCodesClaimAll`, `SignupsJoin`), `IPlayerPrivacy`, `[ListsPlayers]`, `PrivacySurface`, feature key `me.dashboard`, the device hint `ku.me.governor`.
  - `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: `IScheduleService`, `ScheduleItem`, `IInsightEngine` (`PlayerAsync`, `AllianceAsync`, `KingdomAsync`), `Verdict`, `VerdictFactory`, `ISettings`/`SettingsCatalog`, `IQuotaConsumer`, the S2 sweep keys `home.alliance_member_cap` and `home.upcoming_events_shown`.
  - `2026-12-06-q1-s3-navigation-search-changelog-design.md`: the shell, the Home tab (`home`, `/`), `IUnifiedSearch`, the single search field that replaced Home's three forms.
  - `2026-12-06-q1-s4-intel-design.md`: `IMyTargets` (`AlertsAsync`), `IChangeFeed`, `TargetAlertRaised`, `K/_VerdictLines`, `Intel/_ChangeFeed` sentences, `Intel/_TrackButton`, the Featured list.
  - `2026-12-06-q1-s5-kvk-design.md`: `KvkVm.Verdict` (`KvkVerdictBuilder`), the day themes, `IKvkOpponent`.
  - `2026-12-06-q1-s6-reach-notifications-design.md`: the Notifications page, push channel, `push_subscription`.
  - `2026-12-06-q1-s7-schedule-codes-signups-design.md`: the header strip (C5) on the shell, the gift-code card rules and `K/_ActionWithReason`, `HomeClaimService` on `IEligibility`, `ISignupsQuery`.
- **Used by:** none in Q1. Q2 items that add a Home card plug in as a new briefing source (section 6.3).

---

> **Changed by the design critique fix plan** (`2026-12-06-design-critique-fix-plan.md`, §2.6, §2.10, §3): (1) The **Welcome** mode is the plan's first screen (a hero line, "Which kingdom are you in?" with one field, the public gift codes card, the daily reset countdown and the search field); DC-5 ships an interim version of it on today's Home before this spec is built. (2) **KingdomBriefing** also covers a signed-out visitor whose device remembers a kingdom (cookie `kc_last`); the kingdom comes from the plan's `IEntryContext` (user, remembered, site), so S9 reads the kingdom through it rather than "`MeContext.Kingdom.Kid`, else the site home kingdom". **S9-a depends on DC-5 and DC-6.** (3) The Home tab is labelled **Today** (`Nav.Tab.Today`; the page title stays "My Command"). (4) The War Room's live KvK view moves to the KvK tab as S5-b2's war room; Home's "KvK now" card links there. (5) My player's portrait and any hero art use the plan's `K/_GameArt` when DC-9 is merged (it is, long before S9-a). (6) `K/_Ring` may already exist from S5-c (whichever lands first creates it; this spec still owns its design).

## 1. Goal and success checks

Home stops being a kingdom dashboard and becomes the member's own briefing. It answers "what needs me right now?" in five seconds, on a phone, without one live API call.

When this ships, a member can:

1. Open Home and see up to four ranked action cards ("You're in Team B, row 3", "2 new codes to claim", "Research day: we need +2.1M to win today", "Swordland Showdown closes in 5 h"). Each card is one tap from its action.
2. See their own player: power with a 7-day trend line, kingdom percentile ring, alliance rank, a 30-day figure, one or two verdict lines and the Advisor's next step.
3. See KvK now: the score split, today's day type and the S5 verdict sentence, with the prep days as pills.
4. Read alerts from **their own** targets, with a "since your last visit" divider and a "new" count.
5. Claim all gift codes from Home with the same answer the Gift codes page gives (S7, one eligibility rule).
6. Read their alliance's pulse: members, 7-day power change against the kingdom median, top gainers, quiet, joined and left this week.
7. Be asked once, politely, to get alerts on this phone.
8. On a first visit with no linked player, set player, alliance and kingdom in one step with one field.
9. Signed out (and the site not behind sign-in), see the home kingdom's briefing and a "make this yours" prompt.

Success checks (testable, detailed in section 11):

- `GET /` makes **zero** MightPulse calls for every visitor type (a test fails on any call).
- The card order is the stated formula (section 6.3) and every weight is an admin setting.
- The Home gift card and `/gift-codes` give the same allowed/denied answer for the same user.
- The War Room, the kingdom fold, the alliance tool tiles, the find-player box and the three search forms are gone, with nothing lost that has no new home (section 3.2).

---

## 2. Decisions made here (the owner delegated detail design)

| # | Decision |
|---|---|
| H1 | Home reads stored data only. The whole page build runs inside `StoredOnly.Use()` (existing, `MightPulse/StoredOnly.cs`), so a service that would fetch answers "Unavailable" instead. The only MightPulse call Home can cause is the first-run **POST** (a form submit, not a view), and only when the typed ID has no stored copy. |
| H2 | Every section is independent: it has its own state (`Ok`, `Empty`, `Stale`, `Hidden`, `Failed`). One failing section shows a one-line note; the page never fails. This keeps today's `Guard`/`Optional` behaviour from `HomeService`. |
| H3 | Ranking is a scored sort: `score = weight(kind) x urgency x personal`, then top 4 with at most 2 per kind (section 6.3). Weights, horizons, boosts and caps are catalog settings. |
| H4 | Briefing cards are links, never forms. "Claim all (2)" on a card leads to the gift card on Home (`/#gift-card`); "I'm in" leads to the sign-up page. A card never changes data. |
| H5 | "Since your last visit" uses a per-user visit marker with a 30-minute session gap (`user_home_visit`, section 5). Reading Home does not mark alerts read; My targets keeps "Mark all read". |
| H6 | A name typed in first run is never linked on its own, even with one match: names are not unique. The user picks "This is me" from at most five stored matches. An ID is linked directly, as Account does today. |
| H7 | Home does not widen the background refresh. A member whose kingdom is not the site's home kingdom sees what is stored; where nothing is stored, the section says so and offers the page that loads it (KvK) or the Track button that adds it to the nightly refresh (alliance). |
| H8 | With the site's sign-in wall on, `/` stays the sign-in page for signed-out visitors (Home is not a shared link, so it is not previewable). The signed-out briefing shows only when the wall is off. |
| H9 | On a phone the DOM order is the page order: briefing, My player, KvK now, Alerts, Gift codes, Alliance pulse, push prompt. This is what the mockup's phone frame shows. |
| H10 | New shared components become real v2 components in `Views/Shared/K/` with their own CSS files: `K/_BriefCard`, `K/_Ring`, the icon tile and the feed timeline (section 4.9). Home-only layout stays in `60-home.css`. |

---

## 3. Current state

### 3.1 What is there (origin/main, read 2026-12-06)

| Part | File | What it does | What is wrong |
|---|---|---|---|
| Controller | `Kingshot-Utils/Features/Home/Controllers/HomeController.cs` | `Index` (rate-limited by `live-api`), `POST /home/claim`, `Error` | `Index` can cause live calls, so it sits in the live-API limiter. |
| Page service | `Features/Home/HomeService.cs` | Loads alliance, kingdom, KvK, events, "you", calendar, feed, gift card in parallel; each section guarded | 19 optional constructor dependencies. Calls `AllianceService.GetAsync`, `KingdomService.GetAsync`, `KvkService.GetAsync`, `EventsService.GetAsync`, `PlayerService.GetProfileAsync`, which may queue a visitor-lane fetch. Reads the site/personal home kingdom only, never "me". |
| War Room | `Features/Home/WarRoom.cs`, `Views/Home/_WarRoom.cshtml`, `_WarRoomKvk.cshtml` | Hero: status (KvK prep, next event, quiet), three countdown tiles (reset, next event, KvK day or "then"), phase bar, KvK split | Its own merge of calendar and API events (S2 calls this out); mode and tile rules hardcoded; it describes the kingdom, not the member. |
| Gift card | `Views/Home/_GiftCard.cshtml`, `HomeClaimService.cs` | Active count, newest code, claim run with progress and result | Own eligibility rule (`ClaimCase`, approved claim only); S7 moves it onto `IEligibility`. |
| Your player | `Views/Home/_LinkedPlayer.cshtml`, `YouVm` in `HomeViewModels.cs` | Name, avatar, power, rank, 7-day change, codes to redeem | Reads the live player profile. No trend, percentile, verdict or next step. |
| Feed | `HomeFeedService.cs`, `HomeFeed.cs`, `Views/Home/_IntelFeed.cshtml` | Newest codes, global watchlist movers, quiet count | Global watchlist, not mine; no "since last visit". |
| Tools and fold | `_AllianceTools.cshtml`, `_KingdomFold.cshtml`, `_KingdomBody.cshtml` | Tool tiles (Roster, Bear Hunt, ...), kingdom and alliance figures | Duplicates the Alliance tab and the kingdom page. `AllianceSummaryVm.MemberCap = 100` hardcoded. |
| Find a player | `Index.cshtml` side card | Player look-up box | Search now lives in the header and on `/intel` (S3). |
| Unconfigured | `Index.cshtml` top branch | Three search forms (S3 already reduces them to one field) | Nothing personal. |
| Model | `HomeViewModels.cs` | `HomeVm`, `UpcomingEvents.Take = 5` | Hardcoded take; S2 sweeps it to `home.upcoming_events_shown`. |
| Settings | `Settings/SiteSettings.cs` lines 738-753, 267-271 | `HomeFeedItems`, `HomeFeedWatchScan`, `HomeFeedMinChangePercent`, `HomeFeedCacheMinutes`, `HomeClaimMaxCodes`, `ClaimPollSeconds`, `ClaimResultShownMinutes` | Kept (legacy store); used as noted in section 8.3. |
| Background | `MightPulse/Storage/HomeRefreshJob.cs` | Refreshes the site home kingdom's kingdom, alliance, KvK, KvK scores and events copies | Kept. It is what makes the stored-only Home current. |
| CSS | `wwwroot/css/v2/app/60-home.css` (701 lines) | War Room, tiles, fold, feed, chronicle | Most rules go with the deleted parts. |
| Tests | `Kingshot-Utils.Tests/Features/HomeServiceTests.cs`, `WarRoomTests.cs`, `HomeFeedTests.cs`, `HomeClaimTests.cs`, `History/HomeFeedQueryCountTests.cs`, `Home/HomeClaimRunTests.cs`, journey `PublicHomeJourney` | | Rewritten or deleted per PR (section 12). |

### 3.2 Where each old part goes

| Old part | New home | Deleted in |
|---|---|---|
| War Room status line ("KvK prep day 3 of 5", "Next: Bear Hunt") | The hero pill of the briefing (section 4.2); the live KvK view itself is the KvK tab's war room (S5-b2, fix plan §3.5) | S9-c |
| Countdown tile "Daily reset" | S7 header strip (C5), on every page | S9-c (after S7-b) |
| Countdown tiles "Next event", "Then" | Briefing `event` cards and the strip chips; `/schedule` | S9-c |
| Countdown tile "KvK day N" and the phase bar | KvK now day pills and the `kvk` briefing card | S9-c |
| War Room KvK split (`_WarRoomKvk`) | KvK now (section 4.4) | S9-c |
| "Calendar" button in the hero | Strip links to `/schedule` | S9-c |
| Gift card | Gift card (S7 rules, mockup layout) | rework in S9-a |
| Your player | My player (section 4.3) | S9-a |
| Intel feed: code rows | Gift card and `codes` briefing card | S9-d |
| Intel feed: global watchlist movers | Signed in: Alerts from my targets. Signed out: "Kingdom watch" reads Featured (S4 D6) | S9-d |
| Intel feed: quiet row | Alliance pulse "quiet" chip | S9-e |
| Alliance tool tiles | Alliance tab (S3) | S9-c |
| Kingdom fold (`_KingdomFold`, `_KingdomBody`) | Kingdom page (S4) and the signed-out kingdom briefing | S9-c |
| Find-a-player box | Header search and `/intel` (S3) | S9-a |
| Unconfigured three forms | First run (signed in) or Welcome (signed out) | S9-a |
| `WarRoomBuilder`, `UpcomingEvents`, `EventItemVm`, `CountdownTileVm`, `WarRoomMode` | `IScheduleService` (S2) | S9-c |
| S2 sweep keys `home.war_room.mode_order`, `.tile_order`, `.kvk_soon_hours` | Retired with the War Room by S2's retired-key rule (S2 §6.4): marked `Retired`, purged at startup, removed from the catalog one release later | S9-c |

---

## 4. Design: the page

### 4.1 Route and modes

One route, `GET /` (`HomeController.Index`). The controller picks one **mode** from the visitor; each mode is a set of sections.

| Mode | Who | Sections, in order |
|---|---|---|
| `Command` | Signed in, `me.dashboard` Allowed, a governor linked | Notices row, Briefing (hero), My player, KvK now, Alerts from my targets, Gift codes, Alliance pulse, Push prompt |
| `FirstRun` | Signed in, `me.dashboard` Allowed or `NeedsLink`, no governor linked | First-run hero (one field), then the kingdom briefing of the site home kingdom (if set) |
| `KingdomBriefing` | Signed out with a site home kingdom **or a remembered kingdom** (`kc_last`, fix plan §2.6) (wall off); or signed in when `me.dashboard` is `Hidden`, `NeedsVerification`, `NeedsRole` or `NeedsPlan` | Kingdom briefing card, Coming up, Gift codes (public), Kingdom watch (Featured). For the signed-in cases the S1 gate notice for `me.dashboard` sits above. Kingdom = `IEntryContext.KingdomAsync` (fix plan §2.6: the user's kingdom, else the remembered one, else the site home kingdom) |
| `Welcome` | Signed out, no site home kingdom and no remembered kingdom (design: fix plan §2.10: hero line, "Which kingdom are you in?" field, public gift codes, reset countdown, search) | Hero "Kingdom Command" with the S3 search field and "Sign in to make it yours" |
| `NotConfigured` | The owner, no site home kingdom and no linked governor | Existing notice `Home.NotConfigured` with the link to admin, then the S3 search field |

Rules:
- The sign-in wall (`RequireSignIn`) is unchanged: signed-out visitors behind it get `/signin` (decision H8).
- `?linked=1` (after first run) adds the notice "Linked {name}. This is your command now." for one view.
- `?claim=none|not-eligible` keeps today's whitelisted flags for the gift card.
- Responses that hold personal data send `Cache-Control: private, no-store` (today's rule for a claim run, now for every signed-in view).
- `HomeController.Index` drops `[EnableRateLimiting(live-api)]`; the global limiter (keyed per user by S1 `RateKeys.For`) applies.
- Auto-reload: `<meta name="retry-after">` with `kvk.live_refresh_seconds` (S2/S5 key) while a KvK prep day is live for my kingdom; the shorter `ClaimPollSeconds` while a claim run is active (today's rule). Otherwise none.

### 4.2 Briefing (hero)

Matches the mockup's `k-card--hero k-home-hero` block.

```
 ● KvK prep · Day III live                                  (pill)
 My Command                                                  (h1)
 Good evening, Sable Rook.  4 things need you before reset.  (sub, lead)
 ┌ KVK · NOW ───── ⚔ ┐ ┌ BEAR HUNT · 20:00 UTC ┐ ┌ GIFT CODES ──── 🎁┐ ┌ SIGN-UPS ────── ✓┐
 │ Research day: we   │ │ You're in Team B,     │ │ 2 new codes to    │ │ Swordland Show-  │
 │ need +2.1M to win  │ │ row 3                 │ │ claim             │ │ down closes in 5h│
 │ We lead 2–0 · ends │ │ Starts in 13 min ·    │ │ One expires in    │ │ 38 of 40 places  │
 │ in 4 h 12 m        │ │ 22:00 your time       │ │ 2 h 40 m          │ │ taken · ...      │
 │ [Open matchup]     │ │ [See lineup]          │ │ [Claim all (2)]   │ │ [I'm in]         │
 └────────────────────┘ └───────────────────────┘ └───────────────────┘ └──────────────────┘
```

- **Pill** (`k-home-pill`, live dot `k-home-live`): first match of: a live KvK prep day ("KvK prep · Day {numeral} live"); a live schedule item of my kingdom ("{title} · live"); the next schedule item within `home.brief.pill_next_hours` (12) ("Next: {title} in {relative}"); else no pill.
- **Title:** "My Command" (`h1`, the page's only `h1`; the shell's page header is not drawn on Home).
- **Greeting:** "Good morning/afternoon/evening, {name}." by the hour in `MeContext.TimeZoneId` (`home.greeting.afternoon_from` 12, `home.greeting.evening_from` 18, `home.greeting.morning_from` 5). Name is the governor nickname (`bdi`), else the account display name. Switch `home.greeting.enabled`.
- **Lead:** counts cards whose deadline is before the next daily reset (S2 `DailyResetSource`): "{n} things need you before reset." (plural keys; 1: "1 thing needs you before reset."). When no card has such a deadline but cards exist: "Here is what is coming up." No cards: "All clear for now."
- **Cards:** `K/_BriefCard` in an ordered list (`ol.k-brief`), ranked by section 6.3. Desktop: auto-fit grid, minimum card width 14rem (four across at 80rem). Phone: one column, cards stacked (mockup), 12 px gaps.
- **Empty briefing** (no card scores above `home.brief.min_score`): one line under the lead, "Nothing needs you right now." plus, when `IScheduleService.NextAsync` returns an item, "Next: {title}, {local time} ({utc} UTC)" linking to `/schedule`.

Card anatomy (component `K/_BriefCard`, section 4.9): top line (kind label in caps, then the icon tile at the inline end), title (one sentence, `text-lg` 700), meta (one line, `text-sm`, secondary), and a call-to-action that looks like a small button (filled for the top-ranked card and for `codes`, glass otherwise). The whole card is one link; the call-to-action is a styled `span`, never a nested control. A 3 px tone bar sits on the inline-start edge. Tone by kind: `battle` (loss token) for `kvk`; `info` for `lineup` and `event`; `gift` (warn token) for `codes`; `win` for `signup`; `info` for `target`; neutral accent for `verify`.

Card texts per kind (English; keys `Home.Brief.*`, Arabic in the same PR):

| Kind | Top line | Title | Meta | Call to action, link |
|---|---|---|---|---|
| `kvk` (live day) | "KvK · now" | "{theme} day: we need +{points} to win today" / "{theme} day: we lead today by {points}" / "KvK prep day {numeral} is live" (no scores) | "{tally} · ends in {relative}" | "Open matchup", `/kvk/{kid}` |
| `kvk` (day soon) | "KvK · next" | "Prep day {numeral} ({theme}) starts in {relative}" | "{tally}" or "First prep day" | "Open matchup" |
| `lineup` | "{event} · {utc} UTC" | "You're in {team}, row {row}" (S7 `LineupSlot`) | "Starts in {relative} · {local} your time" | "See lineup", the sign-up page |
| `codes` | "Gift codes" | "{n} new codes to claim" (1: "1 new code to claim") | "One expires in {relative}" / "Newest: {code}" | "Claim all ({n})" when `IEligibility(GiftCodesClaimAll)` allows, else "Open gift codes"; `/#gift-card` |
| `signup` | "Sign-ups" | "{event} closes in {relative}" | "{in} of {cap} places taken · your hours are saved" (the last part only when S7 has saved hours for me) / "You're #{n} on the waitlist" | "I'm in" / "See sign-up", `/sign-ups/{code}` |
| `event` | "{title} · {utc} UTC" | "{title} starts in {relative}" / "{title} is live" | "{local} your time" | "Open schedule", `/schedule?view=today` |
| `target` | "My targets" | The S4 change sentence for the alert ("Thane Corvo: power fell 12%") | "{relative} ago" | "See target", the target page |
| `verify` | "Your account" | "Verify your player to claim all codes at once" | "Takes a minute with a rename code." | "Verify", `/account/verify` (S8) |

All times: relative text from the server, updated each minute by the existing countdown script; full local time and UTC in the `title`. Numbers use the compact formatter inside `span dir="ltr"`.

### 4.3 My player

Matches the mockup's "My player" card (`k-card k-home-panel`).

1. **Head:** "My player" (`h2`) and the data age of the stored player copy (`K/_DataStatus` short form, "Updated 42 min ago").
2. **Identity row:** avatar (56 px, `K/_Avatar`), name linking to `/players/{id}` (`bdi`), chip "[TAG] R4" (`dir="ltr"`, role from `MeContext.Role`; "R?" never shown, the rank part is left out when `Unknown`), meta "ID {id} · Kingdom {kid}". At the inline end the **percentile ring** (`K/_Ring`, 88 px): value = percentile, centre text "{top}%" with "top in K{kid}" under it; when the S2 display is "Above {pct}%", the centre is "{pct}%" with "above in K{kid}". Accessible name "Top 8% of Kingdom 241 by power". No ring when the percentile is null or `insights.percentiles` is not Allowed; when the board basis says outside the top 100, a chip "Outside the top 100" replaces the ring.
3. **Three tiles** (`K/_Stat` in `.k-home-tiles`, three columns at every width):
   - **Power:** compact value, 7-day delta chip ("▲ +3.4% 7d", sign by icon and word, never colour alone), sparkline from `SeriesInsight.Spark` of `power`.
   - **In alliance:** "#{rank}" with "of {count} in [TAG]" (`AllianceRankInsight`). Without an alliance: "No alliance".
   - **30 days:** "{+11%}" power change over 30 days (`Delta30` over the value 30 days ago), with the line "faster than K{kid} median" / "slower than K{kid} median" / "in line with K{kid}" when S2 supplies the player median comparison (see "Interfaces expected", item 1); otherwise "in the last 30 days".
4. **Verdict lines:** S4's `K/_VerdictLines` with `PlayerInsight.Verdicts`, at most `home.me.max_verdicts` (2). Projections keep S2's "if the current pace holds" note.
5. **Advisor next step** (`K/_Notice` info): "Advisor, next step: {NextAction}" and `FollowUp` as a second sentence, link "Open Advisor". Source: the user's saved Advisor account (`AdvisorAccountStore.GetJsonAsync`, existing) run through `AdvisorPlan.Build` (pure, existing). No saved account: "Tell the Advisor your Town Center level to get your next upgrade." with "Open Advisor". Hidden when `advisor.use` is Hidden.

States:

| State | Shows |
|---|---|
| Stored copy present and fresh | As above |
| Copy older than `me.stale_hours` (S1 `DataStale`) | Age in warn tone: "Updated 2 days ago, may be out of date". Content as stored |
| No stored copy yet (just linked, or API was down at link time) | Identity row with the ID only, and "We have not read your player yet. It is added to tonight's refresh." No tiles, no ring |
| Insight `Thin` | Tiles from the stored copy; one verdict line "Not enough history yet ({days} days stored)" |
| Linked governor opted out (S1 `OptedOut`) | Banner "You opted {id} out of the site. We keep no stats for this player." with "Privacy settings" (`/account/privacy`). No tiles, no ring, no verdicts |
| Section failed | "Your player could not load right now. The rest of the page is fine." |

### 4.4 KvK now

Matches the mockup's "KvK now" card. Shown when the stored KvK copy of my kingdom has a matchup and the season is current: any day is live or soon, or the last day ended less than `home.kvk.show_days_after` (2) days ago.

- Head: "KvK now" with the "Live" chip (`k-kvk-live`) while a day is live; link "Open matchup" (`/kvk/{kid}`).
- Totals line and split bar: existing `.k-home-split-totals` and `.k-kvk-split` (series tokens), each total linking to its kingdom page; `role="img"` label "Kingdom 241 84.6M, Kingdom 238 79.1M".
- Verdict sentence: S5's `KvkVm.Verdict` parts joined with " · " in `p.k-kvk-verdict` (`aria-live="polite"`), including S5's "Estimate" chip and "(scores as of {time})" suffix rules unchanged. When `insights.verdicts` is not Allowed, S5's two plain facts.
- Day pills: existing `ol.k-home-days` (`data-day-result="win|loss|tie"`, `data-day-state="inprogress"`), roman numerals with a check, a dot or nothing, and the word in a visually hidden span ("won", "live").

States: bye ("Kingdom {kid} has a bye this KvK."); scores not published (S5's note `Kvk.ScoresNotPublished`); no KvK copy stored for my kingdom ("We do not collect KvK scores for Kingdom {kid} automatically." with "Open the matchup to load them", `/kvk/{kid}`; decision H7); no current season: section not drawn; failed: one-line note.

### 4.5 Alerts from my targets

Matches the mockup's feed card.

- Head: "Alerts from my targets" with a count chip "{n} new" (`k-tab-count`) when alerts arrived since the last visit; link "My targets" (`/intel/targets`).
- Rows: `IMyTargets.AlertsAsync(since: now − home.alerts.window_days, take: home.alerts.max_rows)` (7 days, 6 rows), newest first. Each row is the timeline row of section 4.9: icon tile by tone (power down = loss, power up = win, alliance move and rename = info, kingdom power swing = warn), the S4 change sentence (`Change.Player.*`, `Change.Alliance.*`, the same text `Intel/_ChangeFeed` draws), names linked, tags and numbers `dir="ltr"`, and "{relative} ago" at the inline end.
- **Since-your-last-visit divider:** a row `li.k-feed__since` "Since your last visit ({when})" placed directly below the last alert that arrived after the previous visit (`user_home_visit.previous_utc`, section 6.6). Rows above it are new. When every row is new, the divider is the last row; when none is new, there is no divider and no count chip. `{when}` is "yesterday 21:10", "Mon 21:10" or "3 Dec" in local time.
- More than `max_rows` alerts in the window: a last line "See all {n} in My targets".

States: no targets ("You are not tracking anyone yet." / "Track a player, alliance or kingdom from its page and its changes land here." / "Find a player" to `/intel`, `K/_Empty`, mockup state); targets but no alerts in the window ("No changes from your targets in the last 7 days."); `intel.targets` Hidden: section not drawn; `NeedsSignIn` cannot happen in `Command` mode; failed: one-line note.

### 4.6 Gift codes card

Matches the mockup's glass card in the side column. Rules, reasons and the claim run are S7's (`/gift-codes` "My panel"); this card is the same answer in a smaller frame.

- Title "Gift codes".
- Registered and some active codes: ring (`K/_Ring`, value = claimed/active, centre "{claimed}/{active}", "claimed"), "{n} codes left to claim", "Newest {code}" (inline `.k-code` pill, copy button), expiry badge "Soon · {relative}" under `giftcodes.expiry_soon_hours` (S7). Button "Claim all ({n}) for {name}" (form `POST /home/claim`, existing) and the hint "Claims up to {cap} codes at a time." (`HomeClaimMaxCodes`).
- Refused: S7's `K/_ActionWithReason` with `IEligibility(GiftCodesClaimAll)` plus S7's data-state reasons. Home passes one override: `NotVerified` reads "Verify your player to claim all codes at once." (`Home.Gift.Reason.NotVerified`, the mockup text) with S7's "Verify" link. Under it: "You can still redeem codes one by one on the Gift codes page."
- Run active: S7/today's progress line and polling; run finished: today's result lines for `ClaimResultShownMinutes`.
- Nothing to claim: ring full, "You have claimed every active code." No active codes: "No active codes right now." and no ring.
- `giftcodes.list` Hidden: card not drawn. `giftcodes.redeem` Hidden: card shows counts and a link to `/gift-codes` only.

### 4.7 Alliance pulse

Matches the mockup's "Alliance pulse" card. Alliance = `MeContext.Alliance`.

- Head: "Alliance pulse" with chip "[TAG]", link "Roster" (`/alliances/{kid}/{tag}`).
- Three small tiles: **Members** ("{count}" with "of {cap}" from `home.alliance_member_cap` in the tooltip), **Power 7d** (signed percent from the alliance series), **K{kid} median** (the kingdom's median alliance growth for the same 7 days; see "Interfaces expected", item 1). Without the median the third tile is left out and the grid becomes two columns.
- "Top gainers this week": up to `home.pulse.gainers` (3) `K/_Row` rows (avatar, name, "R{n} · TC {level}", "+{delta}"), from the alliance's 7-day gainers ranking, opted-out players dropped.
- Chips row: "{n} quiet" (link `?tab=quiet`, only when `history.quiet` is Allowed), "{n} joined", "{n} left" (link `?tab=changes`, only when `history.changes` is Allowed), counted over the last 7 days. A zero chip is not drawn.
- Each item links into the Alliance tab (`/alliances/{kid}/{tag}`, the S3 "My alliance" target, S4 tabs).

States: no alliance: section not drawn; alliance copy not stored ("We do not collect [TAG] daily yet. Track it to add it to the nightly refresh." with S4's `Intel/_TrackButton`); no history yet ("Not enough history yet."); failed: one-line note. Gate: `history.view` (existing, the alliance-history key); Hidden removes the section.

### 4.8 Prompt to turn on alerts

Matches the mockup's last side card.

- Title "Get alerts on this phone"; body "New codes, your lineup slot and KvK day results, even when the site is closed."; buttons "Choose your alerts" (glass, `/notifications/settings`, S6) and "Not now" (plain).
- Server shows it when: `home.push_prompt.enabled`, `notifications.push` Allowed, S6's push channel is available, and the user has **no** push device.
- The script (`wwwroot/js/features/home-push-prompt.js`, a page module) hides it when: push is unsupported, permission is `denied`, this browser already has a subscription, or "Not now" was pressed within `home.push_prompt.snooze_days` (14; key `ks_push_prompt_hidden` in `localStorage`, a unix time). Without script the card always shows; "Not now" is then a link to `#` that does nothing, so it is rendered only when script runs (`hidden` until the module un-hides it).
- It never calls `Notification.requestPermission()`; S6's page owns the ask.

### 4.9 Components (real v2) and CSS placement

The mockup's `kx-` classes become `k-` components built from `--k-` tokens only, with logical properties, so Arabic mirrors without extra rules. Each new component gets a view model in `Components/` and a section on `/admin/style`.

| Mockup class | v2 component | Markup | CSS file (layer) |
|---|---|---|---|
| `kx-brief`, `kx-brief-card`, `-top`, `-title`, `-meta`, `-go`, `[data-tone]` | `K/_BriefCard` (`KBriefCardVm(Href, Tone, TopLine, Title, Meta, ActionLabel, ActionFilled, Icon)`), list wrapper `ol.k-brief` | `.k-brief`, `.k-brief__card`, `.k-brief__top`, `.k-brief__title`, `.k-brief__meta`, `.k-brief__go`, `[data-tone=battle\|info\|gift\|win]` | new `wwwroot/css/v2/app/38-brief.css` (`k-components`) |
| `kx-ico` | icon tile, used by brief cards and feed rows | `.k-icon-tile` (2.25rem, radius md, tone-tinted background via `--k-tone`) | new `25-icon-tile.css` (`k-components`) |
| `kx-ring` | `K/_Ring` (`KRingVm(Value0To100, Big, Small, AriaLabel, Size = 88)`) | `.k-ring` with `--k-ring-v`, figure on its own solid disc `.k-ring__face` | new `39-ring.css` (`k-components`) |
| `kx-feed`, `kx-feed-row`, `kx-feed-when`, `kx-feed-new`, `kx-feed-day` | timeline list shared with S4's `Intel/_ChangeFeed` | `.k-feed`, `.k-feed__row[data-tone]`, `.k-feed__when`, `.k-feed__since`, `.k-feed__day` | new `37-feed.css` (`k-components`). If S4's `Intel/_ChangeFeed` PR lands first and adds it, S9-d only adds `.k-feed__since` there. |
| `kx-verdicts`, `kx-verdict`, `kx-sev` | S4's `K/_VerdictLines` | as S4 ships it | S4's file (not redefined here) |
| `kx-strip`, `kx-dot` | S7's header strip | as S7 ships it | S7's file |
| `kx-reason` | S7's `K/_ActionWithReason` | as S7 ships it | S7's file |
| `kx-tiles` | Home tile grid | `.k-home-tiles` (the name is free once the tool tiles go) | `60-home.css` (`k-pages`) |
| `kx-head`, `kx-member`, `kx-stack`, `kx-muted`, `kx-row`, `kx-h2` | Home layout helpers | `.k-home-head` (exists), `.k-home-who`, `.k-home-who-text`, `.k-home-muted`, `.k-home-chips`, `.k-home-name` | `60-home.css` |

Component rules (decided sizes):
- **Brief card:** padding 16 px, radius `--k-radius-lg`, 1 px `--k-line` border, background a 160-degree wash from 8% tone mixed into `--k-surface` to `--k-surface` at 60%, tone bar 3 px on the inline-start edge inset 16 px top and bottom. Top line `text-xs` 700 caps with 0.06em tracking (no tracking and no caps for `:lang(ar)`). Title `text-lg` 700, line-height snug. Minimum height 168 px desktop so the four align; no minimum on phones. Focus: the shared 3 px focus ring on the card. Hover: border `--k-line-strong`. Press: scale 0.99 (off under reduced motion).
- **Ring:** 88 px default, conic fill `--k-accent-2` to `--k-line`, face 80% on `--k-surface`, big text `text-xl` 750 tabular, small `text-xs` 600 secondary. Contrast never depends on the fill.
- **Icon tile:** 36 px, icon 20 px, stroke 1.8, tone background 22% mix; round in the feed.
- **Feed:** row grid `2.25rem 1fr auto`, 8 px block padding, a 2 px `--k-line` rail behind the icons; the since-divider is `text-xs` 700 in `--k-accent-2` with hairlines either side (`currentColor` at 50%).

Home layout (`60-home.css`, rewritten): `.k-home` grid, gap 24 px; `.k-home-cols` one column below 64rem, `minmax(0,7fr) minmax(0,5fr)` from 64rem; panels keep `.k-home-panel`; `.k-home-tiles` three equal columns at every width (the mockup), tile value `text-xl` on side cards. Kept classes: `.k-home`, `.k-home-hero`, `.k-home-pill`, `.k-home-live`, `.k-home-hero-title`, `.k-home-sub`, `.k-home-lead`, `.k-home-cols`, `.k-home-main`, `.k-home-side`, `.k-home-panel`, `.k-home-title`, `.k-home-head`, `.k-home-split-totals`, `.k-home-days`, `.k-home-day`, `.k-home-gift-action`, `.k-home-claim`, `.k-home-you-*` (renamed `.k-home-who*`), the chronicle rules (used by `K/_Chronicle` elsewhere). Deleted with S9-c: `.k-home-count*`, `.k-home-phase`, `.k-home-hero-link`, `.k-home-tile`, `.k-home-tile-icon`, `.k-home-fold`, `.k-home-section`, `.k-home-search`, `.k-home-form`, `.k-home-pair`, `.k-home-members*`, `.k-home-meter*`, `.k-home-kvk*`, `.k-home-split`, `.k-home-split-home`, `.k-home-split-opp`, `.k-home-stat-link`, `.k-home-swatch`, `.k-home-invite`, `.k-home-note`, `.k-home-foot`; with S9-d: `.k-home-feed*`. Each is deleted only after a search of `Features/**/*.cshtml` and `Views/**` shows no use.

The mockup's `li.k-code` font fix is S7's rename to `.k-giftcode`; Home uses only the inline `.k-code` pill.

### 4.10 First run

Matches the mockup's "FIRST RUN" state.

```
 My Command
 One step sets your player, alliance and kingdom.
 Your governor ID or name
 [ e.g. 304118726                         ]
 We look it up and fill in the rest. You can change it on Account.
 [ Make this mine ]
```

- `form method="post" action="/home/link"` with antiforgery; one `k-field` (`name="q"`, `dir="auto"`, `maxlength=100`, `autocomplete="off"`, `data-me-field="governorId"` so S1's device hint pre-fills it).
- Outcomes (all redirect back to `/` with a whitelisted result flag, as `/home/claim` does):

| Input | Result | Text |
|---|---|---|
| Empty | `?link=empty` | "Enter your governor ID or in-game name." |
| An ID, linked | `/?linked=1` | "Linked {name}. This is your command now." |
| An ID the game does not know | `?link=notfound` | "We could not find player {id}. Check the number on your in-game profile." |
| An ID another account holds | `?link=held&id=` | "Another account already holds this player. If it is yours, prove it with a screenshot." with "Claim it" (`/account/claim?id=`) |
| An ID, game API down | linked, `?linked=1&check=later` | "We could not check this ID right now. We linked it and will read it tonight." |
| A name with matches | `?link=pick&q=` (GET renders the picker) | "Which one is you?" with up to `home.first_run.name_matches` (5) rows: avatar, name, [TAG], "Kingdom {kid}", power; each row has "This is me" (posts `governorId`) |
| A name with no match | `?link=noname` | "No player we know matches "{q}". Try your governor ID: it is the number on your in-game profile." |

- Below the hero: the kingdom briefing sections of the site home kingdom (4.11), so the page is useful before linking.

### 4.11 Signed-out kingdom briefing

Matches the mockup's "SIGNED OUT" state, extended with three small cards the old fold carried.

1. **"Kingdom {kid} today"** card: up to 2 verdict lines (`K/_VerdictLines`): the KvK tally and theme parts of S5's verdict while a season is current, then the top `IInsightEngine.KingdomAsync` verdict ("Growing: +1.6% a week"). Under them the notice "Make this yours: sign in and link your player to see your slot, your codes and your targets here." with "Sign in". (For the signed-in `KingdomBriefing` cases the notice is S1's gate notice instead.)
2. **Coming up:** the next `home.upcoming_events_shown` (5) schedule items of the kingdom (`IScheduleService.GetAsync`), each a `K/_Row` with title, local time, UTC and a live dot when live; link "Full schedule" (`/schedule`). Hidden when `schedule.view` is Hidden.
3. **Gift codes:** active count, newest code with copy, "Sign in to claim them all from here." Hidden when `giftcodes.list` is Hidden.
4. **Kingdom watch:** the Featured list's movers (the existing `HomeFeedService` watch rows, S4 D6), at most `HomeFeedItems` rows. Hidden when `history.watchlist` is Hidden or empty.

Switch `home.signed_out.enabled` (on). Off: signed-out visitors get the Welcome mode.

### 4.12 Notices row (Command mode)

At most two `K/_Notice` lines above the hero, in this order: S1's "Your player moved to kingdom {0}. Follow it?" (`MeContext.Kingdom.MovedSinceChosen`, buttons "Follow" posting `/account/home` clear and "Keep {kid}") and the one-time `?linked=1` notice. Nothing else is ever put here.

### 4.13 Key English text

| Key | English |
|---|---|
| `Home.Title` | My Command |
| `Home.Greeting.Morning` / `.Afternoon` / `.Evening` | Good morning, {0}. / Good afternoon, {0}. / Good evening, {0}. |
| `Home.Lead.Before` (plural) | {0} things need you before reset. (one: 1 thing needs you before reset.) |
| `Home.Lead.Coming` | Here is what is coming up. |
| `Home.Lead.Clear` | All clear for now. |
| `Home.Brief.Empty` | Nothing needs you right now. |
| `Home.Brief.Next` | Next: {0}, {1} ({2} UTC) |
| `Home.Pill.KvkLive` | KvK prep · Day {0} live |
| `Home.Pill.Live` / `Home.Pill.Next` | {0} · live / Next: {0} in {1} |
| `Home.Me.Title` | My player |
| `Home.Me.InAlliance` / `.Of` | In alliance / of {0} in {1} |
| `Home.Me.ThirtyDays` / `.Faster` / `.Slower` / `.Inline` / `.Plain` | 30 days / faster than K{0} median / slower than K{0} median / in line with K{0} / in the last 30 days |
| `Home.Me.RingTop` / `.RingAbove` | top in K{0} / above in K{0} |
| `Home.Me.NotRead` | We have not read your player yet. It is added to tonight's refresh. |
| `Home.Me.OptedOut` | You opted {0} out of the site. We keep no stats for this player. |
| `Home.Advisor.Next` / `.Start` / `.Open` | Advisor, next step: / Tell the Advisor your Town Center level to get your next upgrade. / Open Advisor |
| `Home.Kvk.Title` / `.Open` / `.Bye` / `.NotCollected` / `.Load` | KvK now / Open matchup / Kingdom {0} has a bye this KvK. / We do not collect KvK scores for Kingdom {0} automatically. / Open the matchup to load them |
| `Home.Alerts.Title` / `.New` / `.Since` / `.All` / `.Open` | Alerts from my targets / {0} new / Since your last visit ({0}) / See all {0} in My targets / My targets |
| `Home.Alerts.Empty.Title` / `.Body` / `.Action` | You are not tracking anyone yet. / Track a player, alliance or kingdom from its page and its changes land here. / Find a player |
| `Home.Alerts.Quiet` | No changes from your targets in the last {0} days. |
| `Home.Gift.Left` / `.ClaimFor` / `.Hint` / `.OneByOne` / `.Reason.NotVerified` | {0} codes left to claim / Claim all ({0}) for {1} / Claims up to {0} codes at a time. / You can still redeem codes one by one on the Gift codes page. / Verify your player to claim all codes at once. |
| `Home.Pulse.Title` / `.Members` / `.Power7d` / `.Median` / `.Gainers` / `.Quiet` / `.Joined` / `.Left` / `.Roster` | Alliance pulse / Members / Power 7d / K{0} median / Top gainers this week / {0} quiet / {0} joined / {0} left / Roster |
| `Home.Pulse.NotCollected` | We do not collect {0} daily yet. Track it to add it to the nightly refresh. |
| `Home.Push.Title` / `.Body` / `.Choose` / `.Later` | Get alerts on this phone / New codes, your lineup slot and KvK day results, even when the site is closed. / Choose your alerts / Not now |
| `Home.First.Sub` / `.Label` / `.Placeholder` / `.Hint` / `.Submit` | One step sets your player, alliance and kingdom. / Your governor ID or name / e.g. 304118726 / We look it up and fill in the rest. You can change it on Account. / Make this mine |
| `Home.First.Pick` / `.ThisIsMe` | Which one is you? / This is me |
| `Home.Kingdom.Today` / `.MakeYours` | Kingdom {0} today / Make this yours: sign in and link your player to see your slot, your codes and your targets here. |
| `Home.ComingUp` / `Home.FullSchedule` / `Home.KingdomWatch` | Coming up / Full schedule / Kingdom watch |
| `Home.Section.Failed` | This part could not load right now. The rest of the page is fine. |

Arabic: written, not translated, in the same PR (DESIGN.md voice). The page title is "قيادتي" (mockup). Game words (KvK, R4, UTC) stay Latin inside `bdi`.

---

## 5. Data model

### 5.1 `user_home_visit` (S9-d)

One new table. Migration name `0089_user_home_visit.sql` (the next free number after the index's last row, `0088`; per the index rule, if PRs merge in another order it takes the next free number at merge and the index is updated in the same PR).

```sql
CREATE TABLE user_home_visit (
    user_id      BIGINT      NOT NULL PRIMARY KEY,
    last_utc     DATETIME(6) NOT NULL,   -- the latest Home view
    previous_utc DATETIME(6) NULL,       -- the last view of the visit before the current one ("since your last visit")
    CONSTRAINT fk_user_home_visit_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

- No index beyond the key; reads and writes are by `user_id`.
- Retention: one row per account, kept while the account exists, deleted with it (cascade).
- Privacy catalog (S8 M2): `StoreDescriptor("user_home_visit", Table, activity, account lifetime, userClearable: yes)` with `IPrivacyStore` `HomeVisitPrivacyStore` (deletes the row). Data reset: classified "activity" (dropped by a reset, not exported as a backup secret).
- Why not `users.last_seen_utc`: it is touched on every signed-in request (`AccountService.TouchLastSeenAsync`), so it always reads "now" and cannot mark the previous visit.

### 5.2 No other schema change

Home reads existing and sibling stores only: stored copies (`StoredResourceStore`), `player_snapshots`/`alliance_snapshots` through `IInsightEngine` and `HistoryService`, `change_events`/`target_alerts` through S4, `gift_code_redemptions` through the redeem services, `event_signups` through `ISignupsQuery`, `push_subscription` through S6, `advisor` accounts through `AdvisorAccountStore`.

---

## 6. Services and logic

All new code lives in `Kingshot-Utils/Features/Home/`. View models for the new shared partials go in `Components/KVms.Brief.cs` (`KBriefCardVm`, `KRingVm`).

### 6.1 Page model and builder

```csharp
public enum HomeMode { Command, FirstRun, KingdomBriefing, Welcome, NotConfigured }
public enum SectionState { Ok, Empty, Stale, Hidden, Failed }
public sealed record Section<T>(SectionState State, T? Model, DateTimeOffset? DataTime = null)
{
    public static Section<T> Hidden { get; } = new(SectionState.Hidden, default);
    public static Section<T> Failed { get; } = new(SectionState.Failed, default);
}

public sealed record HomeRequest(string? ClaimFlag, string? LinkFlag, string? LinkQuery, bool JustLinked);

public sealed record MyCommandVm(
    HomeMode Mode,
    MeContext Me,
    FeatureGate DashboardGate,                    // S1 gate of me.dashboard, for the notice in KingdomBriefing
    BriefingVm? Briefing,                         // hero: pill, greeting, lead, ranked cards
    Section<MyPlayerVm> Player,
    Section<KvkNowVm> Kvk,
    Section<TargetAlertsVm> Alerts,
    Section<GiftCardVm> Gift,                     // GiftCardVm reworked on S7's eligibility (6.7)
    Section<AlliancePulseVm> Pulse,
    bool ShowPushPrompt,
    Section<KingdomBriefingVm> Kingdom,           // FirstRun and KingdomBriefing modes
    FirstRunVm? FirstRun,
    IReadOnlyList<KNoticeVm> Notices,
    int? RetryAfterSeconds);

public interface IMyCommand
{
    Task<MyCommandVm> BuildAsync(HomeRequest request, CancellationToken ct);
}
```

`MyCommandService : IMyCommand` replaces `HomeService`:

1. `me = await IMeAccessor.GetAsync()`; `gate = await IAccessService.GateAsync("me.dashboard")`.
2. Pick the mode (table 4.1).
3. `using var stored = StoredOnly.Use();` for everything below (decision H1).
4. Command mode only: `IHomeVisits.TouchAsync(userId, now)` (6.6), then a per-user memo lookup (6.8).
5. Load shared inputs once, in parallel: `IScheduleService.GetAsync(new ScheduleQuery(now − 1 day, now + maxHorizon, Kid: me.Kingdom.Kid, Aid: me.Alliance?.Aid))` where `maxHorizon` is the largest `home.brief.horizon_hours.*`; the stored KvK model for `me.Kingdom.Kid` (`KvkService.GetAsync` under `StoredOnly`, which includes S5's `Verdict`); my sign-ups (`ISignupsQuery.MineAsync(me, past: false, first page)`).
6. Build each section in parallel through `Guard(name, ...)` (today's pattern): an exception is logged with the section name and becomes `Section.Failed`; cancellation still propagates.
7. Briefing last, from the shared inputs plus the gift and alerts results (no second read).

Section builders (internal, one class each, unit-tested with fakes): `BriefingSection`, `MyPlayerSection`, `KvkNowSection`, `TargetAlertsSection`, `GiftCardSection`, `AlliancePulseSection`, `PushPromptSection`, `KingdomBriefingSection`, `FirstRunSection`.

What each reads (all stored or SQL):

| Section | Reads |
|---|---|
| My player | `MeContext.Governor` (stored copy via S1); `IInsightEngine.PlayerAsync(new(governorId, kidHint))`; `AdvisorAccountStore.GetJsonAsync(userId)` and `AdvisorPlan.Build(account, now, AdvisorKingdomEvent.Next(stored events copy))` |
| KvK now | the shared KvK model |
| Alerts | `IMyTargets.AlertsAsync(since, take)`; `user_home_visit.previous_utc` |
| Gift card | `IEligibility.EvaluateAsync(GiftCodesClaimAll)`, `HomeClaimService.RecentRunAsync`, active codes and my redemptions (`GiftCodeStore.ActiveAsync`, `GiftRedeemService.ResultsForAsync`, both SQL), `GiftCodePlayers.GetAsync` for registered/paused |
| Alliance pulse | stored alliance copy (`AllianceService.GetAsync` under `StoredOnly`) for member count; `IInsightEngine.AllianceAsync(kid, tag)`; `HistoryService.ForAllianceAsync(kid, tag, aid)` rankings for the 7-day gainers; `HistoryService.QuietMembersAsync` count; `IChangeFeed.ForAllianceAsync(aid, null, 200, joins-and-leaves filter)` counted over 7 days |
| Push prompt | S6 push device count for the user (see "Interfaces expected", item 3) |
| Kingdom briefing | shared KvK model; `IInsightEngine.KingdomAsync(kid)`; `IScheduleService.GetAsync`; `GiftCodeStore.ActiveHeadAsync(1)`; `HomeFeedService` Featured rows |

Privacy: `AlliancePulseSection` and `KingdomBriefingSection` list players, so they carry `[ListsPlayers(PrivacySurface.Feed)]` and run their rows through `IPlayerPrivacy.FilterAsync` (Feed is always "drop", S1). Alerts are already filtered by S4 (`ChangeFeed` and `TargetAlertMatcher` skip opted-out players); `TargetAlertsSection` still carries the attribute and filters, so the architecture test (S1 `PrivacyCoverageTests`) covers it.

### 6.2 The hero

- Pill and lead: from the shared schedule and KvK inputs (rules in 4.2). "Before reset" uses the first `DailyReset` item of the schedule result.
- Greeting: local hour `H` = now in `MeContext.TimeZoneId`; `Morning` when `morning_from ≤ H < afternoon_from`, `Afternoon` when `afternoon_from ≤ H < evening_from`, else `Evening`. A bad zone falls back to `me.default_time_zone` (S1).

### 6.3 Briefing: sources and the ranking algorithm

```csharp
public enum BriefKind { Kvk, Lineup, Codes, Signup, Event, Target, Verify }

public sealed record BriefCandidate(
    string Key,                    // stable, e.g. "kvk:241:7:3", "lineup:evt:812", "codes", "signup:evt:815"
    BriefKind Kind,
    DateTimeOffset? DeadlineUtc,   // start, close, expiry or end; null = no deadline
    bool Live,                     // happening now
    bool Personal,                 // names something of mine (my slot, my codes, my waitlist place)
    string? ScheduleKey,           // S2 ScheduleItem.Key when it comes from one; used to de-duplicate
    KBriefCardVm Card);

public sealed record BriefingContext(MeContext Me, DateTimeOffset Now, ScheduleResult Schedule, KvkVm? Kvk,
    IReadOnlyList<MySignup> MySignups, GiftCardVm? Gift, IReadOnlyList<TargetAlert> Alerts);

public interface IBriefingSource                // one per kind; Q2 adds kinds by adding a source
{
    BriefKind Kind { get; }
    Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct);
}

public sealed record BriefingRules(
    IReadOnlyDictionary<BriefKind, double> Weight, IReadOnlyDictionary<BriefKind, double> HorizonHours,
    double LiveUrgency, double UrgencyBoost, double PersonalMultiplier, double MinScore,
    int MaxCards, int MaxPerKind, IReadOnlyList<BriefKind> KindOrder);

public static class BriefingRanker              // pure
{
    public static double? Score(BriefCandidate c, BriefingRules r, DateTimeOffset now);   // null = dropped
    public static IReadOnlyList<BriefCandidate> Rank(IEnumerable<BriefCandidate> all, BriefingRules r, DateTimeOffset now);
}
```

**Sources** (each gated; a Hidden key gives no candidates):

| Source | Gate | Emits | Deadline | Live | Personal |
|---|---|---|---|---|---|
| `KvkBriefingSource` | none (KvK pages are open); needs a matchup in the stored KvK copy | The live prep day; else the next prep day | live: day end; else day start | live day | no |
| `LineupBriefingSource` | `events.signups` | My sign-ups with a published slot (`MySignup.Slot`) whose event has not ended | event start (end while live) | started and not ended | yes |
| `CodesBriefingSource` | `giftcodes.list` | One card when the linked governor has unclaimed active codes and no claim run is active | soonest expiry among the unclaimed; null when none announced | no | yes |
| `SignupBriefingSource` | `events.signups` | Open sign-ups (`ScheduleItem.SignupOpen`) where `IEligibility(SignupsJoin)` allows me and I have no sign-up; plus my waitlisted sign-ups | sign-up close (event start when no close time) | no | waitlisted only |
| `EventBriefingSource` | `schedule.view` | Schedule items of kinds `ApiEvent`, `OwnerEvent`, `BearHunt` of my kingdom (and my alliance's owner events) | start (end while live) | live state | no |
| `TargetBriefingSource` | `intel.targets` and `insights.anomalies` | Unread alerts whose change has anomaly severity (S4 `Severity = 2`) | alert time + horizon | no | yes |
| `VerifyBriefingSource` | `account.verify` | One card when `me.Level == Linked` and the codes source found unclaimed codes | none | no | yes |

**De-duplication before ranking:** a schedule item with a `lineup` candidate gets no `signup` or `event` candidate; a schedule item with a `signup` candidate gets no `event` candidate; `KvkDay` and `DailyReset` items never become `event` candidates (the KvK source and the strip own them).

**Score** for candidate `c` at time `now`:

```
W = home.brief.weight.<kind>                         (0 turns the kind off)
H = home.brief.horizon_hours.<kind>
if c.Live:                 U = home.brief.live_urgency                       (default 2.5)
elif c.DeadlineUtc is null: U = 1
else:
    h = (c.DeadlineUtc − now) in hours
    if h < 0 or h > H: drop
    U = 1 + home.brief.urgency_boost × (1 − h / H)                           (default boost 1.0, so 1..2)
P = c.Personal ? home.brief.personal_multiplier : 1                          (default 1.25)
score = W × U × P ; drop when score < home.brief.min_score                   (default 20)
```

**Order and cut:** sort by score (high first), then deadline (soonest first, none last), then the position of the kind in `home.brief.kind_order`, then `Key` (ordinal). Walk the list and keep a card while fewer than `home.brief.max_cards` (4) are kept and fewer than `home.brief.max_per_kind` (2) of its kind are kept.

**Worked example** (the mockup at 19:47 UTC, defaults):

| Candidate | W | U | P | Score | Rank |
|---|---|---|---|---|---|
| KvK Research day, live | 90 | 2.5 | 1 | 225.0 | 1 |
| Lineup: Bear Hunt in 13 min (H 24) | 80 | 1 + (1 − 0.22/24) = 1.991 | 1.25 | 199.1 | 2 |
| Codes: 2 unclaimed, one expires in 2 h 40 m (H 72) | 70 | 1 + (1 − 2.67/72) = 1.963 | 1.25 | 171.8 | 3 |
| Sign-up: Swordland closes in 5 h (H 48) | 60 | 1 + (1 − 5/48) = 1.896 | 1 | 113.8 | 4 |
| Event: Swordland 21:30 | removed by de-duplication (sign-up card) | | | | |
| Event: Bear Hunt 20:00 | removed by de-duplication (lineup card) | | | | |

The same table is a unit test (exact scores to 0.1).

**Why these defaults:** a live KvK day outranks everything because the whole kingdom acts on it; a personal slot that starts soon comes next; codes are personal but rarely urgent unless they expire; sign-ups matter before they close; plain events rank below anything personal; an account step ranks last (25 × 1.25 = 31, above the floor of 20, so it shows only when there is room).

### 6.4 My player logic

- Tiles: Power = `MeContext.Governor.Power` (stored copy); 7-day delta and sparkline from `PlayerInsight.Series["power"]` (`Delta7`, `Spark`); percent = `Delta7 / (Latest − Delta7)`.
- 30 days: `Delta30 / (Latest − Delta30)`, null when either is null ("Not available"). The comparison line reads `PlayerInsight.Series["power"].Rel30` (S2 §6.2 `KingdomRelative`): `Label` Faster, Slower or Inline picks `Home.Me.Faster`/`.Slower`/`.Inline`; null gives `Home.Me.Plain`.
- Ring: from `PlayerInsight.Percentile` with S2's display rule (`top = max(1, ceil(100 − pct))`, "top" when `top ≤ insights.percentile_top_cutoff`, else "above"). The ring's value is `pct` (so a top-8% player shows a 92% fill).
- Verdicts: `PlayerInsight.Verdicts.Take(home.me.max_verdicts)`; already ordered by S2 priority.
- Advisor: if `advisor.use` is not Hidden and the saved JSON parses, `AdvisorPlan.Build(account, now, next)`; `next` comes from the stored events copy of my kingdom (no call). A parse failure is logged and shows the "Tell the Advisor..." line.

### 6.5 Alliance pulse logic

- Members: stored alliance copy `MemberCount`.
- Power 7d: `AllianceInsight.Series["power"].Delta7` over the value 7 days ago, as a percent.
- Median: the kingdom median alliance growth for 7 days, `AllianceInsight.Series["power"].Rel7.KingdomMedianPctWeek` (S2 §6.2); null leaves the tile out.
- Gainers: `AllianceHistoryVm.Rankings` row with `Days = 7`, `Gainers.Take(home.pulse.gainers)`, privacy-filtered.
- Quiet: `HistoryService.QuietMembersAsync` for `{kid}/{tag}`, the `Quiet` group total (today's `HomeFeedService.QuietRowsAsync` logic, moved here).
- Joined/left: count of `member_joined` / `member_left` events with `Day ≥ today − 7`.

### 6.6 Last visit (`IHomeVisits`)

```csharp
public interface IHomeVisits
{
    // Records this view and returns the previous visit's time (null on a first visit).
    Task<DateTimeOffset?> TouchAsync(long userId, DateTimeOffset now, CancellationToken ct = default);
}
```

One upsert, then one read:

```sql
INSERT INTO user_home_visit (user_id, last_utc, previous_utc) VALUES (@u, @now, NULL)
ON DUPLICATE KEY UPDATE
    previous_utc = IF(@now >= last_utc + INTERVAL @gap MINUTE, last_utc, previous_utc),
    last_utc     = @now;
SELECT previous_utc FROM user_home_visit WHERE user_id = @u;
```

MySQL applies the `UPDATE` assignments left to right, so `previous_utc` reads the old `last_utc`. With `@gap = home.visit.gap_minutes` (30): a view more than 30 minutes after the last one starts a new visit and moves the marker; views inside one visit (reloads, the KvK auto-reload, coming back from a card) keep it. The divider and the "new" count use the returned value. A failure is logged and the page shows no divider.

### 6.7 Gift card logic

`GiftCardSection` calls S7's `IGiftCardBuilder.BuildAsync(me, new GiftCardOptions(FormAction: "/home/claim", ReasonOverrides: { NotVerified: "Home.Gift.Reason.NotVerified" }))` (S7 §4.8), which runs `IEligibility(GiftCodesClaimAll)` and then S7's data-state checks in S7's order (registered, player paused, runs paused, nothing to claim, run active), the same builder `/gift-codes` uses for My panel. `POST /home/claim` is unchanged (S7 keeps it; its eligibility is S7's `HomeClaimService` on `IEligibility`). The old `ClaimCase` enum goes when S7-h lands; this spec does not keep a second rule.

### 6.8 Caching

- Per-user memo of `MyCommandVm` for `home.model_cache_seconds` (15), key `home:{userId}:{culture}:{generation}`. Skipped when any query flag is present or a claim run is active or just ended.
- A global `generation` integer, bumped by the handlers below, drops every memo at once; per-user entries are removed directly.
- Handlers (`Features/Home/HomeCacheHandlers.cs`, `IDomainEventHandler<T>`):

| Event (raiser) | Effect |
|---|---|
| `TargetAlertRaised` (S4) | remove that user's memo (S4 lists "Home feed cache" as a handler) |
| `GovernorLinked`, `GovernorUnlinked`, `GovernorVerified`, `GovernorVerificationRevoked` (S1) | remove that user's memo |
| `GiftCodeAutoClaimed` (S7) | remove that user's memo |
| `GiftCodePublished` (existing), `LineupPublished` (existing), `PlayerOptedOut` (S1), `KvkDayEnded` (S2), `EventRescheduled` (S2) | bump the generation |
| `SettingChanged` (S2) with a key starting `home.` | bump the generation |

- `POST /home/claim` and `POST /home/link` remove the caller's memo before redirecting.
- Home raises **no** domain events.

### 6.9 First run (`POST /home/link`)

Shared link logic moves out of `AccountController.Player` into `Features/Accounts/GovernorLinkFlow.cs`, used by both endpoints so they cannot drift:

```csharp
public enum LinkOutcome { Linked, LinkedUnchecked, NotFound, HeldByOther, Invalid }
public sealed class GovernorLinkFlow(GovernorLinkStore links, StoredResourceStore stored, IMightPulseClient api)
{
    public Task<LinkOutcome> LinkAsync(long userId, string governorId, CancellationToken ct);
}
```

1. `IdParsing.TryParseGovernorId` fails: `Invalid`.
2. `links.HolderOfAsync(gid)` is another user: `HeldByOther`.
3. A stored copy `player:governor:{gid}` exists: link without any call.
4. Else `api.GetPlayerAsync(gid, PlayerIncludes.Base)` (interactive, today's behaviour): `NotFound` ends there; any other failure links anyway (`LinkedUnchecked`, today's rule "the link is saved anyway").
5. `links.LinkAsync` (raises S1's `GovernorLinked`).

`HomeController.Link(string? q)`: `[HttpPost("/home/link")]`, `[Authorize(AuthenticationSchemes = AuthSchemes.User)]`, `[ValidateAntiForgeryToken]`, `[EnableRateLimiting(live-api)]` (it may call), `[Audit("home.link")]`, `[RequireFeature("me.dashboard")]`. Digits only: `GovernorLinkFlow`. Otherwise a name: `IUnifiedSearch` (S3) for players only, stored index, at most `home.first_run.name_matches`, opted-out players excluded by S3; the controller redirects to `/?link=pick&q=` and the GET renders the picker (search again, stored, cheap). A "This is me" press posts `q` = the governor ID. `home.first_run.enabled` off: the field is replaced by a link to `/account#acct-player`.

After linking, `MeContext` derives kingdom and alliance from the stored player copy (S1 §6.1 steps 3 and 5), so one field sets all three. A personal home kingdom choice, if any, is left alone; S1's "moved" notice covers a mismatch.

### 6.10 Background jobs

None new. Home's freshness comes from existing jobs: `HomeRefreshJob` (site home kingdom: kingdom, alliance, KvK, scores, events), `SnapshotJob` (linked governors daily, S1 "Me freshness"; home alliance; targets within S4's caps), S2's `InsightBaselineJob`, S4's change detection.

---

## 7. MightPulse usage and quota

**Per view: zero calls.** Every Home view runs inside `StoredOnly.Use()`; a section with no stored copy shows its "not collected" state.

| Consumer id | Endpoint | Parameters | How often | Est. calls/day | Switch |
|---|---|---|---|---|---|
| `home.page` | none (stored copies and SQL) | | every view | 0 (`Cost = Free`) | `me.dashboard` audience |
| `home.first-run-link` | `GET /players/{id}` | base include, interactive lane, no `max_age` | on a first-run submit whose ID has no stored copy | about 1 per new linking user; estimate `0.05 × daily users` (15 at 300 users); observed figure replaces it after 20 calls | `home.first_run.enabled` |

`home.first-run-link` also covers `POST /account/player`, which now runs through `GovernorLinkFlow` (the same call it makes today; it had no consumer). Both live in `Features/Home/HomeQuotaConsumers.cs`, `CostKind = "player"`. The stale fields `online`, `last_active_at`, `last_login` are not read anywhere in Home.

---

## 8. Admin settings

### 8.1 New catalog settings

All through S2's catalog (`SettingDef` list `HomeSettings` in `Features/Home/HomeSettings.cs`), group **Home**, edited on the group form embedded in Admin > Site > Home (the existing "Home feed and claim" section, renamed "Home") and on All settings. English and Arabic label and help for each.

| Key | Type (range) | Default | Meaning |
|---|---|---|---|
| `home.brief.enabled` | bool | on | Show the ranked action cards |
| `home.brief.max_cards` | int 1-8 | 4 | Most cards shown |
| `home.brief.max_per_kind` | int 1-4 | 2 | Most cards of one kind |
| `home.brief.min_score` | decimal 0-500 | 20 | Cards scoring below this are not shown |
| `home.brief.live_urgency` | decimal 1-5 | 2.5 | Urgency of something happening now |
| `home.brief.urgency_boost` | decimal 0-3 | 1.0 | Extra urgency as a deadline nears (urgency runs from 1 to 1 + boost) |
| `home.brief.personal_multiplier` | decimal 1-3 | 1.25 | Lift for cards about my own slot, codes or waitlist place |
| `home.brief.kind_order` | text list of `kvk,lineup,codes,signup,event,target,verify` | that order | Tie-break order |
| `home.brief.weight.kvk` | decimal 0-100 | 90 | Weight; 0 turns the kind off |
| `home.brief.weight.lineup` | decimal 0-100 | 80 | |
| `home.brief.weight.codes` | decimal 0-100 | 70 | |
| `home.brief.weight.signup` | decimal 0-100 | 60 | |
| `home.brief.weight.event` | decimal 0-100 | 50 | |
| `home.brief.weight.target` | decimal 0-100 | 35 | |
| `home.brief.weight.verify` | decimal 0-100 | 25 | |
| `home.brief.horizon_hours.kvk` | int 1-168 | 24 | A card shows only this far ahead of its deadline |
| `home.brief.horizon_hours.lineup` | int 1-168 | 24 | |
| `home.brief.horizon_hours.codes` | int 1-336 | 72 | |
| `home.brief.horizon_hours.signup` | int 1-336 | 48 | |
| `home.brief.horizon_hours.event` | int 1-72 | 6 | |
| `home.brief.horizon_hours.target` | int 1-168 | 24 | How long an anomaly alert stays a card |
| `home.brief.pill_next_hours` | int 0-72 | 12 | The hero pill names the next item this far ahead (0 = only live items) |
| `home.greeting.enabled` | bool | on | "Good evening, {name}." |
| `home.greeting.morning_from` | int 0-23 | 5 | Local hour |
| `home.greeting.afternoon_from` | int 0-23 | 12 | Must be after morning |
| `home.greeting.evening_from` | int 0-23 | 18 | Must be after afternoon (validated) |
| `home.me.max_verdicts` | int 0-3 | 2 | Verdict lines in My player |
| `home.me.show_ring` | bool | on | Percentile ring |
| `home.me.show_advisor` | bool | on | Advisor next step |
| `home.kvk.show_days_after` | int 0-14 | 2 | KvK now stays this many days after the last prep day |
| `home.alerts.max_rows` | int 1-20 | 6 | Alert rows on Home |
| `home.alerts.window_days` | int 1-30 | 7 | Alerts older than this are not shown on Home |
| `home.visit.gap_minutes` | int 5-1440 | 30 | Quiet time that starts a new visit |
| `home.pulse.enabled` | bool | on | Alliance pulse |
| `home.pulse.gainers` | int 0-5 | 3 | Top gainers rows |
| `home.push_prompt.enabled` | bool | on | "Get alerts on this phone" |
| `home.push_prompt.snooze_days` | int 1-90 | 14 | "Not now" hides it this long on that browser |
| `home.first_run.enabled` | bool | on | One-field first run (off: link to Account) |
| `home.first_run.name_matches` | int 1-10 | 5 | Choices shown for a typed name |
| `home.signed_out.enabled` | bool | on | Kingdom briefing for signed-out visitors (off: Welcome) |
| `home.model_cache_seconds` | int 0-120 | 15 | Per-user page memo (0 = off) |

### 8.2 Existing keys used, changed or retired

| Key | Store | Use here |
|---|---|---|
| `home.alliance_member_cap` (S2 sweep) | catalog | Members tile tooltip "of {cap}" |
| `home.upcoming_events_shown` (S2 sweep) | catalog | Signed-out "Coming up" rows |
| `home.war_room.mode_order`, `home.war_room.tile_order`, `home.war_room.kvk_soon_hours` (S2 sweep) | catalog | **Retired** in S9-c with the War Room, by S2's retired-key rule (S2 §6.4 "Retired keys"): S9-c sets `Retired = true` on the three `SettingDef`s (it does not delete them, so `ResetAsync` still finds them); they disappear from All settings and the Home group form; S2's startup sweep `RetiredSettingsSweep` deletes any stored override row; the entries are removed from the catalog one release later. No Home-specific startup step and no migration number. |
| `kvk.live_refresh_seconds` (S2/S5) | catalog | Home auto-reload while a prep day is live |
| `giftcodes.expiry_soon_hours` (S7) | catalog | "Soon" badge on the gift card |
| `insights.percentile_top_cutoff`, `insights.max_verdicts` (S2) | catalog | Ring wording; verdicts are capped by both |
| `me.stale_hours`, `me.default_time_zone` (S1) | catalog | My player age warning; greeting fallback zone |
| `ui.age.*` (S2) | catalog | "18 min ago" labels |
| `HomeClaimMaxCodes`, `ClaimPollSeconds`, `ClaimResultShownMinutes` | legacy `SiteSettings` | Gift card (unchanged, S7 reads them too) |
| `HomeFeedItems`, `HomeFeedWatchScan`, `HomeFeedMinChangePercent`, `HomeFeedCacheMinutes` | legacy `SiteSettings` | Signed-out "Kingdom watch" (Featured) only |
| `HomeKingdomId`, `HomeAllianceTag`, `HomeDataRefreshMinutes`, `HomeScoresRefreshMinutes`, `HomeScoresIdleMinutes` | legacy `SiteSettings` | Unchanged; the refresh job behind the stored data |

### 8.3 Admin pages

No new admin page. Admin > Site > **Home** (the existing section under S8's K2 menu) shows: the catalog group form for `home.*`; a read-only **"Card preview"** panel that runs the ranker for the signed-in owner and lists every candidate with W, U, P, score and whether it was kept, so the owner can see the effect of a weight before leaving the page; and the existing legacy Home feed and claim fields.

---

## 9. Access and privacy

| Feature key | Default | Effect on Home |
|---|---|---|
| `me.dashboard` (S1 table; owner S3; the `FeatureCatalog` row is added by whichever of S3-a or S9-a lands first, as S3 §9 also says) | `signed-in` | Command and FirstRun modes. Hidden: everyone gets KingdomBriefing. `NeedsVerification`/`NeedsRole`/`NeedsPlan`: KingdomBriefing plus S1's gate notice. Not previewable. |
| `insights.verdicts`, `insights.percentiles`, `insights.anomalies` (S2) | as S2 | Verdict lines; the ring; the `target` card kind |
| `advisor.use` (S1) | `signed-in` | Advisor next step |
| `intel.targets` (S4) | `signed-in` | Alerts section and the `target` card |
| `history.watchlist` (existing, S4 Featured) | as today | Signed-out Kingdom watch |
| `history.view`, `history.quiet`, `history.changes` | as today / S4 | Alliance pulse; its quiet chip; its joined/left chips |
| `giftcodes.list`, `giftcodes.redeem` | as today | Gift card; claim button |
| `events.signups`, `schedule.view` (S1/S7) | as listed | `lineup`, `signup`, `event` cards; Coming up |
| `account.verify` (S8) | `signed-in` | `verify` card |
| `notifications.push` (S6) | `signed-in` | Push prompt |
| `events.calendar` | as today | The S7 header strip (shell), not Home itself |

- **Opt-out (M3):** the linked governor's own opt-out shows the opted-out banner (4.3) and nothing about that player. Every list of other players (gainers, Kingdom watch, alerts, name matches) drops opted-out players: `[ListsPlayers(PrivacySurface.Feed)]` plus `IPlayerPrivacy.FilterAsync`, S3's search guard for name matches, S4's filters for alerts.
- **Sensitive data (M4):** Home shows no shield, burn or location data anywhere, so it takes no `ISensitiveData` grant.
- **Personal data:** greeting name, slot, codes, targets and the visit marker are the user's own; responses are `private, no-store`; the per-user memo is in process memory only and keyed by user id.
- **Preview:** Home is not previewable (H8). Shared links point at entity pages, which S1/S4/S5 preview.
- **Rate limits:** `GET /` uses the global limiter (S1 per-user keys). `POST /home/link` and `POST /home/claim` stay on `live-api`.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down | No effect on the view (stored only). Ages grow; S1 `DataStale` and S5's "(scores as of ...)" mark old data. First run links anyway with "we will read it tonight". |
| No stored copy for my kingdom (not the site home) | KvK now shows "not collected" with the link to the matchup (H7). Briefing has no `kvk` card. Schedule cards still come from owner events and stored API events (S2 sources). |
| Alliance not snapshotted | Pulse shows "We do not collect [TAG] daily yet" with Track (S4 adds it to the nightly refresh within its caps). |
| A section throws | That section shows `Home.Section.Failed`; the log names the section; other sections render. |
| Schedule partial (`ScheduleResult.Partial`) | Cards from the sources that answered; no error text (the strip and the schedule page say it). |
| Thin or missing history (`Thin`, `NoData`) | Thin: one "Not enough history yet" line; NoData: verdicts and ring hidden, tiles from the stored copy. |
| Rename | Names come from the latest stored copy; alert rows use S4's rename sentence ("Renamed from {old} to {new}"). |
| Transfer of my governor | S1 `MovedSinceChosen` notice (4.12). Kingdom-based sections follow `MeContext.Kingdom.Kid` (the personal choice wins until the user follows). |
| I left my alliance | `MeContext.Alliance` empty after the next copy: pulse hidden, the "[TAG] R4" chip gone. |
| Linked governor opted out | Banner; no tiles, ring or verdicts; the gift card still works for the account (S7 rule). |
| Bye, no season, scores not published | KvK now states per 4.4; no `kvk` card. |
| Two prep days "live" at once (bad data) | S5 takes the first; the KvK source does the same. |
| Clock and time zones | `TimeProvider` everywhere; greeting and "your time" use `MeContext.TimeZoneId`; every time shows UTC too; DST from the OS zone database. |
| A deadline passes while the page is open | The countdown text reaches "now"; the next reload re-ranks. No client-side re-ranking. |
| Very many alerts | 6 rows, then "See all {n} in My targets". S4's per-user daily ceiling already stops floods. |
| Many tabs or a reload loop | The visit gap keeps the divider stable; the memo absorbs reloads within 15 s. |
| Claim run active | Memo skipped; the card shows progress; the page polls (today's behaviour). |
| Owner with no linked governor | FirstRun like anyone; with no site home kingdom, NotConfigured. |
| Settings out of range | Catalog validation refuses the save; greeting hours must increase (custom validator). |
| Fewer candidates than `max_cards` | Fewer cards; the lead counts what is shown. |
| Arabic | All sections mirror (logical properties); numbers, tags and codes are `dir="ltr"` islands; card caps and tracking are off for `:lang(ar)`. |
| No JavaScript | Everything renders; countdowns show server text; the push prompt shows without "Not now"; the claim run reloads by meta refresh (today). |

---

## 11. Acceptance checks and test plan

### Acceptance (testable)

1. `GET /` in each mode (Command, FirstRun, KingdomBriefing, Welcome, NotConfigured) makes zero calls on a fake `IMightPulseClient` that fails the test on any call, with empty and with full stores.
2. With the mockup's data at 19:47 UTC and default settings, the four cards are KvK, Bear Hunt lineup, Gift codes, Sign-ups in that order, with scores 225.0, 199.1, 171.8 and 113.8.
3. Setting `home.brief.weight.codes` to 0 removes the codes card; `home.brief.max_cards` 2 shows two cards; both apply within the memo time without a restart.
4. A schedule item with my lineup gives one `lineup` card and no `signup` or `event` card for the same item.
5. The lead reads "4 things need you before reset." when four cards have deadlines before the next reset, and "All clear for now." with no cards.
6. My player shows Power, "In alliance #7 of 98 in [NVA]", 30 days, the ring "8% top in K241" (accessible name "Top 8% of Kingdom 241 by power"), at most 2 verdict lines and the Advisor line; with `insights.percentiles` Hidden there is no ring.
7. A user with no saved Advisor account sees "Tell the Advisor your Town Center level to get your next upgrade."
8. KvK now shows S5's sentence word for word for the same stored scores as `/kvk/{kid}`.
9. Alerts: with three alerts after the previous visit and one before, the header says "3 new" and the divider sits under the third row; a reload within 30 minutes keeps it; a view 31 minutes later moves it.
10. A user tracking no one sees the empty state with "Find a player".
11. The Home gift card and `/gift-codes` give the same allowed/denied answer and the same first reason for: signed out, not linked, linked not verified, verified not registered, paused, nothing to claim, run active. Linked not verified reads "Verify your player to claim all codes at once."
12. Alliance pulse shows members, the 7-day percent, the kingdom median (when S2 supplies it), up to 3 gainers without opted-out players, and quiet/joined/left chips linking to the alliance tabs.
13. The push prompt is absent when the user has a push device, when `notifications.push` is Hidden, or when the push channel is off.
14. First run: an ID with a stored copy links with zero calls; an unknown ID shows "We could not find player {id}..."; an ID held by another account shows the claim link; a name never links without "This is me".
15. Signed out, wall off, site home kingdom set: "Kingdom 241 today" with up to 2 verdict lines and the "Make this yours" notice. Wall on: `/signin`.
16. An opted-out player never appears in gainers, Kingdom watch, alert rows or name matches.
17. The War Room, kingdom fold, alliance tool tiles, find-a-player box and their CSS rules are gone; `/home/claim` still works.
18. Arabic: the page mirrors; the RTL screenshot test passes; numbers stay left to right.
19. Every control is at least 44 px tall; every card is one link with a readable name; no information is colour-only (tone bars come with words and icons).
20. Command mode issues at most 30 SQL round trips on a warm cache.

### Test plan

- **Unit:** `BriefingRanker` (the worked example; each rule: live, no deadline, beyond horizon, past deadline, minimum score, per-kind cap, tie-breaks); each `IBriefingSource` with fakes, including de-duplication; greeting hours and zone fallback; ring mapping (top, above, outside, null); the 30-day percent; the visit-gap rule (a pure function that mirrors the SQL); the mode matrix (visitor type x `me.dashboard` gate x linked x site home); catalog entries in range with labels in both languages.
- **Integration (test schema `kingshot_test`, as the project runs tests):** `user_home_visit` upsert semantics, including the left-to-right assignment; `GovernorLinkFlow` paths against a fake client; `MyCommandService` with seeded stores in every mode; the `StoredOnly` guard (any client call fails the test); a query-count test in the style of `History/HomeFeedQueryCountTests.cs`; S1's privacy coverage test picks up the new `[ListsPlayers]` classes; cache handlers drop the right memos.
- **Page tests:** `HomePageTests` rewritten for the new sections, every `SectionState` and every mode; `HomeClaimTests` and `HomeClaimRunTests` kept and pointed at the new card markup.
- **Journeys (Playwright):** sign in, first run with an ID, land on My Command; desktop and 390 px phone screenshots compared with the mockup; Arabic RTL screenshot; Claim all from the Home card with a stub redeemer; signed-out kingdom briefing (wall off); "Not now" on the push prompt holds for the snooze; the divider after a simulated second visit (clock moved).
- **Deleted tests:** `WarRoomTests.cs`; the War Room and fold parts of `HomeServiceTests.cs`; the gift and quiet parts of `HomeFeedTests.cs`; the fold assertions of `PublicHomeJourney`.

---

## 12. Delivery

One PR per feature, stacked. Sizes: S (under a day), M (one to two days), L (three days or more). The owner merges; merging deploys.

| PR | What | Size | Depends on | Migration | Tier |
|---|---|---|---|---|---|
| **S9-a** Home frame, My player, gift card, first run, signed-out briefing | `IMyCommand`/`MyCommandService` with modes, sections, `StoredOnly` and the memo; `K/_Ring`, `K/_BriefCard`, `25-icon-tile.css`, `38-brief.css`, `39-ring.css` and `/admin/style` entries; `_MyPlayer` (with the Advisor step); `_GiftCard` on S7's model; `_FirstRun`, `POST /home/link` and `GovernorLinkFlow` (Account uses it too); `_KingdomBriefing`, Welcome, NotConfigured; consumers `home.page` and `home.first-run-link`; `HomeSettings` (all keys except brief, alerts, pulse, push); `me.dashboard` catalog row if missing; find-a-player box removed. The War Room is still drawn. | L | S1-2, S1-3, S1-4, S2-1, S2-3, S2-6, S3-a, S3-c, S7-h, DC-5, DC-6 | none | Essential |
| **S9-b** Briefing cards and ranking | Seven `IBriefingSource`s, `BriefingRanker`, hero pill, greeting and lead, `home.brief.*` settings, the admin "Card preview" panel | M | S9-a, S2-4, S5-b, S7-d (S7-e for the waitlist branch, off until then), S4-k for the `target` source (returns nothing until then) | none | Essential |
| **S9-c** KvK now and War Room removal | `_KvkNow`; delete `WarRoom.cs`, `_WarRoom`, `_WarRoomKvk`, `_AllianceTools`, `_KingdomFold`, `_KingdomBody`, `UpcomingEvents`, `EventItemVm` and the old `HomeService`; retire `home.war_room.*`; `60-home.css` clean-up; tests deleted or rewritten | S | S9-b, S5-b, S7-b (the strip carries the reset countdown) | none | Essential |
| **S9-d** Alerts from my targets and last visit | `_TargetAlerts`, `37-feed.css` (or only `.k-feed__since` if S4 added the file), `IHomeVisits`, `user_home_visit`, privacy store descriptor, cache handler for `TargetAlertRaised`; `HomeFeedService` reduced to Featured rows | M | S9-a, S4-h, S4-k, S8-e (privacy catalog) | `0089_user_home_visit` | Essential |
| **S9-e** Alliance pulse | `_AlliancePulse`, `home.pulse.*`; quiet logic moved out of `HomeFeedService` | S | S9-a, S2-3, S4-a, S4-e | none | Can slip (the Alliance tab carries the same facts) |
| **S9-f** Push prompt | `_PushPrompt`, page module `home-push-prompt.js`, `home.push_prompt.*`; S6's device count method if missing | S | S9-a, S6-2, S6-4 | none | Can slip (S6's Notifications page remains the way in) |

Order: a, then b, then c; d may run beside b or c once a is merged; e and f run in parallel after a. Batch I starts once S4-k, S5-b and S7-h are merged.

---

## 13. Owner check

None. Decisions the owner may veto without changing the design: Home behind the sign-in wall stays the sign-in page (H8); members from kingdoms other than the site home kingdom get no new background refresh (H7); a typed name always needs a "This is me" confirmation (H6).

---

## Interfaces this spec expects from siblings

All seven were added to the owning specs at the index pass of 2026-12-06: S2 §5.3 and §6.2 (`SeriesInsight.Rel7`/`Rel30`, `KingdomRelative.KingdomMedianPctWeek`, `RelLabel`), S4 §4.1 and §6.3 (`Intel/_ChangeRow`, `TargetAlert`), S6 §6.8 (`PushSubscriptionStore.CountForUserAsync`), S7 §4.7, §4.8 and §6.3 (`ActionVm.ReasonOverrides`, `IGiftCardBuilder`, `MySlot`), S5 §6.1 (verdict under `StoredOnly`), S3 §9 (`me.dashboard` row). The "If missing" column is kept for the build order only.

| # | From | Expected | Why | If missing |
|---|---|---|---|---|
| 1 | S2 (S2-3) | The kingdom median comparison for players and alliances on `SeriesInsight`: `double? KingdomMedianPctWeek` and the relative label (Faster, Slower, Inline; S2 §5.3 rule), for 7 and 30 days. S2 already reads `insight_baselines.median_growth_pct` for alliances; this exposes it and adds the `player` row. | My player "30 days" line; Alliance pulse "K{kid} median" tile | The 30-day line reads "in the last 30 days" and the median tile is left out |
| 2 | S4 (S4-k) | `TargetAlert` carries `Id`, `TargetId`, `CreatedUtc`, `ReadUtc`, `EntityKind`, `Key`, `Title` and the `ChangeEventVm` it is about (null for kingdom power moves, which carry `Pct`, `Delta`, `Kid`), and the row sentence is a partial Home can call (`Intel/_ChangeRow`, one row of `Intel/_ChangeFeed`) | Alert rows read the same as Intel | Home renders the `Change.*` keys itself from the same fields |
| 3 | S6 (S6-4) | `PushSubscriptionStore.CountForUserAsync(userId)` or an equivalent | The push prompt shows only to users with no device | S9-f adds the one-line method to S6's store |
| 4 | S7 (S7-h) | `K/_ActionWithReason` takes the reason-override map (S7 §4.7), and the gift card model can be built outside `/gift-codes` | The card says the same as the page | none: required |
| 5 | S7 (S7-d) | `ISignupsQuery.MineAsync` returns `MySignup.Slot` with team and row labels | `lineup` card text | The `lineup` source returns nothing until then |
| 6 | S5 (S5-b) | `KvkVm.Verdict` filled when `KvkService.GetAsync` runs under `StoredOnly` | KvK now and the `kvk` card | none: required |
| 7 | S3 | The Home tab row (`home`, `/`, no gate) unchanged; `me.dashboard` added by whichever of S3 or S9-a lands first | Gate of the personal page | S9-a adds it |
