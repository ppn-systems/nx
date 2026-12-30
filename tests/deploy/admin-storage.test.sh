#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs the real steps of deploy-admin.yml against a stand-in of the published portal, with and without
# ADMIN_STORAGE_ORIGIN: the CSP, the configuration, the build id and the refusal of bad values. Bash, git, jq and coreutils.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
root="$here/../.."
workflow="$root/.github/workflows/deploy-admin.yml"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail() { echo "FAIL: $*" >&2; exit 1; }

# extract <step name prefix> <file>: the body of one "run: |" step.
extract() {
  awk -v name="      - name: $1" 'index($0, name) == 1 { step = 1; next }
       step && /^        run: \|/ { body = 1; next }
       body && /^      - / { exit }
       body { sub(/^          /, ""); print }' "$workflow" > "$2"
  [ -s "$2" ] || fail "deploy-admin.yml has no '$1' step"
}
extract "Resolve ref" "$work/resolve.sh"
extract "Validate runtime configuration" "$work/validate.sh"
extract "Write runtime configuration" "$work/write.sh"
extract "Validate output" "$work/check.sh"

repo="$work/repo"
mkdir -p "$repo/wasm/Nx.Web"
cp -r "$root/wasm/Nx.Web/wwwroot" "$root/wasm/Nx.Web/deploy" "$repo/wasm/Nx.Web/"
cp "$root/global.json" "$repo/"
git init -q "$repo"
git -C "$repo" add -A
git -C "$repo" -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false commit -qm portal
sha="$(git -C "$repo" rev-parse HEAD)"

export TARGET=staging GITHUB_SHA="$sha" ADMIN_PAGES_PROJECT=portal ADMIN_WEBSOCKET_URL="" ADMIN_SERVER_PUBLIC_KEY=""

# step <script>: as the runner calls it, in the checkout.
step() { (cd "$repo" && bash "$work/$1" 2>&1); }

# publish: what "dotnet publish" leaves, as far as the two later steps read it.
publish() {
  : > "$work/env"
  GITHUB_ENV="$work/env" step resolve.sh > /dev/null
  build_id="$(sed -n 's/^BUILD_ID=//p' "$work/env")"
  export BUILD_ID="$build_id"
  rm -rf "$repo/out"
  mkdir -p "$repo/out"
  cp -r "$repo/wasm/Nx.Web/wwwroot" "$repo/out/wwwroot"
  sed -i "s|name=\"nx-build\" content=\"dev\"|name=\"nx-build\" content=\"$BUILD_ID\"|" "$repo/out/wwwroot/index.html"
  printf '{ "build": "%s" }\n' "$BUILD_ID" > "$repo/out/wwwroot/version.json"
  echo "self.assetsManifest = {};" > "$repo/out/wwwroot/service-worker-assets.js"
  cp "$repo/out/wwwroot/service-worker.published.js" "$repo/out/wwwroot/service-worker.js"
}

connect() { grep -oE 'connect-src [^;]*' "$repo/out/wwwroot/_headers"; }
tracked="$root/wasm/Nx.Web/wwwroot/_headers"

export ADMIN_STORAGE_ORIGIN=""
publish
step validate.sh > /dev/null || fail "an unset origin was refused"
step write.sh > /dev/null
step check.sh > /dev/null || fail "the output without an origin failed its check"
[ "$(connect)" = "connect-src 'self' wss:" ] || fail "unset: connect-src is '$(connect)'"
cmp -s <(sed 's| ws://localhost:\*||' "$tracked") "$repo/out/wwwroot/_headers" || fail "unset: _headers is not today's production file"
[ "$BUILD_ID" = "${sha:0:12}" ] || fail "unset: the build id is not the commit prefix"
[ "$(jq -r .Storage.Origin "$repo/out/wwwroot/appsettings.json")" = "" ] || fail "unset: Storage:Origin is not empty"
echo "ok - without ADMIN_STORAGE_ORIGIN the policy and the build id are unchanged"

export ADMIN_STORAGE_ORIGIN="https://files.example.com"
publish
step validate.sh > /dev/null || fail "a good origin was refused"
step write.sh > /dev/null
step check.sh > /dev/null || fail "the output with an origin failed its check"
[ "$(connect)" = "connect-src 'self' wss: https://files.example.com" ] || fail "set: connect-src is '$(connect)'"
cmp -s <(sed 's| ws://localhost:\*| https://files.example.com|' "$tracked") "$repo/out/wwwroot/_headers" || fail "set: more than one source changed"
[ "$(jq -r .Storage.Origin "$repo/out/wwwroot/appsettings.json")" = "https://files.example.com" ] || fail "set: Storage:Origin is wrong"
first="$BUILD_ID"
[[ "$first" =~ ^${sha:0:12}-[0-9a-f]{8}$ ]] || fail "set: the build id '$first' is not the commit prefix and a hash"
echo "ok - with ADMIN_STORAGE_ORIGIN one source is added and the configuration names it"

# A foreign extra source, in the directive or elsewhere, fails the check.
sed -i "s|wss: https://files.example.com|wss: https://files.example.com https://other.example.com|" "$repo/out/wwwroot/_headers"
if step check.sh > /dev/null; then fail "a foreign extra source passed"; fi
publish
step write.sh > /dev/null
sed -i "s|img-src 'self' data:|img-src 'self' data: https://files.example.com|" "$repo/out/wwwroot/_headers"
if step check.sh > /dev/null; then fail "a change outside connect-src passed"; fi
echo "ok - a policy with a foreign extra source fails the check"

export ADMIN_STORAGE_ORIGIN="https://files.example.com:8443"
publish
step validate.sh > /dev/null || fail "an origin with a port was refused"
[ "$BUILD_ID" != "$first" ] || fail "another origin gave the same build id"
echo "ok - another origin gives another build id"

bad=(
  "http://files.example.com" "https://Files.example.com" "HTTPS://files.example.com" "https://files.example.com/"
  "https://files.example.com/bucket" "https://*.example.com" "https://user@files.example.com" "https://files.example.com:443"
  "https://files.example.com:0443" "https://files.example.com:70000" "'https://files.example.com'" "\"https://files.example.com\""
  "https://files.example.com;" "https://files.example.com; script-src *" " https://files.example.com" "https://files.example.com "
  "https://files.example.com https://other.example.com" $'https://files.example.com\n' $'https://files.example.com\nhttps://other.example.com'
  $'bad\nhttps://files.example.com' "https://fïles.example.com" "files.example.com" "https://files.example.com?x=1"
)
for value in "${bad[@]}"; do
  export ADMIN_STORAGE_ORIGIN="$value"
  if out="$(step validate.sh)"; then fail "accepted: $(printf '%q' "$value")"; fi
  case "$out" in *ADMIN_STORAGE_ORIGIN*) ;; *) fail "the error does not name the variable: $(printf '%q' "$value")" ;; esac
  case "$out" in *example.com*) fail "the value was printed: $(printf '%q' "$value")" ;; esac
done
echo "ok - ${#bad[@]} bad values stop the run without being printed"
