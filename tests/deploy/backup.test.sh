#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Tests for deploy/backup/backup.sh. Usage: bash tests/deploy/backup.test.sh
set -uo pipefail
# shellcheck source=lib.sh
. "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

# load_functions: source backup.sh without running it (pure functions only).
load_functions() { NX_BACKUP_SOURCE_ONLY=1 . "$BACKUP_SH"; }

# Fixture: one key per day at 02:00:00, N days ending 2026-12-18.
daily_keys() { # daily_keys <count> [prefix]
  local i d
  for ((i = 0; i < $1; i++)); do
    d="$(date -u -d "2026-12-18 - $i days" +%Y%m%d)"
    printf '%snx-%sT020000Z.dump.age\n' "${2:-nx/db/scheduled/}" "$d"
  done
}

epoch_day() { echo $(( $(date -u -d "${1:0:4}-${1:4:2}-${1:6:2}" +%s) / 86400 )); }

t_retention_keeps_7_daily_4_weekly_6_monthly() {
  load_functions
  export NX_BACKUP_KEEP_DAILY=7 NX_BACKUP_KEEP_WEEKLY=4 NX_BACKUP_KEEP_MONTHLY=6
  local all deleted expected i day week month n_week=0 n_month=0 last_week="" last_month=""
  all="$(daily_keys 150)"
  deleted="$(printf '%s\n' "$all" | select_deletions scheduled)"
  # Expected kept set, derived independently from the fixture (newest first).
  expected=""
  i=0
  declare -A seen_week=() seen_month=()
  while IFS= read -r key; do
    day="$(sed -E 's/.*nx-([0-9]{8})T.*/\1/' <<<"$key")"
    keep=0
    [ "$i" -lt 7 ] && keep=1
    week="$(( $(epoch_day "$day") / 7 ))"
    month="${day:0:6}"
    if [ -z "${seen_week[$week]:-}" ]; then seen_week[$week]=1; n_week=$((n_week + 1)); [ "$n_week" -le 4 ] && keep=1; fi
    if [ -z "${seen_month[$month]:-}" ]; then seen_month[$month]=1; n_month=$((n_month + 1)); [ "$n_month" -le 6 ] && keep=1; fi
    [ "$keep" = 1 ] && expected="$expected$key"$'\n'
    i=$((i + 1))
  done <<<"$all"
  expected="$(printf '%s' "$expected" | sed '/^$/d' | LC_ALL=C sort)"
  local kept
  kept="$(LC_ALL=C sort <(printf '%s\n' "$all") <(printf '%s\n' "$deleted") <(printf '%s\n' "$deleted") | uniq -u)"
  assert_eq "$kept" "$expected" "kept set"
  local n
  n="$(printf '%s\n' "$kept" | grep -c .)"
  [ "$n" -ge 10 ] && [ "$n" -le 17 ] || fail "kept count $n outside 7..17"
  assert_contains "$kept" "nx-20261218T020000Z" "newest survives"
  assert_not_contains "$deleted" "nx-20261218T020000Z" "newest not deleted"
  # The first (newest) key of each of the 6 months is kept: Dec..Jul.
  for m in 202612 202611 202610 202609 202608 202607; do
    printf '%s\n' "$kept" | grep -q "nx-${m}[0-9]*T" || fail "month $m has no kept key"
  done
}

t_retention_never_deletes_newest() {
  load_functions
  export NX_BACKUP_KEEP_DAILY=1 NX_BACKUP_KEEP_WEEKLY=0 NX_BACKUP_KEEP_MONTHLY=0
  local deleted
  deleted="$(daily_keys 30 | select_deletions scheduled)"
  assert_not_contains "$deleted" "nx-20261218T020000Z"
  assert_eq "$(printf '%s\n' "$deleted" | grep -c .)" 29 "everything else"
  # Even a (defensive) zero daily keeps the newest.
  export NX_BACKUP_KEEP_DAILY=0
  deleted="$(daily_keys 3 | select_deletions scheduled)"
  assert_not_contains "$deleted" "nx-20261218T020000Z"
}

t_retention_ignores_unrecognised_keys() {
  load_functions
  export NX_BACKUP_KEEP_DAILY=1 NX_BACKUP_KEEP_WEEKLY=0 NX_BACKUP_KEEP_MONTHLY=0
  local out
  out="$(printf '%s\n' nx/db/scheduled/notes.txt nx/db/scheduled/nx-bad.dump.age nx/db/scheduled/nx-20261218T020000Z.dump.age.bak nx/db/scheduled/ | select_deletions scheduled)"
  assert_eq "$out" "" "nothing recognised, nothing printed"
  out="$(printf '%s\n' nx/db/scheduled/notes.txt nx/db/scheduled/nx-20261201T020000Z.dump.age nx/db/scheduled/nx-20261202T020000Z.dump.age | select_deletions scheduled)"
  assert_eq "$out" "nx/db/scheduled/nx-20261201T020000Z.dump.age" "only the recognised old key"
}

t_retention_empty_listing_deletes_nothing() {
  load_functions
  assert_eq "$(printf '' | select_deletions scheduled)" ""
  assert_eq "$(printf '\n\n' | select_deletions predeploy)" ""
}

t_retention_zero_monthly_keeps_only_daily_and_weekly() {
  load_functions
  export NX_BACKUP_KEEP_DAILY=7 NX_BACKUP_KEEP_WEEKLY=4 NX_BACKUP_KEEP_MONTHLY=0
  local all deleted kept n
  all="$(daily_keys 150)"
  deleted="$(printf '%s\n' "$all" | select_deletions scheduled)"
  kept="$(LC_ALL=C sort <(printf '%s\n' "$all") <(printf '%s\n' "$deleted") <(printf '%s\n' "$deleted") | uniq -u)"
  n="$(printf '%s\n' "$kept" | grep -c .)"
  [ "$n" -ge 8 ] && [ "$n" -le 11 ] || fail "7 daily + 4 weekly minus overlap, got $n"
  assert_not_contains "$kept" "nx-202610" "no monthly tier survivors from October"
}

t_retention_predeploy_keeps_newest_3() {
  load_functions
  export NX_BACKUP_KEEP_PREDEPLOY=3
  local keys deleted
  keys="$(printf 'nx/db/predeploy/nx-2026121%dT010000Z-1.%d.0.dump.age\n' 1 1 2 2 3 3 4 4 5 5 6 6 7 7)"
  deleted="$(printf '%s\n' "$keys" | select_deletions predeploy)"
  assert_eq "$(printf '%s\n' "$deleted" | grep -c .)" 4
  assert_not_contains "$deleted" "nx-20261217T"
  assert_not_contains "$deleted" "nx-20261216T"
  assert_not_contains "$deleted" "nx-20261215T"
  assert_contains "$deleted" "nx-20261211T"
}

t_seconds_until_wraps_past_midnight() {
  load_functions
  local base=1766016000 # 2025-12-18T00:00:00Z
  [ "$(date -u -d @$base +%H:%M)" = "00:00" ] || fail "fixture epoch is not midnight"
  assert_eq "$(seconds_until 19:00 $((base + 3600)))" 64800 "same day"
  assert_eq "$(seconds_until 19:00 $((base + 68400)))" 86400 "exactly at the time waits a full day"
  assert_eq "$(seconds_until 02:00 $((base + 82800)))" 10800 "wraps past midnight"
  assert_eq "$(seconds_until 19:00 $((base + 68399)))" 1 "one second before"
  local v
  for hhmm in 00:00 12:34 23:59; do
    for now in $base $((base + 1)) $((base + 45296)) $((base + 86399)); do
      v="$(seconds_until $hhmm $now)"
      [ "$v" -ge 1 ] && [ "$v" -le 86400 ] || fail "out of bounds $v"
    done
  done
}

t_cycle_success_uploads_one_object_and_leaves_spool_empty() {
  new_sandbox; backup_env
  run_backup once scheduled
  assert_eq "$RC" 0 "exit"
  local objs
  objs="$(s3_objects | grep '/db/scheduled/')"
  assert_eq "$(printf '%s\n' "$objs" | grep -c .)" 1 "one db object"
  printf '%s\n' "$objs" | grep -Eq 'nx/db/scheduled/nx-[0-9]{8}T[0-9]{6}Z\.dump\.age$' || fail "key shape"
  case "$(cat "$objs")" in AGE:*) ;; *) fail "stored content not encrypted" ;; esac
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
  # No file anywhere holds FAKEDUMP without the AGE: prefix.
  local f
  while IFS= read -r f; do
    if grep -q FAKEDUMP "$f" && ! grep -q '^AGE:FAKEDUMP' "$f"; then fail "plaintext in $f"; fi
  done < <(find "$SANDBOX" -type f -not -path "$SANDBOX/bin/*")
  assert_contains "$OUT" "backup: SUCCESS kind=db-scheduled"
}

t_cycle_pg_dump_failure_uploads_nothing_and_exits_1() {
  new_sandbox; backup_env
  STUB_PG_DUMP_RC=3 run_backup once scheduled
  assert_eq "$RC" 1
  assert_contains "$OUT" "backup: FAILURE pg_dump rc=3"
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
  assert_eq "$(s3_objects | grep -cv '/erasure-journal/')" 0 "no dump and no identity archive uploaded"
}

t_cycle_age_failure_uploads_nothing_and_leaves_no_plaintext() {
  new_sandbox; backup_env
  STUB_AGE_RC=1 run_backup once scheduled
  assert_eq "$RC" 1
  assert_contains "$OUT" "backup: FAILURE age rc=1"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "aws s3 cp"
  local f
  while IFS= read -r f; do
    if grep -q FAKEDUMP "$f" && ! grep -q '^AGE:' "$f"; then fail "plaintext in $f"; fi
  done < <(find "$SANDBOX" -type f -not -path "$SANDBOX/bin/*")
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
}

t_cycle_age_failure_with_ignored_sigpipe_still_reports_age() {
  new_sandbox; backup_env
  RC=0
  OUT="$(trap '' PIPE; STUB_AGE_RC=1 STUB_PG_DUMP_DELAY=0.3 bash "$BACKUP_SH" once scheduled 2>&1)" || RC=$?
  assert_eq "$RC" 1
  assert_contains "$OUT" "backup: FAILURE age rc=1"
  assert_not_contains "$OUT" "FAILURE pg_dump"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "aws s3 cp"
  local f
  while IFS= read -r f; do
    if grep -q FAKEDUMP "$f" && ! grep -q '^AGE:' "$f"; then fail "plaintext in $f"; fi
  done < <(find "$SANDBOX" -type f -not -path "$SANDBOX/bin/*")
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
}

t_cycle_upload_failure_exits_1_removes_spool_and_skips_retention() {
  new_sandbox; backup_env
  STUB_AWS_FAIL=cp run_backup once scheduled
  assert_eq "$RC" 1
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "aws s3 rm"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "list-objects-v2"
}

t_cycle_size_mismatch_is_failure() {
  new_sandbox; backup_env
  STUB_AWS_SIZE_LIE=1 run_backup once scheduled
  assert_eq "$RC" 1
  assert_contains "$OUT" "backup: FAILURE upload verification"
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
}

t_retention_failure_does_not_fail_the_backup() {
  new_sandbox; backup_env
  STUB_AWS_FAIL=list run_backup once scheduled
  assert_eq "$RC" 0
  assert_contains "$OUT" "retention FAILED"
  assert_contains "$OUT" "backup: SUCCESS kind=db-scheduled"
}

t_missing_recipient_exits_before_dumping() {
  new_sandbox; backup_env
  NX_BACKUP_AGE_RECIPIENT= run_backup once scheduled
  [ "$RC" != 0 ] || fail "should fail"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "pg_dump"
  assert_contains "$OUT" "NX_BACKUP_AGE_RECIPIENT"
}

t_invalid_label_exits_2() {
  new_sandbox; backup_env
  run_backup once weekly
  assert_eq "$RC" 2
  run_backup once
  assert_eq "$RC" 2
  run_backup once 'predeploy-../x'
  assert_eq "$RC" 2
  run_backup bogus
  assert_eq "$RC" 2
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "pg_dump"
}

t_logs_never_contain_secrets_or_bucket_or_endpoint() {
  new_sandbox; backup_env
  local all="" scenario
  run_backup once scheduled; all="$all$OUT"
  STUB_PG_DUMP_RC=2 run_backup once scheduled; all="$all$OUT"
  STUB_AWS_FAIL=cp run_backup once scheduled; all="$all$OUT"
  STUB_AWS_SIZE_LIE=1 run_backup once predeploy-1.2.3; all="$all$OUT"
  STUB_AWS_FAIL=list run_backup once scheduled; all="$all$OUT"
  NX_BACKUP_AGE_RECIPIENT= run_backup once scheduled; all="$all$OUT"
  for scenario in SENTINEL-BUCKET SENTINEL-AK SENTINEL-SK SENTINEL-PW sentinel.invalid age1example; do
    assert_not_contains "$all" "$scenario" "leak of $scenario"
  done
}

t_predeploy_label_uses_predeploy_prefix() {
  new_sandbox; backup_env
  run_backup once predeploy-1.2.3
  assert_eq "$RC" 0
  local objs
  objs="$(s3_objects)"
  printf '%s\n' "$objs" | grep -Eq 'nx/db/predeploy/nx-[0-9]{8}T[0-9]{6}Z-1\.2\.3\.dump\.age$' || fail "predeploy key: $objs"
  assert_not_contains "$objs" "/db/scheduled/"
}

t_identity_archive_is_encrypted_and_uploaded_on_scheduled_only() {
  new_sandbox; backup_env
  printf 'SENTINEL-IDENTITY' > "$SANDBOX/identity/host.cert"
  run_backup once scheduled
  assert_eq "$RC" 0
  local idobj
  idobj="$(s3_objects | grep '/identity/scheduled/')"
  printf '%s\n' "$idobj" | grep -Eq 'nx/identity/scheduled/nx-[0-9]{8}T[0-9]{6}Z\.tar\.age$' || fail "identity key"
  case "$(head -c 4 "$idobj")" in AGE:) ;; *) fail "identity not encrypted" ;; esac
  # The sentinel is inside the tar stream, which the stub age prefixes; the stored object is never the bare tar.
  if tar -tf "$idobj" >/dev/null 2>&1; then fail "identity stored as bare tar"; fi
  rm -rf "$SANDBOX/s3"; mkdir -p "$SANDBOX/s3"
  run_backup once predeploy-9.9.9
  assert_eq "$RC" 0
  assert_not_contains "$(s3_objects)" "/identity/"
}

t_identity_volume_that_cannot_be_listed_is_a_failure() {
  new_sandbox; backup_env
  printf 'SENTINEL-IDENTITY' > "$SANDBOX/identity/host.cert"
  # A stub, because these tests may run as root, whom no directory mode stops.
  cat > "$SANDBOX/bin/ls" <<'STUB'
#!/bin/sh
for last in "$@"; do :; done
[ "$last" != "$NX_BACKUP_IDENTITY_DIR" ] || exit 2
PATH=/usr/bin:/bin exec ls "$@"
STUB
  chmod +x "$SANDBOX/bin/ls"
  run_backup once scheduled
  assert_eq "$RC" 1 "the cycle fails"
  assert_contains "$OUT" "backup: FAILURE identity volume not readable"
  assert_not_contains "$OUT" "identity volume empty"
  assert_contains "$OUT" "SUCCESS kind=db-scheduled"
}

t_identity_is_archived_when_the_dump_fails() {
  new_sandbox; backup_env
  printf 'SENTINEL-IDENTITY' > "$SANDBOX/identity/host.cert"
  STUB_PG_DUMP_RC=3 run_backup once scheduled
  assert_eq "$RC" 1 "the cycle still fails"
  assert_contains "$OUT" "SUCCESS kind=identity-scheduled"
  assert_not_contains "$(s3_objects)" "/db/"
}

t_identity_is_archived_when_the_dump_upload_fails() {
  new_sandbox; backup_env
  printf 'SENTINEL-IDENTITY' > "$SANDBOX/identity/host.cert"
  # Only the dump's upload fails.
  mv "$SANDBOX/bin/aws" "$SANDBOX/bin/aws.real"
  cat > "$SANDBOX/bin/aws" <<'STUB'
#!/usr/bin/env bash
case "$*" in *"s3 cp "*.dump.age*) exit 1 ;; esac
exec "$SANDBOX/bin/aws.real" "$@"
STUB
  chmod +x "$SANDBOX/bin/aws"
  run_backup once scheduled
  assert_eq "$RC" 1 "the cycle still fails"
  assert_contains "$OUT" "SUCCESS kind=identity-scheduled"
  assert_not_contains "$(s3_objects)" "/db/"
}

t_loop_logs_the_exit_code_of_a_failed_cycle() {
  load_journal
  local out waits=0
  out="$(
    journal_upload() { :; }
    run_cycle() { return 3; }
    wait_for_cycle() { waits=$((waits + 1)); [ "$waits" -lt 2 ] || exit 0; }
    main loop 2>&1
  )" || fail "loop: $out"
  assert_contains "$out" "FAILURE cycle rc=3;"
}

# ---- Erasure journal ----

ROW_A=$'11111111-1111-1111-1111-111111111111\t22222222-2222-2222-2222-222222222222\t5\t\\N\t\\N\t33333333-3333-3333-3333-333333333333\tSENTINEL-PROVIDER-ID\t44444444-4444-4444-4444-444444444444\t2026-12-20 09:00:00+00\t2027-01-04 09:00:00+00'

journals() { s3_objects | grep '/erasure-journal/' || true; }
journal_count() { journals | grep -c . || true; }

# load_journal: functions of backup.sh, configured against the sandbox.
load_journal() { new_sandbox; backup_env; export NX_BACKUP_SOURCE_ONLY=1; load_functions; setup_aws_env; }

t_journal_is_encrypted_and_uploaded_only_when_something_is_new() {
  load_journal
  export STUB_JOURNAL="$ROW_A"
  local out
  out="$(journal_upload force && journal_upload && journal_upload)" || fail "upload"
  assert_eq "$(journal_count)" 1 "one journal"
  assert_eq "$(grep -c 'aws s3 cp' "$SANDBOX/calls.log")" 1 "nothing new means no upload"
  printf '%s\n' "$(journals)" | grep -Eq 'nx/erasure-journal/nx-[0-9]{8}T[0-9]{6}Z\.journal\.age$' || fail "key shape"
  assert_eq "$(cat "$(journals)")" "AGE:# nx-erasure-journal 1"$'\n'"$ROW_A" "content"
  assert_eq "$(ls -A "$SANDBOX/spool" | wc -l | tr -d ' ')" 0 "spool empty"
  assert_contains "$out" "SUCCESS kind=erasure-journal requests=1"
}

t_journal_change_is_uploaded_without_force() {
  load_journal
  export STUB_JOURNAL="$ROW_A"
  journal_upload force >/dev/null || fail "first"
  STUB_JOURNAL="$ROW_A"$'\n'"${ROW_A/22222222-2222-2222-2222-222222222222/55555555-5555-5555-5555-555555555555}"
  journal_upload >/dev/null || fail "second"
  assert_eq "$(grep -c 'aws s3 cp' "$SANDBOX/calls.log")" 2 "uploaded again"
}

t_journal_failed_upload_is_retried() {
  load_journal
  export STUB_JOURNAL="$ROW_A" STUB_AWS_FAIL=cp
  if journal_upload >/dev/null; then fail "must report the failure"; fi
  assert_eq "$(journal_count)" 0 "nothing stored"
  unset STUB_AWS_FAIL
  journal_upload >/dev/null || fail "retry"
  assert_eq "$(journal_count)" 1 "stored on the next look"
}

t_journal_failure_never_fails_or_stops_the_dump() {
  new_sandbox; backup_env
  export STUB_PSQL_RC=2
  run_backup once scheduled
  assert_eq "$RC" 0 "the cycle succeeds"
  assert_contains "$OUT" "FAILURE erasure journal query"
  assert_contains "$OUT" "SUCCESS kind=db-scheduled"
  assert_not_contains "$OUT" "SENTINEL-PROVIDER-ID"
}

t_journal_is_written_in_every_cycle_even_when_the_dump_fails() {
  new_sandbox; backup_env
  export STUB_JOURNAL="$ROW_A" STUB_PG_DUMP_RC=1
  run_backup once predeploy-1.2.3
  assert_eq "$RC" 1 "dump failure is still reported"
  assert_eq "$(journal_count)" 1 "journal stored"
}

t_journal_log_holds_no_provider_user_id_or_bucket() {
  new_sandbox; backup_env
  export STUB_JOURNAL="$ROW_A"
  run_backup once scheduled
  assert_eq "$RC" 0 "exit"
  assert_contains "$OUT" "SUCCESS kind=erasure-journal requests=1"
  local s
  for s in SENTINEL-PROVIDER-ID SENTINEL-BUCKET SENTINEL-PW SENTINEL-AK SENTINEL-SK sentinel.invalid journal.age; do
    assert_not_contains "$OUT" "$s"
  done
}

t_journal_retention_keeps_everything_a_kept_dump_needs() {
  load_journal
  local root="$SANDBOX/s3/SENTINEL-BUCKET/nx" d
  mkdir -p "$root/db/scheduled" "$root/db/predeploy" "$root/erasure-journal"
  : > "$root/db/scheduled/nx-20261201T190000Z.dump.age"
  : > "$root/db/predeploy/nx-20261110T080000Z-1.0.0.dump.age"
  for d in 20261001 20261108 20261109 20261111 20261202; do : > "$root/erasure-journal/nx-${d}T000000Z.journal.age"; done
  journal_retention >/dev/null || fail "retention"
  # The oldest dump is the pre-deploy one of 11-10: a day of margin before it, and everything after it, stays.
  assert_eq "$(journals | sed 's/.*nx-//; s/T.*//' | tr '\n' ' ')" "20261109 20261111 20261202 "
}

t_journal_retention_never_deletes_the_newest_or_without_a_dump() {
  load_journal
  local root="$SANDBOX/s3/SENTINEL-BUCKET/nx"
  mkdir -p "$root/db/scheduled" "$root/erasure-journal"
  : > "$root/erasure-journal/nx-20260101T000000Z.journal.age"
  : > "$root/erasure-journal/nx-20260102T000000Z.journal.age"
  journal_retention >/dev/null || fail "no dump"
  assert_eq "$(journal_count)" 2 "no dump, nothing deleted"
  export STUB_AWS_FAIL=list
  if journal_retention >/dev/null; then fail "a failed listing is reported"; fi
  assert_eq "$(journal_count)" 2 "failed listing, nothing deleted"
  unset STUB_AWS_FAIL
  : > "$root/db/scheduled/nx-20261201T190000Z.dump.age"
  journal_retention >/dev/null || fail "retention"
  assert_eq "$(journals | sed 's/.*nx-//; s/T.*//')" "20260102" "only the newest is left"
}

t_wait_looks_at_the_journal_until_the_cycle_is_due() {
  load_journal
  local now=1000 log=""
  journal_interval() { printf '900'; }
  date() { if [ "$*" = "-u +%s" ]; then cat "$SANDBOX/now"; else command date "$@"; fi; }
  sleep() { log="$log sleep=$1"; echo $(($(cat "$SANDBOX/now") + $1)) > "$SANDBOX/now"; }
  journal_upload() { log="$log upload${1:-}"; return 1; }
  echo "$now" > "$SANDBOX/now"
  wait_for_cycle $((now + 2000))
  assert_eq "$log" " sleep=900 upload sleep=900 upload sleep=200"
}

t_replay_refuses_input_that_is_not_a_journal() {
  new_sandbox; backup_env
  RC=0; OUT="$(printf '' | bash "$BACKUP_SH" replay - 2>&1)" || RC=$?
  assert_eq "$RC" 1 "empty input, for example a failed decryption"
  assert_contains "$OUT" "no erasure journal"
  RC=0; OUT="$(printf '# nx-erasure-journal 1\n\\.\nDROP TABLE member;\n' | bash "$BACKUP_SH" replay - 2>&1)" || RC=$?
  assert_eq "$RC" 1 "foreign lines"
  assert_contains "$OUT" "not a journal row"
  assert_not_contains "$(cat "$SANDBOX/calls.log")" "psql"
}

run_tests
