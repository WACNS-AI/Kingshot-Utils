# P9: free Oracle Cloud alarms for the `kingshot` server, step by step

Roadmap item P9 (docs/superpowers/specs/2026-12-09-roadmap-and-overhaul-review.md, line 198) asks for an email when the server stops reporting, the disk passes 80%, the processor stays over 90% for an hour, or the nightly backup fails. The owner accepted it in question 11. This plan also covers memory and the site being down (`/healthz`).

## 0. What I checked (read-only, origin/main fetched 2026-12-14, OCI read calls only)

- **Nothing exists yet.** The tenancy root compartment has 0 alarms, 0 Notifications topics and 0 dynamic groups.
- **Identity domains.** The tenancy uses them (one domain, "Default"). This matters for how the dynamic group is created (step 3).
- **Instance agent.** Monitoring is on (`agent_config.is_monitoring_disabled=false`, all plugins on).
- **Metrics that already exist, free and with no setup:**
  - `oci_computeagent`: CpuUtilization, MemoryUtilization, LoadAverage, MemoryAllocationStalls, Disk bytes and IOPS, Network bytes. **It has no disk-space metric.** The agent reports disk I/O only, never how full the disk is, so "disk filling" needs a custom metric.
  - `oci_compute_infrastructure_health`: `instance_status`. This was 0 on every hourly point while the server was RUNNING. Alarm when it is above 0.
  - `oci_compute_instance_health`: `InstanceAccessibilityStatus` (the hypervisor cannot reach the VM) and `InstanceFileSystemStatus` (filesystem errors or read-only, not fullness). Confirm what the values mean in Oracle's docs before relying on either.
- **Normal levels, so the thresholds are safe:**
  - Hourly mean CPU from 12-07 to 12-14 was 2–6%. The highest 1-minute point was about 49%, but that is a three-hour reading only.
  - Memory was about 27% at most. The idle-floor container (#335) deliberately holds the server near 25%, and its block shrinks as real use grows, so a 90% memory alarm will not be set off by it.
  - Disk was 33% of 96 GB (memory note, 2026-12-08).
- **Always Free allowances** (Oracle's "Always Free Resources" page):
  - Monitoring: 500 million ingestion and 1 billion retrieval datapoints a month.
  - Notifications: 1,000 emails and 1 million HTTPS deliveries a month.
  - APM: 10 synthetic monitor runs an hour.
  - The page does not mention the OCI Health Checks service, so don't use it, because it may cost money.
  - The page gives no alarm count. Check Governance → Limits → Monitoring for the alarm limit before step 6; 9 alarms is expected to be well under it.
- **Repo facts:**
  - `deploy/oracle/backup.sh` runs from cron at 03:30 UTC (installed by `deploy/oracle/setup.sh`).
  - It has `set -euo pipefail`, and with no `R2_BUCKET` it prints "backup skipped" and **exits 0**. A skipped backup therefore looks like success to cron.
  - `setup.sh` copies `deploy/oracle/*` to `/opt/kingshot` on every deploy and writes the `/etc/cron.d/kingshot-*` files.
  - `Kingshot-Utils.Tests/Deploy/ComposeFileTests.cs` asserts exact `setup.sh` lines.
  - The site's public `/healthz` (https://kingshot.wacns.com, the `PUBLIC_URL` default in `image.yml`) returns 200 with `"db":"ok"`. It returns 503 when the database is down.
- **Repo rules to respect:**
  - The repo is public, so commit no OCIDs, email or server IP (find them by lookup at run time).
  - The `ipabot` project shares the server, so keep permissions narrow.
  - Text visitors see never names the data provider.

## 1. Design

```
Oracle metrics (free, already there)        custom namespace kingshot_ops (posted every 5 min by the server)
  instance_status / InstanceAccessibility     disk_used_pct      (os.statvfs("/"))
  CpuUtilization / MemoryUtilization          backup_age_hours   (age of the stamp backup.sh writes on success)
  CpuUtilization absent  (agent/OS dead)      site_up            (1 if PUBLIC_URL/healthz = 200 and db ok, else 0)
                 \                                  /
                  Monitoring alarms (root compartment) --> ONS topic "kingshot-alarms" --> EMAIL subscription (owner)
```

- **Sending the custom metrics.** One host cron job every 5 minutes runs `deploy/oracle/ops-metrics.py`. It uses the OCI Python SDK in a venv at `/opt/kingshot/ops-venv`.
  - It signs in as the server itself, with an instance principal (no keys on disk).
  - It posts to `https://telemetry-ingestion.me-riyadh-1.oraclecloud.com`. Posting must go to the telemetry-ingestion endpoint, not `telemetry.`.
  - It reads the instance OCID and compartment from the instance metadata service (`http://169.254.169.254/opc/v2/instance/`, header `Authorization: Bearer Oracle`), so nothing is hardcoded.
  - Use a host venv rather than a container because a stdlib-only script cannot sign OCI requests (that needs RSA, from `cryptography`). `python3` ships with Ubuntu 24.04 arm64, and the `oci` SDK and `cryptography` publish manylinux aarch64 wheels.
  - **Check on the server** that `pip install oci==<pinned>` succeeds on arm64. If it does not, the fallback is the `ghcr.io/oracle/oci-cli` image, if it has an arm64 build (also to be checked).
- **Free cost.** 3 metrics × 12 a hour × 730 hours ≈ 26,000 datapoints a month, against 500 million free. The cron job runs a few seconds of CPU every 5 minutes.
- **Backup check.** Use an age metric rather than a once-a-day heartbeat with `absent()`:
  - `backup.sh` writes `date -u +%s` to `/var/lib/kingshot-ops/backup-ok` only after `aws s3 cp` succeeded.
  - The age threshold is 26 hours. If the 03:30 run fails, the alarm fires around 05:30 the next day.
  - A skipped run (no `R2_BUCKET`) writes no stamp, so it alarms as well, which is intended.
  - If the stamp file is missing, the script reports 9999.
- **Dead sender.** One extra `absent()` alarm on `disk_used_pct` catches the cron job, the venv or the permissions breaking.

## 2. Repo changes (one PR, `ops/p9-alarms`; no migration)

1. **`deploy/oracle/ops-metrics.py`** (new, about 80 lines):
   - Read `/opt/kingshot/.env` for `PUBLIC_URL` (default `https://kingshot.wacns.com`).
   - Collect the three values:
     - `disk_used_pct` = (total − available) / total × 100 from `os.statvfs("/")`, the way `df` counts it.
     - `backup_age_hours` from the stamp file's value.
     - `site_up` = 1 when GET `PUBLIC_URL/healthz` (10 s timeout) answers 200 with `"db":"ok"` in the body, else 0.
   - Post them with `oci.monitoring.MonitoringClient(config={}, signer=oci.auth.signers.InstancePrincipalsSecurityTokenSigner(), service_endpoint="https://telemetry-ingestion.<region>.oraclecloud.com").post_metric_data(PostMetricDataDetails(metric_data=[MetricDataDetails(namespace="kingshot_ops", compartment_id=<from metadata>, name=..., dimensions={"resourceId": <instance ocid>, "host": "kingshot"}, datapoints=[Datapoint(timestamp=now, value=v)])]))`.
   - `--dry-run` prints the values without posting, for tests and for the owner.
   - Log one line per run, and a line on failure. Exit non-zero on a post failure.
   - Never print the IP.
2. **`deploy/oracle/backup.sh`.** Right after the `aws s3 cp` pipeline line, before pruning: `install -d -m 755 /var/lib/kingshot-ops; date -u +%s > /var/lib/kingshot-ops/backup-ok`. `set -e` and `pipefail` already stop the script before this line on any dump or upload failure.
3. **`deploy/oracle/setup.sh`:**
   - `install -m 755 "$SRC/ops-metrics.py" /opt/kingshot/ops-metrics.py`.
   - Create the venv once: `[ -x /opt/kingshot/ops-venv/bin/python ] || { retry apt-get install -y python3-venv && python3 -m venv /opt/kingshot/ops-venv; }`.
   - Install a pinned SDK: `/opt/kingshot/ops-venv/bin/pip install -q 'oci==<pinned>'`. Pip skips the install when that version is already present.
   - Write the cron file: `echo '*/5 * * * * root /opt/kingshot/ops-venv/bin/python /opt/kingshot/ops-metrics.py >> /var/log/kingshot-ops.log 2>&1' > /etc/cron.d/kingshot-ops`.
   - A pip failure must not fail a deploy, so add `|| echo "ops venv install failed"`. The `absent()` alarm then reports it.
4. **`Kingshot-Utils.Tests/Deploy/ComposeFileTests.cs`** (same style as the existing exact-line asserts):
   - `setup.sh` installs `ops-metrics.py` and writes the exact `/etc/cron.d/kingshot-ops` line.
   - `backup.sh` writes the stamp after the `aws s3 cp` line and before the `aws s3 ls` prune.
   - `backup.sh` writes no stamp on the "backup skipped" path, meaning the stamp line comes after the `R2_BUCKET` guard.
5. **`scripts/ops/oci-alarms.sh`** (new, one-time setup, safe to run again like `launch.sh`). Run it from the PC (OCI CLI, `DEFAULT` profile, `--region me-riyadh-1`) or from Cloud Shell: `bash scripts/ops/oci-alarms.sh owner@example.com`. Full sketch in step 6.
6. **`docs/deploy-oracle.md`**, new section "Alarms":
   - What each alarm means and the first thing to check for each.
   - The thresholds, and the log `/var/log/kingshot-ops.log`.
   - How to silence an alarm: `oci monitoring alarm update --alarm-id … --is-enabled false`, or suppress it in the console.
   - Update the "Logs on the server" line.
7. Add a recovery-drill row to `docs/ops/recovery-drills.md` for the first alarm test (step 8).

## 3. Permission for the server to post metrics (inside `oci-alarms.sh`)

- **Dynamic group `kingshot-metrics`**, with matching rule `instance.id = '<kingshot instance ocid>'`.
  - The tenancy uses identity domains, so the preferred command is `oci identity-domains dynamic-resource-group create --endpoint <Default domain URL from 'oci iam domain list'> --display-name kingshot-metrics --matching-rule "instance.id = '$INSTANCE'" --schemas '["urn:ietf:params:scim:schemas:oracle:idcs:DynamicResourceGroup"]'`.
  - The fallback is `oci iam dynamic-group create --compartment-id $TENANCY --name kingshot-metrics --description "kingshot server posts its ops metrics" --matching-rule "instance.id = '$INSTANCE'"`. It usually works for the Default domain.
  - Check both with `--help` first. Look up by name before creating.
- **Policy `kingshot-metrics-post`** (root compartment): `Allow dynamic-group kingshot-metrics to use metrics in tenancy where target.metrics.namespace='kingshot_ops'`. In an identity-domain tenancy, write the group as `'Default'/'kingshot-metrics'`.
  - The CLI is `oci iam policy create -c $TENANCY --name kingshot-metrics-post --description "..." --statements '[...]'`.
  - This grants posting to that one namespace only. `ipabot` runs on the same server and could use this permission too, but only to post `kingshot_ops` metrics. That is acceptable; say so in the PR.
- **Who can create these.** The `DEFAULT` profile's API user is the owner's own administrator user, so it can create both. If it gets a 403, the owner creates them in the console (Identity → Domains → Default → Dynamic groups; Identity → Policies).

## 4. Topic and email subscription

```bash
TOPIC=$(oci ons topic list -c "$C" --all | jq -r '.data[] | select(.name=="kingshot-alarms") | ."topic-id"' | head -1)
[ -n "$TOPIC" ] || TOPIC=$(oci ons topic create -c "$C" --name kingshot-alarms \
   --description "Kingshot server alarms" | jq -r '.data."topic-id"')
oci ons subscription list -c "$C" --topic-id "$TOPIC" --all \
  | jq -e --arg e "$EMAIL" '.data[] | select(.endpoint==$e)' >/dev/null \
  || oci ons subscription create -c "$C" --topic-id "$TOPIC" --protocol EMAIL --subscription-endpoint "$EMAIL"
```

- The subscription stays **PENDING** until the owner clicks the link in Oracle's confirmation email. No alarm email arrives until then.
- The script ends by printing the subscription's `lifecycle-state`.

## 5. The alarms

All alarms are in the root compartment, sent to the topic, with `--message-format ONS_OPTIMIZED` and `--repeat-notification-duration PT4H`, so one long outage sends no more than about 6 emails a day against 1,000 a month. `$I` is the instance OCID found by lookup.

| # | Name | Namespace | Query | Pending | Severity |
|---|---|---|---|---|---|
| 1 | kingshot-not-running | oci_compute_infrastructure_health | `instance_status[1m]{resourceId = "$I"}.max() > 0` | PT5M | CRITICAL |
| 2 | kingshot-unreachable | oci_compute_instance_health | `InstanceAccessibilityStatus[1m]{resourceId = "$I"}.max() > 0` | PT5M | CRITICAL |
| 3 | kingshot-not-reporting | oci_computeagent | `CpuUtilization[1m]{resourceId = "$I"}.absent()` | PT10M | CRITICAL |
| 4 | kingshot-cpu-high | oci_computeagent | `CpuUtilization[1m]{resourceId = "$I"}.mean() > 90` | PT1H | WARNING |
| 5 | kingshot-memory-high | oci_computeagent | `MemoryUtilization[1m]{resourceId = "$I"}.mean() > 90` | PT15M | CRITICAL |
| 6 | kingshot-disk-80 | kingshot_ops | `disk_used_pct[5m]{resourceId = "$I"}.max() > 80` | PT15M | WARNING |
| 7 | kingshot-backup-late | kingshot_ops | `backup_age_hours[5m]{resourceId = "$I"}.max() > 26` | PT10M | CRITICAL |
| 8 | kingshot-site-down | kingshot_ops | `site_up[5m]{resourceId = "$I"}.max() < 1` | PT10M | CRITICAL |
| 9 | kingshot-ops-silent | kingshot_ops | `disk_used_pct[5m]{resourceId = "$I"}.absent()` | PT20M | WARNING |

- **Alarm 3** also catches a hung OS or a dead agent while the VM is still RUNNING.
- **Alarm 8** fires after 2 failed checks in a row.
- **Alarm 9** fires when the sender has died.
- **`absent()`:**
  - Check the detection window: `absent()` takes an optional duration such as `absent(10m)`, and the default and allowed range need checking in the MQL docs.
  - An `absent()` alarm stays FIRING for as long as no data arrives. A stopped server therefore sets off alarms 1, 3 and 9 together. That is expected; say so in the docs.
- **Alarms 6 to 9** can only be created after metrics have been posted once (step 7).
- Optional: a second disk alarm at 90%, CRITICAL.

Command pattern (check flags with `oci monitoring alarm create --help`; flags are hyphenated):

```bash
make_alarm() { # name namespace query pending severity body
  local id; id=$(oci monitoring alarm list -c "$C" --display-name "$1" --all | jq -r '.data[0].id // empty')
  local args=(--display-name "$1" --metric-compartment-id "$C" --namespace "$2" --query-text "$3"
              --pending-duration "$4" --severity "$5" --body "$6" --destinations "[\"$TOPIC\"]"
              --is-enabled true --repeat-notification-duration PT4H --message-format ONS_OPTIMIZED)
  if [ -n "$id" ]; then oci monitoring alarm update --alarm-id "$id" "${args[@]}" --force >/dev/null
  else oci monitoring alarm create -c "$C" "${args[@]}" >/dev/null; fi
  echo "alarm $1 ok"
}
```

- Check whether the query flag is `--query-text` or `--query` in the installed CLI version.
- Each alarm body says in plain words what to check, for example "Backup older than 26 h: see /var/log/kingshot-backup.log". It names no server address and no data provider.

## 6. `scripts/ops/oci-alarms.sh` outline

```bash
#!/bin/bash
# One-time (repeatable) setup of the free Oracle alarms for the kingshot server. Usage: bash oci-alarms.sh <email>
set -euo pipefail
EMAIL="${1:?usage: bash oci-alarms.sh <alarm email>}"
C="${OCI_TENANCY:-$(oci os ns get-metadata | jq -r '.data."default-s3-compartment-id"')}"   # same as launch.sh
I=$(oci compute instance list -c "$C" --display-name kingshot --lifecycle-state RUNNING --all | jq -r '.data[0].id')
# 1. dynamic group + policy (section 3)   2. topic + subscription (section 4)
# 3. alarms 1-5 (built-in metrics)
# 4. alarms 6-9 only if 'oci monitoring metric list -c $C --namespace kingshot_ops' returns disk_used_pct;
#    otherwise print "deploy first, wait 10 minutes, run again"
# 5. print subscription state and 'oci monitoring alarm list' names + states; never print the IP or the email back
```

## 7. Order of work

1. Build the PR from step 2, with Haiku building and Sonnet reviewing per the usual split. Run the deploy tests locally. Also run `python ops-metrics.py --dry-run` against fixtures.
2. Run the IAM part of `oci-alarms.sh` (step 3) **before** merging, so the first deploy's cron job can post. Until then the script only logs 401 or 404 errors.
3. Merge when green; the deploy installs the venv and cron job.
4. After 10 minutes, check from the PC that the metrics arrive: `oci monitoring metric-data summarize-metrics-data -c $C --namespace kingshot_ops --query-text 'disk_used_pct[5m].max()'`.
5. Run `sudo /opt/kingshot/backup.sh` once (with the owner's OK) so the backup stamp exists. Otherwise alarm 7 fires until 03:30 UTC.
6. Run `bash scripts/ops/oci-alarms.sh <owner email>` (owner OK needed, because it creates cloud resources and an email subscription).
7. The owner confirms the subscription email.
8. **Test** at a quiet hour: temporarily lower `kingshot-disk-80` to `> 1` with `alarm update`, wait for the email, then restore it. Record the test in `recovery-drills.md`.

Never stop the server to test, and never test `site_up` by stopping the app.

## 8. Checking the site from outside (healthz), free options

- **Primary (in this PR).** The `site_up` metric checks the public URL from the server, going out through Cloudflare and back in through the tunnel to the app. It catches app, tunnel and database outages. It cannot see the whole server being down, but alarms 1, 3 and 9 do.
- **Optional, phase 2.** An OCI APM synthetic REST monitor on `PUBLIC_URL/healthz`, every 10 minutes (6 runs an hour, inside the free 10), from one vantage point.
  - Check that an Always Free APM domain can be created in me-riyadh-1 and which vantage points are offered.
  - Check the metric name in `oci_apm_synthetics` for the alarm (for example a monitor status or availability metric).
  - Cloudflare may challenge Oracle's probe IPs. The deploy job's plain curl from GitHub runners gets through today, so it probably works, but test it.
- **Not used:**
  - OCI Health Checks: not on the Always Free list.
  - Scheduled GitHub Actions: they run late and can be dropped.
  - Third-party uptime services such as UptimeRobot's free plan: they would need an outside account, so that is the owner's call.

## 9. What the owner must do

1. Give the email address for alarms.
2. Approve running `scripts/ops/oci-alarms.sh`. It creates a dynamic group, a policy, a topic, a subscription and 9 alarms, all free.
3. Open Oracle's "OCI Notifications Service Subscription Confirmation" email and click **Confirm subscription**. Check the spam folder. Nothing is delivered until this is done.
4. If the API user gets a 403 creating the dynamic group or policy, create them in the console using the text in step 3.
5. When an alarm email arrives: open the alarm in Observability → Alarms, follow the "what to check" line in its body, and then reply to Claude or open the site as needed.

## 10. Still to confirm (none of these block writing the PR)

- `oci` SDK pip install on arm64 Ubuntu 24.04 (expected to work).
- The CLI's exact flag names (`--query-text` vs `--query`, and the identity-domains dynamic group command).
- The `absent()` detection window and default.
- What `InstanceAccessibilityStatus` values mean.
- The alarm count limit in Governance → Limits.
- APM availability in me-riyadh-1, if phase 2 goes ahead.
