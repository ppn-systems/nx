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
echo "$*" >> "$STUB_LOG_DIR/docker.log"
phase_file="$STUB_LOG_DIR/up.count"
ups=0; [ -f "$phase_file" ] && ups="$(cat "$phase_file")"
scenario="${STUB_SCENARIO:-healthy}"
[ "$ups" -ge 2 ] && scenario="${STUB_ROLLBACK_SCENARIO:-healthy}"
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
  run) [ "$scenario" = healthz_curl_fails ] && exit 1; exit 0 ;;
  volume) [ -f "$STUB_LOG_DIR/volumes.txt" ] && cat "$STUB_LOG_DIR/volumes.txt"; exit 0 ;;
  inspect)
    case "$3" in
      *State.Status*) [ "$scenario" = state_exited ] && echo exited || echo running ;;
      *RestartCount*) [ "$scenario" = restart_count_nonzero ] && echo 3 || echo 0 ;;
      *Health*) [ "$scenario" = health_unhealthy ] && echo unhealthy || echo healthy ;;
    esac
    exit 0 ;;
  compose)
    if [ "$2" = version ]; then [ "${STUB_NO_DOCKER:-0}" = 1 ] && exit 127; echo "Docker Compose version v0.0.0-stub"; exit 0; fi
    case " $* " in
      *" run --rm --no-deps db-backup "*) [ "${STUB_BACKUP_FAIL:-0}" = 1 ] && exit 1; exit 0 ;;
      *" ps -q postgres"*) [ "${STUB_NO_POSTGRES:-0}" = 1 ] && exit 0; echo "cid-postgres"; exit 0 ;;
      *" up -d"*)
        echo $((ups + 1)) > "$phase_file"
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
      *" ps -q "*) echo "cid-${*##* }"; exit 0 ;;
      *" config --services"*) printf 'migrate-init\nhost\nsidecar\n'; exit 0 ;;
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

# run_deploy [VAR=value ...]: runs the real remote-deploy.sh (target staging unless DEPLOY_TARGET is set); sets RC; stdout/stderr in $C/out, $C/err.
run_deploy() {
  RC=0
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" "$@" bash ./remote-deploy.sh "$C" 2.0.0 "${DEPLOY_TARGET:-staging}" >"$C/out" 2>"$C/err" </dev/null ) || RC=$?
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
  [ "$(count ' up -d' "$C/docker.log")" = 2 ] || { fail "$n" "expected 2 up -d"; return; }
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
  # `ps -q migrate-init` prints nothing in the stub: the gate must skip *-init services.
  run_deploy NX_GATE_ATTEMPTS=1
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  pass $n
}

case_no_previous_tag() {
  local n=no_previous_tag; new_case $n; : > "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'No previous tag to roll back to\.' "$C/err" || return
  [ "$(count ' up -d' "$C/docker.log")" = 1 ] || { fail $n "second up -d"; return; }
  pass $n
}

case_previous_equals_version() {
  local n=previous_equals_version; new_case $n; printf "NX_IMAGE_TAG='2.0.0'\n" > "$C/.env.previous"
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'No previous tag to roll back to\.' "$C/err" || return
  [ "$(count ' up -d' "$C/docker.log")" = 1 ] || { fail $n "second up -d"; return; }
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
  first="$(grep -E ' up -d' "$C/docker.log" | sed -n 1p)"
  second="$(grep -E ' up -d' "$C/docker.log" | sed -n 2p)"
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
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" bash ./remote-deploy.sh "$C" 2.0.0 >"$C/out" 2>"$C/err" </dev/null ) && RC=0 || RC=$?
  [ "$RC" = 2 ] || { fail $n "missing target exit $RC"; return; }
  ( cd "$C" && env PATH="$BIN:$PATH" STUB_LOG_DIR="$C" bash ./remote-deploy.sh "$C" 2.0.0 prod >"$C/out" 2>"$C/err" </dev/null ) && RC=0 || RC=$?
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
  if grep 'profile backup' "$C/docker.log" | grep -qv 'profile backup rm -sf db-backup$'; then fail $n "backup profile enabled"; return; fi
  pass $n
}

case_staging_without_backup_target_skips_backup() {
  local n=staging_without_backup_target_skips_backup; new_case $n; run_deploy
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  # Only the cleanup `rm -sf db-backup` may mention it: never pulled, run or started.
  if has 'pull db-backup|db-backup once|up -d.*backup' "$C/docker.log"; then fail $n "db-backup pulled/run"; return; fi
  if grep 'profile backup' "$C/docker.log" | grep -qv 'profile backup rm -sf db-backup$'; then fail $n "backup profile enabled"; return; fi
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
  up="$(grep -nE ' up -d' "$C/docker.log" | head -n1 | cut -d: -f1)"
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
  if has ' (pull$|up -d)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
  if has 'Rolling back' "$C/err"; then fail $n "rollback ran"; return; fi
  check $n "files left" files_gone || return
  pass $n
}

case_predeploy_backup_skipped_on_fresh_host() {
  local n=predeploy_backup_skipped_on_fresh_host; new_case $n; backup_fragment
  DEPLOY_TARGET=production run_deploy STUB_NO_POSTGRES=1
  [ "$RC" = 0 ] || { fail $n "exit $RC"; return; }
  check $n "log" has 'no database yet, skipping pre-deploy backup' "$C/out" || return
  if has 'db-backup once' "$C/docker.log"; then fail $n "backup ran"; return; fi
  new_case ${n}_stopped; backup_fragment; echo 'nx_nx_postgres_data' > "$C/volumes.txt"
  DEPLOY_TARGET=production run_deploy STUB_NO_POSTGRES=1
  [ "$RC" = 1 ] || { fail $n "stopped postgres with a volume must fail, exit $RC"; return; }
  if has ' (pull$|up -d)' "$C/docker.log"; then fail $n "pull/up ran"; return; fi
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
first_up() { grep -E ' up -d' "$C/docker.log" | sed -n 1p; }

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
  second="$(grep -E ' up -d' "$C/docker.log" | sed -n 2p)"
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
  check $n "limit of compose up" has '^900 docker compose .* up -d' "$C/timeout.log" || return
  if has 'stop migrate-init' "$C/docker.log"; then fail $n "migrate-init stopped without a time out"; return; fi
  pass $n
}

case_up_timeout_stops_migration_before_rollback() {
  local n=up_timeout_stops_migration_before_rollback; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "rollback" has 'Rolling back to 1\.0\.0' "$C/err" || return
  local first stop second
  first="$(grep -nE ' up -d' "$C/docker.log" | sed -n 1p | cut -d: -f1)"
  stop="$(grep -nE ' stop migrate-init$' "$C/docker.log" | head -n1 | cut -d: -f1)"
  second="$(grep -nE ' up -d' "$C/docker.log" | sed -n 2p | cut -d: -f1)"
  [ -n "$stop" ] || { fail $n "migrate-init not stopped"; return; }
  [ -n "$second" ] && [ "$first" -lt "$stop" ] && [ "$stop" -lt "$second" ] || { fail $n "stop is not between the two up -d"; return; }
  pass $n
}

case_up_timeout_without_a_stop_does_not_roll_back() {
  local n=up_timeout_without_a_stop_does_not_roll_back; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1 STUB_STOP_FAIL=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "message" has 'not rolling back' "$C/err" || return
  [ "$(count ' up -d' "$C/docker.log")" = 1 ] || { fail $n "an old server was started"; return; }
  check $n "files left" files_gone || return
  pass $n
}

case_hanging_stop_does_not_roll_back() {
  local n=hanging_stop_does_not_roll_back; new_case $n
  run_deploy STUB_UP_HANGS=1 NX_DEPLOY_UP_TIMEOUT=1 STUB_STOP_HANGS=1 STUB_SHORT_LIMITS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "limit of compose stop" has '^60 docker compose .* stop migrate-init$' "$C/timeout.log" || return
  check $n "message" has 'not rolling back' "$C/err" || return
  [ "$(count ' up -d' "$C/docker.log")" = 1 ] || { fail $n "an old server was started"; return; }
  pass $n
}

case_migration_log_is_printed_before_rollback() {
  local n=migration_log_is_printed_before_rollback; new_case $n
  run_deploy STUB_SCENARIO=state_exited NX_GATE_ATTEMPTS=1
  [ "$RC" = 1 ] || { fail $n "exit $RC"; return; }
  check $n "log line in the output" has '^MIGRATE-INIT-LOG-LINE$' "$C/err" || return
  local logs second
  logs="$(last_line ' logs --tail=50 migrate-init$' "$C/docker.log")"
  second="$(grep -nE ' up -d' "$C/docker.log" | sed -n 2p | cut -d: -f1)"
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
  local n=job_limit_holds_backup_and_two_ups job backup up
  job="$(sed -n 's/^ *timeout-minutes: *\([0-9]*\).*/\1/p' "$SRC/../.github/workflows/deploy.yml")"
  backup="$(sed -n 's/.*&& timeout \([0-9]*\) .*/\1/p' "$SRC/remote-deploy.sh")"
  up="$(sed -n 's/^up_timeout="${NX_DEPLOY_UP_TIMEOUT:-\([0-9]*\)}"$/\1/p' "$SRC/remote-deploy.sh")"
  [ -n "$job" ] && [ -n "$backup" ] && [ -n "$up" ] || { fail $n "limits not found (job=$job backup=$backup up=$up)"; return; }
  # Five minutes for the pulls and the two health gates.
  [ $((job * 60)) -ge $((backup + 2 * up + 300)) ] || { fail $n "job ${job}min cannot hold backup ${backup}s and 2 x ${up}s"; return; }
  pass $n
}

for fn in $(compgen -A function | grep '^case_'); do "$fn"; done

if [ "$failures" -ne 0 ]; then
  echo "$failures case(s) failed" >&2
  exit 1
fi
echo "all deploy script cases passed"
