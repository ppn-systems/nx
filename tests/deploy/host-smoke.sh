#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Smoke test: starts postgres, migrate-init and host from deploy/docker-compose.yml with test values, then recreates
# the host on another port; each running host has its own port reserved. Then the real deploy/remote-deploy.sh deploys a second version: with a migration that waits and fails, and
# then with one that works. Then it brings up the stack with the tunnel profile on the file's own fixed subnet. Needs
# Docker with compose, so run.sh does not include it. Usage: bash tests/deploy/host-smoke.sh
# NX_SMOKE_IMAGE names an already built Host image; without it the image is built from deploy/docker/host.Dockerfile.
set -euo pipefail

# shellcheck source=smoke-lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/smoke-lib.sh"

port=57300
settle_seconds=15
smoke_log_services=(migrate-init host)
smoke_init smoke
image="ghcr.io/ppn-systems/nx-host:$tag"
# The first start sets no NX_WS_PORT, so it runs on the default of the compose file.

# Connects to the Host port from another container on the stack's network: no service publishes a port.
accepts_connection() { compose exec -T postgres nc -z -w 2 host "$port" > /dev/null 2>&1; }

# The kernel must never give the Host's own port to an outgoing connection. The Host image has no shell, so another
# container on its network namespace reads the setting.
assert_port_reserved() {
  local reserved
  reserved="$(docker run --rm --network "container:$(compose ps -q host)" --entrypoint cat postgres:17-alpine \
    /proc/sys/net/ipv4/ip_local_reserved_ports)" || fail "$1: the reserved ports of the host could not be read"
  [ "$reserved" = "$port" ] || fail "$1: the host reserves '$reserved', not its port $port"
}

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
  assert_port_reserved "$1"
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

# Another port from here on: the reservation, the listener and the health gate of the deploy all follow NX_WS_PORT.
port=57311
echo "NX_WS_PORT=$port" >> "$work/env"
compose up -d --no-deps --force-recreate host || fail "compose could not recreate the host"
assert_serving "after recreate"
key_after="$(server_key)"
[ "$key_after" = "$key_before" ] || fail "public key changed across a recreate: '$key_before' then '$key_after'"
echo "ok host_keeps_its_key_across_a_recreate ($key_after)"

# The deploy of a new version with the real remote-deploy.sh. While its migrate-init waits, and after its migration
# failed, the old Host is the same container and still accepts connections.
new_tag="$tag-new"
new_image="ghcr.io/ppn-systems/nx-host:$new_tag"
smoke_images+=("$new_image")
docker tag "$image" "$new_image"

stack="$work/deploy"
mkdir -p "$stack/backup" "$stack/postgres" "$work/bin"
cp "$smoke_root/deploy/remote-deploy.sh" "$smoke_root/deploy/deploy-lib.sh" "$smoke_root/deploy/docker-compose.yml" "$stack/"
cp "$smoke_root/deploy/backup/check-config.sh" "$stack/backup/"
cp "$smoke_root/deploy/postgres/runtime-role.sql" "$stack/postgres/"
# Set but empty: compose wants the variable, and the script then leaves the tunnel off.
sed 's/^CLOUDFLARE_TUNNEL_TOKEN=.*/CLOUDFLARE_TUNNEL_TOKEN=/' "$work/env" > "$stack/.env"
# The sidecar is a stand-in that answers every request with 200: the health gate asks only for /healthz.
cat "$work/override.yml" - > "$work/deploy-override.yml" <<'YML'
services:
  sidecar:
    image: postgres:17-alpine
    entrypoint: ["/bin/sh", "-c"]
    command: ['while true; do printf "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" | nc -l -p 8080 >/dev/null; done']
    init: true
YML
# Docker as the script sees it: there is no registry to sign in to or to pull from, nothing of this machine is pruned,
# and the project has the name of this run.
cat > "$work/bin/docker" <<STUB
#!/usr/bin/env bash
case "\$1" in
  login) cat > /dev/null; exit 0 ;;
  logout) exit 0 ;;
  image) case "\$2" in prune|rm) exit 0 ;; esac ;;
  run) set -- "\${@/#nx_default/${project}_default}" ;;
  compose)
    case " \$* " in *" pull "*) exit 0 ;; esac
    # The script always starts with: compose -f docker-compose.yml
    set -- compose -p "$project" -f docker-compose.yml -f "$work/deploy-override.yml" "\${@:4}" ;;
esac
exec "$(command -v docker)" "\$@"
STUB
chmod +x "$work/bin/docker"

# What a deploy changes besides the image tag.
echo "NX_DB_RUNTIME_PASSWORD=smoke-runtime-password" > "$stack/.env.fragment.extra"
# run_deploy: deploys $new_tag; the output goes to $work/deploy.log.
run_deploy() {
  printf 'NX_IMAGE_TAG=%s\n' "$new_tag" | cat - "$stack/.env.fragment.extra" > "$stack/.env.fragment"
  printf 'GHCR_USER=smoke\nGHCR_TOKEN=smoke\n' > "$stack/.ghcr-login"
  env -i PATH="$work/bin:$PATH" HOME="${HOME:-/root}" ${DOCKER_HOST:+DOCKER_HOST="$DOCKER_HOST"} \
    ${DOCKER_CONFIG:+DOCKER_CONFIG="$DOCKER_CONFIG"} ${DOCKER_CONTEXT:+DOCKER_CONTEXT="$DOCKER_CONTEXT"} \
    ${DOCKER_TLS_VERIFY:+DOCKER_TLS_VERIFY="$DOCKER_TLS_VERIFY"} \
    ${DOCKER_CERT_PATH:+DOCKER_CERT_PATH="$DOCKER_CERT_PATH"} NX_GATE_ROW=2 NX_GATE_INTERVAL=2 \
    bash "$stack/remote-deploy.sh" "$stack" "$new_tag" staging staging > "$work/deploy.log" 2>&1
}
psql_owner() { compose exec -T postgres psql -U nx -d nx -v ON_ERROR_STOP=1 -tAc "$1"; }

old_host="$(compose ps -q host)"
checksum="$(psql_owner "SELECT encode(checksum, 'hex') FROM schema_migrations WHERE version = '0001_baseline.sql'")"
held="SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted"
waiting="SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted"
# hold_runner_lock: a session holds the lock of the migration runner until release_runner_lock.
hold_runner_lock() {
  local waited=0
  psql_owner "SELECT pg_advisory_lock(78880001); SELECT pg_sleep(600)" > /dev/null 2>&1 &
  holder=$!
  until [ "$(psql_owner "$held")" = 1 ]; do
    [ "$waited" -lt 30 ] || fail "the lock of the runner could not be taken"
    sleep 1
    waited=$((waited + 1))
  done
}
release_runner_lock() {
  psql_owner "SELECT pg_terminate_backend(pid) FROM pg_locks WHERE locktype = 'advisory' AND granted" > /dev/null
  wait "$holder" 2> /dev/null || true
}
wait_for_one_waiter() {
  local waited=0
  until [ "$(psql_owner "$waiting")" = 1 ]; do
    [ "$waited" -lt 90 ] || fail "$1"
    sleep 1
    waited=$((waited + 1))
  done
}
# The new migration fails: a recorded checksum differs. It waits first: this session holds the lock of the runner.
psql_owner "UPDATE schema_migrations SET checksum = '\\x00' WHERE version = '0001_baseline.sql'" > /dev/null
hold_runner_lock

run_deploy &
deploy=$!
waited=0
until [ "$(psql_owner "$waiting")" = 1 ]; do
  kill -0 "$deploy" 2> /dev/null || { cat "$work/deploy.log" >&2; fail "the deploy ended before its migration waited"; }
  [ "$waited" -lt 180 ] || { cat "$work/deploy.log" >&2; fail "migrate-init of the new version did not reach the lock"; }
  sleep 1
  waited=$((waited + 1))
done
migration="$(compose ps -a -q migrate-init)"
[ "$(docker inspect --format '{{.Config.Image}} {{.State.Status}}' "$migration")" = "$new_image running" ] \
  || fail "the waiting migration is not that of the new version"
[ "$(compose ps -q host)" = "$old_host" ] || fail "while the migration waits: the old host container was replaced"
assert_stable host "while the migration waits"
accepts_connection || fail "while the migration waits: the old host accepts no connection"
echo "ok old_host_serves_while_the_new_migration_waits"

release_runner_lock
rc=0
wait "$deploy" || rc=$?
[ "$rc" = 1 ] || { cat "$work/deploy.log" >&2; fail "a deploy with a failing migration ended with $rc"; }
grep -q "still up on the old version ($tag)" "$work/deploy.log" \
  || { cat "$work/deploy.log" >&2; fail "the failed deploy does not say that the old version is up"; }
grep -q "Script=0001_baseline.sql" "$work/deploy.log" \
  || { cat "$work/deploy.log" >&2; fail "the failed deploy does not show the log of the migration"; }
[ "$(compose ps -q host)" = "$old_host" ] || fail "after the failed migration: the old host container was replaced"
assert_stable host "after the failed migration"
accepts_connection || fail "after the failed migration: the old host accepts no connection"
grep -q "^NX_IMAGE_TAG='\?$tag'\?$" "$stack/.env" || fail "after the failed migration: .env does not name $tag"
echo "ok failed_migration_leaves_the_old_host_container"

psql_owner "UPDATE schema_migrations SET checksum = '\\x$checksum' WHERE version = '0001_baseline.sql'" > /dev/null

# A deploy with a changed runtime password, over a migrate-init that a lost connection left running: the leftover is
# replaced, a new connection still gets in with the old password while the new migration waits, and with the new one
# after the deploy.
old_password=smoke-runtime-password
new_password=smoke-runtime-password-2
# Over the network, where the server asks for the password; the local socket trusts.
runtime_login() {
  compose exec -T -e PGPASSWORD="$1" postgres psql -h postgres -U nx_runtime -d nx -tAc 'SELECT 1' > /dev/null 2>&1
}
runtime_login "$old_password" || fail "the old runtime password does not work before the deploy"
hold_runner_lock
compose up -d --no-deps --force-recreate migrate-init || fail "compose could not start the leftover migration"
wait_for_one_waiter "the leftover migration did not reach the lock"
leftover="$(compose ps -a -q migrate-init)"

echo "NX_DB_RUNTIME_PASSWORD=$new_password" > "$stack/.env.fragment.extra"
run_deploy &
deploy=$!
waited=0
until migration="$(compose ps -a -q migrate-init)" && [ -n "$migration" ] && [ "$migration" != "$leftover" ] \
  && [ "$(psql_owner "$waiting")" = 1 ]; do
  kill -0 "$deploy" 2> /dev/null || { cat "$work/deploy.log" >&2; fail "the deploy ended before its migration waited"; }
  [ "$waited" -lt 180 ] || { cat "$work/deploy.log" >&2; fail "the leftover migration was not replaced"; }
  sleep 1
  waited=$((waited + 1))
done
runtime_login "$old_password" || fail "while the migration waits: a new connection with the old password fails"
if runtime_login "$new_password"; then fail "while the migration waits: the new password is already set"; fi
echo "ok old_password_works_while_the_new_migration_waits"
release_runner_lock
wait "$deploy" || { cat "$work/deploy.log" >&2; fail "the deploy of the new version failed"; }
[ "$(docker inspect --format '{{.Config.Image}}' "$(compose ps -q host)")" = "$new_image" ] \
  || fail "after the deploy: the host does not run the new version"
runtime_login "$new_password" || fail "after the deploy: the new password does not work"
if runtime_login "$old_password"; then fail "after the deploy: the old password still works"; fi
# The smoke file's own services use the new password from here on.
sed -i "s/^NX_DB_RUNTIME_PASSWORD=.*/NX_DB_RUNTIME_PASSWORD=$new_password/" "$work/env"
echo "ok deploy_replaces_the_host_after_the_migration"
# The line the workflow puts into the summary of its run, read from the real Host's log.
grep -qx "Server public key: $key_after" "$work/deploy.log" || { cat "$work/deploy.log" >&2; fail "the deploy did not print the public key"; }
echo "ok deploy_prints_the_public_key"

# An empty machine: no container, no volume, no earlier version.
compose down --volumes || fail "compose could not remove the stack before the first deploy"
rm -f "$stack/.env.previous"
grep -v '^NX_IMAGE_TAG=' "$stack/.env" > "$stack/.env.tmp"
mv "$stack/.env.tmp" "$stack/.env"
run_deploy || { cat "$work/deploy.log" >&2; fail "the first deploy on an empty machine failed"; }
assert_stable host "first deploy"
accepts_connection || fail "first deploy: the host accepts no connection"
assert_port_reserved "first deploy"
echo "ok first_deploy_on_an_empty_machine"

# The tunnel's pinned address is free when cloudflared starts, on a first deploy and on the next one. This part keeps
# the file's own network definition, so it fails on a machine where 172.30.77.0/24 is already in use. cloudflared and
# the sidecar are stand-ins: an address does not depend on the image. The postgres image is already here.
compose down --volumes || fail "compose could not remove the first stack"
smoke_log_services=(postgres migrate-init host sidecar cloudflared)
# deploy_override <n>: what a new release changes is the host and the sidecar; cloudflared stays as it is.
deploy_override() {
  cat > "$work/override.yml" <<YML
services:
  host:
    environment:
      NX_SMOKE_DEPLOY: "$1"
  sidecar:
    image: postgres:17-alpine
    entrypoint: ["sleep"]
    command: ["3600"]
    init: true
    environment:
      NX_SMOKE_DEPLOY: "$1"
  cloudflared:
    image: postgres:17-alpine
    entrypoint: ["sleep"]
    command: ["3600"]
    init: true
YML
}

address() { docker inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$(compose --profile tunnel ps -a -q "$1")"; }

# The address the Host trusts is the one cloudflared has, and no other container has it.
assert_tunnel_address() {
  local service trusted tunnel other
  for service in postgres host sidecar cloudflared; do
    assert_stable "$service" "$1"
  done
  # The image has no shell tools, so the Host's environment is read from outside.
  trusted="$(docker inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$(compose ps -q host)" |
    sed -n 's/^NX_TRUSTED_PROXIES=//p')"
  tunnel="$(address cloudflared)"
  [ "$tunnel/32" = "$trusted" ] || fail "$1: cloudflared has '$tunnel', the host trusts '$trusted'"
  for service in postgres host sidecar; do
    other="$(address "$service")"
    [ -n "$other" ] && [ "$other" != "$tunnel" ] || fail "$1: $service has '$other', cloudflared has '$tunnel'"
  done
}

deploy_override 1
compose --profile tunnel up -d || fail "first deploy with the tunnel: compose up failed"
assert_tunnel_address "first deploy with the tunnel"
echo "ok tunnel_gets_its_pinned_address"

deploy_override 2
before="$(compose --profile tunnel ps -q host sidecar | sort)"
compose --profile tunnel up -d || fail "second deploy with the tunnel: compose up failed"
after="$(compose --profile tunnel ps -q host sidecar | sort)"
[ "$(comm -12 <(echo "$before") <(echo "$after"))" = "" ] || fail "second deploy did not recreate the host and the sidecar"
assert_tunnel_address "second deploy with the tunnel"
echo "ok tunnel_keeps_its_address_when_host_and_sidecar_are_replaced"
