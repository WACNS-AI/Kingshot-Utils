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

Logs on the server: `/var/log/kingshot-deploy.log`, `/var/log/kingshot-backup.log`, `docker compose -f /opt/kingshot/compose.yml logs`.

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
