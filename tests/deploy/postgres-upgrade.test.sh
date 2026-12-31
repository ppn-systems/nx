#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# The decisions of deploy/postgres/upgrade.sh on plain directories: state, start, commit, back and the removal of old
# data. No server: the real copy from 17 to 18 runs in host-smoke.sh. Usage: bash tests/deploy/postgres-upgrade.test.sh
set -euo pipefail
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

UPGRADE="$REPO_ROOT/deploy/postgres/upgrade.sh"

# volumes: a fresh pair of volumes and stubs of the server's programs.
volumes() {
  new_sandbox
  OLD="$SANDBOX/old"
  NEW="$SANDBOX/new"
  DATA="$NEW/18/docker"
  mkdir -p "$OLD" "$NEW"
  # What the server sees of the volumes when it starts.
  cat > "$SANDBOX/bin/docker-entrypoint.sh" <<'STUB'
#!/usr/bin/env bash
{ echo "started $*"; [ -e "$NX_UPGRADE_NEW/.nx-served" ] && echo served; [ -s "$NX_UPGRADE_OLD/PG_VERSION" ] && echo blocked; } >> "$SANDBOX/calls.log"
STUB
  # Enough of a server 17 for copy to go as far as it is let to.
  cat > "$SANDBOX/bin/psql" <<'STUB'
#!/usr/bin/env bash
echo "psql" >> "$SANDBOX/calls.log"
case "${!#}" in
  *server_version_num*) echo 17 ;;
  *pg_database_size*) echo 100 ;;
  *pg_stat_activity*) echo 0 ;;
esac
STUB
  cat > "$SANDBOX/bin/docker-enforce-initdb.sh" <<'STUB'
#!/usr/bin/env bash
exit 1
STUB
  chmod +x "$SANDBOX/bin/docker-entrypoint.sh" "$SANDBOX/bin/psql" "$SANDBOX/bin/docker-enforce-initdb.sh"
}

# up <command...>: runs upgrade.sh on the volumes; sets RC and OUT (stdout) and ERR.
up() {
  RC=0
  OUT="$(env NX_UPGRADE_OLD="$OLD" NX_UPGRADE_NEW="$NEW" PGDATA="$DATA" POSTGRES_PASSWORD=x ${NOW:+NX_TEST_NOW="$NOW"} \
    bash "$UPGRADE" "$@" 2>"$SANDBOX/err")" || RC=$?
  ERR="$(cat "$SANDBOX/err")"
}
state_is() { up state; assert_eq "$RC:$OUT" "0:$1" "state"; }

cluster_17() { mkdir -p "$OLD/global"; echo 17 > "$OLD/PG_VERSION"; echo "CONTROL-17" > "$OLD/global/pg_control"; echo rows > "$OLD/base"; }
cluster_18() { mkdir -p "$DATA"; echo 18 > "$DATA/PG_VERSION"; echo "${1:-rows of 18}" > "$DATA/base"; }
# A server that was switched and whose 18 has served.
upgraded() { cluster_17; cluster_18; touch "$NEW/.nx-verified"; up commit; assert_eq "$RC" 0 "commit"; up start; assert_eq "$RC" 0 "start: $ERR"; }
started() { grep -c '^started ' "$SANDBOX/calls.log" || true; }

t_states_of_the_two_volumes() {
  volumes; state_is empty
  cluster_18; state_is 18
  cluster_17; state_is 17
  rm "$OLD/global/pg_control"; state_is damaged
  mv "$OLD/base" "$OLD/global/pg_control.moved-to-18"; state_is 18
  rm -r "$NEW/18"; state_is lost
}

t_start_refuses_without_changing_a_byte() {
  volumes
  local before
  cluster_17
  for _ in 17 conflict lost damaged; do
    case "$_" in
      conflict) touch "$NEW/.nx-served" ;;
      lost) rm -f "$NEW/.nx-served"; mv "$OLD/global/pg_control" "$OLD/global/pg_control.moved-to-18" ;;
      damaged) rm "$OLD/global/pg_control.moved-to-18" ;;
    esac
    before="$(find "$OLD" "$NEW" -type f -exec md5sum {} + | sort)"
    up start
    assert_eq "$RC" 1 "start in state $_"
    assert_eq "$(find "$OLD" "$NEW" -type f -exec md5sum {} + | sort)" "$before" "files in state $_"
  done
  assert_eq "$(started)" 0 "a server was started"
}

# Before 18 first serves, 17 can no longer initialise in the old volume, also when somebody runs compose by hand.
t_start_of_a_new_installation_leaves_a_tombstone_first() {
  volumes; up start
  assert_eq "$RC" 0 "start: $ERR"
  assert_eq "$(paste -sd' ' "$SANDBOX/calls.log")" "started postgres served blocked" "order"
  assert_eq "$(cat "$OLD/global/pg_control.moved-to-18")" nx:new-installation "tombstone"
  [ ! -e "$OLD/global/pg_control" ] || fail "a control file"
  # An initialisation that did not finish is not a lost database.
  state_is empty
  cluster_18; state_is 18
  up start; assert_eq "$RC" 0 "second start"
}

t_start_on_an_emptied_old_volume_leaves_a_tombstone() {
  volumes; cluster_18; up start
  assert_eq "$RC" 0 "start: $ERR"
  assert_eq "$(cat "$OLD/global/pg_control.moved-to-18")" nx:dropped "tombstone"
  state_is 18
  rm -r "$NEW/18"; state_is lost
}

# Somebody starts the old compose file on an emptied old volume: 17 initialises there while 18 holds live data.
t_a_served_18_is_never_deleted() {
  volumes; cluster_18 "live data"; up start; rm -r "$OLD"; mkdir -p "$OLD"; cluster_17
  state_is conflict
  for command in "copy final" "copy rehearsal" clean commit "back" "back unserved" drop-old; do
    # shellcheck disable=SC2086 # the command and its argument
    up $command
    assert_eq "$(cat "$DATA/base" 2>/dev/null || echo gone)" "live data" "after $command"
  done
}

t_commit_needs_a_fresh_copy_and_a_stopped_17() {
  volumes; cluster_17; cluster_18
  up commit; assert_eq "$RC" 1 "without a compared copy"
  touch -d '20 minutes ago' "$NEW/.nx-verified"
  up commit; assert_eq "$RC" 1 "with an old one"
  touch "$NEW/.nx-verified"; : > "$OLD/postmaster.pid"
  up commit; assert_eq "$RC" 1 "while 17 runs"
  state_is 17
  rm "$OLD/postmaster.pid"; up commit; assert_eq "$RC" 0 "commit: $ERR"
  state_is 18
  assert_eq "$(cat "$OLD/global/pg_control.moved-to-18")" CONTROL-17 "the control file is moved, not replaced"
}

# A slow disk must not fail a finished copy while the new server stops.
t_copy_gives_the_new_server_time_to_stop() {
  volumes; cluster_17
  cat > "$SANDBOX/bin/docker-enforce-initdb.sh" <<'STUB'
#!/usr/bin/env bash
echo "PGCTLTIMEOUT=${PGCTLTIMEOUT:-unset}" >> "$SANDBOX/calls.log"
STUB
  cat > "$SANDBOX/bin/install" <<'STUB'
#!/usr/bin/env bash
exit 0
STUB
  chmod +x "$SANDBOX/bin/install"
  # The hook is written to a directory of the image.
  sed "s|/docker-entrypoint-initdb.d/|$SANDBOX/|g" "$UPGRADE" > "$SANDBOX/upgrade.sh"
  UPGRADE="$SANDBOX/upgrade.sh" up copy final
  assert_eq "$RC" 0 "copy: $ERR"
  assert_contains "$(cat "$SANDBOX/calls.log")" "PGCTLTIMEOUT=900" "the time pg_ctl waits"
}

# The restore ends with a CHECKPOINT, so that stopping the new server has little left to write.
t_restore_ends_with_a_checkpoint() {
  volumes
  local program
  for program in pg_dumpall pg_dump pg_restore; do
    printf '#!/usr/bin/env bash\nexit 0\n' > "$SANDBOX/bin/$program"
    chmod +x "$SANDBOX/bin/$program"
  done
  cat > "$SANDBOX/bin/psql" <<'STUB'
#!/usr/bin/env bash
echo "psql ${!#}" >> "$SANDBOX/calls.log"
cat > /dev/null
STUB
  RC=0
  env POSTGRES_PASSWORD=x bash "$UPGRADE" restore final > "$SANDBOX/out" 2>&1 3>&1 < /dev/null || RC=$?
  assert_eq "$RC" 0 "restore: $(cat "$SANDBOX/out")"
  assert_eq "$(grep '^psql ' "$SANDBOX/calls.log" | tail -n1)" "psql CHECKPOINT" "the last statement"
}

t_back_after_18_served_sets_its_data_aside() {
  volumes; upgraded; up back
  assert_eq "$RC" 0 "back: $ERR"
  state_is 17
  local aside=("$NEW"/18.aside-*)
  assert_eq "$(cat "${aside[0]}/data/base")" "rows of 18" "the data of 18"
  # The image refuses the initdb of the next upgrade while any $NEW/*/docker holds a database.
  assert_eq "$(find "$NEW" -path "$NEW/*/docker/PG_VERSION")" "" "what the image takes for a database"
  # The next upgrade's clean-up and copy leave it alone.
  up clean; cat "${aside[0]}/data/base" >/dev/null || fail "clean removed it"
  up copy rehearsal; cat "${aside[0]}/data/base" >/dev/null || fail "copy removed it"
}

t_back_unserved_leaves_the_copy_for_the_next_one() {
  volumes; upgraded; up back unserved
  assert_eq "$RC" 0 "back: $ERR"
  state_is 17
  [ -d "$DATA" ] && [ -z "$(find "$NEW" -maxdepth 1 -name '18.aside-*')" ] || fail "set aside"
  up clean; assert_file_missing "$NEW/18" "clean keeps a copy that never served"
}

# Each point at which `back` can be cut off: running it again arrives at 17.
t_back_can_be_repeated_after_every_step() {
  local step
  for step in aside unmarked "done"; do
    volumes; upgraded
    mkdir "$NEW/18.aside-1"; mv "$DATA" "$NEW/18.aside-1/data"
    [ "$step" = aside ] || rm "$NEW/.nx-served"
    [ "$step" != "done" ] || mv "$OLD/global/pg_control.moved-to-18" "$OLD/global/pg_control"
    up back
    assert_eq "$RC" 0 "back after $step: $ERR"
    state_is 17
  done
}

t_back_refuses_where_there_is_no_17() {
  volumes; up start
  up back; assert_eq "$RC" 1 "new installation"
  cluster_18; up back; assert_eq "$RC" 1 "new installation with data"
  [ -s "$DATA/PG_VERSION" ] || fail "the data was moved"
}

t_drop_old_removes_only_switched_data_and_keeps_17_out() {
  volumes; cluster_17; cluster_18
  up drop-old; assert_eq "$RC" 1 "in state 17"
  touch "$NEW/.nx-verified"; up commit
  up drop-old; assert_eq "$RC" 1 "before 18 has served"
  assert_eq "$(cat "$OLD/base")" rows "still there"
  up start
  up drop-old; assert_eq "$RC" 0 "drop-old: $ERR"
  assert_eq "$(find "$OLD" -type f | sed "s|$OLD/||" | sort | paste -sd' ')" "PG_VERSION global/pg_control.moved-to-18" "what is left"
  assert_eq "$(cat "$OLD/global/pg_control.moved-to-18")" nx:dropped "tombstone"
  state_is 18
  up drop-old; assert_eq "$RC" 1 "a second time"
}

t_old_data_is_reminded_of_after_14_days() {
  volumes; upgraded
  up state; assert_eq "$ERR" "" "right after the switch"
  NOW="$(($(date +%s) + 15 * 86400))" up state
  assert_eq "$OUT" 18 "state"
  assert_contains "$ERR" "run --rm --no-deps postgres-upgrade-init drop-old" "reminder"
  up drop-old
  NOW="$(($(date +%s) + 15 * 86400))" up state
  assert_eq "$ERR" "" "a tombstone is no old data"
  up back; assert_eq "$RC" 1 "nothing to go back to"
  mkdir -p "$NEW/18.aside-1"
  NOW="$(($(date +%s) + 15 * 86400))" up state
  assert_contains "$ERR" "drop-aside" "reminder of a copy set aside"
  up drop-aside; assert_file_missing "$NEW/18.aside-1"
  [ -s "$DATA/PG_VERSION" ] || fail "the database was removed"
}

run_tests
