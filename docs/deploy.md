# Deploying to AWS (Auto Scaling Group + Cloudflare Tunnel)

Redeploying is: push to `main`, wait for the **image** workflow, then start an instance refresh (or set the group's desired count to 0 and back to N). New servers set themselves up from their user-data script; nothing is changed by hand.

```
visitors ─► Cloudflare ─► tunnel "kingshot-aws" ─► App node(s): app + cloudflared  (Auto Scaling Group, no open ports)
                                                         │
                                                         └─► Database node: MySQL 8.0 (always on, port 3306 for app nodes only)
                                                                └─► nightly dump to Cloudflare R2
```

Your PC's own tunnel and its other hostnames are not touched; only the Kingshot hostname moves to the new tunnel.

## 1. AWS account and a budget alarm

1. Create the account and choose the **Free plan**.
2. **Billing and Cost Management → Budgets → Create budget → Zero spend budget** (or a $1 cost budget) with your email. Do this before launching anything.
3. Pick one region for everything below (for example `me-south-1` Bahrain, `me-central-1` UAE or `eu-central-1` Frankfurt).

## 2. Secrets in Parameter Store

**Systems Manager → Parameter Store → Create parameter**, type **SecureString** (default key), one per line below. The name is the path; the servers turn `/kingshot/NAME` into `NAME`.

| Parameter | Value |
|---|---|
| `/kingshot/MYSQL_ROOT_PASSWORD` | a new long random password |
| `/kingshot/MYSQL_PASSWORD` | a new long random password (the app's MySQL user) |
| `/kingshot/SECRETS_MASTER_KEY` | **copy it from the current site** (Rider → user secrets → `Secrets:MasterKey`). Never generate a new one: stored API keys and sign-in secrets would become unreadable. |
| `/kingshot/ADMIN_INITIAL_PASSWORD` | the owner password (at least 10 characters; Production refuses weak ones) |
| `/kingshot/MIGHTPULSE_API_KEY` | optional; keys already in the database keep working |
| `/kingshot/TUNNEL_TOKEN` | from step 6 |
| `/kingshot/GHCR_TOKEN` | GitHub → Settings → Developer settings → Personal access tokens (classic) → only `read:packages` |
| `/kingshot/DB_HOST` | the database node's private IP, from step 5 |
| `/kingshot/IMAGE_TAG` | `latest` (or `sha-xxxxxxx` to pin or roll back) |
| `/kingshot/R2_ACCOUNT_ID`, `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`, `R2_BUCKET` | Cloudflare → R2 → create a bucket and an API token with Object Read & Write on it |

Optional: `/kingshot/JOBS_ENABLED` = `false` makes app nodes serve pages only; `/kingshot/CLOUDFLARED_TAG` pins one `cloudflared` release instead of the default `latest`.

## 3. One IAM role for both kinds of server

**IAM → Roles → Create role → AWS service → EC2**:

1. Attach **AmazonSSMManagedInstanceCore** (gives you a browser terminal through Session Manager, no SSH port).
2. Add an inline policy that can read the parameters:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    { "Effect": "Allow", "Action": ["ssm:GetParametersByPath", "ssm:GetParameters", "ssm:GetParameter"],
      "Resource": "arn:aws:ssm:*:*:parameter/kingshot*" }
  ]
}
```

3. Name it `kingshot-node`.

## 4. Security groups (EC2 → Security Groups)

1. `kingshot-app`: **no inbound rules**. Outbound: all (default).
2. `kingshot-db`: inbound **MySQL/Aurora (3306)** with source = the `kingshot-app` security group. Nothing else.

## 5. The database node (once)

1. **EC2 → Launch instance**: Ubuntu Server 24.04 LTS **64-bit (Arm)**, `t4g.small`, 20 GB gp3, security group `kingshot-db`, IAM role `kingshot-node`, auto-assign public IP **on** (needed to reach the internet), and in **Advanced details → User data** paste [`deploy/user-data-db.sh`](../deploy/user-data-db.sh).
2. After launch: **Actions → Instance settings → Change termination protection → Enable**.
3. Copy its **private** IPv4 address into `/kingshot/DB_HOST`.
4. Restore the current site's data:
   1. On the current site, open `/admin/backup` and download the `.sql` file.
   2. Upload it to your R2 bucket (Cloudflare dashboard → R2 → bucket → Upload) as `restore.sql`.
   3. **Session Manager** into the database node and run:

```bash
sudo -i
cd /opt/kingshot && set -a && . ./.env && set +a
export AWS_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" AWS_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY" AWS_DEFAULT_REGION=auto
aws s3 cp "s3://$R2_BUCKET/restore.sql" - --endpoint-url "https://$R2_ACCOUNT_ID.r2.cloudflarestorage.com" \
  | docker compose exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" kingshot'
```

The bootstrap log is `/var/log/kingshot-bootstrap.log`; backups log to `/var/log/kingshot-backup.log`.

## 6. Cloudflare: a second tunnel for the servers

1. **Zero Trust → Networks → Tunnels → Create a tunnel → Cloudflared**, name `kingshot-aws`. Copy the token into `/kingshot/TUNNEL_TOKEN`. Skip the install step; the servers run `cloudflared` themselves.
2. In that tunnel, add a **temporary** public hostname, for example `kingshot-test.<your domain>`, service **HTTP**, URL **`app:8080`**.

## 7. Launch Template and Auto Scaling Group

1. **EC2 → Launch Templates → Create**: Ubuntu 24.04 Arm, `t4g.small`, 20 GB gp3, security group `kingshot-app`, IAM role `kingshot-node`, auto-assign public IP **on**, user data = [`deploy/user-data-app.sh`](../deploy/user-data-app.sh).
2. **EC2 → Auto Scaling Groups → Create**: that template; the default VPC and two or more subnets; **no load balancer**; capacity **min 0, desired 1, max 4**; under **Instance maintenance policy** choose **Launch before terminating** (refreshes then never leave zero servers).
3. Wait a few minutes, open `kingshot-test.<your domain>`, sign in as owner, check `/admin` and `/admin/errors`.

## 8. Moving the live hostname (cut-over)

1. On your **PC's tunnel**: delete only the Kingshot public hostname. Everything else stays.
2. On **`kingshot-aws`**: add the Kingshot hostname → HTTP → `app:8080`. Cloudflare updates DNS itself.
3. Remove the temporary test hostname.

Rolling back: the same two edits in reverse, with the app started from Rider again.

## 9. Redeploying and rolling back

- **Redeploy:** merge to `main` → wait for the **image** workflow to finish (GitHub → Actions) → **Auto Scaling Group → Instance refresh → Start instance refresh**. Or set desired to 0 and then back to N.
- **Roll back:** set `/kingshot/IMAGE_TAG` to an earlier `sha-xxxxxxx` tag (GitHub → Packages → kingshot-utils lists them) → start an instance refresh.
- **Which commit a node runs:** go by the image tag, not by `/healthz`. A merge reuses the image its pull request run built and tested, and that image reports the pull request's test-merge commit unless the server sets `APP_COMMIT`. The Oracle deploy sets it; these app nodes do not.
- **Change a secret:** edit the parameter → instance refresh.

## Roll back (Oracle server)

The site on the Oracle server redeploys on every merge to `main`; a rollback is a manual run of the same workflow with an older image. (The AWS steps above are the Auto Scaling Group route and are unchanged.)

1. **Find the last good tag.** GitHub, Actions, **image** workflow history: the commit of the last green run, as `sha-` plus its first 7 characters. Or GitHub, Packages, `kingshot-utils`, which lists every `sha-xxxxxxx` tag.
2. **Run it.** Actions, **image**, **Run workflow** on `main`, and fill **image_tag** with that tag (for example `sha-1a2b3c4`). Build and test are skipped; the deploy job writes that tag to the server and starts it. A tag that does not exist fails at the image pull step.
3. **Readiness confirms it.** The last deploy step polls the public `/healthz` every 10 seconds (up to `READY_TIMEOUT_SECONDS`, default 300) until it reports that tag's commit and a working database. Green means the old image is serving. Red means it is not, whatever the earlier steps said. Images built before `/healthz` existed (before the release-checks change) have no such page, so a rollback to one of them always ends red: check the site by hand instead.
4. **Health check and self-heal follow the image.** The health check is part of the image, so a rollback to an image
   built before the guard rails change means no health check and no self-heal until you roll forward again. Nothing
   restarts that container when it hangs, so watch the site by hand during that time.
5. **Migrations only move forward.** The older image then runs against the newer database. That is safe when the release's migrations only added things (tables, columns, indexes). If a migration renamed, dropped or reshaped something the old image uses, restore the backup taken before the release first (Cloudflare R2, `backups/`), then redeploy the older tag.

### Restore drill

To prove a backup restores, run `sudo /opt/kingshot/restore-drill.sh` on the server. It loads the newest R2 dump into a throwaway `kingshot_restore_drill` database, counts rows, reads the newest migration, drops the database and appends the result to `/var/log/kingshot-restore-drill.log`. It never touches the live `kingshot` database. Paste the printed block into [docs/ops/recovery-drills.md](ops/recovery-drills.md).

## 10. Running more than one app node

- **Shared, so safe across nodes:** the database, the background-job lock (only one node runs the crawler and refresh jobs; another takes over within a minute if it disappears), the owner-login throttle, and the keys that sign cookies.
- **Per node:** the live-API rate limiter and the MightPulse response cache. MightPulse's upstream limits remain shared by each Discord account across its keys and all nodes. Create accounts in Admin → API accounts, then assign each key to its account in Admin → API keys.
- Database migrations take a lock, so several nodes can start at once.

## Costs (after the Free plan's credits)

| Item | Approximate monthly cost |
|---|---|
| `t4g.small` instance (each) | ~$12 |
| 20 GB gp3 disk (each) | ~$1.60 |
| Public IPv4 address (each instance) | ~$3.60 |
| Parameter Store (standard), Auto Scaling, Launch Templates | $0 |
| Cloudflare Tunnel, DNS, R2 up to 10 GB, GitHub Actions and Packages for this project | $0 |

One database node and one app node come to about $35 a month once the credits run out; scaling app nodes adds about $17 each.
