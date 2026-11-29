#!/bin/bash
# Restore drill: loads the newest off-site R2 dump into a throwaway database (kingshot_restore_drill) in the running
# MySQL container, checks it, drops it, and records the result in /var/log/kingshot-restore-drill.log. Run by hand:
#   sudo /opt/kingshot/restore-drill.sh
# Never touches the live `kingshot` database: every statement names kingshot_restore_drill.
# backup.sh dumps without --databases, so the dump has no USE or CREATE DATABASE; --one-database on the load below also
# skips anything that would switch to another database, should that ever change.
set -euo pipefail
export PATH=/snap/bin:/usr/local/bin:/usr/bin:/bin
set -a; . /opt/kingshot/.env; set +a
[ -n "${R2_BUCKET:-}" ] || { echo "no R2_BUCKET: nothing to restore from"; exit 1; }
export AWS_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" AWS_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY" AWS_DEFAULT_REGION=auto
endpoint="https://${R2_ACCOUNT_ID}.r2.cloudflarestorage.com"
compose=(docker compose -f /opt/kingshot/compose.yml)
DRILL_DB=kingshot_restore_drill
LOG=/var/log/kingshot-restore-drill.log

backup=none size=? age=? seconds=? counts="" newest="" result=failed

db_sql() { # db_sql <sql>: one statement as root, bare values out; the statement names kingshot_restore_drill itself
  "${compose[@]}" exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" -N -B -e "$0"' "$1"
}

finish() {
  local code=$?
  db_sql "DROP DATABASE IF EXISTS ${DRILL_DB}" >/dev/null 2>&1 || echo "WARNING: could not drop ${DRILL_DB}" >&2
  [ "$code" -eq 0 ] || result=failed
  {
    echo "== restore drill $(date -u +%FT%TZ)"
    echo "backup: ${backup} (${size} bytes, ${age} old)"
    echo "load seconds: ${seconds}"
    echo "row counts:${counts:- none}"
    echo "newest migration: ${newest:-unknown}"
    echo "result: ${result}"
  } | tee -a "$LOG"
}
trap finish EXIT

backup=$(aws s3 ls "s3://${R2_BUCKET}/backups/" --endpoint-url "$endpoint" | awk '{print $4}' | grep '\.sql\.gz$' | sort | tail -n 1 || true)
[ -n "$backup" ] || { backup=none; echo "no backups found under s3://${R2_BUCKET}/backups/" >&2; exit 1; }
size=$(aws s3 ls "s3://${R2_BUCKET}/backups/${backup}" --endpoint-url "$endpoint" | awk '{print $3}')
stamp=${backup#kingshot-}; stamp=${stamp%.sql.gz} # YYYYMMDD-HHMM, UTC
taken=$(date -u -d "${stamp:0:4}-${stamp:4:2}-${stamp:6:2} ${stamp:9:2}:${stamp:11:2}" +%s 2>/dev/null || echo 0)
age="$(( ($(date -u +%s) - taken) / 3600 )) h"

db_sql "DROP DATABASE IF EXISTS ${DRILL_DB}" >/dev/null
db_sql "CREATE DATABASE ${DRILL_DB} CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci" >/dev/null

started=$(date +%s)
aws s3 cp "s3://${R2_BUCKET}/backups/${backup}" - --endpoint-url "$endpoint" | gunzip \
  | "${compose[@]}" exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" --one-database kingshot_restore_drill'
seconds=$(( $(date +%s) - started ))

for t in users players alliances search_players search_alliances gift_codes schema_migrations; do
  present=$(db_sql "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='${DRILL_DB}' AND table_name='${t}'")
  [ "$present" = 1 ] || continue
  counts+=" ${t}=$(db_sql "SELECT COUNT(*) FROM ${DRILL_DB}.${t}")"
done
newest=$(db_sql "SELECT CONCAT(version, ' ', name) FROM ${DRILL_DB}.schema_migrations ORDER BY version DESC LIMIT 1")
[ -n "$newest" ] || { echo "restored database has no applied migrations" >&2; exit 1; }
result=ok
