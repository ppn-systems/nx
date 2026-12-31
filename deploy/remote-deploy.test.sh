#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Docker-free tests for deploy/remote-deploy.sh, deploy/deploy-lib.sh and deploy/provision-host.sh.
# Stub executables are placed first on PATH; nothing touches Docker, the network or the real host.
# Usage: bash deploy/remote-deploy.test.sh
set -uo pipefail

SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(mktemp -d)"
trap '[ -n "${KEEP:-}" ] || rm -rf "$ROOT"' EXIT
BIN="$ROOT/bin"
mkdir -p "$BIN"
SENTINEL="TOKEN-SENTINEL-123"
failures=0

# ---------------------------------------------------------------- stubs
cat > "$BIN/docker" <<'STUB'
#!/usr/bin/env bash
# argv only is logged, never stdin.
argv="$*"; echo "${argv//$'\n'/ }" >> "$STUB_LOG_DIR/docker.log"
phase_file="$STUB_LOG_DIR/up.count"
ups=0; [ -f "$phase_file" ] && ups="$(cat "$phase_file")"
# Probes since the last `up -d`: 0 while the first probe runs.
probes=0; [ -f "$STUB_LOG_DIR/probe.count" ] && probes="$(cat "$STUB_LOG_DIR/probe.count")"
scenario="${STUB_SCENARIO:-healthy}"
[ "$ups" -ge 2 ] && scenario="${STUB_ROLLBACK_SCENARIO:-healthy}"
# Which PostgreSQL holds the data (what `upgrade.sh state` says), and the major of the postgres container.
pg_state="$(cat "$STUB_LOG_DIR/pg.state" 2>/dev/null || echo "${STUB_PG_STATE:-18}")"
pg_major="$(cat "$STUB_LOG_DIR/pg.major" 2>/dev/null || { [ "$pg_state" = 17 ] && echo 17 || echo 18; })"
# The kind of the copy that was started last.
copy_kind="$(cat "$STUB_LOG_DIR/copy.kind" 2>/dev/null || true)"
case "$1" in
  --version) [ "${STUB_NO_DOCKER:-0}" = 1 ] && exit 127; echo "Docker version 0.0.0-stub"; exit 0 ;;
  login) cat >/dev/null; [ "${STUB_LOGIN_FAIL:-0}" = 1 ] && exit 1; exit 0 ;;
  logout) exit 0 ;;
  info) echo "$STUB_LOG_DIR"; exit 0 ;;
  image)
    # `image ls` / `image inspect` read $STUB_LOG_DIR/images.txt: "<id> <repo:tag> <created>".
    case "$2" in
      ls) [ -f "$STUB_LOG_DIR/images.txt" ] && awk '{print $1 " " $2}' "$STUB_LOG_DIR/images.txt"; exit 0 ;;
      inspect) awk -v id="$5" '$1 == id {print $3}' "$STUB_LOG_DIR/images.txt"; exit 0 ;;
    esac
    exit 0 ;;
  run)
    echo $((probes + 1)) > "$STUB_LOG_DIR/probe.count"
    # The probe script itself runs here, with the curl and nc stubs.
    while [ $# -gt 0 ] && [ "$1" != -c ]; do shift; done
    script="$2"; shift 2
    STUB_NOW="$scenario" exec sh -c "$script" "$@" ;;
  wait)
    # `docker wait` of a one-shot service prints its exit code.
    case "$2" in
      cid-postgres-upgrade-init)
        if [ "$copy_kind" = final ]; then
          if [ -n "${STUB_FINAL_SECONDS:-}" ]; then
            : > "$STUB_LOG_DIR/final.running"
            /bin/sleep "$STUB_FINAL_SECONDS"
          fi
          echo "${STUB_FINAL_EXIT:-0}"
        else
          [ -z "${STUB_REHEARSAL_SECONDS:-}" ] || /bin/sleep "$STUB_REHEARSAL_SECONDS"
          echo "${STUB_REHEARSAL_EXIT:-0}"
        fi ;;
      cid-migrate-init)
        [ "${STUB_WAIT_FAIL:-0}" = 1 ] && exit 1
        if [ "${STUB_MIGRATE_HANGS:-0}" = 1 ]; then
          [ -n "${STUB_SHORT_WAIT:-}" ] || exec /bin/sleep 10
          /bin/sleep "$STUB_SHORT_WAIT"
        fi
        echo "${STUB_MIGRATE_EXIT:-0}" ;;
      cid-postgres-roles-init) echo "${STUB_ROLES_EXIT:-0}" ;;
      *) exit 1 ;;
    esac
    exit 0 ;;
  start) [ "${STUB_START_FAIL:-0}" = 1 ] && exit 1; exit 0 ;;
  stop) exit 0 ;;
  ps)
    # The containers of the compose project: ps.txt holds the working directory of each.
    [ "${STUB_PS_FAIL:-0}" = 1 ] && exit 1
    case "$*" in
      "ps -a --filter label=com.docker.compose.project=nx "*'.Label "com.docker.compose.project.working_dir"'*)
        cat "$STUB_LOG_DIR/ps.txt" 2>/dev/null ;;
    esac
    exit 0 ;;
  logs)
    [ "${STUB_HOST_LOG_FAIL:-0}" = 1 ] && exit 1
    [ -f "$STUB_LOG_DIR/host.log" ] && cat "$STUB_LOG_DIR/host.log" >&2
    exit 0 ;;
  volume) [ -f "$STUB_LOG_DIR/volumes.txt" ] && cat "$STUB_LOG_DIR/volumes.txt"; exit 0 ;;
  inspect)
    cid="$4"
    # As docker does: two ids in one argument name no object.
    case "$cid" in *$'\n'*) exit 1 ;; esac
    case "$3" in
      *State.StartedAt*) echo "2026-01-02T03:04:05.000000000Z" ;;
      *Config.Image*)
        case "$cid" in cid-postgres) echo "postgres:$pg_major-alpine" ;; *) echo "ghcr.io/ppn-systems/nx-${cid#cid-}:2.0.0" ;; esac ;;
      *compose.oneoff*) case "$cid" in cid-oneoff-*) echo True ;; *) echo False ;; esac ;;
      *State.Status*)
        if [ "$cid" = cid-migrate-init ]; then echo exited
        elif [ "$scenario" = state_exited ] && [ "$cid" != cid-postgres ]; then echo exited
        elif [ "$scenario" = stopped_with_oneoff ] && [ "$cid" = cid-host ]; then echo exited
        elif [ "$scenario" = dies_at_third_probe ] && [ "$probes" -ge 2 ] && [ "${cid#cid-host}" != "$cid" ]; then echo restarting
        else echo running; fi ;;
      *RestartCount*)
        n=0
        case "$scenario:$cid" in
          restart_count_nonzero:*) [ "$ups" -ge 1 ] && n=3 ;;
          # The host restarts once between the second and the third probe.
          crash_at_third_probe:cid-host) [ "$ups" -ge 1 ] && [ "$probes" -ge 2 ] && n=1 ;;
          new_container_restarted:cid-host-new) n=1 ;;
          new_container_restarted:cid-host) n=5 ;;
          count_reset:cid-host) if [ "$ups" = 0 ]; then n=5; else n=1; fi ;;
          stopped_then_restarted:cid-host) n=1 ;;
        esac
        # postgres: an old count (STUB_OLD_RESTARTS), and in restarts_in_first_deploy two more that then stand still.
        if [ "$cid" = cid-postgres ]; then
          n="${STUB_OLD_RESTARTS:-0}"
          [ "${STUB_SCENARIO:-}" = restarts_in_first_deploy ] && [ "$ups" -ge 1 ] && n=$((n + 2))
        fi
        echo "$n" ;;
      *Health*)
        if [ "$scenario" = health_unhealthy ]; then echo unhealthy
        elif [ "$scenario" = slow_start ] && [ "$probes" -lt 12 ]; then echo starting
        elif [ "$scenario" = fails_sixth_probe ] && [ "$probes" = 5 ]; then echo starting
        else echo healthy; fi ;;
    esac
    exit 0 ;;
  compose)
    if [ "$2" = version ]; then [ "${STUB_NO_DOCKER:-0}" = 1 ] && exit 127; echo "Docker Compose version v0.0.0-stub"; exit 0; fi
    case " $* " in
      *" run --rm --no-deps -T postgres-upgrade-init "*)
        case "${!#}" in
          state) echo "$pg_state" ;;
          clean) ;;
          commit) [ "${STUB_COMMIT_FAIL:-0}" = 1 ] && exit 1; echo 18 > "$STUB_LOG_DIR/pg.state" ;;
          unserved) [ "${STUB_BACK_FAIL:-0}" = 1 ] && exit 1; echo 17 > "$STUB_LOG_DIR/pg.state" ;;
          *) exit 2 ;;
        esac
        exit 0 ;;
      *" --entrypoint pg_dump db-backup --version "*) echo "pg_dump (PostgreSQL) ${STUB_DUMP_VERSION:-18.7}"; exit 0 ;;
      *" up -d --no-deps --force-recreate postgres-upgrade-init "*)
        echo "${NX_POSTGRES_COPY:-unset}" > "$STUB_LOG_DIR/copy.kind"; : > "$STUB_LOG_DIR/copy.container"
        echo "copy ${NX_POSTGRES_COPY:-unset}" >> "$STUB_LOG_DIR/docker.log"; exit 0 ;;
      *" ps -a -q postgres-upgrade-init "*) [ -f "$STUB_LOG_DIR/copy.container" ] && echo cid-postgres-upgrade-init; exit 0 ;;
      *" logs --no-log-prefix --tail=50 postgres-upgrade-init "*) echo "postgres upgrade: ${STUB_COPY_MESSAGE:-copy finished.}"; exit 0 ;;
      *" rm -sf postgres-upgrade-init "*) rm -f "$STUB_LOG_DIR/copy.container"; exit 0 ;;
      # The database alone, on the major of the files that were given.
      *" up -d --no-deps "*"--wait postgres "*)
        major=18; case " $* " in *docker-compose.postgres17.yml*) major=17 ;; esac
        [ "$major" = 18 ] && [ "${STUB_UP18_FAIL:-0}" = 1 ] && exit 1
        echo "$major" > "$STUB_LOG_DIR/pg.major"; exit 0 ;;
      *" run --rm --no-deps db-backup "*) [ "${STUB_BACKUP_FAIL:-0}" = 1 ] && exit 1; exit 0 ;;
      *" ps -q postgres"*) [ "${STUB_NO_POSTGRES:-0}" = 1 ] && exit 0; echo "cid-postgres"; exit 0 ;;
      *" pull db-backup "*) exit 0 ;;
      *" pull "*) [ "${STUB_PULL_FAIL:-0}" = 1 ] && [ "$ups" = 0 ] && exit 1; exit 0 ;;
      # The steps before the full `up`: they are not counted as one.
      *" up -d --no-recreate --wait postgres"*) [ "${STUB_DB_UNHEALTHY:-0}" = 1 ] && exit 1; exit 0 ;;
      *" up -d --no-deps --force-recreate postgres-roles-init"*)
        # As compose resolves it: the environment wins over --env-file. Fake values only.
        echo "init ${NX_DB_RUNTIME_PASSWORD-$(sed -n "s/^NX_DB_RUNTIME_PASSWORD='\(.*\)'$/\1/p" .env)}" >> "$STUB_LOG_DIR/roles.log"
        exit 0 ;;
      *" up -d --no-deps --force-recreate "*) exit 0 ;;
      *" up -d"*)
        echo "up ${NX_DB_RUNTIME_PASSWORD-$(sed -n "s/^NX_DB_RUNTIME_PASSWORD='\(.*\)'$/\1/p" .env)}" >> "$STUB_LOG_DIR/roles.log"
        echo $((ups + 1)) > "$phase_file"; rm -f "$STUB_LOG_DIR/probe.count"
        # The first up outlives any limit, as with a migration that is still running.
        [ "${STUB_UP_HANGS:-0}" = 1 ] && [ "$ups" = 0 ] && exec /bin/sleep 10
        exit 0 ;;
      *" stop migrate-init"*)
        [ "${STUB_STOP_HANGS:-0}" = 1 ] && exec /bin/sleep 10
        [ "${STUB_STOP_FAIL:-0}" = 1 ] && exit 1
        exit 0 ;;
      *" logs --tail=50 migrate-init"*)
        [ "${STUB_LOGS_HANG:-0}" = 1 ] && exec /bin/sleep 10
        [ "${STUB_LOGS_FAIL:-0}" = 1 ] && exit 1
        echo "MIGRATE-INIT-LOG-LINE"; exit 0 ;;
      *" ps -q migrate-init"*) exit 0 ;;
      *" ps -a -q migrate-init"*) [ "${STUB_NO_MIGRATE_CID:-0}" = 1 ] || echo cid-migrate-init; exit 0 ;;
      *" ps -q "*|*" ps -a -q "*)
        svc="${!#}"
        # Without -a compose lists no stopped container.
        case "$*" in
          *" ps -q "*)
            [ "$scenario" = state_exited ] && [ "$svc" != postgres ] && exit 0
            [ "$scenario" = stopped_with_oneoff ] && [ "$svc" = host ] && exit 0
            [ "$scenario" = only_oneoff ] && [ "$svc" = host ] && exit 0
            [ "$scenario" = stopped_then_restarted ] && [ "$svc" = host ] && [ "$ups" = 0 ] && exit 0 ;;
        esac
        [ "$scenario" = no_container ] && [ "$svc" = host ] && exit 0
        [ "$scenario" = new_container_restarted ] && [ "$svc" = host ] && [ "$ups" -ge 1 ] && svc=host-new
        # With -a compose also lists the one-off containers of a service, here before its own.
        case "$*" in
          *" ps -a -q "*)
            case "$scenario:$svc" in
              only_oneoff:host) echo cid-oneoff-host; exit 0 ;;
              oneoff_running:*|stopped_with_oneoff:host) echo "cid-oneoff-$svc" ;;
            esac ;;
        esac
        echo "cid-$svc"; exit 0 ;;
      *" config --services"*)
        [ "$scenario" = no_services ] && exit 0
        printf 'migrate-init\npostgres\nhost\nsidecar\n'
        [ "$scenario" = services_fail ] && exit 1
        exit 0 ;;
      *) exit 0 ;;
    esac ;;
esac
exit 0
STUB
# Records the limit it was given, then applies it.
cat > "$BIN/timeout" <<STUB
#!/usr/bin/env bash
echo "\$*" >> "\$STUB_LOG_DIR/timeout.log"
# A case that makes a command hang cuts its 60 seconds down to one.
if [ "\${STUB_SHORT_LIMITS:-0}" = 1 ] && [ "\$1" = 60 ]; then shift; set -- 1 "\$@"; fi
exec "$(command -v timeout)" "\$@"
STUB
cat > "$BIN/sleep" <<'STUB'
#!/usr/bin/env bash
[ -n "${STUB_LOG_DIR:-}" ] && echo "$*" >> "$STUB_LOG_DIR/sleep.log"
exit 0
STUB
cat > "$BIN/df" <<'STUB'
#!/usr/bin/env bash
printf 'Filesystem 1024-blocks Used Available Capacity Mounted on\n/dev/stub 99999999 1 %s 1%% /\n' "${STUB_AVAIL_KB:-10485760}"
STUB
cat > "$BIN/sudo" <<'STUB'
#!/usr/bin/env bash
echo "$*" >> "$STUB_LOG_DIR/sudo.log"
case "$1" in
  -n) [ "${STUB_NO_SUDO:-0}" = 1 ] && exit 1; exit 0 ;;
  tee) shift; exec tee "$@" ;;
  swapon) touch "$STUB_LOG_DIR/swap.on"; cat >/dev/null; exit 0 ;;
  *) cat >/dev/null; exit 0 ;;
esac
STUB
cat > "$BIN/swapon" <<'STUB'
#!/usr/bin/env bash
[ -f "$STUB_LOG_DIR/swap.on" ] && printf 'NAME TYPE SIZE USED PRIO\n/swapfile file 2G 0B -2\n'
exit 0
STUB
cat > "$BIN/curl" <<'STUB'
#!/usr/bin/env bash
[ -n "${STUB_LOG_DIR:-}" ] && echo "$*" >> "$STUB_LOG_DIR/curl.log"
[ "${STUB_NOW:-}" = healthz_curl_fails ] && exit 22
exit 0
STUB
cat > "$BIN/nc" <<'STUB'
#!/usr/bin/env bash
echo "$*" >> "$STUB_LOG_DIR/nc.log"
[ "${STUB_NOW:-}" = port_closed ] && exit 1
exit 0
STUB
chmod +x "$BIN"/*

# ---------------------------------------------------------------- helpers
pass() { echo "ok $1"; }
fail() { echo "FAIL $1${2:+: $2}"; failures=$((failures + 1)); }

# new_case <name>: fresh deploy directory C with the real scripts and stub-friendly state.
new_case() {
  C="$ROOT/$1"
  mkdir -p "$C"
  cp "$SRC/remote-deploy.sh" "$SRC/deploy-lib.sh" "$SRC/provision-host.sh" "$C/"
  mkdir -p "$C/backup" && cp "$SRC/backup/check-config.sh" "$C/backup/"
  printf 'services: {}\n' > "$C/docker-compose.yml"
  printf "NX_IMAGE_TAG='1.0.0'\n" > "$C/.env"
  printf "NX_IMAGE_TAG='1.0.0'\n" > "$C/.env.previous"
  printf 'NX_IMAGE_TAG=2.0.0\n' > "$C/.env.fragment"
  printf 'GHCR_USER=ci\nGHCR_TOKEN=%s\n' "$SENTINEL" > "$C/.ghcr-login"
  : > "$C/docker.log"
}

# run_deploy [VAR=value ...]: runs the real remote-deploy.sh (target staging unless DEPLOY_TARGET is set, environment
# DEPLOY_ENVIRONMENT or else the target, path DEPLOY_DIR or else C); sets RC; stdout/stderr in $C/out, $C/err.
run_deploy() {
  RC=0
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" "$@" bash ./remote-deploy.sh "${DEPLOY_DIR:-$C}" 2.0.0 "${DEPLOY_TARGET:-staging}" \
      "${DEPLOY_ENVIRONMENT:-${DEPLOY_TARGET:-staging}}" >"$C/out" 2>"$C/err" </dev/null ) || RC=$?
}

count() { grep -cE -- "$1" "$2" 2>/dev/null || true; }
has() { grep -qE -- "$1" "$2" 2>/dev/null; }
last_line() { grep -nE -- "$1" "$2" | tail -n1 | cut -d: -f1; }

check() { # check <case> <condition-description> <command...>
  local name="$1" what="$2"; shift 2
  if ! "$@"; then fail "$name" "$what"; return 1; fi
}

logout_once_last() {
  local n last_compose logout
  n="$(count '^logout ghcr.io$' "$C/docker.log")"
  [ "$n" = 1 ] || return 1
  last_compose="$(last_line '^compose ' "$C/docker.log")"
  logout="$(last_line '^logout ghcr.io$' "$C/docker.log")"
  [ -n "$last_compose" ] && [ "$logout" -gt "$last_compose" ]
}

files_gone() { [ ! -e "$C/.env.fragment" ] && [ ! -e "$C/.ghcr-login" ]; }

# ---------------------------------------------------------------- cases
case_healthy_all_running() {
  local n=healthy_all_running; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n ".env.previous != .env" cmp -s "$C/.env" "$C/.env.previous" || return
  check $n "files left" files_gone || return
  check $n "logout" logout_once_last || return
  [ "$(count '^image prune -f$' "$C/docker.log")" = 2 ] || { fail $n "pre/post-success prune missing"; return; }
  pass $n
}

rollback_case() { # rollback_case <name> <scenario> [extra env...]
  local n="$1" scenario="$2"; shift 2
  new_case "$n"; run_deploy STUB_SCENARIO="$scenario" NX_GATE_ATTEMPTS=2 "$@"
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
  check "$n" "no rollback message" has 'Rolling back to 1.0.0' "$C/err" || return
  [ "$(count ' up -d --remove-orphans' "$C/docker.log")" = 2 ] || { fail "$n" "expected 2 up -d"; return; }
  check "$n" ".env not restored" cmp -s "$C/.env" "$C/.env.previous" || return
  check "$n" "logout" logout_once_last || return
  pass "$n"
}
case_restart_count_nonzero() { rollback_case restart_count_nonzero restart_count_nonzero; }
case_state_exited() { rollback_case state_exited state_exited; }
case_health_unhealthy() { rollback_case health_unhealthy health_unhealthy; }
case_healthz_curl_fails() { rollback_case healthz_curl_fails healthz_curl_fails; }

case_init_service_exited_is_ignored() {
  local n=init_service_exited_is_ignored; new_case $n
  # The stub lists no container for migrate-init, with or without -a: the gate must skip *-init services.
  run_deploy NX_GATE_ATTEMPTS=1 NX_GATE_ROW=1
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  pass $n
}

case_no_previous_tag() {
  local n=no_previous_tag; new_case $n; : > "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'No previous tag to roll back to\.' "$C/err" || return
  [ "$(count ' up -d --remove-orphans' "$C/docker.log")" = 1 ] || { fail $n "second up -d"; return; }
  pass $n
}

case_previous_equals_version() {
  local n=previous_equals_version; new_case $n; printf "NX_IMAGE_TAG='2.0.0'\n" > "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'No previous tag to roll back to\.' "$C/err" || return
  [ "$(count ' up -d --remove-orphans' "$C/docker.log")" = 1 ] || { fail $n "second up -d"; return; }
  pass $n
}

case_rollback_also_unhealthy() {
  local n=rollback_also_unhealthy; new_case $n
  run_deploy STUB_SCENARIO=state_exited STUB_ROLLBACK_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'Rollback to 1\.0\.0 is also unhealthy\.' "$C/err" || return
  pass $n
}

case_profiles_recomputed_on_rollback() {
  local n=profiles_recomputed_on_rollback; new_case $n
  printf 'NX_IMAGE_TAG=2.0.0\nNX_OMNICHANNEL_CONNECTORS=zalo\n' > "$C/.env.fragment"
  printf "NX_IMAGE_TAG='1.0.0'\nNX_OMNICHANNEL_CONNECTORS=''\n" > "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  local first second
  first="$(grep -E ' up -d --remove-orphans' "$C/docker.log" | sed -n 1p)"
  second="$(grep -E ' up -d --remove-orphans' "$C/docker.log" | sed -n 2p)"
  case "$first" in *"--profile connector-zalo"*) ;; *) fail $n "first up lacks zalo profile"; return ;; esac
  case "$second" in *"--profile connector-zalo"*) fail $n "rollback kept zalo profile"; return ;; esac
  [ -n "$second" ] || { fail $n "no rollback up"; return; }
  pass $n
}

case_low_disk_refuses_before_pull() {
  local n=low_disk_refuses_before_pull; new_case $n; run_deploy STUB_AVAIL_KB=1048576
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'safety margin' "$C/err" || return
  if has ' (pull|up -d)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
  if has 'Rolling back' "$C/err"; then fail $n "rollback ran"; return; fi
  check $n "logout" has '^logout ghcr.io$' "$C/docker.log" || return
  check $n "files left" files_gone || return
  new_case ${n}_ok; run_deploy STUB_AVAIL_KB=3145728
  [ "$RC" = 0 ] || { fail $n "3 GiB free should proceed, exit $RC"; return; }
  pass $n
}

case_prune_is_bounded() {
  local n=prune_is_bounded; new_case $n; run_deploy
  check $n "dangling prune" has '^image prune -f$' "$C/docker.log" || return
  # Aged images are removed one by ID; the broad prune -a / system prune / volume prune never appear.
  if has 'image prune -a|system prune|--volumes' "$C/docker.log"; then fail $n "unbounded prune"; return; fi
  pass $n
}

case_rollback_image_survives_prune() {
  local n=rollback_image_survives_prune old recent
  new_case $n
  old="2020-01-01T00:00:00Z"; recent="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  printf '%s\n' \
    "aaa111 ghcr.io/ppn-systems/nx-host:2.0.0 $old" \
    "bbb222 ghcr.io/ppn-systems/nx-host:1.0.0 $old" \
    "ccc333 ghcr.io/ppn-systems/nx-host:0.5.0 $old" \
    "ddd444 ghcr.io/ppn-systems/nx-sidecar:1.0.0 $old" \
    "eee555 ghcr.io/ppn-systems/nx-host:0.9.0 $recent" > "$C/images.txt"
  # Gate fails: only the pre-deploy prune runs, while 1.0.0 is still the rollback target.
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "old unrelated tag not removed" has '^image rm -- ccc333$' "$C/docker.log" || return
  if has '^image rm -- (aaa111|bbb222|ddd444|eee555)$' "$C/docker.log"; then fail $n "protected or recent image removed"; return; fi
  pass $n
}

case_trap_precedes_lib_sourcing() {
  local n=trap_precedes_lib_sourcing; new_case $n; rm -f "$C/deploy-lib.sh"
  run_deploy
  [ "$RC" != 0 ] || { fail $n "should fail without the lib"; return; }
  check $n "files left" files_gone || return
  check $n "logout" has '^logout ghcr.io$' "$C/docker.log" || return
  pass $n
}

case_ghcr_login_is_never_evaluated() {
  local n=ghcr_login_is_never_evaluated; new_case $n
  # shellcheck disable=SC2016 # the file must hold the command substitutions as text
  printf 'GHCR_USER=ci\nGHCR_TOKEN=%s\n$(touch %s/pwned)\n`touch %s/pwned2`\n' "$SENTINEL" "$C" "$C" > "$C/.ghcr-login"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  [ ! -e "$C/pwned" ] && [ ! -e "$C/pwned2" ] || { fail $n "login file was evaluated"; return; }
  pass $n
}

case_login_failure_leaves_no_files() {
  local n=login_failure_leaves_no_files; new_case $n; run_deploy STUB_LOGIN_FAIL=1
  [ "$RC" != 0 ] || { fail $n "should fail"; return; }
  check $n "files left" files_gone || return
  pass $n
}

case_token_never_in_output() {
  local n=token_never_in_output; new_case $n; run_deploy
  if grep -rqF -- "$SENTINEL" "$C/out" "$C/err" "$C/docker.log"; then fail $n "token leaked"; return; fi
  new_case ${n}_fail; run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  if grep -rqF -- "$SENTINEL" "$C/out" "$C/err" "$C/docker.log"; then fail $n "token leaked on failure path"; return; fi
  pass $n
}

case_lib_rollback_target() {
  local n=lib_rollback_target d out
  d="$ROOT/lib_rt"; mkdir -p "$d"
  : > "$d/empty"
  printf "NX_IMAGE_TAG='1.0.0'\n" > "$d/quoted"
  printf "NX_IMAGE_TAG=2.0.0\n" > "$d/same"
  printf "NX_IMAGE_TAG=1.5.0\nOTHER=x\nNX_IMAGE_TAG=1.6.0\n" > "$d/multi"
  # shellcheck disable=SC1091
  . "$SRC/deploy-lib.sh"
  if out="$(rollback_target "$d/empty" 2.0.0)"; then fail $n "empty accepted"; return; fi
  [ -z "$out" ] || { fail $n "empty output"; return; }
  if rollback_target "$d/same" 2.0.0 >/dev/null; then fail $n "same accepted"; return; fi
  out="$(rollback_target "$d/quoted" 2.0.0)" || { fail $n "different rejected"; return; }
  [ "$out" = 1.0.0 ] || { fail $n "quoted parse '$out'"; return; }
  out="$(rollback_target "$d/multi" 2.0.0)" || { fail $n "multi rejected"; return; }
  [ "$out" = 1.6.0 ] || { fail $n "last tag wins, got '$out'"; return; }
  pass lib_rollback_target
}

case_lib_check_free_space() {
  local n=lib_check_free_space
  # shellcheck disable=SC1091
  . "$SRC/deploy-lib.sh"
  (
    export PATH="$BIN:$PATH"
    STUB_AVAIL_KB=1000 check_free_space /x 1000 2>/dev/null || exit 1
    STUB_AVAIL_KB=999 check_free_space /x 1000 2>/dev/null && exit 2
    STUB_AVAIL_KB=abc check_free_space /x 1000 2>/dev/null && exit 3
    exit 0
  )
  local rc=$?
  [ "$rc" = 0 ] || { fail $n "subtest $rc"; return; }
  pass $n
}

provision_setup() { # provision_setup <name>: sets C, P (deploy path)
  C="$ROOT/$1"; mkdir -p "$C"; P="$C/stack"; mkdir -p "$P"
  : > "$C/fstab"
}
run_provision() {
  RC=0
  env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" NX_FSTAB="$C/fstab" "$@" bash "$SRC/provision-host.sh" "$P" >"$C/out" 2>"$C/err" </dev/null || RC=$?
}

case_provision_all_present_no_sudo_calls() {
  local n=provision_all_present_no_sudo_calls; provision_setup $n; touch "$C/swap.on"
  run_provision
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  [ ! -s "$C/sudo.log" ] || { fail $n "sudo was called"; return; }
  pass $n
}

case_provision_missing_docker_without_sudo_fails() {
  local n=provision_missing_docker_without_sudo_fails; provision_setup $n
  run_provision STUB_NO_DOCKER=1 STUB_NO_SUDO=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'host-hardening\.md' "$C/err" || return
  pass $n
}

case_provision_creates_swap_once() {
  local n=provision_creates_swap_once; provision_setup $n
  run_provision; [ "$RC" = 0 ] || { fail $n "run 1 exit $RC"; return; }
  run_provision; [ "$RC" = 0 ] || { fail $n "run 2 exit $RC"; return; }
  [ "$(count 'mkswap' "$C/sudo.log")" = 1 ] || { fail $n "mkswap count"; return; }
  [ "$(count 'swapon' "$C/sudo.log")" = 1 ] || { fail $n "swapon count"; return; }
  [ "$(count '/swapfile' "$C/fstab")" = 1 ] || { fail $n "fstab lines"; return; }
  pass $n
}

# ---- prompt 143: mandatory pre-deploy backup ----
backup_fragment() { # backup_fragment: the five required keys (fake values) appended to .env.fragment
  printf '%s\n' 'NX_BACKUP_AGE_RECIPIENT=age1exampleexampleexampleexampleexample' 'NX_BACKUP_S3_ENDPOINT=https://backup.example.invalid' \
    'NX_BACKUP_S3_BUCKET=bk-bucket' 'NX_BACKUP_S3_ACCESS_KEY=bk-access' 'NX_BACKUP_S3_SECRET_KEY=bk-secret' >> "$C/.env.fragment"
}

case_target_argument_is_required() {
  local n=target_argument_is_required; new_case $n
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" bash ./remote-deploy.sh "$C" 2.0.0 "" staging >"$C/out" 2>"$C/err" </dev/null ) && RC=0 || RC=$?
  [ "$RC" = 2 ] || { fail $n "missing target exit $RC"; return; }
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" bash ./remote-deploy.sh "$C" 2.0.0 prod staging >"$C/out" 2>"$C/err" </dev/null ) && RC=0 || RC=$?
  [ "$RC" = 2 ] || { fail $n "bad target exit $RC"; return; }
  if has ' (pull|up -d)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
  check $n "files left" files_gone || return
  pass $n
}

case_production_without_backup_target_skips_backup() {
  local n=production_without_backup_target_skips_backup; new_case $n
  DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  if has 'pull db-backup|db-backup once|up -d.*backup' "$C/docker.log"; then fail $n "db-backup pulled/run"; return; fi
  if grep -qv 'profile backup rm -sf db-backup$' <<<"$(grep 'profile backup' "$C/docker.log")" && has 'profile backup' "$C/docker.log"; then fail $n "backup profile enabled"; return; fi
  pass $n
}

case_staging_without_backup_target_skips_backup() {
  local n=staging_without_backup_target_skips_backup; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  # Only the cleanup `rm -sf db-backup` may mention it: never pulled, run or started.
  if has 'pull db-backup|db-backup once|up -d.*backup' "$C/docker.log"; then fail $n "db-backup pulled/run"; return; fi
  if grep -qv 'profile backup rm -sf db-backup$' <<<"$(grep 'profile backup' "$C/docker.log")" && has 'profile backup' "$C/docker.log"; then fail $n "backup profile enabled"; return; fi
  pass $n
}

case_predeploy_backup_runs_once_before_pull() {
  local n=predeploy_backup_runs_once_before_pull; new_case $n; backup_fragment
  DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  [ "$(count 'run --rm --no-deps db-backup once predeploy-2.0.0' "$C/docker.log")" = 1 ] || { fail $n "backup run count"; return; }
  local run pull up
  run="$(last_line 'db-backup once' "$C/docker.log")"
  pull="$(grep -nE ' pull$' "$C/docker.log" | head -n1 | cut -d: -f1)"
  up="$(grep -nE ' up -d --remove-orphans' "$C/docker.log" | head -n1 | cut -d: -f1)"
  [ -n "$pull" ] && [ "$run" -lt "$pull" ] && [ "$run" -lt "$up" ] || { fail $n "backup not before pull/up"; return; }
  check $n "profile" has 'profile backup' "$C/docker.log" || return
  if grep -rqF -- 'bk-secret' "$C/out" "$C/err" "$C/docker.log"; then fail $n "secret leaked"; return; fi
  pass $n
}

case_predeploy_backup_failure_aborts_before_pull() {
  local n=predeploy_backup_failure_aborts_before_pull; new_case $n; backup_fragment
  DEPLOY_TARGET=production run_deploy STUB_BACKUP_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'Pre-deploy backup failed' "$C/err" || return
  if has ' (pull$|up -d --remove-orphans|up -d --no-deps --force-recreate)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
  if has 'Rolling back' "$C/err"; then fail $n "rollback ran"; return; fi
  check $n "files left" files_gone || return
  pass $n
}

case_predeploy_backup_skipped_on_fresh_host() {
  local n=predeploy_backup_skipped_on_fresh_host; new_case $n; backup_fragment
  DEPLOY_TARGET=production run_deploy STUB_NO_POSTGRES=1 STUB_PG_STATE=empty
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "log" has 'no database yet, skipping pre-deploy backup' "$C/out" || return
  if has 'db-backup once' "$C/docker.log"; then fail $n "backup ran"; return; fi
  new_case ${n}_stopped; backup_fragment
  DEPLOY_TARGET=production run_deploy STUB_NO_POSTGRES=1
  [ "$RC" = 1 ] || { fail $n "stopped postgres with a volume must fail, exit $RC"; return; }
  if has ' (pull$|up -d --remove-orphans|up -d --no-deps --force-recreate)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
  pass $n
}

case_unconfigured_backup_removes_running_db_backup() {
  local n=unconfigured_backup_removes_running_db_backup; new_case $n
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "db-backup not removed" has 'profile backup rm -sf db-backup' "$C/docker.log" || return
  new_case ${n}_configured; backup_fragment
  DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "configured exit $RC"; return; }
  if has 'rm -sf db-backup' "$C/docker.log"; then fail $n "configured backup was removed"; return; fi
  pass $n
}

# ---- prompt 355: tunnel and push profiles follow the configured keys ----
# first_up: the first `up -d` command line of the case.
first_up() { grep -E ' up -d --remove-orphans' "$C/docker.log" | sed -n 1p; }

case_no_tunnel_no_push_without_keys() {
  local n=no_tunnel_no_push_without_keys; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  case "$(first_up)" in *"--profile tunnel"*|*"--profile push"*) fail $n "profile on without keys"; return ;; esac
  check $n "cloudflared not removed" has 'profile tunnel rm -sf cloudflared$' "$C/docker.log" || return
  check $n "fcm not removed" has 'profile push rm -sf fcm$' "$C/docker.log" || return
  pass $n
}

case_tunnel_profile_with_token() {
  local n=tunnel_profile_with_token; new_case $n
  printf 'CLOUDFLARE_TUNNEL_TOKEN=tunnel-secret\n' >> "$C/.env.fragment"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  case "$(first_up)" in *"--profile tunnel"*) ;; *) fail $n "tunnel profile missing"; return ;; esac
  if has 'rm -sf cloudflared' "$C/docker.log"; then fail $n "cloudflared removed"; return; fi
  if grep -rqF -- tunnel-secret "$C/out" "$C/err" "$C/docker.log"; then fail $n "secret leaked"; return; fi
  pass $n
}

# push_case <name> <expected: on|off> <fragment line...>
push_case() {
  local n="$1" expected="$2"; shift 2
  new_case "$n"; printf '%s\n' "$@" >> "$C/.env.fragment"
  run_deploy
  [ "$RC" = 0 ] || { fail "$n" "exit $RC"; return; }
  if [ "$expected" = on ]; then
    case "$(first_up)" in *"--profile push"*) ;; *) fail "$n" "push profile missing"; return ;; esac
    if has 'rm -sf fcm' "$C/docker.log"; then fail "$n" "fcm removed"; return; fi
  else
    case "$(first_up)" in *"--profile push"*) fail "$n" "push profile on"; return ;; esac
    check "$n" "fcm not removed" has 'profile push rm -sf fcm$' "$C/docker.log" || return
  fi
  pass "$n"
}
case_push_with_fcm() { push_case push_with_fcm on FCM_PROJECT_ID=p FCM_SERVICE_ACCOUNT_JSON_B64=j; }
case_push_with_apns() { push_case push_with_apns on APNS_AUTH_KEY_P8_B64=k APNS_KEY_ID=i APNS_TEAM_ID=t APNS_BUNDLE_ID=b; }
case_push_with_wns() { push_case push_with_wns on WNS_CLIENT_ID=i WNS_CLIENT_SECRET=s; }
case_push_off_with_partial_providers() {
  push_case push_off_with_partial_providers off FCM_PROJECT_ID=p APNS_KEY_ID=i APNS_TEAM_ID=t APNS_BUNDLE_ID=b WNS_CLIENT_ID=i "WNS_CLIENT_SECRET="
}

case_no_tunnel_with_whitespace_only_token() {
  local n=no_tunnel_with_whitespace_only_token; new_case $n
  printf 'CLOUDFLARE_TUNNEL_TOKEN=  \t \n' >> "$C/.env.fragment"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  case "$(first_up)" in *"--profile tunnel"*) fail $n "tunnel profile on"; return ;; esac
  check $n "cloudflared not removed" has 'profile tunnel rm -sf cloudflared$' "$C/docker.log" || return
  pass $n
}
case_push_off_with_whitespace_only_keys() {
  push_case push_off_with_whitespace_only_keys off "FCM_PROJECT_ID=  " FCM_SERVICE_ACCOUNT_JSON_B64=j "WNS_CLIENT_ID=i" $'WNS_CLIENT_SECRET=\t'
}

case_tunnel_and_push_recomputed_on_rollback() {
  local n=tunnel_and_push_recomputed_on_rollback; new_case $n
  printf '%s\n' CLOUDFLARE_TUNNEL_TOKEN=x WNS_CLIENT_ID=i WNS_CLIENT_SECRET=s >> "$C/.env.fragment"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  local second
  second="$(grep -E ' up -d --remove-orphans' "$C/docker.log" | sed -n 2p)"
  [ -n "$second" ] || { fail $n "no rollback up"; return; }
  case "$(first_up)" in *"--profile tunnel"*"--profile push"*) ;; *) fail $n "first up lacks profiles"; return ;; esac
  case "$second" in *"--profile tunnel"*|*"--profile push"*) fail $n "rollback kept profiles"; return ;; esac
  check $n "cloudflared not removed on rollback" has 'rm -sf cloudflared' "$C/docker.log" || return
  check $n "fcm not removed on rollback" has 'rm -sf fcm' "$C/docker.log" || return
  pass $n
}

# ---- prompt 595: a migration can take long, and one that reaches the limit does not outlive the deploy ----
case_up_limit_is_900_seconds() {
  local n=up_limit_is_900_seconds; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "limit of compose up" has '^(900|89[0-9]) docker compose .* up -d --remove-orphans$' "$C/timeout.log" || return
  if has 'stop migrate-init' "$C/docker.log"; then fail $n "migrate-init stopped without a time out"; return; fi
  pass $n
}

case_up_timeout_stops_migration_before_rollback() {
  local n=up_timeout_stops_migration_before_rollback; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  local first stop second
  first="$(grep -nE ' up -d --remove-orphans' "$C/docker.log" | sed -n 1p | cut -d: -f1)"
  stop="$(grep -nE ' stop migrate-init$' "$C/docker.log" | head -n1 | cut -d: -f1)"
  second="$(grep -nE ' up -d --remove-orphans' "$C/docker.log" | sed -n 2p | cut -d: -f1)"
  [ -n "$stop" ] || { fail $n "migrate-init not stopped"; return; }
  [ -n "$second" ] && [ "$first" -lt "$stop" ] && [ "$stop" -lt "$second" ] || { fail $n "stop is not between the two up -d"; return; }
  pass $n
}

case_up_timeout_without_a_stop_does_not_roll_back() {
  local n=up_timeout_without_a_stop_does_not_roll_back; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1 STUB_STOP_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'not rolling back' "$C/err" || return
  [ "$(count ' up -d --remove-orphans' "$C/docker.log")" = 1 ] || { fail $n "an old server was started"; return; }
  # The full `up` has started: .env goes on naming what it was starting.
  check $n ".env" has "^NX_IMAGE_TAG='2\.0\.0'$" "$C/.env" || return
  check $n "files left" files_gone || return
  pass $n
}

case_hanging_stop_does_not_roll_back() {
  local n=hanging_stop_does_not_roll_back; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1 STUB_STOP_HANGS=1 STUB_SHORT_LIMITS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "limit of compose stop" has '^60 docker compose .* stop migrate-init$' "$C/timeout.log" || return
  check $n "message" has 'not rolling back' "$C/err" || return
  [ "$(count ' up -d --remove-orphans' "$C/docker.log")" = 1 ] || { fail $n "an old server was started"; return; }
  pass $n
}

case_migration_log_is_printed_before_rollback() {
  local n=migration_log_is_printed_before_rollback; new_case $n
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "log line in the output" has '^MIGRATE-INIT-LOG-LINE$' "$C/err" || return
  local logs second
  logs="$(last_line ' logs --tail=50 migrate-init$' "$C/docker.log")"
  second="$(grep -nE ' up -d --remove-orphans' "$C/docker.log" | sed -n 2p | cut -d: -f1)"
  [ -n "$logs" ] && [ -n "$second" ] && [ "$logs" -lt "$second" ] || { fail $n "log not read before the rollback"; return; }
  pass $n
}

# unreadable_log_case <name> <env...>: the rollback goes on as if the log had been read.
unreadable_log_case() {
  local n="$1"; shift
  rollback_case "$n" state_exited "$@"
  check "$n" "limit of compose logs" has '^60 docker compose .* logs --tail=50 migrate-init$' "$C/timeout.log" || return
}
case_log_read_failure_changes_nothing() { unreadable_log_case log_read_failure_changes_nothing STUB_LOGS_FAIL=1; }
case_log_read_hang_changes_nothing() { unreadable_log_case log_read_hang_changes_nothing STUB_LOGS_HANG=1 STUB_SHORT_LIMITS=1; }

# The workflow cannot run here, so its limit is read from the file: it must hold a backup and two full
# `compose up` (the deploy and its rollback), or the job ends while the host is still at work.
case_job_limit_holds_backup_and_two_ups() {
  local n=job_limit_holds_backup_and_two_ups job backup up copy
  job="$(sed -n 's/^ *timeout-minutes: *\([0-9]*\).*/\1/p' "$SRC/../.github/workflows/deploy.yml")"
  backup="$(sed -n 's/.*&& timeout \([0-9]*\) .* db-backup once .*/\1/p' "$SRC/remote-deploy.sh")"
  # shellcheck disable=SC2016 # the pattern names the variable, it does not expand it
  up="$(sed -n 's/^up_timeout="${NX_DEPLOY_UP_TIMEOUT:-\([0-9]*\)}"$/\1/p' "$SRC/remote-deploy.sh")"
  [ -n "$job" ] && [ -n "$backup" ] && [ -n "$up" ] || { fail $n "limits not found (job=$job backup=$backup up=$up)"; return; }
  # Five minutes for the pulls, and two health gates of 30 probes 5 s apart.
  copy="$(sed -n 's/^ *\[\[ $limit =~ .* \]\] || limit=\([0-9]*\)$/\1/p' "$SRC/remote-deploy.sh")"
  [ -n "$copy" ] || { fail $n "limit of a copy not found"; return; }
  [ $((job * 60)) -ge $((backup + 2 * up + 2 * 150 + 300 + 2 * copy)) ] \
    || { fail $n "job ${job}min cannot hold backup ${backup}s, 2 x ${up}s and 2 x ${copy}s"; return; }
  pass $n
}

# ---- prompt 664: the migration runs while the old version keeps serving ----
line_of() { grep -nE -- "$1" "$C/docker.log" | head -n1 | cut -d: -f1; }
# in_order <pattern...>: each first match comes after the one before it.
in_order() {
  local previous=0 pattern at
  for pattern in "$@"; do
    at="$(line_of "$pattern")"
    [ -n "$at" ] && [ "$at" -gt "$previous" ] || return 1
    previous="$at"
  done
}
# Nothing that creates, stops or removes a container of the running version.
old_containers_untouched() {
  ! has ' up -d --remove-orphans| rm -sf | stop (host|sidecar)| down' "$C/docker.log" &&
    ! grep -E ' up -d ' "$C/docker.log" | grep -qvE ' up -d (--no-recreate --wait postgres|--no-deps --no-recreate --wait postgres|--no-deps --force-recreate (postgres-roles-init|migrate-init))$'
}

case_migration_runs_before_the_full_up() {
  local n=migration_runs_before_the_full_up; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  check $n "order of the calls" in_order ' pull$' ' up -d --no-recreate --wait postgres$' \
    ' up -d --no-deps --force-recreate postgres-roles-init$' '^wait cid-postgres-roles-init$' \
    ' up -d --no-deps --force-recreate migrate-init$' '^wait cid-migrate-init$' \
    ' rm -sf ' ' up -d --remove-orphans$' || return
  pass $n
}

# failed_migration_case <name> <env...>: the deploy ends before any container of the running version is touched.
failed_migration_case() {
  local n="$1"; shift
  new_case "$n"; printf 'NEW_KEY=1\n' >> "$C/.env.fragment"
  run_deploy "$@"
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return 1; }
  check "$n" "old containers touched" old_containers_untouched || return 1
  check "$n" "message" has 'still up on the old version \(1\.0\.0\)' "$C/err" || return 1
  check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return 1
  if has 'Rolling back' "$C/err"; then fail "$n" "rollback ran"; return 1; fi
  check "$n" "files left" files_gone || return 1
  check "$n" "logout" logout_once_last || return 1
}

case_failed_migration_leaves_the_old_version_serving() {
  local n=failed_migration_leaves_the_old_version_serving
  failed_migration_case $n STUB_MIGRATE_EXIT=1 || return
  check $n "reason" has '^migrate-init failed \(exit 1\)\.$' "$C/err" || return
  check $n "log of the migration" has '^MIGRATE-INIT-LOG-LINE$' "$C/err" || return
  check $n "limit of compose logs" has '^60 docker compose .* logs --tail=50 migrate-init$' "$C/timeout.log" || return
  pass $n
}
case_failed_migration_with_unreadable_log_still_reports() {
  local n=failed_migration_with_unreadable_log_still_reports
  failed_migration_case $n STUB_MIGRATE_EXIT=1 STUB_LOGS_FAIL=1 && pass $n
}
case_failed_roles_init_stops_before_the_migration() {
  local n=failed_roles_init_stops_before_the_migration
  failed_migration_case $n STUB_ROLES_EXIT=2 || return
  if has 'force-recreate migrate-init' "$C/docker.log"; then fail $n "migration ran"; return; fi
  pass $n
}
case_unhealthy_database_stops_before_the_migration() {
  local n=unhealthy_database_stops_before_the_migration
  failed_migration_case $n STUB_DB_UNHEALTHY=1 || return
  if has 'force-recreate' "$C/docker.log"; then fail $n "an init service ran"; return; fi
  pass $n
}
case_failed_pull_changes_nothing() {
  local n=failed_pull_changes_nothing
  failed_migration_case $n STUB_PULL_FAIL=1 || return
  if has ' up -d --remove-orphans|force-recreate' "$C/docker.log"; then fail $n "up ran"; return; fi
  pass $n
}

# The migration gets 7/8 of the limit of `up`, is stopped at it, and nothing else starts.
case_migration_time_limit() {
  local n=migration_time_limit
  failed_migration_case $n STUB_MIGRATE_HANGS=1 NX_DEPLOY_UP_TIMEOUT=2 || return
  check $n "reason" has '^migrate-init did not finish in time\.$' "$C/err" || return
  check $n "stopped" has ' stop migrate-init$' "$C/docker.log" || return
  check $n "limit of compose stop" has '^60 docker compose .* stop migrate-init$' "$C/timeout.log" || return
  new_case ${n}_default; run_deploy
  check $n "limit of the wait" has '^(788|78[0-7]) docker wait cid-migrate-init$' "$C/timeout.log" || return
  pass $n
}
case_migration_that_cannot_be_stopped_is_reported() {
  local n=migration_that_cannot_be_stopped_is_reported
  failed_migration_case $n STUB_MIGRATE_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1 STUB_STOP_FAIL=1 || return
  check $n "message" has 'may still be migrating' "$C/err" || return
  pass $n
}

# One limit for the migration and the `up` after it, so the job of the workflow does not need more time.
case_full_up_gets_what_the_migration_left() {
  local n=full_up_gets_what_the_migration_left limit; new_case $n
  run_deploy STUB_MIGRATE_HANGS=1 NX_DEPLOY_UP_TIMEOUT=40 STUB_SHORT_WAIT=3
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  limit="$(sed -n 's/^\([0-9]*\) docker compose .* up -d --remove-orphans$/\1/p' "$C/timeout.log")"
  [ -n "$limit" ] && [ "$limit" -le 37 ] && [ "$limit" -ge 30 ] || { fail $n "limit of the full up: ${limit:-none}"; return; }
  pass $n
}

# The containers that keep serving hold the old runtime password: the roles get the new one only with the full `up`.
case_changed_runtime_password_waits_for_the_full_up() {
  local n=changed_runtime_password_waits_for_the_full_up; new_case $n
  printf "NX_DB_RUNTIME_PASSWORD='old-pw'\n" >> "$C/.env"; cp "$C/.env" "$C/.env.previous"
  printf 'NX_DB_RUNTIME_PASSWORD=new-pw\n' >> "$C/.env.fragment"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  [ "$(cat "$C/roles.log")" = $'init old-pw\nup new-pw' ] || { fail $n "values: $(tr '\n' ' ' < "$C/roles.log")"; return; }
  if grep -rqE 'old-pw|new-pw' "$C/out" "$C/err" "$C/docker.log" "$C/timeout.log"; then fail $n "password printed or on a command line"; return; fi
  new_case ${n}_first; rm "$C/.env.previous"; : > "$C/.env"
  printf 'NX_DB_RUNTIME_PASSWORD=new-pw\n' >> "$C/.env.fragment"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "first deploy: exit $RC"; return; }
  [ "$(cat "$C/roles.log")" = $'init new-pw\nup new-pw' ] || { fail $n "first deploy values: $(tr '\n' ' ' < "$C/roles.log")"; return; }
  pass $n
}

# The connection that reads the output goes away during the migration: the next line of output ends the script.
lost_connection_case() { # lost_connection_case <name> <exit code of the migration>
  local n="$1" code="$2" rc; new_case "$n"
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" STUB_MIGRATE_HANGS=1 STUB_SHORT_WAIT=2 STUB_MIGRATE_EXIT="$code" \
      bash ./remote-deploy.sh "$C" 2.0.0 staging staging 2>&1 </dev/null ) | sed '/Migrating the database/q' > "$C/out"
  rc="${PIPESTATUS[0]}"
  [ "$rc" != 0 ] || { fail "$n" "exit 0"; return; }
  check "$n" "old containers touched" old_containers_untouched || return
  check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return
  check "$n" "files left" files_gone || return
  pass "$n"
}
case_lost_connection_puts_env_back() { lost_connection_case lost_connection_puts_env_back 1; }
# A migration that succeeds says so before the first container is replaced, so the lost connection is noticed in time.
case_lost_connection_in_a_successful_migration_puts_env_back() {
  lost_connection_case lost_connection_in_a_successful_migration_puts_env_back 0
}

# The end of the migration was not seen, so it may still run: it is stopped before anything is said about the old version.
unfollowed_migration_case() {
  local n="$1"; shift
  failed_migration_case "$n" "$@" || return
  check "$n" "reason" has '^migrate-init could not be followed to its end\.$' "$C/err" || return
  check "$n" "stopped" has ' stop migrate-init$' "$C/docker.log" || return
  pass "$n"
}
case_failed_docker_wait_stops_the_migration() { unfollowed_migration_case failed_docker_wait_stops_the_migration STUB_WAIT_FAIL=1; }
case_missing_migration_container_stops_it() { unfollowed_migration_case missing_migration_container_stops_it STUB_NO_MIGRATE_CID=1; }

case_server_is_not_called_up_without_a_running_host() {
  local n scenario
  for scenario in no_container state_exited; do
    n="server_is_not_called_up_without_a_running_host_$scenario"; new_case "$n"
    run_deploy STUB_MIGRATE_EXIT=1 STUB_SCENARIO="$scenario"
    [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
    check "$n" "message" has 'No container was replaced.*the host is not running' "$C/err" || return
    if has 'still up' "$C/err"; then fail "$n" "claims a running server"; return; fi
    check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return
    pass "$n"
  done
}

case_first_deploy_migrates_and_starts() {
  local n=first_deploy_migrates_and_starts; new_case $n; rm "$C/.env.previous"; : > "$C/.env"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  check $n "order of the calls" in_order ' up -d --no-recreate --wait postgres$' '^wait cid-migrate-init$' ' up -d --remove-orphans$' || return
  new_case ${n}_fails; rm "$C/.env.previous"; : > "$C/.env"
  run_deploy STUB_MIGRATE_EXIT=1
  [ "$RC" = 1 ] || { fail $n "failing first deploy: exit $RC"; return; }
  check $n "message" has 'No earlier version' "$C/err" || return
  check $n ".env kept" has "^NX_IMAGE_TAG='2\.0\.0'$" "$C/.env" || return
  if has 'still up' "$C/err"; then fail $n "claims a running server"; return; fi
  pass $n
}

# ---- prompt 594: the gate judges the release ----
# probes: probes since the last `up -d`.
probes() { cat "$C/probe.count" 2>/dev/null || echo 0; }
kept_last_good() { [ "$(cat "$C/.env.previous")" = "NX_IMAGE_TAG='1.0.0'" ]; }

case_old_restart_count_that_stands_still_passes() {
  local n=old_restart_count_that_stands_still_passes; new_case $n; run_deploy STUB_OLD_RESTARTS=3
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  [ "$(probes)" = 6 ] || { fail $n "expected 6 probes in a row, got $(probes)"; return; }
  [ "$(count '^5$' "$C/sleep.log")" = 5 ] || { fail $n "probes are not 5 seconds apart"; return; }
  pass $n
}

case_old_restart_count_passes_in_rollback() {
  local n=old_restart_count_passes_in_rollback; new_case $n
  run_deploy STUB_OLD_RESTARTS=3 STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=6
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "no rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  if has 'also unhealthy|postgres:' "$C/err"; then fail $n "the old count failed a gate"; return; fi
  pass $n
}

# postgres restarts during the failed deploy and then stands still: the rollback takes its own notes.
case_rollback_takes_its_own_notes() {
  local n=rollback_takes_its_own_notes; new_case $n
  run_deploy STUB_SCENARIO=restarts_in_first_deploy NX_GATE_ATTEMPTS=6
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "reason" has '^postgres: state=running restarts since the deploy=2 health=healthy$' "$C/err" || return
  if has 'also unhealthy' "$C/err"; then fail $n "rollback judged by the notes of the failed deploy"; return; fi
  pass $n
}

# restart_fails <case> <scenario> <restarts since the deploy>
restart_fails() {
  local n="$1"; new_case "$n"; run_deploy STUB_SCENARIO="$2" NX_GATE_ATTEMPTS=8
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
  check "$n" "reason" has "^host: state=running restarts since the deploy=$3 health=healthy$" "$C/err" || return
  check "$n" "no rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  check "$n" ".env.previous" kept_last_good || return
  pass "$n"
}
case_rising_count_fails() { restart_fails rising_count_fails restart_count_nonzero 3; }
case_crash_at_third_probe_fails() { restart_fails crash_at_third_probe_fails crash_at_third_probe 1; }
case_new_container_with_one_restart_fails() { restart_fails new_container_with_one_restart_fails new_container_restarted 1; }
case_reset_count_is_all_new() { restart_fails reset_count_is_all_new count_reset 1; }
case_stopped_container_counts_from_zero() { restart_fails stopped_container_counts_from_zero stopped_then_restarted 1; }

case_dies_at_third_probe_rolls_back() {
  local n=dies_at_third_probe_rolls_back; new_case $n
  run_deploy STUB_SCENARIO=dies_at_third_probe NX_GATE_ATTEMPTS=8
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "reason" has '^host: state=restarting restarts since the deploy=0 health=healthy$' "$C/err" || return
  check $n "no rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  check $n ".env.previous" kept_last_good || return
  pass $n
}

case_slow_service_passes() {
  local n=slow_service_passes; new_case $n; run_deploy STUB_SCENARIO=slow_start
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  # 12 probes of 5 seconds that fail, then the row of 6.
  [ "$(probes)" = 18 ] || { fail $n "probes $(probes)"; return; }
  pass $n
}

case_failed_probe_starts_the_row_again() {
  local n=failed_probe_starts_the_row_again; new_case $n; run_deploy STUB_SCENARIO=fails_sixth_probe
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  [ "$(probes)" = 12 ] || { fail $n "probes $(probes)"; return; }
  pass $n
}

case_row_is_settable_and_attempts_are_bounded() {
  local n=row_is_settable_and_attempts_are_bounded; new_case $n; run_deploy NX_GATE_ROW=3
  [ "$RC" = 0 ] && [ "$(probes)" = 3 ] || { fail $n "row of 3: exit $RC, probes $(probes)"; return; }
  new_case ${n}_never; run_deploy STUB_SCENARIO=state_exited STUB_ROLLBACK_SCENARIO=state_exited
  [ "$RC" = 1 ] && [ "$(probes)" = 30 ] || { fail $n "default limit: exit $RC, probes $(probes)"; return; }
  pass $n
}

case_probe_asks_sidecar_and_opens_host_port() {
  local n=probe_asks_sidecar_and_opens_host_port; new_case $n; run_deploy NX_GATE_ROW=1
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "network" has '^run --rm --network nx_default --entrypoint sh curlimages/curl' "$C/docker.log" || return
  check $n "healthz" has ' http://sidecar:8080/healthz$' "$C/curl.log" || return
  check $n "default port" has '^-z -w 5 host 57300$' "$C/nc.log" || return
  new_case ${n}_invalid; printf 'NX_WS_PORT=70000\n' >> "$C/.env.fragment"; run_deploy NX_GATE_ROW=1
  check $n "invalid port means the default" has '^-z -w 5 host 57300$' "$C/nc.log" || return
  pass $n
}

# The compose file gives the port to the kernel, so .env must hold what the Host would read, and nothing else.
case_ws_port_is_written_as_the_host_reads_it() {
  local n=ws_port_is_written_as_the_host_reads_it raw expected i=0
  while IFS='|' read -r raw expected; do
    i=$((i + 1)); new_case ${n}_$i
    printf 'NX_WS_PORT=%s\n' "$raw" >> "$C/.env.fragment"
    run_deploy NX_GATE_ROW=1
    [ "$RC" = 0 ] || { fail $n "value $i: exit $RC"; return; }
    [ "$(grep '^NX_WS_PORT=' "$C/.env")" = "NX_WS_PORT='$expected'" ] || { fail $n "value $i: $(grep '^NX_WS_PORT=' "$C/.env")"; return; }
  done <<'VALUES'
6123|6123
 6123 |6123
+6123|6123
006123|6123
70000|
0|
abc|
VALUES
  new_case ${n}_rollback
  printf "NX_WS_PORT='07123'\n" >> "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$(grep '^NX_WS_PORT=' "$C/.env")" = "NX_WS_PORT='7123'" ] || { fail $n "the rollback kept the value as it was"; return; }
  pass $n
}

# The port comes from the .env of the release that is judged: the new one, then the restored one.
case_closed_host_port_fails() {
  local n=closed_host_port_fails; new_case $n
  printf 'NX_WS_PORT=6123\n' >> "$C/.env.fragment"
  printf "NX_WS_PORT='7123'\n" >> "$C/.env.previous"
  run_deploy STUB_SCENARIO=port_closed NX_GATE_ATTEMPTS=2
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "reason" has '^host: its port did not accept a connection$' "$C/err" || return
  check $n "no rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  check $n "port of the release" has '^-z -w 5 host 6123$' "$C/nc.log" || return
  check $n "port of the rollback" has '^-z -w 5 host 7123$' "$C/nc.log" || return
  if has '6123|7123' "$C/out" || has '6123|7123' "$C/err"; then fail $n "a value of .env was printed"; return; fi
  pass $n
}

# reason_case <case> <scenario> <line the output must have>
reason_case() {
  local n="$1"; new_case "$n"; run_deploy STUB_SCENARIO="$2" NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
  check "$n" "reason" has "$3" "$C/err" || return
  pass "$n"
}
case_reason_exited() { reason_case reason_exited state_exited '^host: state=exited restarts since the deploy=0 health=healthy$'; }
case_reason_unhealthy() { reason_case reason_unhealthy health_unhealthy '^sidecar: state=running restarts since the deploy=0 health=unhealthy$'; }
case_reason_no_container() { reason_case reason_no_container no_container '^host: no container$'; }
case_reason_healthz() { reason_case reason_healthz healthz_curl_fails '^sidecar: GET /healthz did not answer$'; }

# A `compose run` container that is up during the deploy fails nothing.
case_running_oneoff_container_passes() {
  local n=running_oneoff_container_passes; new_case $n; run_deploy STUB_SCENARIO=oneoff_running NX_GATE_ATTEMPTS=6
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  pass $n
}
case_reason_stopped_beside_oneoff() { reason_case reason_stopped_beside_oneoff stopped_with_oneoff '^host: state=exited restarts since the deploy=0 health=healthy$'; }
case_reason_only_oneoff() { reason_case reason_only_oneoff only_oneoff '^host: no container$'; }
case_reason_services_fail() { reason_case reason_services_fail services_fail '^compose: the services of the project could not be listed$'; }
case_reason_no_services() { reason_case reason_no_services no_services '^compose: the services of the project could not be listed$'; }

# ---- prompt 685: a deploy does not take over another environment's installation ----
# fresh_host: nothing is installed in C.
fresh_host() { rm "$C/.env.previous"; : > "$C/.env"; }
# snapshot: what a refused deploy must leave as it is.
snapshot() { cat "$C/.env" "$C/.env.previous" "$C/.environment" 2>&1 | sed "s|$C|C|"; }
# next_run: the two files every deploy brings.
next_run() {
  printf 'NX_IMAGE_TAG=2.0.0\n' > "$C/.env.fragment"
  printf 'GHCR_USER=ci\nGHCR_TOKEN=%s\n' "$SENTINEL" > "$C/.ghcr-login"
  : > "$C/docker.log"
}

# refused <case> <reason pattern> [env...]: the deploy stops with the reason; .env, containers and images are untouched.
refused() {
  local n="$1" reason="$2" before; shift 2
  printf "SECRET_VALUE='VALUE-SENTINEL'\n" >> "$C/.env"
  before="$(snapshot)"
  run_deploy "$@"
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return 1; }
  check "$n" "reason" has "$reason" "$C/err" || return 1
  check "$n" "message" has '\.env, containers and images were not changed\. The stack files in .* were already replaced by this version: deploy the right environment again before starting anything by hand\.$' "$C/err" || return 1
  [ "$(snapshot)" = "$before" ] || { fail "$n" "files changed"; return 1; }
  if grep -qvE '^(ps |logout )' "$C/docker.log"; then fail "$n" "docker was used: $(tr '\n' ';' < "$C/docker.log")"; return 1; fi
  if grep -rqF -- VALUE-SENTINEL "$C/out" "$C/err"; then fail "$n" "a value of .env was printed"; return 1; fi
  check "$n" "files left" files_gone || return 1
  pass "$n"
}

marked_as() { [ "$(cat "$C/.environment")" = "$1" ]; }

case_first_install_writes_the_environment_and_it_passes_again() {
  local n=first_install_writes_the_environment_and_it_passes_again; new_case $n; fresh_host
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  check $n "marker" marked_as sto || return
  next_run; echo "$C" > "$C/ps.txt"
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "second deploy: exit $RC: $(cat "$C/err")"; return; }
  check $n "marker after the second deploy" marked_as sto || return
  pass $n
}

case_failed_first_install_is_already_marked() {
  local n=failed_first_install_is_already_marked; new_case $n; fresh_host
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production run_deploy STUB_MIGRATE_EXIT=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "marker" marked_as sto || return
  next_run
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production run_deploy
  [ "$RC" = 0 ] || { fail $n "retry: exit $RC: $(cat "$C/err")"; return; }
  pass $n
}

case_old_installation_is_marked_by_staging_or_production() {
  local n environment
  for environment in staging production; do
    n="old_installation_is_marked_by_$environment"; new_case "$n"
    DEPLOY_TARGET="$environment" run_deploy
    [ "$RC" = 0 ] || { fail "$n" "exit $RC: $(cat "$C/err")"; continue; }
    check "$n" "marker" marked_as "$environment" || continue
    pass "$n"
  done
}

case_another_environment_is_refused() {
  new_case another_environment_is_refused; echo sto > "$C/.environment"
  DEPLOY_TARGET=production refused another_environment_is_refused "belongs to the environment 'sto'\."
}

case_a_customer_marker_refuses_an_empty_installation_too() {
  new_case a_customer_marker_refuses_an_empty_installation_too; fresh_host; echo sto > "$C/.environment"
  DEPLOY_ENVIRONMENT=acme DEPLOY_TARGET=production refused a_customer_marker_refuses_an_empty_installation_too "belongs to the environment 'sto'\."
}

case_a_damaged_marker_is_refused() {
  new_case a_damaged_marker_is_refused; printf 'VALUE-SENTINEL\nstaging\n' > "$C/.environment"
  refused a_damaged_marker_is_refused "belongs to the environment '\(not a valid name\)'\."
}

# Either file alone shows an installation.
case_unmarked_env_with_an_image_tag_refuses_a_new_environment() {
  local n=unmarked_env_with_an_image_tag_refuses_a_new_environment; new_case $n; rm "$C/.env.previous"
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production refused $n 'installation without a \.environment file'
}
case_unmarked_previous_env_refuses_a_new_environment() {
  local n=unmarked_previous_env_refuses_a_new_environment; new_case $n; : > "$C/.env"
  DEPLOY_ENVIRONMENT=sto DEPLOY_TARGET=production refused $n 'installation without a \.environment file'
}

case_project_from_another_directory_is_refused() {
  local n=project_from_another_directory_is_refused; new_case $n; mkdir "$C/other"
  printf '%s\n' "$C" "$C/other" > "$C/ps.txt"
  refused $n "compose project nx from $C/other, not from $C\."
}
case_project_from_a_removed_directory_is_refused() {
  local n=project_from_a_removed_directory_is_refused; new_case $n; echo "$C/gone" > "$C/ps.txt"
  refused $n "compose project nx from $C/gone,"
}
case_unlisted_containers_are_refused() {
  local n=unlisted_containers_are_refused; new_case $n
  refused $n 'could not be listed' STUB_PS_FAIL=1
}

# The same directory under two names: the label of the containers and the deploy path are both resolved.
case_same_directory_through_a_link_passes() {
  local n=same_directory_through_a_link_passes; new_case $n; ln -s "$C" "$C.link"
  echo "$C.link" > "$C/ps.txt"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "linked label: exit $RC: $(cat "$C/err")"; return; }
  next_run; echo "$C" > "$C/ps.txt"
  DEPLOY_DIR="$C.link" run_deploy
  [ "$RC" = 0 ] || { fail $n "linked deploy path: exit $RC: $(cat "$C/err")"; return; }
  pass $n
}

case_environment_name_is_required_and_checked() {
  local n=environment_name_is_required_and_checked name long
  long="a$(printf '%032d' 0)"
  new_case $n
  for name in '' Sto 1sto -sto sto_a 'st o' 'sto/..' $'sto\nx' "$long"; do
    next_run
    ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" bash ./remote-deploy.sh "$C" 2.0.0 production "$name" >"$C/out" 2>"$C/err" </dev/null ) && RC=0 || RC=$?
    [ "$RC" = 2 ] || { fail $n "'$name': exit $RC"; return; }
    [ ! -e "$C/.environment" ] || { fail $n "'$name' was written"; return; }
    if grep -qvE '^logout ' "$C/docker.log"; then fail $n "'$name': docker was used"; return; fi
    check $n "files left" files_gone || return
  done
  next_run
  DEPLOY_ENVIRONMENT="${long%0}" run_deploy
  check $n "32 characters are refused only for the marker rule" has 'installation without a \.environment file' "$C/err" || return
  pass $n
}

case_public_key_of_this_start_is_printed() {
  local n=public_key_of_this_start_is_printed key; new_case $n
  key="$(printf '0123456789abcdef%.0s' 1 2 3 4)"
  printf 'Nx.Host listening on ws://*:57300/ws/ (ServerPublicKeyHex=%s)\n' "$key" > "$C/host.log"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "key" has "^Server public key: $key$" "$C/out" || return
  check $n "log of this start only" has '^logs --since 2026-01-02T03:04:05\.000000000Z cid-host$' "$C/docker.log" || return
  pass $n
}

case_no_public_key_fails_nothing() {
  local n=no_public_key_fails_nothing; new_case $n; echo 'nothing of interest' > "$C/host.log"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  if has 'Server public key' "$C/out"; then fail $n "a key was printed"; return; fi
  new_case ${n}_unreadable
  run_deploy STUB_HOST_LOG_FAIL=1
  [ "$RC" = 0 ] || { fail $n "unreadable log: exit $RC"; return; }
  check $n "success line" has '^Deployed version 2\.0\.0: healthy\.$' "$C/out" || return
  pass $n
}

# A first start that ends in an exception, then more lines from the starts after it than any tail of the script shows.
crash_log() {
  { echo 'System.Net.Sockets.SocketException (98): Address already in use'; seq -f 'later line %g' 1 500; } > "$C/host.log"
}

case_restarted_service_shows_its_first_start() {
  local n=restarted_service_shows_its_first_start; new_case $n; : > "$C/.env.previous"; crash_log
  run_deploy STUB_SCENARIO=crash_at_third_probe NX_GATE_ATTEMPTS=4
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "the exception is not shown" has '^System\.Net\.Sockets\.SocketException \(98\): Address already in use$' "$C/err" || return
  check $n "the log is not read from the deploy on" has '^logs --since [0-9]+ cid-host$' "$C/docker.log" || return
  check $n "the output has no bound" has '^later line 199$' "$C/err" || return
  [ "$(count '^later line 200$' "$C/err")" = 0 ] || { fail $n "more than 200 lines"; return; }
  [ "$(count '^logs .*cid-sidecar' "$C/docker.log")" = 0 ] || { fail $n "the log of a service without a restart was read"; return; }
  pass $n
}

case_restarted_logs_are_read_before_the_rollback() {
  local n=restarted_logs_are_read_before_the_rollback; new_case $n; crash_log
  run_deploy STUB_SCENARIO=restart_count_nonzero NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  local read second
  read="$(last_line '^logs --since [0-9]+ cid-host$' "$C/docker.log")"
  second="$(last_line ' up -d --remove-orphans' "$C/docker.log")"
  [ -n "$read" ] && [ "$read" -lt "$second" ] || { fail $n "log not read before the rollback"; return; }
  [ "$(count '^logs --since [0-9]+ cid-host$' "$C/docker.log")" = 1 ] || { fail $n "a healthy rollback printed it again"; return; }
  pass $n
}

case_restarted_third_party_service_is_named_and_its_log_is_not_read() {
  local n=restarted_third_party_service_is_named_and_its_log_is_not_read; new_case $n; : > "$C/.env.previous"; crash_log
  run_deploy STUB_SCENARIO=restarts_in_first_deploy NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "postgres is not named" has '^postgres was restarted since the deploy\. .*docker logs cid-postgres$' "$C/err" || return
  [ "$(count '^logs .*cid-postgres' "$C/docker.log")" = 0 ] || { fail $n "the log of postgres was read"; return; }
  pass $n
}

# ---- prompt 758: a server moves from PostgreSQL 17 to 18 ----
# on_17 <case>: a server whose data is still in the volume of 17.
on_17() { new_case "$1"; }
UPGRADE_CALLS=' postgres-upgrade-init (commit|back unserved)$|^copy |^stop cid-| stop -t 120 postgres$'
first_line() { grep -nE -- "$1" "$C/docker.log" | head -n1 | cut -d: -f1; }
started_ids() { grep -E '^start ' "$C/docker.log" | sed 's/^start //' | tr '\n' ' '; }
ALL_WRITERS='cid-host cid-sidecar cid-connector-zalo cid-connector-messenger cid-fcm cid-db-backup '

case_server_on_18_and_new_installation_take_the_short_way() {
  local n state
  for state in 18 empty; do
    n="server_on_18_and_new_installation_take_the_short_way_$state"; new_case "$n"
    run_deploy STUB_PG_STATE="$state"
    [ "$RC" = 0 ] || { fail "$n" "exit $RC: $(cat "$C/err")"; return; }
    if has "$UPGRADE_CALLS| rm -sf postgres\$" "$C/docker.log"; then fail "$n" "upgrade calls"; return; fi
    if has 'postgres17' "$C/docker.log"; then fail "$n" "ran on 17"; return; fi
    if [ "$state" = empty ] && has ' up -d --no-deps --no-recreate --wait postgres$' "$C/docker.log"; then fail "$n" "postgres started before the migration"; return; fi
    pass "$n"
  done
}

case_server_on_17_is_upgraded_in_order() {
  local n=server_on_17_is_upgraded_in_order; on_17 $n
  run_deploy STUB_PG_STATE=17
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  check $n "order of the calls" in_order ' postgres-upgrade-init state$' ' postgres-upgrade-init clean$' \
    'postgres17.yml .* up -d --no-deps --no-recreate --wait postgres$' ' pull$' '^wait cid-migrate-init$' \
    '^copy rehearsal$' '^wait cid-postgres-upgrade-init$' ' ps -q host$' '^stop cid-host ' '^copy final$' \
    'postgres17.yml .* stop -t 120 postgres$' ' postgres-upgrade-init commit$' ' up -d --no-deps --wait postgres$' \
    ' up -d --remove-orphans$' || return
  if grep -E ' up -d --no-deps --wait postgres$| up -d --remove-orphans$' "$C/docker.log" | grep -q postgres17; then fail $n "18 was started with the files of 17"; return; fi
  [ ! -e "$C/.postgres-upgrade-writers" ] || { fail $n "writers file left"; return; }
  [ ! -e "$C/copy.container" ] || { fail $n "copy container left"; return; }
  if has 'back unserved|^start ' "$C/docker.log"; then fail $n "went back"; return; fi
  if has 'STILL ON' "$C/out"; then fail $n "says it is on 17"; return; fi
  check $n "result is printed" has '^PostgreSQL 18 is running\.$' "$C/out" || return
  upgrade_files_gone $n || return
  pass $n
}

# upgrade_files_gone <case>: neither file of the upgrade stays beside .env.
upgrade_files_gone() {
  [ ! -e "$C/postgres-upgrade.log" ] && [ ! -e "$C/.postgres-upgrade-reason" ] || { fail "$1" "the files of the upgrade stayed"; return 1; }
}

# refused_rehearsal <case> <reason pattern> <env...>: nothing is stopped, the deploy finishes on 17 and says so last.
refused_rehearsal() {
  local n="$1" reason="$2"; shift 2; on_17 "$n"
  run_deploy STUB_PG_STATE=17 "$@"
  [ "$RC" = 0 ] || { fail "$n" "exit $RC: $(cat "$C/err")"; return 1; }
  if has '^stop cid-|^copy final$| postgres-upgrade-init commit$| stop -t 120 postgres$' "$C/docker.log"; then fail "$n" "something was stopped"; return 1; fi
  check "$n" "the last line" grep -qE "^PostgreSQL: this server is STILL ON PostgreSQL 17: .*$reason" <<<"$(tail -n1 "$C/out")" || return 1
  check "$n" "the stack stays on 17" grep -q postgres17 <<<"$(grep ' up -d --remove-orphans' "$C/docker.log")" || return 1
  check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return 1
  upgrade_files_gone "$n" || return 1
  pass "$n"
}
case_failed_rehearsal_finishes_on_17() {
  refused_rehearsal failed_rehearsal_finishes_on_17 'not enough disk' STUB_REHEARSAL_EXIT=1 STUB_COPY_MESSAGE='not enough disk: 9 MiB are needed.' || return
  check failed_rehearsal_finishes_on_17 "the copy is cleaned up" has ' postgres-upgrade-init clean$' "$C/docker.log"
}
# Only the lines of the servers say why: the deploy points at them and does not claim that time ran out.
case_rehearsal_that_fails_at_once_does_not_blame_the_limit() {
  local n=rehearsal_that_fails_at_once_does_not_blame_the_limit
  refused_rehearsal $n 'its messages are above' STUB_REHEARSAL_EXIT=1 STUB_COPY_MESSAGE='rehearsal copy failed. PostgreSQL 17 was only read.' || return
}
case_slow_rehearsal_finishes_on_17() {
  refused_rehearsal slow_rehearsal_finishes_on_17 'too close to the limit of 7 s' NX_POSTGRES_COPY_TIMEOUT=7 STUB_REHEARSAL_SECONDS=5
}
case_backup_image_without_pg_dump_18_stays_on_17() {
  local n=backup_image_without_pg_dump_18_stays_on_17; on_17 $n; backup_fragment
  run_deploy STUB_PG_STATE=17 STUB_DUMP_VERSION=17.6
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  if has '^copy |^stop cid-' "$C/docker.log"; then fail $n "a copy was made"; return; fi
  check $n "said last" grep -q '^PostgreSQL: this server is STILL ON PostgreSQL 17: .*no pg_dump 18' <<<"$(tail -n1 "$C/out")" || return
  pass $n
}

# failed_switch <case> <env...>: after the services were stopped, Nx goes back to 17 and the deploy fails.
failed_switch() {
  local n="$1"; shift; on_17 "$n"
  run_deploy STUB_PG_STATE=17 "$@"
  [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
  check "$n" "way back" in_order '^stop cid-host ' ' postgres-upgrade-init back unserved$' \
    'postgres17.yml .* up -d --no-deps --wait postgres$' '^start cid-host$' || return
  [ "$(started_ids)" = "$ALL_WRITERS" ] || { fail "$n" "started: $(started_ids)"; return; }
  [ ! -e "$C/.postgres-upgrade-writers" ] || { fail "$n" "writers file left"; return; }
  [ "$(cat "$C/pg.major")" = 17 ] || { fail "$n" "postgres is not on 17"; return; }
  if has ' up -d --remove-orphans' "$C/docker.log"; then fail "$n" "containers were replaced"; return; fi
  check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return
  check "$n" "message" has 'still up on the old version \(1\.0\.0\): the old version is serving again' "$C/err" || return
  check "$n" "result is printed" has '^The old version runs on PostgreSQL 17 again\.$' "$C/out" || return
  pass "$n"
}
case_failed_final_copy_goes_back() { failed_switch failed_final_copy_goes_back STUB_FINAL_EXIT=1; }
case_failed_commit_goes_back() { failed_switch failed_commit_goes_back STUB_COMMIT_FAIL=1; }
case_18_that_does_not_start_goes_back() { failed_switch 18_that_does_not_start_goes_back STUB_UP18_FAIL=1; }

case_failed_way_back_is_tried_again_and_keeps_the_writers() {
  local n=failed_way_back_is_tried_again_and_keeps_the_writers; on_17 $n
  run_deploy STUB_PG_STATE=17 STUB_FINAL_EXIT=1 STUB_BACK_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  [ "$(count ' back unserved$' "$C/docker.log")" = 2 ] || { fail $n "the exit trap did not try again"; return; }
  [ "$(wc -l < "$C/.postgres-upgrade-writers")" = 6 ] || { fail $n "writers file"; return; }
  check $n "message" has 'Going back to PostgreSQL 17 failed' "$C/out" || return
  check $n "says that Nx may be down" has 'Nx may be down, and its database may be on PostgreSQL 17 or 18' "$C/err" || return
  if has 'No container was replaced' "$C/err"; then fail $n "claims that nothing was replaced"; return; fi
  pass $n
}

case_unusable_volumes_are_refused() {
  local n state
  for state in lost damaged conflict ''; do
    n="unusable_volumes_are_refused_${state:-unreadable}"; new_case "$n"
    # No backup target: the guard does not depend on one.
    printf '%s\n' "${state:-nonsense}" > "$C/pg.state"
    run_deploy
    [ "$RC" = 1 ] || { fail "$n" "exit $RC"; return; }
    check "$n" "message" has 'hold no database that can be used safely' "$C/err" || return
    if has ' up -d| pull| rm -sf|^stop ' "$C/docker.log"; then fail "$n" "something was changed"; return; fi
    check "$n" ".env" cmp -s "$C/.env" "$C/.env.previous" || return
    pass "$n"
  done
}

case_leftover_copy_container_is_removed_first() {
  local n=leftover_copy_container_is_removed_first; new_case $n; : > "$C/copy.container"
  run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "removed before the state is read" in_order ' rm -sf postgres-upgrade-init$' ' postgres-upgrade-init state$' || return
  pass $n
}

writers_of_an_earlier_run() { printf 'host cid-host\nsidecar cid-sidecar\n' > "$C/.postgres-upgrade-writers"; }

case_writers_left_on_17_are_started_before_anything_else() {
  local n=writers_left_on_17_are_started_before_anything_else; on_17 $n; writers_of_an_earlier_run; backup_fragment
  # The Host is down: what a reboot in the middle of the copy leaves.
  run_deploy STUB_PG_STATE=17 STUB_SCENARIO=state_exited STUB_ROLLBACK_SCENARIO=state_exited STUB_PULL_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "service first" in_order ' back unserved$' '^start cid-host$' '^start cid-sidecar$' 'db-backup once' ' pull$' || return
  [ ! -e "$C/.postgres-upgrade-writers" ] || { fail $n "writers file left"; return; }
  pass $n
}

case_writers_file_beside_a_healthy_17_is_only_removed() {
  local n=writers_file_beside_a_healthy_17_is_only_removed; on_17 $n; writers_of_an_earlier_run
  run_deploy STUB_PG_STATE=17 STUB_REHEARSAL_EXIT=1
  [ "$RC" = 0 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  if has '^start | back unserved$' "$C/docker.log"; then fail $n "the way back ran"; return; fi
  [ ! -e "$C/.postgres-upgrade-writers" ] || { fail $n "writers file left"; return; }
  pass $n
}

# A reboot after the switch and before the new containers: 18 is started before the backup asks for it.
case_reboot_after_the_switch_goes_forward() {
  local backup n
  for backup in on off; do
    n="reboot_after_the_switch_goes_forward_backup_$backup"; new_case "$n"; writers_of_an_earlier_run
    [ "$backup" = off ] || backup_fragment
    # A 17 container that somebody left behind.
    echo 17 > "$C/pg.major"
    run_deploy STUB_PG_STATE=18
    [ "$RC" = 0 ] || { fail "$n" "exit $RC: $(cat "$C/err")"; return; }
    check "$n" "order" in_order ' rm -sf postgres$' ' up -d --no-deps --no-recreate --wait postgres$' '^start cid-host$' ' pull' || return
    if [ "$backup" = on ]; then check "$n" "backup after 18" in_order '^start cid-host$' 'db-backup once' || return; fi
    if has ' back unserved$|postgres17' "$C/docker.log"; then fail "$n" "went back"; return; fi
    [ ! -e "$C/.postgres-upgrade-writers" ] || { fail "$n" "writers file left"; return; }
    pass "$n"
  done
}

case_writers_file_stays_until_18_is_healthy() {
  local n=writers_file_stays_until_18_is_healthy; new_case $n; writers_of_an_earlier_run; echo 17 > "$C/pg.major"
  run_deploy STUB_PG_STATE=18 STUB_UP18_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  [ -e "$C/.postgres-upgrade-writers" ] || { fail $n "writers file gone"; return; }
  if has '^start ' "$C/docker.log"; then fail $n "started without a database"; return; fi
  pass $n
}

case_gate_failure_after_the_upgrade_rolls_back_on_18() {
  local n=gate_failure_after_the_upgrade_rolls_back_on_18; on_17 $n; backup_fragment
  # The configuration that is rolled back to has a backup target too.
  grep '^NX_BACKUP' "$C/.env.fragment" >> "$C/.env.previous"
  run_deploy STUB_PG_STATE=17 STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC: $(cat "$C/err")"; return; }
  check $n "rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  if has 'back unserved' "$C/docker.log"; then fail $n "went back to 17"; return; fi
  if grep ' up -d --remove-orphans' "$C/docker.log" | grep -q postgres17; then fail $n "the rollback runs on 17"; return; fi
  if has 'NO DAILY BACKUP' "$C/err"; then fail $n "warned although pg_dump is 18"; return; fi
  new_case ${n}_old_backup; backup_fragment
  grep '^NX_BACKUP' "$C/.env.fragment" >> "$C/.env.previous"
  run_deploy STUB_PG_STATE=18 STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1 STUB_DUMP_VERSION=17.6
  check $n "warning" has 'there is NO DAILY BACKUP' "$C/err" || return
  pass $n
}

# The connection goes away while Nx is down: the deploy goes on, and Nx serves without a second one.
case_lost_connection_during_the_final_copy_still_brings_nx_up() {
  local n=lost_connection_during_the_final_copy_still_brings_nx_up rc; on_17 $n
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" STUB_PG_STATE=17 STUB_FINAL_SECONDS=2 \
      bash ./remote-deploy.sh "$C" 2.0.0 staging staging 2>&1 </dev/null ) | sed '/Stopping the services now/q' > "$C/out"
  rc="${PIPESTATUS[0]}"
  [ "$rc" = 0 ] || { fail $n "exit $rc: $(cat "$C/postgres-upgrade.log")"; return; }
  check $n "the new version is up" has ' up -d --remove-orphans' "$C/docker.log" || return
  check $n "the rest is in the log" has '^Deployed version 2\.0\.0: healthy\.$' "$C/postgres-upgrade.log" || return
  check $n ".env" has "^NX_IMAGE_TAG='2\.0\.0'$" "$C/.env" || return
  check $n "files left" files_gone || return
  pass $n
}
case_lost_connection_during_a_failing_copy_goes_back() {
  local n=lost_connection_during_a_failing_copy_goes_back rc; on_17 $n
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" STUB_PG_STATE=17 STUB_FINAL_SECONDS=2 STUB_FINAL_EXIT=1 \
      bash ./remote-deploy.sh "$C" 2.0.0 staging staging 2>&1 </dev/null ) | sed '/Stopping the services now/q' > "$C/out"
  rc="${PIPESTATUS[0]}"
  [ "$rc" = 1 ] || { fail $n "exit $rc"; return; }
  [ "$(started_ids)" = "$ALL_WRITERS" ] || { fail $n "started: $(started_ids)"; return; }
  check $n ".env" cmp -s "$C/.env" "$C/.env.previous" || return
  pass $n
}

# signal_during_final_copy <signal>: the script gets the signal while the final copy runs.
signal_during_final_copy() {
  local pid waited=0
  ( cd "$C" && exec env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" STUB_PG_STATE=17 STUB_FINAL_SECONDS=3 \
      bash ./remote-deploy.sh "$C" 2.0.0 staging staging > "$C/out" 2>"$C/err" </dev/null ) &
  pid=$!
  until [ -e "$C/final.running" ]; do
    [ "$waited" -lt 600 ] || return 1
    /bin/sleep 0.1
    waited=$((waited + 1))
  done
  kill "-$1" "$pid"
  wait "$pid" 2>/dev/null
  RC=$?
}
case_terminated_during_the_final_copy_goes_back() {
  local n=terminated_during_the_final_copy_goes_back; on_17 $n
  signal_during_final_copy TERM || { fail $n "the final copy did not start"; return; }
  [ "$RC" != 0 ] || { fail $n "exit 0"; return; }
  [ "$(started_ids)" = "$ALL_WRITERS" ] || { fail $n "started: $(started_ids)"; return; }
  check $n "written to the log" has '^The old version runs on PostgreSQL 17 again\.$' "$C/postgres-upgrade.log" || return
  check $n ".env" cmp -s "$C/.env" "$C/.env.previous" || return
  pass $n
}
# No trap runs after kill -9: the next deploy brings the old version back first, then upgrades.
case_killed_during_the_final_copy_is_repaired_by_the_next_deploy() {
  local n=killed_during_the_final_copy_is_repaired_by_the_next_deploy; on_17 $n
  signal_during_final_copy KILL || { fail $n "the final copy did not start"; return; }
  [ -e "$C/.postgres-upgrade-writers" ] || { fail $n "no writers file"; return; }
  /bin/sleep 3
  rm -f "$C/.ghcr-login" "$C/final.running"; next_run; rm -f "$C/up.count"
  run_deploy STUB_PG_STATE=17 STUB_SCENARIO=state_exited STUB_ROLLBACK_SCENARIO=state_exited STUB_PULL_FAIL=1
  [ "$(started_ids)" = "$ALL_WRITERS" ] || { fail $n "started: $(started_ids)"; return; }
  next_run; rm -f "$C/up.count"
  run_deploy STUB_PG_STATE=17
  [ "$RC" = 0 ] || { fail $n "second deploy: exit $RC: $(cat "$C/err")"; return; }
  [ "$(cat "$C/pg.state")" = 18 ] || { fail $n "not on 18"; return; }
  pass $n
}

# The cases run several at once, each in a subshell and a folder of its own: most of their time is waiting. What a case
# prints is kept and shown in the order of the names. One that does not return 0, or ends without a verdict, is a failure too.
at_once="${NX_CASES_AT_ONCE:-8}"
mapfile -t cases < <(compgen -A function | grep '^case_')
mkdir -p "$ROOT/results"
for fn in "${cases[@]}"; do
  while [ "$(jobs -rp | wc -l)" -ge "$at_once" ]; do wait -n; done
  # The .status file is written only when the case comes back, so one that dies on the way leaves none.
  { "$fn"; echo "$?" > "$ROOT/results/$fn.status"; } > "$ROOT/results/$fn" 2>&1 &
done
wait

for fn in "${cases[@]}"; do
  cat "$ROOT/results/$fn"
  if grep -q '^FAIL ' "$ROOT/results/$fn"; then
    echo "FAIL in $fn"
    failures=$((failures + 1))
  elif [ "$(cat "$ROOT/results/$fn.status" 2>/dev/null)" != 0 ]; then
    fail "$fn" "did not end normally"
  elif ! grep -q '^ok ' "$ROOT/results/$fn"; then
    fail "$fn" "ended without a verdict"
  fi
done

if [ "$failures" -ne 0 ]; then
  echo "$failures case(s) failed" >&2
  exit 1
fi
echo "all deploy script cases passed"
