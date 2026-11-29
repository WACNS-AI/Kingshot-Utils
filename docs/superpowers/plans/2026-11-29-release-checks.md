# Release checks and recovery Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Tests gate every PR and every deploy, each deploy proves it is serving the right commit with a working
database, and rollback and restore have a written, runnable path.

**Architecture:**
- A tiny anonymous `/healthz` minimal-API endpoint reports the baked-in commit and a 3-second `SELECT 1`.
- `image.yml` gains a `test` job with a MySQL 8.0 service; deploy waits for it, then polls `/healthz` through the
  public address.
- A manual run with an `image_tag` input redeploys an earlier image.
- A restore-drill shell script and a drill-record template cover recovery.

**Tech Stack:** ASP.NET Core (.NET 10) minimal API, Dapper `IMySqlDb`, xUnit + `SiteFactory`, GitHub Actions, bash.

**Spec:** `docs/superpowers/specs/2026-11-29-release-checks-design.md` (parent:
`docs/superpowers/specs/2026-11-28-system-improvements.md` section 1)

## Global Constraints

- `/healthz` body is exactly `{"commit":"<sha7>","db":"ok"}` (200) or `{"commit":"<sha7>","db":"down"}` (503); nothing else is ever exposed.
- `/healthz`: anonymous, GET only, `Cache-Control: no-store`, works with RequireSignIn on, never written to the request log, no rate-limit policy.
- DB check is `SELECT 1` with a 3-second limit.
- Commit comes from env/config `APP_COMMIT` (set from the Docker build arg `GIT_SHA`), first 7 characters, `unknown` when unset or blank.
- CI MySQL service: `mysql:8.0`, `--character-set-server=utf8mb4 --collation-server=utf8mb4_0900_ai_ci`; tests read `ConnectionStrings__TestServer`.
- Test command: `dotnet test Kingshot-Utils.Tests -- xUnit.MaxParallelThreads=2` with a TRX logger; results artifact and job summary with `if: always()`.
- Deploy `needs: [build, test]`; readiness polls `${PUBLIC_URL}/healthz` every 10 s up to `READY_TIMEOUT_SECONDS`; `PUBLIC_URL` = `vars.PUBLIC_URL` default `https://kingshot.wacns.com`; timeout = `vars.READY_TIMEOUT_SECONDS` default `300`.
- Manual run input `image_tag` (`sha-xxxxxxx`): skips build and test, deploys that tag, expects that commit.
- Never touch the live `kingshot` or `kingshot_test` databases from CI or tests.
- Tests locally: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2` (full suite only under the shared lock `.claude/worktrees/.kc-fullsuite.lock`).

## Review Focus

1. A database that **hangs** (not errors) must still give a 503 within about 3 s, never a stuck request. Task 1 test `Hanging_database_answers_down_within_the_limit`.
2. `/healthz/` with a trailing slash, `/HEALTHZ`, or a query string must still answer and still stay out of the request log. Task 1 tests `Variants_of_the_path_answer` and `Health_requests_are_never_logged`.
3. During a rollover the public address returns Cloudflare 502 HTML, an old commit, or non-JSON. The poller must keep polling until the deadline, never fail early on a parse error. Task 2 puts the parse in a tolerant `jq -r '.commit // empty' 2>/dev/null` step, and the reviewer checks the loop.
4. A manual rollback naming a tag that does not exist must fail at the pull step with a clear message. It must not report success while the old image keeps serving. Task 2: the readiness step expects the commit from the tag, so a mismatch fails.
5. A manual run without `image_tag` behaves exactly like a push to main (build, test, deploy, readiness). Task 2: the reviewer checks the `if:` expressions.

---

### Task 1: `/healthz` endpoint

**Files:**
- Create: `Kingshot-Utils/Diagnostics/HealthEndpoint.cs`
- Modify: `Kingshot-Utils/Program.cs` (map it next to `MapStaticAssets`), `Kingshot-Utils/Traffic/RequestLog.cs` (`Build` returns null for health paths), `Dockerfile` (final stage `ARG GIT_SHA` → `ENV APP_COMMIT=$GIT_SHA`)
- Test: `Kingshot-Utils.Tests/Diagnostics/HealthEndpointTests.cs`

**Interfaces:**
- Produces: `public static class HealthEndpoint { public const string Path = "/healthz"; public static string Commit(IConfiguration config); public static bool IsHealthPath(string path); public static IEndpointConventionBuilder MapHealthz(this IEndpointRouteBuilder app); }`
- `IsHealthPath` is case-insensitive and ignores one trailing slash.
- Consumes: `IMySqlDb.ExecuteScalarAsync<int>("SELECT 1", ct: linkedCt)` with a `CancellationTokenSource` of 3 s linked to `RequestAborted`. A timeout, any exception or a cancelled token gives `down`, unless the client itself aborted.

- [ ] **Step 1: Write failing tests** in `HealthEndpointTests` (use `SiteFactory`; set `APP_COMMIT` through the factory's config overrides; replace `IMySqlDb` via `WithWebHostBuilder(...ConfigureServices)` for the failing and hanging cases):
  - `Healthy_site_reports_commit_and_ok`: `APP_COMMIT=abcdef1234` → 200, JSON `commit=="abcdef1"`, `db=="ok"`, header `Cache-Control` contains `no-store`, and the body has exactly those two properties.
  - `Unset_commit_reports_unknown`: no `APP_COMMIT` → `commit=="unknown"`.
  - `Failing_database_answers_down`: an `IMySqlDb` that throws → 503, `db=="down"`, and the body contains no exception text.
  - `Hanging_database_answers_down_within_the_limit`: an `IMySqlDb` whose `ExecuteScalarAsync` awaits `Task.Delay(30s, ct)` → 503 and elapsed `< 6 s`.
  - `Answers_while_the_site_requires_sign_in`: save settings with `RequireSignIn = true` → anonymous GET is 200.
  - `Variants_of_the_path_answer` (Theory: `/healthz/`, `/HEALTHZ`, `/healthz?x=1`) → 200.
  - `Only_get_is_allowed`: POST → 405.
  - `Health_requests_are_never_logged` (Theory: `/healthz`, `/healthz/`, `/HealthZ`): `RequestLog.Build(ctx, settings, now, elapsed, false)` on a `DefaultHttpContext` with that path is `null`, even with `RequestLogBots`/`RequestLogStaticFiles` on.
- [ ] **Step 2: Run** `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "FullyQualifiedName~HealthEndpointTests"`. Expected: they fail (no endpoint).
- [ ] **Step 3: Implement** `HealthEndpoint`.
  - Write the JSON with `Results.Json(new { commit, db }, statusCode: ...)` and set `no-store`.
  - Map with `.AllowAnonymous()` and `.DisableRateLimiting()`.
  - Add the `IsHealthPath` early return at the top of `RequestLog.Build`.
- [ ] **Step 4: Run** the same filter, then `--filter "FullyQualifiedName~Diagnostics|FullyQualifiedName~Traffic"`. Expected: all pass.
- [ ] **Step 5: Commit** `Add /healthz: running commit and database check`.

### Task 2: CI tests, deploy readiness, rollback input

**Files:**
- Modify: `.github/workflows/image.yml`

**Interfaces:**
- Consumes: `/healthz` from Task 1; the `GIT_SHA` build arg.
- Produces: job ids `build`, `test`, `deploy` (the `test` id becomes a required check after merge); `workflow_dispatch` input `image_tag`.

- [ ] **Step 1: `workflow_dispatch.inputs.image_tag`**: an optional string with the description "Redeploy an earlier image, e.g. sha-1a2b3c4 (skips build and test)".
- [ ] **Step 2: build job.**
  - Add `if: inputs.image_tag == ''`. On push and PR events `inputs` is empty, so the job runs.
  - Pass `build-args: GIT_SHA=${{ github.sha }}` to the build-push step.
- [ ] **Step 3: test job.**
  - Uses the same `if:` as the build job, `runs-on: ubuntu-latest` and `timeout-minutes: 45`.
  - Service `mysql` (`mysql:8.0`): root password `test`, port 3306, the flags from Global Constraints, health check `mysqladmin ping`.
  - Steps:
    1. `actions/checkout@v4`.
    2. `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x`.
    3. `dotnet test Kingshot-Utils.Tests -c Release --logger "trx;LogFileName=results.trx" --results-directory TestResults -- xUnit.MaxParallelThreads=2`, with env `ConnectionStrings__TestServer: Server=127.0.0.1;Port=3306;User ID=root;Password=test`.
    4. With `if: always()`: upload `TestResults/` as artifact `test-results` with `actions/upload-artifact@v4`.
    5. With `if: always()`: a bash step reads the TRX `<Counters>` with `grep -o` and appends `Passed X, failed Y, total Z` to `$GITHUB_STEP_SUMMARY`. If the file is missing, it writes "No test results (build failed?)".
  - Add any MySQL flag the migrations need (for example `--log-bin-trust-function-creators=1` if a migration creates routines), and say why in a YAML comment.
- [ ] **Step 4: deploy job.**
  - `needs: [build, test]`.
  - `if: always() && vars.DEPLOY_HOST != '' && github.ref == 'refs/heads/main' && github.event_name != 'pull_request' && (inputs.image_tag != '' || (needs.build.result == 'success' && needs.test.result == 'success'))`.
  - The settings step writes `IMAGE_TAG` from `inputs.image_tag` when set, else `sha-${GITHUB_SHA::7}`.
  - Validate the input against `^sha-[0-9a-f]{7}$`, else fail with `::error::image_tag must look like sha-1a2b3c4`.
  - Export the expected commit (the 7 hex characters) to `$GITHUB_ENV` as `EXPECTED_COMMIT`.
- [ ] **Step 5: readiness step** after Deploy.
  - Env: `PUBLIC_URL: ${{ vars.PUBLIC_URL || 'https://kingshot.wacns.com' }}`, `READY_TIMEOUT_SECONDS: ${{ vars.READY_TIMEOUT_SECONDS || '300' }}`.
  - Loop until the deadline:
    1. `curl -s -o body -w '%{http_code}' --max-time 10 "$PUBLIC_URL/healthz"`, with `|| true`.
    2. Read `commit` and `db` with `jq -r '.commit // empty' body 2>/dev/null`, same for `db`.
    3. Success is status 200, `db=ok` and `commit=$EXPECTED_COMMIT`: print `ready: commit X after N s` and exit 0.
    4. Otherwise sleep 10.
  - At the deadline: `::error::not ready after N s: last status S, body <first 200 bytes>` and exit 1.
- [ ] **Step 6: Verify.**
  - Run `actionlint .github/workflows/image.yml` if available; otherwise check the YAML parses with `python -c "import yaml,sys;yaml.safe_load(open(sys.argv[1]))" .github/workflows/image.yml`.
  - Real verification is the PR run: `build` and `test` both green.
- [ ] **Step 7: Commit** `CI runs the test suite; deploy waits for it and checks /healthz; manual rollback by tag`.

### Task 3: Rollback guide and restore drill

**Files:**
- Create: `deploy/oracle/restore-drill.sh`, `docs/ops/recovery-drills.md`
- Modify: `docs/deploy.md` (a new "Roll back" section for the Oracle server; keep the AWS line), `deploy/oracle/setup.sh` (add `install -m 700 "$SRC/restore-drill.sh" /opt/kingshot/restore-drill.sh` in `deploy/oracle/setup.sh`)

**Interfaces:**
- Consumes: the `/opt/kingshot/.env` variables already used by `backup.sh` (`R2_*`, `MYSQL_ROOT_PASSWORD`); the backup object layout `s3://$R2_BUCKET/backups/<name>.sql.gz`; the compose service `db`.
- Produces: `/opt/kingshot/restore-drill.sh`, which writes one dated block to `/var/log/kingshot-restore-drill.log` and stdout.

- [ ] **Step 1: `restore-drill.sh`** (`set -euo pipefail`, sources `/opt/kingshot/.env`, reuses the endpoint and env setup lines from `backup.sh`):
  1. Pick the newest key under `backups/` and fail clearly if there are none.
  2. Stream it into `docker compose exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" kingshot_restore_drill'`, after `CREATE DATABASE kingshot_restore_drill`.
  3. Time the load with `date +%s`.
  4. Count rows in `users`, `players`, `alliances`, `gift_codes` and `schema_migrations`. Use whichever of these exist; check `information_schema` first.
  5. Report the newest migration id there.
  6. Use `trap` so `DROP DATABASE IF EXISTS kingshot_restore_drill` always runs.
  7. Print and append: the UTC date, the backup name with its size and age, the load seconds, the counts, the newest migration, and `result: ok|failed`.
  - The script must never write to the `kingshot` database. Every statement names `kingshot_restore_drill` explicitly.
- [ ] **Step 2: `setup.sh`** installs the script next to `backup.sh`.
- [ ] **Step 3: `docs/deploy.md` "Roll back (Oracle server)".**
  - Find the last good tag: the Actions history, or GitHub → Packages → `sha-xxxxxxx`.
  - Actions → image → Run workflow → `image_tag`.
  - Readiness confirms it.
  - The migration rule from the spec (design point 4): additive migrations are safe; otherwise restore the pre-release backup first.
  - "Restore drill": run `sudo /opt/kingshot/restore-drill.sh`, then paste the block into `docs/ops/recovery-drills.md`.
- [ ] **Step 4: `docs/ops/recovery-drills.md`**: a short intro and two empty templates, "Restore drill" (the fields the script prints) and "Rollback rehearsal" (date, from-tag, to-tag, readiness seconds, issues).
- [ ] **Step 5: Verify** with `bash -n deploy/oracle/restore-drill.sh deploy/oracle/setup.sh`, and run `shellcheck` if available.
- [ ] **Step 6: Commit** `Rollback guide and a restore drill for the Oracle server`.

### After the PR merges (controller, not a task)

Add `test` to the required status checks of ruleset "Protect main" (id 27982958) next to `build`. The owner approved
this as part of the design.
