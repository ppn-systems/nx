#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Smoke test: starts each satellite from deploy/docker-compose.yml on a database migrated by migrate-init, requires it
# to stay up, then stops it and requires exit code 0. Needs Docker with compose and openssl, so run.sh does not include
# it. Usage: bash tests/deploy/satellite-smoke.sh [service ...]   (default: every satellite)
#            bash tests/deploy/satellite-smoke.sh --list          (the satellites as a JSON array; CI builds its matrix from it)
# NX_SMOKE_IMAGE names an already built Host image and NX_SMOKE_SATELLITE_IMAGE an already built satellite image, where
# {} stands for the service name; without them the images are built from deploy/docker.
set -euo pipefail

# Every satellite of the compose file. Each is the name of its compose service, its Dockerfile and its image (nx-<name>).
# A new one needs the values that bring it to its idle state before it is added here.
satellites=(connector-messenger connector-zalo fcm sidecar)

if [ "${1:-}" = "--list" ]; then
  json="$(printf '"%s",' "${satellites[@]}")"
  echo "[${json%,}]"
  exit 0
fi

# shellcheck source=smoke-lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/smoke-lib.sh"

selected=("$@")
[ "${#selected[@]}" -gt 0 ] || selected=("${satellites[@]}")
for service in "${selected[@]}"; do
  case " ${satellites[*]} " in
    *" $service "*) ;;
    *) echo "FAIL unknown satellite '$service'; this script covers: ${satellites[*]}" >&2; exit 2 ;;
  esac
done

settle_seconds=20
ready_limit_seconds=60
init_settle_seconds=8
# `docker stop` kills after the grace period of 10 s; a service that needs half of it is not stopping well.
stop_grace_seconds=10
stop_limit_ms=5000
smoke_log_services=(migrate-init "${selected[@]}")
smoke_init satellite-smoke

# No route out of the stack's network: whatever the dummy values below make a service try, no provider is reached.
echo "    internal: true" >> "$work/override.yml"

# Credentials generated for this run only. They are well formed, so every provider and endpoint is set up at start.
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$work/fcm.pem" 2> /dev/null
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out "$work/apns.p8" 2> /dev/null
account="$(printf '{"client_email":"smoke@example.invalid","private_key":"%s","token_uri":"https://oauth.invalid/token"}' \
  "$(awk '{ printf "%s\\n", $0 }' "$work/fcm.pem")" | base64 | tr -d '\n')"
cat >> "$work/env" <<ENV
NX_OMNI_SECRET_KEY=$(openssl rand -base64 32)
NX_PAGE_TOKEN_KEY=$(openssl rand -base64 32)
NX_CHANNEL_PROXY_KEY=$(openssl rand -base64 32)
NX_STORAGE_TICKET_SECRET=$(openssl rand -hex 32)
NX_S3_ENDPOINT=http://object-storage.invalid:8333
FACEBOOK_APP_SECRET=smoke-app-secret
FACEBOOK_VERIFY_TOKEN=smoke-verify-token
FCM_PROJECT_ID=smoke-project
FCM_SERVICE_ACCOUNT_JSON_B64=$account
APNS_AUTH_KEY_P8_B64=$(base64 < "$work/apns.p8" | tr -d '\n')
APNS_KEY_ID=SMOKEKEYID
APNS_TEAM_ID=SMOKETEAM0
APNS_BUNDLE_ID=invalid.example.smoke
WNS_CLIENT_ID=smoke-client
WNS_CLIENT_SECRET=smoke-client-secret
ENV

# Every Nx service that does not run the Host image or back up the database must be one this script knows.
found="$(compose --profile '*' config |
  services_with_image '^ghcr[.]io/ppn-systems/nx-' '^ghcr[.]io/ppn-systems/nx-(host|db-backup)([:@]|$)')" \
  || fail "compose could not render the configuration"
[ "$found" = "${satellites[*]} " ] || fail "satellite services are '$found', this script covers '${satellites[*]} '"

host_image="ghcr.io/ppn-systems/nx-host:$tag"
if [ -n "${NX_SMOKE_IMAGE:-}" ]; then
  docker tag "$NX_SMOKE_IMAGE" "$host_image"
else
  docker build -f "$smoke_root/deploy/docker/host.Dockerfile" -t "$host_image" "$smoke_root"
fi

for service in "${selected[@]}"; do
  image="ghcr.io/ppn-systems/nx-$service:$tag"
  smoke_images+=("$image")
  if [ -n "${NX_SMOKE_SATELLITE_IMAGE:-}" ]; then
    docker tag "${NX_SMOKE_SATELLITE_IMAGE//'{}'/$service}" "$image"
  else
    docker build -f "$smoke_root/deploy/docker/$service.Dockerfile" -t "$image" "$smoke_root"
  fi
done

# The Sidecar is ready once it answers /healthz. A worker is ready once its own connection listens for notifications:
# pooled connections of the start-up checks and the sweeps stay open whether it listens or not.
is_ready() {
  if [ "$1" = sidecar ]; then
    # Asked from another container on the stack's network: no service publishes a port.
    [ "$(compose exec -T postgres wget -q -T 5 -O - http://sidecar:8080/healthz 2> /dev/null)" = '"ok"' ]
  else
    local address listening
    address="$(docker inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$(compose ps -a -q "$1")")"
    [ -n "$address" ] || return 1
    listening="$(compose exec -T postgres psql -U nx -d nx -At \
      -c "SELECT count(*) FROM pg_stat_activity WHERE usename = 'nx_runtime' AND client_addr = '$address' AND query LIKE 'LISTEN %'")"
    [ "$listening" -gt 0 ]
  fi
}

not_ready() {
  if [ "$1" = sidecar ]; then echo "GET /healthz does not answer 'ok'"; else echo "no database connection of it listens (LISTEN)"; fi
}

# wait_ready <service> <when>
wait_ready() {
  local deadline=$((SECONDS + ready_limit_seconds))
  until is_ready "$1"; do
    [ "$SECONDS" -lt "$deadline" ] || fail "$2: $1 is not ready after $ready_limit_seconds s: $(not_ready "$1")"
    sleep 1
  done
}

# `up` itself fails when migrate-init does not exit 0.
compose up -d "${selected[@]}" || fail "compose up did not start the stack"
for service in "${selected[@]}"; do wait_ready "$service" "first start"; done
sleep "$settle_seconds"

for service in "${selected[@]}"; do
  assert_stable "$service" "after $settle_seconds s"
  is_ready "$service" || fail "after $settle_seconds s: $service: $(not_ready "$service")"
  logs="$(compose logs --no-color --no-log-prefix "$service")"
  if grep -Eq '^(fail|crit):' <<<"$logs"; then
    fail "$service logged an error while idle"
  fi

  if [ "$service" = sidecar ]; then
    echo "ok sidecar_answers_healthz"
  else
    echo "ok ${service}_listens_for_notifications"
  fi

  if [ "$service" = fcm ]; then
    grep -Eqi 'fcm=True.*apns=True.*wns=True' <<<"$logs" || fail "fcm did not enable every provider"
  fi
  echo "ok ${service}_starts_and_stays_up (restarts=0 after $settle_seconds s)"
done

# stop_cleanly <check name>: `docker stop` on every selected service ends it with exit code 0, well inside the grace period.
stop_cleanly() {
  local service id started elapsed code
  for service in "${selected[@]}"; do
    id="$(compose ps -a -q "$service")"
    started="$(date +%s%3N)"
    docker stop --timeout "$stop_grace_seconds" "$id" > /dev/null
    elapsed=$(($(date +%s%3N) - started))
    code="$(docker inspect --format '{{.State.ExitCode}}' "$id")"
    [ "$code" = 0 ] || fail "$service $1: docker stop ended it with exit code $code after $elapsed ms"
    [ "$elapsed" -lt "$stop_limit_ms" ] || fail "$service $1: docker stop took $elapsed ms, expected under $stop_limit_ms"
    echo "ok ${service}_$1 ($elapsed ms)"
  done
}

# As deployed, each service is process 1 of its container.
stop_cleanly stops_with_exit_code_0

# Process 1 ignores a signal that it does not handle. That hides a SIGTERM handler which lets the runtime go on to end
# the process: it shows behind an init process (`docker run --init`), and wherever the satellite is not process 1.
{
  echo "services:"
  for service in "${selected[@]}"; do printf '  %s:\n    init: true\n' "$service"; done
} >> "$work/override.yml"
compose up -d --no-deps --force-recreate "${selected[@]}" || fail "compose could not recreate the satellites"
sleep "$init_settle_seconds"
for service in "${selected[@]}"; do
  wait_ready "$service" "behind an init process"
  assert_stable "$service" "behind an init process"
done
stop_cleanly stops_with_exit_code_0_behind_an_init_process
