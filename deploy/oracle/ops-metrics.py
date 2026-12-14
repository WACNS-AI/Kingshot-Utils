#!/usr/bin/env python3
"""Posts three ops metrics (disk_used_pct, backup_age_hours, site_up) to OCI Monitoring, namespace kingshot_ops.
Runs from /etc/cron.d/kingshot-ops every 5 minutes, signing in as the server itself (instance principal).
--dry-run prints the values and posts nothing. Never prints the server address."""
import datetime
import json
import os
import sys
import urllib.request

STAMP = "/var/lib/kingshot-ops/backup-ok"
ENV_FILE = "/opt/kingshot/.env"
META = "http://169.254.169.254/opc/v2/instance/"


def public_url():
    url = os.environ.get("PUBLIC_URL", "")
    try:
        with open(ENV_FILE) as f:
            for line in f:
                if line.startswith("PUBLIC_URL="):
                    url = line.split("=", 1)[1].strip().strip("'\"")
    except OSError:
        pass
    return (url or "https://kingshot.wacns.com").rstrip("/")


def disk_used_pct(path="/"):
    s = os.statvfs(path)
    total = s.f_blocks * s.f_frsize
    avail = s.f_bavail * s.f_frsize
    return round((total - avail) / total * 100, 2) if total else 0.0


def backup_age_hours(now=None):
    try:
        with open(STAMP) as f:
            stamp = int(f.read().strip())
    except (OSError, ValueError):
        return 9999.0
    return round(((now or datetime.datetime.now(datetime.timezone.utc).timestamp()) - stamp) / 3600, 2)


def site_up(url):
    try:
        # A named agent: Cloudflare's browser check can refuse Python's default "Python-urllib" one with a 403.
        req = urllib.request.Request(url + "/healthz", headers={"User-Agent": "kingshot-ops/1"})
        with urllib.request.urlopen(req, timeout=10) as r:
            body = r.read(4096).decode("utf-8", "replace")
            return 1.0 if r.status == 200 and '"db":"ok"' in body.replace(" ", "") else 0.0
    except Exception:
        return 0.0


def metadata(path):
    req = urllib.request.Request(META + path, headers={"Authorization": "Bearer Oracle"})
    with urllib.request.urlopen(req, timeout=5) as r:
        return r.read().decode()


def main():
    values = {"disk_used_pct": disk_used_pct(), "backup_age_hours": backup_age_hours(), "site_up": site_up(public_url())}
    if "--dry-run" in sys.argv:
        print(json.dumps(values))
        return 0
    import oci  # installed in /opt/kingshot/ops-venv by install-ops-metrics.sh

    instance_id = metadata("id")
    compartment = metadata("compartmentId")
    region = metadata("canonicalRegionName")
    signer = oci.auth.signers.InstancePrincipalsSecurityTokenSigner()
    client = oci.monitoring.MonitoringClient(
        config={}, signer=signer, service_endpoint=f"https://telemetry-ingestion.{region}.oraclecloud.com")
    now = datetime.datetime.now(datetime.timezone.utc)
    data = [
        oci.monitoring.models.MetricDataDetails(
            namespace="kingshot_ops", compartment_id=compartment, name=name,
            dimensions={"resourceId": instance_id, "host": "kingshot"},
            datapoints=[oci.monitoring.models.Datapoint(timestamp=now, value=value)])
        for name, value in values.items()]
    client.post_metric_data(oci.monitoring.models.PostMetricDataDetails(metric_data=data))
    print(f"{now:%Y-%m-%dT%H:%M:%SZ} posted {json.dumps(values)}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:  # logged by cron into /var/log/kingshot-ops.log
        print(f"{datetime.datetime.now(datetime.timezone.utc):%Y-%m-%dT%H:%M:%SZ} FAILED {type(e).__name__}: {e}")
        sys.exit(1)
