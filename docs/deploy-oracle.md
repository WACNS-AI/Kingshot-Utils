# Deploying to Oracle Cloud (Always Free)

One free Ampere A1 server (2 OCPU, 12 GB, Ubuntu 24.04 arm64) runs MySQL, the app and cloudflared. Every merge to
`main` builds the image and the **deploy** job in `.github/workflows/image.yml` installs it on the server. The AWS
Auto Scaling setup in [deploy.md](deploy.md) stays available for when one server is no longer enough.

```
visitors ─► Cloudflare ─► tunnel ─► Oracle server: cloudflared ─► app ─► MySQL (no open ports except SSH)
                                                                  └─► nightly dump to Cloudflare R2
```

## Repository settings (GitHub → Settings → Secrets and variables → Actions)

| Name | Kind | Value |
|---|---|---|
| `MYSQL_ROOT_PASSWORD`, `MYSQL_PASSWORD` | secret | new long random passwords |
| `SECRETS_MASTER_KEY` | secret | the current site's `Secrets:MasterKey`, copied exactly (a new one makes stored keys unreadable) |
| `ADMIN_INITIAL_PASSWORD` | secret | the owner password |
| `MIGHTPULSE_API_KEY` | secret | optional |
| `TUNNEL_TOKEN` | secret | the Cloudflare tunnel's token |
| `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY` | secret | R2 token with Object Read & Write on the backup bucket |
| `DEPLOY_SSH_KEY` | secret | private half of the server's SSH key |
| `R2_ACCOUNT_ID`, `R2_BUCKET` | variable | Cloudflare account id, `kingshot-backups` |
| `DEPLOY_SSH_HOST_KEY` | secret | verified SSH server host public key, in `ssh-ed25519 BASE64` format |
| `DEPLOY_HOST` | secret | the server's public IP (a secret so GitHub masks it in the public logs); the deploy job is skipped while it is unset |

## Creating the server (once)

1. Sign up at `signup.cloud.oracle.com`. The home region cannot be changed later.
2. In the Oracle console open **Cloud Shell** (the `>_` icon) and run [`deploy/oracle/launch.sh`](../deploy/oracle/launch.sh)
   with the SSH public key: `bash launch.sh 'ssh-ed25519 AAAA… kingshot-deploy'`. It creates the network and the
   server, retrying while the region reports no free Arm capacity, and prints the public IP.
3. Use the Oracle instance console or another independently authenticated server connection to read
   `/etc/ssh/ssh_host_ed25519_key.pub`. Set `DEPLOY_HOST` to the server IP and `DEPLOY_SSH_HOST_KEY` to the
   first two fields of that public key. Run the **image** workflow on `main` (Actions → image → Run workflow).
4. Restore the data: dump the current database and load it with
   `docker compose -f /opt/kingshot/compose.yml exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" kingshot' < dump.sql`.
5. In the tunnel's public hostnames, point the site's hostname at **HTTP `app:8080`**.

Logs on the server: `/var/log/kingshot-deploy.log`, `/var/log/kingshot-backup.log`, `/var/log/kingshot-heal.log`, `/var/log/kingshot-ops.log` (alarm metrics, see [ops/alarms.md](ops/alarms.md)), `docker compose -f /opt/kingshot/compose.yml logs`.

## Guard rails: health check, self-heal, memory limits

- **Health check.** The check is defined in the image (`HEALTHCHECK` in the `Dockerfile`), not in the compose files. The
  app container runs `dotnet Kingshot-Utils.dll --healthcheck` every 30 seconds. That asks the site for `/healthz` on
  port 8080 and exits 0 for any answer, including 503 when the database is down. It exits 1 when nothing answers within
  8 seconds (the database limit inside `/healthz` is 3 seconds, so a hung database still gets a 503 in time). Three
  failures in a row mark the container `unhealthy`. Failures during its first 15 minutes (`start_period` 900 s) do not
  count. The check never starts the site: it returns before any start-up work.
- **Start-up.** The site does not listen until its start-up work is done (factory-reset finish, migrations). A start-up
  longer than 15 minutes would be marked unhealthy and restarted again and again, so the 15 minutes are the limit. A
  migration expected to run longer must be shipped with the heal job disabled (see the checklist below).
- **Reboots.** After a server reboot Docker starts every container at once and ignores `depends_on` (it only applies to
  `docker compose up`), so MySQL can come up after the app. The app waits for the database before its start-up work:
  it retries with a pause that grows from 1 to 10 seconds, logs each wait, and gives up after `Database__StartupWaitSeconds`
  (default 180; a configuration key, not an admin setting, because the settings live in the database). If start-up still
  fails, the process exits with code 1 and Docker's restart policy restarts it. `app` and `app-staging` run with
  `init: true` (tini as PID 1): without it, a crashed .NET process in PID 1 is not killed (Linux ignores the SIGABRT) and the container
  stays "Up" with nothing listening, which is what kept the site on 502 after the 2026-12-14 reboot until a manual restart.
- **Rollbacks.** A rollback runs the current compose file against an older image. An image built before this change has
  no health check, so it is never marked unhealthy and the self-heal job leaves it alone. See
  [deploy.md](deploy.md#roll-back-oracle-server).
- **Self-heal.** Compose does not restart an unhealthy container, so `setup.sh` installs `/etc/cron.d/kingshot-heal`,
  which runs every minute and restarts only the `app` container when it is unhealthy. It never touches the database.
  `/var/log/kingshot-heal.log` gets a line only when it restarts something.
- **Memory limits.** `db` 5 GB (MySQL's buffer pool is 2 GB), `app` 3 GB, `cloudflared` 256 MB. Together that is 8.25 GB
  of the server's 12 GB, leaving the rest for the OS and Docker. A container over its limit is killed and restarted by
  its restart policy.
- **Shutdown.** `stop_grace_period` is 45 seconds for `app` and 60 seconds for `db`: a stop or restart waits that long
  before the container is killed.

The new behaviour starts with the first deploy after this change, because `setup.sh` runs on every deploy.

### Checklist: before and after the deploy that adds these guard rails

1. **Outage.** Compose recreates all three containers, because each service's configuration changes. `db` gets its
   memory limit and stop grace period, `cloudflared` gets its memory limit, and `app` loses its compose health check and
   gets its memory limit and stop grace period. The database files stay on the host in `/var/lib/kingshot-mysql`. Expect a
   short full outage while MySQL restarts with a cold buffer pool and the tunnel reconnects. Take a backup first
   (`sudo /opt/kingshot/backup.sh`) and pick a quiet hour.
2. **Memory, before the deploy.** Run `sudo docker stats --no-stream` and `swapon --show`. If the app is near 2.25 GB
   (.NET caps its heap at 75 % of the 3 GB limit), or the db container is near 5 GB, raise that limit in
   `deploy/oracle/compose.yml` first, as its own change. If swap is listed, a container can use swap on top of its memory
   limit (Docker allows memory plus swap of twice the limit by default), so it slows before it is killed.
3. **Image check, before merging.** Pull requests build the image but do not push it, so build this commit on a machine
   with Docker: `docker build -t ks-check .`, then `docker run --rm --entrypoint dotnet ks-check Kingshot-Utils.dll --healthcheck; echo $?`
   should print `1`, because nothing listens on 8080 in that container. This checks that the command runs, not the probe's
   answer; the rehearsal below checks the answer.
4. **Start-up longer than 15 minutes.** Move the heal job out of the way within 15 minutes after the deploy's
   `docker compose up` (the deploy log shows `== kingshot deploy done`): `sudo mv /etc/cron.d/kingshot-heal /root/kingshot-heal.disabled`.
   Move it back with `sudo mv /root/kingshot-heal.disabled /etc/cron.d/kingshot-heal` once the app is up. Every deploy
   runs `setup.sh`, which writes `/etc/cron.d/kingshot-heal` again, so a later deploy re-enables it.
5. **Rollback.** An image from before these guard rails has no health check and no self-heal, so nothing restarts it if it
   hangs. Watch the site by hand until you roll forward (`docs/deploy.md`, step 4 of the Oracle rollback).

### Rehearsal (owner, at a quiet hour)

Freezing the app takes the site down until the job restarts it. Do this at a quiet hour, after a deploy that includes
this change, with a recent backup at hand. Run it more than 15 minutes after the app container started: until then,
failed checks do not count, so a freeze is not detected.

1. On the server, check the app is healthy: `sudo docker inspect --format '{{.State.Health.Status}}' kingshot-app-1`
   should print `healthy`. If it prints `starting`, wait a minute and check again.
2. Check the limits: `sudo docker stats --no-stream`. The memory column should show a limit of about 3 GiB for
   `kingshot-app-1`, 5 GiB for the database and 256 MiB for cloudflared.
3. Note the time with `date -u`, then freeze the app: `sudo docker kill --signal=STOP kingshot-app-1`. The process
   stays alive but stops responding, so the site goes down.
4. Within about 2 minutes, the check should report `unhealthy`: `sudo docker inspect --format '{{.State.Health.Status}}' kingshot-app-1`.
5. Within 3 minutes of the freeze, the job should restart the app. Expect it to take about 45 seconds longer than usual,
   because a frozen app ignores the stop signal until Docker kills it after the 45-second grace period. Confirm with `sudo cat /var/log/kingshot-heal.log`
   (a new line with the container's ID), and with `sudo docker ps --format '{{.Names}} {{.Status}}'` (`kingshot-app-1`
   shows `Up` with a few seconds).
6. Check the site: `curl -s https://<your site>/healthz` should return the commit and `"db":"ok"`.
7. Record the result in [docs/ops/recovery-drills.md](ops/recovery-drills.md).

If step 5 shows no restart after 3 minutes, restart by hand with `sudo docker restart kingshot-app-1`, then check
`/etc/cron.d/kingshot-heal` exists and `sudo docker ps --filter health=unhealthy` lists nothing. Report the failure
before the next deploy.

Upgrading the Oracle account to Pay As You Go keeps Always Free resources free and stops Oracle from reclaiming an
idle free server.

## Database connection pools

Visitor pages (and admin, read-only queries) and background work (crawler, jobs, log writers) use separate connection
pools to the same MySQL server, so heavy background work cannot use up the connections pages need. The four keys below
are read once at start-up; leave them unset for the defaults. As environment variables use `__` in place of `:`
(for example `Db__BackgroundPoolSize`).

| Key | Default | Meaning |
|---|---|---|
| `Db:WebPoolSize` | 40 | Most connections pages use at once |
| `Db:BackgroundPoolSize` | 30 | Most connections background work uses at once (the job leader's lock connection is one of them). The crawler makes at most this minus 6 calls at once |
| `Db:WebCommandTimeoutSeconds` | 30 | Seconds a page query may run before it fails |
| `Db:BackgroundCommandTimeoutSeconds` | 120 | Seconds a background query may run before it fails |

The MySQL server's `max_connections` must be above `Db:WebPoolSize` + `Db:BackgroundPoolSize` for each app instance,
plus a few for maintenance sessions. The default is 151, which covers the defaults (40 + 30) with room to spare. The
compose file does not change it; if a pool size is raised, raise `max_connections` in `deploy/oracle/compose.yml`
(`command:`) to match.

## Database client (Rider, DataGrip)

MySQL is published on the server's loopback only (`127.0.0.1:3306`), so a client reaches it through SSH and the
address never changes when the container is recreated.

- **SSH/SSL tab:** use SSH tunnel, host `<server>`, port 22, user `ubuntu`, key pair `~/.ssh/kingshot_oracle`.
- **General tab:** host `127.0.0.1`, port 3306, database `kingshot`, user `root` or `kingshot`.
- Passwords: `ssh -i ~/.ssh/kingshot_oracle ubuntu@<server> sudo docker compose -f /opt/kingshot/compose.yml exec -T db printenv MYSQL_ROOT_PASSWORD`
  (or `MYSQL_PASSWORD` for `kingshot`). Take a backup before changing live data.

## Connection limits (start-up configuration)

These Kestrel limits are read once when the app starts, so they are configuration keys, not admin settings (the
per-request deadlines are admin settings: Admin → Settings → Limits and deadlines). Set them as environment variables
(`Kestrel__Limits__RequestHeadersTimeout`) or in `appsettings.json`; the value is a time span (`hh:mm:ss`).

| Key | Default | Meaning |
|---|---|---|
| `Kestrel:Limits:RequestHeadersTimeout` | `00:00:15` | how long a client may take to send the request headers |
| `Kestrel:Limits:KeepAliveTimeout` | `00:02:00` | how long an idle connection is kept open |

The request body size limit keeps the framework default.

A request deadline stops work that can be stopped: it cancels the request, and the 503 is sent once the work has
stopped. Work that ignores cancellation simply finishes. The factory reset has no deadline at all, because it must never
be interrupted half-way; static files (scripts, styles, fonts) have none either, since they are sent at the visitor's pace.

## Backups

- **Nightly, off-site:** 03:30 UTC to the R2 bucket, newest 14 kept. Run one now with `ssh ubuntu@<server> sudo /opt/kingshot/backup.sh`.
- **On demand, to this PC:** `pwsh scripts/backup-to-pc.ps1` saves a fresh `.sql.gz` in `Documents\Kingshot-Backups` (newest 30 kept).
- **On demand, any device:** sign in as owner and open `/admin/backup`.

Restoring a dump taken from an older version of the database: drop the tables that newer migrations created (they are
not in the dump) before starting the app, or the migration runner stops with "Table … already exists".
