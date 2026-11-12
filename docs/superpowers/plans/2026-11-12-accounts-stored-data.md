# Accounts, Stored Data and Key Pool Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add Google/Discord/Facebook accounts with User/Owner roles and placeholder plans, store every MightPulse result in MySQL with "Last update" and a plan-aware shared refresh rule, gate features from an admin access panel, and replace the single API key with an encrypted, admin-managed key pool.

**Architecture:** Same ASP.NET Core MVC app. New folders: `Secrets/` (master key, encrypted key ring, `ISecretProtector`), `Accounts/` (users, providers, plans, owner), `Access/` (feature catalog and gates, next to the existing site-access seam), `MightPulse/Keys/` (key store and pool), `MightPulse/Storage/` (resource keys, stored copies, refresh). `ResilientMightPulseClient` stays the single gate to the API: memory cache → MySQL store → key pool → raw HTTP. Controllers ask `IAccessService` what the current visitor may see and strip view models before rendering.

**Tech Stack:** C# / .NET 10, ASP.NET Core MVC, MySQL 8 + MySqlConnector + Dapper, ASP.NET Data Protection, `Microsoft.AspNetCore.Authentication.Google` 10.0.x, `Microsoft.AspNetCore.Authentication.Facebook` 10.0.x, `AspNet.Security.OAuth.Discord` 10.x, xUnit + `Microsoft.AspNetCore.Mvc.Testing` + `Microsoft.Extensions.TimeProvider.Testing`.

**Spec:** `docs/superpowers/specs/2026-11-12-accounts-stored-data-design.md` (extends `docs/superpowers/specs/2026-11-11-kingshot-utils-design.md`).

## Global Constraints

- Everything in the phase 1 plan's Global Constraints still applies (`docs/superpowers/plans/2026-11-11-phase-1-foundation.md`): net10.0, `Kingshot_Utils` namespace, utf8mb4 / `utf8mb4_0900_ai_ci` on every table, parameterized SQL only, new numbered migrations only (never edit 0001/0002), EN + AR resources for every visible string with RTL, 360 px mobile width, UTC storage with `<time data-local>` display, "Chronicle Thread" visual direction (read `DESIGN.md` and `C:/Users/ABU-LAYLA/.claude/skills/impeccable/reference/craft-floor.md` before any UI edit), and the commit trailer:
  ```
  Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_01PBL5XPVEfNXfRkMbxNTMZk
  ```
- **This plan replaces** the phase 1 rule "API key … never stored in the database": keys are stored, encrypted (spec §8, §9).
- **Master key:** config `Secrets:MasterKey`, base64 of **at least 32 bytes**. *Plan call (stricter than spec §9):* required in **every** environment, Development included, because a dev database with secrets saved under a throwaway key would be unreadable on the next run. Missing/short → startup fails with a message that includes `dotnet user-secrets set "Secrets:MasterKey" "<base64>" --project Kingshot-Utils` and how to generate one (`[Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 }))` / `openssl rand -base64 32`).
- **No secret ever reaches a view, log, or exception message:** API keys show only as `kss_••••` + last 4; OAuth secrets show only "set" / "not set".
- **Auth schemes** (constants in `Accounts/AuthSchemes.cs`): `"User"` (site cookie `.KingshotUtils.User`, 30-day sliding, HttpOnly, SameSite=Lax because OAuth callbacks are cross-site, Secure outside Development), `"External"` (temporary cookie for the OAuth round-trip, 10 minutes), `"Admin"` (existing break-glass cookie, unchanged), and provider schemes `"Google"`, `"Discord"`, `"Facebook"`.
- **Claims** on the User cookie: `NameIdentifier` = user id, `Name` = display name, `Role` = each role key, `"stamp"` = security stamp. The Admin cookie additionally carries `Role = "owner"`.
- **Role keys:** `user`, `owner`. **Plan keys seeded:** `free`, `supporter`. **Audience strings:** `everyone`, `signed-in`, `plan:<key>`, `owner`, `off`.
- **Resource key format:** lowercase, colon-separated, produced only by `MightPulseResource.Key` and parsed only by `MightPulseResource.TryParse` (Task 9). Never accept a resource key from a request without `TryParse`.
- **Provider redirect paths:** `/signin-google`, `/signin-discord`, `/signin-facebook` (handler `CallbackPath`s), shown in admin as absolute URLs built from the current request's scheme and host.

## Review Focus

1. **A provider returns no email** (Facebook phone account, declined permission): the account is created with a null email, and the sign-in completes. → Task 4 test `Sign_in_without_email_creates_account_with_null_email`.
2. **A second provider reports a verified email that already belongs to another account:** no second account is created, and the user is told which provider to use. → Task 4 test `New_identity_with_taken_verified_email_returns_EmailInUse`, Task 6 test `Callback_with_taken_email_shows_link_instructions`.
3. **Every API key is blocked or invalid:** pages still render the stored copy, the refresh button is disabled with a reason, and admin shows which keys are blocked. → Task 3 test `All_keys_blocked_serves_stored_copy_with_QuotaExhausted`, Task 10 test `Refresh_button_disabled_when_no_key_available`.
4. **A forged or garbage resource key is posted to `/refresh`:** 400, with no API call made. → Task 10 test `Refresh_rejects_unparseable_resource_key`.
5. **A restricted feature still leaking into the HTML** (coordinates in the page source for a guest): → Task 14 test `Guest_profile_html_contains_no_coordinates`.

---

## File Structure

```
Kingshot-Utils/
  Secrets/
    MasterKey.cs                    load + validate Secrets:MasterKey
    MasterKeyXmlEncryptor.cs        IXmlEncryptor + IXmlDecryptor (AES-GCM) for the DP key ring
    SecretProtector.cs              ISecretProtector over IDataProtectionProvider, purpose constants
  MightPulse/Keys/
    ApiKeyStore.cs                  api_keys CRUD (encrypted)
    ApiKeyPool.cs                   per-key governor/breaker, selection, sticky, reporting
    ApiKeyImporter.cs               one-time import of MightPulse:ApiKey
    MightPulseClientFactory.cs      IMightPulseClientFactory: raw client bound to a lease
  MightPulse/Storage/
    MightPulseResource.cs           resource records, Key, TryParse
    StoredResourceStore.cs          stored_resources table
    RefreshPolicy.cs                pure refresh decision
    RefreshService.cs               evaluates policy, logs, calls refresher
    BackgroundRefreshQueue.cs       Channel + hosted consumer (auto-refresh on view)
    HomeRefreshJob.cs               hosted scheduled refresh + refresh_log pruning
  Accounts/
    AuthSchemes.cs, Roles.cs
    ExternalIdentity.cs             provider-neutral identity + claim mapping per provider
    AccountService.cs               sign-in/create/link/unlink/delete/primary email/ban/owner
    AuthProviderStore.cs            auth_providers table (encrypted secret), enable/disable
    ProviderOptionsSetup.cs         IPostConfigureOptions for Google/Discord/Facebook
    SecurityStampValidator.cs       cookie OnValidatePrincipal (5 min)
    PlanService.cs                  plans + user_plans, effective plan
    CurrentVisitor.cs               scoped: user id, roles, effective plan
  Access/
    FeatureCatalog.cs               feature definitions + defaults
    FeatureAccessStore.cs           feature_access table, cached
    AccessService.cs                IAccessService: GateAsync/CanAsync
    RequireFeatureAttribute.cs      action filter for page-level gates
  Controllers/
    AccountController.cs            /signin, /signin/callback, /signout, /account/*
    RefreshController.cs            POST /refresh
    PlansController.cs, PrivacyController.cs
    AdminKeysController.cs, AdminProvidersController.cs, AdminUsersController.cs,
    AdminPlansController.cs, AdminAccessController.cs, AdminDataController.cs   (all under /admin/...)
  Views/Shared/_AdminNav.cshtml, _FeatureGate.cshtml, _DataStatus.cshtml (changed)
  Data/Migrations/0003_reset_key_ring.sql … 0010_feature_access.sql (one per task, numbered in task order)
Kingshot-Utils.Tests/
  Secrets/, Keys/, Accounts/, Storage/, Access/   (one test file per production file above)
  Infrastructure/UserSession.cs, TestSignInStartupFilter.cs, FakeMightPulseClientFactory.cs
```

New admin pages are separate controllers under `/admin/<area>` sharing `_AdminNav` with the existing `/admin?tab=` tabs, so `AdminController` doesn't grow further.

---

### Task 1: Master key and encrypted key ring

**Files:**
- Create: `Kingshot-Utils/Secrets/MasterKey.cs`, `Secrets/MasterKeyXmlEncryptor.cs`, `Secrets/SecretProtector.cs`, `Data/Migrations/0003_reset_key_ring.sql`
- Modify: `Data/MySqlXmlRepository.cs` (`AddMySqlDataProtection`), `Program.cs`, `Kingshot-Utils.Tests/Infrastructure/SiteFactory.cs`, `.env.example`, `docker-compose.yml`, `README.md`
- Test: `Kingshot-Utils.Tests/Secrets/MasterKeyTests.cs`, `Secrets/KeyRingEncryptionTests.cs`, `Secrets/SecretProtectorTests.cs`

**Interfaces:**
- Produces:
  - `sealed class MasterKey { static MasterKey FromConfiguration(IConfiguration c); ReadOnlySpan<byte> Bytes { get; } }`. It throws `InvalidOperationException` with the setup message (Global Constraints) when the key is missing, isn't base64, or is under 32 bytes.
  - `interface ISecretProtector { string Protect(string purpose, string plaintext); string? Unprotect(string purpose, string protectedText); }`. `Unprotect` returns null when the data can't be decrypted (wrong key, tampered).
  - `static class SecretPurposes { const string MightPulseKey = "secret.mightpulse-key"; const string OAuthClientSecret = "secret.oauth-client-secret"; }`

- [ ] **Step 1: Write failing tests**
  - `MasterKeyTests`: `Missing_key_throws_with_setup_command` (message contains `dotnet user-secrets set "Secrets:MasterKey"`), `Short_key_throws` (16 bytes), `Non_base64_throws`, `Valid_32_byte_key_loads`.
  - `KeyRingEncryptionTests` (SiteFactory): after resolving `ISecretProtector` and protecting a value, `SELECT xml FROM data_protection_keys` rows don't contain `<masterKey` in plain form and do contain the encryptor's element name (`encryptedSecret` from the `MasterKeyXmlEncryptor` output). `Second_factory_with_different_master_key_cannot_unprotect` (same DB, different `Secrets:MasterKey` → `Unprotect` returns null).
  - `SecretProtectorTests`: `Round_trips_arabic_text`, `Wrong_purpose_returns_null`.
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Secrets"`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement.**
  - The `MasterKeyXmlEncryptor` encrypts the key element with AES-GCM: a 12-byte random nonce and a 16-byte tag, all base64 inside `<encryptedKey><nonce/><tag/><value/></encryptedKey>`. It returns `EncryptedXmlInfo(element, typeof(MasterKeyXmlDecryptor))`. The decryptor gets `MasterKey` from `IServiceProvider` (DP activates decryptors with a service provider).
  - Wire it in `AddMySqlDataProtection` through `KeyManagementOptions.XmlEncryptor`.
  - Register `MasterKey` as a singleton, resolved in `Program.cs` before migrations so startup fails fast.
  - Migration `0003_reset_key_ring.sql` is `DELETE FROM data_protection_keys;` so no plaintext key survives. That signs everyone out once.
  - `SiteFactory` defaults gain `["Secrets:MasterKey"] = "<fixed 32-byte base64 test key>"`.
  - `.env.example` and compose gain `SECRETS_MASTER_KEY` → `Secrets__MasterKey`. The README explains generating the key and that losing it means re-entering the keys in admin.
- [ ] **Step 4: Run** `dotnet test`. Expected: all pass, including the existing `DataProtectionKeysTests`. Update its assertions if they read the key XML.
- [ ] **Step 5: Commit** `feat: master key encrypts the data protection key ring`

### Task 2: API key store and admin keys page

**Files:**
- Create: `Data/Migrations/0004_api_keys.sql`, `MightPulse/Keys/ApiKeyStore.cs`, `MightPulse/Keys/ApiKeyImporter.cs`, `Controllers/AdminKeysController.cs`, `Views/AdminKeys/Index.cshtml`, `Views/Shared/_AdminNav.cshtml`
- Modify: `Views/Admin/Index.cshtml` (use `_AdminNav`, remove the "API key status" block), `Program.cs`, resources
- Test: `Kingshot-Utils.Tests/Keys/ApiKeyStoreTests.cs`, `Keys/AdminKeysPageTests.cs`

**Interfaces:**
- Consumes: `ISecretProtector`, `SecretPurposes.MightPulseKey` (Task 1).
- Produces:
  - `sealed record ApiKeyRecord(int Id, string Label, string Last4, bool Enabled, bool Invalid, DateTime CreatedUtc, DateTime? LastUsedUtc)`
  - `sealed class ApiKeyStore(IMySqlDb db, ISecretProtector protector)` with:
    - `Task<IReadOnlyList<ApiKeyRecord>> ListAsync(ct)`
    - `Task<IReadOnlyList<(ApiKeyRecord Record, string Secret)>> ListUsableAsync(ct)` (enabled, not invalid, decrypted; undecryptable rows are skipped and flagged invalid)
    - `Task<int> AddAsync(string label, string secret, ct)`
    - `Task SetEnabledAsync(int id, bool enabled, ct)`
    - `Task MarkInvalidAsync(int id, ct)`, which also disables the key
    - `Task DeleteAsync(int id, ct)`
    - `Task TouchAsync(int id, DateTime utc, ct)`
    - `event Action? Changed`
  - `sealed class ApiKeyImporter(ApiKeyStore store, IConfiguration config)` with `Task<bool> ImportIfEmptyAsync(ct)`: when the table is empty and `MightPulse:ApiKey` is set, it adds the key with label `"Imported from configuration"`.

- [ ] **Step 1: Write failing tests**
  - `ApiKeyStoreTests`:
    - `Add_stores_ciphertext_not_plaintext`: the raw `SELECT encrypted_key` doesn't contain the secret, and `last4` is the last 4 characters.
    - `ListUsable_decrypts`
    - `MarkInvalid_disables_and_excludes_from_usable`
    - `Importer_imports_once_when_empty`: the second call returns false and the count stays 1.
    - `Importer_skips_when_config_empty`
  - `AdminKeysPageTests` (owner via `AdminSession`):
    - `Keys_page_requires_owner`
    - `Add_key_tests_it_with_usage_before_saving`: the fake `/usage` returns Unauthorized → not saved, error shown.
    - `Saved_key_is_shown_masked_only`: the HTML contains `••••` + last 4 and never the full secret.
    - `Disable_and_delete_work`
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Keys"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Table `api_keys`: id INT AI PK, label VARCHAR(80), encrypted_key TEXT, last4 CHAR(4), enabled BOOL, invalid BOOL, created_utc, last_used_utc NULL.
  - The add form trims the key and requires a label of 1–80 chars and a key of 8–200 chars.
  - Before saving, the key is tested through a raw client bound to the candidate key (Task 3's factory isn't built yet, so construct `MightPulseHttpClient` with that key directly). The test calls `GetUsageAsync`, and only `Ok` saves.
  - `ApiKeyImporter.ImportIfEmptyAsync` runs in `Program.cs` right after migrations.
  - `_AdminNav` links: Settings, Controls, Status, Password, API keys; later tasks add their own links.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: encrypted MightPulse API key store with admin page`

### Task 3: Key pool behind the resilient client

**Files:**
- Create: `MightPulse/Keys/ApiKeyPool.cs`, `MightPulse/Keys/MightPulseClientFactory.cs`, `Kingshot-Utils.Tests/Infrastructure/FakeMightPulseClientFactory.cs`
- Modify: `MightPulse/MightPulseHttpClient.cs` (key and force-fresh passed in, not read from options), `MightPulse/ResilientMightPulseClient.cs`, `MightPulse/MightPulseServiceCollectionExtensions.cs`, `Features/Admin/AdminStatusService.cs` + status view (per-key health instead of the single governor), `Kingshot-Utils.Tests/MightPulse/ResilientMightPulseClientTests.cs`, `MightPulse/MightPulseHttpClientTests.cs`
- Test: `Kingshot-Utils.Tests/Keys/ApiKeyPoolTests.cs`

**Interfaces:**
- Consumes: `ApiKeyStore.ListUsableAsync`, `MarkInvalidAsync`, `TouchAsync`, `Changed` (Task 2).
- Produces:
  - `sealed record ApiKeyLease(int KeyId, string Secret, QuotaGovernor Governor, CircuitBreaker Breaker)`
  - `sealed record ApiKeyHealth(int KeyId, string Label, string Last4, bool Enabled, bool Invalid, bool BreakerOpen, DateTimeOffset? BlockedUntil, RateLimitSnapshot? Latest)`
  - `sealed class ApiKeyPool(ApiKeyStore store, TimeProvider time)` (singleton) with:
    - `Task<ApiKeyLease?> AcquireAsync(string resourceKey, CallPriority priority, int interactiveDailyReserve, CancellationToken ct)`. It returns null when no key can serve.
    - `void Report(ApiKeyLease lease, MightPulseStatus status, TimeSpan? retryAfter)`
    - `Task ReloadAsync(ct)`, also called on `store.Changed`
    - `IReadOnlyList<ApiKeyHealth> Snapshot()`
    - `bool AnyAvailable(CallPriority p, int reserve)`
  - `interface IMightPulseClientFactory { IMightPulseClient ForLease(ApiKeyLease lease, bool forceFresh); }`. The real implementation creates a `MightPulseHttpClient` from `IHttpClientFactory`, sends `lease.Secret`, adds `&max_age=0` to player calls when `forceFresh`, and wires `RateLimitObserved` to `lease.Governor.Observe`.
  - `ResilientMightPulseClient` constructor becomes `(IMightPulseClientFactory factory, ApiKeyPool pool, MightPulseCache cache, ISiteSettingsService settings, TimeProvider time)`. The resource store is added in Task 9.

- [ ] **Step 1: Write failing tests** in `ApiKeyPoolTests` (FakeTimeProvider; `ApiKeyStore` against SiteFactory DB, or an in-memory seam if the implementer extracts `IApiKeyStore`):
  - `Picks_key_with_most_daily_quota_left`: snapshots of 100 and 900 remaining → the 900 key.
  - `Same_resource_within_10_minutes_sticks_to_same_key`; `Sticky_expires_after_10_minutes`.
  - `QuotaExhausted_blocks_key_until_retry_after_and_next_key_is_used`.
  - `Unauthorized_marks_key_invalid_and_disables_it` (store row `invalid=1, enabled=0`).
  - `Five_unavailable_results_open_that_keys_breaker_only`.
  - `Background_refused_when_combined_remaining_at_or_below_reserve`: two keys at 1,000 + 1,500 and a reserve of 3,000 → null for Background, a lease for Interactive.
  - `No_keys_returns_null`.
  - In `ResilientMightPulseClientTests`, adapt the existing tests to the fake factory and add `All_keys_blocked_serves_stored_copy_with_QuotaExhausted` (a memory-cached copy is returned with `IsStale = true`; the status of a cold call is `QuotaExhausted`, ErrorCode `"no_key"`).
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Pool|FullyQualifiedName~Resilient"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Each key has its own `QuotaGovernor` and `CircuitBreaker` (the existing classes).
  - A key is selectable when it's enabled, not invalid, `Governor.CanSpend(Interactive, 0)` holds and `Breaker.TryAcquire()` succeeds.
  - Background calls are additionally refused when the sum of known `RemainingDay` across selectable keys is ≤ reserve. A key with an unknown snapshot counts as having room.
  - The sticky map is `ConcurrentDictionary<string,(int KeyId, DateTimeOffset Until)>`, 10 minutes, and is pruned when it passes 5,000 entries.
  - `Report`:
    - `QuotaExhausted` → `Governor.Block(retryAfter ?? 60 s)`
    - `Unauthorized`/`Forbidden` → `MarkInvalidAsync` (fire-and-forget with logging), then remove the key from the pool
    - `Unavailable` → `Breaker.RecordFailure()`
    - else → `RecordSuccess()` and `TouchAsync`
  - Remove the singleton `QuotaGovernor`/`CircuitBreaker` registrations; grep their other users (`AdminStatusService`) and switch them to `pool.Snapshot()`.
  - `MightPulseOptions.ApiKey` stays only for the importer.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: spread MightPulse calls across a key pool with per-key failover`

### Task 4: Accounts schema and AccountService

**Files:**
- Create: `Data/Migrations/0005_accounts.sql`, `Accounts/Roles.cs`, `Accounts/ExternalIdentity.cs`, `Accounts/AccountService.cs`
- Test: `Kingshot-Utils.Tests/Accounts/AccountServiceTests.cs`, `Accounts/ExternalIdentityTests.cs`

**Interfaces:**
- Produces:
  - `sealed record ExternalIdentity(string Provider, string ProviderKey, string? DisplayName, string? Email, bool EmailVerified, string? AvatarUrl)`. `static ExternalIdentity? FromPrincipal(string provider, ClaimsPrincipal p)` reads `NameIdentifier`, `Name`, `Email`, and verification from:
    - Google: claim `email_verified` == "true"
    - Discord: claim `urn:discord:verified` == "true"
    - Facebook: always false (*plan call:* Facebook gives no verification flag, so treat it as unverified)
  - `sealed record UserAccount(long Id, string DisplayName, string? AvatarUrl, string? Email, bool EmailVerified, string SecurityStamp, DateTime CreatedUtc, DateTime? LastSeenUtc, DateTime? BannedUtc, IReadOnlyList<string> Roles, IReadOnlyList<UserLogin> Logins)`
  - `sealed record UserLogin(string Provider, string? Email, bool EmailVerified, DateTime CreatedUtc)`
  - `abstract record SignInOutcome` with these cases:
    - `SignedIn(UserAccount User)`
    - `Created(UserAccount User)`
    - `EmailInUse(IReadOnlyList<string> ExistingProviders)`
    - `Banned`
  - `sealed class AccountService(IMySqlDb db, TimeProvider time)` with:
    - `Task<SignInOutcome> SignInExternalAsync(ExternalIdentity id, ct)`
    - `Task<UserAccount?> GetAsync(long userId, ct)`
    - `Task<LinkResult> LinkAsync(long userId, ExternalIdentity id, ct)`, where `enum LinkResult { Linked, AlreadyLinkedHere, BelongsToAnotherAccount, EmailInUse }`
    - `Task<bool> UnlinkAsync(long userId, string provider, ct)`, which refuses to remove the last login
    - `Task<bool> SetPrimaryEmailFromAsync(long userId, string provider, ct)`
    - `Task DeleteAsync(long userId, ct)`
    - `Task SetBannedAsync(long userId, bool banned, ct)`, which rotates the stamp
    - `Task<string?> GetStampAsync(long userId, ct)`, which returns null when the user is deleted or banned
    - `Task TouchLastSeenAsync(long userId, ct)`

- [ ] **Step 1: Write failing tests** (SiteFactory DB):
  - `First_sign_in_creates_account_with_user_role`
  - `Same_identity_signs_into_same_account`
  - `Sign_in_without_email_creates_account_with_null_email`
  - `New_identity_with_taken_verified_email_returns_EmailInUse` (lists `["Google"]`)
  - `Unverified_email_never_matches_existing_account` (creates a second account)
  - `Two_unverified_accounts_may_share_an_email`
  - `Later_verified_email_replaces_unverified_primary` (via `LinkAsync`)
  - `Link_identity_owned_by_other_account_returns_BelongsToAnotherAccount`
  - `Unlink_last_login_refused`
  - `Delete_removes_user_and_logins`
  - `Banned_user_sign_in_returns_Banned`
  - `Ban_rotates_security_stamp`
  - `ExternalIdentityTests`: Google, Discord and Facebook claim sets map as specified; a missing `NameIdentifier` → null.
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Accounts"`. Expected: FAIL.
- [ ] **Step 3: Implement migration `0005_accounts.sql`:**
  - `users`:
    - id BIGINT AI PK, display_name VARCHAR(100), avatar_url VARCHAR(500) NULL
    - email VARCHAR(254) NULL, email_verified BOOL NOT NULL DEFAULT 0
    - `verified_email VARCHAR(254) AS (CASE WHEN email_verified THEN email END) STORED UNIQUE`
    - password_hash VARCHAR(500) NULL (spec §5.1 preparation, unused)
    - security_stamp CHAR(32), created_utc, last_seen_utc NULL, banned_utc NULL
  - `user_logins`: provider VARCHAR(20), provider_key VARCHAR(200), user_id FK→users ON DELETE CASCADE, email NULL, email_verified, display_name NULL, created_utc; PK (provider, provider_key).
  - `roles`: id TINYINT PK, role_key VARCHAR(30) UNIQUE, name. Seed (1,'user'), (2,'owner').
  - `user_roles`: user_id FK CASCADE, role_id; PK (user_id, role_id).
  - A trigger-free "one owner" rule is enforced in code (Task 7).

  Store emails lower-cased and trimmed. `SignInExternalAsync` runs in one transaction:
  1. Look up the login, then return `Banned` / `SignedIn`.
  2. For a verified email, check `verified_email` and return `EmailInUse` with that account's providers.
  3. Otherwise insert the user, login and `user` role, then return `Created`.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: accounts, logins and roles with email rules`

### Task 5: Sign-in providers configuration (admin)

**Files:**
- Create: `Accounts/AuthProviderStore.cs`, `Accounts/ProviderOptionsSetup.cs`, `Accounts/AuthSchemes.cs`, `Controllers/AdminProvidersController.cs`, `Views/AdminProviders/Index.cshtml`
- Create: `Data/Migrations/0006_auth_providers.sql`
- Modify: `Program.cs`, `_AdminNav`, the csproj (three package references), resources and the README (provider console steps)
- Test: `Kingshot-Utils.Tests/Accounts/AuthProviderStoreTests.cs`, `Accounts/AdminProvidersPageTests.cs`

**Interfaces:**
- Consumes: `ISecretProtector`, `SecretPurposes.OAuthClientSecret`.
- Produces:
  - `static class AuthProviders { const string Google = "Google", Discord = "Discord", Facebook = "Facebook"; static IReadOnlyList<string> All; }`
  - `sealed record AuthProviderConfig(string Provider, bool Enabled, string? ClientId, bool HasSecret)`
  - `sealed class AuthProviderStore(IMySqlDb db, ISecretProtector protector, IConfiguration config)` (singleton, cached) with:
    - `IReadOnlyList<AuthProviderConfig> GetAll()` (sync, from cache; loaded at startup)
    - `(string ClientId, string Secret)? GetCredentials(string provider)`
    - `bool IsEnabled(string provider)`
    - `Task SaveAsync(string provider, string clientId, string? newSecret, ct)`, where a null secret keeps the old one
    - `Task<bool> SetEnabledAsync(string provider, bool enabled, ct)`, which returns false when enabling without credentials
    - `Task<int> CountUsersOnlyReachableThroughAsync(string provider, ct)`
    - `event Action<string>? Changed`
    - `Task ImportFromConfigurationAsync(ct)`, which reads `Authentication:{Provider}:ClientId` / `ClientSecret` when a row is missing and leaves the provider disabled

- [ ] **Step 1: Write failing tests:**
  - `Providers_ship_disabled`
  - `Enable_without_credentials_refused`
  - `Secret_stored_encrypted`
  - `Save_without_secret_keeps_previous_secret`
  - `Count_users_only_reachable_through_provider` (a user with Google only counts 1; a user with Google and Discord counts 0)
  - Page tests:
    - `Providers_page_shows_redirect_urls` (contains `/signin-google`, `/signin-discord`, `/signin-facebook`)
    - `Secret_never_rendered` (only "set")
    - `Disable_shows_only_reachable_count_warning`
  - `Saving_credentials_takes_effect_without_restart`: after save, `IOptionsMonitor<GoogleOptions>.Get("Google").ClientId` equals the new value.
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Provider"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Table `auth_providers`: provider VARCHAR(20) PK, enabled BOOL, client_id VARCHAR(300) NULL, encrypted_secret TEXT NULL, updated_utc.
  - Register `AddGoogle`, `AddDiscord` and `AddFacebook` with `SignInScheme = "External"`.
    - Google: `o.ClaimActions.MapJsonKey("email_verified","email_verified")`.
    - Discord: scopes `identify email`, plus `o.ClaimActions.MapJsonKey("urn:discord:verified","verified")`.
    - Facebook: `email` scope and `Fields` including `email` and `picture`.
  - `ProviderOptionsSetup : IPostConfigureOptions<GoogleOptions>, <DiscordAuthenticationOptions>, <FacebookOptions>` fills ClientId/Secret from the store. When none are stored it uses the placeholder `"not-configured"`, so options validation passes; the routes refuse disabled providers anyway.
  - On `Changed`, call `IOptionsMonitorCache<T>.TryRemove(scheme)`.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: admin-managed Google, Discord and Facebook sign-in settings`

### Task 6: Sign-in flow and account page

**Files:**
- Create: `Controllers/AccountController.cs`, `Views/Account/SignIn.cshtml`, `Views/Account/Index.cshtml`, `Views/Account/EmailInUse.cshtml`, `Accounts/SecurityStampValidator.cs`, `Accounts/CurrentVisitor.cs`, `Kingshot-Utils.Tests/Infrastructure/TestSignInStartupFilter.cs`, `Infrastructure/UserSession.cs`
- Modify: `Program.cs` (User + External cookies, default scheme `User`), `Views/Shared/_Layout.cshtml` (sign-in link / account menu), resources
- Test: `Kingshot-Utils.Tests/Accounts/SignInFlowTests.cs`, `Accounts/AccountPageTests.cs`

**Interfaces:**
- Consumes: `AccountService` (Task 4), `AuthProviderStore.IsEnabled` (Task 5).
- Produces:
  - Routes:
    - `GET /signin?returnUrl=`
    - `POST /signin/{provider}` (challenge; antiforgery)
    - `GET /signin/callback`
    - `POST /signout`
    - `GET /account`
    - `POST /account/link/{provider}`
    - `POST /account/unlink/{provider}`
    - `POST /account/primary-email/{provider}`
    - `POST /account/delete`
  - `sealed class CurrentVisitor` (scoped): `long? UserId`, `bool IsSignedIn`, `bool IsOwner`, `IReadOnlyList<string> Roles`, built from `HttpContext.User`. The Admin cookie counts as owner with `UserId = null`.
  - Test helper `UserSession.SignedInAsync(SiteFactory f, ExternalIdentity id)` → a cookie-carrying session. `TestSignInStartupFilter` maps `POST /__test/signin` (calls `SignInExternalAsync` and signs into `"User"`) and `POST /__test/external` (signs into `"External"` with the given identity's claims, for exercising `/signin/callback`). It's added only via `SiteFactory.ConfigureTestServices`.

- [ ] **Step 1: Write failing tests:**
  - `Signin_page_lists_only_enabled_providers`
  - `Challenge_for_disabled_provider_returns_404`
  - `Callback_creates_user_and_signs_in` (via `/__test/external` then `/signin/callback`; `.KingshotUtils.User` cookie set; redirect to the return URL)
  - `Callback_rejects_non_local_return_url` (→ `/`)
  - `Callback_with_taken_email_shows_link_instructions` (page names "Google"; no user row added)
  - `Banned_user_callback_is_refused`
  - `Link_from_account_page_adds_second_provider` (callback with `Items["link"] = userId`)
  - `Unlink_last_provider_shows_error`
  - `Delete_account_signs_out_and_removes_user`
  - `Banned_user_cookie_is_rejected_after_validation_interval` (FakeTimeProvider + 5 min advance → anonymous)
  - `Signout_clears_cookie`
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~SignInFlow|FullyQualifiedName~AccountPage"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - The challenge sets `RedirectUri = /signin/callback`, plus `Items["returnUrl"]` and, for linking, `Items["link"]`.
  - The callback authenticates `"External"`, maps through `ExternalIdentity.FromPrincipal`, calls the service, signs out `"External"`, and signs in `"User"` with claims as in Global Constraints.
  - `SecurityStampValidator.ValidateAsync(CookieValidatePrincipalContext)` re-checks `GetStampAsync` when 5 minutes have passed since `issued` (stored in the auth properties), rejects and signs out on a mismatch or null, and touches last seen.
  - The layout shows "Sign in", or the avatar and name with a menu (Account, Sign out). On phones it lives in the existing header.
  - Sign-in buttons follow each provider's branding rules (official mark, provider name, neutral styling).
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: sign in with Google, Discord or Facebook and manage linked accounts`

### Task 7: Owner role, claim, recovery and transfer

**Files:**
- Modify: `Admin/AdminAuth.cs` (policy), `Program.cs`, `Controllers/AdminController.cs` (claim action), `Views/Admin/Login.cshtml` (link to `/signin`), `Accounts/AccountService.cs`
- Create: `Views/Admin/Claim.cshtml`
- Test: `Kingshot-Utils.Tests/Accounts/OwnerTests.cs`; update `Admin/AdminAuthTests.cs`

**Interfaces:**
- Consumes: `AdminCredentialService.VerifyAsync`, `CurrentVisitor`.
- Produces:
  - `AccountService.Task<bool> OwnerExistsAsync(ct)`
  - `Task<ClaimOwnerResult> ClaimOwnerAsync(long userId, ct)` (`Claimed`, `OwnerAlreadyExists`), called only after the controller verifies the password
  - `Task TransferOwnerAsync(long fromUserId, long toUserId, ct)`, done in a transaction
  - `AdminAuth.OwnerPolicy` now accepts schemes `User` and `Admin` and requires `Role = owner`.

- [ ] **Step 1: Write failing tests:**
  - `Signed_in_user_without_owner_sees_claim_form_when_no_owner_exists`
  - `Claim_with_correct_password_grants_owner_role`
  - `Claim_with_wrong_password_refused_and_throttled` (reuse `LoginThrottle`)
  - `Claim_form_absent_once_owner_exists` (403 for other users)
  - `Anonymous_admin_redirects_to_signin_with_break_glass_link`
  - `Break_glass_password_login_still_reaches_admin`
  - `Transfer_moves_owner_role_and_old_owner_keeps_user_role`
  - `Owner_cannot_be_banned_or_deleted` (service throws / admin page refuses)
- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Owner|FullyQualifiedName~AdminAuth"`. Expected: FAIL.
- [ ] **Step 3: Implement** the policy and the claim action at `GET/POST /admin/claim`. An authenticated non-owner hitting `/admin` is redirected there while no owner exists. Re-issue the User cookie after a claim so the role claim appears immediately.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: owner account claimed with the owner password, break-glass kept`

### Task 8: Plans, Users admin, Plans page, privacy pages

**Files:**
- Create: `Data/Migrations/0007_plans.sql`, `Accounts/PlanService.cs`, `Controllers/AdminUsersController.cs`, `Controllers/AdminPlansController.cs`, `Controllers/PlansController.cs`, `Controllers/PrivacyController.cs`, views for each
- Modify: `Accounts/CurrentVisitor.cs` (adds `EffectivePlan`), `_AdminNav`, `_Layout` (footer links to privacy), resources
- Test: `Kingshot-Utils.Tests/Accounts/PlanServiceTests.cs`, `Accounts/AdminUsersPageTests.cs`, `Accounts/PublicPagesTests.cs`

**Interfaces:**
- Produces:
  - `sealed record Plan(int Id, string Key, string Name, string? DisplayPrice, int RefreshMinAgeMinutes, int RefreshesPerHour, int Rank, bool IsDefault, bool Enabled)`
  - `sealed class PlanService(IMySqlDb db, TimeProvider time)` with:
    - `Task<IReadOnlyList<Plan>> ListAsync(ct)`
    - `Task<Plan> DefaultAsync(ct)`
    - `Task<Plan> EffectiveFor(long? userId, ct)`, where an anonymous or expired user gets the default plan
    - `Task AssignAsync(long userId, int planId, DateTime? endsUtc, long? assignedBy, string? note, ct)`
    - `Task EndAsync(long userId, ct)`
    - `Task SaveAsync(Plan plan, ct)`
    - `Task<bool> DeleteAsync(int planId, ct)`, which refuses the default plan or a plan with active assignments
  - `CurrentVisitor.Task<Plan> GetPlanAsync(ct)`

- [ ] **Step 1: Write failing tests:**
  - `Seeded_plans_are_free_default_and_supporter` (free: 30 min / 20 per hour / rank 0 / default; supporter: "$2 / month" / 5 / 100 / rank 10)
  - `Anonymous_gets_default_plan`
  - `Assigned_plan_applies`
  - `Expired_assignment_falls_back_to_default` (FakeTimeProvider)
  - `Cannot_delete_default_plan`
  - Users page:
    - `Search_by_email_and_name`
    - `Assign_plan_with_end_date`
    - `Ban_and_unban`
    - `Shows_verified_badge`
    - `Requires_owner`
  - Public pages:
    - `Plans_page_lists_enabled_plans_with_coming_soon_button`
    - `Privacy_and_delete_data_pages_render_in_en_and_ar`
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Table `plans`: id INT AI PK, plan_key VARCHAR(30) UNIQUE, name VARCHAR(60), display_price VARCHAR(40) NULL, refresh_min_age_minutes INT, refreshes_per_hour INT, plan_rank INT, is_default BOOL, enabled BOOL.
  - Table `user_plans`: user_id PK FK CASCADE, plan_id FK, starts_utc, ends_utc NULL, assigned_by BIGINT NULL, note VARCHAR(200) NULL.
  - Plan editing validates min age 0–1440 and per-hour 1–10,000, and keeps exactly one default.
  - Privacy copy states what spec §5.1 says is stored (display name, avatar URL, email if the provider gives one, provider IDs, refresh history) and how to delete it.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: placeholder plans, user management and privacy pages`

### Task 9: Stored MightPulse data

**Files:**
- Create: `Data/Migrations/0008_stored_data.sql`, `MightPulse/Storage/MightPulseResource.cs`, `MightPulse/Storage/StoredResourceStore.cs`
- Modify: `MightPulse/MightPulseResult.cs` (adds `string? ResourceKey`, `DateTimeOffset? DataTime`), `MightPulse/ResilientMightPulseClient.cs`, `Features/PageResult.cs` (carries `ResourceKey`, `DataTime`), the existing resilient-client tests
- Test: `Kingshot-Utils.Tests/Storage/MightPulseResourceTests.cs`, `Storage/StoredResourceStoreTests.cs`, `MightPulse/ResilientMightPulseClientTests.cs`

**Interfaces:**
- Produces:
  - `abstract record MightPulseResource { abstract string Key { get; } static bool TryParse(string? key, out MightPulseResource? r); }` with these subtypes and keys:

    | Subtype | Key |
    |---|---|
    | `PlayerResource(string Id, PlayerIdType IdType)` | `player:<idtype>:<id>` |
    | `PlayersBatchResource(IReadOnlyList<string> Ids)` | `players:<sorted ids joined by ,>` |
    | `AllianceResource(int Kid, string Tag)` | `alliance:<kid>:<tag>` (tag case kept) |
    | `KingdomResource(int Kid)` | `kingdom:<kid>`, always with boards |
    | `RanksResource(int Kid, string Board)` | `ranks:<kid>:<board>` |
    | `EventsResource(int Kid)` | `events:<kid>` |
    | `KvkResource(int Kid)` | `kvk:<kid>` |
    | `KvkScoresResource(int Kid)` | `kvkscores:<kid>` |
    | `KvkMatchupsResource()` | `kvkmatchups` |
    | `KingdomsPageResource(int Page, int Size)` | `kingdoms:<page>:<size>` |

    `TryParse` validates with `IdParsing` rules (kingdom range, tag length, numeric ids, board slug from `LeaderboardCatalog`).
  - `sealed record StoredCopy(string Key, string Json, MightPulseStatus Status, DateTimeOffset FetchedUtc, int DataAgeSeconds, int? ApiKeyId, long? RefreshedByUserId)`. Its `DataTime` = FetchedUtc − DataAgeSeconds.
  - `sealed class StoredResourceStore(IMySqlDb db)` with:
    - `Task<StoredCopy?> GetAsync(string key, ct)`
    - `Task SaveAsync(StoredCopy copy, ct)` (upsert)
    - `Task<bool> DeleteAsync(string key, ct)`
    - `Task<int> DeleteAllAsync(ct)`
    - `Task<StoredStats> StatsAsync(ct)`
    - `Task<IReadOnlyList<StoredCopy>> SearchAsync(string? prefix, int take, ct)`
  - `interface IMightPulseRefresher { Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct); }`, implemented by `ResilientMightPulseClient` and registered as the same singleton instance.

- [ ] **Step 1: Write failing tests:**
  - `MightPulseResourceTests`:
    - `Every_subtype_round_trips_through_TryParse`
    - `TryParse_rejects` with `[Theory]` cases: `""`, `"player:governor:abc"`, `"kingdom:0"`, `"kingdom:99999"`, `"ranks:1:not-a-board"`, `"x:1"`, and a 300-char string
  - `StoredResourceStoreTests`:
    - `Upsert_replaces_copy`
    - `Arabic_and_emoji_payload_round_trips`
  - `ResilientMightPulseClientTests` (rewrite the TTL tests for the new model):
    - `Cold_call_fetches_and_stores_in_db`
    - `Stored_copy_served_after_restart_without_api_call` (new cache instance, same store)
    - `Stored_copy_served_regardless_of_age_when_auto_refresh_disabled` (setting `AutoRefreshAgeHours = 0`)
    - `Player_lookup_with_any_include_fetches_all_includes_once`
    - `Result_carries_resource_key_and_data_time`
    - `NotFound_remembered_for_5_minutes_not_stored`
    - `Refresh_bypasses_stored_copy_and_sends_force_fresh` (the fake factory records `forceFresh = true`)
    - `Failed_refresh_keeps_previous_copy`
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Table `stored_resources`: resource_key VARCHAR(200) PK, kind VARCHAR(20), payload LONGTEXT, status VARCHAR(20), fetched_utc DATETIME(6), data_age_seconds INT, api_key_id INT NULL, refreshed_by_user_id BIGINT NULL; index (kind, fetched_utc).
  - Payload is the DTO serialized with the existing `MightPulseJson` options.
  - `Run` order: memory cache → store (warm memory on hit) → gate → lease from the pool → call → save Ok results to the store and memory.
  - The per-type TTL constants are removed. Memory now holds copies just to save DB reads (kept up to `StaleRetention`).
  - `AgeSeconds` on a served copy = now − `DataTime`.
  - Players always fetch `PlayerIncludes.All`. Alliances fetch the union of includes used across `Features/` (grep `AllianceIncludes.`).
  - Resolve the store through `IServiceScopeFactory` only if lifetimes require it; `IMySqlDb` is a singleton, so inject the store directly.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS. Feature-service tests that assert TTL behaviour get updated to the stored model in this step.
- [ ] **Step 5: Commit** `feat: keep every MightPulse result in MySQL as the source of truth`

### Task 10: "Last update", refresh rule and refresh endpoint

**Files:**
- Create: `MightPulse/Storage/RefreshPolicy.cs`, `MightPulse/Storage/RefreshService.cs`, `Controllers/RefreshController.cs`, `Data/Migrations/0009_refresh_log.sql`
- Modify: `Views/Shared/_DataStatus.cshtml` (new model), every view that renders `_DataStatus`, `Features/PageResult.cs` (`DataStatus` returns the new VM input), resources
- Test: `Kingshot-Utils.Tests/Storage/RefreshPolicyTests.cs`, `Storage/RefreshEndpointTests.cs`

**Interfaces:**
- Consumes: `IMightPulseRefresher`, `MightPulseResource.TryParse`, `CurrentVisitor.GetPlanAsync`, `ApiKeyPool.AnyAvailable`, `IAccessService.CanAsync("data.refresh")` (Task 13). Until Task 13 lands, inject a `Func<string, Task<bool>>` defaulting to "signed in or owner", then switch it in Task 14.
- Produces:
  - `sealed record PlanLimits(int MinAgeMinutes, int PerHour)`
  - `sealed record RefreshDecision(bool Allowed, RefreshBlock? Reason, TimeSpan? Wait)`, with `enum RefreshBlock { NotAllowed, TooSoon, HourlyCapReached, NoApiKeyAvailable }`
  - `static RefreshDecision RefreshPolicy.Decide(DateTimeOffset now, DateTimeOffset? dataTime, PlanLimits limits, int refreshesInLastHour, bool isOwner, bool featureAllowed, bool keyAvailable)`. The order of checks is: NoApiKeyAvailable → owner allowed → NotAllowed → HourlyCapReached → TooSoon (Wait = minAge − age) → allowed. A null `dataTime` is always old enough.
  - `sealed class RefreshService` with:
    - `Task<RefreshDecision> EvaluateAsync(string resourceKey, DateTimeOffset? dataTime, ct)`
    - `Task<RefreshDecision> RefreshAsync(MightPulseResource r, ct)`, which evaluates, logs the attempt and outcome, then calls the refresher. Guests are counted by IP.
  - `DataStatusVm(bool IsStale, DateTimeOffset? DataTime, string? ResourceKey, RefreshDecision? Refresh)` is the `_DataStatus` model.
  - `POST /refresh` (form: `resourceKey`, `returnUrl`; antiforgery) → 400 on a bad key, 303 to the local return URL otherwise. The result is shown through a TempData-free query flag `?refreshed=1|wait|cap|nokey|denied`.

- [ ] **Step 1: Write failing tests:**
  - `RefreshPolicyTests` (pure `[Theory]`):
    - Free plan (30 / 20) with data 10 min old → TooSoon, Wait 20 min.
    - Supporter (5 / 100) with data 10 min old → Allowed.
    - Owner with data 0 min old → Allowed.
    - Owner with no key → NoApiKeyAvailable.
    - Free with 20 refreshes in the last hour → HourlyCapReached.
    - Feature not allowed → NotAllowed.
    - Null dataTime → Allowed.
  - `RefreshEndpointTests`:
    - `Refresh_rejects_unparseable_resource_key` (400, no fake calls)
    - `Refresh_rejects_non_local_return_url`
    - `Guest_cannot_refresh_by_default`
    - `Free_user_refresh_updates_copy_for_everyone` (a second anonymous GET shows the new data time)
    - `Second_refresh_within_30_min_returns_wait`
    - `Owner_refreshes_without_limit`
    - `Refresh_logged_with_user_id`
    - `Refresh_button_disabled_when_no_key_available` (all fake keys blocked → button `disabled`, reason text)
    - `Last_update_shows_absolute_time_element` (`<time datetime="…" data-local>` present on the player profile)
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Table `refresh_log`: id BIGINT AI PK, resource_key VARCHAR(200), user_id BIGINT NULL, ip VARCHAR(45) NULL, requested_utc DATETIME(6), outcome VARCHAR(20); indexes (user_id, requested_utc), (ip, requested_utc).
  - Only Allowed attempts that reached the API count toward the hourly cap.
  - Add the "refreshes in last 24h" column to the admin Users page (Task 8) from `refresh_log`, and test it as `Users_page_shows_refresh_count`.
  - `_DataStatus` shows the relative age (existing strings), the absolute `<time data-local>`, and a refresh form, or the disabled button with "Next refresh in N min", "Hourly limit reached", "Sign in to refresh" or "Data service busy". Each of those is a new resource string in EN and AR.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: last update time and plan-aware shared refresh`

### Task 11: Auto-refresh on view and scheduled home refresh

**Files:**
- Create: `MightPulse/Storage/BackgroundRefreshQueue.cs`, `MightPulse/Storage/HomeRefreshJob.cs`
- Modify: `Settings/SiteSettings.cs` (`AutoRefreshAgeHours = 24`, `HomeScoresRefreshMinutes = 5`, `HomeDataRefreshMinutes = 60`, `RefreshLogRetentionDays = 30`), `Controllers/AdminController.cs` + settings view (fields + validation: 0–720, 1–1440, 5–1440, 1–365), `MightPulse/ResilientMightPulseClient.cs` (enqueue), `Program.cs`
- Test: `Kingshot-Utils.Tests/Storage/BackgroundRefreshTests.cs`, `Storage/HomeRefreshJobTests.cs`

**Interfaces:**
- Consumes: `IMightPulseRefresher` (Background priority, `userId = null`).
- Produces:
  - `sealed class BackgroundRefreshQueue`: `bool TryEnqueue(MightPulseResource r)`. It ignores duplicates already queued, uses a bounded capacity of 500 and drops when full. It's also an `IHostedService` consumer.
  - `sealed class HomeRefreshJob : BackgroundService` with an `internal Task RunOnceAsync(DateTimeOffset now, ct)` testable step. It refreshes `KvkScoresResource(home)` when due on `HomeScoresRefreshMinutes`, and `KingdomResource`, `AllianceResource`, `KvkResource` and `EventsResource` for the home kingdom when due on `HomeDataRefreshMinutes`. "Due" is judged from each stored copy's `FetchedUtc`, so restarts catch up. It also deletes `refresh_log` rows older than the retention period once a day.

- [ ] **Step 1: Write failing tests:**
  - `Viewing_copy_older_than_auto_refresh_age_enqueues_once`
  - `Auto_refresh_age_zero_never_enqueues`
  - `Queue_drops_duplicates`
  - `Home_job_refreshes_scores_every_5_minutes_and_rest_hourly` (FakeTimeProvider, fake refresher records keys)
  - `Home_job_does_nothing_without_home_kingdom`
  - `Home_job_prunes_old_refresh_log`
  - `Settings_validation_rejects_out_of_range_values`
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement** the queue and job. The job ticks every minute and catches exceptions per resource with logging.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: background auto-refresh and scheduled home data refresh`

### Task 12: Admin "Stored data" page

**Files:**
- Create: `Controllers/AdminDataController.cs`, `Views/AdminData/Index.cshtml`
- Modify: `_AdminNav`, `Controllers/AdminController.cs` (relabel "Clear API response cache" → "Clear memory cache"), resources
- Test: `Kingshot-Utils.Tests/Storage/AdminDataPageTests.cs`

**Interfaces:**
- Consumes: `StoredResourceStore.StatsAsync`, `SearchAsync`, `DeleteAsync`, `DeleteAllAsync`; `RefreshService.RefreshAsync` (owner path); `HomeRefreshJob` resources list (expose `static IReadOnlyList<MightPulseResource> HomeResources(int kid, string? tag)`).
- Produces: routes `GET /admin/data?q=`, `POST /admin/data/refresh` (resourceKey), `POST /admin/data/delete` (resourceKey), `POST /admin/data/delete-all` (requires a `confirm=DELETE` field), `POST /admin/data/refresh-home`.

- [ ] **Step 1: Write failing tests:**
  - `Shows_counts_by_kind_and_oldest_newest`
  - `Search_by_prefix`
  - `Owner_refresh_ignores_cooldown`
  - `Delete_all_requires_typed_confirmation`
  - `Refresh_home_refreshes_all_home_resources`
  - `Requires_owner`
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: admin stored data page`

### Task 13: Feature access core and admin panel

**Files:**
- Create: `Data/Migrations/0010_feature_access.sql`, `Access/FeatureCatalog.cs`, `Access/FeatureAccessStore.cs`, `Access/AccessService.cs`, `Access/RequireFeatureAttribute.cs`, `Controllers/AdminAccessController.cs`, `Views/AdminAccess/Index.cshtml`, `Views/Shared/_FeatureGate.cshtml`, `Views/Shared/FeatureGatePage.cshtml`
- Modify: `_AdminNav`, `Program.cs`, resources
- Test: `Kingshot-Utils.Tests/Access/AccessServiceTests.cs`, `Access/AdminAccessPageTests.cs`

**Interfaces:**
- Consumes: `CurrentVisitor` (Task 6/8), `PlanService.ListAsync`.
- Produces:
  - `sealed record FeatureDefinition(string Key, string Audience)` with name/description resources `Feature.<key>.Name` / `.Description`.
  - `FeatureCatalog.All` holds the ten keys with defaults exactly as in spec §7's table:

    | Key | Default audience |
    |---|---|
    | `player.location` | `signed-in` |
    | `kingdom.browse-other` | `everyone` |
    | `player.full-image` | `everyone` |
    | `player.lookup` | `everyone` |
    | `player.compare` | `everyone` |
    | `player.heroes-gear` | `everyone` |
    | `alliance.lookup` | `everyone` |
    | `alliance.compare` | `everyone` |
    | `kvk.matchups` | `everyone` |
    | `data.refresh` | `signed-in` |

  - `abstract record FeatureGate` with these cases:
    - `Allowed`
    - `NeedsSignIn`
    - `NeedsPlan(string PlanName)`
    - `Hidden` (owner-only for non-owners, or `off`)
  - `interface IAccessService { Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default); Task<bool> CanAsync(string featureKey, CancellationToken ct = default); }`. The owner passes everything except `off`. `plan:<key>` passes when the visitor's effective plan rank ≥ that plan's rank. An unknown key throws.
  - `[RequireFeature("key")]` renders `FeatureGatePage` with 200 for NeedsSignIn/NeedsPlan, and returns 404 for Hidden.
  - `_FeatureGate` partial (model `FeatureGate`) renders the sign-in or plan notice for in-page spots, and nothing for Hidden.
  - `FeatureAccessStore`: `Task<IReadOnlyDictionary<string,string>> GetAllAsync(ct)` (cached; catalog defaults where no row exists), `Task SaveAsync(string key, string audience, ct)` (validates the audience string and existing plan keys).

- [ ] **Step 1: Write failing tests:**
  - `AccessServiceTests` (`[Theory]` across visitor types guest / free user / supporter / owner × audiences everyone / signed-in / plan:supporter / owner / off) → the expected gate. Plus:
    - `Unknown_feature_throws`
    - `Saved_audience_applies_on_next_request`
    - `Audience_for_deleted_plan_falls_back_to_owner_only` (*plan call*: fail closed)
  - `AdminAccessPageTests`:
    - `Lists_all_catalog_features_with_current_audience`
    - `Plan_options_listed_by_rank`
    - `Rejects_unknown_audience`
    - `Requires_owner`
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.** Table `feature_access`: feature_key VARCHAR(60) PK, audience VARCHAR(40), updated_utc.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: feature access panel with sign-in and plan gates`

### Task 14: Apply the gates

**Files:**
- Modify: `Controllers/PlayersController.cs`, `AlliancesController.cs`, `KingdomsController.cs`, `EventsController.cs`, `KvkController.cs`, `RefreshController.cs`/`RefreshService.cs` (switch to `IAccessService`), `Views/Players/Profile.cshtml`, `_HeroCard.cshtml`, alliance views (full image), resources
- Test: `Kingshot-Utils.Tests/Access/FeatureGatingTests.cs`

**Interfaces:**
- Consumes: `IAccessService`, `[RequireFeature]`, `_FeatureGate` (Task 13).
- Produces: view models gain `FeatureGate? LocationGate`, `FeatureGate? HeroesGate` and `bool FullImageAllowed` where needed. Gated data fields are set to null/empty **in the controller** before the view renders.

Gate placement:
- `[RequireFeature]` on actions: `player.lookup` (Players Index/Lookup/Profile), `player.compare`, `alliance.lookup` (Alliances Index/Lookup/Details), `alliance.compare`, `kvk.matchups`.
- `kingdom.browse-other`: checked in Kingdoms Details/Board, Events Details and Kvk Details when `kid != HomeKingdomId` (and a home kingdom is set). It renders `FeatureGatePage`.
- `player.location`: X/Y are nulled and `_FeatureGate` is shown in their place.
- `player.heroes-gear`: Heroes and GovGear are emptied and `_FeatureGate` is shown.
- `player.full-image`: the tap-to-enlarge link to the original avatar/flag is omitted. The thumbnail stays (it's the same URL, so this gate controls the enlarged view only; note this in the admin description string).

- [ ] **Step 1: Write failing tests:**
  - `Guest_profile_html_contains_no_coordinates` (the fake player has X=123, Y=456 → neither `123` near "X" nor the coordinates block appears, and the sign-in notice does)
  - `Signed_in_profile_shows_coordinates`
  - `Off_hides_heroes_section_for_owner_too`
  - `Other_kingdom_gated_when_browse_other_signed_in` (guest → notice page; home kingdom → 200 content)
  - `Lookup_hidden_feature_returns_404`
  - `Plan_gate_shows_plan_name_and_links_plans_page`
  - `Refresh_uses_access_panel` (set `data.refresh` = everyone → a guest can refresh with default plan limits, counted per IP)
  - `Plans_page_lists_features_each_plan_unlocks` (set `player.heroes-gear` = `plan:supporter` → the Supporter card names it and the Free card doesn't). This finishes spec §5.4's "perks derived from the feature access panel".
- [ ] **Step 2: Run** the filtered tests. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat: gate player locations, kingdoms, images and lookups by audience`

### Task 15: Documentation and main design update

**Files:**
- Modify: `docs/superpowers/specs/2026-11-11-kingshot-utils-design.md` (§3, §6, §7.15, §8 per spec §11), `README.md` (master key; creating the Google, Discord and Facebook apps; the redirect URLs; privacy URLs; first-owner claim; break-glass), `.env.example`

- [ ] **Step 1: Edit** the main design sections listed in spec §11 so they point to the new design and no longer contradict it.
- [ ] **Step 2: Verify** with `dotnet build` and `dotnet test`. Expected: all pass. Also run `grep -n "No login, no accounts\|ruled out Discord" docs/superpowers/specs/2026-11-11-kingshot-utils-design.md`. Expected: no matches.
- [ ] **Step 3: Run the app by hand** (`dotnet run --project Kingshot-Utils`). Check that `/signin`, `/account`, `/admin/keys`, `/admin/providers`, `/admin/users`, `/admin/plans`, `/admin/access`, `/admin/data`, `/plans` and `/privacy` render in EN and AR at 360 px without horizontal scroll.
- [ ] **Step 4: Commit** `docs: accounts, stored data and key pool setup`
