#!/bin/bash
# Load test of the staging site (stage 1's exit check). Run it ON the Oracle server, never from a PC:
#   sudo ./run-on-server.sh            run the test, print a summary, exit 0 on pass / 1 on fail / 2 when it could not start
#   sudo ./run-on-server.sh --check    only check the setup and parse the k6 script (no load is sent)
#   sudo ./run-on-server.sh --sample-only [N]   run only the server sampler for N seconds (default 8), print its lines; no load
# It starts one short-lived k6 container (grafana/k6) on the compose network, limited to K6_CPUS processors and K6_MEMORY of
# memory, and aims it at the app-staging container's address on that network (http://app-staging:8080): no Cloudflare, no
# public address. While k6 runs it samples the server every SAMPLE_SECONDS: app-staging's memory and processor, the whole
# server's processor and free memory, and how fast the LIVE site's /healthz answers (a read of one health page). Passing
# needs both k6's thresholds (errors, refused answers, response time) and the server marks below.
# Docs: docs/testing/load-test.md. The pass marks and why: decisions.md, 2026-12-14.
set -euo pipefail
export PATH=/snap/bin:/usr/local/bin:/usr/bin:/bin

# ---- settings (environment variables; the defaults are the ruling's pass marks) ----
COMPOSE_DIR=${COMPOSE_DIR:-/opt/kingshot}
K6_IMAGE=${K6_IMAGE:-grafana/k6:1.0.0}
K6_CPUS=${K6_CPUS:-0.5}                    # the k6 container's processor limit: staging shares 2 processors with the live site
K6_MEMORY=${K6_MEMORY:-768m}
VUS=${VUS:-300}                            # visitors at once
RAMP_UP=${RAMP_UP:-20s}
HOLD=${HOLD:-60s}
RAMP_DOWN=${RAMP_DOWN:-10s}
SAMPLE_SECONDS=${SAMPLE_SECONDS:-3}
ACCOUNTS_FILE=${ACCOUNTS_FILE:-$COMPOSE_DIR/load-accounts.txt}   # "email:password" per line; absent = signed-out only
REQUIRE_SIGNED_IN=${REQUIRE_SIGNED_IN:-1}  # 1: stop when there is no accounts file (behind the sign-in wall a signed-out run reads almost nothing); 0 allows it
PASS_MAX_APP_MEM_PERCENT=${PASS_MAX_APP_MEM_PERCENT:-80}   # app-staging's peak memory, as a share of its container limit
PASS_MAX_HOST_CPU_AVG=${PASS_MAX_HOST_CPU_AVG:-80}         # the whole server's processor, average of the samples, percent
PASS_MAX_HOST_CPU_PEAK=${PASS_MAX_HOST_CPU_PEAK:-95}       # ... and its peak, read as a high percentile of the samples (below)
PASS_HOST_CPU_PEAK_PERCENTILE=${PASS_HOST_CPU_PEAK_PERCENTILE:-90} # which percentile is the peak: one short burst cannot fail a run, a spike that lasts can
PASS_MIN_FREE_MB=${PASS_MIN_FREE_MB:-1024}                 # the server's lowest available memory during the run
PASS_MAX_LIVE_HEALTH_MS=${PASS_MAX_LIVE_HEALTH_MS:-1000}   # the live site's slowest /healthz answer during the run
# k6's own marks (PASS_MAX_ERROR_RATE, PASS_MAX_REFUSED_RATE, PASS_P95_STORED_MS, PASS_P95_ANY_MS, PASS_MIN_SIGNIN_RATE,
# PASS_MIN_LANGUAGE_RATE, PASS_MIN_WALL_RATE,
# ARABIC_PERCENT, SIGNED_IN_PERCENT, SIGNED_OUT_GATED_PERCENT, PER_VISITOR_LIMIT_PER_MIN, THINK_MIN_S, THINK_MAX_S, SPREAD_ADDRESSES) are read by k6/staging.js; set them here
# and they are passed through.

mode=run
case "${1:-}" in
  "") ;;
  --check) mode=check ;;
  --sample-only) mode=sample; sample_for=${2:-8}; [[ "$sample_for" =~ ^[0-9]+$ ]] || { echo "usage: run-on-server.sh --sample-only [seconds]" >&2; exit 2; } ;;
  *) echo "usage: run-on-server.sh [--check | --sample-only [seconds]]" >&2; exit 2 ;;
esac
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
fail_setup() { echo "cannot start: $*" >&2; exit 2; }

command -v docker >/dev/null || fail_setup "docker is not installed here (this runs on the server)"
[ -f "$COMPOSE_DIR/compose.yml" ] || fail_setup "$COMPOSE_DIR/compose.yml not found (set COMPOSE_DIR)"
[ -f "$here/k6/staging.js" ] || fail_setup "$here/k6/staging.js not found"
compose() { docker compose -f "$COMPOSE_DIR/compose.yml" --env-file "$COMPOSE_DIR/.env" "$@"; }

# ---- find the staging container, and only that ----
staging_id=$(compose ps -q app-staging 2>/dev/null || true)
[ -n "$staging_id" ] || fail_setup "the app-staging container is not running (staging profile off?)"
net=$(docker inspect -f '{{range $k,$v := .NetworkSettings.Networks}}{{$k}} {{end}}' "$staging_id" | awk '{print $1}')
staging_ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$staging_id")
[ -n "$net" ] && [ -n "$staging_ip" ] || fail_setup "cannot read app-staging's network"
health=$(curl -s --max-time 5 "http://$staging_ip:8080/healthz" || true)
[[ "$health" == *'"db":"ok"'* ]] || fail_setup "app-staging's /healthz is not ok: ${health:0:200}"
# The sign-in page, not the home page: staging has the site-wide sign-in wall on (like live), so a signed-out GET / is a 302 to
# /signin, and /signin is a page a signed-out visitor can open that is drawn in the shared layout, which carries the strip.
page=$(curl -s --max-time 10 "http://$staging_ip:8080/signin" || true)
[[ "$page" == *'data-staging="true"'* ]] || fail_setup "app-staging's sign-in page does not carry the STAGING strip; refusing to load it"

live_id=$(compose ps -q app 2>/dev/null || true)
live_ip=""
[ -n "$live_id" ] && live_ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$live_id")

mem_limit=$(docker inspect -f '{{.HostConfig.Memory}}' "$staging_id")
if [ "${mem_limit:-0}" -le 0 ]; then mem_limit=$(awk '/MemTotal/ {print $2 * 1024}' /proc/meminfo); fi

work=$(mktemp -d)
sampler_pid=""
cleanup() {
  [ -n "$sampler_pid" ] && kill "$sampler_pid" 2>/dev/null || true
  docker rm -f kingshot-k6-load >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT
chmod 700 "$work"   # private: the accounts copy below holds passwords

accounts_args=()
accounts_note="no accounts: signed out only"
if [ -f "$ACCOUNTS_FILE" ]; then
  install -m 600 "$ACCOUNTS_FILE" "$work/accounts.txt"   # private to this user (k6 runs as the same user); removed with $work; never printed
  accounts_args=(-v "$work/accounts.txt:/accounts.txt:ro" -e ACCOUNTS_FILE=/accounts.txt)
  accounts_note="signed out and signed in ($(grep -cv '^[[:space:]]*\(#\|$\)' "$work/accounts.txt" || true) accounts)"
elif [ "$REQUIRE_SIGNED_IN" = 1 ] && [ "$mode" != sample ]; then
  fail_setup "no accounts file at $ACCOUNTS_FILE and REQUIRE_SIGNED_IN=1"
fi
install -d -m 700 "$work/out"

# Settings k6/staging.js reads, passed through when set.
k6_env=(-e BASE_URL=http://app-staging:8080 -e VUS="$VUS" -e RAMP_UP="$RAMP_UP" -e HOLD="$HOLD" -e RAMP_DOWN="$RAMP_DOWN")
for name in PASS_MAX_ERROR_RATE PASS_MAX_REFUSED_RATE PASS_P95_STORED_MS PASS_P95_ANY_MS PASS_MIN_SIGNIN_RATE PASS_MIN_LANGUAGE_RATE PASS_MIN_WALL_RATE \
  ARABIC_PERCENT SIGNED_IN_PERCENT SIGNED_OUT_GATED_PERCENT PER_VISITOR_LIMIT_PER_MIN THINK_MIN_S THINK_MAX_S SPREAD_ADDRESSES; do
  if [ -n "${!name:-}" ]; then k6_env+=(-e "$name=${!name}"); fi
done
# k6 runs as the user running this script, so the private accounts copy and the results folder need no wider access.
k6_run=(docker run --rm --name kingshot-k6-load --user "$(id -u):$(id -g)" --network "$net" --cpus="$K6_CPUS" --memory="$K6_MEMORY"
  -v "$here/k6:/load:ro" -v "$work/out:/out" "${accounts_args[@]}")

echo "== load test of the staging site: $VUS visitors, ramp $RAMP_UP, hold $HOLD, ramp down $RAMP_DOWN"
echo "== target http://app-staging:8080 on network $net; k6 limited to $K6_CPUS processors, $K6_MEMORY; $accounts_note"

if [ "$mode" = check ]; then
  "${k6_run[@]}" "${k6_env[@]}" "$K6_IMAGE" inspect /load/staging.js >/dev/null
  echo "== check ok: the k6 script parses, app-staging answers and is marked STAGING (read on /signin), nothing was sent but health reads"
  exit 0
fi

# ---- stop early when the server is already short of memory ----
avail_mb=$(awk '/MemAvailable/ {printf "%d", $2 / 1024}' /proc/meminfo)
[ "$mode" = sample ] || [ "$avail_mb" -ge "$PASS_MIN_FREE_MB" ] || fail_setup "only $avail_mb MB of memory available before the run (needs $PASS_MIN_FREE_MB)"

# ---- the sampler: one line per sample: epoch app_cpu% app_mem_mb host_cpu% mem_avail_mb live_health_ms (-1 = no answer) ----
to_mb() { # "412.3MiB" -> 412.3
  awk -v s="$1" 'BEGIN { n = s + 0; u = s; sub(/^[0-9.]+/, "", u);
    if (u ~ /^[Gg]/) n *= 1024; else if (u ~ /^[Kk]/) n /= 1024; else if (u ~ /^[Bb]/) n /= 1048576;
    printf "%.1f", n }'
}
cpu_times() { awk '/^cpu / { idle = $5 + $6; total = 0; for (i = 2; i <= NF; i++) total += $i; print total, idle }' /proc/stat; }
# The sampler runs in a background subshell, so the script's `set -euo pipefail` must not apply inside it: one failed probe
# (a bad awk, a docker hiccup, an empty read) would otherwise kill it before its first line, silently. Every probe is guarded; a
# failed probe writes a line to $work/sampler.err and the sample still gets written with a safe value.
sampler_note() { echo "$(date +%T) $*" >>"$work/sampler.err"; }
sample_loop() {
  set +eu +o pipefail
  local t0 i0 t1 i1 host_cpu stats app_cpu app_mem avail live out code
  read -r t0 i0 < <(cpu_times) || true
  while :; do
    sleep "$SAMPLE_SECONDS"
    read -r t1 i1 < <(cpu_times) || true
    host_cpu=$(awk -v t0="${t0:-0}" -v i0="${i0:-0}" -v t1="${t1:-0}" -v i1="${i1:-0}" 'BEGIN { d = t1 - t0; v = (d > 0) ? 100 * (1 - (i1 - i0) / d) : 0; printf "%.1f", v }') || host_cpu=""
    [ -n "$host_cpu" ] || { sampler_note "host cpu probe failed"; host_cpu=0; }
    t0=${t1:-$t0}; i0=${i1:-$i0}
    stats=$(docker stats --no-stream --format '{{.CPUPerc}} {{.MemUsage}}' "$staging_id" 2>&1) || { sampler_note "docker stats failed: ${stats:0:200}"; stats=""; }
    app_cpu=$(awk '{gsub("%", "", $1); print $1 + 0}' <<<"$stats") || app_cpu=""
    app_mem=$(to_mb "$(awk '{print $2}' <<<"$stats")") || app_mem=""
    avail=$(awk '/MemAvailable/ {printf "%d", $2 / 1024}' /proc/meminfo) || avail=""
    live=-1
    if [ -n "$live_ip" ]; then
      out=$(curl -s -o /dev/null -w '%{http_code} %{time_total}' --max-time 5 "http://$live_ip:8080/healthz" 2>/dev/null) || out=""
      code=${out%% *}
      if [ "$code" = 200 ]; then live=$(awk -v s="${out##* }" 'BEGIN { printf "%d", s * 1000 }') || live=-1; fi
    fi
    echo "$(date +%s) ${app_cpu:-0} ${app_mem:-0} $host_cpu ${avail:-0} $live" >>"$work/samples.txt" || sampler_note "could not write samples.txt"
  done
}
: >"$work/samples.txt"
: >"$work/sampler.err"
sample_loop 2>>"$work/sampler.err" &
sampler_pid=$!

if [ "$mode" = sample ]; then
  echo "== sampler only: $sample_for s, one line per $SAMPLE_SECONDS s: epoch app_cpu% app_mem_mb host_cpu% mem_avail_mb live_health_ms"
  sleep "$sample_for"
  kill "$sampler_pid" 2>/dev/null || true
  wait "$sampler_pid" 2>/dev/null || true
  sampler_pid=""
  cat "$work/samples.txt"
  if [ -s "$work/sampler.err" ]; then echo "-- sampler messages:"; head -5 "$work/sampler.err"; fi
  [ "$(wc -l <"$work/samples.txt")" -ge 1 ] || { echo "FAIL: the sampler wrote nothing" >&2; exit 1; }
  exit 0
fi

# ---- the load ----
set +e
"${k6_run[@]}" "${k6_env[@]}" "$K6_IMAGE" run --summary-export=/out/summary.json /load/staging.js
k6_rc=$?
set -e
kill "$sampler_pid" 2>/dev/null || true
wait "$sampler_pid" 2>/dev/null || true
sampler_pid=""

# ---- the server marks ----
result=0
verdict() { # name, value, limit text, ok(0/1)
  if [ "$4" = 1 ]; then echo "  PASS  $1: $2 ($3)"; else echo "  FAIL  $1: $2 ($3)"; result=1; fi
}
echo
echo "== server marks (during the run)"
n=$(wc -l <"$work/samples.txt")
if [ "$n" -lt 3 ]; then
  echo "  FAIL  samples: only $n taken; the run was too short or the sampler failed"
  if [ -s "$work/sampler.err" ]; then echo "        sampler's first messages:"; head -5 "$work/sampler.err" | sed 's/^/          /'; else echo "        sampler printed no messages"; fi
  result=1
else
  # A failed probe was replaced by a safe value so the sampler kept going; those values are not measurements, so too many of them fail the run.
  probe_fail=$(grep -c 'probe failed\|docker stats failed' "$work/sampler.err" || true)
  if [ "$probe_fail" -gt $((n / 5)) ]; then
    echo "  FAIL  sampler probes: $probe_fail failed over $n samples (more than one in five); the server marks below are not trustworthy"
    head -5 "$work/sampler.err" | sed 's/^/          /'
    result=1
  fi
  read -r app_cpu_max app_mem_max cpu_avg cpu_max avail_min live_max live_bad < <(awk '
    { if ($2 > ac) ac = $2; if ($3 > am) am = $3; cs += $4; if ($4 > cm) cm = $4;
      if (NR == 1 || $5 < av) av = $5; if ($6 < 0) bad++; else if ($6 > lm) lm = $6 }
    END { printf "%.1f %.1f %.1f %.1f %d %d %d\n", ac, am, cs / NR, cm, av, lm, bad }' "$work/samples.txt")
  app_mem_pct=$(awk -v m="$app_mem_max" -v l="$mem_limit" 'BEGIN { printf "%.1f", 100 * m * 1048576 / l }')
  ok() { awk -v v="$1" -v l="$2" 'BEGIN { print (v <= l) ? 1 : 0 }'; }
  verdict "app-staging peak memory" "${app_mem_max} MB = ${app_mem_pct}% of its limit" "at most ${PASS_MAX_APP_MEM_PERCENT}%" "$(ok "$app_mem_pct" "$PASS_MAX_APP_MEM_PERCENT")"
  verdict "server processor, average" "${cpu_avg}%" "at most ${PASS_MAX_HOST_CPU_AVG}%" "$(ok "$cpu_avg" "$PASS_MAX_HOST_CPU_AVG")"
  # Two tiers (owner ruling 2026-12-14): the sustained average, and a peak read as a high percentile of the samples (nearest
  # rank), so a single 3 s burst does not fail a run but a spike that lasts does. The busiest single sample is shown, not marked.
  cpu_peak=$(awk '{ print $4 }' "$work/samples.txt" | sort -g | awk -v q="$PASS_HOST_CPU_PEAK_PERCENTILE" '{ v[NR] = $1 }
    END { r = int((q / 100) * NR + 0.999999); if (r < 1) r = 1; if (r > NR) r = NR; printf "%.1f", v[r] }')
  verdict "server processor, ${PASS_HOST_CPU_PEAK_PERCENTILE}th percentile" "${cpu_peak}%" "at most ${PASS_MAX_HOST_CPU_PEAK}%" "$(ok "$cpu_peak" "$PASS_MAX_HOST_CPU_PEAK")"
  echo "  info  server processor, busiest single sample: ${cpu_max}% (not a mark)"
  verdict "server lowest available memory" "${avail_min} MB" "at least ${PASS_MIN_FREE_MB} MB" "$([ "$avail_min" -ge "$PASS_MIN_FREE_MB" ] && echo 1 || echo 0)"
  if [ -n "$live_ip" ]; then
    verdict "live site /healthz, slowest" "${live_max} ms, ${live_bad} unanswered" "at most ${PASS_MAX_LIVE_HEALTH_MS} ms, none unanswered" "$([ "$live_bad" -eq 0 ] && [ "$live_max" -le "$PASS_MAX_LIVE_HEALTH_MS" ] && echo 1 || echo 0)"
  else
    echo "  skip  live site /healthz: the live container was not found"
  fi
  echo "  info  app-staging peak processor ${app_cpu_max}% of one processor (not a mark); $n samples every ${SAMPLE_SECONDS} s"
fi

echo
if [ "$k6_rc" -eq 0 ]; then
  echo "  PASS  k6 thresholds (errors, refused answers, response time, language${accounts_args:+, sign-in}) all met"
elif [ "$k6_rc" -eq 99 ]; then
  echo "  FAIL  k6 thresholds crossed (see the lines marked with an x above)"; result=1
else
  echo "  FAIL  k6 stopped with code $k6_rc (a script error, or the staging check in setup refused the target)"; result=1
fi
if [ "$result" -eq 0 ]; then echo "== LOAD TEST PASSED"; else echo "== LOAD TEST FAILED"; fi
exit "$result"
