# Diagnostics and Code Quality Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Bring wapi.remoteapps.com's code-quality setup into Kingshot-Utils, and give the owner one place to find out what went wrong: every error, warning and request carries one trace id, the error page shows it as the reference, and the admin area can look up everything recorded under it.

**Architecture:** One correlation id everywhere, the W3C trace id of `Activity.Current` (32 hex characters). An exception-recording middleware writes `error_log`; a database `ILoggerProvider` writes warnings and errors from anywhere (requests and background jobs) to `app_log` through a bounded channel, like `RequestLogWriter`; `request_log` and `audit_log` gain a `trace_id` column. OpenTelemetry adds spans for ASP.NET Core, outgoing HTTP (MightPulse) and MySqlConnector, exported over OTLP only when an endpoint is configured. Admin gets Errors, Logs and a per-trace view joining all four.

**Tech Stack:** ASP.NET Core MVC (.NET 10), MySQL via `IMySqlDb`, `System.Threading.Channels`, OpenTelemetry .NET (`OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`), CSharpier 1.2.6 (already installed as a global tool), xUnit with `SiteFactory`.

**Spec:** User request 2026-11-14 ("code quality + errors", "loggers and audit log and exception logging for tracing and more debug information"); source patterns in `C:\Users\ABU-LAYLA\source\Workspaces\wapi.remoteapps.com\Dev` (`.editorconfig`, `Directory.Build.props`, `.claude/hooks/format.ps1`, `RemoteApps.Lib/Foundation/LOG_Helper.cs` `CatchSystemError`). Existing behaviour to keep: `Kingshot-Utils/Audit/AuditLog.cs`, `Kingshot-Utils/Traffic/RequestLog.cs`.

## Global Constraints

- Logging never changes what a visitor gets: every write is fire-and-forget or swallowed with a console log, like `AuditLog` and `RequestLogWriter`.
- Nothing secret or personal beyond what `request_log` already keeps is stored: no request bodies, no form values, no cookies, no `Authorization` header; query strings pass through `RequestLog.RedactQuery`.
- Stored text is capped: message 2,000 characters, exception text (type, message and stack) 8,000.
- Stack traces and messages are shown only in the owner's admin area, never on the public error page.
- The public reference is the 32-hex trace id; admin lookups accept any prefix of 8 or more characters.
- Retention settings, editable in admin: `ErrorLogRetentionDays` 30, `AppLogRetentionDays` 14, `AppLogMinLevel` `Warning` (0 keeps forever for the day settings).
- New admin pages follow `_AdminNav.cshtml` tabs and exist in English and Arabic.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<filter>" -- xUnit.MaxParallelThreads=2`.

## Defaults decided here (log in `decisions.md`)

- CSharpier formats the whole solution once, in its own commit, so the format hook never mixes reformatting into feature diffs. `printWidth` 140 (the codebase already runs long lines).
- Analyzers run as warnings, never errors, as in wapi; the build stays green.
- `.editorconfig` keeps Kingshot-Utils' own style where it differs from wapi's: `var` is preferred everywhere (wapi suggests explicit types for built-ins).
- OTLP export is off unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set; traces are still created so ids exist.

## Review Focus

1. **A logging write that itself fails or logs** (database down): no recursion and no request failure. Pinned in Task 3 (`Database_logger_ignores_its_own_and_MySqlConnector_categories` and `Logging_survives_a_database_outage`).
2. **A burst of errors** (a crash loop logging every second): the channel drops rather than blocks requests or grows memory. Pinned in Task 3 (`Full_queue_drops_instead_of_blocking`).
3. **Development mode**, where the developer exception page replaces the error page: the error is still recorded with its trace id. Pinned in Task 2 (`Errors_are_recorded_in_development_too`).
4. **A 500 from the status-code path** (`/status/500`, no exception object): it shows the same trace id as the failed request and does not create a second error row. Pinned in Task 2 (`Status_page_shows_the_failed_requests_trace_id`).
5. **A secret in a query string or exception message** (an API key in a MightPulse URL in an `HttpRequestException`): redacted before storage. Pinned in Task 2 (`Recorded_errors_redact_keys_in_urls`).

---

### Task 1: Code-quality setup

**Files:**
- Create: `.editorconfig` (repository root; wapi's file with `csharp_style_var_for_built_in_types` and `csharp_style_var_elsewhere` set to `true:suggestion`)
- Create: `Directory.Build.props` (repository root; wapi's three properties: `EnableNETAnalyzers` true, `AnalysisLevel` `latest-recommended`, `AnalysisMode` `Recommended`)
- Create: `.csharpierrc.json` (`{ "printWidth": 140 }`) and `.csharpierignore` (`**/bin/**`, `**/obj/**`, `**/wwwroot/lib/**`, `.claude/**`)
- Create: `.claude/hooks/format.ps1` (wapi's hook, unchanged) and register it in `.claude/settings.local.json` as a `PostToolUse` hook on `Write|Edit` next to the existing `Stop` hook
- Modify: every `.cs` file (one mechanical CSharpier pass)

- [ ] **Step 1: Add the config files** and build: `dotnet build Kingshot-Utils.slnx --artifacts-path .testbuild` → succeeds; record the warning count it prints.
- [ ] **Step 2: Commit** the config files alone: `chore: editorconfig and .NET analyzers from wapi.remoteapps.com`.
- [ ] **Step 3: Format the solution**: `csharpier format .` → then build → succeeds with no new errors.
- [ ] **Step 4: Run the full suite** (background, about 18 minutes) → 0 failed.
- [ ] **Step 5: Commit** the formatting alone: `style: format the solution with CSharpier (no behaviour change)`.
- [ ] **Step 6: Add the hook**, then prove it fires: add two blank lines to a `.cs` file with Edit, confirm the hook removed them, revert.

### Task 2: Error log with one reference

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0019_diagnostics.sql` (`error_log`, `app_log`, and `ALTER TABLE request_log ADD trace_id CHAR(32) NULL, ADD KEY ix_request_log_trace (trace_id)`; `ALTER TABLE audit_log ADD trace_id CHAR(32) NULL, ADD KEY ix_audit_log_trace (trace_id)`)
- Create: `Kingshot-Utils/Diagnostics/TraceRef.cs`, `Kingshot-Utils/Diagnostics/ErrorLog.cs`, `Kingshot-Utils/Diagnostics/ErrorRecordingMiddleware.cs`, `Kingshot-Utils/Diagnostics/Redact.cs`
- Modify: `Kingshot-Utils/Program.cs` (middleware right after `IpBlockMiddleware`, before the exception handler), `Controllers/HomeController.cs:28-30` and `Controllers/StatusController.cs:24` (both use `TraceRef.Current(HttpContext)`), `Views/Shared/Error.cshtml` (reference rendered `dir="ltr"`), `Settings/SiteSettings.cs`
- Test: `Kingshot-Utils.Tests/Diagnostics/ErrorLogTests.cs`

**Interfaces:**
- Produces: table `error_log(id BIGINT AUTO_INCREMENT PRIMARY KEY, utc DATETIME(6) NOT NULL, trace_id CHAR(32) NOT NULL, source VARCHAR(20) NOT NULL, method VARCHAR(10) NULL, path VARCHAR(500) NULL, query VARCHAR(1000) NULL, user_id BIGINT NULL, ip VARCHAR(45) NULL, exception_type VARCHAR(200) NOT NULL, message VARCHAR(2000) NOT NULL, detail TEXT NOT NULL, KEY (utc), KEY (trace_id), KEY (exception_type, utc))`.
- Produces: `public static class TraceRef { public static string Current(HttpContext context); }` returning `Activity.Current?.TraceId.ToHexString()` or, when no activity, a stable 32-hex id stored once in `HttpContext.Items`.
- Produces: `public static class Redact { public static string Text(string? text); }` (replaces values of `key`, `api_key`, `token`, `password`, `secret` query parameters and `Bearer …` tokens with `***`; used by Tasks 2 and 3).
- Produces: `public sealed record ErrorEntry(long Id, DateTime Utc, string TraceId, string Source, string? Method, string? Path, string? Query, long? UserId, string? Ip, string ExceptionType, string Message, string Detail);` and `public sealed class ErrorLog(IMySqlDb db, ISiteSettingsService settings, TimeProvider time, ILogger<ErrorLog>? logger = null)` with `Task RecordAsync(Exception ex, string traceId, string source, HttpContext? context, CancellationToken ct)`, `Task<(IReadOnlyList<ErrorEntry> Rows, int Total)> SearchAsync(string? traceIdPrefix, string? text, int page, CancellationToken ct)`, `Task<ErrorEntry?> GetAsync(long id, CancellationToken ct)`, `Task<IReadOnlyList<ErrorEntry>> ForTraceAsync(string traceId, CancellationToken ct)`; prunes past `ErrorLogRetentionDays` at most hourly.

- [ ] **Step 1: Write the failing tests** (a test-only controller action that throws, registered through `ConfigureTestServices` the way existing tests add fakes):
  - `Unhandled_error_is_recorded_and_the_page_shows_its_reference`: in Production mode (`SiteFactory.WithConfig("environment", "Production")` or `UseEnvironment`), the response is the error page with a 32-hex reference, and `error_log` has one row with that `trace_id`, the exception type and the path.
  - `Errors_are_recorded_in_development_too`.
  - `Status_page_shows_the_failed_requests_trace_id` (one row, same id on the page).
  - `Recorded_errors_redact_keys_in_urls`: exception message containing `?key=abc123&kid=1` → stored message contains `key=***`, not `abc123`.
  - `Error_log_write_failure_does_not_change_the_response`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~ErrorLogTests"` → fails.
- [ ] **Step 3: Implement.** The middleware catches, records (awaited, swallowed on failure), sets `HttpContext.Items["error.recorded"]`, and rethrows so the existing handler or developer page still renders.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~PublicPagesTests|FullyQualifiedName~HeadersAndPreviews` → passes.
- [ ] **Step 5: Commit** `feat(diagnostics): error log keyed by the trace id the error page shows`.

### Task 3: Application log in the database

**Files:**
- Create: `Kingshot-Utils/Diagnostics/DbLoggerProvider.cs` (provider, logger and the hosted writer in one file, like `RequestLog.cs`)
- Modify: `Kingshot-Utils/Program.cs` (`builder.Logging.AddProvider(...)` via a singleton, writer registered as hosted service), `Settings/SiteSettings.cs`
- Test: `Kingshot-Utils.Tests/Diagnostics/AppLogTests.cs`

**Interfaces:**
- Consumes: `Redact.Text`, `TraceRef` (Task 2).
- Produces: table `app_log(id BIGINT AUTO_INCREMENT PRIMARY KEY, utc DATETIME(6) NOT NULL, level VARCHAR(12) NOT NULL, category VARCHAR(200) NOT NULL, event_id INT NULL, message VARCHAR(2000) NOT NULL, exception TEXT NULL, trace_id CHAR(32) NULL, span_id CHAR(16) NULL, KEY (utc), KEY (trace_id), KEY (level, utc))` (in `0019_diagnostics.sql`).
- Produces: `public sealed record AppLogEntry(long Id, DateTime Utc, string Level, string Category, int? EventId, string Message, string? Exception, string? TraceId);` and `public sealed class AppLogStore(IMySqlDb db)` with `SearchAsync(string? level, string? category, string? traceIdPrefix, string? text, int page, CancellationToken)` and `ForTraceAsync(string traceId, CancellationToken)`.
- The logger is enabled at `SiteSettings.AppLogMinLevel` and above, skips categories starting with `Kingshot_Utils.Diagnostics` and `MySqlConnector`, queues into a `Channel.CreateBounded` of capacity 5,000 with `DropWrite`, and the writer flushes every 2 seconds in multi-row inserts. Exceptions logged with an `Exception` argument from background services (`source` = category) are also recorded in `error_log` through `ErrorLog.RecordAsync`.

- [ ] **Step 1: Write the failing tests:**
  - `Warnings_and_errors_reach_app_log_with_the_trace_id` (log inside an activity → row with that trace id).
  - `Information_is_skipped_at_the_default_level_and_kept_when_lowered`.
  - `Database_logger_ignores_its_own_and_MySqlConnector_categories`.
  - `Full_queue_drops_instead_of_blocking` (5,001 writes return immediately; at most 5,000 queued).
  - `Logging_survives_a_database_outage` (writer with a failing `IMySqlDb` keeps running and the request still succeeds).
  - `Background_exceptions_land_in_error_log` (a `HomeRefreshJob` warning with an exception produces an `error_log` row with `source` set to its category).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AppLogTests"` → fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter → passes.
- [ ] **Step 5: Commit** `feat(diagnostics): warnings and errors from anywhere are kept in app_log`.

### Task 4: Trace ids on requests and audit rows, and OpenTelemetry

**Files:**
- Modify: `Kingshot-Utils/Kingshot-Utils.csproj` (the four OpenTelemetry packages, latest stable versions at least two weeks old)
- Create: `Kingshot-Utils/Diagnostics/Telemetry.cs` (`AddSiteTelemetry(this IServiceCollection, IConfiguration)`; `public static readonly ActivitySource Source = new("Kingshot-Utils")`)
- Modify: `Traffic/RequestLog.cs` (entry and insert carry `trace_id`), `Audit/AuditLog.cs` (insert carries `trace_id` when written inside a request), `MightPulse/MightPulseHttpClient.cs` (a `Telemetry.Source` activity per call, tagged with the resource kind and outcome, never the key), `Crawler/CrawlerJob.cs` and `MightPulse/Storage/HomeRefreshJob.cs` (one activity per tick so background logs share a trace id), `Program.cs`
- Test: `Kingshot-Utils.Tests/Diagnostics/TracingTests.cs`

**Interfaces:**
- Consumes: Task 2 migration columns.
- Produces: `request_log.trace_id` and `audit_log.trace_id` filled; spans from `Microsoft.AspNetCore`, `System.Net.Http`, `MySqlConnector` and `Kingshot-Utils`; OTLP exporter added only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

- [ ] **Step 1: Write the failing tests:**
  - `Request_log_rows_carry_the_trace_id` (response header `traceparent` is not required; read the row after a GET and compare with the id the error page or a test endpoint reports).
  - `Audit_rows_carry_the_trace_id_of_the_admin_request`.
  - `MightPulse_calls_create_spans_without_the_api_key` (an `ActivityListener` on `Kingshot-Utils` sees one activity per call; no tag value contains the key).
  - `Background_ticks_get_their_own_trace_id`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~TracingTests"` → fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~RequestLogTests|FullyQualifiedName~Audit|FullyQualifiedName~MightPulse` → passes.
- [ ] **Step 5: Commit** `feat(diagnostics): one trace id across requests, audit rows, logs and spans`.

### Task 5: Admin Errors, Logs and Trace pages

**Files:**
- Create: `Kingshot-Utils/Controllers/AdminDiagnosticsController.cs` (`GET /admin/errors`, `GET /admin/errors/{id}`, `GET /admin/logs`, `GET /admin/trace/{traceId}`; owner-only like the other admin controllers)
- Create: `Kingshot-Utils/Views/AdminDiagnostics/Errors.cshtml`, `Error.cshtml`, `Logs.cshtml`, `Trace.cshtml`
- Modify: `Views/Shared/_AdminNav.cshtml` (tabs "Errors" and "Logs" after Audit), `Views/Admin/Index.cshtml` and `Controllers/AdminController.cs` (the three retention/level settings, validated: days 0–3650, level one of `Information`, `Warning`, `Error`), `Views/AdminTraffic/Index.cshtml` and `Views/AdminAudit/Index.cshtml` (each row's trace id links to `/admin/trace/{id}`), both `.resx` files
- Test: `Kingshot-Utils.Tests/Diagnostics/DiagnosticsPagesTests.cs`

**Interfaces:**
- Consumes: `ErrorLog`, `AppLogStore`, the request-log and audit readers, each with a `ForTraceAsync(string traceId, CancellationToken)` (add the two missing ones in this task).

- [ ] **Step 1: Write the failing tests:**
  - `Only_the_owner_can_open_diagnostics` (anonymous and signed-in users get the admin redirect or 403).
  - `Errors_page_finds_an_error_by_reference_prefix` (first 8 characters of the reference).
  - `Trace_page_joins_request_errors_logs_and_audit` (seed one of each with the same trace id → all four sections list it).
  - `Logs_page_filters_by_level_and_text`.
  - `Diagnostics_pages_render_in_arabic`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~DiagnosticsPagesTests"` → fails.
- [ ] **Step 3: Implement.** The trace page orders everything by time in one list with a type label per row; the error detail shows the stack in a `<pre dir="ltr">`.
- [ ] **Step 4: Run** the filter, then the full suite in the background → 0 failed.
- [ ] **Step 5: Commit** `feat(diagnostics): admin pages for errors, logs and everything under one trace id`.

### Task 6: Small UI kit (tap to copy, loading placeholders)

Patterns from `web.remoteapps.com` (`Shared.js` copy-to-clipboard on header numbers, `.skeleton` placeholders), rebuilt without inline styles or scripts.

**Files:**
- Modify: `Kingshot-Utils/wwwroot/js/site.js` (copy handler; busy state during refresh in place), `Kingshot-Utils/wwwroot/css/site.css` (`.copy-btn`, `.skeleton`, `main[aria-busy="true"]` placeholder state, both honouring `prefers-reduced-motion`)
- Create: `Kingshot-Utils/Views/Shared/_CopyButton.cshtml` (model: the value and an accessible label key)
- Modify: `Views/Players/Profile.cshtml` (governor id, coordinates), `Views/Kingdoms/Details.cshtml` (kingdom number), `Views/Alliances/Details.cshtml` (each roster governor id), `Views/Players/Search.cshtml` (each result's id), `Views/Shared/_Layout.cshtml` (one visually hidden `aria-live="polite"` region `#copy-status`), both `.resx` files (`Copy.Label` "Copy {0}", `Copy.Done` "Copied", `Copy.Failed` "Couldn't copy. Select the number and copy it.")
- Test: `Kingshot-Utils.Tests/Js/copy-harness.js` (run from `SiteJsReloadCapTests` like the other harnesses), `Kingshot-Utils.Tests/Features/CopyButtonTests.cs`

**Interfaces:**
- Produces: markup contract `<button type="button" class="copy-btn" data-copy="{value}" aria-label="{Copy.Label}">` with a 44px touch target; `site.js` writes the value with `navigator.clipboard.writeText`, falls back to a temporary off-screen `<textarea>` with `document.execCommand("copy")`, then announces `Copy.Done` or `Copy.Failed` in `#copy-status` (texts come from `data-copied` / `data-copy-failed` on that region) and marks the button `data-copied` for 2 seconds. During refresh in place, `<main>` has `aria-busy="true"` until the new content is swapped in or the fallback navigation starts.

- [ ] **Step 1: Write the failing tests:**
  - harness `copy-harness.js`: a click on a stub `[data-copy="183828662"]` calls `clipboard.writeText("183828662")` and puts "Copied" in the live region; with `clipboard` missing, the fallback runs; with both failing, the region says the failure text.
  - harness addition in `refresh-in-place-harness.js`: `main` gets `aria-busy="true"` on submit and loses it after the swap and after a failed fetch.
  - `Profile_ids_have_copy_buttons` (profile HTML has `data-copy="183828662"` and the coordinates value), `Roster_ids_have_copy_buttons`, `Copy_buttons_render_in_arabic` (`aria-label` uses the Arabic text).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SiteJs|FullyQualifiedName~CopyButtonTests"` → fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~HeadersAndPreviews|FullyQualifiedName~PlayersPagesTests|FullyQualifiedName~AlliancesPagesTests` → passes.
- [ ] **Step 5: Commit** `feat(ui): tap to copy ids and a busy state while data refreshes`.
