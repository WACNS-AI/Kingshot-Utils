# Email + password sign-in foundation (PR 1 of 2) - design

Date: 2026-12-06. Branch: `feat/email-password-signin`. The brief's scope and the owner's decision (email sign-in will offer BOTH
magic link and email + password; magic link and email sending are PR 2) are binding. This file records the detail calls made on top.

## 1. Purpose and scope

The owner wants a "Claude test account": created in Admin, its password set by the owner through a one-time link, then signed in with
email + password. The same foundation later serves members. PR 1 builds credentials, sign-in, owner-created accounts, the set-password
link, the account-page controls, lockout and the settings. Not in PR 1: sending email, verifying email, forgot-password, magic link.

## 2. Schema and migration (`0053_password_signin.sql`)

Two new tables; `users` is untouched (its old nullable `password_hash` column was never written and stays unused).

- **`user_passwords`**: one row per account that can sign in by email. `user_id` PK (FK to `users`, ON DELETE CASCADE), `email`
  VARCHAR(254) NOT NULL **unique** (collation `utf8mb4_0900_as_ci`, so case-insensitive in the database too; the app also stores it
  trimmed and lower-cased), `password_hash` VARCHAR(500) NULL (NULL while a set-password link is still unredeemed, so the email is
  reserved), `created_utc`, `updated_utc`, and the lockout state `failed_count`, `failed_window_utc`, `locked_until_utc`.
- **`password_links`**: `id`, `user_id` (FK, CASCADE), `token_hash` CHAR(64) **unique** (SHA-256 hex of the token), `created_utc`,
  `expires_utc`, `used_utc`, `revoked_utc`, `created_by_user_id` (NULL for the break-glass owner).

Separate tables rather than columns on `users` because the lockout counters and a unique email are credential concerns, and a
member account with only Google has no row. Both are classified **Kept** in `DataGroups` (members' data survives a data reset).
`AuthProviderStore.CountUsersOnlyReachableThroughAsync` read `users.password_hash`; it now reads `user_passwords`.

## 3. Hashing

`Microsoft.AspNetCore.Identity.PasswordHasher<object>` (PBKDF2, HMAC-SHA512, format v3, 16-byte salt), configured with
`IterationCount = max(library default, 210_000)`. A successful sign-in rehashes when the library says `SuccessRehashNeeded`. No
custom crypto. Unknown email and locked accounts verify against a precomputed dummy hash of the same cost, so the response time does
not tell which case it was. Passwords are limited to 128 characters.

## 4. Where sign-in happens

`/signin` (the existing page) gets an "Email and password" block under the Google/Discord/Facebook buttons when
`password_signin_enabled` is on. `POST /signin/password` (antiforgery, anonymous-allowed like the rest of sign-in) checks, in order:
the per-IP `LoginThrottle` (429 page when locked), the setting, the password. On success it calls `UserSignIn.SignInAsync`, the one
place the cookie is made, applies the saved theme, and redirects to the safe return URL. A failure re-renders the page (email kept in
the field, never in a URL) with **one message** for unknown email, wrong password and an account lockout; nothing about the email is
logged. A banned account with the right password gets the existing "not allowed" message.

**Default: `password_signin_enabled` is OFF.** The owner turns it on (Admin, Users, "Email sign-in" card) when ready; owner-created
accounts then sign in with it. The set-password link works regardless, but it only signs the person in while the setting is on.

## 5. Owner-created accounts and the set-password link

Admin, Users, "Create account" (owner policy, antiforgery): display name, email, role. The only assignable role is `user`: the owner
role moves only through the existing guarded transfer. No password is typed. The POST creates the account (email stored unverified on
`users` too), reserves the email in `user_passwords`, issues a link and **renders the page directly from the POST** (no redirect, no
query string, `Cache-Control: no-store`) showing the link once. Existing account rows get "Add email sign-in", "New set-password
link", "Revoke link" and "Remove password".

- Token: 32 bytes from `RandomNumberGenerator`, URL-safe base64 (43 characters). Only its SHA-256 is stored. Shown once; not
  recoverable.
- Expiry: `set_password_link_hours` (default 24). Single use, enforced by one conditional `UPDATE ... WHERE used_utc IS NULL AND
  revoked_utc IS NULL AND expires_utc > now` whose affected-row count decides who wins a race. Issuing a new link revokes the
  account's older unredeemed ones.
- `GET /account/set-password/{token}` (anonymous): valid link shows the form; any invalid, expired, used or revoked link shows the
  same "link is no longer valid" page (404). `POST` checks the new password and its confirmation **before** touching the link, then
  redeems, stores the hash, rotates the security stamp, clears lockout and signs the person in.
- Headers on both: `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, `X-Robots-Tag: noindex`.
- The token is redacted wherever a path is recorded (section 8).

## 6. Strength rule and sign-up

Length >= `password_min_length` (default 12, allowed 8-64) and <= 128, not in a built-in list of common passwords (compared
case-insensitively), not equal to the email or its part before the "@". No composition rules. All limits are checked on the server;
the form also carries `minlength`.

Self sign-up exists but is **OFF** (`password_signup_enabled`): until PR 2 the email cannot be verified. When off, `/signin` shows only
sign-in and `POST /signin/password/new` answers 404. When on it refuses an email already in use by a password account or verified by
another account (no account merging, ever), and caps sign-ups per IP with the same throttle (5 per 5 minutes).

## 7. Lockout, throttle, stamps

- **Per account** (`password_lockout_attempts` default 5 within `password_lockout_minutes` default 15): atomic counter update on the
  credential row; at N failures the account is locked for M minutes. A locked account does not verify (and does not count). A correct
  password, set-password redemption, or the lock expiring resets it. The response for a lock is the same message as a wrong password.
- **Per IP**: the existing `LoginThrottle` (5 failures, 5 minutes) under a short hashed key (`pw-` + 16 hex of SHA-256 of the IP; its
  `ip` column is VARCHAR(45)), so it never shares a counter with the owner login. A throttle read error never blocks anyone.
- **Stamp**: set-password, change and remove rotate `users.security_stamp`, which signs out every other session within the stamp
  validator's 5-minute window. The current browser is re-signed in at once.

## 8. Logs and audit

`Diagnostics/SensitivePaths.Redact` turns `/account/set-password/{token}` into `/account/set-password/***`. It is applied to the
request log (path and referer), the error log path, the request-deadline warnings, `Redact.Text` (so `app_log` and error details) and
the OpenTelemetry `url.path`. `AuditFilter` masks secret-looking route values (`token`). Audit rows: `auth.password-signin`
(ok, invalid, locked, ip-locked, banned), `auth.password-signup`, `auth.password-set`, `account.password-change`,
`account.password-remove`, and the owner's `admin.users.create-account`, `add-email-sign-in`, `new-password-link`,
`revoke-password-link`, `remove-password`. No row ever holds a password, a token or (for sign-in) an email.

## 9. Account page

A card "Email sign-in" shows "On" and the email (LTR), a **Change password** form (current, new, confirm; current is verified and
counts toward lockout) and **Remove password** (inside a confirm). Remove is offered, and enforced in the service under a row lock,
only while the account has at least one linked provider. Unlinking a provider is now also allowed when a password remains.

## 10. View as user

`/account/password` and `/account/set-password` join `ViewAsPolicy.NeverPrefixes` (any method, both modes); `/signin` was already on
it. The fail-closed account-area rule for unsafe methods already covers the account POSTs. Tests extend both.

## 11. Settings (Admin, Users, "Email sign-in" card; stored in `site_settings` JSON, no migration)

| Setting | Property | Default | Range |
|---|---|---|---|
| password_signin_enabled | `PasswordSigninEnabled` | false | |
| password_signup_enabled | `PasswordSignupEnabled` | false | |
| password_min_length | `PasswordMinLength` | 12 | 8-64 |
| password_lockout_attempts | `PasswordLockoutAttempts` | 5 | 3-20 |
| password_lockout_minutes | `PasswordLockoutMinutes` | 15 | 1-1440 |
| set_password_link_hours | `SetPasswordLinkHours` | 24 | 1-168 |

## 12. UI, i18n, CSS

All strings in `SharedResource.resx` and `.ar.resx`, the v2 `k-` components (`k-field`, `k-button`, `k-card`, `_Notice`, `_Fold`,
`k-confirm`), logical CSS properties only, emails in `dir="ltr"` spans. One small rule (`.k-auth-form`) in `60-accounts.css`; the CSS
ratchet in `BudgetTests` is raised by the measured amount.

## 13. Tests

Hashing round trip and rehash; same message for unknown email and wrong password; lockout, expiry and unlock; link single use (also
under a race), expiry, revoke, replace, hashed at rest, redacted in logs; owner-only create and settings; remove blocked as the only
method; stamp rotation signs out another session; view-as blocks the password pages; sign-up off by default and 404; strength rule;
Arabic render; migration and data-reset classification; service registrations. Journey: owner creates an account, opens the link,
sets a password, signs out, signs in, at 390 and 1280 wide, English and Arabic.

## 14. Open points for PR 2

Forgot-password and magic link need the email provider; verifying email will let sign-up turn on safely and let accounts that share a
verified email be offered a merge. A hardware-key or TOTP second factor is out of scope.
