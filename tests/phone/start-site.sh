#!/usr/bin/env bash
# Starts the seeded test site for the phone checks in the background (Kingshot-Utils.Journeys/PhoneChecks/PhoneChecksHost.cs)
# and waits until it serves. It keeps serving until $RUNNER_TEMP/phone-host/stop exists (or an hour passes).
# Needs MySQL on 127.0.0.1:3306 and ConnectionStrings__TestServer; the Journeys project built in Release.
set -euo pipefail
dir="$RUNNER_TEMP/phone-host"
mkdir -p "$dir"
rm -f "$dir/ready.env" "$dir/stop"

for _ in $(seq 360); do
  if (exec 3<>/dev/tcp/127.0.0.1/3306) 2> /dev/null; then echo "MySQL is up"; break; fi
  sleep 0.5
done
(exec 3<>/dev/tcp/127.0.0.1/3306) 2> /dev/null || { echo "::error::MySQL did not start within 3 minutes"; exit 1; }

PHONE_CHECKS_HOST="$dir" PHONE_CHECKS_MINUTES=100 nohup dotnet test \
  Kingshot-Utils.Journeys/bin/Release/net10.0/Kingshot-Utils.Journeys.dll \
  --filter "FullyQualifiedName~PhoneChecks.PhoneChecksHost" --logger "console;verbosity=detailed" \
  > "$dir/site.log" 2>&1 &
pid=$!
for _ in $(seq 300); do
  [ -f "$dir/ready.env" ] && break
  kill -0 "$pid" 2> /dev/null || { tail -n 80 "$dir/site.log"; echo "::error::the site stopped before it served"; exit 1; }
  sleep 1
done
[ -f "$dir/ready.env" ] || { tail -n 80 "$dir/site.log"; echo "::error::the site did not serve within 5 minutes"; exit 1; }
grep -v "^OWNER_PASSWORD=" "$dir/ready.env"
code=$(curl -s -o /dev/null -w '%{http_code}' "$HOST_URL/")
echo "GET / answered $code"
[ "$code" = 200 ] || { tail -n 80 "$dir/site.log"; echo "::error::the site's home page answered $code"; exit 1; }
