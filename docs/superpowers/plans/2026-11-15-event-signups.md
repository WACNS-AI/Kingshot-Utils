# Event sign-ups and game calendar Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Owner-defined event types, events (one-off or repeating) with one sign-up link each plus a stable "next" link,
member sign-ups by governor ID, owner tools (list, edit, CSV, chat summary, heatmap, tier grid, lineups, attendance),
and a game calendar with the daily-reset countdown on Home and the Events page.

**Architecture:** Two stacked PRs. **PR A** (`feat/event-signups`, base `feat/gift-codes-redeem`): migration `0024`
with every table both PRs need, event types, events, the repeat-rule job, sign-ups, the calendar, exports, heatmap,
tier grid, attendance and reliability, QR codes. **PR B** (`feat/event-lineups`, base `feat/event-signups`): suggested lineup, owner
adjustments, published lineup page, attendance and reliability. Logic lives in services under
`Kingshot-Utils/Events/` (namespace `Kingshot_Utils.Events`, separate from the existing MightPulse-backed
`Features/Events`), controllers stay thin, domain events are raised for the bot / push later.

**Tech Stack:** ASP.NET Core MVC .NET 10, Razor, MySQL 8 through `IMySqlDb` (Dapper), xUnit + `SiteFactory`,
QRCoder (MIT) for server-side SVG QR codes (no script, so CSP `script-src 'self'` is untouched).

**Spec:** `docs/superpowers/specs/2026-11-15-pipeline-design.md` §3 Step 3, §3A, §3B;
`docs/superpowers/specs/2026-11-11-kingshot-utils-design.md` §7.17, §7.18; phone UX in
`docs/superpowers/specs/2026-11-15-ideas-backlog.md`.

## Global Constraints

- Everything configurable in admin, live, with defaults (pipeline §2 rule 1). Every setting is listed below.
- Owner-only management, checked through one policy `AdminAuth.EventManagerPolicy` (today: the owner role) so an
  Officer role can be added in one place (rule 2).
- UI strings only in `SharedResource.resx` and `SharedResource.ar.resx`, both, every key; logical CSS properties.
- No inline script, `on*=` handlers or `javascript:` URLs. Missing values show "—". Numbers through
  `Html.CompactNumber` / `NumberHtmlExtensions`. Times in UTC with local time (`Html.LocalTime`, `data-local`).
- Raise domain events: `EventScheduled` (an instance was created), `EventStartingSoon` (reminder due, once per
  instance), `LineupPublished` (PR B).
- MightPulse only through `IMightPulseClient`; fail-open when it is down (sign-up kept, marked unverified).
- Migration `0024_event_signups` holds all tables of both PRs (`0025` is reserved for History).
- reCAPTCHA as in step 2 (`RecaptchaValidator`), on the public sign-up form, switchable per form.

## Settings added

| Setting (`SiteSettings`) | Admin page | Default |
|---|---|---|
| `EventSignupWhoMay` (Anyone / HomeKingdom / HomeAlliance) | Admin → Events → Settings | HomeAlliance |
| `EventAllianceTags` (extra home tags) | same | empty |
| `EventCreateAheadHours` (repeat rule creates instances this far ahead) | same | 72 |
| `EventReminderMinutes` (EventStartingSoon this long before start) | same | 30 |
| `EventCalendarDays` (days shown on the calendar) | same | 7 |
| `GameDailyResetUtc` ("HH:mm") | same | 00:00 |
| `EventSignupRecaptcha` | same | true (only acts when reCAPTCHA keys are set) |
| `EventSignupsIntro` (owner text above the open events) | same | null (built-in line) |
| `EventReliabilityMinEvents` (PR B: events marked before reliability shows) | same | 3 |

Per event type (table `event_types`, Admin → Event types): names and descriptions per enabled language, enabled,
sort order, team event (teams, rows per team, players per row), sign-up cap (0 = none), deadline minutes before
start, duration minutes, questions (availability, troop type, troop tier with max tier, Truegold with max level,
note), repeat rule (every N days from a first UTC date-time; none = one-off).
Feature access keys: `events.signups` (everyone), `events.calendar` (everyone).

## Review Focus

1. Deadline passed / event cancelled while a member has the form open → POST refused with a notice, nothing saved.
   Test: `Signup_after_deadline_is_refused` (Task 5).
2. Same governor ID signs up twice from another phone without the edit link → no duplicate row; told to use the edit
   link. Test: `Second_signup_without_token_is_refused` (Task 5).
3. MightPulse down → sign-up saved as unverified, no power, eligibility not enforced (fail-open).
   Test: `Signup_is_kept_when_MightPulse_is_down` (Task 5).
4. Repeat rule edited or job run twice → no duplicate instances (unique `(type_id, starts_utc)`).
   Test: `Job_creates_each_occurrence_once` (Task 4).
5. Arabic name missing for a type → falls back to English, never blank. Test: `Name_falls_back_to_english` (Task 2).

---

## PR A

### Task 1: Migration 0024 and settings

**Files:** Create `Kingshot-Utils/Data/Migrations/0024_event_signups.sql`; modify `Settings/SiteSettings.cs`,
`Access/FeatureCatalog.cs`, `Admin/AdminAuth.cs`, `Program.cs`, `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs`.

Tables:
- `event_types` (id, slug unique, names JSON, descriptions JSON, enabled, sort_order, has_teams, teams,
  rows_per_team, row_size, max_signups, deadline_minutes, duration_minutes, ask_availability, ask_troop_type,
  ask_troop_tier, troop_tier_max, ask_truegold, truegold_max, ask_note, repeat_every_days NULL,
  repeat_first_utc NULL, created_utc, updated_utc). Seed Bear Hunt, Swordland Showdown, Tri-Alliance Clash, Vikings
  Vengeance with English and Arabic names, no repeat rule (the alliance's times are its own).
- `events` (id, code CHAR(10) unique, type_id, starts_utc, deadline_utc, ends_utc, note, from_rule, cancelled,
  closed, reminded_utc, lineup_published_utc, lineup_updated_utc, created_utc; unique (type_id, starts_utc)).
- `event_signups` (id, event_id, governor_id, nickname, kid, alliance_tag, power, verified, availability INT
  UNSIGNED (bit h = UTC hour h), troop_type, troop_tier, truegold, note, edit_token_hash CHAR(64), source
  self/owner, attendance joined/no_show NULL, created_utc, updated_utc; unique (event_id, governor_id)).
- `event_lineup_slots` (event_id, governor_id, team, row_no, captain; PK (event_id, governor_id)) — used by PR B.

`AdminAuth.EventManagerPolicy = "EventManager"`, built like the owner policy, registered in `Program.cs`.

- [ ] Add `"0024_event_signups"` to the migration list test; run `--filter MigrationRunnerTests`: PASS.
- [ ] Commit `feat(events): migration 0024, settings and manager policy`.

### Task 2: Event types store and admin page

**Files:** Create `Events/EventType.cs`, `Events/EventTypeStore.cs`, `Events/LocalizedText.cs`,
`Controllers/AdminEventTypesController.cs`, `Views/AdminEventTypes/Index.cshtml`, `Edit.cshtml`; test
`Kingshot-Utils.Tests/Events/EventTypeTests.cs`.

**Produces:** `EventType` record (fields above; `Names`/`Descriptions` as `IReadOnlyDictionary<string,string>`;
`RepeatRule? Repeat` with `int EveryDays, DateTime FirstUtc`; `int Capacity` = 0 or the cap);
`LocalizedText.Pick(IReadOnlyDictionary<string,string>, CultureInfo) -> string?` (current language, then "en",
then first); `EventTypeStore.AllAsync/GetAsync(id)/FindBySlugAsync(slug)/SaveAsync(EventType)/AddAsync(...)`.

- [ ] Tests: `Seeded_types_exist` (4 slugs), `Name_falls_back_to_english`, `Owner_edits_names_per_language`
      (POST `/admin/event-types/{id}` with `name.en`/`name.ar`, read back), `Bad_numbers_are_refused` (teams 0 for a
      team event → 400).
- [ ] Implement; run `--filter EventTypeTests`: PASS. Commit.

### Task 3: Events (instances) store, admin event list and create

**Files:** Create `Events/EventInstance.cs`, `Events/EventStore.cs`, `Events/EventScheduled.cs`,
`Controllers/AdminEventsController.cs`, `Views/AdminEvents/Index.cshtml`; test `Events/EventStoreTests.cs`.

**Produces:** `EventInstance(long Id, string Code, long TypeId, DateTime StartsUtc, DateTime DeadlineUtc,
DateTime EndsUtc, string? Note, bool FromRule, bool Cancelled, bool Closed, DateTime? LineupPublishedUtc)` with
`IsOpen(now)`; `EventStore.CreateAsync(EventType, DateTime startsUtc, string? note, bool fromRule) -> EventInstance?`
(null when that type already has that start), `GetByCodeAsync`, `UpcomingAsync(now, until)`, `NextForTypeAsync(typeId,
now)` (first not-cancelled instance whose end is after now), `SetCancelledAsync`, `SetClosedAsync`,
`RecentAsync(limit)`. Code: 10 chars from an unambiguous alphabet, random. Raises `EventScheduled`.

- [ ] Tests: `Create_sets_deadline_and_end_from_type`, `Duplicate_start_returns_null`, `Next_skips_cancelled_and_past`.
- [ ] Implement; run; commit.

### Task 4: Repeat-rule job and EventStartingSoon

**Files:** Create `Events/RepeatRule.cs` (pure: `Occurrences(RepeatRule, DateTime fromUtc, DateTime toUtc)`),
`Events/EventScheduleJob.cs` (BackgroundService, 1-minute tick, leadership like `GiftCodeJob`, `TickAsync(now)`),
`Events/EventStartingSoon.cs`; tests `Events/RepeatRuleTests.cs`, `Events/EventScheduleJobTests.cs`.

- [ ] Tests: `Every_two_days_from_first` (first 2026-11-15 20:00Z, window 5 days → 15th, 17th, 19th),
      `Before_first_gives_first`, `Job_creates_each_occurrence_once` (tick twice, count unchanged),
      `Starting_soon_raised_once` (handler counts 1 after two ticks inside the reminder window).
- [ ] Implement; run; commit.

### Task 5: Public sign-up

**Files:** Create `Events/SignupService.cs`, `Events/Signup.cs`, `Events/EventFeatures.cs`,
`Controllers/SignupsController.cs`, `Views/Signups/Index.cshtml`, `Event.cshtml`; tests
`Events/SignupTests.cs`, `Events/SignupPagesTests.cs`, `Events/EventsEnv.cs`.

Routes: `GET /sign-ups` (open events), `GET /sign-ups/{code}` (event page and form; `?edit=<token>` loads the
entry), `POST /sign-ups/{code}` (save), `POST /sign-ups/{code}/withdraw`, `GET /sign-ups/next/{slug}` (302 to the
next instance, or the list with a notice when there is none), `GET /sign-ups/{code}/qr.svg`.

**Produces:** `SignupService.SubmitAsync(EventInstance, EventType, SignupInput, string? editToken) -> SignupOutcome`
(`Saved(token, verified)`, `Updated`, `InvalidId`, `NotFound`, `NotAllowed`, `Closed`, `Full`, `AlreadySignedUp`,
`InvalidAnswer`); `WithdrawAsync(event, token)`; `ListAsync(eventId)`; `FindByTokenAsync(eventId, token)`.
Token: 32 random bytes base64url; DB stores SHA-256 hex. The browser keeps it in cookie `ks_su_<code>` (HttpOnly,
SameSite=Lax, until the event ends); "copy your edit link" copies `/sign-ups/{code}?edit=<token>`.
Eligibility as `GiftCodePlayers.MayRegister`, with `EventSignupWhoMay` and `EventAllianceTags`; MightPulse down →
saved unverified.

- [ ] Tests: `Member_signs_up_and_edits_from_the_cookie`, `Edit_link_works_from_another_browser`,
      `Second_signup_without_token_is_refused`, `Signup_after_deadline_is_refused`,
      `Signup_is_kept_when_MightPulse_is_down`, `Other_alliance_is_refused_by_default`, `Full_event_is_refused`,
      `Withdraw_removes_the_entry`, `Next_link_redirects_to_upcoming_instance`, `Availability_hours_round_trip`.
- [ ] Implement; run; commit.

### Task 6: Owner event page: list, edit, CSV, chat summary, heatmap, tier grid, QR

**Files:** Create `Events/SignupReports.cs` (pure: `Heatmap(IEnumerable<Signup>) -> int[24]`,
`TierGrid(...) -> IReadOnlyList<TierGridRow>` (troop type × tier counts), `Csv(...)`, `ChatSummary(type name, event,
signups, culture)`), `Views/AdminEvents/Event.cshtml`; modify `AdminEventsController` (routes
`/admin/events/{id}`, `/admin/events/{id}/signups.csv`, add/remove/edit an entry, cancel/close); tests
`Events/SignupReportsTests.cs`, `Events/AdminEventsPagesTests.cs`.

- [ ] Tests: `Heatmap_counts_each_hour`, `Csv_escapes_and_has_header`, `Chat_summary_lists_names_and_count`,
      `Owner_adds_and_removes_an_entry`, `Csv_download_is_owner_only`.
- [ ] Implement; run; commit.

### Task 7: Game calendar on Home and Events

**Files:** Create `Events/GameCalendarService.cs` (`GetAsync(now) -> GameCalendarVm(DateTime NextResetUtc,
IReadOnlyList<CalendarItem> Items)`, items from instances plus projected repeat occurrences without an instance),
`ViewComponents/GameCalendarViewComponent.cs`, `Views/Shared/Components/GameCalendar/Default.cshtml`; modify
`Views/Home/Index.cshtml`, `Views/Events/Index.cshtml`, `wwwroot/js/site.js` (`time[data-countdown]` ticks
`HH:MM:SS`), `site.css`; tests `Events/GameCalendarTests.cs`.

- [ ] Tests: `Next_reset_is_today_or_tomorrow` (reset 00:00, now 23:59 → next day 00:00), `Projected_occurrences_fill_the_window`,
      `Home_and_events_show_the_calendar`, `Calendar_hidden_when_feature_off`.
- [ ] Implement; run; full suite; open PR A.

## PR B

### Task 8: Lineup builder (pure) and service

**Files:** Create `Events/LineupBuilder.cs`, `Events/LineupService.cs`, `Events/LineupPublished.cs`; tests
`Events/LineupBuilderTests.cs`.

Algorithm (`LineupBuilder.Suggest(IReadOnlyList<(string Id, long? Power)>, int teams, int rows, int rowSize)
-> Lineup`): sort by power desc (unknown power last, by sign-up order); the top `teams` become captains, one per
team; the rest are dealt to teams in snake order (team 1..T, then T..1) so team totals stay close; within a team,
players are dealt to rows the same snake way; players beyond capacity go to the bench. Each placement carries a
reason (`captain-by-power`, `snake-team`, `bench-full`) shown to members.

- [ ] Tests: `Captains_are_the_strongest`, `Team_totals_are_balanced` (difference ≤ the weakest player's power for
      the sample), `Overflow_goes_to_bench`, `Unknown_power_goes_last`.
- [ ] Implement; commit.

### Task 9: Owner lineup editing and published page

Routes: `POST /admin/events/{id}/lineup/suggest`, `POST /admin/events/{id}/lineup/move` (governor, team, row,
captain), `POST /admin/events/{id}/lineup/publish|unpublish`; public `GET /sign-ups/{code}/lineup` (404 until
published; QR at `/sign-ups/{code}/lineup/qr.svg`).

- [ ] Tests: `Owner_suggests_adjusts_and_publishes`, `Lineup_page_hidden_until_published`, `Published_raises_event`.
- [ ] Implement; commit.

### Task 10: Attendance and reliability

`POST /admin/events/{id}/attendance` (per sign-up joined / no-show / clear); `SignupService.ReliabilityAsync(
IEnumerable<string> governorIds) -> IReadOnlyDictionary<string, Reliability(int Joined, int NoShow)>`; shown on the
owner event page next to each name once `EventReliabilityMinEvents` marked events exist, "—" otherwise.

- [ ] Tests: `Attendance_marks_and_reliability_counts`, `Reliability_hidden_below_threshold`.
- [ ] Implement; full suite; open PR B.
