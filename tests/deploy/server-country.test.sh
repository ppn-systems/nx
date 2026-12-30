#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Tests for deploy/resolve-server-country.sh. getent and curl are stubs: no network. Each run starts from an empty
# environment (env -i). Addresses are documentation addresses (RFC 5737, RFC 3849).
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/../../deploy/resolve-server-country.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/bin"
failures=0
host="server.example.invalid"
address="203.0.113.7"

cat >"$work/bin/getent" <<'STUB'
#!/usr/bin/env bash
printf 'getent %s\n' "$*" >>"$STUB_DIR/calls"
[ -s "$STUB_DIR/addresses" ] || exit 2
while read -r a; do printf '%s STREAM %s\n' "$a" "$2"; done <"$STUB_DIR/addresses"
STUB
cat >"$work/bin/curl" <<'STUB'
#!/usr/bin/env bash
printf 'curl %s\n' "$*" >>"$STUB_DIR/calls"
# curl names the address in its errors, so the script has to keep them to itself.
echo "curl: (28) Operation timed out: ${*: -1}" >&2
[ "$(cat "$STUB_DIR/curl-exit")" = 0 ] || exit "$(cat "$STUB_DIR/curl-exit")"
cat "$STUB_DIR/answer"
STUB
chmod +x "$work/bin/getent" "$work/bin/curl"

# prepare <answer> [curl exit status] [address ...]
prepare() {
  printf '%s' "$1" >"$work/answer"
  printf '%s' "${2:-0}" >"$work/curl-exit"
  : >"$work/calls"
  if [ "$#" -gt 2 ]; then shift 2; printf '%s\n' "$@" >"$work/addresses"; else printf '%s\n' "$address" >"$work/addresses"; fi
}

# run [NAME=VALUE ...]
run() {
  RC=0
  env -i PATH="$work/bin:$PATH" STUB_DIR="$work" DEPLOY_HOST="$host" "$@" sh "$script" >"$work/out" 2>"$work/err" || RC=$?
  cat "$work/out" "$work/err" >>"$work/all"
}

# expect <case> <stdout> <warning lines>
expect() {
  local out warnings
  out="$(cat "$work/out")"
  warnings="$(grep -c '^::warning::' "$work/err" || true)"
  if [ "$RC" = 0 ] && [ "$out" = "$2" ] && [ "$warnings" = "$3" ] && [ "$(wc -l <"$work/err")" = "$3" ]; then
    echo "ok $1"
  else
    echo "FAIL $1: exit $RC, stdout '$out', $warnings warnings"
    failures=$((failures + 1))
  fi
}

# check <case> <command ...>
check() {
  local name="$1"
  shift
  if "$@"; then echo "ok $name"; else echo "FAIL $name"; failures=$((failures + 1)); fi
}
asked() { grep -q '^curl ' "$work/calls"; }
silent() { [ ! -s "$work/calls" ]; }

prepare '{"country":"US"}'
run
expect "a country is found" US 0
check "only the address is sent to the registry service" grep -q "https://rdap.org/ip/$address\$" "$work/calls"
check "the host is not sent" sh -c '! grep "^curl " "$1" | grep -q "$2"' _ "$work/calls" "$host"
check "the request has a time limit" grep -q -- '--max-time ' "$work/calls"

prepare '{"country":"de"}'
run
expect "a lower case country is printed in upper case" DE 0

for answer in '{"name":"EXAMPLE"}' '{"country":"USA"}' '{"country":"U"}' '{"country":"1A"}' '{"country":"US\nEVIL=1"}' \
  '{"country":["US"]}' '{"country":null}' '{"entities":[{"country":"US"}]}' 'not json' ''; do
  prepare "$answer"
  run
  expect "an answer without two letters gives nothing: ${answer}" "" 1
done

for status in 28 22 7; do
  prepare '{"country":"US"}' "$status"
  run
  expect "curl exit $status gives nothing" "" 1
done

for private in 10.1.2.3 127.0.0.1 169.254.1.1 172.16.0.1 172.31.255.1 192.168.1.1 100.64.0.1 0.0.0.0 224.0.0.1 ::1 fd00::1 fe80::1; do
  prepare '{"country":"US"}' 0 "$private"
  run
  expect "the address $private gives nothing" "" 1
  check "the address $private is not looked up" sh -c '! grep -q "^curl " "$1"' _ "$work/calls"
done

prepare '{"country":"US"}' 0 10.0.0.1 "$address"
run
expect "the public address of a host with several is used" US 0

prepare '{"country":"SG"}' 0 2001:db8::5
run
expect "a public IPv6 address is looked up" SG 0

prepare '{"country":"US"}'
: >"$work/addresses"
run
expect "a host that does not resolve gives nothing" "" 1
check "and nothing is asked" sh -c '! grep -q "^curl " "$1"' _ "$work/calls"

prepare '{"country":"US"}'
run DEPLOY_HOST=
expect "no host gives nothing" "" 1

prepare '{"country":"US"}'
run NX_SERVER_COUNTRY=vn
expect "a value set by hand wins" VN 0
check "a value set by hand means no lookup at all" silent

prepare '{"country":"US"}'
run NX_SERVER_COUNTRY=Vietnam
expect "a malformed value set by hand gives nothing" "" 1
check "a malformed value set by hand still means no lookup" silent

prepare '{"country":"US"}'
run "NX_SERVER_COUNTRY=  "
expect "a blank variable counts as unset" US 0
check "so the registry is asked" asked

check "no output holds the host or the address" sh -c '! grep -qE "server\.example|203\.0\.113|2001:db8|10\.1\.2\.3|192\.168|fd00|fe80" "$1"' _ "$work/all"

if [ "$failures" -ne 0 ]; then
  echo "resolve-server-country tests: $failures failed" >&2
  exit 1
fi
