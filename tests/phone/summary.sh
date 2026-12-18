#!/usr/bin/env bash
# Prints a Markdown table of the phone checks: one row per flow and language, one column per platform.
# Usage: summary.sh RESULTS_DIR (holding android/results.tsv and ios/results.tsv, merged from every job).
set -uo pipefail
dir=$1
echo "### Stage 0 phone checks (docs/testing/stage0-checklist.md)"
echo
echo "| Check | Android emulator, Chrome | iOS simulator, Safari |"
echo "|---|---|---|"
cell() { # platform name
  local line result secs note
  line=$(awk -F'\t' -v n="$2" '$1 == n' "$dir/$1/results.tsv" 2>/dev/null | head -n 1)
  [ -z "$line" ] && { echo "–"; return; }
  IFS=$'\t' read -r _ result secs note <<< "$line"
  case "$result" in
    pass) echo "✅ pass (${secs} s)" ;;
    known-bug) echo "❌ known site bug: ${note}" ;;
    *) echo "❌ fail" ;;
  esac
}
names=$(cat "$dir"/*/results.tsv 2>/dev/null | cut -f1 | sort -u)
for n in $names; do
  echo "| $n | $(cell android "$n") | $(cell ios "$n") |"
done
echo
echo "Known site bugs are listed in tests/phone/known-bugs.tsv; lines a phone emulator cannot check are marked \"real phone only\" in docs/testing/stage0-checklist.md."
