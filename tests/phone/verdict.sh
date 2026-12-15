#!/usr/bin/env bash
# Fails the job when a check failed that is not a known site bug, or when no check ran at all.
# Usage: verdict.sh RESULTS_DIR (with results.tsv from run.sh)
set -uo pipefail
file="$1/results.tsv"
[ -s "$file" ] || { echo "::error::no phone check ran (no $file)"; exit 1; }
status=0
while IFS=$'\t' read -r name result _ note; do
  case "$result" in
    pass) ;;
    known-bug) echo "::warning::$name: known site bug: $note" ;;
    *) echo "::error::$name failed"; status=1 ;;
  esac
done < "$file"
exit $status
