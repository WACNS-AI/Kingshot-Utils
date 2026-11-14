# Deployment (AWS Auto Scaling + Cloudflare Tunnel) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Redeploy by pushing to `main` and setting an Auto Scaling Group's desired count (0 → N, or an instance refresh): every new EC2 instance sets itself up from a user-data script, pulls the latest image, reads its secrets from SSM Parameter Store and joins the Cloudflare tunnel, with nothing changed by hand.

**Architecture:** GitHub Actions builds a multi-architecture image (arm64 and amd64) and pushes it to the GitHub Container Registry. App nodes are disposable members of an Auto Scaling Group running two containers: the app and `cloudflared` (one shared tunnel token, so each node is one more connector). MySQL lives on one separate, always-on EC2 instance outside the group, reachable only from the app nodes' security group, with a nightly dump to Cloudflare R2. In the app, background jobs run only on the node holding a MySQL lock, and the owner-login throttle moves to the database so its limit holds across nodes.

**Tech Stack:** .NET 10, Docker with Compose v2 on Ubuntu Server 24.04 LTS (arm64), GitHub Actions + GHCR, AWS EC2 Launch Template + Auto Scaling Group, SSM Parameter Store, Cloudflare Tunnel, Cloudflare R2 (S3 API), MySQL 8.0.

**Spec:** User decisions 2026-11-14 in conversation: host on AWS EC2 (not Oracle/Lightsail); no Docker on the PC; redeploy the way their manager does (desired count 0 → N, built-in start script, nothing changed per deploy); keep the PC's own `cloudflared` for other internal apps, so the servers use a second tunnel; as free as possible. Scaling notes agreed: separate database node, migration lock (already present: `Data/MigrationRunner.cs` uses `GET_LOCK`), job leader lock, shared login throttle.

## Global Constraints

- The PC's existing tunnel and its other hostnames are never touched; the servers use a new tunnel with its own token.
- No inbound rule on app nodes' security group; the database node accepts 3306 only from the app nodes' security group.
- Secrets live only in SSM Parameter Store under `/kingshot/` (SecureString); nothing secret in the repository, the image, the launch template or user data.
- App nodes keep no state: anything on them may be deleted at any moment.
- The image is private (the repository is private); nodes pull it with a read-only GitHub token from `/kingshot/GHCR_TOKEN`.
- Instance type `t4g.small` (arm64) for app and database nodes; 20 GB gp3 disks.
- Free-first: no RDS, no load balancer, no NAT gateway; Cloudflare Tunnel, R2 (10 GB free) and GitHub Actions free minutes.
- Single-node operation (a developer machine, `docker-compose.yml`) keeps working unchanged.
- Migration `0020` is this plan's; the History plan moves to `0021`.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter "<filter>" -- xUnit.MaxParallelThreads=2`.

## Defaults decided here (log in `decisions.md`)

- Leadership is a MySQL named lock (`GET_LOCK('jobs:' + database, 0)`) held on one dedicated connection; MySQL releases it when the holder's connection or node dies, so another node takes over within one tick. No extra infrastructure.
- `Jobs:Enabled` (default `true`) lets a node opt out of jobs entirely; the lock decides among the nodes that opt in.
- Per-node in-memory limits that stay per node (documented, not changed): the live-API rate limiter and the MightPulse response cache. The background API budget is already counted in the database (`ApiCallLog`).
- Images are tagged `latest` and the commit SHA; nodes run the tag in `/kingshot/IMAGE_TAG` (default `latest`), so a rollback is one parameter change plus an instance refresh.

## Review Focus

1. **The leader node dies mid-tick** (instance terminated by a scale-in): another node must pick the jobs up, and the dead node's half-done tick must not leave a lock that blocks everyone. Pinned in Task 1 (`Leadership_moves_when_the_holder_disconnects`).
2. **Two nodes lose the database briefly**: neither may believe it still leads after its lock connection broke. Pinned in Task 1 (`A_broken_lock_connection_is_not_leadership`).
3. **Brute force spread across nodes** (Cloudflare sends attempts to different connectors): five failures from one IP lock it out everywhere. Pinned in Task 2 (`Failures_count_across_nodes`).
4. **A bad image reaches `latest`**: nodes from an instance refresh must be rollback-able without a rebuild. Covered by `IMAGE_TAG` in Task 4 and the rollback section in Task 5.
5. **User data runs before the network or Docker is ready**: the bootstrap retries pulls and parameter reads, and its log is readable without SSH. Pinned in Task 4 (`set -euo pipefail`, retry helper, log to `/var/log/kingshot-bootstrap.log`, checked by `bash -n` and `shellcheck` when available).

---

### Task 1: Job leadership

**Files:**
- Create: `Kingshot-Utils/Jobs/JobLeadership.cs`
- Modify: `Kingshot-Utils/MightPulse/Storage/HomeRefreshJob.cs`, `Kingshot-Utils/Crawler/CrawlerJob.cs`, `Kingshot-Utils/Search/SearchBackfill.cs` (each takes an optional `IJobLeadership? leadership = null` constructor parameter; null means "always lead", so tests that build jobs by hand keep working), `Kingshot-Utils/Program.cs` and `MightPulse/MightPulseServiceCollectionExtensions.cs` (register the singleton)
- Test: `Kingshot-Utils.Tests/Jobs/JobLeadershipTests.cs`

**Interfaces:**
- Produces: `public interface IJobLeadership { Task<bool> IsLeaderAsync(CancellationToken ct); }` and `public sealed class MySqlJobLeadership(IMySqlDb db, IConfiguration config, ILogger<MySqlJobLeadership>? logger = null) : IJobLeadership, IAsyncDisposable`. `IsLeaderAsync`: false when `Jobs:Enabled` is false; otherwise, if it holds an open lock connection, confirms with `SELECT IS_USED_LOCK(name) = CONNECTION_ID()` on it (false and the connection is dropped on any error); if not, opens a dedicated connection and tries `GET_LOCK(name, 0)`. Lock name: `LEFT(CONCAT('jobs:', DATABASE()), 64)`. Each job's tick (`RunOnceAsync`) returns early, doing nothing, when `IsLeaderAsync` is false; `SearchBackfill` checks once at start.

- [ ] **Step 1: Write the failing tests** (two `MySqlJobLeadership` instances on the same `SiteFactory` database stand for two nodes):
  - `Only_one_node_leads`: first `IsLeaderAsync` true, second false; calling them again keeps the same answer.
  - `Leadership_moves_when_the_holder_disconnects`: dispose the first → the second's next `IsLeaderAsync` is true.
  - `A_broken_lock_connection_is_not_leadership`: kill the first's lock connection from another connection (`KILL <id>`, id read via a test hook `internal int? LockConnectionId`) → first returns false, second becomes leader.
  - `Jobs_disabled_never_lead`: `Jobs:Enabled=false` → false even with no other node.
  - `Home_job_does_nothing_on_a_follower`: a `HomeRefreshJob` given a leadership that answers false makes no refresher call (fake refresher, `HomeRefreshJobTests` setup).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~JobLeadershipTests"` → fails (types missing).
- [ ] **Step 3: Implement** `JobLeadership.cs` and the three job checks.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~HomeRefreshJobTests|FullyQualifiedName~CrawlerJobTests|FullyQualifiedName~SearchTests` → passes.
- [ ] **Step 5: Commit** `feat(jobs): background jobs run only on the node holding the database lock`.

### Task 2: Login throttle shared through the database

**Files:**
- Create: `Kingshot-Utils/Data/Migrations/0020_login_throttle.sql` (`login_failures(ip VARCHAR(45) PRIMARY KEY, failures INT NOT NULL, locked_until DATETIME(6) NULL, updated_utc DATETIME(6) NOT NULL)`)
- Modify: `Kingshot-Utils/Admin/LoginThrottle.cs` (same rules: `MaxFailures = 5`, `LockDuration = 5 minutes`; constructor `(IMySqlDb db, TimeProvider time)`; methods become `Task<bool> IsLockedOutAsync(string ip, CancellationToken ct)`, `Task RecordFailureAsync(string ip, CancellationToken ct)`, `Task ResetAsync(string ip, CancellationToken ct)`; rows older than one day are deleted on write at most hourly), `Kingshot-Utils/Controllers/AdminController.cs:260-324` (await the new methods), `Kingshot-Utils.Tests/Data/MigrationRunnerTests.cs` (expects `0020_login_throttle` and drops `login_failures`), `docs/superpowers/plans/2026-11-14-history.md` (its migration becomes `0021_history.sql`)
- Test: the existing throttle tests (moved to the async API) plus `Kingshot-Utils.Tests/Admin/LoginThrottleTests.cs`

**Interfaces:**
- Consumes: nothing from Task 1.

- [ ] **Step 1: Write the failing tests:**
  - `Failures_count_across_nodes`: two `LoginThrottle` instances on one database; three failures on one and two on the other lock the IP out on both.
  - `Lockout_expires_after_five_minutes` (fake `TimeProvider`).
  - `Reset_clears_the_ip`.
  - `A_database_error_never_locks_everyone_out` (failing `IMySqlDb` → `IsLockedOutAsync` false, and the login itself still works).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~LoginThrottle|FullyQualifiedName~AdminAuthTests"` → fails.
- [ ] **Step 3: Implement** with one upsert per failure: `INSERT … ON DUPLICATE KEY UPDATE failures = IF(locked_until IS NOT NULL AND locked_until <= @now, 1, failures + 1), locked_until = IF(failures >= @max, @until, locked_until)`, which keeps the count atomic across nodes.
- [ ] **Step 4: Run** the filter plus `FullyQualifiedName~Migration|FullyQualifiedName~Audit` → passes.
- [ ] **Step 5: Commit** `feat(admin): the owner-login throttle holds across nodes`.

### Task 3: Image build

**Files:**
- Modify: `Dockerfile` (build stage `FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0`, `ARG TARGETARCH`, restore and publish with `-a $TARGETARCH`; the final `aspnet:10.0` stage is pulled per platform and runs no `RUN` step, so no emulation is needed)
- Create: `.github/workflows/image.yml` (on `push` to `main` and `workflow_dispatch`; `ubuntu-latest`; `docker/setup-buildx-action`, `docker/login-action` with `GITHUB_TOKEN` to `ghcr.io`, `docker/build-push-action` for `linux/arm64,linux/amd64`, tags `ghcr.io/wacns/kingshot-utils:latest` and `:sha-<short sha>`; `permissions: packages: write, contents: read`; actions pinned to major versions published at least two weeks ago)

- [ ] **Step 1: Validate locally**: the workflow parses (`python -I -c "import yaml,sys; yaml.safe_load(open('.github/workflows/image.yml'))"` when PyYAML is present, else `gh workflow view` after push) and the Dockerfile still builds the app (`dotnet publish Kingshot-Utils/Kingshot-Utils.csproj -c Release -a arm64 -o .testbuild/publish-arm64` succeeds; Docker is not installed on this machine).
- [ ] **Step 2: Commit** `ci: build a multi-architecture image to GHCR on every push to main`.
- [ ] **Step 3: Verify on GitHub** after pushing the branch: `gh workflow run image.yml --ref <branch>` → `gh run watch` ends in success, and `gh api /user/packages/container/kingshot-utils/versions` lists the SHA tag.

### Task 4: Node bootstrap

**Files:**
- Create: `deploy/app-node/compose.yml` (services `app` (image `ghcr.io/wacns/kingshot-utils:${IMAGE_TAG:-latest}`, no published port, env from `/opt/kingshot/.env`, `ConnectionStrings__Default` pointing at `${DB_HOST}`, `ForwardedHeaders__KnownNetworks__0: 172.30.0.0/24`, `Jobs__Enabled: "true"`) and `cloudflared` (image `cloudflare/cloudflared` pinned to a release at least two weeks old, `tunnel --no-autoupdate run`, token from `TUNNEL_TOKEN`); one network `kingshot` with subnet `172.30.0.0/24`; both `restart: unless-stopped`)
- Create: `deploy/db-node/compose.yml` (MySQL 8.0 as in the root `docker-compose.yml`, port 3306 published, data in `/var/lib/kingshot-mysql`, `--innodb-buffer-pool-size=512M`)
- Create: `deploy/user-data-app.sh`, `deploy/user-data-db.sh` (Ubuntu 24.04: install Docker via the official apt repository, the AWS CLI via snap, 2 GB swap; read every `/kingshot/*` parameter with `aws ssm get-parameters-by-path --with-decryption` in the instance's region from IMDSv2 into `/opt/kingshot/.env` (mode 600); `docker login ghcr.io` with `GHCR_TOKEN`; `docker compose up -d`; a `retry` helper (5 tries, 10 s apart) around every network step; everything logged to `/var/log/kingshot-bootstrap.log`)
- Create: `deploy/backup-db.sh` (on the database node: `mysqldump --single-transaction` piped through `gzip` to R2 with the AWS CLI's S3 commands and `--endpoint-url https://<account>.r2.cloudflarestorage.com`; keeps 14 daily dumps; installed as a daily cron entry by `user-data-db.sh`)

- [ ] **Step 1: Check the scripts**: `bash -n` on each script → no output; `shellcheck deploy/*.sh` when installed → no errors.
- [ ] **Step 2: Check the compose files parse** (`python -I` YAML load, or note it in the ledger if PyYAML is missing) and that no secret value appears in any file under `deploy/` (grep for `password=`, `token=`, `key=` with a value).
- [ ] **Step 3: Commit** `feat(deploy): self-configuring app and database nodes for an Auto Scaling Group`.

### Task 5: Deployment guide

**Files:**
- Create: `docs/deploy.md`
- Modify: `README.md` (one link to it), `docs/superpowers/plans/2026-11-14-foundation-roadmap.md` (deployment inserted before image rendering)

**Contents (each section a numbered, click-by-click list):**
1. AWS account on the Free plan and a $1 budget alarm.
2. Parameter Store entries under `/kingshot/` and what each holds: `MYSQL_ROOT_PASSWORD`, `MYSQL_PASSWORD`, `SECRETS_MASTER_KEY` (copied from the current site's user secrets, never regenerated, or stored keys become unreadable), `ADMIN_INITIAL_PASSWORD`, `MIGHTPULSE_API_KEY`, `TUNNEL_TOKEN`, `GHCR_TOKEN` (GitHub fine-grained token, packages read), `DB_HOST`, `IMAGE_TAG`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`, `R2_ACCOUNT_ID`, `R2_BUCKET`.
3. IAM role for both node types: `AmazonSSMManagedInstanceCore` plus read access to `/kingshot/*` parameters.
4. Security groups: `kingshot-app` (no inbound) and `kingshot-db` (3306 from `kingshot-app` only).
5. The database node: launch with `user-data-db.sh`, enable termination protection, note its private IP into `DB_HOST`, restore the current site's backup (`/admin/backup`) with one command.
6. Cloudflare: a new tunnel `kingshot-aws`, its token into `TUNNEL_TOKEN`, a temporary hostname to test, then moving the live hostname from the PC tunnel (only that hostname) to the new tunnel.
7. Launch Template (with `user-data-app.sh`) and an Auto Scaling Group (min 0, desired 1, max 4, no load balancer).
8. Redeploying: push to `main`, wait for the image workflow, then Start instance refresh (or desired 0 → N). Rolling back: set `IMAGE_TAG` to an earlier SHA tag and refresh.
9. Running more than one node: what is shared (database, job lock, login throttle, encryption keys) and what stays per node (rate limiter, API cache).
10. Costs after the Free plan, per node and in total.

- [ ] **Step 1: Write it**, then check every parameter name it mentions against Task 4's scripts (`grep -o '/kingshot/[A-Z_]*'` in both, compare).
- [ ] **Step 2: Commit** `docs: deploy to AWS with an Auto Scaling Group and Cloudflare Tunnel`.
