#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Smoke test: starts postgres, migrate-init and host from deploy/docker-compose.yml with test values, on PostgreSQL 17
# (docker-compose.postgres17.yml) as a server from before PostgreSQL 18 runs them, then recreates the host on another
# port; each running host has its own port reserved. Then the real deploy/remote-deploy.sh deploys a second version: with
# a migration that waits and fails, and then with one that works and moves the database to 18. Before that move succeeds
# it is refused and cut off in each way, and afterwards it is taken back and made again by hand
# (docs/deploy/postgres-18.md). Then it brings up the stack with the tunnel profile on the file's own fixed subnet. Needs
# Docker with compose, so run.sh does not include it. Usage: bash tests/deploy/host-smoke.sh
# NX_SMOKE_IMAGE names an already built Host image; without it the image is built from deploy/docker/host.Dockerfile.
set -euo pipefail

# shellcheck source=smoke-lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/smoke-lib.sh"

port=57300
settle_seconds=15
smoke_log_services=(migrate-init host)
smoke_init smoke
# The stack starts as a server from before PostgreSQL 18 runs it.
smoke_postgres17=1
image="ghcr.io/ppn-systems/nx-host:$tag"
# The first start sets no NX_WS_PORT, so it runs on the default of the compose file.

# Connects to the Host port from another container on the stack's network: no service publishes a port.
accepts_connection() { compose exec -T postgres nc -z -w 2 host "$port" > /dev/null 2>&1; }

# The kernel must never give the Host's own port to an outgoing connection. The Host image has no shell, so another
# container on its network namespace reads the setting.
assert_port_reserved() {
  local reserved
  reserved="$(docker run --rm --network "container:$(compose ps -q host)" --entrypoint cat postgres:18-alpine \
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
cp "$smoke_root/deploy/remote-deploy.sh" "$smoke_root/deploy/deploy-lib.sh" "$smoke_root/deploy/docker-compose.yml" \
  "$smoke_root/deploy/docker-compose.postgres17.yml" "$stack/"
cp "$smoke_root/deploy/backup/check-config.sh" "$stack/backup/"
cp "$smoke_root/deploy/postgres/runtime-role.sql" "$smoke_root/deploy/postgres/upgrade.sh" "$stack/postgres/"
# Set but empty: compose wants the variable, and the script then leaves the tunnel off.
sed 's/^CLOUDFLARE_TUNNEL_TOKEN=.*/CLOUDFLARE_TUNNEL_TOKEN=/' "$work/env" > "$stack/.env"
# The sidecar is a stand-in that answers every request with 200: the health gate asks only for /healthz.
cat "$work/override.yml" - > "$work/deploy-override.yml" <<'YML'
services:
  sidecar:
    image: postgres:18-alpine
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
  prepare_deploy
  (deploy_script) > "$work/deploy.log" 2>&1
}
prepare_deploy() {
  printf 'NX_IMAGE_TAG=%s\n' "$new_tag" | cat - "$stack/.env.fragment.extra" > "$stack/.env.fragment"
  printf 'GHCR_USER=smoke\nGHCR_TOKEN=smoke\n' > "$stack/.ghcr-login"
}
# deploy_script: the script itself; its output is the caller's. It replaces the shell, so that "$!" is its process.
deploy_script() {
  exec env -i PATH="$work/bin:$PATH" HOME="${HOME:-/root}" ${DOCKER_HOST:+DOCKER_HOST="$DOCKER_HOST"} \
    ${DOCKER_CONFIG:+DOCKER_CONFIG="$DOCKER_CONFIG"} ${DOCKER_CONTEXT:+DOCKER_CONTEXT="$DOCKER_CONTEXT"} \
    ${DOCKER_TLS_VERIFY:+DOCKER_TLS_VERIFY="$DOCKER_TLS_VERIFY"} \
    ${DOCKER_CERT_PATH:+DOCKER_CERT_PATH="$DOCKER_CERT_PATH"} NX_GATE_ROW=2 NX_GATE_INTERVAL=2 \
    bash "$stack/remote-deploy.sh" "$stack" "$new_tag" staging staging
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

# ---- the move from PostgreSQL 17 to 18 ----
server_major() { psql_owner "SELECT current_setting('server_version_num')::int / 10000"; }
[ "$(server_major)" = 17 ] || fail "after the failed migration: the database is not on 17"
grep -q "postgres upgrade\|PostgreSQL 17 to 18" "$work/deploy.log" && fail "a failed migration started an upgrade"
echo "ok failed_migration_leaves_17_untouched"

organization=0190a000-0000-7000-8000-00000000000a
psql_owner "INSERT INTO organization (id, slug, name, status) VALUES ('$organization', 'smoke', 'Công ty Đường Sắt', 1);
  INSERT INTO omni_tag (organization_id, id, name) SELECT '$organization', gen_random_uuid(), 'Khách ' || n FROM generate_series(1, 2000) n;
  INSERT INTO omni_tag (organization_id, id, name) VALUES ('$organization', '0190a000-0000-7000-8000-0000000000b1', 'VIP')" > /dev/null
# Everything that must come through: the rows, the roles with their passwords, and the rights.
database_fingerprint() {
  psql_owner "SELECT md5(string_agg(line, '|' ORDER BY line COLLATE \"C\")) FROM (
    SELECT concat_ws(' ', 'organization', id, slug, name, created_at) AS line FROM organization
    UNION ALL SELECT concat_ws(' ', 'tag', id, name, created_at) FROM omni_tag
    UNION ALL SELECT concat_ws(' ', 'migration', version, encode(checksum, 'hex')) FROM schema_migrations
    UNION ALL SELECT concat_ws(' ', 'role', rolname, rolsuper, rolcanlogin, rolbypassrls, CASE WHEN rolname = 'nx_runtime' THEN '' ELSE rolpassword END) FROM pg_authid WHERE rolname !~ '^pg_'
    UNION ALL SELECT concat_ws(' ', 'member', roleid::regrole, member::regrole) FROM pg_auth_members
    UNION ALL SELECT concat_ws(' ', 'right', c.oid::regclass, c.relowner::regrole, c.relrowsecurity, c.relforcerowsecurity, c.relacl::text) FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
  ) q"
}
rows_before="$(database_fingerprint)"
[ -n "$rows_before" ] || fail "no fingerprint of the database"
volume_file() { docker run --rm -v "${project}_$1:/volume:ro" --entrypoint sh postgres:18-alpine -c "test -e /volume/$2"; }

# refused_on_17 <case> <pattern of the last line>: the deploy goes through on 17, with the old host container gone only
# because the version changed; nothing was stopped for the copy.
assert_still_on_17() {
  local last
  last="$(tail -n 1 "$work/deploy.log")"
  grep -q "^PostgreSQL: this server is STILL ON PostgreSQL 17: .*$2" <<<"$last" \
    || { cat "$work/deploy.log" >&2; fail "$1: the output does not end with why the server is on 17"; }
  grep -q "Stopping the services" "$work/deploy.log" && fail "$1: the services were stopped"
  [ "$(server_major)" = 17 ] || fail "$1: the database is not on 17"
  volume_file nx_postgres_data global/pg_control || fail "$1: the old volume was changed"
  if volume_file nx_postgres_18 18/docker; then fail "$1: a copy was left behind"; fi
  [ -z "$(compose --profile postgres-upgrade ps -a -q postgres-upgrade-init)" ] || fail "$1: the copy container was left"
}

# `up` by hand with the new file alone: 18 is refused, and 17 comes back with the override file.
smoke_postgres17='' compose up -d --no-deps postgres > /dev/null 2>&1 || fail "compose could not start postgres 18"
waited=0
until smoke_postgres17='' compose logs --no-color postgres | grep -q "PostgreSQL 18 is not started; nothing was changed"; do
  [ "$waited" -lt 60 ] || fail "18 on the volume of 17 was not refused with our message"
  sleep 1
  waited=$((waited + 1))
done
if volume_file nx_postgres_18 18/docker; then fail "18 initialised beside the data of 17"; fi
echo "ok start_of_18_beside_17_is_refused"
# The 18 container stays where it is: the next deploy must replace it.

# Duplicate names under the rules of 18, and settings the copy would not carry: refused while nothing is stopped.
printf 'NX_DB_RUNTIME_PASSWORD=smoke-runtime-password\n' > "$stack/.env.fragment.extra"
compose up -d --no-deps postgres > /dev/null 2>&1 || fail "compose could not put 17 back"
psql_wait() {
  local waited=0
  until psql_owner 'SELECT 1' > /dev/null 2>&1; do
    [ "$waited" -lt 60 ] || fail "postgres did not answer"
    sleep 1
    waited=$((waited + 1))
  done
}
psql_wait
psql_owner "INSERT INTO omni_tag (organization_id, id, name) VALUES ('$organization', '0190a000-0000-7000-8000-0000000000b2', '𝐕𝐈𝐏')" > /dev/null
smoke_postgres17='' compose up -d --no-deps --force-recreate postgres > /dev/null 2>&1 || fail "compose could not leave an 18 container behind"
run_deploy || { cat "$work/deploy.log" >&2; fail "a deploy with duplicate names failed"; }
assert_still_on_17 duplicate_names 'two names are equal'
grep -q '𝐕𝐈𝐏' "$work/deploy.log" && fail "duplicate names: the output quotes a row"
accepts_connection || fail "duplicate names: the host accepts no connection"
host_on_17="$(compose ps -q host)"
run_deploy || { cat "$work/deploy.log" >&2; fail "a second refused deploy failed"; }
[ "$(compose ps -q host)" = "$host_on_17" ] || fail "a refused rehearsal replaced the running host"
echo "ok duplicate_names_keep_the_server_on_17"
psql_owner "DELETE FROM omni_tag WHERE id = '0190a000-0000-7000-8000-0000000000b2'" > /dev/null

psql_owner "ALTER DATABASE nx SET statement_timeout = '7min'" > /dev/null
run_deploy || { cat "$work/deploy.log" >&2; fail "a deploy with a database setting failed"; }
assert_still_on_17 database_setting 'ALTER DATABASE ... SET statement_timeout'
psql_owner "ALTER DATABASE nx RESET statement_timeout" > /dev/null
psql_owner "ALTER SYSTEM SET work_mem = '5MB'" > /dev/null
run_deploy || { cat "$work/deploy.log" >&2; fail "a deploy with ALTER SYSTEM failed"; }
assert_still_on_17 system_setting 'ALTER SYSTEM SET work_mem'
psql_owner "ALTER SYSTEM RESET work_mem" > /dev/null
echo "ok settings_the_copy_would_not_carry_keep_the_server_on_17"

# A session that stays open during the final copy, with the output of the deploy gone: back on 17, the same containers.
session="$project-session"
docker run -d --name "$session" --network "${project}_default" -e PGPASSWORD=smoke-owner-password --entrypoint psql \
  postgres:18-alpine -h postgres -U nx -d nx -c 'SELECT pg_sleep(900)' > /dev/null || fail "no session could be opened"
host_on_17="$(compose ps -q host)"
prepare_deploy
(deploy_script) 2>&1 | sed '/Stopping the services now/q' > "$work/deploy.log" && rc=0 || rc="${PIPESTATUS[0]}"
docker rm -f "$session" > /dev/null
[ "$rc" = 1 ] || { cat "$work/deploy.log" "$stack/postgres-upgrade.log" >&2; fail "a deploy with an open session ended with $rc"; }
grep -q "something is still connected" "$stack/postgres-upgrade.log" || { cat "$stack/postgres-upgrade.log" >&2; fail "the open session was not the reason"; }
grep -q "The old version runs on PostgreSQL 17 again" "$stack/postgres-upgrade.log" || fail "open session: the log does not say that 17 runs again"
[ "$(compose ps -q host)" = "$host_on_17" ] || fail "open session: the host container was replaced"
[ "$(server_major)" = 17 ] || fail "open session: the database is not on 17"
assert_stable host "after the way back"
waited=0
until accepts_connection; do
  [ "$waited" -lt 90 ] || fail "after the way back: the host accepts no connection"
  sleep 1
  waited=$((waited + 1))
done
volume_file nx_postgres_data global/pg_control || fail "open session: the old volume was changed"
[ ! -e "$stack/.postgres-upgrade-writers" ] || fail "open session: the writers file stayed"
echo "ok open_session_goes_back_to_17_although_the_output_is_gone"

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

# What the deploy above did besides: it moved the database to 18.
assert_on_18() {
  [ "$(server_major)" = 18 ] || fail "$1: the database is not on 18"
  [ "$(database_fingerprint)" = "$rows_before" ] || fail "$1: rows, roles or rights differ"
  runtime_login "$new_password" || fail "$1: nx_runtime cannot log in"
  [ "$(server_key)" = "$key_after" ] || fail "$1: the public key of the host changed"
  volume_file nx_postgres_data global/pg_control.moved-to-18 || fail "$1: the old volume is not marked as switched"
  volume_file nx_postgres_data base || fail "$1: the old data is gone"
  if volume_file nx_postgres_data global/pg_control; then fail "$1: 17 could still start"; fi
}
smoke_postgres17=''
grep -q "^postgres upgrade: equal: " "$work/deploy.log" || { cat "$work/deploy.log" >&2; fail "the upgrade did not compare"; }
assert_on_18 "after the upgrade"
[ -z "$(compose --profile postgres-upgrade ps -a -q postgres-upgrade-init)" ] || fail "the copy container was left"
assert_stable postgres "after the upgrade"
echo "ok deploy_moves_the_database_to_18"

# 17 does not start on the switched volume, whoever tries.
assert_17_does_not_start() {
  local rc=0
  timeout 90 docker run --rm --name "$project-17" -e POSTGRES_PASSWORD=x -v "${project}_nx_postgres_data:/var/lib/postgresql/data" \
    postgres:17-alpine > "$work/17.log" 2>&1 || rc=$?
  docker rm -f "$project-17" > /dev/null 2>&1 || true
  [ "$rc" != 0 ] && [ "$rc" != 124 ] || { cat "$work/17.log" >&2; fail "$1: PostgreSQL 17 started (exit $rc)"; }
}
assert_17_does_not_start "switched volume"
echo "ok old_compose_file_cannot_serve_stale_data"

# The next deploy takes the short way.
database_container="$(compose ps -q postgres)"
run_deploy || { cat "$work/deploy.log" >&2; fail "a second deploy after the upgrade failed"; }
grep -q "PostgreSQL 17 to 18\|Stopping the services" "$work/deploy.log" && fail "a server on 18 was upgraded again"
[ "$(compose ps -q postgres)" = "$database_container" ] || fail "a second deploy replaced postgres"
assert_on_18 "second deploy"
echo "ok second_deploy_stops_nothing_of_the_database"

# A reboot after the switch and before the services were replaced: they are down, and 18 does not run.
host_container="$(compose ps -q host)"
printf 'host %s\n' "$host_container" > "$stack/.postgres-upgrade-writers"
docker stop "$host_container" "$database_container" > /dev/null
run_deploy || { cat "$work/deploy.log" >&2; fail "the deploy after a reboot failed"; }
grep -q "was cut off: starting the stopped services" "$work/deploy.log" || { cat "$work/deploy.log" >&2; fail "reboot: the services were not started first"; }
assert_on_18 "after a reboot"
assert_stable host "after a reboot"
[ ! -e "$stack/.postgres-upgrade-writers" ] || fail "reboot: the writers file stayed"
echo "ok reboot_after_the_switch_goes_forward"

# The way back by hand after 18 has served, and the move by hand, as docs/deploy/postgres-18.md gives them.
manual_tool() { compose --profile postgres-upgrade run --rm --no-deps -T postgres-upgrade-init "$@" < /dev/null; }
compose stop host postgres > /dev/null 2>&1 || fail "the stack could not be stopped"
manual_tool back > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "back by hand failed"; }
grep -q "set aside in 18.aside-" "$work/manual.log" || fail "back did not set the data of 18 aside"
smoke_postgres17=1
compose up -d --no-deps postgres > /dev/null 2>&1 || fail "17 did not start after back"
psql_wait
[ "$(server_major)" = 17 ] || fail "after back: not on 17"
[ "$(database_fingerprint)" = "$rows_before" ] || fail "after back: rows, roles or rights differ"
smoke_postgres17=''
echo "ok way_back_by_hand_serves_the_data_of_17"

smoke_postgres17=1
# kill -9 in the middle of the final copy: the next deploy brings 17 back and then upgrades.
# With its dependencies, as a person would: postgres-roles-init sets the runtime password on 17, which has the one from
# before the move.
compose up -d --force-recreate host > /dev/null 2>&1 || fail "the host did not start on 17"
assert_serving "on 17 again"
host_on_17="$(compose ps -q host)"
prepare_deploy
(deploy_script) > "$work/killed.log" 2>&1 &
deploy=$!
final_copy_runs() {
  local cid
  cid="$(compose --profile postgres-upgrade ps -q postgres-upgrade-init)"
  [ -n "$cid" ] && docker inspect --format '{{json .Config.Cmd}}' "$cid" 2> /dev/null | grep -q '"final"'
}
until final_copy_runs; do
  kill -0 "$deploy" 2> /dev/null || { cat "$work/killed.log" >&2; fail "the deploy ended before its final copy"; }
  sleep 0.2
done
kill -9 "$deploy"
wait "$deploy" 2> /dev/null || true
[ -e "$stack/.postgres-upgrade-writers" ] || fail "kill -9: no writers file"
[ "$(docker inspect --format '{{.State.Status}}' "$host_on_17")" = exited ] || fail "kill -9: the host was not stopped for the copy"
volume_file nx_postgres_data global/pg_control || fail "kill -9: the old volume was switched"
echo "ok kill_during_the_final_copy_leaves_17_complete"
run_deploy || { cat "$work/deploy.log" >&2; fail "the deploy after the kill failed"; }
grep -q "An earlier upgrade to PostgreSQL 18 was cut off" "$work/deploy.log" \
  || { cat "$work/deploy.log" >&2; fail "the deploy after the kill did not bring 17 back first"; }
smoke_postgres17=''
assert_on_18 "after the kill and the next deploy"
assert_stable host "after the kill and the next deploy"
echo "ok next_deploy_after_a_kill_brings_nx_back_and_upgrades"

# And once more back, then by hand.
compose stop host postgres > /dev/null 2>&1 || fail "the stack could not be stopped"
manual_tool back > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "the second back by hand failed"; }
smoke_postgres17=1
compose up -d --no-deps postgres > /dev/null 2>&1 || fail "17 did not start after the second back"
psql_wait
smoke_postgres17=''
manual_tool copy rehearsal > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "the rehearsal by hand failed"; }
manual_tool copy > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "the copy by hand failed"; }
if manual_tool commit > "$work/manual.log" 2>&1; then fail "commit while 17 runs"; fi
compose stop -t 120 postgres > /dev/null 2>&1 || fail "17 could not be stopped"
manual_tool commit > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "the switch by hand failed"; }
compose up -d --no-deps --force-recreate postgres host > /dev/null 2>&1 || fail "the stack did not start on 18"
psql_wait
assert_serving "after the move by hand"
assert_on_18 "after the move by hand"
echo "ok move_by_hand"
manual_tool drop-old > "$work/manual.log" 2>&1 || { cat "$work/manual.log" >&2; fail "drop-old failed"; }
if volume_file nx_postgres_data base; then fail "drop-old left the data of 17"; fi
assert_17_does_not_start "emptied volume"
echo "ok drop_old_removes_the_data_and_keeps_17_out"

# An empty machine: no container, no volume, no earlier version.
compose down --volumes || fail "compose could not remove the stack before the first deploy"
rm -f "$stack/.env.previous"
grep -v '^NX_IMAGE_TAG=' "$stack/.env" > "$stack/.env.tmp"
mv "$stack/.env.tmp" "$stack/.env"
run_deploy || { cat "$work/deploy.log" >&2; fail "the first deploy on an empty machine failed"; }
assert_stable host "first deploy"
accepts_connection || fail "first deploy: the host accepts no connection"
assert_port_reserved "first deploy"
[ "$(server_major)" = 18 ] || fail "first deploy: not on 18"
assert_17_does_not_start "new installation"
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
    image: postgres:18-alpine
    entrypoint: ["sleep"]
    command: ["3600"]
    init: true
    environment:
      NX_SMOKE_DEPLOY: "$1"
  cloudflared:
    image: postgres:18-alpine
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
# A plain `up` on a new machine: 17 cannot start a second database in the old volume either.
assert_17_does_not_start "new installation by hand"
assert_tunnel_address "first deploy with the tunnel"
echo "ok tunnel_gets_its_pinned_address"

deploy_override 2
before="$(compose --profile tunnel ps -q host sidecar | sort)"
compose --profile tunnel up -d || fail "second deploy with the tunnel: compose up failed"
after="$(compose --profile tunnel ps -q host sidecar | sort)"
[ "$(comm -12 <(echo "$before") <(echo "$after"))" = "" ] || fail "second deploy did not recreate the host and the sidecar"
assert_tunnel_address "second deploy with the tunnel"
echo "ok tunnel_keeps_its_address_when_host_and_sidecar_are_replaced"
