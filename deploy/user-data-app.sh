#!/bin/bash
# User data for an App node (Ubuntu Server 24.04, arm64) in the Kingshot-Utils Auto Scaling Group.
# Every boot of a fresh instance: install Docker and the AWS CLI, read /kingshot/* from SSM Parameter Store, pull the
# image named by IMAGE_TAG and start two containers: the app and cloudflared (one more connector of the shared tunnel).
# The node keeps no state; it may be terminated at any time. Log: /var/log/kingshot-bootstrap.log
set -euo pipefail
exec > >(tee -a /var/log/kingshot-bootstrap.log) 2>&1
echo "== kingshot app node bootstrap $(date -u +%FT%TZ)"

retry() { # retry <command...>: five tries, ten seconds apart (network and apt may not be ready right after boot)
  local n
  for n in 1 2 3 4 5; do
    if "$@"; then return 0; fi
    echo "attempt $n failed: $*" >&2; sleep 10
  done
  return 1
}

# --- swap: the app and cloudflared fit in 2 GB, but a little swap keeps a burst from killing either
if [ ! -f /swapfile ]; then
  fallocate -l 1G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

# --- Docker (official apt repository) and the AWS CLI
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
retry snap install aws-cli --classic

# --- secrets: every /kingshot/<NAME> parameter becomes NAME='value' in /opt/kingshot/.env (readable by root only)
imds() { curl -fsS -H "X-aws-ec2-metadata-token: $IMDS_TOKEN" "http://169.254.169.254/latest/meta-data/$1"; }
IMDS_TOKEN=$(retry curl -fsS -X PUT http://169.254.169.254/latest/api/token -H "X-aws-ec2-metadata-token-ttl-seconds: 300")
REGION=$(imds placement/region)
install -d -m 700 /opt/kingshot
ENV_FILE=/opt/kingshot/.env
umask 077
: > "$ENV_FILE"
retry aws ssm get-parameters-by-path --region "$REGION" --path /kingshot/ --with-decryption \
  --query 'Parameters[*].[Name,Value]' --output text > /opt/kingshot/params.tsv
while IFS=$'\t' read -r name value; do
  key=${name#/kingshot/}
  case "$value" in *"'"*) echo "parameter $key contains a single quote; skipped"; continue ;; esac
  printf "%s='%s'\n" "$key" "$value" >> "$ENV_FILE"
done < /opt/kingshot/params.tsv
rm -f /opt/kingshot/params.tsv
for required in DB_HOST MYSQL_PASSWORD SECRETS_MASTER_KEY ADMIN_INITIAL_PASSWORD TUNNEL_TOKEN GHCR_TOKEN; do
  grep -q "^$required=" "$ENV_FILE" || { echo "missing /kingshot/$required in Parameter Store"; exit 1; }
done

# --- the stack: no published ports; cloudflared reaches the app on the private compose network
cat > /opt/kingshot/compose.yml <<'YAML'
services:
  app:
    image: ${IMAGE:-ghcr.io/wacns-ai/kingshot-utils}:${IMAGE_TAG:-latest}
    restart: unless-stopped
    environment:
      ConnectionStrings__Default: "Server=${DB_HOST};Port=3306;Database=kingshot;User ID=kingshot;Password=${MYSQL_PASSWORD};CharSet=utf8mb4"
      MightPulse__ApiKey: ${MIGHTPULSE_API_KEY:-}
      Admin__InitialPassword: ${ADMIN_INITIAL_PASSWORD}
      Secrets__MasterKey: ${SECRETS_MASTER_KEY}
      # Only cloudflared, on this network, may tell the app the visitor's real IP.
      ForwardedHeaders__KnownNetworks__0: 172.30.0.0/24
      Jobs__Enabled: ${JOBS_ENABLED:-true}
    networks: [kingshot]
  cloudflared:
    image: cloudflare/cloudflared:${CLOUDFLARED_TAG:-latest}
    restart: unless-stopped
    command: tunnel --no-autoupdate run
    environment:
      TUNNEL_TOKEN: ${TUNNEL_TOKEN}
    depends_on: [app]
    networks: [kingshot]
networks:
  kingshot:
    ipam:
      config:
        - subnet: 172.30.0.0/24
YAML

cd /opt/kingshot
ghcr_login() { grep '^GHCR_TOKEN=' .env | cut -d= -f2- | tr -d "'" | docker login ghcr.io -u kingshot --password-stdin; }
retry ghcr_login
retry docker compose pull
docker compose up -d
docker logout ghcr.io
echo "== kingshot app node ready $(date -u +%FT%TZ)"
