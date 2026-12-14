#!/bin/bash
# One-time, repeatable setup of the free Oracle alarms for the kingshot server (plan P9).
# Run it from a PC with the OCI CLI (DEFAULT profile) or from Cloud Shell:
#   bash scripts/ops/oci-alarms.sh [alarm email address]
# The address is one setting, never in the repository (it is public): the argument, else $ALARM_EMAIL, else the first line of
# $ALARM_EMAIL_FILE (default ~/.config/kingshot/alarm-email). Change it by editing that file and running this again: the topic
# then keeps exactly one email subscription, the new one (the old address is unsubscribed).
# It creates (or updates, so running it again is safe): a dynamic group + policy that let the server post its own
# ops metrics, a Notifications topic "kingshot-alarms", an EMAIL subscription, and the Monitoring alarms.
# Always Free only. Prints no IP and no email address. Details: docs/ops/alarms.md
set -euo pipefail
ALARM_EMAIL_FILE="${ALARM_EMAIL_FILE:-$HOME/.config/kingshot/alarm-email}"
EMAIL="${1:-${ALARM_EMAIL:-}}"
if [ -z "$EMAIL" ] && [ -f "$ALARM_EMAIL_FILE" ]; then EMAIL=$(head -n1 "$ALARM_EMAIL_FILE" | tr -d '[:space:]'); fi
[ -n "$EMAIL" ] || { echo "no alarm email: pass it, set ALARM_EMAIL, or write it to $ALARM_EMAIL_FILE" >&2; exit 2; }
[[ "$EMAIL" == *@*.* ]] || { echo "the alarm email does not look like an address" >&2; exit 2; }
NAME=kingshot
NS=kingshot_ops
C="${OCI_TENANCY:-$(oci os ns get-metadata | jq -r '.data."default-s3-compartment-id"')}"
first() { jq -r '.data[0].id // empty'; }

I=$(oci compute instance list -c "$C" --display-name "$NAME" --lifecycle-state RUNNING --all | first)
[ -n "$I" ] || { echo "no RUNNING instance named $NAME found" >&2; exit 1; }

# 1. Permission for the server to post its custom metrics (only the kingshot_ops namespace).
DG=kingshot-metrics
RULE="instance.id = '$I'"
DGID=$(oci iam dynamic-group list -c "$C" --all | jq -r --arg n "$DG" '[.data[] | select(.name==$n)][0].id // empty')
if [ -z "$DGID" ]; then
  oci iam dynamic-group create -c "$C" --name "$DG" --description "kingshot server posts its ops metrics" \
    --matching-rule "$RULE" >/dev/null \
    || echo "could not create dynamic group $DG: create it in the console (Identity > Domains > Default > Dynamic groups) with rule: $RULE" >&2
else
  oci iam dynamic-group update --dynamic-group-id "$DGID" --matching-rule "$RULE" --force >/dev/null
fi
STATEMENT="Allow dynamic-group $DG to use metrics in tenancy where target.metrics.namespace='$NS'"
POLID=$(oci iam policy list -c "$C" --all | jq -r '[.data[] | select(.name=="kingshot-metrics-post")][0].id // empty')
if [ -z "$POLID" ]; then
  oci iam policy create -c "$C" --name kingshot-metrics-post --description "kingshot server may post ops metrics" \
    --statements "[\"$STATEMENT\"]" >/dev/null \
    || echo "could not create the policy: create it in the console with statement: $STATEMENT" >&2
else
  oci iam policy update --policy-id "$POLID" --statements "[\"$STATEMENT\"]" --force >/dev/null
fi

# 2. Topic + email subscription (stays PENDING until the owner clicks the link in Oracle's email).
TOPIC=$(oci ons topic list -c "$C" --all | jq -r '[.data[] | select(.name=="kingshot-alarms")][0]."topic-id" // empty')
[ -n "$TOPIC" ] || TOPIC=$(oci ons topic create -c "$C" --name kingshot-alarms --description "Kingshot server alarms" \
  | jq -r '.data."topic-id"')
oci ons subscription list -c "$C" --topic-id "$TOPIC" --all \
  | jq -e --arg e "$EMAIL" '.data[] | select(.endpoint==$e and .["lifecycle-state"]!="DELETED")' >/dev/null \
  || oci ons subscription create -c "$C" --topic-id "$TOPIC" --protocol EMAIL --subscription-endpoint "$EMAIL" >/dev/null
# One address only: an email subscription for any other address (an earlier setting) is removed.
oci ons subscription list -c "$C" --topic-id "$TOPIC" --all \
  | jq -r --arg e "$EMAIL" '.data[] | select(.protocol=="EMAIL" and .endpoint!=$e and .["lifecycle-state"]!="DELETED") | .id' \
  | while read -r old; do [ -n "$old" ] && oci ons subscription delete --subscription-id "$old" --force >/dev/null && echo "removed the previous alarm address"; done

# 3. Alarms (root compartment, to the topic, at most one repeat email per 4 hours).
make_alarm() { # name namespace query pending severity body
  local id
  id=$(oci monitoring alarm list -c "$C" --display-name "$1" --all | jq -r '[.data[] | select(."lifecycle-state"=="ACTIVE")][0].id // empty')
  local args=(--display-name "$1" --metric-compartment-id "$C" --namespace "$2" --query-text "$3"
              --pending-duration "$4" --severity "$5" --body "$6" --destinations "[\"$TOPIC\"]"
              --is-enabled true --repeat-notification-duration PT4H --message-format ONS_OPTIMIZED)
  if [ -n "$id" ]; then oci monitoring alarm update --alarm-id "$id" "${args[@]}" --force >/dev/null
  else oci monitoring alarm create -c "$C" "${args[@]}" >/dev/null; fi
  echo "alarm $1 ok"
}
D="resourceId = \"$I\""
# absent(72h): the longest absence window MQL allows. The default (2 h) resets a still-silent alarm to OK after 2 hours.
make_alarm kingshot-not-running oci_compute_infrastructure_health "instance_status[1m]{$D}.max() > 0" PT5M CRITICAL \
  "The kingshot server is not in a healthy running state. Check the instance in the Oracle console (Compute > Instances)."
make_alarm kingshot-unreachable oci_compute_instance_health "InstanceAccessibilityStatus[1m]{$D}.max() > 0" PT5M CRITICAL \
  "Oracle cannot reach the kingshot VM. Check the instance in the Oracle console; reboot it from there if it stays this way."
make_alarm kingshot-not-reporting oci_computeagent "CpuUtilization[1m]{$D}.absent(72h)" PT10M CRITICAL \
  "The server stopped sending CPU readings (hung OS or dead agent). Try SSH; if it does not answer, reboot from the console."
make_alarm kingshot-cpu-high oci_computeagent "CpuUtilization[1m]{$D}.mean() > 90" PT1H WARNING \
  "CPU has stayed above 90% for an hour. SSH in and run: docker stats --no-stream; top."
make_alarm kingshot-memory-high oci_computeagent "MemoryUtilization[1m]{$D}.mean() > 90" PT15M CRITICAL \
  "Memory is above 90%. SSH in and run: docker stats --no-stream; free -m. The idle-floor container should shrink on its own."

# Alarms on the custom metrics can only be created once the server has posted them (see docs/ops/alarms.md).
if oci monitoring metric list -c "$C" --namespace "$NS" --name disk_used_pct --all 2>/dev/null | jq -e '.data | length > 0' >/dev/null; then
  make_alarm kingshot-disk-80 "$NS" "disk_used_pct[5m]{$D}.max() > 80" PT15M WARNING \
    "Disk is over 80% full. SSH in and run: df -h /; docker system df; du -sh /var/lib/docker."
  make_alarm kingshot-backup-late "$NS" "backup_age_hours[5m]{$D}.max() > 26" PT10M CRITICAL \
    "The last good database backup is over 26 hours old. See /var/log/kingshot-backup.log on the server."
  make_alarm kingshot-site-down "$NS" "site_up[5m]{$D}.max() < 1" PT10M CRITICAL \
    "The public health check failed twice in a row. Check the app, tunnel and database containers: docker compose ps."
  make_alarm kingshot-ops-silent "$NS" "disk_used_pct[5m]{$D}.absent(72h)" PT20M WARNING \
    "The server's metric sender went quiet. See /var/log/kingshot-ops.log and the cron file /etc/cron.d/kingshot-ops."
else
  echo "no $NS metrics yet: install the sender on the server (docs/ops/alarms.md), wait 10 minutes, then run this again."
fi

# 4. Report (no email address, no IP).
echo "subscription states:"
oci ons subscription list -c "$C" --topic-id "$TOPIC" --all | jq -r '.data[] | .["lifecycle-state"]'
echo "alarms:"
oci monitoring alarm list -c "$C" --all | jq -r '.data[] | select(.["display-name"]|startswith("kingshot-")) | "\(.["display-name"]) \(.["lifecycle-state"])"'
echo "Reminder: the owner must click the confirmation link in Oracle's email, or no alarm email is delivered."
