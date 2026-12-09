#!/bin/bash
# Restore drill: loads the newest off-site R2 dump into a throwaway database in the running MySQL container, checks it,
# and records the result in /var/log/kingshot-restore-drill.log.
#   sudo /opt/kingshot/restore-drill.sh           the drill: loads into kingshot_restore_drill, checks it, drops it
#   sudo /opt/kingshot/restore-drill.sh staging   the weekly staging refresh (cron, see setup.sh): the same load and
#                                                 checks into kingshot_staging_load; once they pass, the same dump is
#                                                 loaded again into the staging site's database (kingshot_staging) and
#                                                 app-staging restarts on it. A failed download, load or check leaves
#                                                 staging as it was.
# Never touches the live `kingshot` database or the PC runs' test database: every statement names the scratch database
# or kingshot_staging, both fixed below. backup.sh dumps without --databases, so the dump has no USE or CREATE
# DATABASE; --one-database on the load below also skips anything that would switch to another database, should that
# ever change.
set -euo pipefail
export PATH=/snap/bin:/usr/local/bin:/usr/bin:/bin
set -a; . /opt/kingshot/.env; set +a
MODE=${1:-drill}
case "$MODE" in
  drill) DRILL_DB=kingshot_restore_drill ;;
  staging) DRILL_DB=kingshot_staging_load ;;
  *) echo "usage: restore-drill.sh [staging]" >&2; exit 2 ;;
esac
STAGING_DB=kingshot_staging
if [ "$MODE" = staging ] && [[ ",${COMPOSE_PROFILES:-}," != *,staging,* ]]; then
  echo "== staging refresh $(date -u +%FT%TZ): staging site off (STAGING_* secrets not set), nothing to refresh"
  exit 0
fi
[ -n "${R2_BUCKET:-}" ] || { echo "no R2_BUCKET: nothing to restore from"; exit 1; }
export AWS_ACCESS_KEY_ID="$R2_ACCESS_KEY_ID" AWS_SECRET_ACCESS_KEY="$R2_SECRET_ACCESS_KEY" AWS_DEFAULT_REGION=auto
endpoint="https://${R2_ACCOUNT_ID}.r2.cloudflarestorage.com"
compose=(docker compose -f /opt/kingshot/compose.yml)
LOG=/var/log/kingshot-restore-drill.log

backup=none size=? age=? seconds=? counts="" newest="" result=failed kept="" staging_stopped=no
# The dump holds live's data (password hashes included): only root may read it, at every step. The AWS CLI writes a
# download to its own temporary file and renames it, so the umask, not the target's mode, decides that file's mode;
# both live inside a mode-0700 directory as well.
umask 077
dump_dir=$(mktemp -d /tmp/kingshot-restore.XXXXXX)
dump="$dump_dir/backup.sql.gz"

db_sql() { # db_sql <sql>: one statement as root, bare values out; the statement names its database itself
  "${compose[@]}" exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" -N -B -e "$0"' "$1"
}

load_into() { # load_into <database>: the downloaded dump into one existing database, and nowhere else
  gunzip -c "$dump" | "${compose[@]}" exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD" --one-database "$0"' "$1"
}

finish() {
  local code=$?
  db_sql "DROP DATABASE IF EXISTS ${DRILL_DB}" >/dev/null 2>&1 || echo "WARNING: could not drop ${DRILL_DB}" >&2
  rm -rf "$dump_dir"
  # Once stopped, the staging site always runs again: on the fresh copy, or on whatever the failed load left.
  if [ "$staging_stopped" = yes ]; then
    "${compose[@]}" up -d --no-deps app-staging >/dev/null 2>&1 || echo "WARNING: could not start app-staging" >&2
  fi
  [ "$code" -eq 0 ] || result=failed
  {
    echo "== restore drill $(date -u +%FT%TZ)$([ "$MODE" = staging ] && echo " (weekly staging refresh)")"
    echo "backup: ${backup} (${size} bytes, ${age} old)"
    echo "load seconds: ${seconds}"
    echo "row counts:${counts:- none}"
    echo "newest migration: ${newest:-unknown}"
    if [ "$MODE" = staging ]; then echo "kept as: ${kept:-nothing}"; fi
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
aws s3 cp "s3://${R2_BUCKET}/backups/${backup}" "$dump" --endpoint-url "$endpoint" --only-show-errors
load_into "$DRILL_DB"
seconds=$(( $(date +%s) - started ))

for t in users players alliances search_players search_alliances gift_codes schema_migrations; do
  present=$(db_sql "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='${DRILL_DB}' AND table_name='${t}'")
  [ "$present" = 1 ] || continue
  counts+=" ${t}=$(db_sql "SELECT COUNT(*) FROM ${DRILL_DB}.${t}")"
done
newest=$(db_sql "SELECT CONCAT(version, ' ', name) FROM ${DRILL_DB}.schema_migrations ORDER BY version DESC LIMIT 1")
[ -n "$newest" ] || { echo "restored database has no applied migrations" >&2; exit 1; }

if [ "$MODE" = staging ]; then
  # The checked dump replaces the staging database. It is loaded a second time rather than moved, because RENAME TABLE
  # across databases does not carry the foreign keys safely. app-staging is down for the load (a minute or two, once a
  # week). Dropping the database keeps the staging user's grant. On the copy the staging site cannot read live's
  # secrets (it has its own master key) and makes itself a new key ring, so everyone is signed out of staging.
  staging_stopped=yes
  "${compose[@]}" stop app-staging
  db_sql "DROP DATABASE IF EXISTS ${STAGING_DB}" >/dev/null
  db_sql "CREATE DATABASE ${STAGING_DB} CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci" >/dev/null
  load_into "$STAGING_DB"
  kept=$STAGING_DB
fi
result=ok
