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
| `DEPLOY_HOST` | variable | the server's public IP; the deploy job is skipped while it is unset |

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

Logs on the server: `/var/log/kingshot-deploy.log`, `/var/log/kingshot-backup.log`, `/var/log/kingshot-heal.log`, `docker compose -f /opt/kingshot/compose.yml logs`.

## Guard rails: health check, self-heal, memory limits

- **Health check.** The check is defined in the image (`HEALTHCHECK` in the `Dockerfile`), not in the compose files. The
  app container runs `dotnet Kingshot-Utils.dll --healthcheck` every 30 seconds. That asks the site for `/healthz` on
  port 8080 and exits 0 for any answer, including 503 when the database is down. It exits 1 when nothing answers within
  4 seconds. Three failures in a row mark the container `unhealthy`. Failures during its first 180 seconds
  (`start_period`) do not count. The check never starts the site: it returns before any start-up work.
- **Rollbacks.** A rollback runs the current compose file against an older image. An image built before this change has
  no health check, so it is never marked unhealthy and the self-heal job leaves it alone. See
  [deploy.md](deploy.md#roll-back-oracle-server).
- **Self-heal.** Compose does not restart an unhealthy container, so `setup.sh` installs `/etc/cron.d/kingshot-heal`,
  which runs every minute and restarts only the `app` container when it is unhealthy. It never touches the database.
  `/var/log/kingshot-heal.log` gets a line only when it restarts something.
- **Memory limits.** `db` 5 GB (MySQL's buffer pool is 2 GB), `app` 3 GB, `cloudflared` 256 MB. Together that is 8.25 GB
  of the server's 12 GB, leaving the rest for the OS and Docker. A container over its limit is killed and restarted by
  its restart policy.
- **Shutdown.** `stop_grace_period: 30s`: a restart waits 30 seconds for the app to stop before it is killed.

The new behaviour starts with the first deploy after this change, because `setup.sh` runs on every deploy.

### Rehearsal (owner, at a quiet hour)

Freezing the app takes the site down until the job restarts it. Do this at a quiet hour, after a deploy that includes
this change, with a recent backup at hand.

1. On the server, check the app is healthy: `sudo docker inspect --format '{{.State.Health.Status}}' kingshot-app-1`
   should print `healthy`. If it prints `starting`, wait a minute and check again.
2. Check the limits: `sudo docker stats --no-stream`. The memory column should show a limit of about 3 GiB for
   `kingshot-app-1`, 5 GiB for the database and 256 MiB for cloudflared.
3. Note the time with `date -u`, then freeze the app: `sudo docker kill --signal=STOP kingshot-app-1`. The process
   stays alive but stops responding, so the site goes down.
4. Within about 2 minutes, the check should report `unhealthy`: `sudo docker inspect --format '{{.State.Health.Status}}' kingshot-app-1`.
5. Within 3 minutes of the freeze, the job should restart the app. Expect it to take about 30 seconds longer than usual,
   because a frozen app ignores the stop signal until Docker kills it. Confirm with `sudo cat /var/log/kingshot-heal.log`
   (a new line with the container's ID), and with `sudo docker ps --format '{{.Names}} {{.Status}}'` (`kingshot-app-1`
   shows `Up` with a few seconds).
6. Check the site: `curl -s https://<your site>/healthz` should return the commit and `"db":"ok"`.
7. Record the result in [docs/ops/recovery-drills.md](ops/recovery-drills.md).

If step 5 shows no restart after 3 minutes, restart by hand with `sudo docker restart kingshot-app-1`, then check
`/etc/cron.d/kingshot-heal` exists and `sudo docker ps --filter health=unhealthy` lists nothing. Report the failure
before the next deploy.

Upgrading the Oracle account to Pay As You Go keeps Always Free resources free and stops Oracle from reclaiming an
idle free server.

## Database client (Rider, DataGrip)

MySQL is published on the server's loopback only (`127.0.0.1:3306`), so a client reaches it through SSH and the
address never changes when the container is recreated.

- **SSH/SSL tab:** use SSH tunnel, host `<server>`, port 22, user `ubuntu`, key pair `~/.ssh/kingshot_oracle`.
- **General tab:** host `127.0.0.1`, port 3306, database `kingshot`, user `root` or `kingshot`.
- Passwords: `ssh -i ~/.ssh/kingshot_oracle ubuntu@<server> sudo docker compose -f /opt/kingshot/compose.yml exec -T db printenv MYSQL_ROOT_PASSWORD`
  (or `MYSQL_PASSWORD` for `kingshot`). Take a backup before changing live data.

## Backups

- **Nightly, off-site:** 03:30 UTC to the R2 bucket, newest 14 kept. Run one now with `ssh ubuntu@<server> sudo /opt/kingshot/backup.sh`.
- **On demand, to this PC:** `pwsh scripts/backup-to-pc.ps1` saves a fresh `.sql.gz` in `Documents\Kingshot-Backups` (newest 30 kept).
- **On demand, any device:** sign in as owner and open `/admin/backup`.

Restoring a dump taken from an older version of the database: drop the tables that newer migrations created (they are
not in the dump) before starting the app, or the migration runner stops with "Table … already exists".
