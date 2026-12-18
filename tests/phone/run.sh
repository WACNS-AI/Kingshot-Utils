#!/usr/bin/env bash
# Runs phone-check flows in the phone's browser, once in English and once in Arabic, and writes OUT/results.tsv
# (flow-language, then pass, fail or known-bug). A failing flow does not stop the others, so one run reports every line.
# Android starts Maestro once per flow and language. iOS starts it once per language for all the flows (each start builds
# and launches Maestro's XCTest driver on the simulator, a minute or two every time) and reads each flow's result from
# Maestro's JUnit report; it saves no extra screen hierarchies (Maestro's own debug output keeps one for a failing step).
# Usage: run.sh android|ios OUT FLOW...   (FLOW is a file name in tests/phone/flows without .yaml)
# Needs BASE (the site's address as the phone sees it) and, on iOS, SIM_UDID. A flow listed in tests/phone/known-bugs.tsv
# for this platform and language is reported as known-bug when it fails (the site is wrong there, not the check), and as a
# warning when it starts to pass.
set -uo pipefail
platform=$1 out=$2
shift 2
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out"
: > "$out/results.tsv"
case "$platform" in
  android) app=com.android.chrome; device=() ;;
  ios) app=com.apple.mobilesafari; device=(--device "$SIM_UDID") ;;
  *) echo "unknown platform $platform"; exit 2 ;;
esac

# The seeded host's facts (start-site.sh): the owner password of the test site, for the owner checks.
ready="${RUNNER_TEMP:-/tmp}/phone-host/ready.env"
owner_password=$(sed -n 's/^OWNER_PASSWORD=//p' "$ready" 2>/dev/null)

known() { # flow lang -> the note, if the flow is a known site bug on this platform and language
  awk -F'\t' -v f="$1" -v l="$2" -v p="$platform" '$1 == f && ($2 == l || $2 == "*") && ($3 == p || $3 == "*") { print $4; exit }' \
    "$here/known-bugs.tsv" 2>/dev/null
}

hierarchy() { maestro "${device[@]}" hierarchy > "$1" 2>&1 || true; }

record() { # name result seconds
  local note
  note=$(known "${1%-*}" "${1##*-}")
  if [ "$2" = pass ]; then
    [ -n "$note" ] && echo "::warning::$1 passes on $platform but is listed in known-bugs.tsv: remove it ($note)"
  elif [ -n "$note" ]; then set -- "$1" known-bug "$3"
  else set -- "$1" fail "$3"; fi
  printf '%s\t%s\t%s\t%s\n' "$1" "$2" "$3" "${note:-}" >> "$out/results.tsv"
  echo "$1: $2 ($3 s)"
}

if [ "$platform" = ios ]; then
  for lang in en ar; do
    # When Maestro loses its driver on the simulator, the flow it was in and every flow after it fail at once: those run
    # again in a new session (which starts a new driver), up to twice.
    pending=("$@")
    for attempt in 1 2 3; do
      dir="$out/all-$lang-$attempt"
      mkdir -p "$dir"
      files=()
      for flow in "${pending[@]}"; do files+=("$here/flows/$flow.yaml"); done
      curl -fsS "$HOST_URL/__phone/reset" > /dev/null || echo "::warning::could not reset the site's settings before the $lang checks"
      start=$(date +%s)
      maestro "${device[@]}" test --format junit --output "$dir/report.xml" --test-output-dir "$dir" \
        -e APP_ID="$app" -e BASE="$BASE" -e HOST="$HOST_URL" -e LANG="$lang" -e PLATFORM="$platform" -e OWNER_PASSWORD="$owner_password" \
        "${files[@]}" > "$dir/maestro.log" 2>&1
      echo "The $lang checks (session $attempt) took $(( $(date +%s) - start )) s"
      sed "s/^/  [$lang] /" "$dir/maestro.log"
      lost=()
      for flow in "${pending[@]}"; do
        # The report names a flow by its name: line; a flow it does not name did not run, which is a failure.
        title=$(sed -n 's/^name: //p' "$here/flows/$flow.yaml" | head -n 1)
        read -r result secs < <(python3 "$here/junit-result.py" "$dir/report.xml" "$title" "$flow")
        if [ "$result" = lost ] && [ "$attempt" -lt 3 ]; then lost+=("$flow"); continue; fi
        [ "$result" = lost ] && result=fail
        record "$flow-$lang" "$result" "$secs"
      done
      [ ${#lost[@]} -eq 0 ] && break
      echo "::warning::Maestro lost the simulator during the $lang checks; running again: ${lost[*]}"
      pending=("${lost[@]}")
    done
  done
  exit 0
fi

for flow in "$@"; do
  for lang in en ar; do
    name="$flow-$lang"
    dir="$out/$name"
    mkdir -p "$dir"
    # Every check starts from the settings as seeded, whatever the previous one changed.
    curl -fsS "$HOST_URL/__phone/reset" > /dev/null || echo "::warning::could not reset the site's settings before $name"
    start=$(date +%s)
    if maestro "${device[@]}" test --test-output-dir "$dir" \
        -e APP_ID="$app" -e BASE="$BASE" -e HOST="$HOST_URL" -e LANG="$lang" -e PLATFORM="$platform" -e OWNER_PASSWORD="$owner_password" \
        "$here/flows/$flow.yaml" > "$dir/maestro.log" 2>&1; then
      result=pass
      note=$(known "$flow" "$lang")
      [ -n "$note" ] && echo "::warning::$name passes on $platform but is listed in known-bugs.tsv: remove it ($note)"
    else
      note=$(known "$flow" "$lang")
      if [ -n "$note" ]; then result=known-bug; else result=fail; fi
      grep -E "COMPLETED|FAILED|Assertion is false|Element not found|Error" "$dir/maestro.log" | tail -n 15 | sed "s/^/  [$name] /"
      hierarchy "$dir/hierarchy-at-failure.json"
      if [ "$platform" = android ]; then adb logcat -d -t 300 > "$dir/logcat.txt" 2>&1 || true; fi
    fi
    if [ -n "${PHONE_HIERARCHY:-}" ]; then hierarchy "$dir/hierarchy-at-end.json"; fi
    printf '%s\t%s\t%s\t%s\n' "$name" "$result" "$(( $(date +%s) - start ))" "${note:-}" >> "$out/results.tsv"
    echo "$name: $result ($(( $(date +%s) - start )) s)"
  done
done
