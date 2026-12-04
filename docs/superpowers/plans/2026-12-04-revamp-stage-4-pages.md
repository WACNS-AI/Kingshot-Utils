# Revamp Stage 4: Every Page on the Components Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every admin page, Advisor and the remaining public pages are rebuilt on the stage 3 components, with no function lost, both languages and 390 px checked, and the legacy CSS deleted at the end.

**Architecture:** One PR per page group. Each page's markup moves onto the component tag helpers and partials (`kc-field`, `kc-check`, `kc-button`, `kc-confirm`, `table.kc-table` + `th kc-sort`, `_PageHeader`/admin head, panels, folds, `_EmptyState`, stats, chips, notices, `_Pager`). Controllers, routes, forms' field names and posted values do not change. The last task deletes the CSS no view uses any more and moves the surviving kc rules into the `components` layer.

**Tech Stack:** ASP.NET Core 10 MVC, Razor, tag helpers, plain CSS in cascade layers, xunit, Playwright journeys and screenshots.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md` §6.4 and `docs/superpowers/specs/2026-12-04-redesign-direction.md`.

## Global Constraints

- **No function lost.** Every form keeps its field names, values, validation messages, antiforgery token and action; every table keeps its columns, sort, links and actions; every fold keeps its lazy/open behaviour. Each PR lists the functions on the pages it touched and how each was checked (test, journey or screenshot).
- Admin pages keep the admin shell (`_AdminNav`/rail, sticky action bar); inside it: the admin head (single `h1`), sections as panels or folds, lists as `table.kc-table`, forms on `kc-field`/`kc-check` in a two-column grid from 768 px, the sticky action bar for long forms, `_EmptyState` for empty lists, `kc-confirm` for destructive actions.
- Every limit stays an admin setting; resource files in parity; Arabic and RTL by logical properties; 44 px targets; AA contrast; reduced motion.
- CSS only in `wwwroot/css/src/` (commit the regenerated `site.css`); before merging main into a branch, port any `site.css`-only lines into the sources.
- Tests: page tests that pin old markup are updated to pin the new markup without being weakened; route checks, speed ceilings (re-measure a page's ceiling only when the page's work genuinely changed, and say so), journeys green. Screenshots before/after for every page touched (390, 1024, 1280; en, ar), the harness's `screens.txt` extended to every page in the group.
- One PR per task; merge only green, reviewed, no open comments; one live-affecting PR at a time with `/healthz`, home and the group's pages checked after deploy.

## Review Focus

1. A form whose posted field names changed (silent data loss on save): each task's tests post every form in the group and assert the saved values.
2. A destructive action that lost its confirmation, or a confirmation that now submits on the first press.
3. Admin tables on phones: every column still reachable in the stacked cards; actions still usable.
4. Arabic: numbers, codes and IDs stay LTR inside RTL text; no letter-spacing on Arabic; labels fit at 390 px.
5. A lazy fold that now loads eagerly (cost) or never loads (missing data).

---

### Task 1: Admin · Community and gift codes
Pages: `/admin/events`, `/admin/events/{id}`, `/admin/events/{id}/signups/{signupId}`, `/admin/event-types`, `/admin/event-types/new`, `/admin/event-types/{id}`, `/admin/bear-hunt`, `/admin/bear-hunt/{id}`, `/admin/bear-hunt/{id}/import`, `/admin/gift-codes`, `/admin/gift-redeem` (756 lines), `/admin/gift-redeem/code/{codeId}/claims`. Keep "Waiting" and "Paused" as separate counts.

### Task 2: Admin · Members and access
Pages: `/admin/users`, `/admin/claims`, `/admin/plans`, `/admin/access`, `/admin/providers`, `/admin/removals`. Replace the old `nav.admin-user-pager` with `_Pager`.

### Task 3: Admin · Data sources
Pages: `/admin/api-accounts`, `/admin/keys`, `/admin/usage`, `/admin/crawler`, `/admin/data`, `/admin/data/reset`, `/admin/history`.

### Task 4: Admin · Site and security, overview and status
Pages: `/admin`, `/admin/status`, `/admin/settings`, `/admin/controls`, `/admin/password`, `/admin/traffic`, `/admin/blocking`, `/admin/audit`, `/admin/errors`, `/admin/errors/{id}`, `/admin/logs`, `/admin/trace/{traceId}`, `/admin/site-log`, `/admin/site-log/{id}`, `/admin/login`, `/admin/claim`. Decide here whether `code` uses JetBrains Mono (Traffic cells must not wrap badly at 1280).

### Task 5: Advisor
Rebuild `Views/Advisor/Index.cshtml` (962 lines, Bootstrap grid, hard-coded English) on the components and localize it: every visible string through resource keys in both languages (formal, short Arabic); split into partials per section; the page's form posts the same field names; Advisor's results unchanged for the same inputs (a test posts a representative input and compares the result section's numbers before and after).

### Task 6: Public leftovers
Home partials (`_IntelFeed`, sections still on `section-head`), Players/Profile, Players and Alliances compare, Kingdoms index/leaderboard/details, Alliances details, the lookup/search/compare forms (`_LookupForm`, `_CompareForm`, `_SearchForm`, `_KingdomGo`, `_KingdomGoForm`), `_ApiProblem`, `_DataStatus`, the History view components, Account, Watchlist, Bear Hunt public pages, sign-up pages. Also fix the Arabic score text in the KvK split (no letter-spacing / mono on Arabic words) if stage 3 left it.

### Task 7: Clean-up and the page-weight budget
Delete every CSS rule no view, partial, tag helper or script uses (prove it with a test that lists each remaining class selector and finds a user); move the surviving older kc rules from `pages` into `components`; fold the legacy files away; reach the 70 KB raw stylesheet budget (`BudgetTests` tightened from the stage 3 ratchet to 70 KB). Screenshots of every page before/after: no unintended change.

### Task 8: Timing-proof claim-run worker test
`ClaimRunWorkerTests.A_finish_owed_for_longer_than_the_lease_still_ends_done_and_never_interrupted` timed out once on a slow runner (31 s). Make it deterministic with `FakeTimeProvider` / explicit ticks instead of waiting on real time, without changing the worker's behaviour. Independent of the others.

## After the last task

Whole-stage review on the most capable model; then stage 5 (feature folders).
