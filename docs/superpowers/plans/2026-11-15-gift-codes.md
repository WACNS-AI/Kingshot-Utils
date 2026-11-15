# Gift codes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A public list of active Kingshot gift codes, fed by several owner-managed sources with a review queue (PR A),
then automatic redemption of every published code for registered governor IDs (PR B).

**Architecture:** Everything lives under `Kingshot-Utils/GiftCodes/`. Sources are rows in `gift_code_sources`; each
names a parser kind, and a parser is a pure `IGiftCodeParser` (HTML/JSON in, codes out). One `GiftCodeFetcher` does all
HTTP for sources (descriptive User-Agent, robots.txt, anti-bot detection, size and time limits). `GiftCodeCheckService`
runs one check and logs it; `GiftCodeJob` (a `BackgroundService` behind `IJobLeadership`) runs it on the owner's
interval. PR B adds `IGiftCodeRedeemer` (the Century Games call, behind an interface so tests use a fake handler),
`GiftCodePlayers` (registrations), `RedeemQueue` (per player per code rows, which is what makes runs resumable) and
`GiftCodeRedeemJob`. Controllers stay thin; settings live in `SiteSettings` (JSON row, applied without restart).

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, MySQL 8 via `IMySqlDb` (Dapper), xUnit + `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-15-pipeline-design.md` §2, §3 Step 2, §3A; main spec
`docs/superpowers/specs/2026-11-11-kingshot-utils-design.md` §7.13; phone notes in
`docs/superpowers/specs/2026-11-15-ideas-backlog.md` ("Phone UX patterns").

## Global Constraints

- Every setting below is an owner setting in admin, applied without restart, with the listed default. No game rule hardcoded.
- Owner-only admin pages (`[Authorize(Policy = AdminAuth.OwnerPolicy)]`); feature on/off through `FeatureCatalog`.
- UI strings only in `SharedResource.resx` and `SharedResource.ar.resx` (both, every key). Logical CSS properties.
- No inline `<script>`, no `on*=` handlers, no `javascript:` URLs. Missing values show "—". Times in UTC with
  `data-local` for local time.
- Never bypass captchas, Cloudflare, robots.txt or other access controls. A blocked source is marked unavailable.
- Only the official MightPulse API (`IMightPulseClient`) for player data. Fail-open when MightPulse is down.
- Tests never call the network: `SiteFactory` swaps the `gift-codes` and `gift-redeem` HttpClients for offline handlers.
- Migrations: PR A `0022_gift_codes`, PR B `0023_gift_code_redeem` (both added to `MigrationRunnerTests`).
  `0024` is reserved for event sign-ups; History moves to `0025`.

## Review Focus

1. A source page that changes layout and yields zero codes: the run marks the source "failed (no codes found)", not
   "ok", and nothing already published is ended. → Task A3 test `Section_parser_without_start_marker_finds_nothing`,
   Task A4 test `Empty_parse_counts_as_failed`.
2. The same code spelled in two cases by two sources (`VIP777` / `vip777`): one row, counted once as new and once as
   duplicate. → Task A4 test `Case_variants_are_one_code`.
3. A code the owner ended or rejected that a source keeps listing: it never comes back. → Task A4 test
   `Ended_and_rejected_codes_stay_down`.
4. The game service answers with HTML, a 429, or times out mid-run: the player's row stays retryable, the run pauses
   until the retry delay, nothing else on the site errors. → Task B4 tests `Rate_limited_answer_is_retried_later`,
   `Non_json_answer_is_failed_and_retried`.
5. A late registration while a run is in progress: the new ID gets every still-active code, once. → Task B4 test
   `Late_registration_gets_active_codes`.

---

# PR A — Gift codes: list, sources and review queue

Branch `feat/gift-codes-list` from `feat/ui-fixes-player-removal`, worktree `../ks-gift-codes`.

### Settings added in PR A (`SiteSettings`, admin page `/admin/gift-codes`)

| Property | Default | Meaning |
|---|---|---|
| `GiftCodeCheckEnabled` | `true` | The scheduled source check runs. |
| `GiftCodeCheckIntervalMinutes` | `60` | Minutes between checks (5–1440). |
| `GiftCodeAutoPublishAll` | `false` | Publish codes from untrusted sources too (no review queue). |
| `GiftCodeNewBadgeHours` | `48` | A code published within this many hours shows "New" (0–720). |
| `GiftCodeUnavailableRetryHours` | `24` | A source marked unavailable is tried again after this long (1–720). |
| `GiftCodeFetchTimeoutSeconds` | `20` | Per-source HTTP timeout (5–120). |
| `GiftCodeRedeemPageUrl` | `https://ks-giftcode.centurygame.com/` | The official redemption page linked from the list. |
| `GiftCodesIntro` | `null` | Optional owner text above the list; null shows the built-in localized line. |

Feature key `giftcodes.list` (audience `everyone`).

### Task A1: Schema, settings, feature key

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0022_gift_codes.sql`
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Access/FeatureCatalog.cs`,
  both resx (`Feature.giftcodes.list.Name/.Description`), `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs`

Tables:
- `gift_code_sources(id PK, name VARCHAR(80), url VARCHAR(500), kind VARCHAR(40), start_marker VARCHAR(120) NULL,
  end_marker VARCHAR(120) NULL, enabled BOOL, trusted BOOL, state ENUM('new','ok','failed','unavailable'),
  last_checked_utc, last_ok_utc, last_error VARCHAR(300) NULL, last_found INT NULL, created_utc)`.
  Seeded with the three verified defaults (see decisions): kingshot.net page (kind `kingshot-net`, trusted),
  Pocket Gamer (kind `section-list`, markers `Active Kingshot codes` / `Expired codes`, untrusted), Beebom
  (`section-list`, `All New Kingshot Codes` / `Expired Kingshot Codes`, untrusted).
- `gift_codes(id PK, code VARCHAR(40) UNIQUE (case-insensitive collation), status ENUM('pending','active','ended',
  'rejected','expired'), expires_utc NULL, first_seen_utc, published_utc NULL, ended_utc NULL, origin ENUM('owner',
  'source'), source_id NULL, found_by VARCHAR(400) NULL)`; index `(status, published_utc)`.
- `gift_code_runs(id PK, trigger_kind ENUM('schedule','manual'), started_utc, finished_utc NULL, sources_checked,
  sources_failed, sources_skipped, new_codes, duplicate_codes, expired_codes, details JSON NULL)`.

- [ ] Write the migration, add `0022_gift_codes` and the three tables to the drop list in `MigrationRunnerTests`.
- [ ] Add the settings above to `SiteSettings` and the feature to `FeatureCatalog`; resx keys in both files.
- [ ] Run `--filter "FullyQualifiedName~MigrationRunnerTests|FullyQualifiedName~AccessServiceTests|FullyQualifiedName~LocalizationTests"` → PASS.
- [ ] Commit `feat(gift-codes): schema, settings and feature key`.

### Task A2: Code store and domain event

**Files:** Create `Kingshot-Utils/GiftCodes/GiftCodeStore.cs`, `GiftCodes/GiftCodePublished.cs`;
Test `Kingshot-Utils.Tests/GiftCodes/GiftCodeStoreTests.cs`.

**Interfaces (produces):**
- `record GiftCode(long Id, string Code, GiftCodeStatus Status, DateTime? ExpiresUtc, DateTime FirstSeenUtc, DateTime? PublishedUtc, DateTime? EndedUtc, string Origin, string? FoundBy)`
- `enum GiftCodeStatus { Pending, Active, Ended, Rejected, Expired }`
- `record GiftCodePublished(long CodeId, string Code, DateTime? ExpiresUtc, DateTime OccurredUtc) : IDomainEvent`
- `GiftCodeStore(IMySqlDb, TimeProvider, IDomainEventPublisher)`:
  `Task<IReadOnlyList<GiftCode>> ActiveAsync(ct)` (status active, not past expiry, newest first),
  `PendingAsync`, `RecentInactiveAsync(int limit)`, `FindAsync(string code)`,
  `Task<AddResult> AddByOwnerAsync(string code, DateTime? expiresUtc)` (publishes at once; `AddResult` = Added | Duplicate | Invalid),
  `Task<SourceSighting> RecordFoundAsync(string code, DateTime? expiresUtc, long sourceId, string sourceName, bool publish)`
  (`SourceSighting` = New | Duplicate | Ignored), `ApproveAsync(long id)`, `RejectAsync(long id)`, `EndAsync(long id)`,
  `Task<int> ExpireDueAsync()` (active rows past `expires_utc` → expired, returns count),
  `static bool IsValidCode(string)` — 4–40 chars of `[A-Za-z0-9_-]`.
- Publishing (owner add, auto publish, approve) raises `GiftCodePublished` once.

- [ ] Tests: `Owner_add_publishes_and_raises_event`, `Duplicate_owner_add_is_reported`, `Source_find_from_untrusted_goes_to_review`,
  `Approve_publishes_once`, `Reject_and_end_hide_from_list`, `Expired_codes_leave_the_list`, `Case_variants_are_one_code`.
- [ ] Implement; tests PASS; commit `feat(gift-codes): code store and GiftCodePublished`.

### Task A3: Parsers

**Files:** Create `GiftCodes/Sources/IGiftCodeParser.cs`, `KingshotNetParser.cs`, `SectionListParser.cs`,
`HtmlText.cs`; Test `Kingshot-Utils.Tests/GiftCodes/ParserTests.cs` with saved fixtures
`Fixtures/giftcodes_kingshotnet.html`, `giftcodes_pocketgamer.html`, `giftcodes_beebom.html` (trimmed copies of the
real pages fetched 2026-11-15).

**Interfaces:**
- `record FoundCode(string Code, DateTime? ExpiresUtc)`
- `record SourceOptions(string? StartMarker, string? EndMarker)`
- `interface IGiftCodeParser { string Kind { get; } IReadOnlyList<FoundCode> Parse(string body, SourceOptions options, DateTimeOffset now); }`
- `GiftCodeParsers(IEnumerable<IGiftCodeParser>)` with `IGiftCodeParser? Find(string kind)` and `Kinds`.
- `HtmlText.Lines(string html)`: drops script/style/comments, turns block ends into line breaks, decodes entities,
  collapses whitespace.
- `kingshot-net`: lines between `Active Gift Codes` and the first line starting `Expired codes`; a code line is a lone
  token; the next line `Expires in N days` sets expiry `now.Date + N days, 23:59:59 UTC`, `No expiry announced` → null.
- `section-list`: lines between the start and end markers (case-insensitive, start required); the first token of a
  line (before ` :`, ` (`, ` -`, `&nbsp;`) when it is a valid code and not a common word list (`ACTIVE`, `EXPIRED`,
  `COPY`, ...).

- [ ] Tests: `KingshotNet_reads_active_codes_and_expiry` (VIP777 with expiry, FORTHEKINGDOM without; no expired codes),
  `PocketGamer_reads_active_section`, `Beebom_reads_active_section`, `Section_parser_without_start_marker_finds_nothing`.
- [ ] Implement; PASS; commit `feat(gift-codes): source parsers`.

### Task A4: Fetcher and check service

**Files:** Create `GiftCodes/Sources/GiftCodeFetcher.cs`, `GiftCodes/Sources/RobotsRules.cs`,
`GiftCodes/GiftCodeSourceStore.cs`, `GiftCodes/GiftCodeCheckService.cs`; Modify `Infrastructure/SiteFactory.cs` (offline
handler for HttpClient `gift-codes`); Test `GiftCodes/GiftCodeCheckTests.cs`, `GiftCodes/RobotsRulesTests.cs`.

**Interfaces:**
- `GiftCodeHttp.SourcesClient = "gift-codes"`; User-Agent `KingshotUtils/1.0 (+gift-code list; respects robots.txt)`.
- `record FetchResult(FetchOutcome Outcome, string? Body, int? HttpStatus, string? Error)`;
  `enum FetchOutcome { Ok, Failed, Unavailable }`.
- `GiftCodeFetcher(IHttpClientFactory, TimeProvider)`: `Task<FetchResult> FetchAsync(string url, TimeSpan timeout, ct)`.
  Unavailable when robots.txt disallows the path, on 401/403/451, or when the body looks like a challenge
  (`cf-chl`, `Just a moment...`, `captcha`, `Attention Required`). Failed on other non-2xx, 429, timeout, body over 3 MB.
  robots.txt is cached per host for 6 hours; a missing or unreadable robots.txt allows.
- `RobotsRules.Parse(string text).IsAllowed(string userAgentToken, string path)`: groups for `*` and `KingshotUtils`,
  longest-match Allow/Disallow.
- `GiftCodeSourceStore(IMySqlDb, TimeProvider)`: `AllAsync`, `AddAsync(name,url,kind,start,end,trusted)`,
  `SetEnabledAsync`, `SetTrustedAsync`, `RemoveAsync`, `ResetAsync(id)` (state → new), `RecordAsync(id, state, found, error)`.
- `GiftCodeCheckService(GiftCodeSourceStore, GiftCodeStore, GiftCodeParsers, GiftCodeFetcher, ISiteSettingsService, IMySqlDb, TimeProvider, ILogger)`:
  `Task<GiftCodeRun> RunAsync(string trigger, ct)` — skips disabled sources and unavailable ones newer than the retry
  hours; per source: fetch → parse → zero codes counts as failed ("no codes found"); every code goes through
  `RecordFoundAsync(publish: source.Trusted || settings.GiftCodeAutoPublishAll)`; then `ExpireDueAsync`; writes the run row
  with per-source details. `LastRunAsync()`, `RecentRunsAsync(int)`.

- [ ] Tests (fake handler): `Trusted_source_publishes_new_codes`, `Untrusted_source_queues_codes`,
  `Forbidden_source_is_marked_unavailable_and_skipped_next_run`, `Challenge_page_is_unavailable`,
  `Robots_disallow_marks_unavailable_without_fetching_page`, `Empty_parse_counts_as_failed`,
  `Ended_and_rejected_codes_stay_down`, `Run_log_counts_new_duplicate_expired`; RobotsRules unit tests.
- [ ] Implement; PASS; commit `feat(gift-codes): fetcher, robots.txt and check service`.

### Task A5: Background job

**Files:** Create `GiftCodes/GiftCodeJob.cs`; Modify `Program.cs`; Test `GiftCodes/GiftCodeJobTests.cs`.

- `GiftCodeJob(GiftCodeCheckService, ISiteSettingsService, TimeProvider, ILogger, IJobLeadership?) : BackgroundService`,
  wakes every 60 s (or on `RunNow()`), runs when enabled, leader, and `last run start + interval <= now`.
  `internal Task<bool> TickAsync(DateTimeOffset now, ct)`.
- [ ] Tests: `Tick_runs_when_due_and_not_before`, `Tick_does_nothing_when_disabled`.
- [ ] Implement, register (singleton + hosted), PASS, commit `feat(gift-codes): scheduled check`.

### Task A6: Public page and nav

**Files:** Create `Controllers/GiftCodesController.cs`, `Views/GiftCodes/Index.cshtml`; Modify `_Layout.cshtml` (nav item
`gift-codes` after events, so it sits in "More" on phones; hidden when the feature is hidden), `site.css`;
Test `GiftCodes/GiftCodesPageTests.cs`.

- Route `/gift-codes`, `[RequireFeature("giftcodes.list")]`. Card per code: code in a large mono font, `_CopyButton`,
  "New" chip when published within the badge hours, expiry date in UTC with `data-local`, or "—"; link to the official
  page (`rel="noopener"`); empty state text.
- [ ] Tests: `Lists_active_codes_with_copy_and_new_badge`, `Missing_expiry_shows_dash`, `Hidden_feature_is_404_and_not_in_nav`, `Arabic_page_renders`.
- [ ] Implement; PASS; commit `feat(gift-codes): public codes page`.

### Task A7: Owner admin page

**Files:** Create `Controllers/AdminGiftCodesController.cs`, `Views/AdminGiftCodes/Index.cshtml`; Modify `_AdminNav.cshtml`;
Test `GiftCodes/AdminGiftCodesPageTests.cs`.

Routes under `/admin/gift-codes`: `GET ""`, `POST settings`, `POST codes` (add), `POST codes/{id}/end`,
`POST codes/{id}/approve`, `POST codes/{id}/reject`, `POST sources` (add), `POST sources/{id}/enable|disable|trust|untrust|retry|remove`,
`POST run`. Redirect with `?done=` / `?error=` codes like the removals page. Sections: settings, review queue, active
codes + add form, sources table (state, last checked, last error, found), run log (last 20).
- [ ] Tests: `Requires_owner`, `Owner_adds_and_ends_a_code`, `Owner_approves_a_queued_code`, `Owner_manages_sources`,
  `Settings_validate_and_save`, `Run_now_writes_a_log_row` (fake handler).
- [ ] Implement; PASS; commit `feat(gift-codes): admin page`.

### Task A8: Docs and PR

- [ ] Update `docs/superpowers/plans/2026-11-14-history.md`: migration `0025`.
- [ ] Record decisions in `decisions.md` (repo root).
- [ ] CSharpier, full suite, push, `gh pr create --base feat/ui-fixes-player-removal`.

---

# PR B — Gift codes: auto-redeem

Branch `feat/gift-codes-redeem` from `feat/gift-codes-list`, worktree `../ks-gift-redeem`.

### Protocol (facts from Judson-web/kingshot-auto-redeemer and AnyoneClown/kingshot-explorer, read 2026-11-15)

- `POST https://kingshot-giftcode.centurygame.com/api/gift_code`, form-encoded `fid`, `cdk`, `kid`, `time` (unix
  seconds) and `sign` = lowercase hex MD5 of the other fields sorted by name as `k=v&k=v` followed by the salt the
  official web client ships publicly. Both repos pace one request per 2 s (≈30/min).
- JSON answer `{code, msg, err_code}`. `code == 0` or `msg SUCCESS` → success; `SAME TYPE EXCHANGE` / `40011` → success;
  `RECEIVED` / `40008` → already redeemed; `ROLE NOT EXIST` / `40001 ... NOT EXIST` / `40020` / `USER INFO ERROR` → invalid ID;
  `TIME ERROR` / `40007`, `CDK NOT FOUND` / `40014`, `USED` / `40005` → code is dead for everyone (rejected by the game,
  and the code is ended); `TOO FREQUENT` / `40019`, `TIMEOUT RETRY`, HTTP 429/5xx, non-JSON, timeout → retry later;
  any message mentioning a captcha → needs manual redemption (never solved); anything else → rejected by the game.
- `kid` is the player's kingdom, read from MightPulse at registration (and refreshed by roster sync).

### Settings added in PR B (`/admin/gift-codes`, "Auto-redeem" section)

| Property | Default |
|---|---|
| `GiftRedeemEnabled` | `true` (nothing happens until IDs are registered) |
| `GiftRedeemPerMinute` | `30` (1–60) |
| `GiftRedeemMaxRetries` | `3` (0–10) |
| `GiftRedeemRetryDelayMinutes` | `10` (1–1440) |
| `GiftRedeemPauseAfterInvalid` | `3` (1–20) |
| `GiftRedeemWhoMayRegister` | `anyone` (`anyone` / `home-kingdom` / `home-alliance`) |
| `GiftRedeemAlliances` | `[]` extra alliance tags counted as "home alliance(s)" |
| `GiftRedeemSyncAlliances` | `[]` alliances (`kid:TAG`) synced on schedule |
| `GiftRedeemSyncHours` | `24` |
| `RecaptchaEnabled` | `false`; `RecaptchaSiteKey` / `RecaptchaSecret` (secret stored encrypted via `SecretProtector`), `RecaptchaMinScore` `0.5` |

Feature key `giftcodes.redeem` (`everyone`).

### Task B1: Schema and players

`0023_gift_code_redeem.sql`: `gift_code_players(governor_id PK, kid, nickname, alliance_tag, source ENUM('self','owner','sync'),
paused BOOL, paused_reason, invalid_count, created_utc, updated_utc)`, `gift_code_redemptions(code_id, governor_id, status
ENUM('queued','success','already','invalid_id','rejected','failed','manual'), attempts, next_attempt_utc, last_message,
updated_utc, PK(code_id, governor_id))`.
`GiftCodePlayers`: `RegisterAsync(governorId, source)` (MightPulse lookup, fail-open: unknown kingdom kept null and filled
later; enforces who-may-register; removed players allowed), `RemoveAsync`, `StatusAsync(governorId)`,
`BulkRegisterAllianceAsync(kid, tag)`. Registration enqueues every active code (late registrations).
Tests: register valid/invalid/MightPulse-down/home-kingdom-only/removed-player.

### Task B2: Redeemer

`IGiftCodeRedeemer.RedeemAsync(fid, kid, code, ct) → RedeemAnswer(RedeemOutcome, string? Message)`; `CenturyGamesRedeemer`
over HttpClient `gift-redeem` with the protocol above. Unit tests with `FakeHttpHandler` for each answer class and the
sign (known vector computed from the documented algorithm).

### Task B3: Queue and job

`RedeemQueue` enqueues (codes × players) on `GiftCodePublished` and on registration; `GiftCodeRedeemJob` takes due rows
oldest first, paced to `GiftRedeemPerMinute`, writes each result at once (resumable), retries `failed` up to max with the
delay, pauses a player after N invalid results, ends a code on a global rejection, stops the batch on a rate-limit
answer. Isolated: exceptions are logged and never reach requests.

### Task B4: Tests for the run

`Rate_limited_answer_is_retried_later`, `Non_json_answer_is_failed_and_retried`, `Late_registration_gets_active_codes`,
`Invalid_ids_pause_after_threshold`, `Dead_code_is_ended_for_everyone`, `Captcha_answer_needs_manual`, `Run_resumes_after_restart`.

### Task B5: Pages

Public `/gift-codes/me`: register form (reCAPTCHA when on), status per ID (claimed codes marked on the board), "Redeem
this code now" for one code, "Remove my ID". Admin: auto-redeem settings, registered players (pause/unpause/remove),
bulk-register alliance, scheduled sync, run progress per code, estimated run time (players × active codes ÷ per minute).
`RecaptchaValidator` (verify `https://www.google.com/recaptcha/api/siteverify`, fail closed when on, skipped when off).

### Task B6: Roster sync

`GiftCodeRosterSync` job: every `GiftRedeemSyncHours`, reads each chosen alliance through `IMightPulseClient`
(background priority), registers new members (`source = sync`).

### Task B7: PR

Decisions, CSharpier, full suite, `gh pr create --base feat/gift-codes-list`.
