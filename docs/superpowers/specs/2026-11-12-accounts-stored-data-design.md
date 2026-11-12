# Accounts, Stored Data and Key Pool — Design

Date: 2026-11-12
Status: draft, awaiting approval
Extends: `2026-11-11-kingshot-utils-design.md` (the "main design"). Where the two disagree, this document wins, and the
main design must be updated to match as part of the build (§11).

## 1. Intent

Phase 1 left the database holding only settings, the owner password hash and Data Protection keys. Game data lives
in an in-memory cache that is lost on restart, nobody has an account, and the one MightPulse API key sits in an
environment variable.

The owner wants the database to do real work:

- **Accounts.** People sign in with Google, Discord or Facebook. Signing in unlocks features; the owner decides,
  feature by feature, what guests, signed-in users and paying users may see.
- **Stored game data.** Everything fetched from MightPulse is kept in the database, every page says
  "Last update: <time>", and users may refresh it, limited by a cooldown that depends on their plan. The owner refreshes
  anything, any time, from the admin panel.
- **Plans.** Placeholder subscription plans (for example "Supporter, $2") with shorter refresh waits and extra
  features. Prices are shown but nothing is charged yet.
- **Several MightPulse API keys,** managed from the admin panel, so the site can spread load, survive one key's quota
  running out or failing, and rotate keys without a redeploy.

## 2. Goals

1. Sign-in with Google, Discord and Facebook. No email/password.
2. Two roles now, **User** and **Owner**, stored as data so more roles can be added later without a rewrite.
3. Plans stored as data, with a display-only price, assigned by the owner by hand, optionally expiring.
4. A **feature access panel** in admin: per feature, choose who may use it. Changes apply immediately.
5. All MightPulse results stored in MySQL with their fetch time. Pages read from the database and show "Last update".
6. A shared, plan-aware refresh rule (§6) that protects the API quota.
7. A pool of MightPulse API keys, stored encrypted, with automatic failover and spreading.

## 3. Non-goals

- Payments, checkout, invoices, renewals (later; leave a clear seam, §5.4).
- Email/password sign-in and email sending of any kind (the owner has no mailbox yet). The schema and account service
  are prepared for passwords (§5.1).
- Roles beyond User and Owner (the owner will design them later).
- Linking a governor ID to an account (proposed during design, not taken up; later).
- History/snapshots of game data over time (still main-design phase 2; this design stores only the latest copy).
- Running more than one app instance.

## 4. Anti-goals (failure even if it works)

- API keys or OAuth secrets readable by anyone holding a database dump or backup.
- An account takeover by signing in through a second provider that reports the same email (§5.2).
- Guests or a single user being able to burn the API quota.
- The owner locked out of their own site with no way back in.
- A feature restricted in the access panel still leaking its data in the page HTML (restriction is only cosmetic).

## 5. Accounts

### 5.1 Sign-in

- Providers: Google, Discord, Facebook, through ASP.NET Core external authentication handlers
  (`Microsoft.AspNetCore.Authentication.Google`, `...Facebook`, and `AspNet.Security.OAuth.Discord`).
  Request the email from each: Google `email` scope, Discord `identify email`, Facebook `email` permission.
- All three are fully built. Each can be enabled or disabled in admin at any time (user decision: the owner may run
  Google only). Every provider **ships disabled**, and one can only be enabled once its client ID and secret are saved.
  A disabled provider shows no button, and its sign-in and link routes refuse.
- Disabling a provider doesn't lock anyone out for good: accounts keep their link, and users with another enabled
  provider linked sign in with that one. Admin shows how many accounts can sign in **only** through a provider before
  it's disabled.
- Adding a new provider later means adding one handler registration and one entry in the provider list. Nothing else
  changes.
- First sign-in through a provider creates an account. The account stores: display name and avatar URL from the
  provider, created time, last seen time, and the (provider, provider user ID) pair.
- **Email is stored** (user decision, 2026-11-12), but it is **optional**, because providers don't always give one:
  - Google always returns a verified email.
  - Discord returns one with the `email` scope, plus a `verified` flag that can be false.
  - Facebook may return none (accounts registered by phone, or the user declines the email permission).
  - Each provider link stores the email it reported and whether that provider says it's verified. The account has
    one primary email plus an `email_verified` flag. That email is the first verified one received, or the first
    unverified one if none is verified. A later verified email replaces an unverified primary.
  - Verified primary emails are unique across accounts. Unverified emails aren't, and can't be used to find an account.
  - The user can see their email on the account page and pick which linked provider's email is primary.
- **Prepared for email + password later** (user decision): the accounts table has nullable `password_hash` and
  `security_stamp` columns from the start, and sign-in goes through one account service that a password method can
  plug into. No password UI, no email sending, and no password reset are built now. When passwords arrive they need
  email verification, which is why only verified emails count as unique.
- Signed-in state is a cookie (HttpOnly, Secure in production, sliding expiry, *Claude's call:* 30 days).
- A sign-in page lists the enabled providers. Restricted spots link to it with a return URL.

### 5.2 Several providers on one account

*Claude's call:* accounts are **never merged automatically by email.** Some providers return emails that the
provider hasn't verified, so matching on email would let a stranger take over an account. Instead, a signed-in user
links another provider from their account page. One provider identity belongs to at most one account. An account must
keep at least one linked provider.

When a first-time sign-in reports a **verified** email that already belongs to an account, no new account is created.
The page says "An account with this email already exists. Sign in with <its provider> and link <this provider> from
your account page." An unverified email never triggers this.

### 5.3 Roles

- Tables: `roles` (id, key, name) seeded with `user` and `owner`; `user_roles` (user_id, role_id).
- Every account has `user`. **Exactly one account** has `owner`.
- Code checks capabilities through one service (for example `IAccessService`), never `role == "owner"` scattered in
  views, so new roles later are a data change plus permission wiring in one place.

**Becoming the owner** (*Claude's call*): the owner signs in with any provider, opens `/admin`, and is asked once for
the existing owner password (the stored hash, or `Admin:InitialPassword` until one is stored). Entering it
gives that account the `owner` role. After that, `/admin` is reached by being signed in as the owner, and the claim
step no longer appears. Moving ownership to another account is done from the Users tab (old owner becomes a User).

**Recovery:** the owner password sign-in stays as a break-glass route. It's always available at `/admin/login` and
lets the owner in without a provider, for example if the Google account is lost. From there the owner can move the
`owner` role to another account. The password itself is still changed from admin as today.

### 5.4 Plans

- Tables: `plans` (id, key, name, display price text, refresh min-age minutes, refreshes per hour, rank, is_default,
  enabled) and `user_plans` (user_id, plan_id, starts_utc, ends_utc nullable, assigned_by, note).
- Seeded placeholders: **Free** (default, rank 0, 30 min, 20/hour) and **Supporter** (rank 10, "$2 / month",
  5 min, 100/hour). The owner edits names, prices, limits and adds/removes plans in admin.
- A user without an active `user_plans` row is on the default plan. An expired assignment falls back to the default
  plan automatically.
- A public **Plans** page lists enabled plans with their prices and perks (derived from limits and the feature access
  panel). Its button reads "Coming soon" until payments exist. *Payment seam:* a future payment provider only has to
  create/extend `user_plans` rows; nothing else reads payment state.

### 5.5 Account page and user management

- **User, `/account`:** display name, linked providers (link/unlink), current plan and its expiry, sign out,
  **delete my account** (removes the account and its links; refresh log rows lose their user reference).
- **Owner, admin "Users" tab:** search users by name or email; see email (with verified badge), providers, plan, last seen, refreshes in the last 24h; assign or end
  a plan (with end date and note); ban/unban (a banned user is signed out and can't sign in); delete.
- Ban and role changes take effect within a few minutes: the cookie is re-validated against the database
  periodically (*Claude's call:* every 5 minutes, through a per-account security stamp).

### 5.6 Required public pages

Facebook (and Google, for production) require a **privacy policy URL** and a **data deletion instructions URL**.
Add `/privacy` and `/privacy/delete-data` pages (localized), stating what is stored (§5.1) and how to delete it
(the account page button).

## 6. Stored game data and refresh

### 6.1 Storage

- One table holding the **latest copy** of each MightPulse resource: resource key (for example `player:123`,
  `alliance:245:ABC`, `kingdom:245`, `ranks:245:power`, `events:245`, `kvk:245`, `kvkscores:245`, `kvkmatchups`,
  `kingdoms:page:1`), the JSON payload, the time we fetched it, MightPulse's own data age at that time, the API key
  used (by ID), and the user who triggered it (nullable).
- Players are stored with **every include** (base, heroes, ranks, gov_gear), alliances with their full roster, so a
  page never needs a second call to show details the access panel allows.
- The existing in-memory `MightPulseCache` stays as a hot layer in front of the database for speed; the database is
  the source of truth and survives restarts.
- NotFound results are stored briefly (as today's negative cache) so repeated lookups of a wrong ID don't spend calls.

### 6.2 Reading

- A page reads the stored copy. If there is none, it fetches once (subject to the existing per-IP rate limit and quota
  rules) and stores it. Guests can trigger this first fetch; it isn't a "refresh".
- **"Last update"** shown on every data block = our fetch time minus MightPulse's reported data age, i.e. how old the
  game data actually is. It replaces the current relative "Updated N minutes ago" line, keeping the relative text and
  adding the absolute time in the viewer's time zone.
- *Claude's call:* stored data is **not** refreshed automatically just because someone views it, with two
  exceptions, both settings in admin:
  - **Auto-refresh age:** when a viewed copy is older than this (default 24 hours, 0 = never), it is refreshed in the
    background on view.
  - **Scheduled refresh** of the home kingdom, home alliance, its KvK and KvK scores, at intervals set in admin
    (defaults: KvK scores 5 min, others 1 hour). These run as background priority calls.

### 6.3 Refresh rule

The refresh button sits next to "Last update". The rule:

> A user may refresh a resource when **its data is older than their plan's minimum age**, and they have
> refreshes left in their plan's hourly allowance.

- The wait is **shared per resource**: a refresh updates the page for everyone, and everyone's countdown is measured
  from that one refresh. A Free user sees "Next refresh in 20 min" where a Supporter may refresh now.
- Guests can't refresh (unless the access panel opens "Refresh data" to everyone; they then use the default plan's
  limits, counted per IP).
- **Owner:** no minimum age, no hourly cap, on any page, plus the admin "Stored data" tab (§6.4).
- A refresh calls MightPulse with `max_age=0` (or the closest equivalent) where the endpoint supports it, so the
  refresh isn't answered from MightPulse's own cache.
- If quota is exhausted or every key is down, the button is disabled with the reason, and the stored copy stays.
- Every refresh is logged (user or IP, resource key, time, result) in a refresh log, which also backs the hourly
  count. The log is pruned after 30 days.

### 6.4 Admin "Stored data" tab

- Counts by resource type, total size, oldest and newest copy.
- Search by resource key; per row: last update, who refreshed it, refresh now, delete.
- "Refresh home kingdom data now" (everything the scheduled refresh covers).
- The existing "Clear API response cache" button becomes "Clear memory cache"; a separate, confirmed "Delete all
  stored data" button exists.

## 7. Feature access panel

- Admin tab listing every gated feature with an audience choice:
  **Everyone · Signed-in users · <Plan> or higher (one option per plan, by rank) · Owner only · Off.**
  The owner always passes every check except **Off**.
- Stored in a `feature_access` table (feature key, audience). Features are defined in code (key, name, description,
  default audience); new code features appear in the panel with their default.
- **Enforced on the server:** a restricted feature's data is left out of the view model, not hidden with CSS
  (anti-goal §4). Restricted spots show a short notice:
  - needs sign-in: "Sign in to see this" with a sign-in button;
  - needs a plan: "Available on <Plan>" linking to the Plans page;
  - Owner only / Off: the spot isn't rendered at all.
- Changes apply on the next request.

Initial features (default audience in brackets, chosen so today's public site keeps working until the owner changes
it, except locations, which the owner said should need sign-in):

| Feature key | What it gates | Default |
|---|---|---|
| `player.location` | Player X/Y coordinates anywhere they appear, and later the kingdom map | Signed-in |
| `kingdom.browse-other` | Kingdom, leaderboard, events and KvK pages for any kingdom other than home | Everyone |
| `player.full-image` | Full-size player and alliance images (thumbnails stay) | Everyone |
| `player.lookup` | Player lookup and profile pages | Everyone |
| `player.compare` | Player compare | Everyone |
| `player.heroes-gear` | Hero and governor gear detail on profiles | Everyone |
| `alliance.lookup` | Alliance pages and roster | Everyone |
| `alliance.compare` | Alliance compare | Everyone |
| `kvk.matchups` | Season matchups page | Everyone |
| `data.refresh` | The refresh button | Signed-in |

If no home kingdom is set, `kingdom.browse-other` has nothing to compare against and every kingdom counts as allowed.

Later phases (map, watchlist, gift codes, schedulers, sign-ups) each register their own feature keys.

## 8. MightPulse API key pool

### 8.1 Storage

- Table `api_keys` (id, label, encrypted key, last 4 characters, enabled, created, last used, health status,
  blocked-until, last known minute/day usage and limits, tier).
- Admin "API keys" tab: add (label + key, tested with `/usage` before saving), enable/disable, delete, see health and
  usage. **A saved key is never shown again** in full, only `kss_••••3f9a`.
- On startup, if the pool is empty and `MightPulse:ApiKey` is configured, that key is imported as "Imported from
  configuration". After that, configuration is ignored for keys.

### 8.2 Using the pool

- Each key gets its own quota tracking (today's `QuotaGovernor` per key) and its own circuit breaker.
- For each call: pick a healthy, enabled key with room; prefer the one with most daily quota left.
- *Claude's call:* **sticky by resource for 10 minutes.** MightPulse makes a repeat lookup of the same player/alliance
  within 10 minutes free (`X-Free-Followup`), most likely per key, so a resource's follow-up goes to the same key.
- 429: that key is skipped until its `Retry-After`. 401/403: the key is marked invalid and disabled, and admin shows a
  warning. Repeated 5xx/timeouts: that key's breaker opens.
- The interactive/background quota split applies to the pool's combined remaining quota.
- Cached-data-only mode switches on automatically only when **no** key can serve; admin shows which keys are blocked
  and why.

## 9. Secrets

| Secret | Where | Why |
|---|---|---|
| Database connection string | user-secrets (dev), `.env` / environment (prod) | The app needs it to reach the database |
| **Master key** (new, `Secrets:MasterKey`) | user-secrets (dev), `.env` / environment (prod) | Protects everything encrypted in the database |
| Owner recovery password | as today (`Admin:InitialPassword`), until a hash is stored | Break-glass sign-in |
| MightPulse API keys | database, encrypted | Managed from admin (§8) |
| Google / Discord / Facebook client ID + secret | database, secret encrypted; env values imported once if present | Managed from admin, no redeploy |

- Encryption uses ASP.NET Data Protection with a dedicated purpose per kind of secret.
- Data Protection keys are stored in MySQL today, so on their own they don't protect anything against a database dump.
  **The key ring itself is encrypted with the master key** (a custom `IXmlEncryptor`/`IXmlDecryptor` pair, or the
  builder's equivalent). Requirement: a full database dump without the master key can't decrypt any secret.
- Outside Development, the app refuses to start without a master key of at least 32 random bytes (base64), like the
  existing owner-password guard. README explains generating one.
- Losing the master key means secrets must be re-entered in admin; the admin page says so where keys are added.
- OAuth handler options read the stored client ID/secret at runtime; saving them in admin takes effect without a
  restart (options cache invalidated on save).
- Development keeps user-secrets; switching development to a `.env` file was offered and not requested.

## 10. Admin panel changes (summary)

Owner only. New or changed tabs: **Users** (§5.5), **Plans** (§5.4), **Feature access** (§7), **Stored data** (§6.4),
**API keys** (§8), **Sign-in providers** (enable, client ID, secret, the exact redirect URL to paste into each
provider's console). The existing settings tab gains the auto-refresh age, scheduled refresh intervals and the
refresh log retention. The "API key status" block of the main design (§7.15, "not editable from the page") is replaced
by the API keys tab.

## 11. Changes to the main design

Update `2026-11-11-kingshot-utils-design.md`:
- §3: remove "No login, no accounts"; accounts exist, payments and extra roles are non-goals.
- §6 "Owner admin" and "Access": owner is an account with the `owner` role plus break-glass password; the
  "Discord login ruled out" line is superseded (user decision 2026-11-12: Google, Discord, Facebook sign-in).
  Access control is per feature (§7 here).
- §7.15: as §10 here.
- §8: storage is MySQL-first (§6 here); API key pool (§8 here).

## 12. Build order (*Claude's call*)

1. **Secrets and key pool:** master key + key-ring encryption, encrypted secret storage, API key pool with per-key
   quota/breaker, admin API keys tab, import from configuration.
2. **Accounts:** users/roles/plans tables, OAuth providers with admin-managed credentials, sign-in/account pages,
   owner claim and recovery, Users and Plans admin tabs, privacy pages.
3. **Stored data:** database-backed store behind the MightPulse client, "Last update", refresh rule and log,
   scheduled/auto refresh, Stored data admin tab.
4. **Feature access panel** and gating of the features in §7.

Each step leaves a working site with tests passing.

## 13. Left to the builder

- Table and column details, indexes, migration split.
- Exact resource key format and JSON storage format (raw API JSON or our DTOs).
- How the sign-in buttons look (follow `DESIGN.md` and each provider's branding rules).
- Testing approach for OAuth (a fake external handler in tests is expected; real provider sign-in is checked by hand).
- Localization strings (English and Arabic, as everywhere).

## 14. What the owner must do (can't be automated)

- Create OAuth apps in the Google Cloud console, Discord developer portal and Meta for Developers, paste the redirect
  URLs shown in admin, and enter each client ID/secret in admin.
- Generate and set the master key in user-secrets and `.env`.
- Publish the privacy pages' URLs in the Facebook and Google app settings.
