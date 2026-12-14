#!/bin/bash
# Nightly MySQL dump to Cloudflare R2 (S3 API), keeping the newest 14. Installed by setup.sh as a cron entry.
set -euo pipefail
export PATH=/snap/bin:/usr/local/bin:/usr/bin:/bin # cron's PATH lacks /snap/bin, where the AWS CLI lives
set -a; . /opt/kingshot/.env; set +a
[ -n "${R2_BUCKET:-}" ] || { echo "no R2_BUCKET: backup skipped"; exit 0; }
export AWS_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" AWS_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY" AWS_DEFAULT_REGION=auto
endpoint="https://${R2_ACCOUNT_ID}.r2.cloudflarestorage.com"
name="kingshot-$(date -u +%Y%m%d-%H%M).sql.gz"
docker compose -f /opt/kingshot/compose.yml exec -T db \
  sh -c 'exec mysqldump --single-transaction --routines --no-tablespaces -uroot -p"$MYSQL_ROOT_PASSWORD" kingshot' \
  | gzip | aws s3 cp - "s3://${R2_BUCKET}/backups/${name}" --endpoint-url "$endpoint"
install -d -m 755 /var/lib/kingshot-ops; date -u +%s > /var/lib/kingshot-ops/backup-ok # success stamp for the backup-late alarm
aws s3 ls "s3://${R2_BUCKET}/backups/" --endpoint-url "$endpoint" | awk '{print $4}' | sort | head -n -14 \
  | while read -r old; do aws s3 rm "s3://${R2_BUCKET}/backups/${old}" --endpoint-url "$endpoint"; done
echo "backup ${name} done"
