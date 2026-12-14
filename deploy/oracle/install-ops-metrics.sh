#!/bin/bash
# One-time, manual install of the ops-metrics sender (NOT run by setup.sh or the deploy, which does not copy these
# files to /opt/kingshot). Run on the server as root, with ops-metrics.py beside it (docs/ops/alarms.md, step 2):
#   sudo bash install-ops-metrics.sh
# Needs the dynamic group + policy from scripts/ops/oci-alarms.sh first. Safe to run again.
set -euo pipefail
SRC="$(cd "$(dirname "$0")" && pwd)"
install -m 755 "$SRC/ops-metrics.py" /opt/kingshot/ops-metrics.py
[ -x /opt/kingshot/ops-venv/bin/python ] || { apt-get update -q && apt-get install -y python3-venv && python3 -m venv /opt/kingshot/ops-venv; }
/opt/kingshot/ops-venv/bin/pip install -q 'oci==2.194.0'
install -d -m 755 /var/lib/kingshot-ops
echo '*/5 * * * * root /opt/kingshot/ops-venv/bin/python /opt/kingshot/ops-metrics.py >> /var/log/kingshot-ops.log 2>&1' > /etc/cron.d/kingshot-ops
/opt/kingshot/ops-venv/bin/python /opt/kingshot/ops-metrics.py --dry-run
echo "installed; first real post within 5 minutes (tail /var/log/kingshot-ops.log)"
