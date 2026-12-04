# Revamp Stage 2: The Safety Net Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Tests and measurements that catch a broken page, a slow page and a broken journey in both languages, in place before the redesign (stages 3 to 5) starts changing every page.

**Architecture:** One seeded test site is the shared base: a data-driven test walks every GET route on it, a speed test holds each page to a query and time ceiling kept in one file, and a new Playwright project drives the same site through a real browser. Separately, the request log starts recording each request's route so Admin → Traffic can show per-route p95, and a small load script gives the owner before-and-after numbers.

**Tech Stack:** ASP.NET Core 10 MVC, xunit 2.9, `WebApplicationFactory`, Microsoft.Playwright (Chromium), MySQL 8.0, Dapper, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-03-site-revamp-design.md`, section 6.2 (and section 7, the quality bar). Per-route latency is also `docs/superpowers/specs/2026-11-28-system-improvements.md` section 5.

## Global Constraints

- One PR per task, each safe to deploy alone. Never merge: a merge to `main` deploys to the live site, and only the owner says when.
- Every limit the site applies is an admin setting with the stated default, never a hardcoded number. (Test ceilings live in the test project's file; they are not site behaviour.)
- Arabic and English resource files stay in parity. Arabic, RTL and 390px are part of "done".
- No function that exists today may be missing afterwards. No URL, navigation or theme change.
- Migrations only move forward and run at start-up; take the next free number at merge time (`0048` as of this plan). A migration must not hold start-up: the deploy waits for `/healthz`.
- Tests read `ConnectionStrings:TestServer` (a user secret locally, an environment variable in CI) and use throwaway `kingshot_test_*` databases. Never read, print or copy the secret. Never touch the live `kingshot` schema.
- The owner's PC is low on disk and each local DB test run writes MySQL binary logs. Locally run only small `--filter` runs with `--artifacts-path .testbuild`; the full suite runs on GitHub. Check `df -h /c` before and after.
- Test waiting uses `FakeTimeProvider` or `Eventually.UntilAsync`, never a fixed sleep.
- Worktrees live in the repo's `.claude/worktrees/`. At most three sub-agents at once, started gradually.
- Codex review comments are read, fixed and resolved before a PR is called ready. The PR says what the owner should look at after it deploys.
- Correction to the spec's section 4: tests do not use the tunnel on port 3307. That tunnel is for running the app against `kingshot_test`.

## Review Focus

1. **A new GET route added later with no catalog entry.** The route walk must fail and name the route, not silently skip it.
2. **Node or the browser missing on the CI runner.** The JS and journey tests must fail there, not pass or skip. On a developer PC without them they must show as skipped, with the reason.
3. **Timing checks on a slow shared runner.** A time ceiling must not fail from noise: medians, a warm-up request and a floor. A flaky gate will get switched off.
4. **The `request_log` change on the live table.** The table can hold millions of rows; adding the column must be instant and must not build an index at start-up.
5. **Old request-log rows with no route, and requests that match no route** (404s, static files). They must not appear as a blank route or skew a percentile.

## Order

Tasks 1, 2, 4 and 6 are independent and can be built at the same time. Task 3 and Task 5 both build on Task 2's seeded site and stack on its branch.

---

### Task 1: JS tests must run

**Branch:** `test/js-tests-must-run`

**Files:**
- Create: `Kingshot-Utils.Tests/Js/NodeRuntime.cs`
- Modify: `Kingshot-Utils.Tests/Js/SiteJsReloadCapTests.cs` (the seven early returns at about L39, 66, 96, 123, 150, 177, 199 and `FindNode()` at L217-233)
- Modify: `.github/workflows/image.yml` (test job)
- Test: `Kingshot-Utils.Tests/Js/NodeRuntimeTests.cs`

**Interfaces:**
- Produces:
  - `internal enum NodeDecision { Run, Skip, Fail }`
  - `internal static class NodeRuntime { static string? Path { get; } static NodeDecision Decide(string? nodePath, bool ci); static string Require(); }`. `Path` is today's `FindNode()` result, found once. `ci` is true when the environment variable `CI` is `true` (GitHub sets it). `Require()` returns `Path` or fails the test with "Node.js was not found on PATH; the script tests cannot run."
  - `public sealed class NodeFactAttribute : FactAttribute`: sets `Skip = "Node.js is not installed on this machine; these tests run in CI."` when `Decide(...)` is `Skip`.

- [ ] **Step 1: Write the failing tests** in `NodeRuntimeTests.cs`:
  - `Decide(null, ci: true)` is `Fail`; `Decide(null, ci: false)` is `Skip`; `Decide("/usr/bin/node", ci: true)` and `(…, ci: false)` are `Run`.
- [ ] **Step 2:** Run `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "FullyQualifiedName~NodeRuntimeTests"`; expect a compile failure.
- [ ] **Step 3:** Implement `NodeRuntime` and `NodeFactAttribute`.
- [ ] **Step 4:** In `SiteJsReloadCapTests.cs`, every test that starts Node becomes `[NodeFact]` and opens with `var node = NodeRuntime.Require();`. Delete the early returns and the local `FindNode()`.
- [ ] **Step 5:** `Site_js_shows_stalled_message_after_cap` asserts the harness exit code is 0, as the other Node tests do.
- [ ] **Step 6:** In `image.yml`, add `actions/setup-node@v4` with `node-version: 22` before the Test step.
- [ ] **Step 7:** Run `--filter "FullyQualifiedName~Kingshot_Utils.Tests.Js"` (no database needed); expect all pass, or the Node tests shown as skipped where Node is absent.
- [ ] **Step 8:** Commit, push, open the PR. In CI's test summary, confirm the Node tests ran (not skipped).

---

### Task 2: A seeded site and a check of every route

**Branch:** `test/every-route`

**Files:**
- Create: `Kingshot-Utils.Tests/Infrastructure/SeededSite.cs`
- Create: `Kingshot-Utils.Tests/Pages/RouteCatalog.cs`, `Kingshot-Utils.Tests/Pages/EveryRouteTests.cs`
- Modify: any view the checks show to be broken (list each in the PR)

**Interfaces:**
- Produces (used by Tasks 3 and 5):
  - `public sealed class SeededSite : IAsyncDisposable`
    - `static Task<SeededSite> CreateAsync(Action<SiteFactory>? configure = null)`: a `SiteFactory` with test sign-in on (`TestSignInStartupFilter.UseTestSignIn`), background jobs off, a `FakeMightPulseClient` loaded from `Fixtures/*.json`, an owner, one signed-up user, a home kingdom, and one of each thing a page needs: a stored player, an alliance with members, a kingdom with boards, a KvK with matchups, an event with an open sign-up and a lineup, a Bear Hunt, an active gift code, a claim run, a watchlist entry, a recorded error and a site-log row. Seed through the app's own stores where they exist (as `Events/EventsEnv.cs` and `GiftCodes/GiftCodeEnv.cs` do), raw inserts only where no store exists.
    - `SiteFactory Factory { get; }`
    - `IReadOnlyDictionary<string, string> RouteValues { get; }`: the value for each route parameter name the catalog needs (`id`, `kid`, `tag`, `code`, `slug`, `traceId`, `hash`, …), keyed as `"<template>:<name>"` where one name means different things on different routes.
    - `Task<AdminSession> OwnerAsync()`, `Task<UserSession> UserAsync()`, `HttpClient Guest()`.
  - `public enum PageKind { Html, Partial, Json, File, Redirect }`, `public enum PageAccess { Anyone, User, Owner }`
  - `public sealed record RouteSample(string Template, PageKind Kind, PageAccess Access)` and `public static class RouteCatalog { static IReadOnlyList<RouteSample> All { get; } static string UrlFor(RouteSample sample, SeededSite site); }`. `All` lists every GET route template of the app (about 100: 53 public, 48 admin) with its kind and who may open it.

- [ ] **Step 1: Write the failing tests** in `EveryRouteTests.cs` (one `SeededSite` for the class, as an `IAsyncLifetime` class fixture):
  - `Every_GET_route_is_in_the_catalog`: read the site's `EndpointDataSource`, take each `RouteEndpoint` that belongs to a controller action and accepts GET (or has no method restriction), and compare its `RoutePattern.RawText` set with `RouteCatalog.All`. The failure message names each route missing from the catalog and each catalog entry with no route.
  - `Html_pages_have_one_frame(string template, string culture)`, a theory over every `Html` sample × `en`, `ar` (culture set with the `.AspNetCore.Culture` cookie, value `c=ar|uic=ar`), opened as the least-privileged session its `Access` allows: status 200; exactly one `<h1`; exactly one `<main`; `<html` carries `lang="<culture>"` and `dir="rtl"` for `ar`, `dir="ltr"` for `en`.
  - `Other_routes_answer_as_listed(string template)`: `Json` answers 200 with `application/json` (or `application/manifest+json`); `File` answers 200 with a non-HTML content type; `Redirect` answers 3xx to a local address; `Partial` answers 200 with no `<html`.
  - `Pages_behind_sign_in_send_a_guest_to_sign_in(string template)`: every `User` and `Owner` sample, opened by a guest, answers 302 to `/signin` (or to `/admin/login` where that is today's behaviour; pin what it is today).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~EveryRouteTests"`; expect compile failure, then real failures once the catalog exists.
- [ ] **Step 3:** Implement `SeededSite` and `RouteCatalog` until the catalog test passes.
- [ ] **Step 4:** Fix each page the frame checks fail (views with more than one `<h1` in source today: `Alliances/Details`, `Home/Index`, `Kingdoms/Details`, `Kvk/Index`, `Players/Profile`, `AdminGiftRedeem/CodeClaims`; some are in branches and may already be fine). A fix changes the heading level only, never the look or the function. List each fixed page in the PR.
- [ ] **Step 5:** Run the class again; expect all pass. Then run the whole suite on CI by pushing.
- [ ] **Step 6:** Commit, push, open the PR. Stage 3 adds the "no Bootstrap class" assertion to `Html_pages_have_one_frame`; leave a one-line comment there saying so.

---

### Task 3: Speed checks

**Branch:** `test/speed-ceilings`, stacked on Task 2.

**Files:**
- Create: `Kingshot-Utils.Tests/Speed/QueryCounter.cs`, `Kingshot-Utils.Tests/Speed/SpeedCeilings.cs`, `Kingshot-Utils.Tests/Speed/SpeedTests.cs`, `Kingshot-Utils.Tests/Speed/ceilings.json` (copied to output like the fixtures)
- Modify: `Kingshot-Utils.Tests/Kingshot-Utils.Tests.csproj` (copy item)

**Interfaces:**
- Consumes: `SeededSite`, `RouteCatalog` (Task 2).
- Produces:
  - `internal sealed class QueryCounter : IDisposable { static QueryCounter Start(); int CountFor(ActivityTraceId trace); }`: an `ActivityListener` on the `MySqlConnector` source that counts command activities per trace id. The test gives each request its own trace by sending a `traceparent` header, so counts stay correct while other tests run in parallel and while the site's own background work queries the database. (`Diagnostics/TracingTests.cs` already listens this way.)
  - `internal sealed record Ceiling(int Queries, int Ms)` and `internal static class SpeedCeilings { static IReadOnlyDictionary<string, Ceiling> Load(); static Ceiling From(int measuredQueries, int measuredMedianMs); }`. `From` is the first measured value plus half again: `Queries = max(ceil(q × 1.5), q + 2)`, `Ms = max(ceil(ms × 1.5), 250)`. The 250 ms floor is this plan's call: without it a page measured at 20 ms would fail on runner noise.
  - `ceilings.json`: one entry per `Html` route template, `{ "/players/{id}": { "queries": 14, "ms": 250 }, … }`.

- [ ] **Step 1: Write the failing tests:**
  - `SpeedCeilingsTests`: `From(8, 100)` is `(12, 250)`; `From(1, 400)` is `(3, 600)`; `From(40, 10)` is `(60, 250)`.
  - `QueryCounterTests`: a request to a seeded page with a `traceparent` header yields a count above zero for that trace and zero for an unused trace id.
  - `SpeedTests.Every_html_route_has_a_ceiling`: every `Html` sample has an entry, and the file has no entry for a route that no longer exists.
  - `SpeedTests.Page_stays_under_its_query_ceiling(string template)`: one warm-up request, then one measured request; the count is at most the ceiling. The failure message gives the measured count and the ceiling.
  - `SpeedTests.Page_stays_under_its_time_ceiling(string template)`, in the `Timing-sensitive` collection: one warm-up request, then the median of five; at most the ceiling.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~Kingshot_Utils.Tests.Speed"`; expect failures.
- [ ] **Step 3:** Implement `QueryCounter` and `SpeedCeilings`.
- [ ] **Step 4: Take the first measurement on CI, not on a PC** (the runner is slower, and that is where the gate runs). Push a commit in which the two page tests write `template, queries, medianMs` to the test output and pass; read the numbers from the run's `test-results` artifact; build `ceilings.json` from them with `SpeedCeilings.From`. Then make the tests assert.
- [ ] **Step 5:** Push again; expect green twice in a row (re-run the job once to see that the time check is steady). If a time check fails on the second run with no code change, raise that page's `ms` to the larger measurement plus half again and say so in the PR.
- [ ] **Step 6:** The PR description carries the measured table (route, queries, median ms): it is the "before" for stages 3 to 5.

---

### Task 4: Route latency in Admin → Traffic

**Branch:** `feat/route-latency`

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0048_request_log_route.sql`
- Modify: `Kingshot-Utils/Traffic/RequestLog.cs` (entry, middleware, writer insert), `Kingshot-Utils/Traffic/TrafficStats.cs`, `Kingshot-Utils/Controllers/AdminTrafficController.cs`, `Kingshot-Utils/Views/AdminTraffic/Index.cshtml`, `Kingshot-Utils/Settings/SiteSettings.cs`, `Kingshot-Utils/Resources/SharedResource.resx` and `.ar.resx`
- Test: `Kingshot-Utils.Tests/Admin/RequestLogTests.cs`, `Kingshot-Utils.Tests/Admin/TrafficPageTests.cs`, new `Kingshot-Utils.Tests/Admin/RouteLatencyTests.cs`

**Interfaces:**
- Migration: `ALTER TABLE request_log ADD COLUMN route VARCHAR(200) NULL, ALGORITHM=INSTANT;` and nothing else. No index: the report reads a time window through the existing `utc` key.
- `RequestLogEntry` gains `string? Route`: after `next` returns, `(context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText`, cut to 200 characters; null when no route matched.
- `public sealed record RouteLatency(string Route, long Samples, int P50Ms, int P95Ms, int MaxMs);`
- `TrafficStats.RouteLatencyAsync(TrafficQuery query, CancellationToken ct) : Task<IReadOnlyList<RouteLatency>>`: over the same filter and window as the summary, rows with a non-null route only; percentiles by nearest rank (`ROW_NUMBER()` over the route ordered by `duration_ms`, the row at `CEIL(p × n)`); only routes with at least `RouteLatencyMinSamples` samples; ordered by `P95Ms` descending, then route; at most `RouteLatencyRows` rows. It uses the same query time limit (`WithTimeout`, `SummaryTimeoutSeconds`) and the same `SummaryCache` as the other summary queries, and the page treats a `TrafficTooSlowException` here as it does for the summary.
- Settings (in the Traffic page's settings card, saved by `POST /admin/traffic/settings`, both languages, with range errors): `RouteLatencyRows` default 25, range 5–200; `RouteLatencyMinSamples` default 20, range 1–100000.
- View: a fold "Slowest routes" after the stat row: a table of route, samples, p50, p95, max (ms), with the window named in its hint, and an empty state when no route has enough samples. It uses the page's existing fold and table markup.

- [ ] **Step 1: Write the failing tests:**
  - `RequestLogTests`: a request to `/players/{id}` for a seeded player is stored with `route = "players/{id}"` (pin the exact text the framework gives); a request to an unknown path is stored with `route` null.
  - `RouteLatencyTests`: with 100 inserted rows for one route with durations 1…100 ms, the result is `Samples 100, P50Ms 50, P95Ms 95, MaxMs 100`; a route with fewer than `RouteLatencyMinSamples` rows is left out; rows with a null route are left out; with `RouteLatencyRows = 5` and seven qualifying routes, five come back, slowest p95 first; rows outside the window are not counted.
  - `TrafficPageTests`: the page shows the fold with the route, its sample count and p95, in English and in Arabic; with no qualifying route it shows the empty state; the two settings save, reload with the saved values, reject out-of-range values with their error, and the inputs carry the right `min` and `max`.
  - Migration: the existing migration tests still pass (the template database rebuilds because the migration set changed).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RouteLatencyTests|FullyQualifiedName~RequestLogTests|FullyQualifiedName~TrafficPageTests"`; expect failures.
- [ ] **Step 3:** Add the migration, `Route` on the entry, the middleware line and the writer's insert column.
- [ ] **Step 4:** Implement `RouteLatencyAsync` and the two settings (follow how `ClaimRunWorkers` was added: `SiteSettings` min/max constants and property, the form model, validation, the view input, the resource keys in both files).
- [ ] **Step 5:** Add the fold to the view.
- [ ] **Step 6:** Run the three classes; expect all pass. Push for the full suite.
- [ ] **Step 7:** The PR tells the owner: after deploy the fold fills as new requests arrive (older rows have no route), and to look at Admin → Traffic after a day.

---

### Task 5: Browser journeys

**Branch:** `test/browser-journeys`, stacked on Task 2.

**Files:**
- Create: `Kingshot-Utils.Journeys/Kingshot-Utils.Journeys.csproj` (xunit 2.9.3, `Microsoft.Playwright`, references `Kingshot-Utils.Tests` for `SeededSite` and the app), added to `Kingshot-Utils.slnx`
- Create: `Kingshot-Utils.Journeys/JourneySite.cs`, `Browser.cs`, `JourneyPage.cs`, `JourneyTheoryAttribute.cs`, and one file per journey under `Kingshot-Utils.Journeys/Journeys/`
- Modify: `.github/workflows/image.yml` (test job)

**Interfaces:**
- Consumes: `SeededSite` (Task 2).
- Produces:
  - `JourneySite`: a collection fixture holding one `SeededSite` served on a real local port (`WebApplicationFactory`'s Kestrel support in .NET 10: `UseKestrel` then `StartServer`; check the current API in the Microsoft docs before writing it) with `string BaseUrl`.
  - `Browser`: a collection fixture that starts one headless Chromium for the run. When Chromium is not installed: in CI (`CI=true`) every journey fails with "Chromium is not installed; run the Playwright install step"; on a PC the journeys show as skipped with that reason (`JourneyTheoryAttribute`, the same rule as Task 1's `NodeFact`).
  - `JourneyPage`: opens a page in a context of a given width (390×844 or 1280×800) and language (`en`, `ar`, set with the `.AspNetCore.Culture` cookie), records console errors and any response with status 500 or above, and has `Task AssertCleanAsync()`: no console error, no failed response, `document.documentElement.scrollWidth <= clientWidth + 1`, and `<html dir>` right for the language.
  - Each journey is a `[JourneyTheory]` over the four combinations `(390, en)`, `(390, ar)`, `(1280, en)`, `(1280, ar)` and ends with `AssertCleanAsync()` on every page it visited.

**Journeys** (spec 6.2 item 1), each asserting what a visitor would see, by role and visible text or `data-*` hook, never by CSS class (stage 3 renames those):

| File | Journey |
|---|---|
| `HomeJourney.cs` | Home loads; the five tabs are reachable (through the menu at 390); switching language with the site's own switcher flips `dir` and keeps the page. |
| `FindPlayerJourney.cs` | From the player search, type the seeded player's name, pick the suggestion, land on the profile showing the name. |
| `AllianceSignUpJourney.cs` | Find the seeded alliance, open its page, follow the link to the event sign-up, see the sign-up form with its fields. |
| `KvkJourney.cs` | Open KvK, go to the seeded kingdom's KvK page, see the matchup. |
| `GiftCodesJourney.cs` | Gift codes list shows the seeded code and its copy control. |
| `SignInJourney.cs` | Sign in through the test sign-in endpoint, open `/account`, see the user's name; sign out returns to a signed-out header. |
| `AdminJourney.cs` | Owner signs in at `/admin/login`, sees the overview, then opens one page from each category: `/admin/events`, `/admin/gift-codes`, `/admin/users`, `/admin/keys`, `/admin/settings`; each shows its title and the admin menu. |

- [ ] **Step 1:** Create the project and the fixtures with one journey (`HomeJourney`) written first as the failing test; run `dotnet test Kingshot-Utils.Journeys --artifacts-path .testbuild`; expect failure (no project, then no browser).
- [ ] **Step 2:** Install Chromium for local work with the project's `playwright.ps1 install chromium` (about 400 MB under `%LOCALAPPDATA%\ms-playwright`; say so in the PR so the owner can remove it afterwards). Make `HomeJourney` pass in all four combinations.
- [ ] **Step 3:** Add the other six journeys, one commit each, each seen failing before it passes (for example by asserting the wrong name first).
- [ ] **Step 4:** Fix what the journeys find (a console error, a horizontal scroll at 390px, a broken RTL page). Each fix is listed in the PR with the page and the cause. A fix that would be more than a few lines is reported, not made here.
- [ ] **Step 5:** CI, in the test job after the main suite's steps: build the journey project; cache `~/.cache/ms-playwright` keyed on the Playwright package version; `pwsh Kingshot-Utils.Journeys/bin/Release/net10.0/playwright.ps1 install --with-deps chromium`; `dotnet test Kingshot-Utils.Journeys -c Release --logger "trx;LogFileName=journeys.trx" --results-directory TestResults`; on failure upload Playwright traces and screenshots as the artifact `journey-traces`. The deploy job already needs the test job, so a failed journey blocks a deploy.
- [ ] **Step 6:** Push; expect the journeys to run (not skip) and pass, and the whole test job to stay under 15 minutes. Report the journeys' own duration in the PR.

---

### Task 6: Load script and baseline record

**Branch:** `ops/load-script`

**Files:**
- Create: `scripts/load/load.cs` (a .NET 10 file-based program, run with `dotnet run scripts/load/load.cs -- …`; no Node, no new tool to install), `scripts/load/paths.txt`, `docs/ops/load-baseline.md`

**Interfaces:**
- `load.cs` options: `--base <url>` (required), `--paths <file>` (default `scripts/load/paths.txt`, one path per line), `--concurrency <n>` (default 10), `--seconds <n>` (default 30), `--cookie <name=value>` (optional, for a site behind sign-in; never written to output), `--self-test`.
- It refuses to run against `kingshot.wacns.com` unless `--allow-live` is also given, and prints a one-line warning when it is.
- Output: per path and in total: requests, errors (status ≥ 500 or no answer), requests per second, p50, p95 and max in ms; then the same as a Markdown table ready to paste.
- `--self-test` checks the percentile function on known input (durations 1…100 give p50 50, p95 95) and exits non-zero on a mismatch.

- [ ] **Step 1:** Write `load.cs` with `--self-test` first; run `dotnet run scripts/load/load.cs -- --self-test`; expect it to fail until the percentile function is right, then pass.
- [ ] **Step 2:** Implement the run loop; try it against a local run of the app.
- [ ] **Step 3:** Write `docs/ops/load-baseline.md`: what the script measures, the exact command, how to start the app on test data, and a dated baseline table.
- [ ] **Step 4: Needs the owner's tunnel.** The baseline numbers come from the app running locally on `kingshot_test` through the owner's tunnel on port 3307. If the tunnel is not open, leave the table with the command and an empty dated row, and say in the PR that the owner (or a later session with the tunnel open) fills it in.
- [ ] **Step 5:** Commit, push, open the PR (docs and a script only; CI's `changes` job will still treat `scripts/` as code and run the suite).

---

## After the last task

A whole-stage review on the top of the stack (Tasks 2, 3 and 5 together) and on Tasks 1, 4 and 6: the five Review Focus lines, each checked against the code and a test. Then the owner decides the merge order; Task 2 merges before 3 and 5.
