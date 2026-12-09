#!/bin/bash
# Moves the staging site (app-staging) to the image live now runs. The deploy job calls it right after live answers
# with the new commit, so a broken image never reaches staging first and a slow staging start never holds up live:
#   sudo /opt/kingshot/staging-update.sh [seconds to wait, default 300]
# setup.sh has already pulled the image and written .env. Does nothing while the staging profile is off (no STAGING_*
# secrets). Waits until the staging site answers /healthz with this commit and a working database. The site sits behind
# Cloudflare Access, so the check asks the container directly on the server's private network.
set -euo pipefail
export PATH=/snap/bin:/usr/local/bin:/usr/bin:/bin
exec > >(tee -a /var/log/kingshot-deploy.log) 2>&1
cd /opt/kingshot
set -a; . ./.env; set +a
wait_seconds=${1:-300}
[[ "$wait_seconds" =~ ^[0-9]+$ ]] || { echo "usage: staging-update.sh [seconds]" >&2; exit 2; }

if [[ ",${COMPOSE_PROFILES:-}," != *,staging,* ]]; then
  echo "== staging site off (STAGING_* secrets not set): nothing to update"
  exit 0
fi

echo "== staging update $(date -u +%FT%TZ) to ${IMAGE_TAG:-latest}"
docker compose up -d --no-deps app-staging
id=$(docker compose ps -q app-staging)
[ -n "$id" ] || { echo "app-staging did not start" >&2; exit 1; }

start=$SECONDS
body=""
while :; do
  ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$id" 2>/dev/null || true)
  if [ -n "$ip" ]; then
    body=$(curl -s --max-time 5 "http://${ip}:8080/healthz" || true)
    if [[ "$body" == *"\"commit\":\"${APP_COMMIT:-unknown}\""* && "$body" == *'"db":"ok"'* ]]; then
      echo "== staging ready: commit ${APP_COMMIT:-unknown} after $((SECONDS - start)) s"
      exit 0
    fi
  fi
  [ $((SECONDS - start)) -ge "$wait_seconds" ] && break
  sleep 3
done
echo "staging not ready after $((SECONDS - start)) s: ${body:0:200}" >&2
exit 1
