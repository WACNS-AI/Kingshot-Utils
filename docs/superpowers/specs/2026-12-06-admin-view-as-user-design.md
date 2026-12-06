# Admin "View as user" (owner impersonation) - design

Date: 2026-12-06. Branch: `feat/admin-view-as-user`. Owner decisions of 2026-12-06 are binding; this file records them and the
detail calls made on top of them.

## 1. What the owner asked for

The site owner can use a user's account "just like we logged in as that user", to see what the user sees and (optionally) act for
them. Two modes: **read-only** (default) and **full access**. Full access sits behind its own admin switch, OFF by default. The
user is told by default ("The site owner viewed your account on {date}", EN + AR); an admin setting turns the notice off.

## 2. Decided design (summary)

1. **Entry.** Admin, Users, a user's row, fold "View as this user". Fields: the admin password (typed again), the mode (read-only,
   plus full access only while that setting is on). `POST /admin/users/{id}/view-as`, antiforgery, owner policy (the admin area's
   own `Owner` policy). The password goes through the existing `AdminCredentialService.VerifyAsync` and the existing
   `LoginThrottle` (same per-IP lock as `/admin/login`).
2. **Mechanism.** The owner's own cookies (`.KingshotUtils.User`, `.KingshotUtils.Admin`) are never touched. A separate cookie
   `.KingshotUtils.ViewAs` holds a Data-Protection-protected ticket. While the ticket is valid, one middleware replaces
   `HttpContext.User` (and the scoped `CurrentVisitor`) with the target's principal. Section 3.
3. **Banner.** A permanent bar inside the sticky top bar of `_Layout`: "Viewing as {name} - {mode} - ends in {m} min - Stop".
4. **Read-only.** Every request that is not GET/HEAD is refused ("Read-only view: actions are off") except Stop, sign-out (which
   only ends the view) and the language switch (a browser cookie, nothing of the user's).
5. **Never allowed, in any mode:** the admin area, sign-in, account sign-in methods and linked logins, account deletion, privacy
   and data removal, the governor claim flow, plans, and anything an owner policy guards. Section 4.
6. **Limits.** Ticket life = setting (default 15 min, 5 to 120). It also ends on owner sign-out, admin sign-out, a stale owner
   session, and when the target is banned, deleted or becomes owner. An expired ticket falls back silently to the owner's own view
   with a one-time notice.
7. **Audit.** Start, stop, expiry, every blocked attempt and every page visited go to `audit_log`. Writes in full mode are tagged
   "as owner {id}".
8. **User notice.** `users.viewed_by_owner_utc` is set at start. The account page shows it while `view_as.notify_user` is on.
9. **Settings** (Admin, Users page, "View as user" card): see section 6.
10. **Security.** Server-side session row (revocation by id), ticket bound to the owner's admin cookie, HttpOnly, Secure,
    SameSite=Strict, no secrets logged, starts rate-limited.

## 3. The exact mechanism (where the current user is swapped)

Everything user-facing reads the signed-in user from `HttpContext.User`, or from the scoped `CurrentVisitor`, which is built from it
(`AccountsServiceCollectionExtensions.AddAccounts`). So the swap is in two places only:

- **`ViewAsMiddleware`** (new, `Features/ViewAs`), registered in `Program.cs` right after the existing "Admin cookie counts as owner"
  middleware and before `UseAuthorization()`. It sets `context.User = targetPrincipal` and `Items["viewas"] = ViewAsState`. The
  target principal is built by `UserSignIn.CreatePrincipal(target)`, the same function that builds a real sign-in, so roles
  (never owner), name, avatar and stamp are exactly the target's.
- **`ViewAsReassertMiddleware`**, registered right after `UseAuthorization()`. Endpoints that name a scheme
  (`[Authorize(AuthenticationSchemes = "User")]`: account, advisor) make the authorization middleware re-authenticate from the
  owner's cookie and overwrite `context.User`. This second step puts the target back before the endpoint runs.
- **`CurrentVisitor` factory** (`AddAccounts`) prefers `Items["viewas"].Principal` over `HttpContext.User`, so a service resolved
  early cannot see the owner.

The `SecurityStampValidator` is unchanged: it validates the owner's own cookie (before the swap), so the owner's session stays
honest, and the target's stamp is never read from a cookie.

**Ticket.** Cookie value = `IDataProtector("KingshotUtils.ViewAs.Ticket.v1").Protect(json)`, json = `{sid, owner, target, mode,
started, expires}` (unix seconds). Cookie: HttpOnly, SameSite=Strict, Secure (SameAsRequest in Development like the other cookies),
path `/`, expires with the ticket. The cookie alone is never enough; `ViewAsMiddleware` also requires:

1. the protected value unprotects and is not past `expires`;
2. a row in `view_as_sessions` with that `sid`, not ended, not past `expires_utc`, and the same owner/target/mode as the ticket;
3. the request carries the owner's **admin cookie** (authenticated `Admin` scheme) and, when the ticket names an owner account,
   the site cookie is that account and holds the `owner` role (so a signed-out or switched owner ends the view);
4. `view_as.enabled` is on, and full mode additionally needs `view_as.full_access_enabled`;
5. the target still exists, is not banned and does not hold the `owner` role.

Any failure ends the row (reason recorded), deletes the cookie, writes an audit row, and the request continues as the owner. Failures
that are an expiry or a target/switch change also leave a one-request flash cookie `.KingshotUtils.ViewAsEnded`, which the next
page turns into a notice ("Your view-as session ended: ..."). Stale or replayed cookies (row already ended) are dropped silently.

Per request cost while viewing: one session row read, one account read (roles included), one admin-cookie check. Nothing is added
for visitors who have no ticket cookie (a cookie-name test, no database).

**Revocation.** Stop sets `ended_utc` and `end_reason`; the cookie is deleted. A copy of the old cookie finds an ended row and does
nothing. Owner sign-out (`/signout`) and admin sign-out (`/admin/logout`) also end every open row of that owner.

**Starting.** `ViewAsService.StartAsync` (called by `AdminUsersController.StartViewAs`) checks, in order: setting on, owner policy
(by the controller attribute), no view already active, target exists / not banned / not an owner account, the hourly start limit,
`LoginThrottle` lock, password. Wrong password records a failure on the throttle (same as `/admin/login`). On success: insert the
row, set `users.viewed_by_owner_utc`, sign the owner into the `Admin` scheme if the visitor had only the owner site role (the
password was just verified, which is exactly what `/admin/login` proves), write the cookie, audit `viewas.start`, redirect to `/`.

**Per-response.** While viewing, `Cache-Control: private, no-store` is set, so the target's pages are never cached in the owner's
browser history store or a proxy.

## 4. Blocked routes and how they are matched

`ViewAsPolicy` (pure, unit tested) decides from the request path, the method, the endpoint metadata and the mode. Paths are matched
case-insensitively on whole segments (`/admin` matches `/admin` and `/admin/x`, not `/administrator`), trailing slash ignored,
after the framework has normalised the path.

Never allowed in either mode (403 "not available while viewing as a user"):

| Prefix | Why |
| --- | --- |
| `/admin` (everything: pages, login, claim, logout, nested `view-as` start) | the admin area must not open as the target; no nesting |
| `/signin` (sign-in, provider challenges, callback) | sign-in methods; also the only state-changing GET |
| `/account/link`, `/account/unlink`, `/account/primary-email` | linked logins, primary email |
| `/account/delete` | account deletion |
| `/account/claim` (GET, POST, withdraw) | claim / verify-governor transfer |
| `/privacy/delete-data`, `/privacy/remove-player` | privacy and data removal |
| `/plans` | plan / billing |
| any endpoint whose authorize policy is Owner, EventManager, HistoryManager or BearHuntManager | belt and braces: owner-only actions outside `/admin` (the watchlist add/remove), which the authorization middleware would otherwise admit through the owner's own cookies |

Read-only mode adds: every method other than GET and HEAD is refused ("Read-only view: actions are off"), except
`POST /view-as/stop`, `POST /signout` (while viewing it ends the view, it does not sign the owner out) and `POST /language/set`
(cookie only). GET endpoints that change state: none outside `/signin/callback` (checked by reading every `[HttpGet]`); the table
above already blocks it.

Full access allows everything else: gift code redemption and claim runs, event sign-ups, home kingdom, player link, theme, refresh.

A refused request answers 403 with an empty body and `Items["viewas.block"]` set, so the existing status-page re-execution
(`/status/403`) renders a localized page in the site layout; `StatusController` shows the view-as message for that status when the
item is present. Each refusal is audited (`viewas.blocked`).

## 5. Audit

All rows go through `AuditLog.WriteAsync`. When `Items["viewas"]` is present, `WriteAsync` records the **owner** as actor
(`actor_user_id` = owner, `actor_name` = "owner (viewing as {target name})", `actor_admin_cookie` = 1) and prefixes details with
`as owner {ownerId} viewing {targetId}`, so the existing `[Audit]` rows of the target's actions (for example `account.home`) are
attributed to the owner, never the user. New actions: `viewas.start`, `viewas.stop`, `viewas.expire`, `viewas.end` (revoked for a
reason), `viewas.blocked`, `viewas.page` (every controller request while viewing: method and path, no query string, no form
values), `viewas.write` (every non-GET request let through in full mode: method, path, "as owner {id}"). `target` = `user={id}`,
`details` = `mode={mode} session={sid}`. The request log attributes viewing requests to the owner, not the user, so the user's
traffic and refresh counts stay theirs. Never logged: password, ticket, cookie value, form values.

## 6. Settings, migration, user notice

`SiteSettings` (stored as JSON in `site_settings`, no schema change):

| Property | Key in brief | Default | Range |
| --- | --- | --- | --- |
| `ViewAsEnabled` | view_as.enabled | true | |
| `ViewAsFullAccessEnabled` | view_as.full_access_enabled | false | |
| `ViewAsMinutes` | view_as.minutes | 15 | 5 to 120 |
| `ViewAsNotifyUser` | view_as.notify_user | true | |
| `ViewAsMaxStartsPerHour` | (added: "rate-limit starts") | 20 | 1 to 200 |

Form: card "View as user" at the top of Admin, Users; `POST /admin/users/view-as-settings` (owner policy, antiforgery, audited by the
existing AuditFilter), values validated against the ranges, errors shown like the other admin forms.

Migration **0052_view_as_user.sql**:

- table `view_as_sessions` (`id CHAR(32)` pk, `owner_user_id BIGINT NULL` (NULL = break-glass owner without an account),
  `target_user_id BIGINT NOT NULL`, `mode VARCHAR(10)`, `started_utc`, `expires_utc`, `ended_utc NULL`, `end_reason VARCHAR(40) NULL`,
  index on `started_utc`, index on `(owner_user_id, ended_utc)`, FK to `users` ON DELETE CASCADE for the target);
- `ALTER TABLE users ADD COLUMN viewed_by_owner_utc DATETIME(6) NULL, ALGORITHM=INSTANT`.

`MigrationRunnerTests` lists the tables it drops and the stems it expects; both are updated.

User notice: `AccountController.Index` reads `ViewAsStore.LastViewedAsync(user.Id)` when `ViewAsNotifyUser` is on; the account page
shows a `k-notice--info` row "The site owner viewed your account on {date}" (UTC date, `data-local` time element like the rest).
EN and AR resource keys. The notice shows the last start of a view, whatever the mode.

## 7. UI

- Admin Users row: a fold "View as this user" (hidden for owners, banned users and when `view_as.enabled` is off) with a password
  field and a mode radio group. Full access is rendered only when `view_as.full_access_enabled` is on, and the server re-checks.
- Banner (`Views/Shared/K/_ViewAsBar.cshtml`, rendered inside `.k-topbar` of `_Layout` only): reuses tokens, one new stylesheet
  file `61-viewas.css` (about 0.7 KB minified; the budget test's recorded size is raised by that amount with a comment). Layout is
  logical-property based (RTL safe); the name is `dir="auto"` inside `<bdi>`. The Stop button is a POST form with antiforgery
  (`/view-as/stop`), returns to `/admin/users`.
- One-time "ended" notice: `K/_Notice` at the top of the page content, only in the owner's browser (flash cookie).
- `_AdminLayout` is not changed: the admin area is not reachable while viewing.

## 8. Detail calls (logged)

- Stop returns to `/admin/users` (there is no per-user admin page).
- Sign-out while viewing ends the view and leaves the owner signed in; signing out for real is done after Stop.
- The language switch stays allowed in read-only mode (it writes a browser cookie, nothing of the user's). Theme does not (it saves a
  preference for the user) and is a full-mode action.
- `/plans` is blocked as a whole, literally following "plan/billing"; the user's plan stays visible on their account page.
- A site-account owner without an admin cookie gets one when the password is verified at start (same proof as `/admin/login`); the
  ticket then ties to that cookie.
- Break-glass owner (no account): `owner_user_id` is NULL, `actor_name` "owner (password)".
- Request log attributes viewing traffic to the owner (setting `RequestLogOwner` still applies).
- Antiforgery tokens are minted and checked as the target while viewing, because the principal is swapped before MVC; the Start form
  is rendered and posted before the swap.

## 9. Tests (xUnit, `SiteFactory`, throwaway databases) and journey

Unit and integration (`Kingshot-Utils.Tests/ViewAs/`):

1. `ViewAsPolicyTests`: path matching (segments, case, trailing slash, `/administrator` not matched), each blocked prefix, read-only
   method rule and its three exceptions.
2. `ViewAsStartTests`: start needs owner + password; non-owner 403, anonymous redirected; wrong password refused and throttled; full
   refused when its setting is off, accepted when on; cannot view another owner or a banned user; nested start refused; start limit.
3. `ViewAsPagesTests`: banner shows; pages render as the target (account page, advisor, gift-codes/me); admin pages blocked in both
   modes; forbidden pages blocked in both modes; admin area not reachable as target; stop returns the owner's own view.
4. `ViewAsReadOnlyTests`: read-only refuses a POST (home claim / sign-up) and allows Stop; full access lets the same POST through.
5. `ViewAsLifecycleTests`: expiry returns to the owner view with a one-time notice; stop revokes (replaying the old cookie does
   nothing); owner sign-out and admin logout end the view; target banned mid-view ends it; forged/tampered cookie ignored.
6. `ViewAsAuditTests`: rows for start, page, blocked, stop, expiry; full-mode write tagged "as owner"; no password or ticket in any row.
7. `ViewAsNoticeTests`: notice on the account page shown/hidden by the setting; absent before any view.
8. `ViewAsSettingsTests`: defaults, range validation, save through the admin form.
9. `ViewAsBannerTests`: Arabic banner renders `dir="rtl"` with Arabic text.
10. `MigrationRunnerTests` and `ServiceRegistrationOrderTests` updated; `BudgetTests` recorded stylesheet size updated.

Journey (`Kingshot-Utils.Journeys`): owner signs in, starts a read-only view, sees the banner, hits a blocked action, stops. At 390
and 1280 px, English and Arabic.
