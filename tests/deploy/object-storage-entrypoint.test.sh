#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs deploy/seaweedfs/entrypoint.sh with a stand-in for weed: the origins of NX_WS_ALLOWED_ORIGINS reach the store in the
# form a browser sends them. POSIX sh, sed and coreutils only.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
fail() { echo "FAIL: $*" >&2; exit 1; }

printf '#!/bin/sh\nfor a in "$@"; do printf "%%s\\n" "$a"; done\n' > "$work/weed"
chmod +x "$work/weed"
sed -e "s|/usr/bin/weed|$work/weed|" -e "s|/tmp/s3.json|$work/s3.json|g" "$here/../../deploy/seaweedfs/entrypoint.sh" > "$work/entrypoint.sh"

# flag <value>: the -s3.allowedOrigins argument weed was started with, or "none".
flag() {
  local args
  args="$(NX_S3_ACCESS_KEY=a NX_S3_SECRET_KEY=b NX_WS_ALLOWED_ORIGINS="$1" sh "$work/entrypoint.sh")" || fail "the entrypoint failed"
  printf '%s\n' "$args" | grep -q '^server$' || fail "weed was not started"
  printf '%s\n' "$args" | grep '^-s3.allowedOrigins' || echo none
}
expect() {
  local got
  got="$(flag "$1")"
  [ "$got" = "$2" ] || fail "$3: expected '$2' got '$got'"
  echo "ok - $3"
}

expect "https://admin.example.com" "-s3.allowedOrigins=https://admin.example.com" "one origin"
expect " https://a.example.com/ ,  https://b.example.com:8443 , http://localhost:5000/" \
  "-s3.allowedOrigins=https://a.example.com,https://b.example.com:8443,http://localhost:5000" "several with spaces and trailing slashes"
expect "HTTPS://Admin.Example.COM" "-s3.allowedOrigins=https://admin.example.com" "upper case"
expect "https://a.example.com:443,http://localhost:80,https://b.example.com:4430" \
  "-s3.allowedOrigins=https://a.example.com,http://localhost,https://b.example.com:4430" "default ports"
expect "https://a.example.com,, ,https://b.example.com," "-s3.allowedOrigins=https://a.example.com,https://b.example.com" "an empty entry between commas"
expect ", ,," "none" "only commas"
expect "" "none" "empty"
