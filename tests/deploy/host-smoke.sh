#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Smoke test: starts postgres, migrate-init and host from deploy/docker-compose.yml with test values, then recreates
# the host. Needs Docker with compose, so run.sh does not include it. Usage: bash tests/deploy/host-smoke.sh
# NX_SMOKE_IMAGE names an already built Host image; without it the image is built from deploy/docker/host.Dockerfile.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
# A project name of its own: the containers, the network and every volume belong to this run only.
project="nx-smoke-$$"
tag="smoke-$$"
image="ghcr.io/ppn-systems/nx-host:$tag"
port=57300
settle_seconds=15
work="$(mktemp -d)"

cat > "$work/env" <<ENV
NX_IMAGE_TAG=$tag
NX_WS_PORT=$port
POSTGRES_PASSWORD=smoke-owner-password
NX_DB_RUNTIME_PASSWORD=smoke-runtime-password
CLOUDFLARE_TUNNEL_TOKEN=unused
NX_S3_ACCESS_KEY=unused
NX_S3_SECRET_KEY=unused
NX_S3_BUCKET=unused
ENV

# The one difference from production: no fixed subnet, which would collide with a real stack on the same machine.
cat > "$work/override.yml" <<'YML'
networks:
  default:
    ipam: !reset {}
YML

# A clean environment: a variable exported in the caller's shell must not override the test values.
compose() {
  env -i PATH="$PATH" HOME="${HOME:-/root}" ${DOCKER_HOST:+DOCKER_HOST="$DOCKER_HOST"} \
    ${DOCKER_CONFIG:+DOCKER_CONFIG="$DOCKER_CONFIG"} ${DOCKER_CONTEXT:+DOCKER_CONTEXT="$DOCKER_CONTEXT"} \
    ${DOCKER_TLS_VERIFY:+DOCKER_TLS_VERIFY="$DOCKER_TLS_VERIFY"} \
    ${DOCKER_CERT_PATH:+DOCKER_CERT_PATH="$DOCKER_CERT_PATH"} \
    docker compose -p "$project" --env-file "$work/env" \
    -f "$root/deploy/docker-compose.yml" -f "$work/override.yml" "$@"
}

cleanup() {
  compose down --volumes --remove-orphans > /dev/null 2>&1 || echo "warning: could not remove project $project" >&2
  docker image rm "$image" > /dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "FAIL $*" >&2
  compose ps -a >&2 || true
  compose logs --no-color --tail 80 migrate-init host >&2 || true
  exit 1
}

# Fails unless the host container runs and Docker never restarted it.
assert_stable() {
  local id state
  id="$(compose ps -a -q host)"
  [ -n "$id" ] || fail "$1: there is no host container"
  state="$(docker inspect --format '{{.State.Status}} restarts={{.RestartCount}}' "$id")"
  [ "$state" = "running restarts=0" ] || fail "$1: host is '$state', expected 'running restarts=0'"
}

# Connects to the Host port from another container on the stack's network: no service publishes a port.
accepts_connection() { compose exec -T postgres nc -z -w 2 host "$port" > /dev/null 2>&1; }

# Waits for the port, then requires the Host to stay up for a while: it opens the port before its start is complete.
assert_serving() {
  local waited=0
  until accepts_connection; do
    assert_stable "$1"
    [ "$waited" -lt 90 ] || fail "$1: port $port accepted no connection within 90 s"
    sleep 1
    waited=$((waited + 1))
  done
  sleep "$settle_seconds"
  assert_stable "$1"
  accepts_connection || fail "$1: port $port stopped accepting connections"
}

# The public key the running container logged at start. It is public: clients pin it.
server_key() {
  compose logs --no-color host | sed -n 's/.*ServerPublicKeyHex=\([0-9a-f]\{64\}\).*/\1/p' | tail -n 1
}

# Every service on the Host image must be one this script starts and checks, in any profile.
# A new one needs its own assertion below before it is added to this list.
covered="host migrate-init "
found="$(compose --profile '*' config | awk '
  /^[^ ]/ { in_services = ($0 == "services:") }
  in_services && /^  [^ ]/ { name = $1; sub(/:$/, "", name) }
  in_services && /^    image: ghcr\.io\/ppn-systems\/nx-host[:@]/ { print name }' | LC_ALL=C sort | tr '\n' ' ')" \
  || fail "compose could not render the configuration"
[ "$found" = "$covered" ] || fail "services on the Host image are '$found', this script covers '$covered'"

if [ -n "${NX_SMOKE_IMAGE:-}" ]; then
  docker tag "$NX_SMOKE_IMAGE" "$image"
else
  docker build -f "$root/deploy/docker/host.Dockerfile" -t "$image" "$root"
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
