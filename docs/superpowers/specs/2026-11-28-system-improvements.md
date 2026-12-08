# Kingshot-Utils system improvement spec

## Objective

Make releases verifiable and recoverable, show users how current their game data is, and give operators enough evidence to diagnose failures and prioritize performance work. This spec covers the shared platform. Advisor feature planning lives in the separate [Advisor roadmap](https://github.com/WACNS-AI/Kingshot-Utils/pull/96).

## Verified baseline

The audit examined `main` at `3881639`. The corresponding GitHub build and deploy jobs succeeded, and 54 selected tests passed against a test database. The selection covered Advisor pages, localization, API quotas, traffic, and search rebuilds. The audit did not exercise production sign-in, production writes, image rollback, or recovery from a real backup. [GitHub Actions run](https://github.com/WACNS-AI/Kingshot-Utils/actions/runs/46168071014)

## 1. Release verification and recovery

PR CI builds the container image without running the application test suite. Releases already publish commit-tagged images. The Oracle deploy script ends after starting containers, and the existing backup script schedules nightly off-site R2 dumps. [Workflow](../../../.github/workflows/image.yml) · [Deploy script](../../../deploy/oracle/setup.sh) · [Backup script](../../../deploy/oracle/backup.sh) · [Restore guide](../../deploy.md)

- Run the existing test suite in a required PR check using an isolated MySQL service. Publish the test result even when a test fails.
- After deploying, check that the intended image is serving requests and that the application can reach its database. Use a bounded retry window and surface a failed readiness check in GitHub Actions.
- Verify public player lookup and, where a dedicated test identity is available, sign-in and an Advisor save-and-reload round trip. Use test-owned data and remove any temporary records.
- Document how to redeploy the previous known-good image. Include when a database migration prevents image-only rollback and how to recover in that case.
- Restore a recent off-site backup into an isolated database. Record the backup timestamp, restore duration, migration compatibility, and read checks against representative records.

**Acceptance criteria.** A failing test blocks a PR. A deployment with an unready application fails the deploy check within the configured deadline. A rollback rehearsal and a restore drill both produce a record of the steps and results.

## 2. Data freshness and API usage

Player, alliance, and kingdom pages share last-update and stale-data indicators. Refresh coordination serializes requests for the same resource within a process, and the API key pool reserves capacity for visitors. [Shared data status](../../../Kingshot-Utils/Views/Shared/_DataStatus.cshtml) · [Refresh service](../../../Kingshot-Utils/MightPulse/Storage/RefreshService.cs) · [API key pool](../../../Kingshot-Utils/MightPulse/Keys/ApiKeyPool.cs)

- Show the source beside the existing timestamp when provenance is available. Keep the original data timestamp when serving a stored fallback. Show unknown provenance explicitly where the distinction matters.
- Measure upstream calls, refresh outcomes, quota refusals, and overlapping refreshes. Use that baseline to decide whether shared cross-node refresh coordination is justified.

**Acceptance criteria.** Live, stored, and unavailable data states are distinguishable where supported. Serving an older copy keeps its original timestamp. Operators can measure duplicate upstream work and quota refusals.

## 3. Background jobs and admin visibility

The admin overview already flags crawler and redemption problems. Search rebuild status is shared across app nodes, and redemption work uses database-backed processing claims. [Admin overview](../../../Kingshot-Utils/Features/Admin/AdminOverviewService.cs) · [Search rebuild](../../../Kingshot-Utils/Search/SearchRebuildJob.cs) · [Redemption processing](../../../Kingshot-Utils/GiftCodes/Redeem/GiftRedeemService.cs)

- Extend the existing overview with last successful completion, next scheduled run, backlog where meaningful, and the last actionable error. Start with crawler and roster sync, then add redemption and search rebuild.
- Distinguish running, idle, paused, and failed jobs. Show when a next run is unknown or a job is on demand.
- Verify that restart and retry recover pending work while preserving existing leadership, claim, and lease protections.

**Acceptance criteria.** An operator can identify a stalled job and see its recovery from the overview. A restart or retry test demonstrates that the same queued redemption is not processed concurrently.

## 4. Navigation and shared workflows

Player and alliance search already offer suggestions, and localization tests passed. The audit did not verify complete mobile journeys in English and Arabic. [Player lookup](../../../Kingshot-Utils/Views/Players/_LookupForm.cshtml) · [Alliance search](../../../Kingshot-Utils/Views/Alliances/_SearchForm.cshtml)

- Test alliance lookup through event signup at a mobile viewport in English and Arabic.
- Fix verified points of friction, such as missing contextual links, repeated ID entry, or awkward keyboard and right-to-left navigation. Reuse the current layout and components.

**Acceptance criteria.** A player can find an alliance, reach an applicable event, and complete signup at a mobile viewport in both languages. The test records any remaining steps that require repeated input.

## 5. Performance and database maintenance

Request logs already capture durations and traffic reports aggregate average latency. Traffic logs and historical snapshots have configurable retention. [Traffic aggregation](../../../Kingshot-Utils/Traffic/TrafficStats.cs) · [Retention settings](../../../Kingshot-Utils/Settings/SiteSettings.cs)

- Add per-route p95 latency using normalized route names, sample counts, and a defined reporting window. Establish a baseline for request-log and snapshot table growth.
- Use the baseline to select an optimization. Evaluate slow queries, indexing, cache behavior, pagination, and retention where measurements identify a problem.
- Compare before and after using the same route, workload, and reporting window.

**Acceptance criteria.** Operators can identify routes with slow tail latency and tables driving storage growth. Each shipped optimization has a measured before-and-after result.

## Delivery order

1. Ship required PR tests and a post-deploy readiness check. Complete the isolated restore drill and record rollback results.
2. Add source labels and refresh measurements. Extend admin job visibility for crawler and roster sync.
3. Verify the mobile signup journey and fix observed friction. Use route latency and table-growth measurements to prioritize database and cache work.
