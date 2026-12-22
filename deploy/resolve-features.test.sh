#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Tests for deploy/resolve-features.sh. Each run starts from an empty environment (env -i).
# Usage: bash deploy/resolve-features.test.sh
set -uo pipefail

SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(mktemp -d)"
trap 'rm -rf "$ROOT"' EXIT
failures=0

# Every secret carries the marker SENTINEL so a single grep proves that none is ever printed.
FULL=(
  NX_STORAGE_TICKET_SECRET=SENTINEL-ticket NX_SIDECAR_PUBLIC_URL=https://files.example.invalid
  NX_S3_ENDPOINT=https://s3.example.invalid NX_S3_BUCKET=bucket
  NX_S3_ACCESS_KEY=SENTINEL-access NX_S3_SECRET_KEY=SENTINEL-s3
  NX_SELF_HOST_STORAGE=true NX_OMNICHANNEL_CONNECTORS=zalo,messenger
  NX_OMNI_SECRET_KEY=SENTINEL-omni NX_PAGE_TOKEN_KEY=SENTINEL-page
  FACEBOOK_APP_SECRET=SENTINEL-app FACEBOOK_APP_SECRET_PREVIOUS=SENTINEL-previous FACEBOOK_VERIFY_TOKEN=SENTINEL-verify
  FCM_PROJECT_ID=project FCM_SERVICE_ACCOUNT_JSON_B64=SENTINEL-fcm
  APNS_AUTH_KEY_P8_B64=SENTINEL-apns APNS_KEY_ID=kid APNS_TEAM_ID=team APNS_BUNDLE_ID=bundle
  WNS_CLIENT_ID=client WNS_CLIENT_SECRET=SENTINEL-wns
  CLOUDFLARE_TUNNEL_TOKEN=SENTINEL-tunnel
)

pass() { echo "ok $1"; }
fail() { echo "FAIL $1${2:+: $2}"; failures=$((failures + 1)); }

# run [NAME ...]: runs the script with the FULL set minus the named variables, plus any NAME=VALUE argument.
run() {
  local -a vars=() extra=()
  local entry arg drop
  for arg in "$@"; do [[ $arg == *=* ]] && extra+=("$arg"); done
  for entry in "${FULL[@]}"; do
    drop=0
    for arg in "$@"; do [ "${entry%%=*}" = "$arg" ] && drop=1; done
    [ "$drop" = 1 ] || vars+=("$entry")
  done
  RC=0
  env -i PATH="$PATH" "${vars[@]}" ${extra[@]+"${extra[@]}"} sh "$SRC/resolve-features.sh" >"$ROOT/out" 2>"$ROOT/err" || RC=$?
  cat "$ROOT/out" "$ROOT/err" >>"$ROOT/all"
}

# expect <case> <expected stdout lines joined by space> <expected stderr line count>
expect() {
  local name="$1" out="$2" warnings="$3" actual
  [ "$RC" = 0 ] || { fail "$name" "exit $RC"; return 1; }
  actual="$(tr '\n' ' ' <"$ROOT/out")"
  [ "${actual% }" = "$out" ] || { fail "$name" "stdout '${actual% }'"; return 1; }
  [ "$(wc -l <"$ROOT/err")" -eq "$warnings" ] || { fail "$name" "stderr: $(cat "$ROOT/err")"; return 1; }
}

warned() { grep -qE -- "^::warning::$2\$" "$ROOT/err" || { fail "$1" "no warning '$2'"; return 1; }; }

FILES="NX_STORAGE_TICKET_SECRET= NX_SIDECAR_PUBLIC_URL= NX_S3_ENDPOINT= NX_S3_BUCKET= NX_S3_ACCESS_KEY= NX_S3_SECRET_KEY= NX_SELF_HOST_STORAGE="
HOOK="FACEBOOK_APP_SECRET= FACEBOOK_APP_SECRET_PREVIOUS= FACEBOOK_VERIFY_TOKEN="

case_everything_set_gives_no_output() {
  local n=everything_set; run
  expect $n "" 0 && pass $n
}

case_optional_previous_secret_is_not_required() {
  local n=previous_secret_optional; run FACEBOOK_APP_SECRET_PREVIOUS
  expect $n "" 0 && pass $n
}

case_files_incomplete() {
  local key
  for key in NX_STORAGE_TICKET_SECRET NX_SIDECAR_PUBLIC_URL NX_S3_ENDPOINT NX_S3_BUCKET NX_S3_ACCESS_KEY NX_S3_SECRET_KEY; do
    run "$key"
    expect "files_without_$key" "$FILES" 1 && warned "files_without_$key" "file storage is off; missing: $key" && pass "files_without_$key"
  done
}

case_whitespace_value_counts_as_missing() {
  local n=whitespace_value; run NX_S3_BUCKET "NX_S3_BUCKET=  "
  expect $n "$FILES" 1 && pass $n
}

case_zalo_without_key() {
  local n=zalo_without_key; run NX_OMNI_SECRET_KEY
  expect $n "NX_OMNICHANNEL_CONNECTORS=messenger" 1 && warned $n "Zalo connector is off; missing: NX_OMNI_SECRET_KEY" && pass $n
}

case_messenger_without_key() {
  local n=messenger_without_key; run NX_PAGE_TOKEN_KEY
  expect $n "NX_OMNICHANNEL_CONNECTORS=zalo" 1 && warned $n "Messenger connector is off; missing: NX_PAGE_TOKEN_KEY" && pass $n
}

case_both_connectors_without_keys() {
  local n=both_without_keys; run NX_OMNI_SECRET_KEY NX_PAGE_TOKEN_KEY "NX_OMNICHANNEL_CONNECTORS= zalo , messenger"
  expect $n "NX_OMNICHANNEL_CONNECTORS=" 2 && pass $n
}

case_unselected_connector_needs_no_key() {
  local n=unselected_connector; run NX_PAGE_TOKEN_KEY NX_OMNICHANNEL_CONNECTORS NX_OMNICHANNEL_CONNECTORS=zalo
  expect $n "" 0 && pass $n
}

case_webhook_incomplete() {
  local key
  for key in FACEBOOK_APP_SECRET FACEBOOK_VERIFY_TOKEN; do
    run "$key"
    expect "webhook_without_$key" "$HOOK" 1 && warned "webhook_without_$key" "Messenger webhook is off; missing: $key" && pass "webhook_without_$key"
  done
}

case_fcm_incomplete() {
  local n=fcm_incomplete; run FCM_PROJECT_ID
  expect $n "FCM_PROJECT_ID= FCM_SERVICE_ACCOUNT_JSON_B64=" 1 && warned $n "FCM push is off; missing: FCM_PROJECT_ID" && pass $n
}

case_apns_incomplete() {
  local n=apns_incomplete; run APNS_TEAM_ID
  expect $n "APNS_AUTH_KEY_P8_B64= APNS_KEY_ID= APNS_TEAM_ID= APNS_BUNDLE_ID=" 1 && warned $n "APNs push is off; missing: APNS_TEAM_ID" && pass $n
}

case_wns_incomplete() {
  local n=wns_incomplete; run WNS_CLIENT_SECRET
  expect $n "WNS_CLIENT_ID= WNS_CLIENT_SECRET=" 1 && warned $n "WNS push is off; missing: WNS_CLIENT_SECRET" && pass $n
}

case_unset_provider_is_silent_when_another_is_complete() {
  local n=unset_provider_silent; run WNS_CLIENT_ID WNS_CLIENT_SECRET
  expect $n "" 0 && pass $n
}

case_no_provider_at_all() {
  local n=push_off
  run FCM_PROJECT_ID FCM_SERVICE_ACCOUNT_JSON_B64 APNS_AUTH_KEY_P8_B64 APNS_KEY_ID APNS_TEAM_ID APNS_BUNDLE_ID WNS_CLIENT_ID WNS_CLIENT_SECRET
  expect $n "" 1 && warned $n "push is off; no provider \(FCM, APNs, WNS\) is fully configured" && pass $n
}

case_tunnel_without_token() {
  local n=tunnel_without_token; run CLOUDFLARE_TUNNEL_TOKEN
  expect $n "" 1 && warned $n "tunnel is off; the server is not reachable from outside; missing: CLOUDFLARE_TUNNEL_TOKEN" && pass $n
}

case_nothing_set() {
  local n=nothing_set
  RC=0
  env -i PATH="$PATH" sh "$SRC/resolve-features.sh" >"$ROOT/out" 2>"$ROOT/err" || RC=$?
  expect $n "$FILES $HOOK" 4 && pass $n
}

for fn in $(compgen -A function | grep '^case_'); do "$fn"; done

if grep -q SENTINEL "$ROOT/all"; then fail no_secret_in_output "a secret value was printed"; else pass no_secret_in_output; fi

if [ "$failures" -ne 0 ]; then
  echo "$failures case(s) failed" >&2
  exit 1
fi
echo "all feature resolution cases passed"
