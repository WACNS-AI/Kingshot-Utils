# Q1 S7: Schedule pages, gift codes on one page, sign-ups (2026-12-06)

- **Date:** 2026-12-06
- **Status:** Draft for review
- **Roadmap IDs:** C1 (Now/Today/Week), C5 (header strip), C10 (API event to event type: the user-facing half), F1 (one gift-code page), F2 (inline reasons), F4 (receipts UI), D1 (one-tap sign-up), D2 (waitlist), D3 (my sign-ups), D10 (officer-only views).
- **Overhaul plan sections:** §4.9 (Schedule), §4.10 (Sign-ups, first half), §4.11 (privacy bullet only), §4.12 (Gift codes, first half), §3 F3 (consumer side), §6 (Events values).
- **Depends on:**
  - `2026-12-06-q1-s1-me-and-access-design.md`: `IMeAccessor`/`MeContext`/`MePrefill`, `IEligibility` (must be merged before the PRs marked "S1" in section 12), `EligibilityActions`, feature keys `schedule.view`, `schedule.personal`, `alliance.officer-views`, `signups.manage`, `IPlayerPrivacy`, `[Previewable]`, `Eligibility.Reason.*` resources, `_VerificationLadder`.
  - `2026-12-06-q1-s2-schedule-insights-quota-settings-design.md`: `IScheduleService`, `ScheduleItem`, `ScheduleQuery`, schedule mappings and `ScheduleMappingJob`, `EventRescheduled`, `ISettings`/`SettingsCatalog`, quota planner `IQuotaConsumer`.
  - `2026-12-06-q1-s3-navigation-search-changelog-design.md`: nav rows, `LegacyRedirectMiddleware`, `K/_KingdomPicker`, sub-nav strip, shell model.
  - `2026-12-06-q1-s6-reach-notifications-design.md`: `IReminderService` and `POST /notifications/reminders` (Remind me), `GET /calendar/item.ics?key=` (Add to calendar), `K/_CopyForChat` and `IChatShareSource`, and the handlers for the domain events raised here (`NotifyOnSignupPromoted`, `NotifyOnSignupWaitlisted`, `NotifyOnGiftCodeAutoClaimed`, `NotifyOnEventRescheduled`).
  - `2026-12-06-q1-s5-kvk-design.md`: only the optional officer panel for prep zero-pointers (B3, Q2) through `IOfficerPanel` (section 6.7).

Stay inside scope: S2 owns the schedule data model, the mapping tables, the mapping job and the admin mapping page. S6 owns delivery (push, Discord, `.ics`). S7 owns the pages, the sign-up service changes and the gift-code page.

---

## 1. Goal and success checks

When this ships, a member can:

1. Open `/schedule` and see what is live now, what is left today and the next 7 days, from the game's calendar, the alliance's own events, Bear Hunts and KvK days, in their own time with UTC beside it (C1).
2. See the daily reset countdown and today's events in a strip under the header on every page (C5).
3. Open the sign-up page of an event that was created from the game's calendar with no manual work by the owner (C10).
4. Tap one button, "I'm in", to sign up, with hours, troop type and tier prefilled from last time (D1). Pick availability from presets and a local-time grid.
5. Join a waitlist when an event is full, and be promoted automatically when a place frees up (D2).
6. See all their sign-ups on one page, on any phone, after signing in (D3).
7. Open one gift-code page that shows, for every code, what happened for their player, when it expires, and buttons to claim all or copy all, with the reason shown when a button is off (F1, F2).
8. See "claimed for you" receipts for codes redeemed automatically (F4).

Officers (verified R4 or R5 of the home alliance) get the unreliable, promotion and zero-pointer lists on a page only they can open (D10). The public Bear Hunt page stops naming those players.

Success checks (details in section 11): one gift-code page, no `/gift-codes/me` page; no Events hub; the sign-up page makes no MightPulse call for a linked member; no sign-up is lost when full; the public pages show no "unreliable" or "promotion" list.

---

## 2. Current state (what is wrong)

| Area | Where | What it does | Problem |
|---|---|---|---|
| Events hub | `Features/Events/Controllers/EventsController.cs`, `Views/Events/Hub.cshtml`, `Index.cshtml`, `_CategoryTable.cshtml`, `_KingdomGo.cshtml`, `EventsService.cs` | Tile page, plus `/events/{kid}` lists API events by category with a live call per view | Two lists that never merge; hub is a dead-end page; live API call on every view |
| Game calendar | `Features/Events/GameCalendarService.cs`, `Views/Shared/Components/GameCalendar/Default.cshtml` | Owner events and repeat rules only; `MaxItems = 30`, clamp 1 to 60 days | No API events, hunts or KvK days (S2 rewrites the service onto `IScheduleService`) |
| Header | `Views/Shared/_Layout.cshtml:122` | UTC clock and optional local clock | No reset, no "today" |
| Sign-up page | `Features/Events/Controllers/SignupsController.cs`, `Views/Signups/Event.cshtml` | Governor ID typed every time; 24 UTC checkboxes with a small local hint (`wwwroot/js/features/signups.js`) | Slow on a phone; linked users retype; hour grid is UTC-first |
| Sign-up service | `Features/Events/SignupService.cs` | Looks the player up through MightPulse on every sign-up; `Full` is a dead end; edit rights are a cookie `ks_su_{code}` with path `/sign-ups/{code}` | No waitlist; a cleared cookie loses the entry; no list across events; one API call per sign-up |
| Sign-up table | `Data/Migrations/0024_event_signups.sql` | `event_signups` has no user, no state | Cannot bind to an account or hold a waitlist |
| Gift codes | `Features/GiftCodes/Controllers/GiftCodesController.cs`, `Views/GiftCodes/Index.cshtml` and `Me.cshtml` | Public list (codes, expiry) and a separate `/gift-codes/me` page with status per code | Two pages; status is not on the list; no copy all; "Claim all" lives only on Home (`Features/Home/HomeClaimService.cs`); disabled states give no reason; verification rule is duplicated (`GiftCodePlayers.MayRegister`, `HomeClaimService.EligibilityAsync`) |
| Auto-redeem result | `Features/GiftCodes/Redeem/GiftRedeemService.cs`, table `gift_code_redemptions` | Rows hold a status and `updated_utc` | No way to tell a queued auto-claim from a button press; no event raised; nothing to show as a receipt |
| Bear Hunt lists | `Features/BearHunt/BearHuntStats.cs`, `Views/BearHunt/Index.cshtml` | "Unreliable" and "Promotion candidates" tables on the public page | Names players publicly; no zero-pointer list; no role check |
| Hardcoded | `GameCalendarService.MaxItems` 30, `SignupsController` 60-day horizon and `+30 days` cookie life, 24-cell grid in the view | | Overhaul §6 |

Not changed here: lineup building (Q2 D4/D5), attendance store (Q2 D7), Bear Hunt OCR (Q3).

---

## 3. Design overview

Nine PRs (section 12), three groups:

- **Schedule:** page (C1), header strip (C5), event-type surfacing (C10).
- **Sign-ups:** one-tap and grid (D1), waitlist (D2), my sign-ups (D3), officer views (D10).
- **Gift codes:** one page (F1, F2), receipts (F4).

Vocabulary decisions:

| Term | Meaning |
|---|---|
| **Game day** | From one daily reset to the next. The reset time is the existing setting `GameDailyResetUtc`. |
| **Row** | One `ScheduleItem` on a page. |
| **In / Waitlist** | The two states of an `event_signups` row. Only `in` counts toward the cap and appears in lineups. |
| **Quick join** | The one-tap flow. The server reads the governor from `MeContext`, never from the form. |
| **Receipt** | A successful redemption made by the auto-redeem queue for the visitor's player. |

---

## 4. User-facing design

### 4.1 Schedule page `/schedule`

Route: `GET /schedule?kingdom={kid}&view={now|today|week}&kinds={list}&mine=1`. Controller `Features/Schedule/Controllers/ScheduleController.cs` (the folder S2 creates). Default `kingdom` is `MeContext.Kingdom.Kid`; a kingdom other than home goes through the existing `BrowseOtherGate`. Default `view` is the setting `schedule.page.default_view` (now). S3 already redirects `/events`, `/events/go?kid=` and `/events/{kid}` here; S7 deletes the old actions, views and `EventsService` in the same PR.

Access: feature key `schedule.view` (S1, default everyone). Personal actions need `schedule.personal` (signed in). A migration copies the current audience of `events.calendar` into `schedule.view` so nothing opens by accident. `events.calendar` stays and now means "the header strip and the Home calendar card".

**Page frame (desktop, reading width 960 px):**

1. Page header "Schedule", lede "What is on in the game, and when." Right side: kingdom chip (`K/_KingdomPicker`, S3).
2. View switch: three tabs `Now`, `Today`, `This week` (`K/_Tabs`, server-rendered, each a link so it works without scripts).
3. Filter chips: `All`, `KvK`, `Bear`, `Alliance`, `Kingdom events`, `Mine`. Order and the shown set come from `schedule.page.kind_chips`. Mapping to S2 kinds:

| Chip | Rows shown |
|---|---|
| KvK | `ScheduleKind.KvkDay` |
| Bear | `BearHunt`, and owner events whose item has `HuntId` |
| Alliance | `OwnerEvent` without `HuntId` |
| Kingdom events | `ApiEvent` (and merged items that came from it) |
| Mine | items whose `EventId` is in my sign-ups (`ISignupsQuery.MyEventIdsAsync`) or whose `Aid` is my alliance |

   "Mine" is computed by S7 (it also includes my alliance's items, which `ScheduleQuery.GovernorId` does not cover), so S7 leaves `ScheduleQuery.GovernorId` (S2, `string?`) null.
4. Freshness line (`K/_DataStatus`): "Game calendar updated 40 minutes ago."
5. The list (below). Then, for the owner only, the hint "3 game events have no event type. Map them" linking to `/admin/schedule-mapping` (`schedule.page.show_mapping_hint`).

**Views:**

| View | Content |
|---|---|
| Now | "Live now" (all `Live` items). "Next up": the next `schedule.page.now_next_count` (5) items starting within `schedule.page.now_horizon_hours` (24). "Closing soon": sign-ups whose deadline is within `schedule.page.closing_soon_minutes` (120). |
| Today | Current game day (`schedule.page.today_mode` = `game_day`, or `local_day`): last reset to next reset. Upcoming and live first; ended items under a closed fold "Earlier today (N)". |
| This week | `schedule.page.week_days` (7) days from today, grouped under day headings in the viewer's zone, sticky on desktop; on phones each day is a fold, today open. |

Day boundaries use `MeContext.TimeZoneId` (signed in) or UTC (signed out), with `TimeZoneInfo`. All instants are also written as `<time data-local="both">` so the browser shows the visitor's own zone even when the server used UTC.

**Row anatomy (min height 72 px phone, 64 px desktop):**

```
[ 20:00 ]  Bear Hunt            [Bear] [From the game calendar]      [ Sign up ]
[ 17:00Z]  starts in 2h 10m  ·  18 in · 2 waiting                    [ Remind me ] [ Calendar ]
```

- Time block: local time big, UTC small below (hidden when `schedule.page.show_utc` is off).
- Title (already localized by S2), kind badge, provenance badge "From the game calendar" when `AlsoFrom` has `ApiEvent`.
- State: `Live` shows an accent dot (`--k-accent`, the v2 Night theme's violet-to-cyan accent; v2 has no gold) and "ends in 41m"; `Upcoming` shows a countdown (existing `countdown.js` via `K/_Countdown`); `Cancelled` is struck through with "Cancelled".
- Sign-up button state, from `ISignupsQuery.SummariesAsync`:

| State | Button | Text |
|---|---|---|
| Open, not joined | primary | Sign up |
| Joined | success tone, links to the event page | You're in |
| On waitlist | info tone | Waitlist #3 |
| Full, waitlist allowed | primary | Join waitlist |
| Full, no waitlist | disabled | Full |
| Deadline passed | disabled | Closed |
| No sign-up for the item | none | |

- "Remind me": S6's reminder button flow. The button posts `{itemKey, leadMinutes}` to S6's `POST /notifications/reminders`, which calls `IReminderService.SetAsync(userId, itemKey, leadMinutes)` (lead from `notify.reminder.lead_choices`); "Reminder on" opens the same menu with "Turn off" (`IReminderService.ClearAsync`). The row state comes from `IReminderService.GetAsync` (one call per page for the shown keys). Signed out: the button links to sign-in. Needs `schedule.personal`.
- "Calendar": link to S6's `GET /calendar/item.ics?key={ScheduleItem.Key}` (S6 §4.5, C2).
- "Copy for chat": S6's `K/_CopyForChat` with `ChatShareRef("schedule-item", Key)` (and `schedule-day` on the day heading). The gift-code page puts `ChatShareRef("giftcodes", "active")` next to Copy all, and the lineup page `ChatShareRef("lineup", code)`. The sources are S6's (S6 §4.6).
- Phones: the row shows the primary sign-up button only. The other actions sit in a "More" button that opens `K/_Sheet`.

**States:**

| State | What the visitor sees |
|---|---|
| Loading | Server-rendered. The soft refresh swaps a fragment and shows `K/_Skeleton` rows for under a second. |
| Empty | "Nothing is scheduled in this window. Try This week." (Week empty: "Nothing is scheduled for the next 7 days.") |
| Kingdom has no stored game calendar | Banner "We do not have the game calendar for kingdom {0} yet." The alliance events, hunts and KvK days still show. Button "Load it now" (section 7), if allowed. |
| Game calendar stale (older than `schedule.page.stale_warn_hours`, 12) | Warn notice "The game calendar was last updated {0} ago. Times may have moved." |
| Error reading a source | The other sources still render; a small notice "Some events could not be loaded." and the error goes to the log. The page never fails because one source did. |
| Signed out | Full read-only view. "Remind me" and sign-up buttons lead to sign-in with `returnUrl`. "Mine" chip is hidden. |
| No access | S1 gate page (`NeedsSignIn` etc.). |
| Preview audience | Not previewable: `schedule.view` is `everyone` or a normal gate. |

Soft refresh: the Now and Today views re-fetch their list fragment (`GET /schedule/fragment?...`) every `schedule.page.refresh_seconds` (60; 0 turns it off), using the existing `ks:swapped` convention.

English text:

| Key | English |
|---|---|
| `Schedule.Title` | Schedule |
| `Schedule.Lede` | What is on in the game, and when. |
| `Schedule.View.Now` / `.Today` / `.Week` | Now / Today / This week |
| `Schedule.Chip.All` / `.Kvk` / `.Bear` / `.Alliance` / `.Kingdom` / `.Mine` | All / KvK / Bear / Alliance / Kingdom events / Mine |
| `Schedule.Live` | Live now |
| `Schedule.Next` | Next up |
| `Schedule.Closing` | Closing soon |
| `Schedule.Earlier` | Earlier today ({0}) |
| `Schedule.Empty.Window` | Nothing is scheduled in this window. Try This week. |
| `Schedule.Empty.Week` | Nothing is scheduled for the next 7 days. |
| `Schedule.FromGame` | From the game calendar |
| `Schedule.NoKingdomData` | We do not have the game calendar for kingdom {0} yet. |
| `Schedule.Fetch` | Load it now |
| `Schedule.Stale` | The game calendar was last updated {0} ago. Times may have moved. |
| `Schedule.PartialError` | Some events could not be loaded. |
| `Schedule.Unmapped` | {0} game events have no event type. Map them |
| `Schedule.Moved` | Moved from {0} to {1} |
| `Schedule.Signup.Open` / `.Joined` / `.Waitlist` / `.JoinWaitlist` / `.Full` / `.Closed` | Sign up / You're in / Waitlist #{0} / Join waitlist / Full / Closed |
| `Schedule.Remind` / `.Reminded` | Remind me / Reminder on |
| `Schedule.Calendar` | Add to calendar |

### 4.2 Header strip (C5)

A slim strip directly under the header, in `_Layout.cshtml`, fed by a `DayStrip` field on the shell model (S3's `ShellModelFactory`).

```
Reset in 04:12:33 (00:00 UTC)  |  Today:  ● Bear Hunt 20:00   Clash 21:30   +2 more   [x]
```

- Height 36 px desktop, 32 px phone, text 12 to 13 px. Phone: one line, the chips scroll sideways; the reset block always comes first.
- Reset countdown rolls over every 24 hours with the existing `K/_Countdown` (period 86400 s).
- Chips: up to `strip.max_items` (3) live or upcoming items of the current game day, kinds from `strip.include_kinds`. A live item has an accent dot (`--k-accent`, as in 4.1). "+N more" and every chip link to `/schedule?view=today`.
- No items: "No events today". No game calendar data: only the reset block shows. Nothing is ever an error state in the strip.
- Hidden on `strip.hide_paths` (`/schedule`, `/admin`, `/signin`), and when `strip.enabled` is off, and when the visitor cannot use `events.calendar`.
- Dismiss: the `x` stores `ks_strip_hidden=<unix time>` in `localStorage` (not a cookie); the strip returns after `strip.dismiss_hours` (24; 0 means it cannot be dismissed).
- Data comes from `IScheduleService.GetAsync` (stored reads only), cached in memory `strip.cache_seconds` (30) per kingdom and culture. Zero API calls. Kingdom: `MeContext.Kingdom.Kid` when known, else the site's home kingdom (`HomeKingdomId`); with neither, only the reset block shows.
- RTL: the strip mirrors; countdown digits stay `dir="ltr"`.

| Key | English |
|---|---|
| `Strip.Reset` | Reset in |
| `Strip.Today` | Today |
| `Strip.More` | +{0} more |
| `Strip.None` | No events today |
| `Strip.Dismiss` | Hide for now |
| `Strip.Region` | Daily reset and today's events |

### 4.3 C10: game events turn into sign-ups (the user-facing half)

S2 owns the mapping table, the job, the admin page and the `events.origin` columns. S7 owns what a visitor sees and the end-to-end check:

- A schedule row created from a mapping carries its sign-up link and the badge "From the game calendar". The sign-up page of such an event shows the note "This time follows the game's calendar."
- When `EventRescheduled` (S2) fires, an S7 handler `RescheduleNoteHandler` writes `events.rescheduled_from_utc` and `rescheduled_utc`. The event page and the schedule row show "Moved from {old} to {new}" for `events.moved_notice_hours` (48) after the move. Members' saved UTC hours stay as they are (they are absolute hours); S6 notifies them.
- A Bear Hunt created by a mapping (`create_hunt`) shows a "Hunt record ready" link to officers (`signups.manage`) on the event page.
- The owner hint on the schedule page lists the unmapped count from S2's `IScheduleMappingQueue.CountUnmappedAsync`.
- The page never invents a mapping: no mapping means the API event shows as a plain "Kingdom events" row with no sign-up.

### 4.4 Sign-up page `/sign-ups/{code}` (D1)

Existing route, new layout. Sections top to bottom: facts card (deadline countdown, a fill meter "18 of 30 places" drawn as a bar that turns to the accent colour (`--k-accent`) when full, "N waiting" beside it, and the first five avatars of who is in when names may be shown; a full event therefore reads at a glance), organiser note, "Moved" notice, **my entry or the join card**, lineup link when published.

**Join card, signed in and linked (quick join):**

```
You are  Aisha  ·  12345678  ·  Kingdom 1234 [NAM]
Hours: Evening 18-23 (your time)       [ Change ]
Troop: Cavalry T9
[           I'm in           ]
```

- Prefill source: `SignupService.LastAnswersAsync(governorId)` = the newest `event_signups` row of this governor (any event) newer than `events.quick_join_prefill_days` (180), keeping only the answers this type asks. The note is never prefilled.
- "Change" opens the full form (hours grid, troop type, tier, truegold, note) with the same values filled. The governor ID field is not shown.
- If the type asks for hours and there is no history: the form opens with notice "Pick your hours first, then tap Save." (no one-tap this time).
- Eligibility is `IEligibility.EvaluateAsync(SignupsJoin, null)`. When not allowed, the button stays visible but `aria-disabled`, with the first reason under it (see 4.7). The server re-checks on POST.

**Join card, signed in but not linked, or signed out:** the existing typed-ID form (same fields) plus a nudge: "Link your player to join in one tap." (signed in: link to `/account#acct-player`; signed out: Sign in). Typed IDs still go through the owner's "who may take part" rule, now read through `IEligibility` (S1 seeds `signups.join` from `EventSignupWhoMay`).

**Availability picker (when the type asks for hours):**

- Preset chips from `events.availability_presets` (admin JSON). Defaults, all in the viewer's local time: Morning 06 to 12, Afternoon 12 to 18, Evening 18 to 23, Night 23 to 06, All day. Tapping a chip sets its hours; the chips are toggles and combine.
- Grid below: 24 cells in the viewer's local time, starting at local midnight of the event's local date, laid out in blocks of `events.availability_group_hours` (4), so six labelled blocks (phone: two blocks per row; desktop: six in one row). Each cell: local hour big, UTC hour small under it ("20 / 17Z"). The whole grid is `dir="ltr"` in RTL; block labels follow the page direction.
- The form posts UTC hour numbers (as today), so storage and the lineup builder do not change (bit h of `availability` = UTC hour h).
- Mapping a local cell to a UTC hour: take the cell's start instant in the viewer's zone for the event date (DST-correct) and use the UTC hour that contains it. In zones with :30 or :45 offsets a cell therefore covers the UTC hour that contains its start; its title shows the exact UTC range.
- No-script fallback: the server renders the grid in `MeContext.TimeZoneId` (signed in) or UTC (signed out). With scripts, `signups.js` re-orders and relabels cells in the browser zone (`Intl`), and shows "Times shown in {zone}".

**My entry card** (`You're in`): name, ID, power, state. If waitlisted: "You are #3 on the waitlist. We will tell you if a place opens." plus the nudge to link a player if the entry has no account. Buttons: Change, Withdraw. Edit rights: the account (`user_id`) or the token cookie (4.6).

**States:** closed ("Sign-ups are closed"), cancelled (404 as today), full with waitlist ("This event is full. Join the waitlist; you move up when someone withdraws."), full without waitlist (existing notice), no access (S1 gate), signed-out preview when `events.signups` is set to preview (S1 §6.3 marks it previewable; the preview shows name, time, count and the sign-in panel, never names).

| Key | English |
|---|---|
| `Signups.QuickJoin` | I'm in |
| `Signups.YouAre` | You are |
| `Signups.Prefilled` | Filled in from your last sign-up. |
| `Signups.Change` | Change |
| `Signups.PickHoursFirst` | Pick your hours first, then tap Save. |
| `Signups.LinkNudge` | Link your player to join in one tap. |
| `Signups.Presets` | Quick picks |
| `Signups.Preset.Morning` / `.Afternoon` / `.Evening` / `.Night` / `.AllDay` | Morning 06-12 / Afternoon 12-18 / Evening 18-23 / Night 23-06 / All day |
| `Signups.GridZone` | Times shown in {0} |
| `Signups.Waitlisted` | You are #{0} on the waitlist. We will tell you if a place opens. |
| `Signups.FullWaitlist` | This event is full. Join the waitlist and you move up when someone withdraws. |
| `Signups.JoinWaitlist` | Join waitlist |
| `Signups.Promoted` | A place opened. You are in! |
| `Signups.Waiting` | {0} waiting |
| `Signups.FollowsGame` | This time follows the game's calendar. |
| `Signups.Moved` | Moved from {0} to {1}. |

### 4.5 Waitlist for owners

On the admin event page (`/admin/events/{id}`, `AdminEventsController`): a "Waitlist" table under the sign-ups: position, name, power, joined time, `Promote now` (moves the entry in even over the cap; audit-logged) and `Remove`. The event type edit page gets two fields: `Waitlist on` and `Waitlist size` (0 means no limit). A yellow warning appears when a type has a cap and the waitlist is off.

### 4.6 My sign-ups `/sign-ups/mine` (D3)

Route is a literal, so it wins over `{code}`. Nav: a link "My sign-ups" at the top of `/sign-ups` and in the avatar-adjacent places S3 chooses. Feature key `events.signups`.

- Tabs: `Upcoming` and `Past` (last `events.my_past_days`, 90, paged with `ListPageSize`).
- Row: event name, local start time (UTC small), my state (`In`, `Waitlist #3`, `Team B, row 3` once a lineup is published, `Attended` / `No-show` in the past tab), buttons `Open`, `Change`, `Withdraw`.
- Which rows: `user_id = me`, plus legacy rows whose `governor_id` is my governor when I am **Verified** (so an old unbound entry shows up once the link is proven). Linked-only users see only rows bound to their account.
- **Adopting old entries:** new entry cookies move from path `/sign-ups/{code}` to `/sign-ups` and are renamed `ks_sv_{code}` (the old `ks_su_` cookie is still read). A browser sends an old `ks_su_{code}` cookie only to its own event page (`Path=/sign-ups/{code}`), never to `/sign-ups/mine`; so when an event page sees an old cookie with a valid token it re-issues it as `ks_sv_{code}` and deletes the old one. When a signed-in visitor opens an event page or `/sign-ups/mine` and a `ks_sv_` token matches a row with `user_id IS NULL`, the row is bound to the account (`events.my_signups_adopt_cookies`, on) **only when the row's `governor_id` is the governor linked to that account** (review fix: on a shared phone a second person must not take over the first person's entries). After binding, the cookie is deleted (the account now carries the edit right), which also keeps the cookie header on `/sign-ups` small. Rows of other governors stay cookie-only and are listed under "Remembered on this device".
- Signed out: a notice "Sign in to see your sign-ups on any phone." and, below, the entries this device remembers (from the `ks_sv_` cookies), read-only links to each event page.
- Empty: "You have no sign-ups yet. See open events." (link to `/sign-ups`).

| Key | English |
|---|---|
| `Signups.Mine.Title` | My sign-ups |
| `Signups.Mine.Upcoming` / `.Past` | Upcoming / Past |
| `Signups.Mine.Empty` | You have no sign-ups yet. See open events. |
| `Signups.Mine.SignIn` | Sign in to see your sign-ups on any phone. |
| `Signups.Mine.Device` | Remembered on this device |
| `Signups.Mine.Lineup` | {0}, row {1} |

### 4.7 Inline reasons component (F2, used by sign-ups and gift codes)

Partial `Views/Shared/K/_ActionWithReason.cshtml`, model `ActionVm(string Label, string FormAction, bool Allowed, IReadOnlyList<string> Reasons, EligibilityStep NextStep, ..., IReadOnlyDictionary<EligibilityReason, string>? ReasonOverrides = null)`. `ReasonOverrides` maps an S1 `EligibilityReason` to the resource key shown instead of `Eligibility.Reason.<Reason>`; a reason not in the map uses S1's text, and the call-to-action link by `NextStep` is unchanged. Each caller passes its own map: `/gift-codes` passes `{ NotVerified: GiftCodes.Reason.ClaimAllNotVerified }`, S9's Home gift card passes `{ NotVerified: Home.Gift.Reason.NotVerified }`.

- Allowed: a normal submit button.
- Not allowed: the button is `aria-disabled="true"` (focusable, not the `disabled` attribute) and has `aria-describedby` pointing at the reason line. Pressing it does nothing. The reason line shows the first reason; "and {0} more" opens the rest in a small fold. A call-to-action link follows the first reason by `NextStep`: SignIn gives "Sign in", Link gives "Link my player" (`/account#acct-player`), Verify gives "Verify" (`/account#verify`, S1 ladder), `ContactOfficer` and `None` give no link.
- Reason text comes from S1's `Eligibility.Reason.<Reason>` resources. Data-state reasons that are not eligibility have S7 keys (4.8).
- One action-specific override: when Claim all is refused with `NotVerified` (the player is linked but not verified), the reason line reads **"Claim all needs a verified player."** (S7 key `GiftCodes.Reason.ClaimAllNotVerified`, EN and AR) instead of S1's generic "Verify your player to do this."; the Verify link follows as usual. This goes through `ActionVm.ReasonOverrides` above, so other pages (S9 Home) can pass their own wording without a second rule.

### 4.8 Gift codes: one page `/gift-codes` (F1, F2)

**CSS class (from the mockups).** v2 has two `.k-code` rules: the inline code pill (`span.k-code`, `code.k-code`, used on Home) and the gift-code card (`li.k-code`, `app.css` around line 5407), and the card inherits the pill's mono font and tracking. PR S7-h renames the card class to `.k-giftcode` (with `.k-giftcode__copy`, `.k-giftcode--new`) in the views, `app.css` and the scripts that query it, so `.k-code` means only the inline pill.

`/gift-codes/me` becomes a redirect (302, then 301 after one release) to `/gift-codes`, keeping `done`, `run`, `page` and (owner only) `id`. The POST routes `/gift-codes/me/register`, `/me/remove`, `/me/redeem` stay so existing forms and tests keep working. New: `POST /gift-codes/claim-all`, `POST /gift-codes/receipts/seen`.

**Layout (desktop reading width, same as today):**

1. Page header "Gift codes", `K/_DataStatus` freshness (existing).
2. **My panel** (top card; the code list is still the first thing on a phone because the card is compact).
3. Hero stats (active count, soonest expiry), existing.
4. **Code list** with status.
5. **Claimed for you** (receipts, 4.9).
6. Official-page link, past fold (existing `GiftCodesShowPast`).

**My panel states:**

| Visitor | Panel |
|---|---|
| Signed out | "Sign in to see which codes you have claimed." and a Sign in button. The list below is the public list as today. |
| Signed in, no player linked | "Link your player to track and claim codes." Button "Link my player". |
| Linked, not registered | "Register {name} to claim codes from here." Button "Register" (reasons by `GiftCodesRegister`). Uses the stored copy for facts; no live lookup when one exists. |
| Registered | Name, ID, "7 of 9 active codes claimed" progress; buttons **Claim all (2)**, **Copy all (9)**, **Copy unclaimed (2)**, link "Open the official page"; fold "Stop auto-redeem for this player" (the existing remove confirm). |
| Run in progress | The existing progress notice (`Home.Claim.Progress`), polling as today; the buttons are off with reason "A claim is already running." |
| Player paused | Warn badge with the existing pause reason; Claim all off with "Your player is paused: {reason}." |
| Opted-out player | Works the same (name shown to the owner of the account only). |

**Button rules:**

| Button | Allowed when | Reasons when off |
|---|---|---|
| Register | `IEligibility(GiftCodesRegister)` | S1 reasons |
| Redeem now (per code) | `IEligibility(GiftCodesRedeemNow)`, registered, not paused, code not claimed | S1 reasons, plus data-state reasons |
| Claim all | `IEligibility(GiftCodesClaimAll)`, registered, not paused, runs not paused, at least one unclaimed active code, no active run | S1 reasons, plus data-state reasons |
| Copy all / Copy unclaimed | always (it is a copy of public data) | Copy unclaimed hidden when nothing is unclaimed |

Data-state reasons (S7 keys): `GiftCodes.Reason.NotRegistered` "Register your player first.", `.RunsPaused` "Redeeming is paused right now. Use the official page.", `.PlayerPaused` "Your player is paused: {0}.", `.NothingToClaim` "You have claimed every active code.", `.RunActive` "A claim is already running.". Hint under Claim all: "Claims up to {0} codes at a time." (existing `HomeClaimMaxCodes`).

Claim all calls `HomeClaimService.StartAsync` (kept; its verification part is replaced by `IEligibility(GiftCodesClaimAll)`, its pause and registration checks stay as data state). The Home card posts to the same service, so both pages agree by construction. `/home/claim` stays.

**Gift card model outside `/gift-codes` (for S9 Home).** The "My panel" answer is built by `IGiftCardBuilder.BuildAsync(MeContext me, GiftCardOptions options, CancellationToken ct)` in `Features/GiftCodes/`, returning `GiftCardVm(GiftPanelState State, string? GovernorId, string? Name, int Active, int Claimed, GiftCodeHead? Newest, DateTimeOffset? SoonestUnclaimedExpiryUtc, ActionVm ClaimAll, ClaimRunVm? Run)`. It reads only SQL and stored copies (no MightPulse call, safe under `StoredOnly`), runs `IEligibility(GiftCodesClaimAll)` and then the data-state checks above in the same order, and fills `ClaimAll` with the caller's `GiftCardOptions.ReasonOverrides` and `FormAction` (`/gift-codes/claim-all` or `/home/claim`). `GiftCodePagePlanner` uses it for My panel, so the page and Home cannot drift. Delivered in S7-h.

**Code row:**

```
[ KINGSHOT2026  ⧉ ]  [Claimed]            Expires in 3h 12m  (today 22:00)
                     New · Claimed by 41 members here · Still works (checked 40 min ago)
                     [ Redeem now ]
```

| Part | Rule |
|---|---|
| Code | Existing copy button `_CodeCopy`. |
| Status badge (registered only) | From `gift_code_redemptions`: `success`/`already` = Claimed (win), none = Not claimed yet (info), `queued` = In line (info, "next try {time}"), `failed` = Failed, we will retry (warn), `invalid_id` = The game rejected your ID (loss), `rejected` = Code rejected (loss), `manual` = Redeem by hand (loss, with official link). Existing `GiftCodes.Me.Status.*` keys are reused; only "Not claimed yet" and "In line" are new. |
| Expiry (every code) | Relative countdown plus absolute local time. Under `giftcodes.expiry_soon_hours` (6): warn tone and "Soon". Under `giftcodes.expiry_urgent_minutes` (60): loss tone. Unknown expiry: "No expiry announced" (existing). Expired but still listed: "Expired" and the row moves to the past fold at the next prune. |
| "Still works" | When `ExpiryCheckedUtc` is within `giftcodes.checked_show_hours` (12): "Still works (checked {0} ago)". |
| Claimed by N | Aggregate count of `success`/`already` rows for the code, shown when `giftcodes.show_claim_counts` is on and N is at least `giftcodes.claim_count_min` (3). No names. |
| Redeem now | Per-code button as today, using the reasons component. |

The active list is paged only above `giftcodes.page.active_page_size` (50). **Copy all** copies every active code (at most `giftcodes.copy_all_max`, 50), joined by `giftcodes.copy_all_separator` (newline), built from a hidden `data-copy` attribute rendered by the server, so it works without a second request. Failure falls back to the existing "Select it to copy" state (a visible textarea).

**Preview (audience `preview`, signed out):** hero stats, the first `giftcodes.preview_codes` (3) codes with expiry, a note "{0} more codes. Sign in to see them all and claim them.", and the S1 sign-in panel. No status, no copy all. No API calls.

**States:** loading (server-rendered), empty (existing "No active codes right now."), freshness warning (existing `_DataStatus`), error reading status ("We could not load your status right now." with the public list still shown), no access (S1 gate).

Caching: any response that contains my status or receipts is `Cache-Control: private, no-store`. The anonymous response is unchanged.

| Key | English |
|---|---|
| `GiftCodes.My.SignIn` | Sign in to see which codes you have claimed. |
| `GiftCodes.My.Link` | Link your player to track and claim codes. |
| `GiftCodes.My.Register` | Register {0} to claim codes from here. |
| `GiftCodes.My.Progress` | {0} of {1} active codes claimed |
| `GiftCodes.ClaimAll` | Claim all ({0}) |
| `GiftCodes.CopyAll` | Copy all ({0}) |
| `GiftCodes.CopyUnclaimed` | Copy unclaimed ({0}) |
| `GiftCodes.Status.None` | Not claimed yet |
| `GiftCodes.Status.Queued` | In line |
| `GiftCodes.ExpiresIn` | Expires in {0} |
| `GiftCodes.ExpiresSoon` | Soon |
| `GiftCodes.StillWorks` | Still works (checked {0} ago) |
| `GiftCodes.ClaimedBy` | Claimed by {0} members here |
| `GiftCodes.Preview.More` | {0} more codes. Sign in to see them all and claim them. |
| `GiftCodes.Reason.NotRegistered` | Register your player first. |
| `GiftCodes.Reason.RunsPaused` | Redeeming is paused right now. Use the official page. |
| `GiftCodes.Reason.PlayerPaused` | Your player is paused: {0}. |
| `GiftCodes.Reason.NothingToClaim` | You have claimed every active code. |
| `GiftCodes.Reason.RunActive` | A claim is already running. |
| `GiftCodes.Reason.MaxPerRun` | Claims up to {0} codes at a time. |

### 4.9 Receipts (F4 UI)

Panel "Claimed for you" on `/gift-codes`, signed in and registered, when `giftcodes.receipts_enabled`.

- Lists up to `giftcodes.receipts_shown` (10) auto-claimed codes from the last `giftcodes.receipts_days` (30), newest first: code, "Claimed automatically", local time. When `giftcodes.receipts_include_attention` is on, queue results that need the player (`manual`, `invalid_id`, `rejected`) appear too, as "Needs you", with the official link.
- Entries newer than `gift_receipt_seen.seen_utc` carry a "New" badge. The panel marks them seen with a small `POST /gift-codes/receipts/seen` fired when it scrolls into view; without scripts a "Mark as seen" button does the same.
- Empty: "Nothing was claimed for you yet. New codes are claimed automatically once your player is verified." (the second sentence follows the `giftcodes.auto-redeem` rule text).
- S6 owns the push and Discord message for the same event (section 6.5).

| Key | English |
|---|---|
| `GiftCodes.Receipts.Title` | Claimed for you |
| `GiftCodes.Receipts.Auto` | Claimed automatically |
| `GiftCodes.Receipts.Attention` | Needs you |
| `GiftCodes.Receipts.New` | New |
| `GiftCodes.Receipts.Empty` | Nothing was claimed for you yet. New codes are claimed automatically once your player is verified. |
| `GiftCodes.Receipts.MarkSeen` | Mark as seen |

### 4.10 Officer views `/alliance/officers` (D10)

- Route `/alliance/officers`, feature key `alliance.officer-views` (S1, audience `officer`). S3 gets one nav row in the Alliance tab, "Officer views", gated by that key (hidden for everyone else). The public Bear Hunt page shows officers a link "Officer views" in its header actions.
- Scope: the visitor is the owner, or `IMeAccessor.IsOfficer(me)` and `me.Alliance.Tag` is in the home alliance set (`SignupService.HomeAllianceTags`: home tag plus `EventAllianceTags`) **and** `me.Kingdom.Kid` equals the home kingdom (`HomeKingdomId`; review fix: tags are only unique inside a kingdom, so an R4 of a same-tag alliance elsewhere must not pass), controlled by `officer.views.scope` (`home_alliances` or `any_officer`). With `any_officer` the page shows only hunts linked to events of the officer's own alliance, which in Q1 means none unless it is a home alliance, so `home_alliances` stays the default. Bear Hunts have no alliance column in Q1, so "home alliances" is the owner's hunts' alliance. Q2 workspaces (D11) replace this with a per-hunt alliance.
- Three panels (tabs on phones, stacked on desktop):

| Panel | Rule | Columns |
|---|---|---|
| Unreliable | Existing `BearHuntStats` rule (front rows, min hunts, attendance below the threshold) | Player, attendance %, joined of counted |
| Promotion candidates | Existing rule (attendance and growth thresholds) | Player, attendance %, earlier to later average damage |
| Zero-pointers | New rule, 6.6 | Player, hunts counted, hunts with zero, last hunt date |

- The public `/bear-hunt` loses the Unreliable and Promotion sections and their pagers (`BearHuntPageVm` loses two slices). Attendance stays public unless `bearhunt.public_attendance` is turned off.
- Opted-out players are left out of all three lists (`OfficerViewsBuilder` carries `[ListsPlayers(PrivacySurface.Signup)]`, S1's surface for sign-up and attendance lists; rows are dropped, not masked) and a footnote says "{0} players are hidden because they opted out." (`IPlayerPrivacy`).
- Headers: `Cache-Control: private, no-store`, `X-Robots-Tag: noindex`.
- Empty: "Nobody is listed. That is good news." No access: S1 `NeedsRole` ("Only alliance officers (R4 and above) can use this.") or, for an officer of another alliance, "These views are for officers of {0}."
- Extension point: `IOfficerPanel` (6.7) lets S5 add the KvK prep zero-pointer list (B3) as a fourth panel.

| Key | English |
|---|---|
| `Officer.Title` | Officer views |
| `Officer.Lede` | Lists for officers only. Do not share them outside the alliance. |
| `Officer.Unreliable` / `.Promotion` / `.Zero` | Unreliable / Promotion candidates / Zero-pointers |
| `Officer.ZeroHelp` | Joined at least {0} of the last {1} hunts and dealt no damage. |
| `Officer.Hidden` | {0} players are hidden because they opted out. |
| `Officer.None` | Nobody is listed. That is good news. |
| `Officer.WrongAlliance` | These views are for officers of {0}. |

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is 0051): S7-a `0075_schedule_view_audience.sql` (copies the `events.calendar` audience into `schedule.view` only when no row exists), S7-d `0076_signup_accounts.sql`, S7-c `0080_event_rescheduled.sql`, S7-e `0081_signup_waitlist.sql`, S7-i `0082_gift_receipts.sql`.

### 5.1 `0076_signup_accounts.sql` (PR d), `0080_event_rescheduled.sql` (PR c), `0075_schedule_view_audience.sql` (PR a)

```sql
-- 0076_signup_accounts.sql (S7-d)
ALTER TABLE event_signups
  ADD COLUMN user_id BIGINT NULL AFTER governor_id,
  ADD KEY ix_event_signups_user (user_id, event_id),
  ADD CONSTRAINT fk_event_signups_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE SET NULL;
-- 0080_event_rescheduled.sql (S7-c)
ALTER TABLE events
  ADD COLUMN rescheduled_from_utc DATETIME(6) NULL,
  ADD COLUMN rescheduled_utc DATETIME(6) NULL;
-- 0075_schedule_view_audience.sql (S7-a): copy the events.calendar audience into schedule.view, only when no row exists
INSERT INTO feature_access (feature_key, audience, updated_utc)
SELECT 'schedule.view', audience, UTC_TIMESTAMP(6) FROM feature_access
WHERE feature_key = 'events.calendar'
  AND NOT EXISTS (SELECT 1 FROM feature_access WHERE feature_key = 'schedule.view');
```

`feature_access` is `(feature_key VARCHAR(60) PK, audience VARCHAR(40), updated_utc DATETIME(6) NOT NULL)` (`0010_feature_access.sql`); `updated_utc` has no default, so it must be supplied (review fix: without it the migration fails at deploy).

### 5.2 `0081_signup_waitlist.sql` (PR e)

```sql
ALTER TABLE event_signups
  ADD COLUMN state ENUM('in','waitlist') NOT NULL DEFAULT 'in' AFTER source,
  ADD COLUMN waitlisted_utc DATETIME(6) NULL,
  ADD COLUMN promoted_utc DATETIME(6) NULL,
  ADD KEY ix_event_signups_wait (event_id, state, waitlisted_utc, id);
ALTER TABLE event_types
  ADD COLUMN waitlist_enabled BOOLEAN NOT NULL DEFAULT TRUE,
  ADD COLUMN waitlist_max INT NOT NULL DEFAULT 20;
```

Every existing query on `event_signups` that feeds lineups, counts, reports and the CSV must filter `state = 'in'` (list in 6.2). The CSV export gains a `state` column.

### 5.3 `0082_gift_receipts.sql` (PR i)

```sql
ALTER TABLE gift_code_redemptions
  ADD COLUMN via ENUM('queue','run','owner') NOT NULL DEFAULT 'queue',
  ADD COLUMN redeemed_utc DATETIME(6) NULL,
  ADD KEY ix_gcr_receipts (governor_id, redeemed_utc);
UPDATE gift_code_redemptions SET redeemed_utc = updated_utc WHERE status = 'success';
CREATE TABLE gift_receipt_seen (
  user_id BIGINT NOT NULL PRIMARY KEY,
  seen_utc DATETIME(6) NOT NULL,
  CONSTRAINT fk_gift_receipt_seen_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Existing rows get `via = 'queue'` by default, then the migration back-fills `via = 'run'` for every `(code_id, governor_id)` found in `claim_run_codes` joined to `claim_runs` (0047 records every Claim all and Redeem now press), so recent button presses do not show as "Claimed automatically". `GiftRedeemService.RedeemNowAsync` (used by the Redeem-now button and by `ClaimRunWorker`) writes `via = 'run'` in its upsert unless the row is already `success`/`already`; the owner's inline redeem writes `owner`. `SetRowAsync` sets `redeemed_utc = now` when it writes `success`. `DueAsync` returns `via` with each due row, so the redeemer knows whether a final transition is a queue result (6.5).

### 5.4 Retention and privacy classification

| Data | Retention | Data export and reset |
|---|---|---|
| `event_signups.user_id` | with the sign-up row (events are not pruned today); account deletion sets it NULL | included in "my data" export as "my sign-ups" |
| `waitlist` rows | follow the event; rows of cancelled events are kept for the owner's CSV | same |
| `gift_receipt_seen` | deleted with the account | included |
| receipts | read from `gift_code_redemptions`, existing retention | included (already part of the player's redemption data) |
| strip dismiss | browser `localStorage` only | listed on the privacy page by S8 |

No new table for schedule pages, the strip, or officer views.

**Privacy catalog (S8 M2).** Each PR adds its `StoreDescriptor`s: S7-d updates the existing `event_signups` descriptor (now holds `user_id`; group activity, user-clearable stays no: withdraw from each event instead) and replaces the browser cookie `ks_su_<code>` with `ks_sv_<code>` (Cookie, browser, path `/sign-ups`, `setting:events.edit_cookie_keep_days` after the event; the old name stays listed until the last old cookie has expired); S7-b adds the BrowserKey `ks_strip_hidden` (localStorage, browser, until cleared); S7-i adds `gift_receipt_seen` (Table, activity, account, user-clearable, `IPrivacyStore` `ReceiptSeenPrivacyStore`) and notes that receipts are rows of the existing `gift_code_redemptions` store. Stored per-language text: the availability presets (`events.availability_presets`, a label per language) register an `ILocalizedTextSource` `signups.presets` (S7-d) for S8's Languages page.

---

## 6. Services and logic

### 6.1 Schedule page logic

```csharp
public enum ScheduleView { Now, Today, Week }

public sealed record ScheduleRowVm(
    ScheduleItem Item,
    string? SignupLabelKey, int? WaitlistPosition, int InCount, int WaitCount, int? Cap,
    bool Reminded, string? MovedNote);

public sealed record SchedulePageVm(
    ScheduleView View, int Kid, bool IsHomeKingdom, string ZoneId,
    DateTime NowUtc, DateTime LastResetUtc, DateTime NextResetUtc,
    IReadOnlyList<ScheduleRowVm> Live, IReadOnlyList<ScheduleRowVm> Next, IReadOnlyList<ScheduleRowVm> Closing,
    IReadOnlyList<ScheduleDayVm> Days, IReadOnlyList<ScheduleRowVm> Earlier,
    DataStatusVm ApiFreshness, bool ApiMissing, bool ApiStale, bool PartialError,
    bool CanFetch, int? UnmappedCount, IReadOnlySet<string> Chips);
```

`SchedulePageBuilder` (pure plus two reads):

1. `me = IMeAccessor.GetAsync()`. Window: Now view: `[now - 0, now + now_horizon_hours]` plus live items; Today: game day or local day; Week: `[start of today, + week_days]` clamped to S2's `schedule.window_days_max`.
2. `IScheduleService.GetAsync(new ScheduleQuery(from, to, Kinds: chips, Kid: kid, Limit: schedule.page.limit, IncludeEnded: view == Today))`.
3. One batched call `ISignupsQuery.SummariesAsync(eventIds, me)` for counts, caps, my state. One call for reminders when signed in.
4. "Mine" chip: filter by `MyEventIdsAsync` or `Aid == me.Alliance.Aid`.
5. Game day: `last = latest reset at or before now`, `next = GameCalendarService.NextReset(now, GameDailyResetUtc)`; `last = next - 24 h`.
6. A source that throws is caught per call by S2's service; the builder sets `PartialError` when S2 reports a failed source (S2 returns what it has). Nothing here throws to the page.

Sort within a group: start time, then S2's tie-break.

### 6.2 Sign-up service changes (`Features/Events/SignupService.cs`)

```csharp
public sealed record SignupActor(long UserId, MeGovernor Governor, string? AllianceTag);   // from MeContext; skips MightPulse

public enum SignupResult { Saved, Updated, Waitlisted, ... existing ... }
public sealed record SignupOutcome(SignupResult Result, string? GovernorId = null, string? Token = null,
                                   bool Verified = true, int? WaitlistPosition = null);

Task<SignupOutcome> SubmitAsync(EventInstance ev, EventType type, SignupInput input, string? editToken,
                                SignupActor? actor, CancellationToken ct);
Task<SignupInput?> LastAnswersAsync(string governorId, EventType type, TimeSpan maxAge, CancellationToken ct);
Task<Signup?> FindMineAsync(long eventId, string? token, long? userId, CancellationToken ct);   // token OR user_id
Task<int> PromoteAsync(EventInstance ev, EventType type, CancellationToken ct);
Task<int> WaitlistPositionAsync(long signupId, CancellationToken ct);
Task<bool> AdoptAsync(long eventId, string token, long userId, CancellationToken ct);           // binds user_id where NULL
```

**Quick join algorithm** (`POST /sign-ups/{code}/join`, antiforgery, per-user rate key from S1 `RateKeys.For`, same limiter policy as submit):

1. Load event and type; closed/disabled gives notice `closed`.
2. `me` must be signed in with a linked governor, else redirect to sign-in or the link nudge.
3. `IEligibility.EvaluateAsync(SignupsJoin, null)`; not allowed gives the page with the reasons. Posted governor IDs are ignored on this route.
4. Already in (by `user_id` or governor): redirect to the page with notice `already`.
5. Answers: `LastAnswersAsync` filtered to the questions the type asks. If the type asks for hours and none are found: re-render with the form open and notice `pick-hours`.
6. `SubmitAsync(..., actor)`: name, kid, alliance tag and power come from `MeContext`; **no MightPulse call**. If the stored copy is missing (`Governor.Nickname is null`) the service falls back to the existing live lookup. `PlayerRemovals.IsRemovedAsync` still decides whether name and tag are stored.

**Lock rule (review fix).** `InsertAsync` already takes `SELECT id FROM events WHERE id = @e FOR UPDATE`; `WithdrawAsync`, `RemoveAsync` (owner removal), "Promote now", the sweep and the type-cap change do not today. From PR e, **every write that changes who is `in`** takes that same row lock first and only then touches `event_signups` and `event_lineup_slots` (one lock order everywhere, so no deadlock), and runs `PromoteAsync` inside the same transaction. The pre-lock shortcut in `SubmitAsync` (`CountAsync(...) >= MaxSignups` returns `Full` before the lock, line 300) is removed: the decision is made only under the lock.

**Submit with cap (replaces the `Full` dead end), in one transaction with `SELECT ... FROM events WHERE id = @id FOR UPDATE`:**

```
inCount = COUNT(*) WHERE event_id = @e AND state = 'in'
if cap == 0 or inCount < cap           -> insert state 'in'
else if type.waitlist_enabled and waitCount < type.waitlist_max (0 = no limit)
                                        -> insert state 'waitlist', waitlisted_utc = now  (result Waitlisted)
else                                    -> Full
```

**Waitlist position:** the place in the configured promotion order (`events.waitlist_order`). For `first_come`: `1 + COUNT(*) WHERE event_id = @e AND state = 'waitlist' AND (waitlisted_utc, id) < (mine.waitlisted_utc, mine.id)`. For `strongest` the same count uses the promotion order key (`power IS NULL, power DESC, waitlisted_utc, id`), so the number shown is the number that will be promoted first; the page then says "#3 by power" instead of "#3".

**Promotion** (`PromoteAsync`), run inside the same lock:

```
free = cap == 0 ? all waiting : cap - inCount (never below 0)
order = events.waitlist_order: first_come -> waitlisted_utc, id
                               strongest  -> power IS NULL, power DESC, waitlisted_utc, id
take `free` rows -> state = 'in', promoted_utc = now
publish SignupPromoted per row AFTER commit
```

Triggers: member withdraw, owner removal, owner "Promote now", `max_signups` raised on the type (swept), and `WaitlistSweepJob` (leader only, every `events.waitlist_sweep_minutes`, 5; registered in `JobNames`; it only scans events that are open or not yet started and have waiting rows). Promotion stops at the event start (`events.waitlist_promote_until_start` on) or the deadline (off). A cap lowered below the current count never demotes anyone; it only stops new `in` entries.

Withdrawing and joining again puts the member at the back. Cancelling an event leaves rows as they are.

**Every reader of `event_signups` (review: confirmed by grep of `event_signups` and of all `SignupService` callers on 2026-12-06).** PR e changes each one as listed; a test fails if a new query on `event_signups` has no `state` condition (an architecture test greps the SQL strings of `Features/Events` and `Features/BearHunt`).

| Reader (file:line today) | Used for | Rule after PR e |
|---|---|---|
| `SignupService.ListAsync` (`SignupService.cs:152`) | lineup builder input (`LineupService.cs:114`), "may place" check (`LineupService.cs:189`), Bear Hunt record from sign-ups (`AdminBearHuntController.cs:163` `FromSignupsAsync`), admin list (`AdminEventsController.cs:197`), CSV (`:248`) | `state = 'in'`. The admin list and CSV switch to the new `ListAllAsync` (both states, `state` column, waitlist ordered by position) |
| `SignupService.ListByGovernorsAsync` (`:164`) | published lineup page (`SignupsController.cs:244`) | `state = 'in'` |
| `SignupService.CountAsync` (`:184`) | sign-up page facts (`SignupsController.cs:297`), today's pre-lock cap check (`:300`, removed) | `state = 'in'`; new `CountWaitingAsync` for "N waiting" |
| `SignupService.CountsAsync` (`:187`) | `/sign-ups` list (`SignupsController.cs:101`), admin event list (`AdminEventsController.cs:82`), admin Bear Hunt list (`AdminBearHuntController.cs:73`) | returns `(In, Waiting)` per event; every caller shows `In` as "signed up" and `Waiting` separately |
| cap count inside `InsertAsync` (`:470`) | cap under the lock | `state = 'in'` |
| `SignupService.ExistsAsync` (`:417`) | duplicate check | **both states** (one entry per governor per event) |
| `GetAsync` (`:200`), `FindByTokenAsync` (`:203`) | edit, withdraw, owner actions | both states |
| `ReliabilityAsync` (`:398`) | admin list, `HistoryService` quiet members (`HistoryService.cs:449`) | unchanged; `SetAttendanceAsync` refuses rows in `waitlist`, so they never carry attendance |
| `LineupService` placed count (`LineupService.cs:63`) and bench page (`:72`) | lineup page | join adds `s.state = 'in'` |
| `RemoveAsync` lineup-slot delete (`:363`) | withdraw / remove | unchanged (deletes by id) |
| Sibling S6: `lineup.published` targeting and the "Signed up" reminder audience (S6 §6, `event_signups` joined to `governor_links`) | notifications | `state = 'in'` (waitlisted members get `signup.waitlisted` / `signup.promoted` instead). Listed for S6 in the review |

A promoted member after a lineup is published lands on the bench.

**Quick join and reCAPTCHA:** `/join` needs a signed-in account with a linked player, so it skips `EventSignupRecaptcha` (the sign-in is the bot check); the typed-ID form keeps it.

**Cookies:** new entry cookies are `ks_sv_{code}`, `Path=/sign-ups`, expiring `events.edit_cookie_keep_days` (S2 sweep key, 30, was hardcoded) after the event ends. Both prefixes are read.

**Sign-up horizon:** the hardcoded 60 days in `SignupsController.Index` becomes `events.signup_horizon_days` (S2 sweep key, 60).

### 6.3 `ISignupsQuery` (new, `Features/Events/`)

```csharp
public sealed record SignupSummary(long EventId, int InCount, int WaitCount, int? Cap, bool Open, bool WaitlistAllowed,
                                   SignupState? Mine, int? MyWaitlistPosition);
public sealed record MySignup(Signup Signup, EventInstance Event, EventType Type, int? WaitlistPosition, MySlot? Slot);
// My place in the published lineup; null until the lineup is published. Labels are ready to show (S9 Home's lineup card, 4.6 rows).
public sealed record MySlot(int Team, int Row, bool Captain, bool Bench,
    string TeamLabel,   // "Team 2" (existing Lineup.Team text), "Bench" when Team is 0
    string RowLabel);   // "3", or "captain" when Captain (Row 0); empty on the bench

public interface ISignupsQuery
{
    Task<IReadOnlyDictionary<long, SignupSummary>> SummariesAsync(IEnumerable<long> eventIds, MeContext me, CancellationToken ct);
    Task<Paged<MySignup>> MineAsync(MeContext me, bool past, PageRequest page, CancellationToken ct);
    Task<IReadOnlySet<long>> MyEventIdsAsync(MeContext me, DateTime fromUtc, DateTime toUtc, CancellationToken ct);
}
```

"Mine" rows: `user_id = me.UserId`, or (`governor_id = me.Governor.GovernorId` and `me.Level == Verified`). Home's "my next sign-up" and lineup card (S9) and the schedule page both use it. `MySlot` is built from the existing `LineupSlot` (`Features/Events/LineupBuilder.cs`) of the published lineup, with the labels resolved in the viewer's culture.

### 6.4 Header strip

`DayStripBuilder.BuildAsync(kid, culture)`: `IScheduleService.GetAsync` for `[now, next reset]` with `Kinds` from `strip.include_kinds`, `Limit = strip.max_items + 5` (to count "+N more"); cached in `IMemoryCache` for `strip.cache_seconds`. Returns `DayStripVm(NextResetUtc, items, extraCount, showReset)`. S3's `ShellModelFactory` calls it only when the path is not in `strip.hide_paths` and the visitor passes `events.calendar`.

### 6.5 Gift-code services and events

- `GiftCodeStore.ClaimCountsAsync(codeIds)`: `SELECT code_id, COUNT(*) ... WHERE status IN ('success','already') GROUP BY code_id`, memory cache 60 s.
- `GiftRedeemService.ReceiptsAsync(governorId, sinceUtc, limit, includeAttention)`: rows with `via = 'queue'` and (`status = 'success'` and `redeemed_utc >= since`, or, when attention is on, `status IN ('manual','invalid_id','rejected')` and `updated_utc >= since`), newest first.
- `GiftCodePagePlanner` builds the page model: status per code through the existing `ResultsForAsync(governorId, codeIds)`, progress through `ClaimProgressAsync`, and the actions through `IEligibility` (one call per action, rules cached 60 s by S1).
- `HomeClaimService.EligibilityAsync` is rewritten on `IEligibility(GiftCodesClaimAll)` and keeps the data-state cases (`NotRegistered`, `PlayerPaused`). `GiftCodePlayers.MayRegister` is removed (S1 PR deletes it); `RegisterSelfAsync` takes `GovernorFacts` from the stored copy when available.
- With `MayRegister` gone, the redeem-time re-check in `GiftRedeemService` (the queue redeemer re-checks each registered player before it redeems) calls `IEligibility.EvaluateForAsync(new(EligibilityActions.GiftCodesRegister, governorId, facts), MeContext.Anonymous)` (S1 §6.5 caller table: same action as the register form, `GovernorFacts` from the result it just fetched; it runs in a job with no request). A refused player is skipped with the reason logged, as `MayRegister` did.
- Officer actions (lineup tools with `SignupsManage`, alliance redeem) pass an `EligibilityRequest` with `GovernorId = null` and `Facts` describing the event's alliance (kingdom, tag), never a governor ID, so `min_role` is always checked against the visitor's own role. `IMeAccessor.IsOfficer` and `IsOfficerOf` now need a strong verification method (`me.officer_methods`, S1): a player verified only by screenshot is Verified but not an officer, so officer views and lineup tools stay closed to them.
- **New domain event** `GiftCodeAutoClaimed(string GovernorId, long CodeId, string Code, string Outcome, DateTime OccurredUtc)`, raised from the redeemer once per `(code, governor)` when a **queue** redemption reaches a final status (`success`, `already`, `rejected`, `invalid_id`, `manual`). It is raised from the SQL transition (`UPDATE ... WHERE status = 'queued'` affected one row), so a retry cannot raise it twice. S6's `NotifyOnGiftCodeAutoClaimed` resolves governor to account (reverse lookup of the link) and sends "auto-claimed for you" (F4 delivery), coalesced per user by the type's batch window (`notify.type.gift.autoclaimed.batch_seconds`, default 300 s) because one new code can finish thousands of rows over a few minutes. S7 does not send anything. This is the only receipt event (S6 dropped its draft `GiftCodeRedeemed`).

### 6.6 Officer views logic

```csharp
public sealed record OfficerViewsVm(
    IReadOnlyList<UnreliablePlayer> Unreliable, IReadOnlyList<PromotionCandidate> Promotion,
    IReadOnlyList<ZeroPointer> Zero, int HiddenByOptOut, IReadOnlyList<OfficerPanelVm> Extra);
public sealed record ZeroPointer(HuntPlayer Player, int Counted, int ZeroHunts, DateTime LastHuntUtc);
```

`BearHuntStats.ZeroPointers(hunts, entries, rules)` (pure):

```
take the last W = officer.zero.window_hunts hunts by date
a hunt is "filled" when at least P% (officer.zero.min_filled_percent, 50) of its joined entries (`joined = true`) have damage entered
for each player: counted = filled hunts where Joined == true
                 zero    = those counted hunts where Damage is null or 0
listed when zero >= officer.zero.min_zero_hunts (2)
sort: zero desc, counted desc, name
```

The "filled" rule stops an empty, not-yet-entered hunt from listing everyone. Hunts that were not entered at all are ignored. Players who were expected but did not join are not zero-pointers (that is the attendance and unreliable list).

Result cache: `officer.cache_seconds` (60), keyed per scope. `IPlayerPrivacy` filters opted-out governor IDs before display, and the hidden count is the footnote. Entries without a governor ID (name-only keys) are shown by their stored name.

### 6.7 `IOfficerPanel` (extension point)

```csharp
public interface IOfficerPanel { string Key { get; } int Order { get; }
    Task<OfficerPanelVm?> BuildAsync(MeContext me, CancellationToken ct); }
```

Any registered panel renders as an extra tab after the three built-in ones. S5 may add the prep zero-pointers (B3, Q2) without touching S7 code.

### 6.8 Domain events

| Event | Raised by | Handled by |
|---|---|---|
| `SignupWaitlisted(EventId, Code, GovernorId, UserId?, Position, OccurredUtc)` | `SignupService.SubmitAsync` | S6 `NotifyOnSignupWaitlisted` (type `signup.waitlisted`, off by default) |
| `SignupPromoted(EventId, Code, TypeSlug, GovernorId, UserId?, StartsUtc, OccurredUtc)` | `PromoteAsync` | S6 `NotifyOnSignupPromoted` (type `signup.promoted`): "A place opened. You are in {event}." to the bound account, else to the account linked to that governor; no account means no notice (the page shows it) |
| `GiftCodeAutoClaimed(GovernorId, CodeId, Code, Outcome, OccurredUtc)` | redeemer (6.5) | S6 `NotifyOnGiftCodeAutoClaimed` (coalesced per user) |
| `EventRescheduled` (S2) | S2 | S7 `RescheduleNoteHandler`; S6 `NotifyOnEventRescheduled` |
| `GovernorLinked` (S1) | S1 | none needed: legacy rows appear through the governor match for Verified users |

Handlers run after commit and never throw into the request.

---

## 7. MightPulse usage and quota

S7 adds **no recurring job calls**, never reads `online`, `last_active_at` or `last_login`, and removes calls.

| Call | Endpoint and parameters | When | Priority | Est. calls/day | Planner consumer (S2 J5) |
|---|---|---|---|---|---|
| Typed-ID sign-up lookup (existing, unchanged) | `/players/{governor_id}`, `include=base` | Only when a visitor types an ID (not linked), or the stored copy is missing | Interactive | `typedSignups7d / 7` (assume 60) | `signups.typed-lookup`: formula = typed sign-ups in the last 7 days divided by 7 |
| Gift-code registration lookup (existing) | `/players/{governor_id}`, `include=base` | Only when no stored copy exists | Interactive | `newRegistrations7d / 7` (assume 20) | `giftcodes.register-lookup`, same formula |
| Other-kingdom game calendar (replaces the live call of the old `/events/{kid}`) | `/kingdoms/{kid}/events`, no parameters, result stored | Button "Load it now" for a kingdom with no stored copy (or an older one than `schedule.fetch_min_age_minutes`, 60) | Interactive | capped by `schedule.fetch_max_per_day` (300); estimate = `min(cap, avg of last 7 days)` (assume 40) | `schedule.other-kingdom-fetch` |
| One-tap sign-up | none | | | 0 | none |
| Schedule page, header strip, gift-code page, officer views | none (stored reads and SQL only) | | | 0 | none |

The fetch button is a `POST /schedule/fetch?kingdom=` with antiforgery, the existing `LiveApiRateLimiting` policy and the S1 per-user rate key. It is refused (notice "Try again later.") when the daily cap is reached, and hidden when `schedule.fetch_enabled` is off. The cap is counted from `api_calls` rows of a new source `ApiCallSource.ScheduleFetch` (`"schedule-fetch"`, interactive, not part of the background budget) for the current UTC day, so it survives restarts and works on every node. The old page called the API on every view; this is on demand only. Because one-tap sign-ups skip the lookup, API use falls as more members link a player.

Cost kinds (S2 §6.3, the resource-key prefixes that `api_calls.kind` stores): the two lookups are kind `player`; the other-kingdom fetch is kind `events`. The fetch consumer lists `schedule-fetch` in `SourceTags`; the two lookups run under the existing `visitor` source.

---

## 8. Admin settings

All keys go through S2's `ISettings` and `SettingsCatalog` (group shown, edited on the named page and on `/admin/settings/all`). Each key needs English and Arabic label and help (catalog test).

**Schedule page** (page: Admin, Community, Schedule mapping, "Pages" section)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `schedule.page.default_view` | enum now/today/week | now | View when none is given |
| `schedule.page.today_mode` | enum game_day/local_day | game_day | What "Today" covers |
| `schedule.page.week_days` | int 3 to 14 | 7 | Days in the week view |
| `schedule.page.now_next_count` | int 1 to 20 | 5 | "Next up" rows |
| `schedule.page.now_horizon_hours` | int 1 to 72 | 24 | How far ahead "Next up" looks |
| `schedule.page.closing_soon_minutes` | int 15 to 1440 | 120 | Sign-up deadline window for "Closing soon" |
| `schedule.page.limit` | int 20 to 500 | 150 | Most rows per page |
| `schedule.page.refresh_seconds` | int 0 to 600 | 60 | Soft refresh; 0 is off |
| `schedule.page.stale_warn_hours` | int 1 to 72 | 12 | Warn when the game calendar copy is older |
| `schedule.page.kind_chips` | text list | all,kvk,bear,alliance,kingdom,mine | Which chips show, in order |
| `schedule.page.show_utc` | bool | true | Show UTC under local time |
| `schedule.page.show_mapping_hint` | bool | true | Owner hint for unmapped events |
| `schedule.fetch_enabled` | bool | true | "Load it now" for other kingdoms |
| `schedule.fetch_max_per_day` | int 0 to 5000 | 300 | Daily cap of those calls |
| `schedule.fetch_min_age_minutes` | int 1 to 1440 | 60 | Fetch allowed only when the copy is older |
| `events.moved_notice_hours` | int 1 to 336 | 48 | How long "Moved from" shows |

**Header strip** (page: Admin, Site and security, Navigation)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `strip.enabled` | bool | true | Show the strip |
| `strip.max_items` | int 1 to 8 | 3 | Event chips shown |
| `strip.include_kinds` | text list | kvk,api,owner,hunt | Kinds shown as chips |
| `strip.show_reset` | bool | true | Show the reset countdown |
| `strip.cache_seconds` | int 5 to 300 | 30 | Server cache |
| `strip.hide_paths` | text list | /schedule,/admin,/signin | Path prefixes with no strip |
| `strip.dismiss_hours` | int 0 to 168 | 24 | Hidden this long after dismissal; 0 means not dismissible |

**Sign-ups** (page: Admin, Events, Settings)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `events.quick_join_enabled` | bool | true | One-tap "I'm in" |
| `events.quick_join_prefill_days` | int 1 to 730 | 180 | Reuse answers from sign-ups newer than this |
| `events.availability_group_hours` | enum 1,2,3,4,6,8,12 | 4 | Hours per block in the grid (S2 refers to this key) |
| `events.availability_presets` | json | five presets in 4.4 (label per language, start hour, end hour, local time) | Quick-pick chips |
| `events.waitlist_order` | enum first_come/strongest | first_come | Who is promoted first |
| `events.waitlist_promote_until_start` | bool | true | Promote until the start (off: until the deadline) |
| `events.waitlist_sweep_minutes` | int 1 to 60 | 5 | Sweep interval |
| `events.my_past_days` | int 7 to 365 | 90 | History in My sign-ups |
| `events.my_signups_adopt_cookies` | bool | true | Bind remembered entries to the account |
| `events.edit_cookie_keep_days`, `events.signup_horizon_days` | (S2 sweep keys) | 30, 60 | Defined by S2 §8.2; read here for the entry cookie life and the list horizon |

Per event type, on the existing type edit page: `waitlist_enabled` (bool, default on) and `waitlist_max` (int 0 to 500, default 20).

**Gift codes** (page: Admin, Gift redeem, "Page" section; S8 splits that page, keys do not move)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `giftcodes.page.active_page_size` | int 10 to 200 | 50 | Active codes before paging |
| `giftcodes.expiry_soon_hours` | int 1 to 72 | 6 | "Soon" tone |
| `giftcodes.expiry_urgent_minutes` | int 5 to 360 | 60 | Urgent tone |
| `giftcodes.show_claim_counts` | bool | true | "Claimed by N members here" |
| `giftcodes.claim_count_min` | int 1 to 100 | 3 | Smallest N shown |
| `giftcodes.copy_all_max` | int 1 to 200 | 50 | Most codes copied |
| `giftcodes.copy_all_separator` | enum newline/comma/space | newline | Copy format |
| `giftcodes.checked_show_hours` | int 0 to 72 | 12 | Show "Still works" this long after a check; 0 hides it |
| `giftcodes.preview_codes` | int 0 to 10 | 3 | Codes shown to a signed-out preview |
| `giftcodes.receipts_enabled` | bool | true | Receipts panel |
| `giftcodes.receipts_shown` | int 1 to 50 | 10 | Rows in the panel |
| `giftcodes.receipts_days` | int 1 to 365 | 30 | Look-back |
| `giftcodes.receipts_include_attention` | bool | true | Also show results that need the player |

**Officer views** (page: Admin, Bear Hunt, "Officer views" section)

| Key | Type | Default | Meaning |
|---|---|---|---|
| `officer.views.scope` | enum home_alliances/any_officer | home_alliances | Which officers may open the page |
| `officer.zero.window_hunts` | int 2 to 20 | 5 | Hunts looked at |
| `officer.zero.min_zero_hunts` | int 1 to 20 | 2 | Zero hunts needed to be listed |
| `officer.zero.min_filled_percent` | int 0 to 100 | 50 | Share of entries with damage for a hunt to count |
| `officer.cache_seconds` | int 0 to 600 | 60 | Result cache |
| `bearhunt.public_attendance` | bool | true | Keep the public attendance table |

Existing settings that keep working and are read here: `GameDailyResetUtc`, `HomeClaimMaxCodes`, `GiftCodeNewBadgeHours`, `GiftCodesShowPast`, `GiftCodesIntro`, `EventSignupsIntro`, `EventReminderMinutes`, `ListPageSize`, the Bear Hunt thresholds. `EventCalendarDays` and `GameCalendarService.MaxItems` are removed by the S2 sweep. No new admin page: S7 adds sections to existing pages and the waitlist table to the admin event page.

Admin text for presets and event type names is per language; saving with an empty enabled language shows the yellow warning from overhaul §4.10.

---

## 9. Access and privacy

| Feature key | Default | Use here |
|---|---|---|
| `schedule.view` (S1) | everyone | `/schedule` |
| `schedule.personal` (S1) | signed-in | Remind me, Mine chip |
| `events.calendar` (existing) | as today | Header strip, Home calendar card |
| `events.signups` (existing) | as today | Sign-up pages, My sign-ups. Previewable (S1 §6.3) |
| `giftcodes.list` (existing, Previewable in S1) | everyone | `/gift-codes` list and preview |
| `giftcodes.redeem` (existing) | as today | Status, claim all, receipts |
| `alliance.officer-views` (S1) | officer | `/alliance/officers` |
| `signups.manage` (S1) | officer | "Hunt record ready" link, waitlist tools on the public side stay admin-only |

S7 adds no new feature key.

Privacy rules:

- **Opt-out (M3):** names in lineups, My sign-ups and officer lists go through `IPlayerPrivacy`; an opted-out player is shown as "A player who opted out" in lineups (as the sign-up insert already stores no name) and left out of officer lists with a count. The schedule shows no names at all. Gift receipts show only the account owner's own rows. Claim counts are aggregates.
- **Sensitive:** no shield, burn or location data anywhere in S7. Officer views are `private, no-store` and `noindex`, and the lists are never in any share card, sitemap or search.
- **Preview:** signed-out visitors can read the schedule fully (it is public game data plus event times); sign-up names are never shown; the gift-code preview is limited (4.8).
- **Account binding:** a token cookie proves control of one entry only; adopting it grants edit rights to that entry, nothing more, and only when the entry's governor is the account's linked governor (4.6). Binding never reads or changes the governor link.
- **Server-side checks:** quick join, claim all, register, redeem and officer pages re-check eligibility and feature gates on every request; posted governor IDs are ignored on routes that act on "my" player (the owner's `?id=` override on gift codes stays).
- **Rate limits:** per-user keys (S1) on join, withdraw, claim-all, fetch and remind.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down | Schedule, strip, gift page, one-tap, officer views are unaffected (stored data). Typed-ID sign-up stays fail-open as today (saved unverified). "Load it now" shows "The game could not be reached. Try again later." |
| Stored game calendar missing or stale | 4.1 states; owner events, hunts and KvK days still show. |
| One schedule source fails | Others render; notice and log line; no 500. |
| Time zone id not found | Falls back to UTC (S2 rule) and the page says "Times shown in UTC". |
| DST change inside the week | Day grouping uses `TimeZoneInfo`; a missing local hour moves forward, an ambiguous one uses the earlier instant (same rule as S2). Hour grid cell mapping uses the event date's offset. |
| Half-hour zones | 4.4 rule; cell title shows the exact UTC range. |
| Reset setting unreadable | Treated as 00:00 (existing). |
| Event renamed or retimed by the game | S2 updates it; S7 shows "Moved from..."; saved UTC hours stay; S6 notifies. |
| Event type disabled or event cancelled | Sign-up buttons show Closed or the row is struck through; waitlist is untouched; no promotion while closed or cancelled. |
| Two people take the last place | The `events` row lock serialises them; the loser lands on the waitlist (or `Full`). |
| Double tap on "I'm in" | Unique key `(event_id, governor_id)` plus `INSERT IGNORE`; second tap shows `already`. |
| Cap raised, lowered | Raised: sweep promotes. Lowered below count: nobody demoted. |
| Waitlisted member unlinks, opts out or deletes the account | Entry stays by governor; notification is skipped when no account is found; `user_id` becomes NULL on account delete. Opt-out: today `PlayerRemovals.AcceptAsync` does **not** touch `event_signups` (only snapshots, search rows, stored copies, hunt entries, gift players and the watchlist), so S7-d adds `SignupsOptOutHandler : IDomainEventHandler<PlayerOptedOut>` (S1 event) that sets `nickname = NULL, alliance_tag = NULL` on every row of that governor; lineups and lists then show "A player who opted out". |
| Member promoted but the lineup is published | They appear on the bench. |
| Cleared cookie, new phone | Signed-in: entry found by `user_id`. Signed out: cannot edit (as today); the edit link still works. |
| Governor changes alliance or kingdom (transfer) | Sign-up rows keep the tag snapshot taken at sign-up. Officer rights follow the current stored alliance and rank (S1); an officer who moved loses the page at the next request. |
| Linked player's stored copy is missing | One-tap falls back to the live lookup; `Verified` on the row means "found by MightPulse". |
| Code expires between render and click | Server re-check gives `code-not-active` (existing). |
| Runs paused or player paused | Reasons in 4.8, buttons off. |
| Claim all with more codes than the cap | Existing `CapReached` result and the hint text. |
| Receipts after relinking to another player | Receipts follow the currently linked governor only. |
| Clipboard blocked | "Select it to copy" fallback (existing). |
| No scripts | Schedule, strip (without dismiss and countdown ticking), sign-up form, claim all, copy fallback all work as plain forms and links. |
| RTL | Time and code strings and the hour grid are `dir="ltr"`; chips, tabs, strip order and labels mirror. |
| Very many codes or rows | Paged above the setting limits; `schedule.page.limit` caps rows and the page says "Showing the first {0}." |

---

## 11. Acceptance checks and test plan

### Acceptance (testable)

Schedule:
- `/schedule` shows live, next and today items merged from API events, owner events, hunts and KvK days, sorted by start; chips filter by kind; "Mine" shows my sign-ups and my alliance's items.
- Week view groups by day in the viewer's zone, with a DST week checked for a zone with DST.
- `/events`, `/events/go`, `/events/{kid}` redirect (S3) to `/schedule`; `EventsService`, `EventsController` hub actions and the four views are deleted.
- A kingdom with no stored copy shows the banner; "Load it now" makes one interactive call, stores it, and is refused after `schedule.fetch_max_per_day`.
- Every page shows the strip (except hidden paths); the reset countdown matches `GameDailyResetUtc`; dismissing hides it for `strip.dismiss_hours`.
- An API event with a mapping has a sign-up link on its row; moving it in the game shows "Moved from" on the row and event page.

Sign-ups:
- A linked member taps "I'm in" and is signed up with the last hours and troop answers, with no MightPulse call (verified by a fake client that fails on any call).
- A posted `governorId` on `/sign-ups/{code}/join` is ignored.
- Not eligible: the button is `aria-disabled`, with the first S1 reason and a call-to-action link.
- The grid posts UTC hours; a preset in a UTC+3 zone sets the right UTC bits; DST and half-hour zones follow 4.4.
- At the cap the next member is waitlisted with a position; a withdraw promotes the oldest; `SignupPromoted` is raised once; ordering `strongest` promotes by power.
- Waitlisted entries never appear in lineups, counts toward the cap, or reliability numbers; the CSV marks them.
- 20 concurrent joins on an event with cap 10 give exactly 10 `in` and the rest waiting (up to the waitlist size) with no duplicates.
- My sign-ups lists entries bound to my account across events, with waitlist and lineup state; a cleared cookie does not lose edit rights; old cookie entries are adopted once.
- Unverified-linked users do not see legacy unbound rows that merely share their governor ID; verified users do.
- A `ks_sv_` cookie of another governor's entry is not adopted by a signed-in visitor (shared-phone test); an old `ks_su_` cookie on its event page is re-issued as `ks_sv_` and the old one deleted.
- 10 withdrawals racing 10 joins on a full event with a waitlist never leave more than `cap` rows `in` and never leave a free place while someone waits (lock rule in 6.2).
- The Bear Hunt record built from sign-ups, the `/sign-ups` and admin counts, the lineup builder and the published lineup ignore waitlist rows; the admin list and CSV show both with a state column.
- Opting a player out clears name and tag on their sign-up rows.
- An R4 of an alliance with the home tag in another kingdom is refused on officer views.

Officer views:
- R3 and R4 of another alliance get the gate; verified R4 of the home alliance and the owner see the page; the public Bear Hunt page has no Unreliable or Promotion section; opted-out players are absent with a count.
- Zero-pointer rule follows 6.6 on a table of cases (empty hunt ignored, joined with 0 or null damage counted, not-joined not counted).

Gift codes:
- `/gift-codes` shows my status on each code, expiry (with tone thresholds) on every code, claim counts at or above the minimum, copy all and copy unclaimed.
- `/gift-codes/me` redirects and keeps `done` and `run`; old POST routes still work.
- Claim all starts one run; a second press while active is refused with the reason; the Home card and this page give the same allowed/denied answer for the same user.
- Signed-out and preview audiences see no status and no copy all in preview.
- Receipts list only `via = 'queue'` successes, mark seen, and `GiftCodeAutoClaimed` is raised once per transition.

All: every new string exists in English and Arabic; pages pass the RTL check; no personal response is cacheable.

### Test plan

- **Unit:** game-day and local-day windows; day grouping across DST; UTC/local hour mapping and presets (including +5:30); chip filtering; sign-up badge state table; waitlist position and promotion order (both orders); cap rules; zero-pointer rule; expiry tone thresholds; receipts query filter; copy-all text builder; settings defaults inside range (catalog test).
- **Integration (MySQL test schema `kingshot_test`):** migrations apply and roll forward on a copy with existing rows; concurrent join and promotion transactions; all `event_signups` readers filter `state`; claim counts; receipts and `seen`; controller tests for gates, eligibility reasons, posted-ID-ignored, cookie adoption, redirect rules, officer scope, cache headers.
- **Journey tests (browser):** (1) game event mapped, sign-up page appears, member taps "I'm in", event fills, second member joins the waitlist, first withdraws, second is promoted and sees it on My sign-ups; (2) member signs in, registers a player, claims all, sees statuses and a receipt; (3) R3 denied and R4 allowed on officer views; (4) phone viewport (375 px) and Arabic RTL passes for schedule, sign-up and gift pages.
- Test runs use the project settings from the memory notes (`--artifacts-path .testbuild`, two threads). New tests sit beside the feature they cover.

---

## 12. Delivery: ordered PRs (one per feature, stacked where migrations chain)

| # | PR | Size | Depends on | Migration |
|---|---|---|---|---|
| a | **Schedule page** (C1): controller, three views, chips, kingdom switch, fetch button, reminders hook, delete Events hub and `EventsService`, `schedule.view` audience copy, S3 menu row `tools.schedule` gated by `schedule.view` and redirect rows `/events*` moved to Active | L | S2-4 (schedule model), S3-a and S3-b (nav and redirects), S1-2 (`MeContext`); the Remind me button appears once S6-6 has merged | `0075_schedule_view_audience` (data) |
| b | **Header strip** (C5): `DayStripBuilder`, layout partial, dismiss script, settings | S | a, S3 shell model | none |
| c | **API event surfacing** (C10): reschedule note, badges, mapping hint, journey test | S | a, S2-5 (mapping and reminders) | `0080_event_rescheduled` |
| d | **One-tap sign-up and local-time grid** (D1): quick join, `LastAnswersAsync`, presets, grid, fill meter, `ISignupsQuery` (with `MySignup.Slot` as `MySlot`), cookie rename and re-issue of old cookies, `user_id`, `SignupsOptOutHandler` | M | S1-4 (`IEligibility`), S1-2 (`IMeAccessor`) | `0076_signup_accounts` |
| e | **Waitlist** (D2): state column, lock rule on every `in`-changing write, submit and promote logic, every reader in the 6.2 table, `ListAllAsync`, `CountWaitingAsync`, the SQL-grep architecture test, sweep job, admin waitlist and type fields, events | M | d | `0081_signup_waitlist` |
| f | **My sign-ups** (D3): `/sign-ups/mine`, adoption, Verified legacy rows | S | d | none |
| g | **Officer views** (D10): `/alliance/officers`, zero-pointers, public page cleanup, `IOfficerPanel`, nav row | S | S1-3 (feature key), S1-7 (`IPlayerPrivacy`), S3-a (nav; this PR adds the `alliance.officers` row) | none |
| h | **Gift codes on one page** (F1, F2): merged page, my panel, status, expiry, counts, copy all, claim all, reasons component with `ReasonOverrides`, `IGiftCardBuilder` (the card model S9 Home reuses), `/me` redirect, `HomeClaimService` on `IEligibility` | L | S1 `IEligibility` (and the S1 PR that deletes `MayRegister`) | none |
| i | **Receipts** (F4 UI): migration, `via`, event, panel, seen | S | h; S6-9 consumes the event | `0082_gift_receipts` |

Order: a, b, c; d, e, f; g; h, i. Groups can run in parallel as stacked PRs where migrations chain (d, e). These are S7-a to S7-i in the global order of `2026-12-06-q1-index.md`. Each PR goes through the Codex review loop; no agent merges (merge deploys).

---

## 13. Owner check

None. Decisions the owner may veto: the public attendance table stays public (`bearhunt.public_attendance`); "Today" means the game day, not the local calendar day (`schedule.page.today_mode`); promotion from the waitlist is automatic with no confirmation step.

---

## Interfaces expected from siblings

| From | Expected | Why |
|---|---|---|
| S1 | `IMeAccessor`, `MeContext`, `IEligibility`, `EligibilityActions.SignupsJoin`/`GiftCodes*`, `Eligibility.Reason.*`, `IPlayerPrivacy`, `RateKeys.For` | One-tap, reasons, opt-out, limits |
| S1 | `events.signups` is Previewable (S1 §6.3, done) | 4.4 preview |
| S1 | Seed rules as in its 5.4 (register: linked or none, claim-all and auto-redeem: verified) | Matches overhaul F1 |
| S2 | `IScheduleService`, `ScheduleItem`, `IScheduleMappingQueue.CountUnmappedAsync`, `EventRescheduled`, `ISettings`, `IQuotaConsumer` | Pages, hint, notes, settings, planner |
| S2 | `ScheduleResult.Partial` and `SourceAges` (page notices); `ScheduleQuery.GovernorId` is now `string?` (S7 leaves it null); sweep keys `events.edit_cookie_keep_days`, `events.signup_horizon_days`, `game.troop_types` | Pages, settings |
| S3 | `K/_KingdomPicker`, redirects for `/events*`, shell model hook for `DayStrip`, the nav row "Officer views" (`alliance.officers`, `/alliance/officers`, key `alliance.officer-views`; in S3 §4.1), `tools.schedule` gated by `schedule.view` (S3 §4.1), and "My sign-ups" in the avatar menu | Navigation |
| S6 | `IReminderService` (`GetAsync`, `SetAsync`, `ClearAsync`) behind `POST /notifications/reminders`; `GET /calendar/item.ics?key=`; `K/_CopyForChat`; handlers `NotifyOnSignupPromoted`, `NotifyOnSignupWaitlisted`, `NotifyOnGiftCodeAutoClaimed` (coalesced per user), `NotifyOnEventRescheduled` | Delivery |
| S5 | Optional `IOfficerPanel` implementation for prep zero-pointers | B3 later |

Provided to S9 Home (`2026-12-06-q1-s9-home-my-command-design.md`): the header strip (S7-b, carries the reset countdown the War Room loses), `K/_ActionWithReason` with `ReasonOverrides` and `IGiftCardBuilder` (S7-h), `ISignupsQuery.MineAsync` with `MySignup.Slot` (S7-d). Because S9-a to S9-c are Essential, S7-b (with S7-a), S7-d and S7-h are Essential in the global order.
