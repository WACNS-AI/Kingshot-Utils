#!/bin/bash
# Runs on the Oracle server as root on every deploy (GitHub Actions copies deploy/oracle/ plus a .env and calls it).
# Safe to repeat: installs Docker and the AWS CLI once, then installs the new settings and restarts what changed.
# stdin: line 1 = registry user, line 2 = a short-lived GitHub token that can read the private image.
set -euo pipefail
SRC=$(cd "$(dirname "$0")" && pwd)
read -r GHCR_USER
read -r GHCR_TOKEN
exec > >(tee -a /var/log/kingshot-deploy.log) 2>&1
echo "== kingshot deploy $(date -u +%FT%TZ)"

retry() { # retry <command...>: five tries, ten seconds apart
  local n
  for n in 1 2 3 4 5; do
    if "$@"; then return 0; fi
    echo "attempt $n failed: $*" >&2; sleep 10
  done
  return 1
}

if ! command -v docker >/dev/null; then
  export DEBIAN_FRONTEND=noninteractive
  retry apt-get update -y
  retry apt-get install -y ca-certificates curl
  install -m 0755 -d /etc/apt/keyrings
  retry curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
  chmod a+r /etc/apt/keyrings/docker.asc
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
    > /etc/apt/sources.list.d/docker.list
  retry apt-get update -y
  retry apt-get install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
fi
command -v aws >/dev/null || [ -x /snap/bin/aws ] || retry snap install aws-cli --classic

install -d -m 700 /opt/kingshot /var/lib/kingshot-mysql
install -m 600 "$SRC/.env" /opt/kingshot/.env
install -m 644 "$SRC/compose.yml" /opt/kingshot/compose.yml
install -m 700 "$SRC/backup.sh" /opt/kingshot/backup.sh
install -m 700 "$SRC/restore-drill.sh" /opt/kingshot/restore-drill.sh
install -m 700 "$SRC/staging-update.sh" /opt/kingshot/staging-update.sh
install -m 644 "$SRC/idle-floor.py" /opt/kingshot/idle-floor.py
echo '30 3 * * * root /opt/kingshot/backup.sh >> /var/log/kingshot-backup.log 2>&1' > /etc/cron.d/kingshot-backup
# Weekly, an hour after Sunday's backup: the staging site's database becomes a copy of that backup. It is the restore
# drill too (same load and checks, same log); it does nothing while the staging site is off.
echo '30 4 * * 0 root /opt/kingshot/restore-drill.sh staging >> /var/log/kingshot-staging-refresh.log 2>&1' > /etc/cron.d/kingshot-staging-refresh
# Compose marks a hung app unhealthy but does not restart it: restart only the app container, never the database.
echo '* * * * * root for s in app app-staging; do docker ps -q --filter health=unhealthy --filter label=com.docker.compose.service=$s; done | xargs -r docker restart >> /var/log/kingshot-heal.log 2>&1' > /etc/cron.d/kingshot-heal
rm -rf "$SRC"

cd /opt/kingshot
ghcr_login() { printf '%s' "$GHCR_TOKEN" | docker login ghcr.io -u "$GHCR_USER" --password-stdin; }
retry ghcr_login
retry docker compose pull
docker logout ghcr.io

# The staging site's database and MySQL user (only when the deploy job switched the staging profile on). The user can
# touch kingshot_staging and nothing else: the underscore is escaped in the grant, where a bare _ matches any character.
# Names no other database (not live, not the PC runs' test one). The password goes in on stdin, so it never shows
# in a process list.
set -a; . /opt/kingshot/.env; set +a
if [[ ",${COMPOSE_PROFILES:-}," == *,staging,* ]]; then
  [[ "${STAGING_MYSQL_PASSWORD:-}" =~ ^[A-Za-z0-9+/=_.-]{16,}$ ]] \
    || { echo "STAGING_MYSQL_PASSWORD must be 16+ letters, digits or + / = _ . -" >&2; exit 1; }
  docker compose up -d --wait db
  printf '%s\n' \
    "CREATE DATABASE IF NOT EXISTS kingshot_staging CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;" \
    "CREATE USER IF NOT EXISTS 'kingshot_staging'@'%' IDENTIFIED BY '${STAGING_MYSQL_PASSWORD}';" \
    "ALTER USER 'kingshot_staging'@'%' IDENTIFIED BY '${STAGING_MYSQL_PASSWORD}';" \
    "GRANT ALL PRIVILEGES ON \`kingshot\\_staging\`.* TO 'kingshot_staging'@'%';" \
    | docker compose exec -T db sh -c 'exec mysql -uroot -p"$MYSQL_ROOT_PASSWORD"'
  echo "staging database and user ready"
else
  # The staging profile was switched off: take the staging site down (its database stays).
  docker compose --profile staging rm -sf app-staging
fi

# Live (and the idle floor). The deploy job moves app-staging to the new image afterwards (staging-update.sh), once live
# answers with it.
docker compose up -d --remove-orphans db app cloudflared idle-floor
docker image prune -f >/dev/null
# Every deploy pulls a new app image under its own sha- tag, and the prune above only removes untagged ones: by
# 2026-12-08 the server held all 143 since the first deploy. Keep the ten newest (newest first, by build time), so a
# quick rollback needs no download; an older one is still in the registry and a rollback pulls it again. The filter
# takes the image under any owner: the 137 pulled before the repository moved to WACNS-AI are named ghcr.io/wacns/...,
# a name no deploy uses any more. The image in use is never removed (docker refuses), and nothing here may fail a
# deploy that has already happened.
KEEP_IMAGES=10
docker images --filter 'reference=ghcr.io/*/kingshot-utils' --format '{{.CreatedAt}}|{{.Repository}}:{{.Tag}}' \
  | sort -r | tail -n +$((KEEP_IMAGES + 1)) | cut -d'|' -f2 | grep -v ':<none>$' \
  | xargs -r docker rmi >/dev/null 2>&1 || true
echo "== kingshot deploy done $(date -u +%FT%TZ)"
