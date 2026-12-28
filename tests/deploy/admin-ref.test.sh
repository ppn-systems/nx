#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs the "Resolve ref" step of deploy-admin.yml in a throwaway repository: a ref from before global.json existed still
# gets the SDK file, and a ref that has one keeps its own. Bash, git and coreutils only.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
workflow="$here/../../.github/workflows/deploy-admin.yml"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

awk '/^      - name: Resolve ref/ { step = 1; next }
     step && /^        run: \|/ { body = 1; next }
     body && /^      - / { exit }
     body { sub(/^          /, ""); print }' "$workflow" > "$work/step.sh"
[ -s "$work/step.sh" ] || { echo "FAIL: deploy-admin.yml has no 'Resolve ref' step" >&2; exit 1; }

repo="$work/repo"
git init -q "$repo"
commit() { git -C "$repo" -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false commit -qm "$1"; }
echo portal > "$repo/portal" && git -C "$repo" add portal && commit old
old="$(git -C "$repo" rev-parse HEAD)"
echo workflow-sdk > "$repo/global.json" && git -C "$repo" add global.json && commit new
new="$(git -C "$repo" rev-parse HEAD)"

# resolve <ref to deploy>: the step as the runner calls it, with the workflow's own commit in GITHUB_SHA.
resolve() {
  git -C "$repo" checkout -qf "$1"
  (cd "$repo" && GITHUB_SHA="$new" GITHUB_ENV="$work/env" TARGET=staging bash "$work/step.sh")
}

resolve "$old"
[ "$(cat "$repo/global.json" 2>/dev/null)" = workflow-sdk ] || { echo "FAIL: an older ref got no global.json" >&2; exit 1; }
echo "ok - a ref without global.json takes the one of the workflow's commit"
rm "$repo/global.json"

echo ref-sdk > "$repo/global.json" && git -C "$repo" add global.json && commit own
own="$(git -C "$repo" rev-parse HEAD)"
resolve "$own"
[ "$(cat "$repo/global.json")" = ref-sdk ] || { echo "FAIL: the ref's own global.json was replaced" >&2; exit 1; }
echo "ok - a ref with a global.json keeps it"
