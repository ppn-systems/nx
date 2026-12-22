#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Smoke test: starts postgres, migrate-init and host from deploy/docker-compose.yml with test values, then recreates
# the host. Needs Docker with compose, so run.sh does not include it. Usage: bash tests/deploy/host-smoke.sh
# NX_SMOKE_IMAGE names an already built Host image; without it the image is built from deploy/docker/host.Dockerfile.
set -euo pipefail

# shellcheck source=smoke-lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/smoke-lib.sh"

port=57300
settle_seconds=15
smoke_log_services=(migrate-init host)
smoke_init smoke
image="ghcr.io/ppn-systems/nx-host:$tag"
echo "NX_WS_PORT=$port" >> "$work/env"

# Connects to the Host port from another container on the stack's network: no service publishes a port.
accepts_connection() { compose exec -T postgres nc -z -w 2 host "$port" > /dev/null 2>&1; }

# Waits for the port, then requires the Host to stay up for a while: it opens the port before its start is complete.
assert_serving() {
  local waited=0
  until accepts_connection; do
    assert_stable host "$1"
    [ "$waited" -lt 90 ] || fail "$1: port $port accepted no connection within 90 s"
    sleep 1
    waited=$((waited + 1))
  done
  sleep "$settle_seconds"
  assert_stable host "$1"
  accepts_connection || fail "$1: port $port stopped accepting connections"
}

# The public key the running container logged at start. It is public: clients pin it.
server_key() {
  compose logs --no-color host | sed -n 's/.*ServerPublicKeyHex=\([0-9a-f]\{64\}\).*/\1/p' | tail -n 1
}

# Every service on the Host image must be one this script starts and checks, in any profile.
# A new one needs its own assertion below before it is added to this list.
covered="host migrate-init "
found="$(compose --profile '*' config | services_with_image '^ghcr[.]io/ppn-systems/nx-host([:@]|$)')" \
  || fail "compose could not render the configuration"
[ "$found" = "$covered" ] || fail "services on the Host image are '$found', this script covers '$covered'"

if [ -n "${NX_SMOKE_IMAGE:-}" ]; then
  docker tag "$NX_SMOKE_IMAGE" "$image"
else
  docker build -f "$smoke_root/deploy/docker/host.Dockerfile" -t "$image" "$smoke_root"
fi

# `up` itself fails when migrate-init does not exit 0.
compose up -d host || fail "compose up did not start the stack"
assert_serving "first start"
key_before="$(server_key)"
[ -n "$key_before" ] || fail "first start: the Host logged no public key"
echo "ok host_starts_on_clean_volumes"

compose up -d --no-deps --force-recreate host || fail "compose could not recreate the host"
assert_serving "after recreate"
key_after="$(server_key)"
[ "$key_after" = "$key_before" ] || fail "public key changed across a recreate: '$key_before' then '$key_after'"
echo "ok host_keeps_its_key_across_a_recreate ($key_after)"
