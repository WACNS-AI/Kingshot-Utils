#!/usr/bin/env bash
# Finds, and checks, the image that a pull request or merge queue run of .github/workflows/image.yml built and fully tested for one git
# tree, so a push to main (or a merge queue run) with exactly that tree can use it instead of building and testing the
# same code again (the rule is at the top of image.yml).
#
#   tested-image.sh find <tree>
#       Writes reuse=true|false to stdout and, when true, image=<image@digest> run_id= run_url= artifact_id=.
#       Never fails: anything it cannot prove means reuse=false, and the run builds and tests as usual.
#   tested-image.sh verify <tree> <run_id> <artifact_id> <image@digest>
#       Exits 0 only if that run and image still pass every check below; writes a Markdown report to stdout.
#
# A run qualifies only when all of these hold:
#   - it is a pull_request run of .github/workflows/image.yml from a branch of this repository (never a fork), or a
#     merge_group run (GitHub's merge queue, which only ever runs in this repository); REUSE_EVENTS (space-separated,
#     default "pull_request merge_group") narrows that: the merge queue passes "pull_request";
#   - in its latest attempt the test job succeeded and every other job except deploy (always skipped on a pull request
#     and in the merge queue) succeeded, including at least one unit shard and one journeys shard;
#   - its build job uploaded the artifact tested-image-<tree>, whose record names this tree, this repository's image and
#     a digest (the image is used by that digest, so a tag moved later by anyone changes nothing);
#   - that image exists in the registry and carries the label kingshot.tree=<tree> on every platform.
# Needs GH_TOKEN (actions: read), GITHUB_REPOSITORY, and docker logged in to ghcr.io (packages: read).
set -euo pipefail

repo=$GITHUB_REPOSITORY
image_name="ghcr.io/${repo,,}"
workflow_path=.github/workflows/image.yml
events=${REUSE_EVENTS:-pull_request merge_group}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

log() { echo "$*" >&2; }

# check <tree> <run_id> <artifact_id>: on success prints "<image@digest>\t<run url>"; otherwise says why on stderr.
check() {
  local tree=$1 run=$2 art=$3 info path event head_repo url jobs bad record rec_tree rec_image rec_digest ref labels
  info=$(gh api "repos/$repo/actions/runs/$run" --jq '[.path, .event, .head_repository.full_name, .html_url] | @tsv') \
    || { log "run $run: cannot read it"; return 1; }
  IFS=$'\t' read -r path event head_repo url <<< "$info"
  [ "$path" = "$workflow_path" ] || { log "run $run: workflow $path, not $workflow_path"; return 1; }
  case "$event" in pull_request | merge_group) ;; *) log "run $run: a $event run, not a pull request or merge queue run"; return 1 ;; esac
  case " $events " in *" $event "*) ;; *) log "run $run: a $event run; only $events runs count here"; return 1 ;; esac
  [ "$head_repo" = "$repo" ] || { log "run $run: from $head_repo, not this repository"; return 1; }

  jobs=$(gh api "repos/$repo/actions/runs/$run/jobs?filter=latest&per_page=100" --jq '.jobs[] | "\(.name)\t\(.conclusion)"') \
    || { log "run $run: cannot read its jobs"; return 1; }
  [ "$(awk -F'\t' '$1 == "test" && $2 == "success"' <<< "$jobs" | wc -l)" = 1 ] \
    || { log "run $run: its test job did not succeed"; return 1; }
  grep -q '^unit (shard ' <<< "$jobs" || { log "run $run: no unit shards ran"; return 1; }
  grep -q '^journeys (shard ' <<< "$jobs" || { log "run $run: no journeys shards ran"; return 1; }
  bad=$(awk -F'\t' '$1 != "deploy" && $2 != "success" { print $1 " (" $2 ")" }' <<< "$jobs")
  [ -z "$bad" ] || { log "run $run: not every job passed: $(tr '\n' ' ' <<< "$bad")"; return 1; }

  gh api "repos/$repo/actions/artifacts/$art/zip" > "$work/artifact.zip" 2>/dev/null \
    || { log "run $run: cannot download artifact $art"; return 1; }
  record=$(unzip -p "$work/artifact.zip" tested-image.txt 2>/dev/null) || { log "run $run: artifact has no record"; return 1; }
  rec_tree=$(sed -n 's/^tree=//p' <<< "$record")
  rec_image=$(sed -n 's/^image=//p' <<< "$record")
  rec_digest=$(sed -n 's/^digest=//p' <<< "$record")
  [ "$rec_tree" = "$tree" ] || { log "run $run: record is for tree $rec_tree"; return 1; }
  [ "$rec_image" = "$image_name" ] || { log "run $run: record names image $rec_image"; return 1; }
  [[ "$rec_digest" =~ ^sha256:[0-9a-f]{64}$ ]] || { log "run $run: record has no valid digest"; return 1; }
  ref="$rec_image@$rec_digest"

  labels=$(docker buildx imagetools inspect "$ref" --format '{{json .Image}}' 2>/dev/null \
    | jq -r '.. | objects | select(has("config")) | .config.Labels["kingshot.tree"] // "none"' | sort -u) \
    || { log "run $run: $ref is not in the registry"; return 1; }
  [ "$labels" = "$tree" ] || { log "run $run: $ref is labelled for tree(s) $(tr '\n' ' ' <<< "$labels")"; return 1; }

  printf '%s\t%s\n' "$ref" "$url"
}

case "${1:-}" in
  find)
    tree=$2
    [[ "$tree" =~ ^[0-9a-f]{40}$ ]] || { log "not a tree hash: $tree"; echo reuse=false; exit 0; }
    candidates=$(gh api "repos/$repo/actions/artifacts?name=tested-image-$tree&per_page=100" \
      --jq '.artifacts | sort_by(.created_at) | reverse | .[] | select(.expired | not) | "\(.workflow_run.id)\t\(.id)"' \
      2>/dev/null) || { log "cannot list artifacts"; candidates=""; }
    [ -n "$candidates" ] || log "no pull request or merge queue run uploaded tested-image-$tree"
    while IFS=$'\t' read -r run art; do
      [ -n "$run" ] || continue
      if found=$(check "$tree" "$run" "$art"); then
        IFS=$'\t' read -r ref url <<< "$found"
        echo reuse=true
        echo "image=$ref"
        echo "run_id=$run"
        echo "run_url=$url"
        echo "artifact_id=$art"
        exit 0
      fi
    done <<< "$candidates"
    echo reuse=false
    ;;
  verify)
    tree=$2 run=$3 art=$4 want=$5
    found=$(check "$tree" "$run" "$art") || { echo "Reuse check failed for run $run (see the log)."; exit 1; }
    IFS=$'\t' read -r ref url <<< "$found"
    [ "$ref" = "$want" ] || { echo "Run $run now points at $ref, not $want."; exit 1; }
    cat <<EOF
### Tests passed in an earlier run of this exact code

This commit's tree \`$tree\` is identical to the code that run [$run]($url) built and tested, so this run
relies on that run's tests and image instead of building and testing the same code again. Checked just now: that run is a
\`${events// /\` or \`}\` run of \`$workflow_path\` from this repository; its \`test\` job and every unit and journeys shard
(every job except \`deploy\`) succeeded; and its image \`$ref\` is in the registry, labelled with this tree.
EOF
    ;;
  *)
    log "usage: $0 find <tree> | verify <tree> <run_id> <artifact_id> <image@digest>"
    exit 2
    ;;
esac
