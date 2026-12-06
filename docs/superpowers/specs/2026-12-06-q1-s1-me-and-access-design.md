# Q1 S1: "Me" context, one eligibility rule, and the access model (2026-12-06)

- **Status:** Draft for review
- **Roadmap IDs:** J1 (Me part only; the schedule part is S2), F2 (one eligibility rule), I4 (preview for shared links), M3 (opt-out everywhere), M4 (sensitive-data gates). Supports L1 (supporter tier) by making gates assignable to a tier.
- **Overhaul plan sections:** §3 F1 (personal spine), §3 F7 (access model fix), §4.18 (account ladder), §9 decisions 1 and 2.
- **Depends on:** nothing (this is a foundation). S2 supplies `IInsightEngine` (used by the preview) and the quota planner (J5) that lists the one call line below.
- **Used by:** `2026-12-06-q1-s3-navigation-search-changelog-design.md` (header chip, nav gating), S4 intel, S5 kvk, S6 reach-notifications, S7 schedule-codes-signups, S8 admin-trust. Each must call the interfaces named here and not redefine them.

---

## 1. Goal and success checks

After this ships:

1. Every page can ask "who is this person in the game?" with one call (`IMeAccessor`) and gets the linked governor, kingdom, alliance, alliance role (R1 to R5), verification level, language and time zone. Forms prefill from it.
2. One service (`IEligibility`) answers "can this user do X for governor Y?" with reasons and a next step. Gift codes and sign-ups use it. The Home card and `/giftcodes/me` can never disagree again.
3. Access rules cover signed-out, signed-in, verified, officer, a supporter tier and "preview". Every page and feature has a feature key. The admin picks an audience per key.
4. A signed-out visitor who opens a shared link to a player, alliance, kingdom or KvK page sees a read-only preview (also when the site is behind sign-in), and link unfurls (Discord, WhatsApp) show the right card.
5. A player who opted out is hidden from every list, search, board, recap, notification and bot output, and a test fails if a new list forgets to check.
6. Shield/burn and location are shown only to the audience the admin chose per feature key, and that choice can be "verified players or the Supporter tier".
7. A whole alliance on one mobile carrier is no longer throttled together: signed-in users are rate-limited by account.

Success checks are listed in section 11.

---

## 2. Current state (what is wrong)

| Area | Where | Problem |
|---|---|---|
| Linked governor | `Features/Accounts/GovernorLinks.cs` (`governor_links`: one governor per account, unique both ways) | Only Gift codes `/me` and Home "You" read it. Sign-ups, Bear Hunt, Advisor and compare never do. |
| Home kingdom | `Features/Accounts/UserHome.cs` (`HomeKingdomResolver`: personal choice, else site home) | Not tied to the governor's real kingdom. A transfer leaves the choice stale. |
| Verification | `GovernorClaims.cs` (`HasApprovedAsync`) | "Verified" exists only as an approved claim on an ID that someone else held. A player who linked a free ID can never be verified. It is checked in one place (`Home/HomeClaimService.cs`). |
| Eligibility, gift codes | `GiftCodes/Redeem/GiftCodePlayers.cs` `MayRegister`, `HomeClaimService.EligibilityAsync`, `GiftCodesController.Me` | Three different rules. `/me` needs a link. Home "claim all" needs an approved claim. Registration needs neither. |
| Eligibility, sign-ups | `Events/SignupService.cs` `MayTakePartAsync` | A copy of the gift-code rule with its own settings (`EventSignupWhoMay`, `EventAllianceTags`). |
| Alliance role | `MightPulse/Dtos/PlayerDto.cs` (`PlayerAllianceDto.Rank`, `RankLabel`), roster `AllianceRank` | Fetched and stored, never read as a role. No officer concept anywhere. |
| Roles | `Features/Accounts/Roles.cs`, `CurrentVisitor.cs`, `Admin/AdminAuth.cs` | Only `owner`. `EventManager`, `HistoryManager`, `BearHuntManager` policies are all "owner only" copies. |
| Audiences | `Access/FeatureCatalog.cs`, `AccessService.cs`, `FeatureAccessStore.cs` (`feature_access.audience VARCHAR(40)`) | Only `everyone`, `signed-in`, `plan:<key>`, `owner`, `off`. No verified, no officer, no preview, no "A or B". |
| Ungated features | catalog has 18 keys | Advisor, calculators, schedule personal views, notifications, the claim card, Intel targets have no key. |
| Sign-in wall | `Access/SiteAccessRequirement.cs` (`RequireSignIn` fallback policy) | Every shared link bounces to `/signin`. Link unfurls show the sign-in page. Only `ShareCardController` is `[AllowAnonymous]`. |
| Rate limits | `Access/LiveApiRateLimiting.cs` `MinuteLimiter` uses `VisitorKey.Address` (IP only) | One carrier IP shares one bucket. `VisitorKey.For` (user key) exists but only the visitor lane and daily caps use it. |
| Opt-out | `SitePages/PlayerRemovals.cs` plus ~14 hand-written `IsRemovedAsync` calls (Players, Alliances, Kingdoms, Search index, Share cards, Snapshots, Watchlist, Gift codes, Sign-ups, Bear Hunt, Refresh, Home, Advisor) | Works, but every new list must remember to call it. Nothing enforces it. A player can only be removed after the owner accepts a request. |
| Sensitive data | `PlayersController.Profile` gates `X`/`Y` with `player.location` and strips them before the view. `ShieldEndtime` and `BurnEndtime` are in the DTO and stored copies but shown nowhere. | The "strip before the view exists" pattern is right but is copied by hand. Shield/burn has no key. |
| Watchlist | `History/WatchlistStore.cs`, `AdminAuth.HistoryManagerPolicy` | One global list, owner-managed. The per-user list is S4's job; S1 only supplies the keys and the "my" identity it needs. |
| Plans | `Features/Plans/PlanService.cs` (`plans` has a seeded `supporter` plan, `user_plans`) | Already a tier mechanism. Gates can name it (`plan:supporter`), so L1 needs no new gate code. |

---

## 3. Design overview

Five parts, built in this order (each its own PR, section 12):

1. **Verification store** (`governor_verifications`): makes "Verified" a fact independent of claims.
2. **Me context** (`IMeAccessor`, `MeContext`).
3. **Audience grammar and gates** (new audiences, `FeatureGate` cases, catalog metadata).
4. **Eligibility rule** (`IEligibility`, `eligibility_rules`).
5. **Preview, opt-out filter, sensitive-data filter, per-user rate keys.**

### 3.1 Vocabulary (decisions)

| Term | Meaning |
|---|---|
| **Linked** | The account holds a governor ID (`governor_links`). Unproven. |
| **Verified** | The account proved it controls that ID: an approved claim, or (S8, M1) a rename-code check or a screenshot reading, or an owner grant. Stored in `governor_verifications`. Only counts while the ID is still the linked one. |
| **Strong verification** | A verification whose method is in `me.officer_methods` (default `claim`, `rename-code`, `owner`). A screenshot can be edited, so a screenshot-only verification is "Verified" for `verified` gates but not strong. Officer status and instant opt-out need a strong one. |
| **Alliance role** | R1 to R5 read from the stored copy of the linked player's alliance block. Unknown when unreadable. |
| **Officer** | Strongly verified and role at least the admin setting `me.officer_min_rank` (default 4). |
| **Preview** | Read-only page for a signed-out visitor: header, up to 3 verdict lines, share card, one sign-in panel. No live calls. |
| **Tier** | A row in `plans` (`supporter` exists). A gate may add "or this tier". |

---

## 4. User-facing design

### 4.1 Verification ladder component (`Views/Shared/K/_VerificationLadder.cshtml`)

One partial, used on Account (S8 owns the page), Gift codes, Sign-ups and any "no access" notice. It is generated from the live rules (`IEligibility.DescribeLadderAsync`), so the text of "what each step unlocks" is never hand-written twice.

Layout, desktop: a vertical three-step card (Link, Verify, Officer-ready), each step with a check or open circle and a one-line "unlocks" list. Phone: the same card, full width, steps stacked, the current step highlighted and its button full width (min 44 px high).

States:

| State | Shows |
|---|---|
| Loading | Three grey skeleton rows. |
| Signed out | Step 1 open, button "Sign in". |
| Signed in, not linked | Step 1 open: field "Your governor ID" (prefilled from the device hint if any) and "Link my player". |
| Linked, unverified | Step 1 done (name, kingdom, alliance), step 2 open: "Verify it is you" (method list comes from S8). |
| Verified | Steps 1 and 2 done. Step 3 shows "R4 in [TAG]" or "Role not known yet". |
| Opted out | Banner: "You asked us not to show your player. Your name and alliance are not stored. Features that need your profile stay off." |
| Data stale or API down | Chip "Role as of 3 days ago". Never an error. |

English text (all keys go through `L[...]`, resource names `Me.*`, Arabic added in the same PR, RTL needs no custom CSS because the card uses logical properties):

| Key | English |
|---|---|
| `Me.Ladder.Title` | What your account unlocks |
| `Me.Ladder.Link.Title` | 1. Link your player |
| `Me.Ladder.Link.Unlocks` | Prefilled sign-ups, your status page, personal home. |
| `Me.Ladder.Verify.Title` | 2. Prove it is you |
| `Me.Ladder.Verify.Unlocks` | Claim all codes, auto-redeem, and anything the owner reserves for verified players. |
| `Me.Ladder.Officer.Title` | 3. Alliance officer |
| `Me.Ladder.Officer.Unlocks` | Officer views of your alliance. Needs R4 or R5, read from the game. |
| `Me.Chip.Signin` | Sign in |
| `Me.Chip.Link` | Link your player |
| `Me.Moved` | Your player moved to kingdom {0}. Follow it? |
| `Me.Hint.Save` | Save {0} to your account? |

### 4.2 Device hint ("me" for signed-out visitors)

- Forms with `data-me-field="governorId"` read `localStorage["ku.me.governor"]` (a governor ID only, never a name). The key is written without asking after a successful look-up, a sign-up or a registration (it is the same ID they just typed; IDs are public on every roster). The account page and `/account/privacy` offer "Forget this device's player".
- It is used for prefill only. The server never trusts it and never receives it before a form submit.
- After sign-in, if the account has no link and the hint exists, the account page shows one banner: "Save {name} to your account?" with "Link" and "Not me". "Not me" clears the hint.
- Admin setting `me.device_hint.enabled` (default on). Off removes the script and the key.

### 4.3 Preview pages (I4)

A preview is a normal page action that returns a smaller model.

Desktop: reading width, header card (name, alliance tag, kingdom, power, TC level, avatar), up to 3 verdict lines (S2 `IInsightEngine`), the share card image, then the sign-in panel in place of the rest. Phone: the same stack; the panel sticks to the bottom of the viewport above the tab bar when the page is taller than the screen.

| State | Shows |
|---|---|
| Preview, data stored | As above. Chip "Preview. Sign in to see everything." |
| Preview, not in our records | "We do not have this player yet. Sign in to look it up live." No fetch. |
| Preview, key not previewable | Normal gate page (sign-in). |
| Preview, player opted out | The ordinary removed page (410). |
| Signed in | Never a preview; full page. |
| Rate limited | The existing 429 page. |

English text:

| Key | English |
|---|---|
| `Preview.Chip` | Preview. Sign in to see everything. |
| `Preview.Panel.Title` | See the full picture |
| `Preview.Panel.Roster` | Sign in to see the full roster. |
| `Preview.Panel.Player` | Sign in to see history, heroes and your comparison. |
| `Preview.Panel.Action` | Sign in |
| `Preview.NotStored` | We do not have this player yet. Sign in to look it up live. |

Technical rules:

- `X-Robots-Tag: noindex` unless the setting `preview.indexable` is on (default off; SEO pages are a separate owner switch).
- Link unfurl: the preview sets `og:title`, `og:description` (`LinkPreview.Set`) and `og:image` (the existing share card URL). Unfurl bots are anonymous, so this is what makes a link look right.
- Reads are `StoredOnly.Use()`: no visitor lane, no refresh-on-view, no API call. Quota cost: zero.
- Limit: `preview.per_ip_per_minute` (default 30), a separate limiter policy `preview`.
- The preview model is built by the page's own controller, using `PreviewContent` below. S4 and S5 define what goes in their preview; S1 defines the frame.

### 4.4 Gate notices (no access)

`_FeatureGate.cshtml` gains cases (same k- markup as today):

| Gate | Text (English) | Button |
|---|---|---|
| `NeedsSignIn` | Sign in to use this. | Sign in |
| `NeedsLink` | Link your player to use this. | Link my player |
| `NeedsVerification` | Verify your player to use this. | Verify |
| `NeedsRole` | Only alliance officers (R{0} and above) can use this. | none |
| `NeedsPlan` | Part of the {0} plan. | See plans (only when the plans page is enabled) |
| `Preview` | not a notice; the action renders the preview | |
| `Hidden` | 404 | |

When a gate has a "or plan" alternative the notice adds a second line: "Or get the {0} plan." Both lines use `Me.Gate.*` keys.

### 4.5 Admin: Feature access (existing `/admin/access`, extended)

The page keeps its table (one row per key) with changes:

- The audience control becomes a level dropdown (Off, Owner, Officers, Verified players, Signed-in, Preview, Everyone) plus an optional "Also allow plan" dropdown (None or any plan). The saved value is the grammar in section 6.2.
- Each row shows a group tag (Intel, KvK, Alliance, Tools, Account), a "sensitive" badge for shield/burn/location keys, and a "previewable" badge. The "Preview" level is offered only on previewable keys.
- A bulk action "Apply to all shield/burn keys" (one form, audited) because the owner will move the three together.
- A read-only column "Effective for me" shows what the signed-in owner would see as a signed-out visitor, a signed-in user and a verified user (computed with the same evaluator). This makes mistakes visible before saving.

---

## 5. Data model

Migration numbers are the global Q1 numbers from `2026-12-06-q1-index.md` (head before Q1 is 0051). If PRs merge in a different order, renumber at merge to the next free number and update the index.

### 5.1 `0052_governor_verifications.sql` (S1-1)

```sql
CREATE TABLE governor_verifications (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    method VARCHAR(20) NOT NULL,          -- claim | rename-code | screenshot | owner
    source_claim_id BIGINT NULL,
    verified_utc DATETIME(6) NOT NULL,
    revoked_utc DATETIME(6) NULL,
    revoked_reason VARCHAR(40) NULL,      -- claimed-away | superseded | owner
    KEY ix_gv_user (user_id, revoked_utc),
    UNIQUE KEY ux_gv_pair (user_id, governor_id),
    CONSTRAINT fk_gv_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Backfill: every approved claim whose claimant still holds that ID.
INSERT INTO governor_verifications (user_id, governor_id, method, source_claim_id, verified_utc)
SELECT c.claimant_user_id, c.governor_id, 'claim', c.id, c.decided_utc
FROM governor_claims c
JOIN governor_links l ON l.user_id = c.claimant_user_id AND l.governor_id = c.governor_id
WHERE c.status = 'approved' AND c.decided_utc IS NOT NULL;
```

Rules:

- "Verified" means a row exists, `revoked_utc IS NULL`, and the pair equals the current `governor_links` row. Unlinking or switching to another ID does **not** revoke the row; it simply stops counting because the pair no longer matches. Linking back to the same ID restores it (the person proved that ID once; nobody else proved it since, see the next rules).
- A row is revoked only when someone else wins the ID:
  - `GovernorClaimStore.ApproveAsync` moves the ID: it revokes the previous holder's row (`claimed-away`) in the same transaction and inserts the claimant's row (method `claim`).
  - `GrantAsync` for one account revokes every other account's active row for the same governor ID (`superseded`), so at most one account is ever verified for an ID.
  - The owner revokes (`owner`).
- Opting out does not revoke verification (the verified holder must still be able to opt back in, section 6.6).
- Owner can grant or revoke from Admin → Users (S8 adds the button; S1 ships the service methods `IGovernorVerification.GrantAsync/RevokeAsync`, section 6.1a).
- Retention: rows live as long as the account (cascade). Included in "my data" export (J10) and privacy page (M2).

### 5.2 `0054_user_locale.sql` (S1-2)

```sql
CREATE TABLE user_locale (
    user_id BIGINT NOT NULL PRIMARY KEY,
    culture VARCHAR(10) NULL,
    time_zone_id VARCHAR(64) NULL,        -- IANA id, e.g. Africa/Cairo
    updated_utc DATETIME(6) NOT NULL,
    CONSTRAINT fk_user_locale_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Why a new table: `user_preference` belongs to theming. Language today lives only in a cookie (`LanguageController`); after this change a signed-in choice is also saved here and applied on a new device. The time zone is detected once in the browser (`Intl.DateTimeFormat().resolvedOptions().timeZone`), posted to `POST /me/locale` after sign-in if empty, and editable on Account. S6 reads it for quiet hours.

### 5.3 `0061_feature_access_grammar.sql` (S1-3)

```sql
ALTER TABLE feature_access MODIFY audience VARCHAR(120) NOT NULL;
```

Old values stay valid and no rows are rewritten. In the new grammar a bare `plan:<key>` is read as `owner|plan:<key>`, and section 6.2 gives that form today's exact answers (anonymous: `NeedsSignIn`; signed in without the plan: `NeedsPlan`; with the plan or owner: `Allowed`). The builder must not add an `UPDATE`. The same PR raises `Audiences.MaxLength` from 40 to 120 and replaces `FeatureAccessStore.ValidateAsync` with the grammar parser.

### 5.4 `0062_eligibility_rules.sql` (S1-4)

```sql
CREATE TABLE eligibility_rules (
    action_key VARCHAR(60) NOT NULL PRIMARY KEY,
    enabled TINYINT(1) NOT NULL DEFAULT 1,
    min_level VARCHAR(10) NOT NULL,       -- none | linked | verified   (for my own governor)
    own_only TINYINT(1) NOT NULL,         -- 1: only my linked governor; 0: other IDs allowed
    other_min_level VARCHAR(10) NOT NULL, -- level needed to act on someone else's ID
    scope VARCHAR(20) NOT NULL,           -- anyone | home-kingdom | home-alliances | my-kingdom | my-alliance
    min_role TINYINT NULL,                -- 1..5, applies when acting on others inside scope
    on_unknown VARCHAR(5) NOT NULL,       -- allow | deny (when the player's kingdom/alliance cannot be read)
    scope_alliances VARCHAR(400) NULL,    -- extra "TAG" list for home-alliances (comma separated)
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
```

Seed rows (defaults reproduce today's behaviour, then the owner can change them in admin):

| action_key | min_level | own_only | other_min_level | scope | min_role | on_unknown |
|---|---|---|---|---|---|---|
| `giftcodes.register` | none | 0 | none | from `GiftRedeemWhoMayRegister` (anyone / home-kingdom / home-alliances) | null | allow |
| `giftcodes.redeem-now` | linked | 1 | verified | anyone | null | allow |
| `giftcodes.claim-all` | verified | 1 | verified | anyone | null | deny |
| `giftcodes.auto-redeem` | verified | 1 | verified | anyone | null | deny |
| `signups.join` | none | 0 | none | from `EventSignupWhoMay` | null | allow |
| `signups.manage` | verified | 0 | verified | my-alliance | 4 | deny |
| `giftcodes.alliance-redeem` | verified | 0 | verified | my-alliance | 4 | deny |

The migration creates the table only. A SQL migration cannot safely read the four values out of the `site_settings.json` column (enum spelling, and a missing key means the code default). Instead a startup `EligibilityRuleSeeder` (idempotent, `INSERT IGNORE` per action key) builds the seed rows from the loaded `SiteSettings`: `GiftRedeemWhoMayRegister` and `GiftRedeemAllianceTags` for `giftcodes.register`, `EventSignupWhoMay` and `EventAllianceTags` for `signups.join` (`Anyone` = `anyone`, `HomeKingdom` = `home-kingdom`, `HomeAlliance` = `home-alliances`). It never overwrites a row the owner saved. After one release the four old `SiteSettings` properties are removed (PR 5 of section 12).

Decision on defaults: `giftcodes.redeem-now` is "linked" for own ID, so a linked ID can register and redeem (overhaul F1). `claim-all` and `auto-redeem` need "verified". `/giftcodes/me` and the Home card both call `IEligibility`, so they agree by construction.

### 5.5 `0066_plans_rate_multiplier.sql` (S1-6)

```sql
ALTER TABLE plans ADD COLUMN rate_multiplier_percent INT NOT NULL DEFAULT 100;
UPDATE plans SET rate_multiplier_percent = 200 WHERE plan_key = 'supporter';
```

The live-API and global limits are multiplied by the account's plan. Admin edits it on the existing Plans page. Range 50 to 1000.

### 5.6 Opt-out change: `0055_player_removals_self_service.sql` (S1-7)

```sql
ALTER TABLE player_removals ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'owner'; -- owner | self
-- Receipt token for IOptOutService.RequestAsync (section 6.6). S8-e builds the status page on it.
ALTER TABLE player_removal_requests
    ADD COLUMN receipt_hash CHAR(64) NULL,                    -- SHA-256 of the token; the token itself is never stored
    ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'form',    -- form | self
    ADD COLUMN user_id BIGINT NULL,
    ADD UNIQUE KEY ux_removal_receipt (receipt_hash);
```

`self` marks an opt-out accepted automatically because the requester is the verified holder (section 6.6). Nothing else about `player_removals` changes; the delete-everything behaviour of `PlayerRemovals.AcceptAsync` is reused. The three request columns live here (not in S8-e) because S1-7 already returns the receipt token; S8-e adds `decision_note` and `cleared_json` and the status page.

### 5.7 Data-reset and export classification

`Data/Reset/DataReset.cs` `Kept` list gains `governor_verifications`, `user_locale`, `eligibility_rules`. There is an existing test that every table is classified; it must pass. The privacy page (S8) lists these stores: `governor_verifications` and `user_locale` are `StoreDescriptor`s in group `account` (S1-1 and S1-2 add them, with an `IPrivacyStore` that counts rows; neither is user-clearable), `eligibility_rules` is "not personal", and the browser key `ku.me.governor` is a `BrowserKey` descriptor (S1-2).

---

## 6. Services and logic

All names live in `Features/Me/` (new folder: `MeContext.cs`, `MeAccessor.cs`, `GovernorVerification.cs`) and `Features/Access/` (grammar, gates, preview, sensitive filter, privacy facade) and `Features/Eligibility/`.

### 6.1 Me context

```csharp
public enum VerificationLevel { None = 0, Linked = 1, Verified = 2 }
public enum AllianceRole { Unknown = 0, R1 = 1, R2 = 2, R3 = 3, R4 = 4, R5 = 5 }
public enum MeVisitor { Anonymous, User, Owner }

public sealed record MeGovernor(string GovernorId, long? Uid, string? Nickname, string? AvatarUrl,
    int? Kid, long? Power, int? TownCenterLevel, bool OptedOut, DateTimeOffset? DataTime);

public sealed record MeAlliance(long? Aid, int Kid, string? Tag, string? Name);

public sealed record MeKingdom(int Kid,      // the kingdom pages treat as home
    int? OwnKid,                             // from the linked player's stored copy
    bool Personal,                           // the user chose it (UserHomeStore)
    bool MovedSinceChosen);                  // OwnKid differs from a personal choice

public sealed record MeContext(
    MeVisitor Visitor, long? UserId, string? DisplayName, string? AvatarUrl,
    VerificationLevel Level,
    string? VerificationMethod,              // claim | rename-code | screenshot | owner; null when not verified
    MeGovernor? Governor,                    // primary linked governor
    IReadOnlyList<MeGovernor> Governors,     // Q1: zero or one. E18 (multi-account, Q2) fills it.
    MeKingdom? Kingdom, MeAlliance? Alliance, AllianceRole Role,
    string Culture, string TimeZoneId,
    bool DataStale)                          // player copy older than me.stale_hours
{
    public static MeContext Anonymous { get; }   // for jobs and tests: Visitor=Anonymous, Level=None, culture en, time zone me.default_time_zone
}

public interface IMeAccessor
{
    Task<MeContext> GetAsync(CancellationToken ct = default);   // memoized per request
    bool IsStrong(MeContext me);                                // Level==Verified && VerificationMethod in me.officer_methods
    bool IsOfficer(MeContext me);                               // IsStrong(me) && Role >= officerMinRank (setting)
    bool IsOfficerOf(MeContext me, long aid);                   // officer AND me.Alliance.Aid == aid
}
```

How it is built (one pass, no new API call):

1. Anonymous: `MeContext` with `Visitor=Anonymous`, culture from the request, time zone `me.default_time_zone`.
2. Read in parallel: `GovernorLinkStore.GetAsync`, `IGovernorVerification.IsVerifiedAsync`, `UserHomeStore.GetAsync`, `user_locale`.
3. If linked: read the stored player copy `player:governor:{id}` from `StoredResourceStore` (stored only). Fill nickname, kid, alliance (`Alliance.Aid/Abbr/Name`), role. If the copy is missing, `Governor` has only the ID and `DataStale=true`. If `PlayerRemovals.IsRemovedAsync` is true: `Governor.OptedOut=true` and name/alliance are left empty.
4. Role: parse `RankLabel` with `^R([1-5])$` (case-insensitive). If that fails and `Rank` is 1 to 5, use it. Otherwise `Unknown`. (Admin setting `me.rank_map` can override: a map from the API's raw rank value to R1..R5, default empty. This is the escape hatch if MightPulse's numbering ever differs.)
5. Kingdom: `Kingdom.Kid = personal home` if the user chose one, else the governor's `OwnKid`, else the site home (`HomeKingdomResolver`). `MovedSinceChosen = personal is set && OwnKid is set && OwnKid != personal`.
6. `DataStale = DataTime older than me.stale_hours`.

Cache: the scoped `MeAccessor` memoizes per request. A per-user memory snapshot lives `me.cache_seconds` (default 60) and is dropped on these domain events: `GovernorLinked`, `GovernorUnlinked`, `GovernorVerified`, `GovernorVerificationRevoked`, `PlayerOptedOut`, `PlayerOptOutReverted`, `SiteSettingsChanged`, `UserLocaleChanged`, and S2's `SettingChanged` when the key starts with `me.` (catalog settings such as `me.cache_seconds` and `me.officer_methods` live in `app_settings`, which does not raise `SiteSettingsChanged`). Apart from the two settings events, all are new `IDomainEvent` records raised by the stores listed in section 6.7, and handled by `MeSnapshotCache : IDomainEventHandler<...>`.

How pages read it: controllers take `IMeAccessor`; the shell model factory (S3) puts a slim `MeChip` (name, avatar, level, tag) on the shell so the header and nav can show it without each page loading it. Views never query the stores.

Prefill contract for siblings: `MePrefill.For(me)` returns `{ GovernorId, Nickname, Kid, AllianceTag }`, used by sign-up forms, Bear Hunt "my results", Advisor and compare "add me".

### 6.1a Verification service (`Features/Me/GovernorVerification.cs`, S1-1)

```csharp
public static class VerificationMethods { public const string Claim = "claim", RenameCode = "rename-code", Screenshot = "screenshot", Owner = "owner"; }
public sealed record VerificationInfo(string GovernorId, string Method, long? SourceClaimId, DateTimeOffset VerifiedUtc);

public interface IGovernorVerification
{
    // True when a row exists for the pair, revoked_utc IS NULL, and the pair is the account's current governor_links row.
    Task<bool> IsVerifiedAsync(long userId, string governorId, CancellationToken ct = default);
    Task<VerificationInfo?> GetAsync(long userId, CancellationToken ct = default);           // for the current link; null when not verified
    // Idempotent upsert on (user_id, governor_id): inserts, or replaces method and source_claim_id, sets verified_utc = now
    // and clears revoked_utc / revoked_reason. Calling it twice is harmless. Raises GovernorVerified(UserId, GovernorId, Method)
    // after commit, also when an existing row only changed its method (S8: ApproveAsync writes 'claim', then GrantAsync 'rename-code').
    Task GrantAsync(long userId, string governorId, string method, long? sourceClaimId = null, CancellationToken ct = default);
    // Sets revoked_utc and revoked_reason (claimed-away | superseded | owner). No-op when no active row. Raises GovernorVerificationRevoked.
    Task RevokeAsync(long userId, string governorId, string reason, CancellationToken ct = default);
}
```

`GovernorClaimStore.ApproveAsync` must revoke and insert inside its own `IMySqlDb.InTransactionAsync(conn, tx)` transaction, which the public methods cannot join. So `GovernorVerification` also exposes internal helpers `GrantInTxAsync(conn, tx, ...)` and `RevokeInTxAsync(conn, tx, ...)`; the store calls those and publishes `GovernorVerified` / `GovernorVerificationRevoked` after the commit. `GrantAsync` also revokes every other account's active row for the same ID (`superseded`, section 5.1). `GovernorLinkStore.UnlinkAsync` and `LinkAsync` do not touch verification rows. S8 calls `GrantAsync(userId, governorId, VerificationMethods.RenameCode | Screenshot | Owner, sourceClaimId)` and `RevokeAsync(userId, governorId, "owner")`.

### 6.2 Audience grammar (replaces the audience strings)

```
audience := level [ "|" "plan:" planKey ]
level    := off | owner | officer | verified | signed-in | preview | everyone
```

Rules:

- Old stored values stay valid. A bare `plan:<key>` is read as `owner|plan:<key>` (same behaviour as today).
- `off` and `owner` take no plan suffix (validation error `Audience`).
- `preview` is allowed only on keys whose catalog entry has `Previewable = true`.
- Maximum length 120.
- The plan suffix means "or a user whose effective plan rank is at least that plan's rank" (existing `PlanService.EffectiveFor` logic). A deleted plan fails closed: the suffix is ignored and a warning is logged.
- `owner|plan:<key>` (and the legacy bare `plan:<key>`) keeps today's answers: anonymous gets `NeedsSignIn`, a signed-in user without the plan gets `NeedsPlan(planName)`, a user with the plan or the owner gets `Allowed`. Only a bare `owner` gives `Hidden`. This is a unit-test row of the matrix.

Evaluation order for a visitor (the owner always passes unless `off`):

| Level | Anonymous | Signed in, not linked | Linked, unverified | Verified, not officer | Officer |
|---|---|---|---|---|---|
| everyone | Allowed (still behind the site wall if `RequireSignIn`, section 6.4) | Allowed | Allowed | Allowed | Allowed |
| preview | `Preview` | Allowed | Allowed | Allowed | Allowed |
| signed-in | `NeedsSignIn` | Allowed | Allowed | Allowed | Allowed |
| verified | `NeedsSignIn` | `NeedsLink` | `NeedsVerification` | Allowed | Allowed |
| officer | `NeedsSignIn` | `NeedsLink` | `NeedsVerification` | `NeedsRole(minRank)` (also when verified only by a weak method; the notice then says "Verify with a rename code to use officer tools.") | Allowed |
| owner | `Hidden` | `Hidden` | `Hidden` | `Hidden` | `Hidden` |
| off | `Hidden` for everyone, owner included | | | | |

If a failed visitor holds the plan from the suffix, they are Allowed. If they fail the level and the suffix exists, the returned gate carries `AlsoPlan` so the notice can show "Or get the {0} plan."

```csharp
public abstract record FeatureGate
{
    public sealed record Allowed : FeatureGate;
    public sealed record Preview : FeatureGate;
    public sealed record NeedsSignIn : FeatureGate;
    public sealed record NeedsLink : FeatureGate;
    public sealed record NeedsVerification : FeatureGate;
    public sealed record NeedsRole(int MinRank) : FeatureGate;
    public sealed record NeedsPlan(string PlanName) : FeatureGate;   // kept
    public sealed record Hidden : FeatureGate;                       // kept
    // Every non-Allowed, non-Hidden case carries: string? AlsoPlanName (init)
}
```

`IAccessService` keeps `GateAsync` and `CanAsync` (unchanged signatures; `CanAsync` is true only for `Allowed`, so existing callers keep working and `Preview` counts as "no" for them). Views that only decide whether to show a link or a nav entry to a previewable page use the new `CanOpenAsync` (true for `Allowed` or `Preview`), so anonymous visitors still see the links that lead to previews. New members:

```csharp
Task<FeatureGate> GateForAsync(string featureKey, MeContext me, CancellationToken ct = default); // for jobs and tests
Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct = default);                      // gate is Preview
Task<bool> CanOpenAsync(string featureKey, CancellationToken ct = default);                        // Allowed or Preview (links, nav)
```

`RequireFeatureFilter` gets one change for `FeatureGate.Preview`. If the endpoint carries `PreviewableAttribute` for the same key, it sets `HttpContext.Items[PreviewMode.Key] = featureKey` and runs `next()` inside `StoredOnly.Use()`. The action then reads `PreviewMode.IsOn(HttpContext)` and builds the small model. **Otherwise it treats the gate as `NeedsSignIn`** and renders the plain gate page. This matters because one key often gates a whole controller: `player.lookup` also gates `/players/search`, `/players/suggest` and `/players/lookup`. Those must never run their full action for an anonymous visitor just because the key is at `preview`. The attribute is the opt-in (6.4). A unit test covers a non-previewable action under a `preview` key.

### 6.3 Catalog metadata and new keys

```csharp
public sealed record FeatureDefinition(
    string Key, string Audience,
    string Group,                     // Intel | KvK | Alliance | Tools | Account | Site
    bool Previewable = false,
    FeatureSensitivity Sensitivity = FeatureSensitivity.None);   // None | Location | ShieldBurn
```

Existing 18 keys keep their audiences. Metadata: `player.lookup`, `alliance.lookup`, `kingdom.browse-other`, `kvk.matchups`, `giftcodes.list` and `events.signups` are `Previewable`; `player.location` is `Sensitivity.Location`. (`events.signups` is previewable because sign-up links are the links most often shared in alliance chats; S7 §4.4 defines its preview: event name, time, count and the sign-in panel, never names. Its default audience stays `everyone`.) `history.watchlist` is **kept** (review follow-up from S4): it now gates the public Featured list (the signed-out Home feed source in `HomeFeedService` and the read-only Featured list, S4 §8.5). It is not retired and its audience is not copied into `intel.targets`, which is a separate personal tool that starts at its own default.

This is the one key table for Q1. Every feature key any Q1 spec uses is listed here with its owner spec and default audience; a spec that needs a new key adds a row here (and English and Arabic `Feature.<key>.Name` and `.Description`). The "Owner" spec defines what the key gates. S1-3 adds the rows whose owner is S1 (and the metadata of existing keys); every other row is added to `FeatureCatalog` by the owner spec's first PR that uses the key.

| Key | Group | Default | Previewable | Owner | Used for |
|---|---|---|---|---|---|
| `player.shield-burn` | Intel | `signed-in` | no | S1 (S4 uses) | S4 player profile shield/burn badge. Sensitivity ShieldBurn. |
| `alliance.shield-burn` | Intel | `signed-in` | no | S1 (S4 uses) | S4 alliance roster column. ShieldBurn. |
| `kvk.shield-status` | KvK | `signed-in` | no | S1 (S5 uses) | S5 dossier shield column and "who to hit". ShieldBurn. |
| `kingdom.view` | Intel | `everyone` | yes | S4 | S4 kingdom page (previewable shared link) |
| `intel.search` | Intel | `everyone` | no | S3 | `/intel` unified search (type results still follow `player.lookup` / `alliance.lookup`) |
| `search.live-lookup` | Intel | `signed-in` | no | S3 | Live governor-ID row in search |
| `intel.targets` | Intel | `signed-in` | no | S4 | My targets (personal; `history.watchlist` stays as the Featured list gate) |
| `insights.verdicts` | Intel | `everyone` | no | S2 | Verdict lines and sparklines on player, alliance, kingdom and KvK pages (S4, S5) |
| `insights.percentiles` | Intel | `signed-in` | no | S2 | Percentile and neighbours (S4) |
| `insights.projections` | Intel | `everyone` | no | S2 | Projections (S4) |
| `insights.anomalies` | Intel | `signed-in` | no | S2 | Anomaly flags (S4) |
| `player.troops` | Intel | `signed-in` | no | S4 | Troop badges and the roster Tier column |
| `history.changes` | Intel | `signed-in` | no | S4 | Change feeds on player and alliance pages |
| `alliance.roster-export` | Alliance | `signed-in` | no | S4 | Roster CSV download |
| `kvk.dossier` | KvK | `signed-in` | no | S5 | `/kvk/{kid}/opponent` and its refresh POST |
| `kvk.prep-board` | KvK | `everyone` | no | S5 | `/kvk/{kid}/prep` |
| `advisor.use` | Tools | `signed-in` | no | S1 | Advisor (now gated and visible in Tools) |
| `calculators.use` | Tools | `everyone` | no | S1 | Calculators (later; Tools row added when the page exists) |
| `schedule.view` | Tools | `everyone` | no | S2 (S7 pages) | `/schedule`; S7-a copies the `events.calendar` audience into it |
| `schedule.personal` | Tools | `signed-in` | no | S7 | Remind me, "Mine" chip |
| `schedule.feed` | Tools | `signed-in` | no | S6 | Personal `.ics` feed |
| `notifications.manage` | Account | `signed-in` | no | S6 | Inbox and alert settings |
| `notifications.push` | Account | `signed-in` | no | S6 | Subscribe a device to web push |
| `notifications.alliance-channels` | Alliance | `officer` | no | S6 | Discord webhooks for one's own alliance |
| `share.chat` | Tools | `everyone` | no | S6 | Copy for chat |
| `changelog.view` | Site | `preview` | yes | S3 | `/changelog` |
| `account.verify` | Account | `signed-in` | no | S8 | `/account/verify` (rename code, screenshot) |
| `account.privacy` | Account | `signed-in` | no | S8 | `/account/privacy` |
| `claims.submit` | Account | `signed-in` | no | S8 | The claim card |
| `me.dashboard` | Account | `signed-in` | no | S3 | Home "My Command" (batch I) |
| `alliance.officer-views` | Alliance | `officer` | no | S7 | `/alliance/officers` (D10: unreliable, promotion candidates, zero-pointers) |
| `signups.manage` | Alliance | `officer` | no | S7 | Lineup tools, "Hunt record ready" link |
| `bearhunt.manage` | Alliance | `officer` | no | S7/Q2 | Bear Hunt officer tools |
| `giftcodes.alliance-redeem` | Alliance | `officer` | no | S7/Q2 | Alliance redeem |
| `recaps.view` | Intel | `everyone` | yes | Q3 (H1) | Recaps (public with an admin toggle per recap type) |

Existing keys used by Q1 specs (unchanged defaults): `player.location` (S4), `player.lookup` (S1 preview, S3, S4), `player.compare` and `alliance.compare` (S3 menu, S4), `player.heroes-gear` (S4), `player.full-image`, `alliance.lookup` (S3, S4), `kingdom.browse-other` (S3, S4), `kvk.matchups` (S3, S5), `data.refresh` (S4 refresh button), `giftcodes.list` and `giftcodes.redeem` (S3, S7), `events.signups` (S3, S7), `events.calendar` (S7 header strip and Home calendar card), `history.view` (S4 charts), `history.quiet` (S4 Quiet tab), `bearhunt.view` (S3), `history.watchlist` (S4 Featured list, kept; above).

Existing owner-only policies `EventManager`, `HistoryManager`, `BearHuntManager` stay as they are for admin pages. Officer features use feature keys, not policies, so the owner can open or close them in one place. (Decision: do not add an `Officer` auth policy; keys are the single switch.)

### 6.4 Wall and preview wiring

```csharp
[AttributeUsage(Method | Class)] public sealed class PreviewableAttribute(string featureKey) : Attribute;
```

- `SiteAccessHandler` (the fallback policy) gains one rule: if the visitor is anonymous, `RequireSignIn` is on, the endpoint has `PreviewableAttribute(key)` metadata, and the current audience of `key` is `preview`, then `Succeed`. Otherwise the wall behaves as today. The handler reads the audience from `FeatureAccessStore` (cached). Under endpoint routing `context.Resource` is the `HttpContext`, so the endpoint comes from `(context.Resource as HttpContext)?.GetEndpoint()`.
- With the wall off and audience `preview`, `RequireFeatureFilter` returns `Preview` for anonymous visitors the same way.
- `ShareCardController` stays `[AllowAnonymous]`; its images are what the preview shows. Two changes make unfurls work: `AnonymousShareCardGate.AnonymousAllowedAsync` passes when the audience is `everyone` **or** `preview`. The controller's `RequireSignIn` short-cut (which today always serves the default image behind the wall) is skipped when the key's audience is `preview`. Without these, every previewed link would unfurl with the default image.
- `PreviewContent` (in `Features/Access/Preview/`):

```csharp
public sealed record PreviewContent(
    string Title, string? Subtitle, string? ShareCardUrl,
    IReadOnlyList<string> VerdictLines,          // from S2 IInsightEngine, at most preview.max_verdicts
    string PanelTextKey,                         // e.g. Preview.Panel.Roster
    bool NotStored);
public static class PreviewMode { public const string Key = "Kingshot.Preview"; public static bool IsOn(HttpContext c); }
```

Partial `Views/Shared/K/_PreviewPanel.cshtml` takes `PreviewContent`.

- A preview request makes no MightPulse call. A middleware cannot do this, because `PreviewMode` is set by the filter after all middleware has run. Instead, `RequireFeatureFilter` wraps the action in `StoredOnly.Use()`, and a global `IAsyncAlwaysRunResultFilter` (`PreviewStoredOnlyResultFilter`) wraps view rendering in `StoredOnly.Use()` when `PreviewMode.IsOn`. View rendering runs after the action filter's scope has ended, so view components are covered too. No action can forget.
- Opted-out players: the preview calls `IPlayerPrivacy` first, same as the full page.

### 6.5 Eligibility (one rule)

```csharp
public sealed record EligibilityRequest(
    string ActionKey,                  // see EligibilityActions
    string? GovernorId,                // Y; null means "my own governor"
    GovernorFacts? Facts = null);      // optional: caller already looked Y up (kingdom, alliance, found)

public sealed record GovernorFacts(bool Found, int? Kid, long? Aid, string? AllianceTag, bool OptedOut);

public enum EligibilityReason
{
    SignedOut, NoGovernorLinked, NotVerified, NotYourGovernor, GovernorNotFound,
    OutOfScopeKingdom, OutOfScopeAlliance, RoleTooLow, ActionOff, DataUnknownDenied
}

public sealed record EligibilityDecision(
    bool Allowed,
    IReadOnlyList<EligibilityReason> Reasons,   // empty when Allowed; ordered by "fix this first"
    EligibilityStep NextStep,                   // SignIn | Link | Verify | None | ContactOfficer
    bool Unverified,                            // allowed because data was unknown and on_unknown=allow
    string GovernorId);                         // the governor the decision is about

public interface IEligibility
{
    Task<EligibilityDecision> EvaluateAsync(EligibilityRequest request, CancellationToken ct = default);           // current request's Me
    Task<EligibilityDecision> EvaluateForAsync(EligibilityRequest request, MeContext me, CancellationToken ct = default); // jobs, tests
    Task<IReadOnlyList<LadderStep>> DescribeLadderAsync(CancellationToken ct = default);  // for _VerificationLadder
}

public static class EligibilityActions   // string constants, extendable by siblings
{
    public const string GiftCodesRegister = "giftcodes.register";
    public const string GiftCodesRedeemNow = "giftcodes.redeem-now";
    public const string GiftCodesClaimAll = "giftcodes.claim-all";
    public const string GiftCodesAutoRedeem = "giftcodes.auto-redeem";
    public const string GiftCodesAllianceRedeem = "giftcodes.alliance-redeem";
    public const string SignupsJoin = "signups.join";
    public const string SignupsManage = "signups.manage";
}
```

Algorithm for `EvaluateAsync` (fixed order, all failures collected, first one decides `NextStep`):

1. Load the rule row (cached 60 s, dropped on `EligibilityRuleChanged`). Missing row: fail closed with `ActionOff`. `enabled=0`: `ActionOff`.
2. `me = IMeAccessor.GetAsync()`. `target = request.GovernorId ?? me.Governor?.GovernorId`.
3. `isOwn = target != null && target == me.Governor?.GovernorId`. When `target` is null (no ID given and none linked), the needed level is `min_level` and step 5 gives `SignedOut` or `NoGovernorLinked`. When the caller passes `Facts` but no `GovernorId` (lineup tools, alliance redeem), the facts describe the target alliance (its `Kid`, `Aid`, `Tag`).
4. If `own_only` and not `isOwn` (a typed ID that is not mine): `NotYourGovernor`.
5. Needed level = `isOwn ? min_level : other_min_level`. Level order None < Linked < Verified.
   - Needed above None and anonymous: `SignedOut`.
   - Needed Linked or higher and no governor linked: `NoGovernorLinked`.
   - Needed Verified and `me.Level < Verified`: `NotVerified`.
   - When `min_role` is set (for every request, own or not; officer actions are usually called without a governor ID): `IMeAccessor.IsStrong(me)` and `me.Role >= min_role`, else `RoleTooLow`. The scope check in step 7 keeps the target inside `my-alliance`.
6. Facts: `request.Facts` or, if null and the scope is not `anyone`, the stored copy of the target (no live call here). If `Found == false` after a successful look-up: `GovernorNotFound`.
7. Scope check against facts:
   - `anyone`: pass.
   - `home-kingdom`: `Kid == site home kingdom`, else `OutOfScopeKingdom`.
   - `home-alliances`: kingdom matches and tag is in {site home tag} plus `scope_alliances`; an empty set means the whole kingdom; else `OutOfScopeAlliance`.
   - `my-kingdom`: `Kid == me.Kingdom.Kid`; `my-alliance`: `Aid == me.Alliance.Aid`.
   - Facts unknown (copy missing or API down): apply `on_unknown`: `allow` passes and sets `Unverified=true`; `deny` adds `DataUnknownDenied`.
8. Opt-out is not a reason to refuse. An opted-out target is allowed through (their name and alliance are simply not stored, as `GiftCodePlayers` already does); facts for an opted-out target are `OptedOut=true, Kid=null`, so a non-`anyone` scope falls to step 7's unknown branch.
9. Result: `Allowed = Reasons.Count == 0`. `NextStep`: `SignedOut` gives SignIn, `NoGovernorLinked` gives Link, `NotVerified` gives Verify, scope and role reasons give None or ContactOfficer.

Callers (sibling specs must do exactly this):

| Caller | Call |
|---|---|
| Gift codes register form (S7) | `EvaluateAsync(new(GiftCodesRegister, typedId, facts-from-the-lookup-it-already-made))` replaces `MayRegister`. |
| `GiftRedeemService` redeem-time re-check (today `GiftCodePlayers.MayRegister` at about line 454) | Same action, facts from the result it just fetched. It runs in a job with no request, so it calls `EvaluateForAsync(request, MeContext.Anonymous)`; with the seed row (`min_level` none) only the scope rules apply. |
| Gift codes `/me`, Home card (S7) | `EvaluateAsync(new(GiftCodesRedeemNow, null))` and `(GiftCodesClaimAll, null)`. One answer, shown by one component. |
| `HomeClaimService.StartAsync` | `GiftCodesClaimAll`; it keeps its own pause and registration checks (those are data state, not eligibility). |
| Sign-up form (S7) | `SignupsJoin` with the prefilled or typed ID. Server re-checks on POST. |
| Lineup tools (S7) | `SignupsManage` with the event's alliance. |

Reasons are shown inline next to the disabled button (S7 owns the UI text; S1 provides the resource keys `Eligibility.Reason.<Reason>` in English and Arabic):

| Reason | English |
|---|---|
| SignedOut | Sign in first. |
| NoGovernorLinked | Link your player first. |
| NotVerified | Verify your player to do this. |
| NotYourGovernor | This ID is not your linked player. |
| GovernorNotFound | We could not find that player. |
| OutOfScopeKingdom | This is open to kingdom {0} only. |
| OutOfScopeAlliance | This is open to certain alliances only. |
| RoleTooLow | Only R{0} and above can do this. |
| ActionOff | This is switched off right now. |
| DataUnknownDenied | We cannot check your player right now. Try again later. |

The admin page "Eligibility" (section 8) edits the rule rows.

### 6.6 Opt-out everywhere (M3)

`PlayerRemovals` stays the store (delete data, never save again). New on top:

```csharp
public enum PrivacySurface { Search, Suggest, Board, Roster, Profile, ShareCard, Compare, Target, Signup, Code, Recap, Notification, Bot, Export, Feed }
public readonly record struct PlayerRef(string? GovernorId, string? Uid);

public interface IPlayerPrivacy
{
    ValueTask<bool> IsOptedOutAsync(PlayerRef who, CancellationToken ct = default);
    ValueTask<IReadOnlySet<string>> OptedOutGovernorIdsAsync(CancellationToken ct = default);   // 60 s node cache (existing)
    // Returns rows without opted-out players (surface behaviour "drop") or with the key marked masked ("mask").
    ValueTask<IReadOnlyList<T>> FilterAsync<T>(IEnumerable<T> rows, Func<T, PlayerRef> who,
        PrivacySurface surface, CancellationToken ct = default);
    ValueTask<bool> MaskedAsync(PlayerRef who, PrivacySurface surface, CancellationToken ct = default);
}
```

Behaviour per surface (admin setting `privacy.surface.<surface>`, the surface name in lower case, e.g. `privacy.surface.board`; values `drop` or `mask`; defaults: Board and Roster `mask` because the rank and totals stay true and the existing views already do this; everything else `drop`; Profile, Notification, Bot, Export, Recap, Feed are always `drop` and cannot be changed, listed read-only in admin). Masked rows keep rank and numbers in totals but show "Hidden player" (`Privacy.HiddenPlayer`) with no link.

Enforcement:

- New attribute `[ListsPlayers(PrivacySurface.Board)]` on any class that returns or renders lists of players (builders, recap generators, notification producers, bot handlers, the unified search, My targets). An architecture test (`PrivacyCoverageTests`) loads the assembly, finds every type with the attribute and asserts its constructor takes `IPlayerPrivacy`. A second test scans the existing known listing classes (the 14 current call sites) and asserts they carry the attribute. A new list that does not carry it will be caught in review by a one-line checklist item in the PR template (S3 owns the template).
- Existing `IsRemovedAsync` call sites are moved to the facade in PR 7 (section 12) without behaviour change.
- Opt-out and new features: `Search` includes the existing SQL guard in `SearchIndex` (`NOT EXISTS ... player_removals`). Recaps (H1), the Discord/Telegram bot (G4/G5), notifications, the calendar feed, "my data" export and the public API foundation (G8) are all new surfaces. Each is required by this spec to call `FilterAsync`. S6 (notifications) must filter before building a message about a player.

Self-service opt-out (instant for a verified holder):

- `PlayerRemovals.RequestAsync` (existing) is wrapped by `IOptOutService`:

```csharp
public sealed record RemovalReceipt(long RequestId, string Token);   // Token: 32 random bytes, base64url, returned once; only SHA-256 stored (receipt_hash)
public interface IOptOutService
{
    // Files a request (source 'form', or 'self' when auto-accepted below) and always returns a receipt.
    Task<RemovalReceipt> RequestAsync(long? userId, string governorId, string? reason, string? contact, string? ip, CancellationToken ct = default);
    // Opt back in; only for source='self' removals of the caller's verified governor, or by the owner. False when not allowed.
    Task<bool> UndoAsync(long userId, string governorId, CancellationToken ct = default);
}
```

  `PlayerRemovals.RequestAsync` itself now also returns `RemovalReceipt` (token generated there, hash stored in `player_removal_requests.receipt_hash`, section 5.6); `IOptOutService` passes it through. S8-e shows the token as the private status link.
- If the setting `privacy.auto_accept_verified` is on (default on), the requester is signed in, `IsVerifiedAsync(userId, governorId)` is true **and** the verification method is in `privacy.auto_accept_methods` (default `claim,rename-code,owner`; a screenshot can be forged, and this path deletes data at once), the request is accepted at once with `source='self'` (calls `AcceptAsync`, which deletes the stored copies as today). Raises `PlayerOptedOut` only. It does not raise `RemovalRequested`, so the owner is not asked to review a request that is already done. A screenshot-only holder's request stays pending for the owner.
- Otherwise it stays a pending request for the owner as today.
- Undo: a verified holder can opt back in from Account → Privacy (`PlayerRemovals.UndoAsync`, only for `source='self'` or by the owner). Raises `PlayerOptOutReverted`. Deleted copies are not restored (existing rule).
- S8 owns the page, wording and receipts (M2); S1 owns the service.

### 6.7 Sensitive data (M4)

```csharp
public sealed record SensitiveGrants(bool Location, bool ShieldBurn)
{
    public static SensitiveGrants None { get; } = new(false, false);
}

public interface ISensitiveData
{
    // One grant per sensitivity, resolved from the feature keys of the caller's context.
    Task<SensitiveGrants> GrantsAsync(string shieldBurnKey, CancellationToken ct = default); // key chosen by the surface
    PlayerBaseDto Redact(PlayerBaseDto p, SensitiveGrants g);      // X,Y and/or Shield/Burn set to null
    ShieldState? ShieldOf(PlayerBaseDto p, SensitiveGrants g, DateTimeOffset now);
}
public enum ShieldKind { None, Shield, Burn }
public sealed record ShieldState(ShieldKind Kind, DateTimeOffset? EndsUtc);
```

Rules:

1. Location always uses key `player.location`. Shield/burn uses the key of the surface: `player.shield-burn` (profile), `alliance.shield-burn` (roster), `kvk.shield-status` (dossier). Three keys, so a tier can later unlock one without the others.
2. Redaction happens in the model builder, before the view exists (the pattern `PlayersController.Profile` already uses). The central `Redact` replaces the hand-written lines. Views must not receive the raw fields when not granted.
3. Surfaces that have no user context never carry sensitive data: share cards, the calendar feed, web push, Discord webhooks, the bot, the public API foundation and recaps. Enforced by the `ISensitiveData` type not being injectable in those projects' builders (they take `PlayerBaseDto` after calling `Redact(.., SensitiveGrants.None)` in one shared helper `PublicPlayer.From(dto)`), and by a test.
4. Interpreting the timestamps: `ShieldEndtime` and `BurnEndtime` are API epoch values. The unit (seconds or milliseconds) is detected once by magnitude: a value above 10^11 is read as milliseconds, else seconds. A value in the past or zero means "none". A value more than `sensitive.max_future_days` (default 30) ahead is treated as bad data and ignored. The detection and the cap are covered by unit tests with recorded samples.
5. "Data as of" must be shown next to any shield state (the stored copy's `DataTime`), because shields drop and renew. If the copy is older than `sensitive.shield_max_age_minutes` (default 60) the UI shows "may have changed" instead of "active" (S4 and S5 own the wording; S1 supplies `ShieldState.IsFresh(now)`).
6. Admin: Feature access page has the bulk action "Apply to all shield/burn keys". With `verified|plan:supporter` on those keys the tier gate works with no code change.

### 6.8 Per-user rate keys (F7)

New helper in `Features/Access/RateKey.cs`:

```csharp
public readonly record struct RateKey(string Value, bool IsUser, string Address, int PlanMultiplierPercent);
public static class RateKeys { public static RateKey For(HttpContext http); }
```

- `For` reads the principal only (no database): signed-in site account gives `u:{userId}`, else `ip:{address}`. The plan multiplier comes from an in-memory snapshot (`PlanRateSnapshot`: user id to multiplier for users with an unexpired non-default `user_plans` row, honouring `starts_utc` and `ends_utc`; refreshed on plan changes and every 60 s; a user not in the snapshot gets the default plan's value, 100). This keeps the partition function database-free, as the file's comment requires.
- `LiveApiRateLimiting.MinuteLimiter` becomes a chained pair for signed-in users: the user bucket at `limit * multiplier / 100` and an IP ceiling bucket at `limit * rate.ip_ceiling_multiplier` (default 5), so one person with many accounts is still capped per address. Anonymous visitors keep one IP bucket.
- The limit stays part of the partition key (existing trick), so saving a setting takes effect at once.
- Applies to the global limiter and the `live-api`, `stored-suggestions` and `refresh-status` policies. The `images` policy stays by IP (images are loaded by anonymous browsers and link bots).
- **Preview limit.** It cannot be its own named policy: an endpoint has one `[EnableRateLimiting]` policy, and the player, alliance, kingdom and KvK controllers already use `live-api`. So the `live-api` partitioner applies `preview.per_ip_per_minute` (key prefix `preview|`) when the visitor is anonymous, the endpoint carries `PreviewableAttribute(key)`, and the audience of `key` is `preview`. It reads the audience through a new synchronous `FeatureAccessStore.TryGetCached(key, out audience)` (memory only; when the cache is cold it uses the normal live-api limit). The partitioner stays database-free.
- `VisitorKey.For` stays for the visitor lane and daily caps; `RateKeys.For` reuses its owner-exempt rule (owner: no limit).

### 6.9 Domain events (new)

All implement `IDomainEvent` (`OccurredUtc`). Published through `IDomainEventPublisher`.

| Event | Raised by | Handled by |
|---|---|---|
| `GovernorLinked(UserId, GovernorId)` | `GovernorLinkStore.LinkAsync` | `MeSnapshotCache`; S6 `NotifyOnGovernorLinked` (welcome) |
| `GovernorUnlinked(UserId, GovernorId)` | `UnlinkAsync`, `LinkAsync` when it replaces another ID, `ApproveAsync` (loser) | `MeSnapshotCache`; S6 `CancelOnGovernorUnlinked` (drops queued receipts for that governor). Verification is not revoked (section 5.1). |
| `GovernorVerified(UserId, GovernorId, Method)` | `GrantAsync` | `MeSnapshotCache`; S6 `NotifyOnGovernorVerified` |
| `GovernorVerificationRevoked(UserId, GovernorId, Reason)` | `RevokeAsync` | `MeSnapshotCache` |
| `PlayerOptedOut(GovernorId, Source)` | `PlayerRemovals.AcceptAsync` | `MeSnapshotCache`, search suggest cache; S4 `IntelOptOutHandler`; S5 `KvkPrepRanksOptOutHandler`; S6 `CancelOnPlayerOptedOut` |
| `PlayerOptOutReverted(GovernorId)` | `UndoAsync` | `MeSnapshotCache` (S4, S5: nothing; deleted data is not restored) |
| `EligibilityRuleChanged(ActionKey)` | admin save | rule cache |
| `UserLocaleChanged(UserId)` | `user_locale` save | `MeSnapshotCache` |

(`RemovalRequested` already exists and is unchanged; S6 notifies the owner on it. The canonical list of every Q1 event and its handlers is in `2026-12-06-q1-index.md`.)

### 6.10 Background jobs

None new. `MeSnapshotCache` is event-driven. One small job, `GovernorVerificationSweep` (hourly, setting `me.sweep.enabled`, default on): revokes (`claimed-away`) active verification rows whose governor ID is now linked to a **different** account (safety net if a store path missed the rule) and logs the count. Rows of IDs that are simply unlinked are left alone, so linking back restores them. It never calls the API.

---

## 7. MightPulse usage and quota

| Item | Endpoint | Parameters | How often | Estimated daily cost |
|---|---|---|---|---|
| Me context | none (reads the stored copy `player:governor:{id}`) | none | per request, memory-cached | 0 |
| Preview pages | none (`StoredOnly`) | none | per request | 0 |
| Role freshness | existing: `SnapshotJob` already refreshes every linked governor daily (`GovernorLinkStore.AllGovernorIdsAsync`) through the normal background lane | `GET /players/{id}` base, `max_age` per existing policy | once per linked account per day | Existing line: "N linked accounts" calls/day (about 1 per linked account). S2's quota planner (J5) must list this as the "Me freshness" line. No new calls. |
| Eligibility scope check | none by default; the caller passes `Facts` from a look-up it already made, otherwise the stored copy | none | per decision | 0 |

Stale fields `online`, `last_active_at`, `last_login` are not used. `shield_endtime`, `burn_endtime`, `x`, `y`, `alliance.rank` come from the existing player call and are stored already.

When MightPulse is down: Me still works from stored copies; role may be `Unknown`/stale; eligibility follows `on_unknown`.

---

## 8. Admin settings

New settings (all registered in S2's settings catalog, `SettingDef` list `MeSettings`, keys follow the catalog rule: lower case, dotted, words joined by `_`; edited on the named admin page and on All settings). Nothing is hardcoded: the officer rank, cache times, limits and every rule are here.

| Key | Admin page | Type | Default | Meaning |
|---|---|---|---|---|
| `me.officer_min_rank` | Settings → Members | int 1..5 | 4 | Lowest alliance role that counts as officer. |
| `me.officer_methods` | Settings → Members | list of claim / rename-code / screenshot / owner | `claim,rename-code,owner` | Verification methods strong enough for officer gates and `min_role` eligibility rules. |
| `me.rank_map` | Settings → Members | map int to R1..R5 | empty | Override if the API's raw rank numbers differ. |
| `me.stale_hours` | Settings → Members | int 1..720 | 72 | A player copy older than this marks `DataStale`. |
| `me.cache_seconds` | Settings → Members | int 0..600 | 60 | Per-user Me snapshot lifetime. 0 turns it off. |
| `me.default_time_zone` | Settings → Members | IANA id | `UTC` | Time zone for users who have none. |
| `me.device_hint.enabled` | Settings → Members | bool | on | Remember a governor ID on the device for prefill. |
| `me.sweep.enabled` | Settings → Members | bool | on | Hourly verification safety sweep. |
| `preview.per_ip_per_minute` | Settings → Limits | int 1..600 | 30 | Preview request limit per address (applied inside the `live-api` partitioner, section 6.8). |
| `preview.max_verdicts` | Settings → Members | int 0..5 | 3 | Verdict lines on a preview. |
| `preview.indexable` | Settings → SEO/Members | bool | off | Let search engines index previews. |
| `rate.ip_ceiling_multiplier` | Settings → Limits | int 1..20 | 5 | Address ceiling for signed-in users, times the normal limit. |
| `privacy.auto_accept_verified` | Members → Privacy requests (S8 renames the Removals page) | bool | on | A verified holder's opt-out is accepted at once. |
| `privacy.auto_accept_methods` | Members → Privacy requests | list of claim / rename-code / screenshot / owner | `claim,rename-code,owner` | Verification methods that may opt out instantly (others wait for the owner). |
| `privacy.surface.<surface>` (e.g. `privacy.surface.board`) | Members → Privacy requests | `drop`/`mask` | see 6.6 | What each list does with an opted-out player (only Board and Roster are editable). |
| `sensitive.shield_max_age_minutes` | Settings → Members | int 1..1440 | 60 | Older copies show shield status as "may have changed". |
| `sensitive.max_future_days` | Settings → Members | int 1..365 | 30 | Shield/burn end times further ahead are ignored as bad data. |
| feature audience per key | Members → Feature access | grammar (6.2) | catalog default | Who may use each feature. New levels: Officers, Verified, Preview, plus "or plan". |
| plan `rate_multiplier_percent` | Members → Plans | int 50..1000 | 100 (supporter 200) | Multiplies a user's rate limits. |
| eligibility rule per action | Members → **Eligibility** (new page) | row fields from 5.4 | seed table | Level, scope, role, unknown-data policy, alliance list for each action. |

New admin page **Members → Eligibility** (`/admin/eligibility`, owner policy, POSTs audited): a table with one row per action (name, enabled, own level, others level, scope, min role, on unknown, alliance tags), a "Preview this rule" box (type a governor ID and pick "as a visitor / as a linked / as a verified user" to see the decision and reasons), and a save per row. Nav id `eligibility`, label key `Admin.Tab.Eligibility`. S8 decides its final place in the restructured admin; S1 adds it under Members.

Admin Feature access page changes are in section 4.5.

---

## 9. Access and privacy

- **Feature keys:** section 6.3. Every key has a group, previewable flag, sensitivity and default.
- **Audiences:** everyone, preview, signed-in, verified, officer, owner, off, plus "or plan". Preview exists only for previewable keys.
- **Tier-ready:** `|plan:supporter` on any key. The `supporter` plan exists; L1 later adds Ko-fi/Patreon assignment into `user_plans` (no gate change). Rate multipliers are per plan.
- **Preview:** read-only, stored data only, no sensitive data, limited rate, noindex by default.
- **Opt-out:** facade plus coverage test (6.6); instant for verified holders; surfaces with no user context always drop.
- **Sensitive data:** location and shield/burn through `ISensitiveData`; no sensitive fields in anything built without a user context.
- **Device hint:** governor ID only, stays in the browser, never sent before a form submit, clearable.
- **Public repo:** no keys or secrets here. Plan and rule values are admin data.
- **Audit:** every admin save (audience, eligibility rule, bulk shield action, verification grant) goes through the existing `[Audit(...)]` filter with names `access.save`, `access.bulk-shield`, `eligibility.save`, `verification.grant`, `verification.revoke`.

---

## 10. Edge cases and failure handling

| Case | Behaviour |
|---|---|
| MightPulse down, no stored copy of my player | Me shows the linked ID only, `DataStale=true`, role `Unknown`. Officer features need a known role, so they show `NeedsRole`-style "We cannot read your role right now" (reason `DataUnknownDenied` for rules with `on_unknown=deny`). |
| Stored copy old | `DataStale` chip "Role as of N days ago". Gates still use the last known role (no sudden lockout); the owner can lower `me.stale_hours` impact by setting rules to `deny`. |
| Governor renamed | Me reads the nickname from the next stored copy. Verification is by ID, so it survives a rename. |
| Governor transfers kingdoms | `OwnKid` changes with the next copy. If the user had chosen a personal home, `MovedSinceChosen` shows "Your player moved to kingdom {0}. Follow it?" once; the choice is never changed silently. |
| Player leaves the alliance or is demoted | Role changes at the next copy (at most one day, from the daily snapshot). Officer gates follow. |
| Claim approved moves the ID | The old holder loses the link and the verification row (`claimed-away`); their Me clears on the event. |
| Account links a new ID | The old pair stops counting; the new ID starts at Linked until verified. |
| Opted-out player is signed in | Link works, name and alliance not stored, `OptedOut=true`; Home "You" shows the opted-out banner; eligibility still allowed for actions that do not need the stored copy. |
| Two accounts, one governor | Unchanged: link is unique; the second uses a claim. |
| Rule row missing or deleted | Fails closed (`ActionOff`). A startup check logs a warning and the admin page shows a red row. |
| Unknown or malformed audience in storage | Treated as `owner` (fails closed) and logged; the admin page shows it in red. |
| Preview requested for a key that is not `preview` | Wall behaviour as today (sign-in). |
| Preview for an unknown player | `NotStored` message, no fetch. |
| Spoofed forwarded headers | Rate keys use the connection address set by the trusted-proxy middleware only (existing). |
| Many accounts from one address | IP ceiling bucket applies (`rate.ip_ceiling_multiplier`). |
| Shield timestamp unit wrong | Magnitude rule plus the future cap; garbage is ignored, never shown as active. |
| Cache after save | Feature audience, eligibility rules and Me snapshots drop on their events; other nodes within 60 s (existing node-cache pattern). |
| Language change while signed in | Cookie and `user_locale` both set; a new device picks up the saved culture. |

---

## 11. Acceptance checks and test plan

### Acceptance checks

- A signed-in user with a linked governor sees prefilled governor ID, nickname and alliance tag on the sign-up and Advisor forms.
- `IMeAccessor.GetAsync` makes no MightPulse call and at most one DB round per store when the memory snapshot is cold.
- Role parsing: label "R4" gives R4; label missing and rank 5 gives R5; rank 9 gives Unknown; `me.rank_map` overrides.
- A verified user sees "Verified"; relinking to another ID drops it to Linked; linking back restores it; the hourly sweep leaves that row alone. When another account is granted verification for the same ID, the first row is revoked (`superseded`).
- The backfill gives every account with an approved claim on its current link a verification row.
- With `giftcodes.claim-all` at default, a linked-only user is refused with reason `NotVerified` and next step Verify; a verified user passes. Home card and `/giftcodes/me` show the same answer.
- `giftcodes.register` with scope `home-kingdom` refuses a player from another kingdom with `OutOfScopeKingdom`; with MightPulse down it allows with `Unverified=true`.
- Feature audience `verified|plan:supporter`: a verified user passes; an unverified user with the supporter plan passes; an unverified user without it sees `NeedsVerification` plus "Or get the Supporter plan."
- Level `preview` is rejected on a key that is not previewable.
- With `player.lookup` at `preview`, an anonymous `GET /players/search?q=..` and `/players/compare` get the sign-in gate page (not the full action, no MightPulse call).
- With `RequireSignIn` on and `player.lookup` at `preview`, `/og/player/{id}.png` returns the real card, not the default image.
- A user verified only by `screenshot` passes a `verified` gate but gets `NeedsRole` on an `officer` gate and a pending (not instant) opt-out; the same user verified by `rename-code` passes both.
- `owner|plan:supporter` and legacy `plan:supporter`: anonymous gets the sign-in gate, a free user the plan gate, a supporter is allowed (no 404).
- With `RequireSignIn` on and `player.lookup` at `preview`, an anonymous `GET /players/{id}` returns 200 with the preview, `noindex`, correct `og:image`, and zero MightPulse calls; a signed-in user gets the full page; with the key at `signed-in` the anonymous visitor is redirected to sign-in as today.
- Preview HTML never contains roster rows, coordinates or shield/burn.
- An opted-out player is absent from search, suggestions, boards (masked per setting), rosters (masked), compare, targets, sign-up lists, share cards, recaps, notifications and the bot (tests per surface that exists; stub tests for surfaces that arrive later are in their own specs).
- A verified holder's opt-out with `privacy.auto_accept_verified` on is accepted at once with `source='self'` and stored copies are deleted; an unverified requester stays pending.
- Shield/burn: a user below the key's audience gets a profile HTML without shield text and without the timestamps in any serialized state; share cards and feeds never carry them.
- Two signed-in users behind one IP each get their own bucket; an anonymous visitor shares the IP bucket; a supporter's limit is doubled; the IP ceiling still caps many accounts from one address.
- Arabic strings exist for every new key; the ladder and preview render RTL without clipped text.

### Test plan

- **Unit:** audience parser and evaluator (full matrix of 6.2, including legacy `plan:<key>`, deleted plan, malformed); role parsing; shield unit detection and caps; `IEligibility` for every reason and `on_unknown`; rate key and multiplier; `PlayerPrivacy.FilterAsync` drop/mask; verification validity rule.
- **Integration (test DB `kingshot_test`, per project memory):** migrations including backfill; `GovernorClaimStore.ApproveAsync` revoking the loser; `SiteAccessHandler` preview path with the wall on and off; limiter chain; `PlayerRemovals` self-accept; resource-key coverage test (every catalog key has English and Arabic name and description; every table is classified in `DataReset`).
- **Architecture:** `PrivacyCoverageTests` (all `[ListsPlayers]` types take `IPlayerPrivacy`; the known listing classes carry the attribute); `PublicPlayer` surfaces cannot reference `ISensitiveData`.
- **Journey (Playwright via the browser pane, test DB):** signed-out link to a player with the wall on sees the preview, signs in, lands on the same page in full; link, claim, verify, claim-all; owner changes the shield key to `verified|plan:supporter` and a verified player sees it, an unverified one does not; opt out as a verified holder and confirm the player disappears from search.
- Run with `--artifacts-path .testbuild` and `MaxParallelThreads=2` (project memory).

---

## 12. Delivery: ordered PRs (one per feature; stacked where migrations chain)

| # | PR | Size | Depends on | Notes |
|---|---|---|---|---|
| 1 | Verification store: `governor_verifications` + backfill, `IGovernorVerification`, claim and unlink hooks, events | M | none | Migration 0052. |
| 2 | Me context: `IMeAccessor`, `MeContext`, `user_locale`, locale endpoint, device hint script, ladder partial, Account banner | L | 1 | Migration 0054. Replaces direct `links.GetAsync` reads in Home and Gift codes `/me`. |
| 3 | Audience grammar + gates: parser, evaluator, new `FeatureGate` cases, `_FeatureGate` text, catalog metadata and the new keys, admin Feature access changes | L | 2 | Widens `feature_access.audience`. Existing pages behave the same. |
| 4 | Eligibility rule: `IEligibility`, `eligibility_rules` + seed from old settings, admin Eligibility page, switch of `GiftCodePlayers.MayRegister`, `HomeClaimService`, `GiftCodesController.Me`, `SignupService.MayTakePartAsync` | L | 2 | Sibling S7 builds its UI on this; PR 4 must land before S7's gift-code and sign-up PRs. |
| 5 | Remove the four old gate settings after one release (`GiftRedeemWhoMayRegister`, `GiftRedeemAllianceTags`, `EventSignupWhoMay`, `EventAllianceTags`) | S | 4 | Follow-up cleanup. |
| 6 | Per-user rate keys + plan multiplier + preview limit inside the `live-api` partitioner (`FeatureAccessStore.TryGetCached`) | M | 3 | Migration 0066 adds `plans.rate_multiplier_percent`. |
| 7 | Opt-out facade: `IPlayerPrivacy`, `[ListsPlayers]`, move the 14 call sites, coverage tests, `source` columns, receipt token (`IOptOutService`, `RemovalReceipt`), self-service accept (strong methods only), events | L | 1 | Migration 0055. Behaviour-preserving. S8-e builds on it. Resized from M at review: 14 call sites plus receipts plus tests. |
| 8 | Preview: `[Previewable]`, wall rule, filter preview path (only on `[Previewable]` endpoints) with `StoredOnly` around the action and `PreviewStoredOnlyResultFilter` around rendering, `PreviewContent`, `_PreviewPanel`, unfurl tags, share-card gate accepting `preview` (also behind the wall); wired onto player, alliance, kingdom and KvK matchup pages with a minimal model (sibling specs enrich) | M | 3, 6, 7 | Needs S2 `IInsightEngine` for verdict lines; ships first with none if S2 is late. |
| 9 | Sensitive data: `ISensitiveData`, move `player.location` stripping, shield/burn state and keys, bulk admin action, tests | S | 3 | S4 and S5 consume it. |

Order of merge: 1, 2, 3, then 4, 6, 7 in parallel, then 8, 9, then 5. In the global order (`2026-12-06-q1-index.md`) these are S1-1 to S1-9; PR 3 is 0061 and PR 4 is 0062. The owner merges (merge deploys).

---

## 13. Owner check

None. Every design call above (officer rank 4, default limits, preview contents, instant opt-out for verified holders, seed rules) is a setting the owner can change in admin after launch.

## Appendix: interfaces siblings call

| Interface | Provided by | Used by |
|---|---|---|
| `IMeAccessor`, `MeContext`, `MePrefill` | S1 | S3 (shell chip, Home), S4, S5, S6 (time zone, role), S7, S8 |
| `IEligibility`, `EligibilityActions`, `EligibilityDecision` | S1 | S7 (codes, sign-ups), S8 (verification prompts) |
| `IAccessService.GateAsync`, new `FeatureGate` cases, `[RequireFeature]`, `[Previewable]`, `PreviewContent` | S1 | all page specs |
| `ISensitiveData`, `SensitiveGrants`, `ShieldState` | S1 | S4, S5 |
| `IPlayerPrivacy`, `[ListsPlayers]`, `PrivacySurface` | S1 | S2 (insight loader), S3 (search), S4, S5, S6, S7, S8 |
| `IGovernorVerification` (`GrantAsync(userId, governorId, method, sourceClaimId?)` idempotent upsert, `RevokeAsync`, `IsVerifiedAsync`, `GetAsync`; section 6.1a) | S1 | S8 (M1 rename-code and screenshot grants, Users buttons) |
| `IOptOutService.RequestAsync` returning `RemovalReceipt(RequestId, Token)`, `UndoAsync` (section 6.6) | S1 | S8 (M2 receipts, `/account/privacy`) |
| Feature-key table (section 6.3), `events.signups` previewable | S1 | all; S7 sign-up preview |
| `RateKeys.For` | S1 | S6 (push endpoints), any new limiter policy |
| Expected from S2 | `IInsightEngine` (verdict lines for previews), quota planner line "Me freshness" | S1 |
| Expected from S3 | Shell model carries `MeChip`; PR template line for `[ListsPlayers]` | S1 |
