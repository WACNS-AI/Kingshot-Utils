# Phase 1 — Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the empty ASP.NET Core MVC template into a public, bilingual (EN/AR) Kingshot site. It covers player, alliance, kingdom, leaderboard, KvK and event pages backed by the MightPulse API, plus an owner-only admin page, and sets up the service and domain-event seams later phases and the Discord bot build on.

**Architecture:** One ASP.NET Core MVC app (`Kingshot-Utils`, C#, .NET 10).
- **API access:** all MightPulse access goes through `IMightPulseClient`. A raw HTTP client is wrapped by a resilient decorator that handles the quota budget, a circuit breaker, a memory cache and a stale fallback.
- **Business logic:** lives in feature services (`Features/<Name>/<Name>Service.cs`). Controllers stay thin and only map service results to views.
- **Storage:** MySQL 8 through `IMySqlDb`, a modernized port of the user's own `MySQL_Connection` foundation (MySqlConnector + Dapper, with deadlock retry). Schema changes are numbered `.sql` migrations. It holds site settings and the admin credential.
- **Localization:** `IStringLocalizer<SharedResource>`, with RTL layout for Arabic.
- **Seams for later:** a global "site access" authorization policy (allows everyone for now) and an in-process domain-event publisher.

**Tech Stack:** C# / .NET 10, ASP.NET Core MVC + Razor, MySQL 8 + MySqlConnector 2.6.x + Dapper 2.1.x, Bootstrap 5 (already in `wwwroot/lib`, including `bootstrap.rtl.min.css`), xUnit, `Microsoft.AspNetCore.Mvc.Testing`, Docker.

**Spec:** `docs/superpowers/specs/2026-11-11-kingshot-utils-design.md`. Phase 1 = §8A item 1. It covers §6, §7.1–7.7, §7.15 (phase-1 parts), §7.18 seams, §7A, §7B and §8.

## Global Constraints

- Target `net10.0`. Root namespace stays `Kingshot_Utils`. Project folder `Kingshot-Utils/`. Tests go in `Kingshot-Utils.Tests/`, added to `Kingshot-Utils.slnx`.
- **Language:** C#. Use the existing MVC project. Do not convert it to Razor Pages, Blazor or a SPA (user decision).
- **API base URL:** `https://api.mightpulse.com/v1`, configured at `MightPulse:BaseUrl`.
- **API key:**
  - Lives at config `MightPulse:ApiKey`: user-secrets in development, environment variable `MightPulse__ApiKey` in production.
  - Sent as `Authorization: Bearer <key>`.
  - Never rendered to a view, logged, committed or stored in the database.
- **HTTP behaviour:** every outgoing request sends `User-Agent: KingshotUtils/1.0 (+self-hosted)`. HttpClient timeout is **75 s**.
- **Limits:** Mighty tier, 120 req/min and 10,000 req/day (the day resets 00:00 UTC). Honour `Retry-After` on 429 and 202.
- **Data sources:**
  - Never call `mightpulse.com` website endpoints. Only `api.mightpulse.com/v1`.
  - Never show `online`, `last_active_at` or `last_login` as activity. Leave them out of the views.
- **Localization:**
  - Every user-visible string comes from `Resources/SharedResource.resx` (English) and `SharedResource.ar.resx` (Arabic).
  - Arabic renders `<html dir="rtl" lang="ar">` with `bootstrap.rtl.min.css`.
  - Game names (nicknames, alliance names) render with `dir="auto"`.
- **Owner access:**
  - Admin pages need the owner cookie (scheme `"Admin"`, policy `"Owner"`).
  - The initial password comes from `Admin:InitialPassword`. A hash stored in the DB, once set, takes precedence.
- **Database:** MySQL 8.0+.
  - The connection string is `ConnectionStrings:Default`, from user-secrets in development and the environment variable `ConnectionStrings__Default` in production. Never commit it.
  - The database uses the `utf8mb4` charset and `utf8mb4_0900_ai_ci` collation on every table, so Arabic and emoji nicknames round-trip.
  - Pending `Data/Migrations/NNNN_*.sql` files are applied at startup by `MigrationRunner`. Never edit an applied migration; add a new one.
  - All SQL is parameterized (Dapper parameters). Never build SQL by concatenating strings. Values are stored raw, not HTML-encoded.
  - Tests use `ConnectionStrings:TestServer`, a server-level connection with rights to `CREATE`/`DROP DATABASE`. Each test factory creates its own `kingshot_test_<guid>` database and drops it on dispose.
- **Mobile:** every page must be usable at 360 px width with no horizontal page scroll. Wide tables go inside `.table-responsive`.
- **Times:** times are stored and computed in UTC and displayed in the viewer's local time via `<time datetime="…" data-local>` plus `site.js`. A UTC clock sits in the header.
- **Visual design (Impeccable, chosen 2026-11-12): "Chronicle Thread".**
  - The authority is the direction contract in `.impeccable/surfaces/kingshot-utils-views-home-index-cshtml.md`. The approved first-viewport sketch is `.impeccable/mocks/decision/assigned.html`. Product truth is in `PRODUCT.md`.
  - Every UI task (7, 9–14) builds in that world:
    - woad-indigo shell and bottom tab bar on phones
    - linen ground
    - wool-colour data series, with one fixed colour per alliance
    - dashed "stitch" rules only on woven elements
    - Readex Pro (Latin and Arabic)
    - tables at one type size
    - capacities drawn as fill against a limit
  - Bootstrap stays, restyled through CSS custom properties in `wwwroot/css/site.css`. No stock-looking components.
  - Before any UI edit, read `C:/Users/ABU-LAYLA/.claude/skills/impeccable/reference/craft-floor.md`.
  - Never copy the direction contract text into views, comments or served files.
- **Commits:** end every commit message with:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01PBL5XPVEfNXfRkMbxNTMZk
  ```

## Review Focus

1. **Alliance tags with special characters** (`[A&B]`, spaces, Arabic or Chinese letters, mixed case): they must be URL-encoded into `/alliances/{kid}/{tag}` and keep their case. The test is in Task 4.
2. **A new governor returning 202 pending:** the player page must show "fetching from the game…" and auto-retry after `Retry-After`. It must not show "not found" or an error. The test is in Task 10.
3. **Malformed IDs typed by players** (spaces, `#`, Arabic-Indic digits `١٢٣`, empty): normalize Arabic-Indic digits, reject the rest with a localized validation message, and make **no** API call. The test is in Task 10.
4. **MightPulse down, or quota exhausted:** pages must serve the last cached copy with a "data may be outdated" notice, or a friendly localized message. Never a 500. The tests are in Task 6 and Task 10.
5. **Arabic page with Latin nicknames and numbers:** the layout must be RTL, while names render `dir="auto"` and numbers stay readable. The test is in Task 7.

---

## File Structure

```
Kingshot-Utils/
  Program.cs                                  (modify) composition root
  appsettings.json                            (modify) MightPulse and Admin defaults (no connection string with credentials)
  Data/DbOptions.cs, IMySqlDb.cs, MySqlDb.cs  MySQL foundation (port of the user's MySQL_Connection)
  Data/MigrationRunner.cs
  Data/Migrations/NNNN_name.sql               embedded, applied in order
  DomainEvents/IDomainEvent.cs, IDomainEventHandler.cs, IDomainEventPublisher.cs, InProcessDomainEventPublisher.cs
  Settings/SiteSettings.cs, ISiteSettingsService.cs, SiteSettingsService.cs, SiteSettingsChanged.cs
  MightPulse/MightPulseOptions.cs, IMightPulseClient.cs, MightPulseResult.cs, Includes.cs
  MightPulse/Dtos/*.cs                        response DTOs
  MightPulse/MightPulseHttpClient.cs          raw HTTP + status mapping
  MightPulse/RateLimitSnapshot.cs, QuotaGovernor.cs, CircuitBreaker.cs
  MightPulse/ResilientMightPulseClient.cs     decorator: governor + breaker + cache
  MightPulse/LeaderboardCatalog.cs
  Access/SiteAccessRequirement.cs           global "site access" seam (allows all)
  Admin/AdminCredentialService.cs, LoginThrottle.cs
  Features/Input/IdParsing.cs                 governor-ID / tag / kid parsing
  Features/Players/PlayerService.cs (+ view models)
  Features/Alliances/AllianceService.cs (+ view models)
  Features/Kingdoms/KingdomService.cs (+ view models)
  Features/Kvk/KvkService.cs, Features/Events/EventsService.cs
  Features/Home/HomeService.cs
  Localization/SharedResource.cs              marker class
  Resources/SharedResource.resx, SharedResource.ar.resx
  Controllers/{Home,Language,Players,Alliances,Kingdoms,Kvk,Events,Admin}Controller.cs
  Views/Shared/_Layout.cshtml (modify), _DataStatus.cshtml, _ApiProblem.cshtml
  Views/<Controller>/*.cshtml
  wwwroot/js/site.js (modify), wwwroot/css/site.css (modify)
Kingshot-Utils.Tests/
  Kingshot-Utils.Tests.csproj
  Fixtures/*.json                             real MightPulse responses
  Infrastructure/FakeHttpHandler.cs, FakeMightPulseClient.cs, SiteFactory.cs
  <mirrors of the folders above>Tests.cs
Dockerfile, docker-compose.yml, .dockerignore, README.md
```

---

### Task 1: Branch, test project, MySQL foundation, migrations and site settings

The data layer is a modernized port of the user's own foundation, `RemoteApps.Lib/Foundation/MySQL_Connection.cs` (user decision, 2026-11-12).

**Keep from it:**
- the MySqlConnector driver
- a retry on deadlock (error 1213) and lock-wait timeout (error 1205): 3 attempts, sleeping `150 ms × attempt` between them
- `CharSet=utf8mb4` and `Allow User Variables=True`
- a separate read-only connection string option

**Change from it:**
- Async throughout, with `CancellationToken`.
- Injected through DI with connection strings from configuration, instead of static `Globals`. **Never** copy or reference `Globals.cs`. It holds credentials for another system.
- **No `HtmlEncode` of parameters.** Values are stored raw, and Razor encodes on output.
- Dapper maps rows to objects.
- No swallowed exceptions.

**Files:**
- Create: `Kingshot-Utils.Tests/Kingshot-Utils.Tests.csproj`, `Kingshot-Utils.Tests/Infrastructure/SiteFactory.cs`
- Create: `Kingshot-Utils/Data/DbOptions.cs`, `Data/IMySqlDb.cs`, `Data/MySqlDb.cs`, `Data/MigrationRunner.cs`, `Data/Migrations/0001_initial.sql` (embedded resource)
- Create: `Kingshot-Utils/Settings/SiteSettings.cs`, `ISiteSettingsService.cs`, `SiteSettingsService.cs`
- Modify: `Kingshot-Utils/Kingshot-Utils.csproj` (`<EmbeddedResource Include="Data/Migrations/*.sql" />`), `Kingshot-Utils.slnx`, `Program.cs` (append `public partial class Program;`), `appsettings.json`
- Test: `Kingshot-Utils.Tests/Data/MySqlDbTests.cs`, `Data/MigrationRunnerTests.cs`, `Settings/SiteSettingsServiceTests.cs`

**Interfaces:**
- Produces:
  - `DbOptions { string ConnectionString; string? ReadOnlyConnectionString; }`, bound from `ConnectionStrings:Default` and `ConnectionStrings:ReadOnly` (which falls back to Default).
    - Both are normalized through `MySqlConnectionStringBuilder`, forcing `CharacterSet = "utf8mb4"` and `AllowUserVariables = true`.
    - Startup fails with a clear message if `Default` is missing.
  - `interface IMySqlDb`, a singleton. All methods are async and take `CancellationToken ct = default`. Writes run in a transaction with the 1213/1205 retry.
    - `Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)` returns the rows affected.
    - `Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)`
    - `Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)`
    - `Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)`
    - `Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default)` retries the whole delegate on 1213/1205.
    - `Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default)`, for backup and special cases. The caller disposes the connection.
    - Command timeout is 120 s. `Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true` is set once.
  - `MigrationRunner(IMySqlDb db, ILogger<MigrationRunner> log)` with `Task<IReadOnlyList<string>> ApplyPendingAsync(CancellationToken ct)`:
    - Reads the embedded `Data/Migrations/NNNN_name.sql` files in version order.
    - Records them in table `schema_migrations(version INT PRIMARY KEY, name VARCHAR(200), applied_utc DATETIME(6))`.
    - Takes `GET_LOCK('kingshot_migrations', 30)`, so two app instances can't migrate at once.
    - Applies each pending file in order. A file may contain several statements; DDL is non-transactional in MySQL, so record the version only after the whole file succeeds.
    - Returns the names applied.
    - Called from `Program.cs` before `app.Run()`.
  - `0001_initial.sql` (all tables `ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci`):
    - `site_settings(id TINYINT PRIMARY KEY, json LONGTEXT NOT NULL, updated_utc DATETIME(6) NOT NULL)`, a single row with `id = 1`
    - `admin_credentials(id TINYINT PRIMARY KEY, password_hash VARCHAR(500) NOT NULL, updated_utc DATETIME(6) NOT NULL)`
  - `sealed record SiteSettings` with init properties and these defaults:
    - `int? HomeKingdomId = null`
    - `string? HomeAllianceTag = null`
    - `string SiteName = "Kingshot Utils"`
    - `string? Banner = null`
    - `IReadOnlyList<string> EnabledCultures = ["en","ar"]`
    - `string DefaultCulture = "en"`
    - `int InteractiveDailyReserve = 3000`
    - `int PerIpPermitsPerMinute = 30`
    - `bool CachedOnlyMode = false`
  - `interface ISiteSettingsService { Task<SiteSettings> GetAsync(CancellationToken ct = default); Task SaveAsync(SiteSettings settings, CancellationToken ct = default); }`.
    - `SiteSettingsService(IMySqlDb db)` is a singleton that caches the value in memory.
    - It saves with `INSERT … ON DUPLICATE KEY UPDATE`.
    - It stores `System.Text.Json` JSON, and missing or unknown properties fall back to defaults.
  - `SiteFactory : WebApplicationFactory<Program>`:
    - Creates the database `kingshot_test_<guid:N>` from `ConnectionStrings:TestServer` (test-project user-secrets or env var `ConnectionStrings__TestServer`), points `ConnectionStrings:Default` at it, and drops it in `Dispose`.
    - Sets `MightPulse:ApiKey = "test-key"` and `Admin:InitialPassword = "owner-pass"`.
    - Exposes `ConfigureTestServices(Action<IServiceCollection>)`.
    - When `TestServer` isn't configured, DB-backed tests fail with a message telling the developer how to set it. They don't silently skip.

- [ ] **Step 0: Database access.** MySQL Server 8.0 runs locally as the Windows service `MySQL` on port 3306 (checked 2026-11-12).
  - If `dotnet user-secrets list --project Kingshot-Utils` has no `ConnectionStrings:Default`, **stop and ask the user** to run this in MySQL Workbench or the `mysql` shell as root, choosing their own password:
    ```sql
    CREATE USER 'kingshot'@'localhost' IDENTIFIED BY '<password>';
    CREATE DATABASE kingshot CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
    GRANT ALL PRIVILEGES ON kingshot.* TO 'kingshot'@'localhost';
    GRANT ALL PRIVILEGES ON `kingshot\_test\_%`.* TO 'kingshot'@'localhost';
    ```
  - Then have them set the secrets themselves, so the password never passes through the chat:
    - `dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost;Port=3306;Database=kingshot;User ID=kingshot;Password=<password>" --project Kingshot-Utils`
    - the same command with key `ConnectionStrings:TestServer`, without `Database=`, on `Kingshot-Utils.Tests` after Step 2 creates it.
- [ ] **Step 1: Branch and baseline commit.** Run `git checkout -b phase-1-foundation`, then `git add -A`, then `git commit -m "chore: ASP.NET MVC template and design docs"` with the attribution lines.
- [ ] **Step 2: Create the test project and add packages.**
  - Run `dotnet new xunit -o Kingshot-Utils.Tests -f net10.0`.
  - Reference `../Kingshot-Utils/Kingshot-Utils.csproj` and add `Microsoft.AspNetCore.Mvc.Testing` 10.0.x. Add it to `Kingshot-Utils.slnx`.
  - Web project packages: `MySqlConnector` 2.6.x and `Dapper` 2.1.x. Stay on MySqlConnector 2.x; 3.0 is brand new.
  - Run `dotnet user-secrets init` on both projects.
- [ ] **Step 3: Write the failing tests.**

```csharp
// MySqlDbTests
[Fact] public async Task Arabic_emoji_and_markup_round_trip_unencoded()
{ /* create temp table; ExecuteAsync insert "<KING> ملك 👑 A&B"; QuerySingleOrDefaultAsync<string> returns exactly that string */ }
[Fact] public async Task Deadlock_1213_is_retried_then_succeeds()
{ /* InTransactionAsync with a delegate that throws a MySqlException with ErrorCode 1213 on attempt 1 and succeeds on attempt 2 → completes, attempts == 2.
     Build the exception via a seam: MySqlDb takes an internal Func<Exception,bool> isTransient (default checks MySqlErrorCode.LockDeadlock / LockWaitTimeout); the test passes a custom exception type. */ }
[Fact] public async Task Non_transient_error_is_not_retried_and_propagates() { … attempts == 1 }

// MigrationRunnerTests
[Fact] public async Task Applies_initial_migration_once_and_is_idempotent()
{ /* first ApplyPendingAsync returns ["0001_initial"]; second returns []; table site_settings exists */ }

// SiteSettingsServiceTests
[Fact] public async Task Get_returns_defaults_when_nothing_saved()
{ using var f = new SiteFactory(); var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
  Assert.Equal("Kingshot Utils", s.SiteName); Assert.Equal(["en","ar"], s.EnabledCultures);
  Assert.Equal(3000, s.InteractiveDailyReserve); Assert.False(s.CachedOnlyMode); }

[Fact] public async Task Save_then_get_round_trips_through_a_fresh_service()
{ using var f = new SiteFactory(); var svc = f.Services.GetRequiredService<ISiteSettingsService>();
  await svc.SaveAsync(new SiteSettings { HomeKingdomId = 1241, HomeAllianceTag = "AbC", Banner = "KvK الجمعة" });
  var fresh = new SiteSettingsService(f.Services.GetRequiredService<IMySqlDb>() /* publisher added in Task 2 */);
  var s = await fresh.GetAsync(); Assert.Equal(1241, s.HomeKingdomId); Assert.Equal("AbC", s.HomeAllianceTag); Assert.Equal("KvK الجمعة", s.Banner); }
```
- [ ] **Step 4: Run** `dotnet test`. Expected: FAIL (types missing).
- [ ] **Step 5: Implement** `DbOptions`, `MySqlDb`, `MigrationRunner`, `0001_initial.sql` and `SiteSettingsService`. Register them in `Program.cs` and run the migrations at startup.
- [ ] **Step 6: Run** `dotnet test`. Expected: PASS. Run the app once and confirm that `schema_migrations` in the `kingshot` database has row `1`.
- [ ] **Step 7: Commit** with `feat: MySQL foundation, migrations and site settings`.

---

### Task 2: Domain events and the site-access seam

**Files:**
- Create: `DomainEvents/IDomainEvent.cs`, `IDomainEventHandler.cs`, `IDomainEventPublisher.cs`, `InProcessDomainEventPublisher.cs`, `Settings/SiteSettingsChanged.cs`, `Access/SiteAccessRequirement.cs`
- Modify: `Settings/SiteSettingsService.cs`, `Program.cs`
- Test: `Kingshot-Utils.Tests/DomainEvents/PublisherTests.cs`, `Access/SiteAccessTests.cs`

**Interfaces:**
- Produces:
  - `interface IDomainEvent { DateTime OccurredUtc { get; } }`
  - `interface IDomainEventHandler<in T> where T : IDomainEvent { Task HandleAsync(T e, CancellationToken ct); }`
  - `interface IDomainEventPublisher { Task PublishAsync<T>(T e, CancellationToken ct = default) where T : IDomainEvent; }`
  - `InProcessDomainEventPublisher` resolves all `IDomainEventHandler<T>` from a new DI scope and awaits each one. A handler exception is logged and does not stop the others or the publisher.
  - `sealed record SiteSettingsChanged(SiteSettings Settings, DateTime OccurredUtc) : IDomainEvent`, published by `SiteSettingsService.SaveAsync`.
  - Authorization policy name constant `AccessPolicies.Site = "SiteAccess"`. Its requirement `SiteAccessRequirement` and handler `SiteAccessHandler` **always succeed for now** (spec §6). It's registered as the **fallback policy**, so every endpoint goes through it.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public async Task Publish_invokes_all_handlers_and_survives_a_throwing_one()
{ // register ThrowingHandler and RecordingHandler for TestEvent; publish; RecordingHandler.Received == 1, no exception }

[Fact] public async Task Saving_settings_publishes_SiteSettingsChanged()
{ // register RecordingHandler<SiteSettingsChanged> via SiteFactory.ConfigureTestServices; SaveAsync; handler received SiteName }

[Fact] public async Task Anonymous_request_to_home_is_allowed_through_site_access_policy()
{ using var f = new SiteFactory(); var r = await f.CreateClient().GetAsync("/"); Assert.Equal(HttpStatusCode.OK, r.StatusCode); }
```
- [ ] **Step 2: Run** `dotnet test --filter "PublisherTests|SiteAccessTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** the types above. Register the publisher as a singleton, and set `AddAuthorization(o => o.FallbackPolicy = …)`. Add `[AllowAnonymous]` only to the static assets endpoint group and the `Error` action.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** with `feat: domain events and site access seam`.

---

### Task 3: Record real MightPulse fixtures and define DTOs

The docs give field lists, not exact JSON nesting, so the DTOs must be written from real responses.

**Files:**
- Create: `Kingshot-Utils.Tests/Fixtures/{usage,player_full,player_pending,players_batch,alliance_full,kingdoms_page,kingdom_boards,ranks_alliance_power,ranks_personal_power,events,kvk,kvk_scores,kvk_matchups,error_404}.json`
- Create: `Kingshot-Utils/MightPulse/Dtos/*.cs`, `MightPulse/Includes.cs`, `MightPulse/LeaderboardCatalog.cs`
- Test: `Kingshot-Utils.Tests/MightPulse/DtoDeserializationTests.cs`

**Interfaces:**
- Produces (all in `Kingshot_Utils.MightPulse` / `.Dtos`):
  - `MightPulseJson.Options`: `JsonSerializerOptions` with `PropertyNamingPolicy = SnakeCaseLower`, case-insensitive matching, and numbers allowed as strings. This is the **only** serializer options instance used for MightPulse.
  - Envelope fields on every entity DTO, via a base record `Envelope { bool? Ok; bool? Fresh; DateTime? CachedAt; int? AgeSeconds; string? Refresh; int? RetryAfter; bool? Pending; }`.
  - DTOs:
    - `PlayerDto` (base fields plus `PlayerAllianceDto? Alliance`, `IReadOnlyList<HeroDto>? Heroes`, `PlayerRanksDto? Ranks`, `GovGearDto? GovGear`)
    - `AllianceDto` (info fields plus `IReadOnlyList<RosterMemberDto>? Roster`, `IReadOnlyList<PlayerDto>? Members`)
    - `KingdomPage`, `KingdomDto` (all spec §5 fields plus `IReadOnlyList<BoardTotalDto>? BoardTotals`, boards)
    - `RankBoardDto` (rows: `RankRowDto { long? Aid; string? Abbr; string? Name; long? Uid; long? GovernorId; string? NickName; long Score; int Rank; }`)
    - `KingdomEventsDto`, `KvkMatchupDto`, `KvkScoresDto`, `KvkPairDto`, `UsageDto`
  - Every numeric game stat is nullable (`long?`). Spec §7.9: a missing value means "not available", not zero.
  - `[Flags] enum PlayerIncludes { Base = 1, Heroes = 2, Ranks = 4, GovGear = 8, All = 15 }`, `[Flags] enum AllianceIncludes { Info = 1, Roster = 2, MembersBase = 4, MembersFull = 8 }`, `enum PlayerIdType { GovernorId, Uid }`.
  - Extension `ToQueryValue()` on each enum, producing for example `"base,heroes,ranks,gov_gear"`.
  - `LeaderboardCatalog.All`: `IReadOnlyList<LeaderboardInfo>` with `record LeaderboardInfo(string Slug, bool IsAllianceBoard)`. It lists all 26 slugs from spec §5 in that order. `alliance_power` and `alliance_kills` are alliance boards.

- [ ] **Step 1: Get the key.** Check `dotnet user-secrets list --project Kingshot-Utils` for `MightPulse:ApiKey`. If it's missing, **stop and ask the user** to run `dotnet user-secrets set "MightPulse:ApiKey" "kss_..." --project Kingshot-Utils`.
- [ ] **Step 2: Record fixtures** with `curl -s -H "Authorization: Bearer $KEY" -H "User-Agent: KingshotUtils/1.0 (+self-hosted)" <url>` into the files listed above.
  - Use the user's home kingdom and alliance if known. Otherwise use kingdom 1241 and its top alliance from the `alliance_power` ranks.
  - Endpoints: `/usage`; `/players/{gid}?include=base,heroes,ranks,gov_gear`; `/players?ids=…` (3 IDs); `/alliances/{kid}/{tag}?include=info,roster`; `/kingdoms?page=1&size=24`; `/kingdoms/{kid}?include=boards`; both ranks boards; `/kingdoms/{kid}/events`; `/kvk`; `/kvk/scores`; `/kvk/matchups`; and an unknown player ID for `error_404`.
  - Pending: if no 202 is observed, hand-write `player_pending.json` as `{"ok":true,"pending":true,"retry_after":5}`.
  - **Scrub nothing.** These are public game stats. Never put the key in a fixture.
- [ ] **Step 3: Write the failing tests.** Load each fixture with `MightPulseJson.Options` and assert real values read from the file:

```csharp
[Fact] public void Player_fixture_deserializes_base_heroes_ranks_and_gear()
{ var p = Load<PlayerDto>("player_full.json"); Assert.True(p.GovernorId > 0); Assert.False(string.IsNullOrEmpty(p.NickName));
  Assert.NotNull(p.Alliance?.Abbr); Assert.NotEmpty(p.Heroes!); Assert.NotNull(p.Ranks?.PowerRank); }
// …one test per fixture asserting 2–3 key fields; plus:
[Fact] public void LeaderboardCatalog_has_26_unique_slugs() { Assert.Equal(26, LeaderboardCatalog.All.Select(b => b.Slug).Distinct().Count()); }
[Fact] public void PlayerIncludes_All_maps_to_query() { Assert.Equal("base,heroes,ranks,gov_gear", PlayerIncludes.All.ToQueryValue()); }
```
- [ ] **Step 4: Run.** Expected: FAIL.
- [ ] **Step 5: Implement** the DTOs to match the recorded JSON. Where the real shape differs from spec §5 (for example nesting under `"player"` or `"data"`), follow the fixture and note it in a comment on the DTO.
- [ ] **Step 6: Run.** Expected: PASS. Then **commit** with `feat: MightPulse DTOs from recorded fixtures`.

---

### Task 4: Raw HTTP client (`MightPulseHttpClient`)

**Files:**
- Create: `MightPulse/MightPulseOptions.cs`, `IMightPulseClient.cs`, `MightPulseResult.cs`, `RateLimitSnapshot.cs`, `MightPulseHttpClient.cs`
- Create: `Kingshot-Utils.Tests/Infrastructure/FakeHttpHandler.cs`
- Test: `Kingshot-Utils.Tests/MightPulse/MightPulseHttpClientTests.cs`

**Interfaces:**
- Consumes: the Task 3 DTOs, `MightPulseJson.Options` and the include enums.
- Produces:
  - `MightPulseOptions { string BaseUrl = "https://api.mightpulse.com/v1"; string? ApiKey; TimeSpan Timeout = 75s; }`
  - `enum CallPriority { Interactive, Background }`
  - `enum MightPulseStatus { Ok, Pending, NotFound, LookupFailed, Forbidden, Unauthorized, InvalidRequest, QuotaExhausted, Unavailable }`
  - `sealed record MightPulseResult<T>(MightPulseStatus Status, T? Value = default, bool IsStale = false, int? AgeSeconds = null, TimeSpan? RetryAfter = null, string? ErrorCode = null)` with `bool IsOk => Status == MightPulseStatus.Ok && Value is not null`.
  - `IMightPulseClient`. Every method ends `(…, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default)`:
    - `GetPlayerAsync(string id, PlayerIncludes include = PlayerIncludes.Base, PlayerIdType idType = PlayerIdType.GovernorId, …)` → `MightPulseResult<PlayerDto>`
    - `GetPlayersAsync(IReadOnlyList<string> ids, PlayerIncludes include = PlayerIncludes.Base, …)` → `MightPulseResult<IReadOnlyList<PlayerDto>>`. Throws `ArgumentException` for more than 50 IDs.
    - `GetAllianceAsync(int kid, string tag, AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster, …)` → `MightPulseResult<AllianceDto>`
    - `GetKingdomsAsync(int page = 1, int size = 24, …)` → `MightPulseResult<KingdomPage>`
    - `GetKingdomAsync(int kid, bool includeBoards = false, …)` → `MightPulseResult<KingdomDto>`
    - `GetRanksAsync(int kid, string board, int limit = 100, …)` → `MightPulseResult<RankBoardDto>`
    - `GetEventsAsync(int kid, …)` → `MightPulseResult<KingdomEventsDto>`
    - `GetKvkAsync(int kid, …)` → `MightPulseResult<KvkMatchupDto>`
    - `GetKvkScoresAsync(int kid, …)` → `MightPulseResult<KvkScoresDto>`
    - `GetKvkMatchupsAsync(…)` → `MightPulseResult<IReadOnlyList<KvkPairDto>>`
    - `GetUsageAsync(CancellationToken ct = default)` → `MightPulseResult<UsageDto>`
  - `RateLimitSnapshot(int? LimitMinute, int? RemainingMinute, DateTimeOffset? ResetMinute, int? LimitDay, int? RemainingDay, DateTimeOffset? ResetDay)` with `static RateLimitSnapshot? FromHeaders(HttpResponseHeaders h)`.
  - `MightPulseHttpClient : IMightPulseClient` (typed HttpClient) raises `event Action<RateLimitSnapshot>? RateLimitObserved` after each response that carries the headers.

Status mapping:

| HTTP | Status |
|---|---|
| 200 | Ok, or Pending if `pending: true` |
| 202 | Pending |
| 400 / 422 | InvalidRequest |
| 401 | Unauthorized |
| 403 | Forbidden |
| 404 | NotFound |
| 429 | QuotaExhausted |
| 503 with `lookup_failed` | LookupFailed |
| other 5xx, timeout, `HttpRequestException` | Unavailable |

`RetryAfter` comes from the `Retry-After` header or the body's `retry_after`. `ErrorCode` comes from the body's `error` or `code` field.

- [ ] **Step 1: Write the failing tests** using `FakeHttpHandler`, which records requests and returns a queued `HttpResponseMessage`.

```csharp
[Fact] public async Task Sends_bearer_key_and_user_agent_and_include_query()
{ /* GetPlayerAsync("12345678", PlayerIncludes.All) → request URI ends "/players/12345678?include=base,heroes,ranks,gov_gear",
     Authorization = "Bearer test-key", User-Agent contains "KingshotUtils/1.0" */ }
[Fact] public async Task Alliance_tag_is_url_encoded_and_case_preserved()
{ /* GetAllianceAsync(1241, "A&b Ü") → AbsolutePath "/v1/alliances/1241/A%26b%20%C3%9C" */ }   // Review Focus 1
[Theory] [InlineData(202, MightPulseStatus.Pending)] [InlineData(404, MightPulseStatus.NotFound)] [InlineData(403, MightPulseStatus.Forbidden)]
[InlineData(429, MightPulseStatus.QuotaExhausted)] [InlineData(502, MightPulseStatus.Unavailable)] [InlineData(401, MightPulseStatus.Unauthorized)]
public async Task Maps_http_status(int code, MightPulseStatus expected) { … }
[Fact] public async Task Lookup_failed_503_maps_to_LookupFailed() { … body {"error":"lookup_failed"} … }
[Fact] public async Task Retry_after_header_is_parsed() { /* 202 + Retry-After: 7 → RetryAfter == 7s */ }
[Fact] public async Task Rate_limit_headers_raise_RateLimitObserved() { /* X-RateLimit-Remaining-Day: 9000 → snapshot.RemainingDay == 9000 */ }
[Fact] public async Task Timeout_maps_to_Unavailable() { /* handler throws TaskCanceledException */ }
[Fact] public async Task GetPlayersAsync_rejects_more_than_50_ids() { … }
[Fact] public async Task Ok_body_from_fixture_is_returned_with_age() { /* player_full.json → IsOk, AgeSeconds from body */ }
```
- [ ] **Step 2: Run** `dotnet test --filter MightPulseHttpClientTests`. Expected: FAIL.
- [ ] **Step 3: Implement.** Register it in `Program.cs` with `AddHttpClient<MightPulseHttpClient>` (base address, timeout and user agent from options), and bind `MightPulseOptions` from section `MightPulse`. Never log the request headers.
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: MightPulse HTTP client`.

---

### Task 5: Quota governor and circuit breaker

**Files:**
- Create: `MightPulse/QuotaGovernor.cs`, `MightPulse/CircuitBreaker.cs`
- Test: `Kingshot-Utils.Tests/MightPulse/QuotaGovernorTests.cs`, `CircuitBreakerTests.cs`

**Interfaces:**
- Consumes: `RateLimitSnapshot`, `CallPriority`, `TimeProvider`.
- Produces:
  - `QuotaGovernor(TimeProvider time)`, a singleton:
    - `void Observe(RateLimitSnapshot s)`
    - `void Block(TimeSpan retryAfter)`
    - `bool CanSpend(CallPriority p, int interactiveDailyReserve)`
    - `RateLimitSnapshot? Latest { get; }`
  - `CircuitBreaker(TimeProvider time, int failureThreshold = 5, TimeSpan? coolDown = null /* 2 min */)`, a singleton:
    - `bool IsOpen { get; }`
    - `void RecordSuccess()`
    - `void RecordFailure()`

Rules:
- `CanSpend` returns false while blocked (until `now + retryAfter`).
- It returns false when `RemainingMinute == 0` and `now < ResetMinute`.
- It returns false when `RemainingDay == 0` and `now < ResetDay`.
- For `Background`, it also returns false when `RemainingDay <= interactiveDailyReserve`.
- With no snapshot yet, it returns true.
- The breaker opens after `failureThreshold` consecutive failures, stays open for `coolDown`, then half-opens. One call is allowed: success closes the breaker, failure re-opens it.

- [ ] **Step 1: Write the failing tests** with `FakeTimeProvider` (package `Microsoft.Extensions.TimeProvider.Testing`):

```csharp
[Fact] public void Background_is_refused_inside_interactive_reserve()
{ g.Observe(new(null,100,null,10000,2999,null)); Assert.False(g.CanSpend(CallPriority.Background, 3000)); Assert.True(g.CanSpend(CallPriority.Interactive, 3000)); }
[Fact] public void Day_exhausted_refuses_everything_until_reset() { … advance past ResetDay → true }
[Fact] public void Block_honours_retry_after() { g.Block(TimeSpan.FromSeconds(30)); false; advance 31s; true }
[Fact] public void Breaker_opens_after_5_failures_and_half_opens_after_cooldown() { … }
[Fact] public void Breaker_success_resets_failure_count() { … }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement** both classes, thread-safe with `lock`.
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: quota governor and circuit breaker`.

---

### Task 6: Resilient client (cache, stale fallback, cached-only mode)

**Files:**
- Create: `MightPulse/ResilientMightPulseClient.cs`, `MightPulse/MightPulseCache.cs`
- Create: `Kingshot-Utils.Tests/Infrastructure/FakeMightPulseClient.cs`
- Modify: `Program.cs`. Register `IMightPulseClient` → `ResilientMightPulseClient` wrapping `MightPulseHttpClient`, and subscribe `QuotaGovernor.Observe` to `RateLimitObserved`.
- Test: `Kingshot-Utils.Tests/MightPulse/ResilientMightPulseClientTests.cs`

**Interfaces:**
- Consumes: `MightPulseHttpClient`, `QuotaGovernor`, `CircuitBreaker`, `ISiteSettingsService` (for `CachedOnlyMode` and `InteractiveDailyReserve`) and `IMemoryCache`.
- Produces:
  - `ResilientMightPulseClient : IMightPulseClient`.
  - `MightPulseCache` exposes `void Clear()`, used by admin in Task 9.
  - `FakeMightPulseClient : IMightPulseClient` is a test double with settable results per method, for example `Players[id] = result`, and it counts calls. Later tasks use it.

Behaviour per call:
1. **Fresh cache hit:** return it.
2. **No spending allowed** (cached-only mode, breaker open, or `!governor.CanSpend`): return the stale copy with `IsStale = true` if one exists. Otherwise return `QuotaExhausted` when the cause is the governor or cached-only mode, and `Unavailable` when the breaker is open.
3. **Otherwise call the inner client:**
   - `Ok`: cache it and record success.
   - `QuotaExhausted`: `governor.Block(RetryAfter ?? 60s)`, then return stale or the status.
   - `Unavailable`: `breaker.RecordFailure()`, then return stale or the status.
   - `NotFound`, `Pending` and the other statuses: pass through, not cached, and the breaker counts them as success.

Fresh TTLs:

| Data | Fresh TTL |
|---|---|
| player, alliance | 10 min (MightPulse's free follow-up window) |
| kingdom, ranks | 30 min |
| kingdoms list | 6 h |
| events, KvK matchup, season matchups | 1 h |
| KvK scores | 5 min |
| usage | never cached |

Stale copies are kept for 24 h. The cache key is the method name plus all arguments except priority and the cancellation token.

- [ ] **Step 1: Write the failing tests** using an inner `FakeMightPulseClient`:

```csharp
[Fact] public async Task Second_call_within_ttl_hits_cache() { … inner.Calls == 1 }
[Fact] public async Task Unavailable_returns_stale_copy_flagged_IsStale() { /* prime Ok; expire fresh TTL via FakeTimeProvider; inner returns Unavailable → result IsOk && IsStale */ }  // Review Focus 4
[Fact] public async Task Cached_only_mode_never_calls_inner() { … }
[Fact] public async Task Quota_exhausted_with_no_stale_returns_QuotaExhausted() { … }
[Fact] public async Task Open_breaker_skips_inner_call() { … 5 Unavailable then 6th: inner.Calls == 5 }
[Fact] public async Task NotFound_is_not_cached() { … }
[Fact] public async Task Clear_empties_cache() { … }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.** Inject `TimeProvider` and use it for the TTLs, so the tests can move time forward.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS. **Commit** with `feat: resilient MightPulse client with cache and stale fallback`.

---

### Task 7: Localization, RTL layout, UTC clock and the shared data partials

**Files:**
- Create: `Localization/SharedResource.cs`, `Resources/SharedResource.resx`, `Resources/SharedResource.ar.resx`, `Controllers/LanguageController.cs`, `Views/Shared/_DataStatus.cshtml`, `Views/Shared/_ApiProblem.cshtml`
- Modify: `Views/Shared/_Layout.cshtml`, `Views/_ViewImports.cshtml`, `wwwroot/js/site.js`, `wwwroot/css/site.css`, `Program.cs`, `Views/Home/Index.cshtml` (placeholder text through the localizer). Delete `Views/Home/Privacy.cshtml` and its action, which is not in the spec.
- Test: `Kingshot-Utils.Tests/Localization/LocalizationTests.cs`

**Interfaces:**
- Consumes: `ISiteSettingsService` (`SiteName`, `Banner`, `EnabledCultures`, `DefaultCulture`).
- Produces:
  - In `_ViewImports.cshtml`: `@inject IStringLocalizer<SharedResource> L`. Every view uses `@L["Key"]`.
  - `POST /language/set` (`culture`, `returnUrl`) sets the `CookieRequestCultureProvider` cookie for one year, then redirects to a local `returnUrl` only.
  - Request localization: supported cultures are `EnabledCultures` (at least `en` and `ar`). Providers are the cookie, then `Accept-Language`, then `DefaultCulture`.
  - `_DataStatus.cshtml`, with model `(bool IsStale, int? AgeSeconds)`: shows "Updated N minutes ago", plus a warning badge "Data may be outdated" when stale.
  - `_ApiProblem.cshtml`, with model `MightPulseStatus`: shows a localized message for each non-Ok status. Keys `Problem.NotFound`, `Problem.Pending`, `Problem.QuotaExhausted`, `Problem.Unavailable`, `Problem.LookupFailed`, `Problem.Forbidden`, `Problem.InvalidRequest`, `Problem.Unauthorized`.
- Layout requirements:
  - `<html lang="@culture" dir="@(rtl ? "rtl" : "ltr")">`. Load `bootstrap.rtl.min.css` when RTL.
  - The site name comes from settings, and an optional banner shows as an alert.
  - Nav links: Home, Players, Alliances, Kingdoms, KvK, Events. They collapse into a hamburger on mobile.
  - A language `<select>` that posts to `/language/set`.
  - Header clock: `<span id="utc-clock">` with UTC time, plus local time.
  - `site.js`:
    - updates the clock every second
    - converts every `<time data-local datetime>` to local time via `Intl.DateTimeFormat(document.documentElement.lang)`
    - auto-reloads when the page has `<meta name="retry-after" content="N">`
  - Use CSS logical properties (`margin-inline-start` etc.) in `site.css`.
  - Delete the template's `Kingshot_Utils` text and Privacy link.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public void Every_english_resource_key_exists_in_arabic()
{ var en = ResxKeys("SharedResource.resx"); var ar = ResxKeys("SharedResource.ar.resx"); Assert.Empty(en.Except(ar)); }
[Fact] public async Task Arabic_cookie_renders_rtl_layout_and_rtl_bootstrap()
{ /* GET / with cookie ".AspNetCore.Culture=c=ar|uic=ar" → html contains dir="rtl" lang="ar" and bootstrap.rtl.min.css */ }  // Review Focus 5
[Fact] public async Task Default_is_english_ltr() { … dir="ltr" … }
[Fact] public async Task Language_set_rejects_external_returnUrl() { /* returnUrl=https://evil.example → redirect to "/" */ }
[Fact] public async Task Banner_from_settings_is_shown() { … }
[Fact] public async Task Utc_clock_present() { … id="utc-clock" … }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.** Add EN and AR strings for every key used so far. Arabic should be natural, idiomatic Arabic, not a word-by-word translation.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Look at it.** Run `dotnet run --project Kingshot-Utils`. Open it at 360 px wide in English and Arabic and confirm:
  - there's no horizontal scroll and the RTL mirroring is right
  - the shell matches the approved sketch `.impeccable/mocks/decision/assigned.html`: indigo header with weld rule, chronicle band slot under it, bottom tab bar on phones and top nav on desktop
  - the design tokens from the direction contract are defined once as CSS custom properties
  - Readex Pro is self-hosted under `wwwroot/fonts/`, not loaded from Google, so the site works offline-first
  - the chronicle band markup exists in `_Layout.cshtml`, fed by a `ChronicleItems` view-data slot (an empty list hides it)
- [ ] **Step 6: Commit** with `feat: EN/AR localization, RTL layout, UTC clock`.

---

### Task 8: Admin sign-in

**Files:**
- Create: `Admin/AdminCredentialService.cs`, `Admin/LoginThrottle.cs`, `Controllers/AdminController.cs` (login/logout actions only), `Views/Admin/Login.cshtml`
- Modify: `Program.cs` (cookie scheme `"Admin"`, login path `/admin/login`, 8 h sliding expiry, `HttpOnly`, `SameSite=Strict`, `Secure` outside Development; policy `"Owner"` requires an authenticated `"Admin"` scheme), resources
- Test: `Kingshot-Utils.Tests/Admin/AdminAuthTests.cs`

**Interfaces:**
- Produces:
  - `AdminCredentialService`, scoped:
    - `Task<bool> IsConfiguredAsync()`: true if a hash is stored or `Admin:InitialPassword` is set.
    - `Task<bool> VerifyAsync(string password)`: checks the stored hash first, otherwise compares to `Admin:InitialPassword` in constant time.
    - `Task<bool> ChangePasswordAsync(string current, string next)`: requires `current` to verify and `next.Length >= 10`. Stores a `PasswordHasher<object>` hash.
  - `LoginThrottle(TimeProvider)`, a singleton:
    - `bool IsLockedOut(string ip)`
    - `void RecordFailure(string ip)`
    - `void Reset(string ip)`
    - 5 failures lock that IP out for 5 minutes.
  - Routes: `GET/POST /admin/login`, `POST /admin/logout`. All admin actions except login carry `[Authorize(Policy = "Owner")]`.
  - When nothing is configured, the login page shows the localized message `Admin.NotConfigured` explaining how to set `Admin__InitialPassword`.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public async Task Admin_index_redirects_anonymous_to_login() { … 302 to /admin/login … }
[Fact] public async Task Correct_initial_password_signs_in() { /* POST owner-pass with antiforgery token → cookie set, GET /admin → 200 */ }
[Fact] public async Task Wrong_password_five_times_locks_out_even_with_correct_password() { … }
[Fact] public async Task Changed_password_replaces_initial_password() { … old fails, new works }
[Fact] public async Task Change_password_rejects_short_new_password() { … }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.** Add a temporary `GET /admin` returning an empty view, filled in Task 9. Use antiforgery on all POSTs.
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: owner admin sign-in`.

---

### Task 9: Admin page: configuration, controls, status

**Files:**
- Modify: `Controllers/AdminController.cs`, resources
- Create: `Views/Admin/Index.cshtml` (tabs: Settings, Controls, Status, Password), `Features/Admin/AdminStatusService.cs`
- Modify: `Program.cs` (per-IP rate limiter, see below)
- Test: `Kingshot-Utils.Tests/Admin/AdminPageTests.cs`

**Interfaces:**
- Consumes: `ISiteSettingsService`, `IMightPulseClient`, `MightPulseCache.Clear()`, `QuotaGovernor.Latest`, `AdminCredentialService`, `IOptions<MightPulseOptions>`.
- Produces:
  - `POST /admin/settings`: saves the `SiteSettings` fields.
    - `HomeKingdomId` and `HomeAllianceTag` are validated by calling `GetAllianceAsync(kid, tag, AllianceIncludes.Info)`. If that isn't Ok, nothing is saved and the localized error `Admin.HomeAllianceNotFound` is shown.
    - `EnabledCultures` must contain `DefaultCulture`.
  - `POST /admin/cache/clear`.
  - `POST /admin/cached-only` (`bool enabled`).
  - `POST /admin/test-connection`: calls `GetUsageAsync` and shows Ok, Unauthorized, or Unavailable.
  - `POST /admin/password`.
  - `AdminStatusService.GetAsync()` → `AdminStatus(bool ApiKeySet, string? ApiKeyMasked /* "kss_…" + last 4 */, UsageDto? Usage, RateLimitSnapshot? Latest, bool BreakerOpen, bool DbReachable, long? DbSizeBytes /* SUM(data_length+index_length) from information_schema.tables for the current schema */)`.
  - `GET /admin/backup`: streams a SQL dump of the database, made with `MySqlBackup.NET.MySqlConnector` 2.7.x on a connection from `IMySqlDb.OpenAsync`, as `kingshot-YYYYMMDD.sql`.
  - Rate limiter: `AddRateLimiter` with a partitioned fixed window per client IP, named `"live-api"`. Permits per minute come from `SiteSettings.PerIpPermitsPerMinute`, read at partition creation. A rejection returns 429 with the localized `_ApiProblem` (QuotaExhausted wording). The policy is applied to the Players, Alliances, Kingdoms, Kvk and Events controllers.
  - Access mode: shown as a read-only "Public" with disabled "Alliance only" and "Specific people" options labelled `Admin.ComingLater`.
  - The phase-2+ sections (watchlist, snapshots, maps, merge, gift codes, Bear Hunt, schedulers) are **not** in this plan.

- [ ] **Step 1: Write the failing tests** (signed-in client helper in `SiteFactory`, `FakeMightPulseClient` injected):

```csharp
[Fact] public async Task Saving_valid_home_alliance_persists() { … }
[Fact] public async Task Saving_unknown_home_alliance_shows_error_and_does_not_persist() { … NotFound → settings unchanged }
[Fact] public async Task Status_never_contains_full_api_key() { /* body does not contain "test-key"; contains masked form */ }
[Fact] public async Task Cached_only_toggle_updates_settings() { … }
[Fact] public async Task Backup_returns_sql_dump() { /* content-type application/sql; body contains "CREATE TABLE" and the SiteSettings table name */ }
[Fact] public async Task Live_api_rate_limit_returns_429_after_permits_used() { /* PerIpPermitsPerMinute=2, third GET /players/lookup?id=… → 429 */ }
```
- [ ] **Step 2: Run.** Expected: FAIL. The rate-limit test also needs the Task 10 route. Write it now and mark it `Skip = "until Task 10"`, then un-skip it in Task 10.
- [ ] **Step 3: Implement.** Make the admin UI mobile-first, using Bootstrap nav-tabs and stacked forms.
- [ ] **Step 4: Run.** Expected: PASS (except the skipped test). **Commit** with `feat: admin configuration, controls and status`.

---

### Task 10: Input parsing and the Players feature (lookup, profile, compare)

**Files:**
- Create: `Features/Input/IdParsing.cs`, `Features/Players/PlayerService.cs`, `Features/Players/PlayerViewModels.cs`, `Controllers/PlayersController.cs`, `Views/Players/{Index,Profile,Compare}.cshtml`, `Views/Players/_HeroCard.cshtml`
- Test: `Kingshot-Utils.Tests/Features/IdParsingTests.cs`, `Features/PlayerServiceTests.cs`, `Features/PlayersPagesTests.cs`

**Interfaces:**
- Consumes: `IMightPulseClient`, `_DataStatus`, `_ApiProblem`.
- Produces:
  - `static class IdParsing`:
    - `bool TryParseGovernorId(string? input, out string id)`: trims, removes inner spaces, converts Arabic-Indic (`٠-٩`) and Eastern Arabic (`۰-۹`) digits to ASCII, then requires 5–12 ASCII digits.
    - `bool TryParseKingdomId(string? input, out int kid)`: same digit normalization, 1–6 digits, value > 0.
    - `bool TryParseAllianceTag(string? input, out string tag)`: trims, 1–10 characters, no whitespace at the ends, keeps case.
    - `IReadOnlyList<string> ParseGovernorIdList(string? input, int max = 50)`: splits on commas, whitespace and newlines, keeps the valid IDs, de-duplicates, takes at most 50.
  - `PlayerService`:
    - `Task<PageResult<PlayerProfileVm>> GetProfileAsync(string governorId, CancellationToken ct)`, which calls with `PlayerIncludes.All`.
    - `Task<PageResult<PlayerCompareVm>> CompareAsync(IReadOnlyList<string> ids, CancellationToken ct)`, which uses `GetPlayersAsync` with `Base | Ranks`.
  - `sealed record PageResult<T>(MightPulseStatus Status, T? Model, bool IsStale, int? AgeSeconds, TimeSpan? RetryAfter)`. It's shared and lives in `Features/PageResult.cs`, and every later feature service returns it.
  - Routes:
    - `GET /players` (search form, plus the compare form taking pasted IDs)
    - `GET /players/lookup?id=` (validates, then redirects to `/players/{id}`)
    - `GET /players/{id}` (profile)
    - `GET /players/compare?ids=`
  - Profile shows:
    - Base: nickname (`dir="auto"`), governor ID, kingdom (link), alliance (link to `/alliances/{kid}/{tag}`), power, kills, town center, VIP, coordinates, avatar.
    - The ranks table.
    - Heroes as cards: level, stars, skills, exclusive gear, gear.
    - Governor gear, or "hidden by player" when `hidden`.
    - Any null stat renders `L["NotAvailable"]`.
    - Never the activity fields.
  - Pending: the profile renders `_ApiProblem(Pending)` plus `<meta name="retry-after" content="{seconds, default 5}">`, so `site.js` reloads the page.
  - Compare: a sortable table (client-side sort in `site.js` on `th[data-sort]`) with power, kills, TC, power rank, kills rank and alliance, plus a totals row.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Theory] [InlineData(" 12 345 678 ", "12345678")] [InlineData("١٢٣٤٥٦٧٨", "12345678")] [InlineData("۱۲۳۴۵۶۷۸", "12345678")]
public void Governor_id_is_normalized(string input, string expected) { Assert.True(IdParsing.TryParseGovernorId(input, out var id)); Assert.Equal(expected, id); }
[Theory] [InlineData("")] [InlineData("#123")] [InlineData("12a45678")] [InlineData("1234")] [InlineData(null)]
public void Invalid_governor_ids_rejected(string? input) => Assert.False(IdParsing.TryParseGovernorId(input, out _));   // Review Focus 3
[Fact] public void Id_list_dedupes_and_caps_at_50() { … }

[Fact] public async Task Invalid_lookup_shows_validation_and_makes_no_api_call()
{ /* GET /players/lookup?id=%23abc → 200 with L["Validation.GovernorId"] text; fake.Calls == 0 */ }   // Review Focus 3
[Fact] public async Task Pending_player_renders_retry_meta_not_not_found()
{ /* fake returns Pending, RetryAfter 7s → body has <meta name="retry-after" content="7"> and Problem.Pending text */ }   // Review Focus 2
[Fact] public async Task Profile_renders_heroes_and_null_stats_as_not_available() { /* fixture player with TroopPower null */ }
[Fact] public async Task Profile_never_shows_activity_fields() { /* body lacks "last_login"/online label keys */ }
[Fact] public async Task Stale_profile_shows_outdated_badge() { /* IsStale=true → "Data may be outdated" */ }   // Review Focus 4
[Fact] public async Task Unavailable_with_no_cache_renders_friendly_message_with_200_not_500() { … }   // Review Focus 4
[Fact] public async Task Compare_uses_single_batch_call() { /* 3 ids → fake.BatchCalls == 1 */ }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.** Add the EN and AR resource keys. Un-skip the Task 9 rate-limit test.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS. **Commit** with `feat: players lookup, profile and compare`.

---

### Task 11: Alliances (lookup, roster, compare)

**Files:**
- Create: `Features/Alliances/AllianceService.cs`, `AllianceViewModels.cs`, `Controllers/AlliancesController.cs`, `Views/Alliances/{Index,Details,Compare}.cshtml`
- Test: `Kingshot-Utils.Tests/Features/AllianceServiceTests.cs`, `AlliancesPagesTests.cs`

**Interfaces:**
- Consumes: `IdParsing`, `IMightPulseClient.GetAllianceAsync`, `PageResult<T>`.
- Produces:
  - `AllianceService`:
    - `Task<PageResult<AllianceDetailsVm>> GetAsync(int kid, string tag, CancellationToken ct)`, using `Info | Roster`.
    - `Task<PageResult<AllianceCompareVm>> CompareAsync((int kid, string tag) a, (int kid, string tag) b, CancellationToken ct)`.
  - `AllianceCompareVm` holds for each side: total power, member count, average power, max power, and TC-level buckets (`≤20`, `21–24`, `25–29`, `30+`, keyed by those labels). Each side also has a power distribution (counts per 10%-of-max band). Values are computed in the service, which is pure and testable.
  - Routes:
    - `GET /alliances` (form: kingdom + tag, plus the compare form)
    - `GET /alliances/{kid:int}/{tag}`
    - `GET /alliances/compare?a=1241:ABC&b=1250:XyZ`
  - Details page: info, data status, and a roster table sortable by power, kills, TC and rank. Rows link to `/players/{governorId}`, and names render `dir="auto"`.
  - Tags in generated links use `Uri.EscapeDataString`. Case is never changed anywhere.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public void Compare_computes_totals_averages_and_tc_buckets() { /* two hand-built rosters → exact numbers */ }
[Fact] public async Task Details_route_preserves_tag_case_and_encoding() { /* GET /alliances/1241/A%26b → fake received tag "A&b" */ }   // Review Focus 1
[Fact] public async Task Roster_links_to_player_pages() { … href="/players/{gid}" … }
[Fact] public async Task Unknown_alliance_shows_not_found_message() { … }
[Fact] public async Task Compare_with_bad_param_shows_validation() { /* a=foo → Validation message, no API call */ }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: alliances lookup, roster and compare`.

---

### Task 12: Kingdoms browser, kingdom page and leaderboards

**Files:**
- Create: `Features/Kingdoms/KingdomService.cs`, `KingdomViewModels.cs`, `Controllers/KingdomsController.cs`, `Views/Kingdoms/{Index,Details,Leaderboard}.cshtml`
- Modify: resources (add 26 board labels `Board.<slug>` in EN and AR)
- Test: `Kingshot-Utils.Tests/Features/KingdomsPagesTests.cs`

**Interfaces:**
- Consumes: `GetKingdomsAsync`, `GetKingdomAsync(includeBoards: true)`, `GetRanksAsync`, `LeaderboardCatalog`.
- Produces:
  - `KingdomService`:
    - `ListAsync(int page, CancellationToken ct)`
    - `GetAsync(int kid, CancellationToken ct)`
    - `GetBoardAsync(int kid, string slug, CancellationToken ct)`
    - All return `PageResult<…>`. An unknown slug returns `InvalidRequest` without calling the API.
  - Routes:
    - `GET /kingdoms?page=`
    - `GET /kingdoms/go?kid=` (validate, then redirect)
    - `GET /kingdoms/{kid:int}`
    - `GET /kingdoms/{kid:int}/boards/{slug}`
  - The kingdom page shows every kingdom stat from spec §5 that's present in the fixture, plus board totals and links to each board.
  - Leaderboard: a board picker (`<select>` of all 26) and a rank table. Alliance boards link to alliance pages, player boards to player pages.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public async Task Kingdom_list_paginates() { … page=2 forwarded … }
[Fact] public async Task Kingdom_page_links_all_26_boards() { … 26 hrefs "/kingdoms/1241/boards/" … }
[Fact] public async Task Unknown_board_slug_returns_validation_without_api_call() { … }
[Fact] public async Task Alliance_board_rows_link_to_alliance_pages_player_board_rows_to_players() { … }
[Fact] public void Every_board_has_en_and_ar_label() { /* resx contains Board.<slug> for all catalog slugs */ }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: kingdoms browser, kingdom page and leaderboards`.

---

### Task 13: KvK and Events pages

**Files:**
- Create: `Features/Kvk/KvkService.cs`, `Features/Events/EventsService.cs` (+ VMs), `Controllers/KvkController.cs`, `Controllers/EventsController.cs`, `Views/Kvk/{Index,Matchups}.cshtml`, `Views/Events/Index.cshtml`
- Test: `Kingshot-Utils.Tests/Features/KvkEventsPagesTests.cs`

**Interfaces:**
- Consumes: `GetKvkAsync`, `GetKvkScoresAsync`, `GetKvkMatchupsAsync`, `GetEventsAsync`, `ISiteSettingsService` (default kingdom = `HomeKingdomId`).
- Produces:
  - `KvkService.GetAsync(int kid, ct)` → `PageResult<KvkVm>`. It holds the matchup and the scores. **Scores `NotFound` / `scores_unavailable` is not an error:** `KvkVm.ScoresAvailable = false`.
  - `KvkService.GetMatchupsAsync(ct)`.
  - `EventsService.GetAsync(int kid, ct)` → `PageResult<EventsVm>`: categories with events. Times come from `begin_ts` / `end_ts` (Unix seconds) and are rendered as `<time data-local datetime="ISO-8601Z">`.
  - Routes:
    - `GET /kvk` (redirects to `/kvk/{home}` if set, otherwise shows a kingdom form)
    - `GET /kvk/{kid:int}`: matchup, opponent link, total score, a per-day table with status, and an auto-refresh `<meta name="retry-after" content="300">` while any day is `In Progress`.
    - `GET /kvk/matchups`
    - `GET /events` (same home-kingdom behaviour as `/kvk`)
    - `GET /events/{kid:int}`
  - `Forbidden` (`mighty_required`) shows the localized `Problem.Forbidden` message explaining that a Mighty key is needed.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public async Task Kvk_redirects_to_home_kingdom_when_set() { … }
[Fact] public async Task Kvk_without_published_scores_still_shows_matchup() { /* scores NotFound → 200, opponent shown, L["Kvk.ScoresNotPublished"] */ }
[Fact] public async Task In_progress_day_adds_5_minute_refresh() { … content="300" … }
[Fact] public async Task Event_times_render_as_utc_iso_time_elements() { /* begin_ts 1793000000 → datetime="2026-10-26T…Z" exact */ }
[Fact] public async Task Forbidden_shows_mighty_required_message() { … }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: KvK and events pages`.

---

### Task 14: Home dashboard

**Files:**
- Create: `Features/Home/HomeService.cs`, `HomeViewModels.cs`
- Modify: `Controllers/HomeController.cs`, `Views/Home/Index.cshtml`
- Test: `Kingshot-Utils.Tests/Features/HomePageTests.cs`

**Interfaces:**
- Consumes: `ISiteSettingsService`, `AllianceService.GetAsync`, `KingdomService.GetAsync`, `KvkService.GetAsync`, `EventsService.GetAsync`.
- Produces:
  - `HomeService.GetAsync(ct)` → `HomeVm(bool Configured, AllianceSummary? Alliance, KingdomSummary? Kingdom, KvkVm? Kvk, IReadOnlyList<EventItemVm> UpcomingEvents /* next 5 by begin_ts >= now */)`.
  - The four sections are fetched in parallel. **A failed section renders its own `_ApiProblem` and doesn't break the others.**
  - When it's not configured, show search boxes (player, alliance, kingdom) and a note `Home.NotConfigured` pointing the owner to `/admin`.
  - The "recent notable changes" section from spec §7.2 is phase 2. Leave it out.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Fact] public async Task Unconfigured_home_shows_search_and_setup_note() { … }
[Fact] public async Task Configured_home_shows_alliance_kvk_and_next_events() { … }
[Fact] public async Task One_failing_section_does_not_break_page() { /* events Unavailable, others Ok → 200, alliance shown, Problem.Unavailable shown once */ }
```
- [ ] **Step 2: Run.** Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run.** Expected: PASS. **Commit** with `feat: home dashboard`.

---

### Task 15: Docker packaging and README

**Files:**
- Create: `Dockerfile`, `docker-compose.yml`, `.dockerignore`, `README.md`
- Modify: `appsettings.json` (production defaults and a `ForwardedHeaders` note), `Program.cs` (`UseForwardedHeaders` for reverse proxies, so per-IP limits see the real client IP)

**Interfaces:**
- Produces:
  - Docker image:
    - Multi-stage: `mcr.microsoft.com/dotnet/sdk:10.0` builds, `mcr.microsoft.com/dotnet/aspnet:10.0` runs.
    - Runs as non-root and exposes 8080.
    - `docker-compose.yml` runs two services: `app` (this image) and `db` (`mysql:8.0` with `--character-set-server=utf8mb4 --collation-server=utf8mb4_0900_ai_ci`, a named volume `kingshot-mysql`, and a healthcheck). `app` depends on `db` being healthy. Credentials come from a `.env` file, which is git-ignored, with a committed `.env.example`.
  - README:
    - What the site is.
    - How to get a MightPulse key: at api.mightpulse.com, sign in with Discord, then "Create API key".
    - `dotnet user-secrets` setup.
    - The required env vars: `MightPulse__ApiKey`, `Admin__InitialPassword`, `ConnectionStrings__Default`.
    - `docker compose up -d`, or `docker run -e ConnectionStrings__Default=… -p 8080:8080` against an existing MySQL server.
    - Local development against the MySQL installed on Windows, including creating the app user (see Task 1, Step 0).
    - Backup via `/admin/backup`.
    - Which phases are done.

- [ ] **Step 1: Verify the build.** Run `docker build -t kingshot-utils .`. Expected: success. Docker isn't installed on the dev PC (checked 2026-11-12), so if that's still true, verify with `dotnet publish -c Release` instead and say the Docker files are untested.
- [ ] **Step 2: Smoke-test.** Run the published app against the local MySQL. `GET /` returns 200, and `/admin/login` works with the initial password. Restart the app and confirm the settings persisted.
- [ ] **Step 3: Run** `dotnet test`. Expected: all pass.
- [ ] **Step 4: Commit** with `chore: Docker packaging and README`.

---

### Task 16: Design finish review and DESIGN.md (Impeccable)

**Files:**
- Create: `.impeccable/review/desktop.png`, `.impeccable/review/mobile.png`, `.impeccable/review/mobile-ar.png`
- Create, via the documenter: `DESIGN.md`, `.impeccable/design.json`

- [ ] **Step 1: Run the app** with realistic data: home kingdom and alliance configured, real API key. Capture Home, a player profile, an alliance roster and the KvK page at 1440 px and at 390 px, in English and Arabic, into `.impeccable/review/`. Settle animations first, and open each capture to confirm it's valid.
- [ ] **Step 2: Run the detector.** Run `C:/Users/ABU-LAYLA/.claude/skills/impeccable/scripts/impeccable.cmd detect --json` over the changed views and CSS. Fix the mechanical findings.
- [ ] **Step 3: Spawn the finish reviewer.** Spawn `impeccable-finish-reviewer` fresh, with:
  - the request
  - `PRODUCT.md`
  - the direction contract path
  - the approved sketch as the critique reference
  - the screenshot paths
  - the detector findings
  - `craft-floor.md`
  Act on its disposition (ship / fix / rebuild / recapture), with at most two fix rounds.
- [ ] **Step 4: Spawn the documenter.** Spawn `impeccable-documenter` with the project root, the direction contract, `PRODUCT.md` and `reference/document.md` to write `DESIGN.md` and `.impeccable/design.json` from the built world. Verify both exist and carry the tokens.
- [ ] **Step 5: Commit** `PRODUCT.md`, `DESIGN.md`, `.impeccable/design.json`, `.impeccable/surfaces/` and `.impeccable/config.json` (if present) with `docs: design system for Chronicle Thread`.

---

## Self-review notes

- **Spec coverage, phase 1:**
  - §6 platform/storage/i18n/hosting/admin/access seam → Tasks 1, 2, 7, 8, 9, 15
  - §7.1 → 9
  - §7.2 → 14
  - §7.3 → 10
  - §7.4 → 11
  - §7.5 → 12
  - §7.6 / 7.7 → 13
  - §7.15 phase-1 parts → 8, 9
  - §7.18 seams → 2. Services in `Features/*` keep the controllers thin, so the Discord bot can call them later.
  - §7A → 7
  - §7B → Global Constraints and Task 4
  - §8 → 5, 6, 9
- **Deferred deliberately (later phases):** watchlist, snapshots, insights, map, scout report, merge planner, Bear Hunt, buff scheduler, event sign-ups, gift codes, and the phase-2+ admin sections.
