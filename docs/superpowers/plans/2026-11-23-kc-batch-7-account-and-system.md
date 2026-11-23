# Kingdom Command, Batch 7: Account, sign-in, claim, plans, privacy, status, error and gate pages — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Redesign every account and system page (sign-in, account, claim, e-mail-in-use, plans, privacy, delete data,
remove player, 404, 429, 500, feature-gate page and the blocked-IP 403) in the Kingdom Command look, keeping every
function, hook and gate.

**Architecture:** Views only, plus one small query change: the account's claims list becomes a database-paged list
(it is hard-coded to `take 10` today). Each page gets a `kc-hero` or `kc-panel` header and `kc-fold` secondary
sections; destructive actions (remove a sign-in method, delete account) become a two-step `kc-fold` with
`kc-btn--danger`. The 403 page for blocked addresses moves out of an inline string in `IpBlockMiddleware` into a small
testable renderer that stays self-contained (inline CSS, no site files: the site may be what is being blocked).

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper/MySQL, vanilla CSS, xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 6.5, 6.7, 8; Appendix A "7").

## Global Constraints

- Worktree `.claude/worktrees/kc-account`, branch `feature/kc-account`. Stacks on batch 1b (the pager must exist).
  **Do not start Task 2 until `Kingshot_Utils.Paging.PageRequest`, `Paged<T>`, `PagerVm`, `Views/Shared/_Pager.cshtml`,
  `kc-fold` and `SiteSettings.ListPageSize` exist** (rebase onto the 1b branch). Never merge; never push without being told.
- This batch only **consumes** the batch 1b pager, `kc-fold` and `ListPageSize`; it builds none of them and invents no
  page-size number.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2`.
- CSS: all new CSS goes in `site.css` inside ONE block at the end of the file:
  `/* ==== kc batch 7: account and system ==== */ … /* ==== end kc batch 7 ==== */`. Class names this batch adds are
  prefixed `kc7-`. No raw hex colours in it (tokens only: `--ks-*`), no new JS libraries, no jQuery, no `site.js` change.
- Strings: only in `Resources/SharedResource.resx` and `SharedResource.ar.resx`, inside one block at the end delimited
  `<!-- kc batch 7 -->` … `<!-- end kc batch 7 -->`. New keys are prefixed `Kc7.`. Existing keys keep working.
- Keep every `data-*` hook, form `action`, form field `name`, element `id` (`acct-player`, `acct-home`, `acct-claims`,
  `acct-plan`, `acct-logins`, `acct-link`, `acct-delete`, `signin-title`, `plan-name-<id>`) and anchor that tests or
  redirects use. Hooks are listed in the checklist at the bottom.
- Quality bar (spec 8): 390px and 1280px, English and Arabic (RTL), AA contrast, 44px targets, visible focus, reduced
  motion honoured. Numbers, ids and codes (`.num`, `dir="ltr"`) stay LTR.
- No hard-coded limits: the only list that grows (claims) uses `SiteSettings.ListPageSize`.

## Lists on these pages and how each is bounded (spec 6.7)

| Page | List | Bound |
|---|---|---|
| Account | Sign-in methods | Fixed and short: at most the number of configured providers. No pager. |
| Account | "Add a sign-in method" buttons | Same: configured providers. |
| Account | Governor claims (the signed-in user's own) | **Paged in SQL**, `LIMIT @Size OFFSET @Offset` + `COUNT(*)`, param `claims`, size `ListPageSize`; replaces the hard-coded `take 10`. Inside a `kc-fold`. |
| Account | "Moved away" notices | Already windowed by `ClaimNoticeDays`; additionally `LIMIT @Size` with `ListPageSize` (first page only, no pager). |
| Plans | Plan cards | Owner-defined, short list; no pager. Each plan's perk list is a `kc-fold` (static catalog `FeatureCatalog.All`, no query). |
| Privacy, Delete data | Fixed text lists | No pager. |
| Status, Error, Gate, 403 | none | – |

*Planner's call:* the claims fold opens when any claim is `Open`, when `?claims=` is present, or when `?r=claimed` or
`?r=withdrawn`; otherwise it starts closed. The count chip is the `COUNT(*)` (cheap, user-scoped), the rows are the
paged query. No heavy section here is closed-and-expensive, so no `?open=` fragment endpoint is needed.

## Review Focus

1. **Arabic account page**: headings use Reem Kufi, danger fold and chevrons mirror, ids and the claim code stay LTR.
   Pinned in Task 8 screenshots and Task 3 (`dir="ltr"` assertions).
2. **User with more claims than one page**: first page shows `ListPageSize` rows, "Rows 1–N of M", the pager links
   work without JS and keep other query parameters. Pinned in Task 2.
3. **Last sign-in method**: no Remove button at all (not just disabled), the explanation stays. Pinned in Task 3.
4. **Blocked address with a custom owner message containing HTML or Arabic**: message is encoded, page still dark,
   `data-ip-blocked` present, status 403, `Cache-Control: no-store`. Pinned in Task 7.
5. **Feature gate with no sign-in provider enabled**: the notice stays, the sign-in link is dropped. Pinned in Task 7.

---

### Task 1: Strings block (English and Arabic)

**Files:**
- Modify: `Kingshot-Utils/Resources/SharedResource.resx`, `Kingshot-Utils/Resources/SharedResource.ar.resx` (append the
  block just before `</root>`).
- Test: `Kingshot-Utils.Tests/Localization/Kc7ResourceTests.cs` (new).

**Interfaces:**
- Produces these resource keys (each used by a later task by exact name). `{0}` placeholders keep their order.

| Key | English | Arabic |
|---|---|---|
| `Kc7.Account.Eyebrow` | Your account | حسابك |
| `Kc7.Account.Summary.Player` | Player | اللاعب |
| `Kc7.Account.Summary.Home` | Home kingdom | المملكة الرئيسية |
| `Kc7.Account.Summary.Plan` | Plan | الخطة |
| `Kc7.Account.Summary.NotSet` | Not set | غير محدد |
| `Kc7.Account.Danger.Title` | Danger zone | منطقة الخطر |
| `Kc7.Account.Unlink.Ask` | Remove {0}? | إزالة {0}؟ |
| `Kc7.Account.Unlink.Body` | You will no longer be able to sign in with it. You can add it again later. | لن تتمكن من تسجيل الدخول بها بعد الآن. يمكنك إضافتها مجددًا لاحقًا. |
| `Kc7.Account.Unlink.Confirm` | Yes, remove {0} | نعم، أزل {0} |
| `Kc7.SignIn.Tagline` | Sign in to keep your player, home kingdom and plan on every device. | سجّل الدخول لتحتفظ بلاعبك ومملكتك الرئيسية وخطتك على كل أجهزتك. |
| `Kc7.SignIn.NoPassword` | No password to make up. We never see your provider's password. | لا كلمة مرور لتبتكرها. لا نطّلع أبدًا على كلمة مرور مزوّدك. |
| `Kc7.Claim.Step` | Step {0} | الخطوة {0} |
| `Kc7.Plans.YourPlan` | Your plan | خطتك |
| `Kc7.Plans.SignInHint` | Sign in to see which plan you are on. | سجّل الدخول لمعرفة خطتك الحالية. |
| `Kc7.Plans.UnlocksCount` | Unlocks {0} | تتيح {0} |
| `Kc7.Privacy.Summary.Title` | The short version | باختصار |
| `Kc7.Privacy.Summary.Body` | We store only what sign-in needs, and you can delete all of it yourself, any time. | نخزّن فقط ما يحتاجه تسجيل الدخول، ويمكنك حذفه كله بنفسك في أي وقت. |
| `Kc7.Delete.Irreversible` | This cannot be undone. | لا يمكن التراجع عن هذا. |
| `Kc7.Status.Code` | Error {0} | خطأ {0} |
| `Kc7.Status.NotFound.Players` | Search players | ابحث عن لاعب |
| `Kc7.Gate.Locked` | Limited | محدود |

- [ ] **Step 1: Failing test** `Kc7ResourceTests`: reads both resx files (repo root via the `RepoRoot` pattern in
  `Js/SiteJsReloadCapTests.cs`), parses `<data name=…>`; asserts every key in the table above exists in both files,
  Arabic values are non-empty and contain at least one Arabic letter (`\p{IsArabic}`), `{0}` appears in the same keys
  in both languages, and the block markers `<!-- kc batch 7 -->` and `<!-- end kc batch 7 -->` each occur once in both.
  Put the key list in the test as a `string[]`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~Kc7ResourceTests`; expect FAIL.
- [ ] **Step 3:** Add the keys inside the delimited block, format `<data name="…" xml:space="preserve"><value>…</value></data>`.
- [ ] **Step 4:** Re-run it plus `FullyQualifiedName~LocalizationTests`; expect PASS.
- [ ] **Step 5:** Commit `Strings for batch 7 account and system pages`.

### Task 2: Paged claims query and account model

**Files:**
- Modify: `Kingshot-Utils/Accounts/GovernorClaims.cs` (store; `ForClaimantAsync` at ~line 135, `MovedAwayFromAsync` ~143),
  `Kingshot-Utils/Controllers/AccountController.cs` (Index action ~lines 195-207, `AccountModel` ~463-490).
- Test: `Kingshot-Utils.Tests/Accounts/AccountClaimsPagingTests.cs` (new).

**Interfaces:**
- Consumes (from batch 1b): `Kingshot_Utils.Paging.PageRequest` (`PageRequest.From(int? page, int size)`, `Offset`,
  `Size`), `Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)`, `SiteSettings.ListPageSize` (int).
- Produces:
  - `Task<Paged<GovernorClaim>> GovernorClaims.ForClaimantPagedAsync(long userId, PageRequest page, CancellationToken ct = default)`:
    `… WHERE c.claimant_user_id = @userId ORDER BY c.created_utc DESC, c.id DESC LIMIT @Size OFFSET @Offset` plus
    `SELECT COUNT(*) FROM governor_claims WHERE claimant_user_id = @userId`.
  - `MovedAwayFromAsync(long userId, DateTime since, int take, CancellationToken ct = default)` gets `LIMIT @take`
    (new `take` parameter; the one caller passes `ListPageSize`).
  - `AccountModel.ClaimsPage` : `Paged<GovernorClaim>` (init, default empty `new Paged<GovernorClaim>([], 1, 1, 0)`);
    `AccountModel.Claims` becomes `=> ClaimsPage.Items` so the old view code still compiles.
  - `Index` action gains `int? claims` query parameter (`[FromQuery(Name = "claims")] int? claimsPage`).
  - Remove the old `ForClaimantAsync(userId, take)` only if nothing else calls it (grep first; keep it otherwise).

- [ ] **Step 1: Failing tests** in `AccountClaimsPagingTests` (seed claims with the helpers `GovernorClaimTests.cs` uses):
  - `Claims_are_paged_in_the_query`: 12 claims for one user, `PageRequest.From(2, 5)` → `Items.Count == 5`,
    `Total == 12`, `Pages == 3`, items are the 6th–10th newest.
  - `Last_page_is_short`: `PageRequest.From(3, 5)` → 2 items.
  - `Page_beyond_the_end_is_empty_not_an_error`: `From(99, 5)` → `IsEmpty`, `Total == 12`.
  - `Only_the_users_own_claims_are_counted`: another user's claims excluded from items and total.
  - `MovedAway_is_capped`: 4 moved-away rows, `take: 2` → 2 rows.
  - Page: with `ListPageSize = 2` saved in settings and 5 claims, signed-in `GET /account` contains exactly 2
    `data-claim="` occurrences and the text `Rows 1–2 of 5` (use the pager's rendered range text from 1b);
    `GET /account?claims=2` contains the next 2.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~AccountClaimsPagingTests`; expect FAIL.
- [ ] **Step 3:** Implement the signatures above. The controller reads `(await settings.GetAsync()).ListPageSize` (the
  `s` already loaded) and builds `PageRequest.From(claimsPage, s.ListPageSize)`.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~AccountClaimsPagingTests|FullyQualifiedName~GovernorClaimTests|FullyQualifiedName~AccountPageTests"`; expect PASS.
- [ ] **Step 5:** Commit `Account claims are paged in the database`.

### Task 3: Account page (`Views/Account/Index.cshtml`)

**Files:**
- Modify: `Kingshot-Utils/Views/Account/Index.cshtml`, `Kingshot-Utils/wwwroot/css/site.css` (batch 7 block).
- Test: `Kingshot-Utils.Tests/Accounts/AccountPageRedesignTests.cs` (new); existing `AccountPageTests`,
  `GovernorLinkTests`, `GovernorClaimTests`, `PersonalHomeTests` must stay green unchanged.

**Interfaces:**
- Consumes: `AccountModel` (Task 2), `_Pager` with `PagerVm.For(Model.ClaimsPage, "claims")`, `kc-hero`, `kc-panel`,
  `kc-fold`/`kc-fold-head`/`kc-fold-body`, `kc-chip`, `kc-btn`, `kc-btn--danger`, `kc-btn--ghost`, `_Avatar`,
  `_ProviderMark`, `_ProviderButton`, resource keys from Task 1.
- Produces CSS classes (all in the batch 7 block): `kc7-acct` (page wrapper, max-inline-size 44rem, grid gap 16px),
  `kc7-summary` (3-column grid of `kc-chip`-like facts under the hero, 1 column under 480px), `kc7-fold-danger`
  (`kc-fold` modifier: border `--ks-enemy`, summary text `--ks-enemy-text`, danger button inside),
  `kc7-login` (row: provider mark + name + tags left, actions right; stacks under 480px).

Page layout, top to bottom (every section keeps its existing id and `aria-labelledby`):
1. `<section class="kc-hero kc7-acct-hero">`: avatar, `h1.page-title` display name, email + verified tag, eyebrow
   `Kc7.Account.Eyebrow`; `.kc7-summary` row with three facts: player (linked id as `.num` link, else `Kc7.Account.Summary.NotSet`),
   home kingdom (`Kid · Tag` or the site home or NotSet), plan name (+ end date as in the old view).
2. Notices (`data-account-done`, `data-account-error`), unchanged markup.
3. **Your player** `<section id="acct-player" class="kc-panel" data-account-player=…>` — top task, always open: moved-away
   notices, held notice with claim link, linked line, the save form (`kc-btn`), clear form (`kc-btn--ghost`).
4. **Home kingdom** `<section id="acct-home" class="kc-panel" data-account-home=…>` — same fields and forms.
5. **Claims** (only when `Model.ClaimsPage.Total > 0`): `<details id="acct-claims" class="kc-panel kc-fold" data-account-claims>`,
   `<summary class="kc-fold-head">` title + `kc-chip` with `Total`; `open` per the Planner's call above; body = the
   `ul.acct-claims` rows (`data-claim`, `data-claim-status`, `data-claim-code` in `.kc-code`, withdraw form) then
   `<partial name="_Pager" model="PagerVm.For(Model.ClaimsPage, "claims")" />`.
6. **Plan** `<section id="acct-plan" class="kc-panel" data-account-plan=…>` — plan name, end date/default text, "see all plans" link.
7. **Sign-in methods** `<section id="acct-logins" class="kc-panel">` — each `li.kc7-login[data-login]`; "Make primary"
   form as `kc-btn--ghost`; **Remove**: when `canUnlink`, a nested
   `<details class="kc-fold kc7-fold-danger">` whose summary is the `Account.Unlink` button text ("Remove"), body =
   `Kc7.Account.Unlink.Ask` (provider), `Kc7.Account.Unlink.Body`, and the unchanged POST form
   `action="/account/unlink/@login.Provider"` with a `kc-btn kc-btn--danger` submit labelled `Kc7.Account.Unlink.Confirm`.
   When `!canUnlink`: no Remove control at all, keep `Account.Unlink.Last` text.
8. **Add a sign-in method** `<section id="acct-link">` unchanged logic, `.provider-list`.
9. **Danger zone** `<section id="acct-delete">`: `h2` `Kc7.Account.Danger.Title`, then
   `<details class="kc-panel kc-fold kc7-fold-danger">` summary `Account.Delete.Open`, body `Account.Delete.Warning` +
   `Kc7.Delete.Irreversible` + the unchanged form `action="/account/delete"` with `kc-btn kc-btn--danger` labelled `Account.Delete.Button`.
   Danger fold is always closed on load.

- [ ] **Step 1: Failing tests** in `AccountPageRedesignTests` (signed-in `UserSession` like `AccountPageTests` uses):
  - `Page_is_a_hero_then_panels`: html contains `kc-hero`, and `id="acct-player"`, `id="acct-home"`, `id="acct-plan"`,
    `id="acct-logins"`, `id="acct-delete"`; the position of `acct-player` < `acct-home` < `acct-logins` < `acct-delete`.
  - `Remove_is_a_two_step_danger_fold`: with two linked providers, the markup between `data-login="Google"` and the next
    `</li>` contains `kc7-fold-danger`, `action="/account/unlink/Google"`, `kc-btn--danger`, and the form is inside a `<details`.
  - `Last_login_has_no_remove_control`: one provider → no `/account/unlink/`, no `kc7-fold-danger` inside `acct-logins`,
    still contains the `Account.Unlink.Last` English text ("cannot be removed").
  - `Delete_is_closed_and_confirmed`: `acct-delete` section contains `kc7-fold-danger`, `action="/account/delete"`,
    `kc-btn--danger`, and the `<details` tag has no `open` attribute.
  - `Claims_fold_hidden_without_claims` (no `data-account-claims`) and `Claims_fold_open_with_an_open_claim`
    (`<details id="acct-claims"` contains ` open`).
  - `Claim_code_and_ids_are_ltr`: `data-claim-code` element and `data-account-player-id` link carry `dir="ltr"`.
  - `Arabic_page_renders`: culture cookie `ar` → `dir="rtl"` and `Kc7.Account.Danger.Title` Arabic text `منطقة الخطر`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~AccountPageRedesignTests`; expect FAIL.
- [ ] **Step 3:** Rewrite the view as laid out; add the CSS. Reuse existing `Account.*` strings for every label that
  exists. Delete `.acct-danger`, `.acct-delete-btn`, `.acct-section`, `.acct-login*`, `.acct-head`, `.acct-id` rules from
  `site.css` only when nothing else references them (grep views first; the header `acct-menu`/`acct-btn`/`acct-signin`
  rules belong to the shell and stay).
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~AccountPageRedesignTests|FullyQualifiedName~AccountPageTests|FullyQualifiedName~GovernorLinkTests|FullyQualifiedName~GovernorClaimTests|FullyQualifiedName~PersonalHomeTests|FullyQualifiedName~OwnerTests"`; expect PASS.
- [ ] **Step 5:** Commit `Account page: hero, panels, claim folds, two-step danger actions`.

### Task 4: Sign-in, e-mail-in-use and claim pages

**Files:**
- Modify: `Views/Account/SignIn.cshtml`, `Views/Account/EmailInUse.cshtml`, `Views/Account/_ProviderButton.cshtml`,
  `Views/Account/Claim.cshtml`, `wwwroot/css/site.css` (batch 7 block).
- Test: `Kingshot-Utils.Tests/Accounts/SignInClaimRedesignTests.cs` (new); `SignInFlowTests`, `GovernorClaimTests`,
  `PublicPagesTests` stay green unchanged.

**Interfaces:**
- Consumes: `kc-hero`, `kc-panel`, `kc-btn`, `kc-btn--ghost`, `kc-chip`, `kc-code`, Task 1 keys.
- Produces CSS: `kc7-signin` (centered, `max-inline-size: 28rem`, replaces `.signin` box), `kc7-provider-btn`
  (min-block-size 52px, full width, panel-raised background, gold hairline on hover/focus-visible), `kc7-steps`
  (ordered steps as a grid of numbered tiles; the number from `Kc7.Claim.Step` is a `kc-chip`).

Changes:
- **SignIn:** `<section class="kc7-signin kc-hero" aria-labelledby="signin-title">`: crest-less (the header has it),
  `h1#signin-title.page-title`, `Kc7.SignIn.Tagline`, error/none notices unchanged (`data-signin-error`,
  `data-no-providers`), `.provider-list` with the same `_ProviderButton` partial calls, then `Kc7.SignIn.NoPassword`
  as `.meta`. Keep `Auth.SignIn.Intro` text under the tagline.
- **EmailInUse:** same shell; keep `data-email-in-use`, warn notice, existing-providers line, hint, buttons with the
  same `returnUrl` `/account`.
- **_ProviderButton:** keep the form (`class="provider-form"`, `data-provider`), antiforgery, hidden `returnUrl`; the
  button gets class `provider-btn kc7-provider-btn`.
- **Claim:** `kc-hero` header with title and `Claim.Lede` (governor id as `.num` `dir="ltr"`); the four steps as
  `ol.kc7-steps` (each `li` shows a `Kc7.Claim.Step` chip with the number, then the existing step text; step 3 keeps
  `<span dir="ltr" class="num">@Model.ContactGovernorId</span>`); the form stays in a `kc-panel` with
  `data-claim-form`, `enctype="multipart/form-data"`, fields `governorId`, `screenshot`, `note`, submit `kc-btn`,
  cancel `kc-btn--ghost` linking `/account#acct-player`; `Claim.Keeps` inside a `kc-fold` titled `Claim.Steps`? **No**:
  keep steps open (they are the top task); put `Claim.Keeps` as plain `.meta`.

- [ ] **Step 1: Failing tests** in `SignInClaimRedesignTests`:
  - `SignIn_is_a_hero_with_tagline`: `GET /signin` (with a provider enabled as `SignInFlowTests` does) contains
    `kc7-signin`, `kc-hero`, `data-provider="Google"`, `class="provider-btn kc7-provider-btn"`, and the English tagline.
  - `SignIn_without_providers_keeps_the_notice`: no providers → `data-no-providers`, no `provider-form`.
  - `SignIn_error_notice_kept`: `/signin?error=…` (same value `SignInFlowTests` uses) → `data-signin-error`.
  - `EmailInUse_page_keeps_hooks`: contains `data-email-in-use` and `kc7-signin`.
  - `Claim_page_has_four_steps_and_form`: signed-in claimant `GET /account/claim?id=<gid>` → four `<li` in `kc7-steps`,
    `data-claim-form`, `name="screenshot"`, `name="note"`, `name="governorId"`, `dir="ltr"` on the contact id.
  - `Claim_step_chips_are_numbered`: contains `Step 1` … `Step 4`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SignInClaimRedesignTests`; expect FAIL.
- [ ] **Step 3:** Implement views and CSS. Delete `.signin`, `.signin .page-title`, `.signin .form-label`, `.signin .btn`,
  `.signin .notice`, `.claim-steps` rules from `site.css` once no view uses them (`.signin-alt`, `.signin-intro`,
  `.provider-*` stay if still used; grep first).
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~SignInClaimRedesignTests|FullyQualifiedName~SignInFlowTests|FullyQualifiedName~GovernorClaimTests|FullyQualifiedName~PublicPagesTests"`; expect PASS.
- [ ] **Step 5:** Commit `Sign-in, e-mail-in-use and claim pages in the Kingdom Command look`.

### Task 5: Plans page

**Files:**
- Modify: `Views/Plans/Index.cshtml`, `wwwroot/css/site.css` (batch 7 block). No controller change.
- Test: `Kingshot-Utils.Tests/Accounts/PlansPageRedesignTests.cs` (new); `Access/FeatureGatingTests` (plan cards at
  ~line 260) stays green.

**Interfaces:**
- Consumes: `PlansPageModel(Plans, CurrentPlanId, PerkKeys)` unchanged; `kc-hero`, `kc-panel`, `kc-panel--gold`,
  `kc-fold`, `kc-chip`, `kc-btn--ghost`.
- Produces CSS: `kc7-plans` (grid, 1 column; `repeat(auto-fit, minmax(18rem, 1fr))` from 768px), `kc7-plan-price`
  (display font, gold), `kc7-limit` (label left, mono value right).

Layout: a `kc-hero` with the `h1` and `Plans.Intro`, and, when `Model.CurrentPlanId` is set, a line
`Kc7.Plans.YourPlan` + the current plan name; when the visitor is signed out show `Kc7.Plans.SignInHint` (the view
needs `CurrentVisitor`: `@inject Kingshot_Utils.Accounts.CurrentVisitor Visitor`, use `Visitor.UserId is null`). Then
`ul.kc7-plans` of `li.kc-panel[data-plan][aria-labelledby]` (add `kc-panel--gold` to the current one, keep
`data-plan-current` line). Inside: head (name `h2#plan-name-<id>`, price), `dl.plan-limits` rows with
`data-plan-wait`/`data-plan-allowance`, then perks in `<details class="kc-fold" data-plan-perks>` whose summary shows
`Kc7.Plans.UnlocksCount` with the perk count and whose body is the existing `role="list"` of `span[data-perk]`
(open for the current plan only). Disabled "Coming soon" button keeps `data-plan-soon`. `Plans.Note` stays.

- [ ] **Step 1: Failing tests:**
  - `Plans_are_cards_with_a_hero`: `GET /plans` contains `kc-hero`, `kc7-plans`, one `data-plan="free"` card, `data-plan-wait`, `data-plan-allowance`.
  - `Perks_are_folds`: a plan with perks (set audience `plan:supporter` for one feature as `FeatureGatingTests` does) →
    that card contains `<details class="kc-fold"` and `data-perk="…"`, and that `<details` has no `open` unless it is the user's plan.
  - `Current_plan_is_highlighted`: signed-in user on supporter → supporter card has `kc-panel--gold` and `data-plan-current`; free card has neither.
  - `Signed_out_sees_hint`: anonymous GET contains the English `Sign in to see which plan you are on.`
  - `Paid_plans_stay_disabled`: `data-plan-soon` button has `disabled`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~PlansPageRedesignTests`; expect FAIL.
- [ ] **Step 3:** Implement. Delete old `.plan`, `.plan-head`, `.plan-name`, `.plan-price`, `.plan-current`,
  `.plan-perks*`, `.plans-intro` rules that become unused (keep `.plan-limits`, `.plan-soon` if reused).
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~PlansPageRedesignTests|FullyQualifiedName~FeatureGatingTests|FullyQualifiedName~PlanServiceTests"`; expect PASS.
- [ ] **Step 5:** Commit `Plans page: plan cards with folded perks`.

### Task 6: Privacy, delete-data and remove-player pages

**Files:**
- Modify: `Views/Privacy/Index.cshtml`, `Views/Privacy/DeleteData.cshtml`, `Views/Privacy/RemovePlayer.cshtml`,
  `wwwroot/css/site.css` (batch 7 block).
- Test: `Kingshot-Utils.Tests/Privacy/PrivacyPagesRedesignTests.cs` (new); `RemovalPagesTests`, `PublicPagesTests` stay green.

**Interfaces:**
- Consumes: `kc-hero`, `kc-panel`, `kc-fold`, `kc-btn`, `kc-btn--ghost`, `kc-btn--danger`, `kc-chip`, Task 1 keys.
- Produces CSS: `kc7-legal` (max-inline-size 46rem, grid gap 16px, line-height 1.6), `kc7-steps` reused from Task 4
  for the delete steps.

Changes:
- **Privacy/Index:** hero (`h1`, `Privacy.Intro`, then a `kc-panel` "short version" with `Kc7.Privacy.Summary.Title` /
  `.Body`); **What we store** stays open as a `kc-panel` with `ul[data-privacy-stored]` (six items unchanged);
  **What we do not store**, **How we use it**, **Cookies**, **Deleting your data** each a `kc-fold` (closed); the
  Deleting fold contains the `Privacy.Delete.Link` button (`kc-btn--ghost`, `href="~/privacy/delete-data"`).
- **DeleteData:** hero; the three steps as `ol.kc7-steps[data-delete-steps]`; primary action `a.kc-btn[data-delete-account-link]`
  (text switches on `Visitor.UserId is null` exactly as now); `Kc7.Delete.Irreversible` as a `notice notice--warn`;
  the Removed / Provider / Tracked sections as `kc-fold`s (closed), Tracked fold holds `a.kc-btn--ghost[data-remove-player-link]`
  to `~/privacy/remove-player`; back link kept.
- **RemovePlayer:** hero + `What.Title/Body` in a `kc-panel`; the form in a `kc-panel` with every field, id, `name`,
  `aria-*`, `data-validation` and `data-removal-form` kept; `data-removal-sent` notice kept; submit `kc-btn`.
  Do **not** use `kc-btn--danger` (it asks the owner to review, it does not delete anything).

- [ ] **Step 1: Failing tests:**
  - `Privacy_has_open_stored_list_and_closed_folds`: `GET /privacy` contains `data-privacy-stored` (6 `<li`), 4 `<details class="kc-panel kc-fold"` (or 4 `kc-fold`), none with `open`.
  - `Privacy_links_to_delete`: contains `href="/privacy/delete-data"`.
  - `DeleteData_has_steps_and_links`: `GET /privacy/delete-data` contains `data-delete-steps` with 3 `<li`, `data-delete-account-link`, `data-remove-player-link`.
  - `DeleteData_link_text_follows_sign_in`: anonymous shows the `DeleteData.SignInLink` English text; signed-in shows `DeleteData.AccountLink` text (read both from the resx).
  - `RemovePlayer_form_hooks_kept`: `GET /privacy/remove-player` contains `data-removal-form`, `name="governorId"`, `name="reason"`, `name="contact"`, `rm-id`, `rm-reason`, `rm-contact`.
  - `RemovePlayer_invalid_post_shows_errors`: POST with empty reason (use `RemovalPagesTests.Form`) → `data-validation="Reason"` and `aria-invalid="true"`.
  - Arabic: `GET /privacy` with culture `ar` → `dir="rtl"` and contains the Arabic `Kc7.Privacy.Summary.Title` text `باختصار`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~PrivacyPagesRedesignTests`; expect FAIL.
- [ ] **Step 3:** Implement views and CSS. Delete `.legal`, `.legal p`, `.legal-list`, `.legal .section-head`, `.removal-form*`,
  `.plans-intro, .legal-lead` rules once unused.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~PrivacyPagesRedesignTests|FullyQualifiedName~RemovalPagesTests|FullyQualifiedName~PublicPagesTests"`; expect PASS.
- [ ] **Step 5:** Commit `Privacy, delete-data and remove-player pages redesigned`.

### Task 7: Status, error and gate pages, and the blocked-IP 403

**Files:**
- Modify: `Views/Status/NotFound.cshtml`, `Views/Status/TooManyRequests.cshtml`, `Views/Shared/Error.cshtml`,
  `Views/Shared/FeatureGatePage.cshtml`, `Views/Shared/_FeatureGate.cshtml`, `Kingshot-Utils/Access/IpBlockList.cs`
  (the `IpBlockMiddleware` class at the bottom), `wwwroot/css/site.css` (batch 7 block).
- Create: `Kingshot-Utils/Access/BlockedPage.cs`.
- Test: `Kingshot-Utils.Tests/Access/SystemPagesRedesignTests.cs` (new), `Kingshot-Utils.Tests/Access/BlockedPageTests.cs`
  (new); `StatusPagesTests`, `IpBlockingTests`, `FeatureGatingTests`, `RequireFeatureTests` stay green.

**Interfaces:**
- Produces CSS: `kc7-status` (centered `kc-hero`, max-inline-size 34rem, huge code number `.kc7-status-code` in
  `--ks-font-mono`, gold, `font-size: clamp(4rem, 18vw, 7rem)`, `aria-hidden` decorative copy of the number), `kc7-gate`
  (`kc-panel`, lock icon tile `kc-tile-icon--gold`, button row).
- Produces: `public static class BlockedPage { public static string Render(string? customMessage); }` in
  `Kingshot_Utils.Access`. Returns the full HTML document. Rules: `<!doctype html>`, `<html lang="en">`,
  `<meta charset>`, viewport, `<meta name="color-scheme" content="dark">`, `<title>403</title>`; one inline `<style>` block
  using only the exact hexes `#0E0F14` (bg), `#171922` (panel), `#2C2E3A` (line), `#F1EBDD` (text), `#BDB4A1` (muted),
  `#E2B95B` (gold), `#8A6420` (gold edge): near-black body with a faint top glow `#2A1F12`, a centred panel
  (max-width 28rem, radius 16px, 1px gold-alpha border), an inline SVG crest (a shield outline in `#E2B95B`,
  `aria-hidden`), a large `403` in `ui-monospace` gold, then `<body data-ip-blocked>` containing the message block.
  No external files, no web fonts, no scripts. Message block: if `customMessage` is non-empty →
  `<p dir="auto">` + `HtmlEncoder.Default.Encode(customMessage)` + `</p>`; else the two defaults
  (`IpBlockMiddleware.DefaultMessage`, and `<p dir="rtl" lang="ar">` + `DefaultMessageAr`). Text 16px+, panel padding 24px.
  `IpBlockMiddleware` calls `BlockedPage.Render(custom)`; headers (403, `text/html; charset=utf-8`, `Cache-Control: no-store`) unchanged.

Views:
- **NotFound:** `div.kc7-status.kc-hero[data-status-page="404"]`: `.kc7-status-code` "404", `h1.page-title`, `lede`, actions
  `a.kc-btn` home (`Status.NotFound.Home`) and `a.kc-btn--ghost` to `~/players` (`Kc7.Status.NotFound.Players`).
- **TooManyRequests:** `div.kc7-status.kc-hero[data-status-page="429"]`, code "429", title, the unchanged
  `_ApiProblem` partial, reload text; keep the `@section Head` `retry-after` meta.
- **Error:** same hero with code "500" label `Kc7.Status.Code` (the view cannot know the real status, so the code
  is shown only via `Response.StatusCode` : `Kc7.Status.Code` with `Context.Response.StatusCode`); request id in
  `<code class="kc-code" dir="ltr">` followed by `<partial name="_CopyButton" model="Model.RequestId" />`; actions keep
  `data-error-retry` on the retry link (`kc-btn--ghost`), home link `kc-btn`.
- **FeatureGatePage + _FeatureGate:** `section.kc7-gate.kc-panel[aria-labelledby=feature-gate-title]` with a lock icon
  tile (inline SVG, `aria-hidden`), `Kc7.Gate.Locked` chip, the `h1`, then the partial. The partial keeps
  `data-feature-gate="signin"|"plan"`, keeps the `canSignIn` check and the `returnUrl` escape, buttons become
  `kc-btn`. Hidden and Allowed still render nothing.

- [ ] **Step 1: Failing tests:**
  - `BlockedPageTests.Default_message_is_bilingual`: `BlockedPage.Render(null)` contains `data-ip-blocked`,
    `Access from your network has been blocked.`, `dir="rtl" lang="ar"`, `تم حظر الوصول من شبكتك.`, `#0E0F14`, `403`.
  - `Custom_message_is_encoded`: `Render("<b>x</b> مرحبا")` contains `&lt;b&gt;x&lt;/b&gt;` and not `<b>x</b>`, contains `dir="auto"`, not the default English message.
  - `Is_self_contained`: output contains no `<script`, no `<link`, no `src="http`, no `href="http`, no `url(`.
  - `Is_dark_and_responsive`: contains `color-scheme`, `width=device-width`.
  - `IpBlockingTests` (existing) still: 403, `data-ip-blocked`, request logged as 403.
  - `SystemPagesRedesignTests.NotFound_is_a_hero`: `GET /nope` → 404, contains `kc7-status`, `data-status-page="404"`, `<header class="shell">`.
  - `TooMany_keeps_retry_meta_and_problem`: hook the fake client as `StatusPagesTests` does → `name="retry-after"`, `data-problem="QuotaExhausted"`, `data-status-page="429"`.
  - `Error_page_shows_request_id_with_copy`: trigger the error page as `StatusPagesTests` / existing error tests do → contains `kc-code`, `data-copy=`, `data-error-retry` for a GET.
  - `Gate_page_keeps_hooks`: a signed-out guest on a signed-in-only feature (as `FeatureGatingTests`) → `kc7-gate`, `data-feature-gate="signin"`, `kc-btn`.
  - `Gate_without_providers_drops_the_link`: all providers disabled → `data-feature-gate="signin"` present, `href="/signin` absent.
  - `Plan_gate_links_to_plans`: `data-feature-gate="plan"` and `href="/plans"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~BlockedPageTests|FullyQualifiedName~SystemPagesRedesignTests"`; expect FAIL.
- [ ] **Step 3:** Implement. Delete `.error-actions` and `.feature-gate-page`, `.feature-gate-body` rules if unused.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~BlockedPageTests|FullyQualifiedName~SystemPagesRedesignTests|FullyQualifiedName~StatusPagesTests|FullyQualifiedName~IpBlockingTests|FullyQualifiedName~FeatureGatingTests|FullyQualifiedName~RequireFeatureTests"`; expect PASS.
- [ ] **Step 5:** Commit `Status, error, gate pages and the blocked-address page redesigned`.

### Task 8: CSS hygiene, contrast, screenshots, PR notes

**Files:**
- Modify: `wwwroot/css/site.css` (only inside the batch 7 block, and the old rules this batch's pages stopped using).
- Test: `Kingshot-Utils.Tests/Features/SiteCssBatch7Tests.cs` (new).
- Output (git-ignored): `.superpowers/shots/batch-7/`.

- [ ] **Step 1: Failing tests** (`SiteCssBatch7Tests`, reads `site.css` like `SiteCssTests`):
  - `Batch7_block_exists_once_and_is_last`: the markers `/* ==== kc batch 7: account and system ==== */` and
    `/* ==== end kc batch 7 ==== */` each occur once, and nothing but whitespace or later batches' own blocks follows the end marker.
  - `Batch7_block_uses_tokens_only`: inside the block no `#[0-9a-fA-F]{3,8}` and no `rgb(`/`rgba(` outside `var(`/`color-mix(`.
  - `Batch7_classes_are_used`: every `.kc7-…` class selector defined in the block appears in at least one `Views/**/*.cshtml`
    or in `Access/BlockedPage.cs` (exceptions: modifiers listed in the test by name only if needed).
  - `Old_account_rules_are_gone`: `site.css` no longer contains `.acct-danger`, `.acct-delete-btn`, `.claim-steps`, `.signin .btn`.
  - `Danger_text_meets_AA`: contrast of `--ks-enemy-text` on `--ks-panel` ≥ 4.5 using the WCAG formula already written in `SiteCssTests` (reuse its helper; make it `internal static` if private).
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteCssBatch7Tests`; expect FAIL where old rules remain.
- [ ] **Step 3:** Remove leftovers, fix failures.
- [ ] **Step 4:** Run the app: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`.
  With Playwright capture 390x844 and 1280x800, English and Arabic (`ks-culture`-style culture cookie as the site sets it
  via the language form), into `.superpowers/shots/batch-7/<page>-<w>-<lang>.png` for: `/signin`, `/plans`, `/privacy`,
  `/privacy/delete-data`, `/privacy/remove-player`, a 404 (`/nope`), the 429 and 500 pages if reproducible (otherwise
  list them), `/account` (not capturable without a sign-in provider and a row: list for the owner), `/account/claim`,
  `/signin?returnUrl=/account` e-mail-in-use (owner), a gate page, and the 403 (serve `BlockedPage.Render(null)` to a
  file and open it). Check: no horizontal scroll at 390, 44px targets, visible focus, RTL mirrored, danger folds read as danger.
- [ ] **Step 5:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 6:** Commit `Batch 7 CSS hygiene and checks`. Do not push or merge. PR notes (for the owner): the checklist
  below, the "pages needing sign-in" list, and that the claims list size now follows Admin → Settings → rows per page.

---

## Function checklist (old page, function, where it lives now)

**Account/Index** — display name, avatar, e-mail + verified tag → hero (T3) · done/error notices (`data-account-done`,
`data-account-error`) → under hero (T3) · plan name, end date or default/no-end text, "see all plans" (`data-account-plan`,
`data-account-plan-ends`) → Plan panel + hero summary (T3) · player: moved-away notices, held notice with claim link
(`data-account-claim-link`) or claims-closed text, linked id link (`data-account-player-id`), save form `/account/player`,
clear form (`data-account-player-clear`) → Your player panel (T3) · claims: list with status tag, open-claim code
(`data-claim-code`), send-code instruction, waiting text, withdraw (`data-claim-withdraw`, `/account/claim/{id}/withdraw`),
decision note → Claims fold, now paged (T2, T3) · home kingdom: current text, save form `/account/home`, clear
(`data-account-home-clear`) → Home kingdom panel (T3) · sign-in methods: provider mark, primary tag, e-mail + verified,
Make primary (`/account/primary-email/{p}`), Remove (`/account/unlink/{p}`) hidden for the last one, last-login text →
Sign-in methods panel, Remove now two-step (T3) · add a sign-in (`/account/link/{p}`) → Add panel (T3) · delete account
(`/account/delete`) → Danger zone fold, two-step (T3).
**Account/SignIn** — error notice, no-providers notice, intro, provider buttons posting `/signin/{p}` with `returnUrl` → T4.
**Account/EmailInUse** — warn notice, existing providers, hint, buttons with `returnUrl=/account` → T4.
**Account/Claim** — lede, four steps, contact id, form (governorId, screenshot, note, size help, error notice
`data-claim-error`), cancel link → T4.
**Plans/Index** — intro with site name, per plan: name, price or Free, refresh wait, refresh allowance, perks list,
current marker, coming-soon button, note → T5.
**Privacy/Index** — intro with site name, stored list (`data-privacy-stored`), not stored, use, cookies, delete link → T6.
**Privacy/DeleteData** — intro, three steps (`data-delete-steps`), account/sign-in link (`data-delete-account-link`), removed,
provider (site name), tracked + remove-player link (`data-remove-player-link`), back link → T6.
**Privacy/RemovePlayer** — intro, what, form (id, reason, contact, help, field errors), sent notice (`data-removal-sent`), back link → T6.
**Status/NotFound** (`data-status-page="404"`), **TooManyRequests** (`429`, retry-after meta, `_ApiProblem`, reload text),
**Shared/Error** (title, body, request id, home, retry `data-error-retry`), **FeatureGatePage** and **_FeatureGate**
(sign-in and plan variants, no-provider fallback, `returnUrl`), **blocked-IP 403** (custom or bilingual default message,
`data-ip-blocked`, no-store) → T7.

## Self-review notes

- Spec 6.5 (redesign, keep functions/gates/data-age labels): every page above has a task; none of these pages shows
  data-age labels. Spec 6.7: lists table above; claims are the only growing list and are paged in SQL with a test;
  folds are static-content or cheap. Appendix A "7": SignIn, Index, Claim, EmailInUse, Plans, Privacy (Index,
  DeleteData, RemovePlayer), Status (NotFound, TooManyRequests), Error, FeatureGatePage plus the 403 and `_FeatureGate`: all covered.
- Names consistent: `ForClaimantPagedAsync`, `AccountModel.ClaimsPage`, `BlockedPage.Render`, `kc7-*` classes, `Kc7.*` keys.
