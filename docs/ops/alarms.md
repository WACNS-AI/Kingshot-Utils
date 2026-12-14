# Server alarms (P9)

Free Oracle Cloud alarms that email the owner when the `kingshot` server, the site or the nightly backup goes wrong.
Everything stays inside the Always Free allowances (Monitoring, Notifications email). Plan:
[2026-12-14-stage1-alarms.md](../superpowers/plans/2026-12-14-stage1-alarms.md).

## What each alarm means

| Alarm | Fires when | First thing to check |
|---|---|---|
| kingshot-not-running | Oracle reports the instance unhealthy (5 min) | Instance state in the Oracle console |
| kingshot-unreachable | Oracle cannot reach the VM (5 min) | Console; reboot from there if it persists |
| kingshot-not-reporting | No CPU readings for 10 min (hung OS or dead agent) | Try SSH; reboot from the console |
| kingshot-cpu-high | CPU above 90% for an hour | `docker stats --no-stream`, `top` |
| kingshot-memory-high | Memory above 90% for 15 min | `docker stats`, `free -m` (the idle-floor container shrinks by itself) |
| kingshot-disk-80 | Root disk over 80% full for 15 min | `df -h /`, `docker system df` |
| kingshot-backup-late | Last good backup older than 26 h (backup runs 03:30 UTC, so this fires about 05:30 after a failed or skipped run) | `/var/log/kingshot-backup.log` |
| kingshot-site-down | The public `/healthz` check failed twice in a row (app, tunnel or database down) | `docker compose ps` |
| kingshot-ops-silent | The metric sender stopped posting (20 min) | `/var/log/kingshot-ops.log`, `/etc/cron.d/kingshot-ops` |

A stopped server fires not-reporting and ops-silent together (and not-running if Oracle marks it unhealthy); that is
expected. Each alarm repeats at most every 4 hours while it stays firing. The two "no readings" alarms use
`absent(72h)`, the longest window Oracle allows: with the default 2 hours a still-silent alarm would reset to OK after
2 hours. After 3 days of silence they go quiet too, so a long outage must be followed up by hand.

## How to run it

1. **The alarm address is one setting, kept off the repository** (it is public): write it to `~/.config/kingshot/alarm-email`
   on the machine that runs the script (or pass it as the argument, or set `ALARM_EMAIL`). To change it later, edit that
   file and run the script again: the new address is subscribed and the old one removed, and Oracle sends a new
   confirmation email to the new address.
   **From a PC with the OCI CLI (DEFAULT profile) or Cloud Shell:** `bash scripts/ops/oci-alarms.sh`.
   It creates or updates a dynamic group `kingshot-metrics`, a policy `kingshot-metrics-post` (posting to the
   `kingshot_ops` namespace only), the topic `kingshot-alarms`, the email subscription and the alarms. Running it
   again is safe. If the API user gets a 403 on the group or policy, the script prints what to create in the console.
2. **Install the metric sender on the server (not done by the deploy).** The disk, backup and site alarms need
   `deploy/oracle/ops-metrics.py`, which posts `disk_used_pct`, `backup_age_hours` and `site_up` every 5 minutes.
   On the server, as root:
   ```
   d=$(mktemp -d) && for f in ops-metrics.py install-ops-metrics.sh; do
     curl -fsSL "https://raw.githubusercontent.com/WACNS-AI/Kingshot-Utils/main/deploy/oracle/$f" -o "$d/$f"; done
   bash "$d/install-ops-metrics.sh"
   ```
   It builds a venv with the pinned `oci` SDK, writes `/etc/cron.d/kingshot-ops` and logs to
   `/var/log/kingshot-ops.log`. Run `sudo /opt/kingshot/backup.sh` once so the backup stamp exists, otherwise the
   backup alarm fires until 03:30 UTC.
3. **After about 10 minutes** run `scripts/ops/oci-alarms.sh` again. The disk, backup, site and silent alarms
   are only created once the `kingshot_ops` metrics exist; the first run prints a reminder if they do not yet.

## What the owner must confirm

- Oracle sends an "OCI Notifications Service Subscription Confirmation" email. Click **Confirm subscription**
  (check spam). Until then no alarm email is delivered.
- Approve running the script: it creates a dynamic group, a policy, a topic, a subscription and up to 9 alarms.
- Optional test at a quiet hour: lower `kingshot-disk-80` to `> 1` with `oci monitoring alarm update`, wait for the
  email, then restore it. Never stop the server to test.

## Silencing an alarm

`oci monitoring alarm update --alarm-id <id> --is-enabled false`, or suppress it in the console.

## Still to confirm on first run

The account's alarm limit (Governance > Limits > Monitoring; 9 is expected to be well under it) and that the
`oci` pip install works on the arm64 server. Already checked: the metric names `instance_status` and
`InstanceAccessibilityStatus` are what this tenancy emits (read-only `oci monitoring metric list`), and Oracle documents
`InstanceAccessibilityStatus` 1 as unreachable, 0 as fine.
