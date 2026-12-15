#!/usr/bin/env bash
# Runs phone-check flows in the phone's browser, once in English and once in Arabic, and writes OUT/results.tsv
# (flow-language, then pass, fail or known-bug). A failing flow does not stop the others, so one run reports every line.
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
