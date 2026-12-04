# Revamp Stage 5: One Folder per Feature Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each feature lives in one folder (`Features/<Name>/`: controller, services, stores, view models, views, one `Add<Name>()`), `Program.cs` reads as a table of contents, SQL and view models leave controllers, log lists page by key, and a short guide shows how to add a feature.

**Architecture:** Task 0 makes moves safe without moving anything. Then one PR per area moves files only (no behaviour change), each with its `Add<Name>()` method. Data, Resources, wwwroot, Migrations, `Views/Shared` and the shared building blocks stay where they are. Performance items run beside the moves.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md` §6.5. Facts: the stage 5 survey in the plan's ledger folder.

## Global Constraints

- Moves carry no behaviour change: same routes, same controller class names, same view output (route checks, journeys, screenshots unchanged), same DI lifetimes and registration order where order matters (`SummaryCache`, `TimeProvider` are `TryAdd`ed in `AddMightPulse`).
- Do not move: `Data/` (migrations are embedded by path and matched by `\.Data\.Migrations\.`), `Resources/` and `Localization/SharedResource.cs` (namespace `Kingshot_Utils` on purpose), `wwwroot/`, `Views/Shared/`, `Views/_ViewImports.cshtml`/`_ViewStart.cshtml` (kept, plus a root pair for `Features/**`).
- `Diagnostics/DbLoggerProvider` skips categories starting with `Kingshot_Utils.Diagnostics`: anything moved out of `Diagnostics` that logs from the DB writer path keeps that prefix, or the skip list follows.
- Partly qualified names (`History.X`, `Settings.X`, `Data.X`, `Jobs.X`, `Models.X`, `Accounts.X`) break when a `Kingshot_Utils.Features.<Same>` namespace appears: fully qualify or add usings in the same PR.
- `BearHunt/ListSlice` (internal) and `Features/ListSlice` (public) clash if they share a namespace: rename the internal one when Bear Hunt moves.
- One PR per area; merge only green, reviewed; one at a time with live checks. Moves of an area start only after stage 4 work on that area has merged.

## Tasks

- **Task 0 — Make moves safe (no file moves):** an `IViewLocationExpander` adding `/Features/{feature}/Views/{1}/{0}.cshtml` and `/Features/{feature}/Views/Shared/{0}.cshtml` (feature from the controller's namespace segment after `Features.`) while the default `/Views/...` locations still come first; a root `_ViewImports.cshtml`/`_ViewStart.cshtml` that applies to `Features/**` views (same usings, localizer, tag helpers, layout); one `RepoPaths` test helper (repo root, app root, view roots including `Features/**/Views`) used by the source-reading tests a move would break (SiteCss views scan, NoBootstrap, SiteCssBatch7, OutageTests, RedeemPagesTests, ShellResilience); scans of `Views/**` also scan `Features/**/Views`. A test proves a view placed in `Features/Probe/Views/Probe/Index.cshtml` is found (test-only probe controller).
- **Tasks 1–12 — Moves, one area each:** Scout (Players/Alliances/Kingdoms/Scout + their `~/Views/...` cross references), KvK, Events + Sign-ups, Bear Hunt, Gift codes + Redeem + Claim runs, History + Watchlist, Accounts + Access + Plans, Advisor, Home, Admin (overview/status/login/style), Admin community/members/data/site controllers into their feature folders, Brand/Privacy/Status/Language/Images/Refresh. Each: files moved with `git mv`, namespaces follow folders, `Add<Name>()` extracted from `Program.cs`, view models leave controller files, hard-coded `~/Views/...` paths updated, no output change.
- **Task 13 — SQL out of controllers:** `AdvisorController` (advisor_accounts read/upsert) and `AdminBlockingController` (banned users) into stores.
- **Task 14 — Keyset paging for log lists:** traffic, errors, app log, site requests, audit, redeem players/claims: `_Pager` gains a keyset mode (newer/older cursors) beside page numbers; queries use `(utc, id) < (@utc, @id)`; a migration adds the index the redeem-claims query needs `(code_id, status, updated_utc)`.
- **Task 15 — Watchlist two queries, history counts cached** (running).
- **Task 16 — `docs/adding-a-feature.md`** and the final `Program.cs` shape.

## After the last task

Whole-stage review on the most capable model.
