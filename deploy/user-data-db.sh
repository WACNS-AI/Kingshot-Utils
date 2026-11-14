#!/bin/bash
# User data for the Database node (Ubuntu Server 24.04, arm64): one always-on instance outside the Auto Scaling Group.
# Installs Docker and the AWS CLI, reads /kingshot/* from SSM Parameter Store, starts MySQL 8.0 with its data on this
# instance's disk (/var/lib/kingshot-mysql), and installs a nightly gzip dump to Cloudflare R2 that keeps 14 days.
# Port 3306 is open only to the App nodes' security group. Log: /var/log/kingshot-bootstrap.log
set -euo pipefail
exec > >(tee -a /var/log/kingshot-bootstrap.log) 2>&1
echo "== kingshot database node bootstrap $(date -u +%FT%TZ)"

retry() { # retry <command...>: five tries, ten seconds apart
  local n
  for n in 1 2 3 4 5; do
    if "$@"; then return 0; fi
    echo "attempt $n failed: $*" >&2; sleep 10
  done
  return 1
}

if [ ! -f /swapfile ]; then
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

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
for required in MYSQL_ROOT_PASSWORD MYSQL_PASSWORD; do
  grep -q "^$required=" "$ENV_FILE" || { echo "missing /kingshot/$required in Parameter Store"; exit 1; }
done

install -d -m 700 /var/lib/kingshot-mysql
cat > /opt/kingshot/compose.yml <<'YAML'
services:
  db:
    image: mysql:8.0
    restart: unless-stopped
    command:
      - --character-set-server=utf8mb4
      - --collation-server=utf8mb4_0900_ai_ci
      - --innodb-buffer-pool-size=512M
      # A node that vanishes without closing its connection would hold the job lock until MySQL notices: 5 minutes,
      # not the 8-hour default. Safe: the job leader uses its lock connection every minute, and the app's pooled
      # connections are closed after 3 idle minutes.
      - --wait-timeout=300
      - --interactive-timeout=300
    environment:
      MYSQL_ROOT_PASSWORD: ${MYSQL_ROOT_PASSWORD}
      MYSQL_DATABASE: kingshot
      MYSQL_USER: kingshot
      MYSQL_PASSWORD: ${MYSQL_PASSWORD}
    ports:
      - "3306:3306"
    volumes:
      - /var/lib/kingshot-mysql:/var/lib/mysql
YAML
cd /opt/kingshot
retry docker compose pull
docker compose up -d

# --- nightly backup to Cloudflare R2 (S3 API), 03:30 UTC, keeping the newest 14 dumps
cat > /opt/kingshot/backup.sh <<'SH'
#!/bin/bash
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
aws s3 ls "s3://${R2_BUCKET}/backups/" --endpoint-url "$endpoint" | awk '{print $4}' | sort | head -n -14 \
  | while read -r old; do aws s3 rm "s3://${R2_BUCKET}/backups/${old}" --endpoint-url "$endpoint"; done
echo "backup ${name} done"
SH
chmod 700 /opt/kingshot/backup.sh
echo '30 3 * * * root /opt/kingshot/backup.sh >> /var/log/kingshot-backup.log 2>&1' > /etc/cron.d/kingshot-backup
echo "== kingshot database node ready $(date -u +%FT%TZ)"
