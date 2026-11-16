# Free Data Sources Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> **As built (2026-11-16), differs from the plan below:**
> - **No game player lookup.** `POST kingshot-giftcode.centurygame.com/api/player` answers 404 to a signed request (the route
>   exists in the official page's script, but a plain server request is not accepted), and the open-source redeemers use
>   MightPulse for lookups too. PR A was dropped; the "two methods" are the MightPulse API and the MightPulse website.
> - **Both on by default and never paused** (owner's decision): no circuit breaker on the website. Every website read,
>   failures included, is a row in `api_calls` (no key, `error` starting with `site`).
> - **Kingdoms are not read from the website** (its answer has 2 of the 26 boards the stored copy keeps).
> - Settings live on Admin → API usage → Data sources (not a separate page).

**Goal:** Spend fewer MightPulse API calls by first trying two free sources, each switched on or off in admin: (A) the game's own player lookup and (B) the JSON behind MightPulse's public website.

**Architecture:**
- (A) `GamePlayerLookup` calls the same Century Games backend as `CenturyGamesRedeemer` (`/api/player`, same MD5 signing, same pacer). Gift-code registration uses it in place of MightPulse.
- (B) `MightPulseSiteSource` reads `https://mightpulse.com/api/*` (the JSON the public site's own pages load) and maps it to the existing DTOs. `ResilientMightPulseClient.Run` tries it just before taking an API-key lease. A good answer is saved and served exactly like an API answer, and any miss falls through to the API unchanged.
- Each source has its own on/off setting, rate limit and circuit breaker. Both are **off by default**, so merging changes nothing until the owner turns them on.

**Tech Stack:** ASP.NET Core (.NET 10), System.Text.Json, xUnit, `SiteFactory` + MySQL test databases.

**Spec:** This conversation (2026-11-16). The owner asked for both options, each configurable to turn on or off, done in a worktree. Findings it relies on:
- Game backend: `CenturyGamesRedeemer` (`Kingshot-Utils/GiftCodes/Redeem/GiftCodeRedeemer.cs`) already signs requests for `/api/gift_code`. Community projects use `/api/player` with the same signing.
- MightPulse site (checked live 2026-11-16): pages are client-rendered and load JSON. These calls were seen on `/kingdom/1`:
  - `GET /api/kingdoms/{kid}?players=100&alliances=100`
  - `GET /api/kvk/scores/{kid}`
  - `GET /api/kingdoms/{kid}/appointments`
  - `GET /api/stats`
- The site's script (`/static/app.js`) also names these routes:
  - `/api/players/`, `/api/alliances/`, `/api/alliances/lookup?`
  - `/api/kingdoms?`, `/api/leaderboards/home?players=200&alliances=200`
  - `/api/search?`, `/api/compare?a=`
- `robots.txt` for `*`: `Allow: /`, and disallows only `/admin`, `/api/admin`, `/api/crawl`, `/api/cluster`, `/kingdom-ads/`, `/blog/kingdom-transfer-ads`. No terms of service are published. The privacy page says "We use those logs to run the site and to block abuse".
- The site's free tier refreshes a profile at most every 10 minutes.
- **Not yet known:** the JSON shape of each route. Task 1 records fixtures before any mapper is written.

## Global Constraints

- Every rule lives in `SiteSettings` and is editable in admin. Nothing is hardcoded.
- New settings and their defaults:
  - `GameLookupEnabled = false`
  - `GameLookupEndpoint = "https://kingshot-giftcode.centurygame.com/api/player"`
  - `SiteSourceEnabled = false`
  - `SiteSourceBaseUrl = "https://mightpulse.com"`
  - `SiteSourcePerMinute = 20`
  - `SiteSourceKinds = ["player", "alliance", "kingdom", "kvk_scores"]`
  - `SiteSourceMaxAgeMinutes = 30`
  - `SiteSourceRespectRobots = true`
  - `SiteSourceFailuresBeforePause = 5`
  - `SiteSourcePauseMinutes = 60`
- Game lookups share `IRedeemPacer` and `GiftRedeemPerMinute` with redemption. The two never exceed that limit together.
- User-Agent for both: `KingshotUtils/1.0 (alliance gift-code helper)`. This is the same string the redeemer sends. It names no person or email address.
- A free-source answer never replaces a stored copy with less data. Partial game answers never go through `Run` or `SaveAsync`.
- The player removal list applies to free-source data exactly as it does to API data.
- One PR per feature, never merged by Claude:
  - PR A, `feat/game-player-lookup`, covers Tasks 0–2, based on `main`.
  - PR B, `feat/mightpulse-site-source`, covers Tasks 3–7 and is stacked on PR A because both edit `SiteSettings` and the admin page.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <Name> -- xUnit.MaxParallelThreads=2`. Run the full suite once on the top branch at the end.

## Review Focus

1. **Site answer older than the API would give.** A Refresh-button or crawler call (`refresh: true`) must not accept a site copy older than `SiteSourceMaxAgeMinutes`. It falls through to the API. *Test in Task 5.*
2. **Site blocks us** (403, 429, a Cloudflare HTML challenge instead of JSON). After `SiteSourceFailuresBeforePause` failures in a row, the source pauses for `SiteSourcePauseMinutes`, and every call in the meantime goes to the API with no added delay. *Test in Task 4.*
3. **Site JSON changes shape.** If a required field is missing (no `kid` or nickname for a player), the result is a miss and is never saved as Ok. An empty DTO saved over a good stored copy would blank pages. *Test in Task 3.*
4. **Game lookup says "no such player", but MightPulse knows them** (kingdom mismatch, or game service glitch). Registration must not reject on the game's word alone: game NotFound falls back to the MightPulse path. *Test in Task 2.*
5. **Alliance-restricted registration** (`GiftRedeemAllianceTags` set). The game answer has no alliance, so the alliance check must still use MightPulse or the stored copy, never treat "no alliance" as "not allowed". *Test in Task 2.*

---

### Task 0: Worktree and branch

- [ ] **Step 1: Create the worktree from main**

```bash
git fetch origin
git worktree add .claude/worktrees/free-sources -b feat/game-player-lookup origin/main
```

- [ ] **Step 2: Copy this plan into the worktree and commit it**

```bash
cp docs/superpowers/plans/2026-11-16-free-data-sources.md .claude/worktrees/free-sources/docs/superpowers/plans/
cd .claude/worktrees/free-sources && git add docs/superpowers/plans/2026-11-16-free-data-sources.md && git commit -m "docs: plan for free data sources"
```

All later commands run inside `.claude/worktrees/free-sources`.

### Task 1: Record real answers as fixtures

The mappers must be written against real JSON, not guesses. This task needs live network access to both services. If the permission check blocks it, ask the owner to run the commands and paste the files.

**Files:**
- Create: `Kingshot-Utils.Tests/Fixtures/game_player.json`, `game_player_notfound.json`
- Create: `Kingshot-Utils.Tests/Fixtures/site_player.json`, `site_alliance.json`, `site_kingdom.json`, `site_kvk_scores.json`, `site_challenge.html`
- Create: `docs/mightpulse-site-api.md`. This is one table: route → fields we use → the DTO property each maps to → the age/freshness field, if any.

- [ ] **Step 1:** Call `POST {GameLookupEndpoint}` for one known governor ID and one made-up ID. Use form fields `fid`, `time`, `sign`, signed by `CenturyGamesRedeemer.SignedFields`, without `cdk`/`kid`. Save both bodies.
- [ ] **Step 2:** `GET` each site route once, with the Global Constraints User-Agent:
  - `/api/players/{a known governor id}`
  - `/api/alliances/lookup?` (find its query parameters in `app.js`)
  - `/api/kingdoms/1?players=100&alliances=100`
  - `/api/kvk/scores/1`

  Save each body. Also record whether the answer carries a timestamp/age, and any `Retry-After` / `X-RateLimit-*` headers.
- [ ] **Step 3:** Save one non-JSON answer as `site_challenge.html`. Any HTML page will do; it stands in for a Cloudflare challenge.
- [ ] **Step 4:** Write `docs/mightpulse-site-api.md`. Mark every DTO property a route does **not** provide. Task 3 uses this to decide each route's "required" fields.
- [ ] **Step 5: Commit**

```bash
git add Kingshot-Utils.Tests/Fixtures/game_player*.json Kingshot-Utils.Tests/Fixtures/site_* docs/mightpulse-site-api.md
git commit -m "test: record game and MightPulse-site answers as fixtures"
```

### Task 2: Game player lookup + gift-code registration uses it (PR A)

**Files:**
- Create: `Kingshot-Utils/GiftCodes/Redeem/GamePlayerLookup.cs`
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs` (new section `// ---- free data sources (Admin → Free sources) --`, with the `GameLookup*` settings)
- Modify: `Kingshot-Utils/GiftCodes/Redeem/GiftCodePlayers.cs:150-175` and `:215-245`
- Modify: `Kingshot-Utils/Program.cs:210` (register the lookup)
- Create: `Kingshot-Utils/Controllers/AdminFreeSourcesController.cs` and `Views/AdminFreeSources/Index.cshtml`. Copy the `AdminGiftRedeemController` form/save pattern (a `…SettingsForm.From(s)` record and `s with { … }` on save). Link the page from the admin nav next to Auto-redeem.
- Test: `Kingshot-Utils.Tests/GiftCodes/GamePlayerLookupTests.cs`, plus additions to `RedeemPagesTests.cs` and the admin page tests

**Interfaces:**
- Produces:

```csharp
public sealed record GamePlayer(string Fid, string NickName, int Kid, int? FurnaceLevel, string? AvatarUrl);
public enum GameLookupStatus { Found, NotFound, Failed, Disabled }
public sealed record GameLookupAnswer(GameLookupStatus Status, GamePlayer? Player);
public interface IGamePlayerLookup { Task<GameLookupAnswer> LookupAsync(string fid, CancellationToken ct); }
public sealed class GamePlayerLookup(IHttpClientFactory http, ISiteSettingsService settings, IRedeemPacer pacer, TimeProvider time) : IGamePlayerLookup
```

  It uses the `CenturyGamesRedeemer.ClientName` HttpClient and `CenturyGamesRedeemer.Timeout`. Make `SignedFields` take an optional `cdk`/`kid`, or add an overload: one signing routine, not two.

- [ ] **Step 1: Write failing tests** in `GamePlayerLookupTests`, using a stub `HttpMessageHandler` that serves the Task 1 fixtures:
  - `Found_maps_nickname_kid_level_avatar`: answers `Found` with the fixture's exact values.
  - `Unknown_id_is_NotFound`: the `game_player_notfound.json` body gives `NotFound`.
  - `Timeout_or_500_is_Failed`
  - `Disabled_setting_makes_no_request`: `GameLookupEnabled = false` gives `Disabled`, and the handler saw 0 requests.
  - `Waits_for_pacer_turn`: the fake pacer records 1 `WaitTurnAsync(GiftRedeemPerMinute)` call.
- [ ] **Step 2:** Run `--filter GamePlayerLookupTests`. Expected: FAIL (type missing).
- [ ] **Step 3:** Implement `GamePlayerLookup`. Map NotFound from the same answer codes `Interpret` already treats as `InvalidId`.
- [ ] **Step 4: Write failing tests** for registration (in `RedeemPagesTests` or a new `GiftCodePlayersGameLookupTests`):
  - `Register_uses_game_lookup_and_spends_no_api_call`: lookup on, game Found. Registered with that kid and nickname, and `FakeMightPulseClient` saw 0 player calls.
  - `Game_notfound_falls_back_to_mightpulse` (Review Focus 4): game NotFound, MightPulse Ok. Registered.
  - `Game_failed_falls_back_to_mightpulse`
  - `Alliance_restricted_registration_still_checks_mightpulse` (Review Focus 5): `GiftRedeemAllianceTags = ["ABC"]`, game Found in the home kingdom. MightPulse is asked, and its alliance decides.
  - `Kingdom_restricted_registration_uses_game_kid`: home kingdom set, tags empty, game kid ≠ home. `NotAllowed`, and 0 MightPulse calls.
  - `Lookup_off_behaves_as_before`
- [ ] **Step 5:** In `GiftCodePlayers`, add a private `ResolveAsync(governorId, ct)` returning `(int? Kid, string? Nick, string? Tag, bool NotFound, PlayerDto? Full)`. Both the public-register path and the owner-add path call it.
  - Game Found and no alliance tags configured → use the game data.
  - Otherwise → the existing MightPulse call.

  `MayRegisterAsync` gets a kid/tag overload so it can judge game data.
- [ ] **Step 6:** Admin page test `FreeSources_page_saves_game_lookup_settings`: post the form, then `SiteSettings` has the new values.
- [ ] **Step 7:** Run `--filter "GamePlayerLookup|RedeemPages|GiftCodePlayers|AdminFreeSources"`. Expected: PASS.
- [ ] **Step 8: Commit, push, open PR A** against `main`. The PR body says: off by default; the owner turns it on in Admin → Free sources; it shares the ~30/min redemption limit.

### Task 3: Site JSON → DTO mappers (PR B starts)

- [ ] **Step 0:** Branch from PR A:

```bash
git checkout -b feat/mightpulse-site-source
```

**Files:**
- Create: `Kingshot-Utils/MightPulse/Site/SiteJson.cs` (private records shaped like the Task 1 fixtures)
- Create: `Kingshot-Utils/MightPulse/Site/SiteMapper.cs`
- Test: `Kingshot-Utils.Tests/MightPulse/SiteMapperTests.cs`

**Interfaces:**
- Produces:

```csharp
public static class SiteMapper
{
    public static PlayerDto? Player(string json);          // null = unreadable or missing a required field
    public static AllianceDto? Alliance(string json);
    public static KingdomDetailDto? Kingdom(string json);
    public static KvkScoresDto? KvkScores(string json);
    public static DateTimeOffset? DataTime(string json);   // the answer's own "as of" time, if the route has one
}
```

  "Required" per route is exactly the fields `docs/mightpulse-site-api.md` marks as used. For a player that means at least governor id, nickname and kid.

- [ ] **Step 1: Failing tests**, one per route:
  - `Player_fixture_maps_to_dto`, asserting the fixture's governor id, nickname, kid, power and alliance abbr. The other three routes follow the same pattern.
  - `Missing_required_field_returns_null` (Review Focus 3): the player fixture with `kid` removed gives null.
  - `Html_body_returns_null`: `site_challenge.html` gives null for all four.
- [ ] **Step 2:** Run `--filter SiteMapperTests`. Expected: FAIL.
- [ ] **Step 3:** Implement with `MightPulseJson` options. Never throw on bad input; return null.
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(site-source): map MightPulse site JSON to our DTOs`.

### Task 4: `MightPulseSiteSource`: fetch, pace, robots, pause

**Files:**
- Create: `Kingshot-Utils/MightPulse/Site/MightPulseSiteSource.cs`
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs` (the `SiteSource*` settings in the Free sources section)
- Modify: `Kingshot-Utils/MightPulse/MightPulseServiceCollectionExtensions.cs` (HttpClient `"mightpulse-site"`, singleton source)
- Test: `Kingshot-Utils.Tests/MightPulse/MightPulseSiteSourceTests.cs`

**Interfaces:**
- Consumes: `SiteMapper` (Task 3), `RobotsRules.Parse(text, "KingshotUtils")`, `CircuitBreaker(time, threshold, coolDown)`.
- Produces:

```csharp
public interface IMightPulseSiteSource
{
    /// Null = not handled (off, kind not enabled, paused, robots says no, failed, unreadable): caller uses the API.
    Task<MightPulseResult<T>?> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct);
}
public sealed class MightPulseSiteSource(IHttpClientFactory http, ISiteSettingsService settings, TimeProvider time, ILogger<MightPulseSiteSource>? logger = null) : IMightPulseSiteSource
public SiteSourceStats Stats { get; }   // record SiteSourceStats(int ServedToday, int FailedToday, bool Paused, DateTimeOffset? PausedUntil)
```

  Resource → route:
  - `PlayerResource` (GovernorId only) → `/api/players/{id}`
  - `AllianceResource` → `/api/alliances/lookup?…` (query from Task 1)
  - `KingdomResource` → `/api/kingdoms/{kid}?players=100&alliances=100`
  - `KvkScoresResource` → `/api/kvk/scores/{kid}`
  - Anything else → null

  Ok result:
  - `AgeSeconds` = now − `SiteMapper.DataTime` (0 if none)
  - `FreeCall: true`
  - `ErrorCode: "site"`

  The site's 404 maps to `MightPulseStatus.NotFound`. The caller still double-checks NotFound with the API; see Task 5.

- [ ] **Step 1: Failing tests** with a stub handler:
  - `Off_by_default_makes_no_request`
  - `Kind_not_in_SiteSourceKinds_returns_null`
  - `Player_ok_returns_mapped_result_marked_site`
  - `Robots_disallow_returns_null`: robots.txt disallows `/api/players/`. Null, and no player request. Robots is fetched once per hour, not per call.
  - `Robots_ignored_when_setting_off`
  - `Pauses_after_failures_then_resumes` (Review Focus 2): 5× 403 → paused. The next call returns null with 0 requests. After the clock passes 60 min, it requests again.
  - `Html_challenge_counts_as_failure`
  - `Paced_to_SiteSourcePerMinute`: 3 calls at 20/min → the fake clock advances ≥ 6 s.
- [ ] **Step 2:** Run `--filter MightPulseSiteSourceTests`. Expected: FAIL.
- [ ] **Step 3:** Implement.
  - Pacing: copy the `RedeemPacer` shape (own instance, own `SemaphoreSlim`).
  - The breaker is rebuilt when `SiteSourceFailuresBeforePause` or `SiteSourcePauseMinutes` changes.
  - Paused, robots-blocked and HTML answers do not wait for the pacer.
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(site-source): fetch MightPulse site JSON with pacing, robots and auto-pause`.

### Task 5: Plug the site source into `ResilientMightPulseClient.Run`

**Files:**
- Modify: `Kingshot-Utils/MightPulse/ResilientMightPulseClient.cs`
  - Constructor: add an optional `IMightPulseSiteSource? siteSource = null` parameter at the end.
  - `Run`: insert the site check after the bot check (line ~287) and before the lease loop.
- Test: `Kingshot-Utils.Tests/MightPulse/ResilientSiteSourceTests.cs`, using `FakeMightPulseClientFactory` and a fake `IMightPulseSiteSource`

Rules inside `Run`:
- Site Ok, and either `!refresh` or `AgeSeconds <= SiteSourceMaxAgeMinutes*60` → go through the **same** post-call switch the API result uses (save, cache, clear negative). `keyId` is null. Record in `callLog` with `KeyId = null`, `ErrorCode = "site"`.
- Site NotFound → do **not** trust it alone. Fall through to the API (a player can be new to the site's copy).
- Anything else (null, too old for a refresh) → the existing lease loop, unchanged.
- `resource.Transient` (alliance members) is never sent to the site.

- [ ] **Step 1: Failing tests:**
  - `Site_ok_is_served_saved_and_spends_no_key`: the factory saw 0 calls, and `StoredResourceStore` has the copy.
  - `Refresh_rejects_site_copy_older_than_max_age` (Review Focus 1): site age 45 min, setting 30 → the API is called and its answer is served.
  - `Refresh_accepts_fresh_site_copy`
  - `Site_notfound_still_asks_api`
  - `Site_null_uses_api_unchanged`
  - `Cached_only_mode_does_not_ask_site`: the existing `cached_only` early return stays first.
  - `Removed_player_from_site_is_hidden_like_api` (Global Constraints): reuse the setup from `PlayerRemovalsTests`. A removed governor served by the site shows the same as when served by the API.
- [ ] **Step 2:** Run `--filter ResilientSiteSourceTests`. Expected: FAIL.
- [ ] **Step 3:** Implement. Pull the post-call switch into a private `FinishAsync<T>(resource, key, result, keyId, refresh, userId)` so the API path and the site path share it.
- [ ] **Step 4:** Run `--filter "ResilientSiteSource|ResilientMightPulseClient|MightPulseCache|RefreshOnView|BackgroundRefresh"`. Expected: PASS. The old tests show the API path is unchanged.
- [ ] **Step 5:** Commit: `feat(site-source): try the MightPulse site before spending an API key`.

### Task 6: Admin → Free sources: site settings and savings

**Files:**
- Modify: `AdminFreeSourcesController.cs`, `Views/AdminFreeSources/Index.cshtml` (from Task 2)
- Modify: `Kingshot-Utils/Controllers/AdminUsageController.cs` and its view: one line "Answered free today: game N · site N"
- Test: the admin page tests file used in Task 2

- [ ] **Step 1: Failing tests:**
  - `FreeSources_page_saves_site_settings`: every `SiteSource*` field round-trips, and `SiteSourceKinds` comes from checkboxes.
  - `FreeSources_page_shows_paused_until`: the fake source's `Stats.Paused` shows the time.
  - `Usage_page_shows_free_answers_today`
  - `Free_sources_page_is_admin_only`: anonymous → redirect to sign-in, like the other admin pages.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement. Add a `GameLookupStats` counter to `GamePlayerLookup`, the same shape as `SiteSourceStats`, so the usage line has both numbers. Under the site toggle, add one line of help text: "Off by default. MightPulse may block this; the site pauses itself after repeated refusals."
- [ ] **Step 4:** Run. Expected: PASS.
- [ ] **Step 5:** Commit: `feat(site-source): admin settings and free-answer counts`.

### Task 7: Verify and open PR B

- [ ] **Step 1:** Run the full suite once in the background, on this top branch:

```bash
dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2
```

  Expected: all pass. Report any failure with its output.
- [ ] **Step 2:** Run the site locally (the `run` skill), turn both sources on in Admin → Free sources, and check:
  - `/kingdom/1`, one player page and one gift-code registration all render.
  - Admin → API usage shows free answers going up.
  - The key-pool remaining count did not move for those views.
- [ ] **Step 3:** Push and open PR B with base `feat/game-player-lookup`. The PR body:
  - says it depends on PR A;
  - says it is off by default;
  - states the risk plainly: MightPulse can block the server's IP. A block would hit the website only, not the API keys (it is a different host and sends no key), but say that this is not guaranteed.
