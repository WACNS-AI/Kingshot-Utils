# Release checks and recovery — design

Implements step 1 of the [system improvement spec](2026-11-28-system-improvements.md), section 1 ("Release
verification and recovery"). Owner picked platform work first, then the Advisor roadmap, then admin batches 9–12.

## Why

Merging to main deploys straight to the live site. Today nothing runs the test suite before that, nothing checks the
site came back after a deploy, and rollback and restore have never been rehearsed. The owner wants releases that are
checked before and after they go live, and a known way back when one goes wrong.

## Goals

- A failing test blocks a pull request, and a red main never deploys.
- A deploy whose app is not serving the intended commit, or cannot reach its database, turns the deploy job red within
  a set deadline.
- One documented, one-click way to put an earlier image back live, and a written rule for when a migration blocks that.
- A restore drill the owner can run on the server that leaves a record of what happened.

## Non-goals

- Sign-in and Advisor save-and-reload smoke checks on the live site. They need a dedicated live test identity, which
  does not exist yet; listed as a follow-up.
- Running the drills from CI or from Claude. The server is reached only by the owner and by the deploy job.

## Anti-goals

- `/healthz` must not leak anything beyond the running commit and "database ok / down" — no versions of MySQL, hosts,
  timings, counts or error text.
- The test job must never touch the live or `kingshot_test` databases; it uses its own throwaway MySQL in the runner.

## Approaches (chosen by the owner)

- **Tests:** a `test` job in the existing `image.yml` workflow (chosen) vs. a separate workflow. In the same workflow
  the deploy job can `needs:` it, so a red main cannot deploy.
- **Readiness:** a public `/healthz` checked from GitHub Actions through the real public address (chosen) vs. a check
  from inside the server over SSH. The public check also proves the Cloudflare route visitors use.
- **Rollback / restore:** a "redeploy an earlier tag" manual run of the workflow plus a guide; a restore-drill script the
  owner runs on the server.

## Design

1. **Test job** in `.github/workflows/image.yml`, on pull requests and pushes to main.
   - MySQL `8.0` service container (the same major version as production), utf8mb4 / `utf8mb4_0900_ai_ci`.
   - .NET 10 SDK. `ConnectionStrings__TestServer` points at the service as root.
   - `dotnet test Kingshot-Utils.Tests -- xUnit.MaxParallelThreads=2` with a TRX logger.
   - The results file is uploaded as an artifact and a pass/fail count is written to the job summary, both with
     `if: always()` so a failing run still publishes its results.
   - The deploy job gets `needs: [build, test]`.
2. **`/healthz`** endpoint: anonymous, `GET` only, `Cache-Control: no-store`.
   - It works even when "require sign-in" is on, and it is kept out of the traffic log and the rate limits, so the
     deploy poller and uptime pings neither fill the traffic log nor get blocked.
   - It runs `SELECT 1` with a 3-second limit.
   - Response: `200 {"commit":"<sha7>","db":"ok"}`, or `503 {"commit":"<sha7>","db":"down"}`.
   - The commit is baked into the image: a `GIT_SHA` build arg becomes the env var `APP_COMMIT`, and `unknown` is
     used when it is unset (local runs).
3. **Readiness step** at the end of the deploy job.
   - It polls `${PUBLIC_URL}/healthz` every 10 s until it returns 200 with the expected commit, or until
     `READY_TIMEOUT_SECONDS` runs out, then fails with the last response.
   - `PUBLIC_URL` comes from the repo variable `vars.PUBLIC_URL`, default `https://kingshot.wacns.com`.
   - The timeout comes from `vars.READY_TIMEOUT_SECONDS`, default 300.
4. **Rollback.** The workflow's manual run gets an optional `image_tag` input (`sha-xxxxxxx`).
   - When it is set, the build and test jobs are skipped.
   - The deploy writes that tag into `IMAGE_TAG` and expects that commit from `/healthz`.
   - `docs/deploy.md` gets a rollback section: how to find the last good tag, how to run it, and the migration rule.
     Migrations only move forward, so after a release that added a migration, the older image runs against the newer
     schema. This is safe when the migration only adds things. Otherwise restore the pre-release backup (step 5),
     then redeploy the older tag.
5. **Restore drill:** `deploy/oracle/restore-drill.sh`, run by the owner on the server.
   - It fetches the newest off-site R2 dump the same way `backup.sh` stores it.
   - It loads the dump into a throwaway `kingshot_restore_drill` database in the running MySQL container and times
     the load.
   - Checks: row counts for a few representative tables, and the newest applied migration compared with the
     migrations in the image.
   - It drops the drill database and appends a dated entry to `/var/log/kingshot-restore-drill.log`.
   - The owner pastes that entry into `docs/ops/recovery-drills.md`; a template is included, with a section for the
     rollback rehearsal too.
6. **Branch protection.** After the PR merges, `test` is added as a required status check on the "Protect main"
   ruleset, next to `build`. Approved as part of this design.

## Left to the builder

- Exact YAML step names and the action versions already used in the repo.
- Where `/healthz` sits in the middleware order to skip the sign-in gate, traffic log and rate limits.
- Which tables the drill counts.
- Any MySQL server flags the migrations need in CI.
