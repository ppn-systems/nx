# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Shared parts of the compose smoke tests (host-smoke.sh, satellite-smoke.sh): a throwaway stack from
# deploy/docker-compose.yml with test values, under its own project name, removed on exit. Sourced, never run.

smoke_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"

# smoke_init <name>: sets project, tag and work, writes $work/env and $work/override.yml and removes it all on exit.
# A caller may append to both files, and adds every image it tags to smoke_images.
smoke_init() {
  # A project name of its own: the containers, the network and every volume belong to this run only.
  project="nx-$1-$$"
  tag="$1-$$"
  work="$(mktemp -d)"
  smoke_images=("ghcr.io/ppn-systems/nx-host:$tag")
  trap smoke_cleanup EXIT

  cat > "$work/env" <<ENV
NX_IMAGE_TAG=$tag
POSTGRES_PASSWORD=smoke-owner-password
NX_DB_RUNTIME_PASSWORD=smoke-runtime-password
CLOUDFLARE_TUNNEL_TOKEN=unused
NX_S3_ACCESS_KEY=unused
NX_S3_SECRET_KEY=unused
NX_S3_BUCKET=unused
ENV

  # No fixed subnet, which would collide with a real stack on the same machine.
  cat > "$work/override.yml" <<'YML'
networks:
  default:
    ipam: !reset {}
YML
}

# A clean environment: a variable exported in the caller's shell must not override the test values.
compose() {
  env -i PATH="$PATH" HOME="${HOME:-/root}" ${DOCKER_HOST:+DOCKER_HOST="$DOCKER_HOST"} \
    ${DOCKER_CONFIG:+DOCKER_CONFIG="$DOCKER_CONFIG"} ${DOCKER_CONTEXT:+DOCKER_CONTEXT="$DOCKER_CONTEXT"} \
    ${DOCKER_TLS_VERIFY:+DOCKER_TLS_VERIFY="$DOCKER_TLS_VERIFY"} \
    ${DOCKER_CERT_PATH:+DOCKER_CERT_PATH="$DOCKER_CERT_PATH"} \
    docker compose -p "$project" --env-file "$work/env" \
    -f "$smoke_root/deploy/docker-compose.yml" -f "$work/override.yml" \
    ${smoke_postgres17:+-f "$smoke_root/deploy/docker-compose.postgres17.yml"} "$@"
}

smoke_cleanup() {
  # Every profile: `down` leaves the containers of a profile that is not enabled.
  compose --profile '*' down --volumes --remove-orphans > /dev/null 2>&1 || echo "warning: could not remove project $project" >&2
  docker image rm "${smoke_images[@]}" > /dev/null 2>&1 || true
  rm -rf "$work"
}

# A tail shows the last start of a container. What made Docker restart it was written by an earlier one.
smoke_restarted_logs() {
  local cid count
  for cid in $(compose --profile '*' ps -a -q); do
    count="$(docker inspect --format '{{.RestartCount}}' "$cid")" || continue
    [ "$count" != 0 ] || continue
    echo "--- $(docker inspect --format '{{.Name}}' "$cid") restarts=$count, the first 200 lines of its log: ---"
    docker logs "$cid" 2>&1 | head -n 200 | cut -c1-2000 || true
  done
}

# The caller sets smoke_log_services to the services whose logs explain a failure.
fail() {
  echo "FAIL $*" >&2
  compose --profile '*' ps -a >&2 || true
  compose --profile '*' logs --no-color --tail 80 "${smoke_log_services[@]}" >&2 || true
  smoke_restarted_logs >&2 || true
  exit 1
}

# assert_stable <service> <when>: fails unless its container runs and Docker never restarted it.
assert_stable() {
  local id state
  id="$(compose ps -a -q "$1")"
  [ -n "$id" ] || fail "$2: there is no $1 container"
  state="$(docker inspect --format '{{.State.Status}} restarts={{.RestartCount}}' "$id")"
  [ "$state" = "running restarts=0" ] || fail "$2: $1 is '$state', expected 'running restarts=0'"
}

# services_with_image <include> [exclude]: reads `docker compose config` and prints, sorted and each followed by a space,
# the services whose image reference matches the first extended regular expression and not the second.
services_with_image() {
  INCLUDE="$1" EXCLUDE="${2:-}" awk '
    /^[^ ]/ { in_services = ($0 == "services:") }
    in_services && /^  [^ ]/ { name = $1; sub(/:$/, "", name) }
    in_services && /^    image: / && $2 ~ ENVIRON["INCLUDE"] && (ENVIRON["EXCLUDE"] == "" || $2 !~ ENVIRON["EXCLUDE"]) { print name }' |
    LC_ALL=C sort | tr '\n' ' '
}
