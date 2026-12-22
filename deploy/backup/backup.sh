#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# db-backup: encrypted logical PostgreSQL dump (pg_dump -Fc | age) shipped to a dedicated off-site S3 bucket.
#   backup.sh [loop]            sleep until NX_BACKUP_AT_UTC every day and run a scheduled cycle (default)
#   backup.sh once <label>      one cycle; label "scheduled" or "predeploy-<version>"
#   backup.sh replay <file|->.. after a restore: queue the erasures of the decrypted journal files again
#   backup.sh check             after a replay: fails while an erasure is queued or running
# Exit codes: 0 success, 1 failure (for check: an erasure is still pending), 2 usage error.
# The erasure journal holds the erasure requests of every organization, so that they can be repeated on a restored
# database (docs/deploy/restore.md). It is written at start, when it changes (looked at every 15 minutes) and in every cycle.
# The plaintext dump and journal never touch disk (they only exist inside the pipe). Logs carry only the kind, the
# relative object key of a dump, sizes, durations, counts, request ids and exit codes: never a bucket, endpoint, key,
# recipient, provider user id or password.
# NX_BACKUP_SOURCE_ONLY=1 defines the functions and runs nothing (used by tests/deploy/backup.test.sh).
set -u
set -o pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SPOOL="${NX_BACKUP_SPOOL:-/spool}"
IDENTITY_DIR="${NX_BACKUP_IDENTITY_DIR:-/identity}"
LAST_FILE=""
LAST_KEY=""
LAST_BYTES=0
# Digest of the journal that was uploaded last; empty until an upload succeeds, so that a failed one is tried again.
JOURNAL_DIGEST=""
JOURNAL_HEADER="# nx-erasure-journal 1"

log() { printf '%s backup: %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*"; }

keep_daily() { printf '%s' "${NX_BACKUP_KEEP_DAILY:-7}"; }
keep_weekly() { printf '%s' "${NX_BACKUP_KEEP_WEEKLY:-4}"; }
keep_monthly() { printf '%s' "${NX_BACKUP_KEEP_MONTHLY:-0}"; }
keep_predeploy() { printf '%s' "${NX_BACKUP_KEEP_PREDEPLOY:-3}"; }
key_prefix() { printf '%s' "${NX_BACKUP_S3_PREFIX:-nx/}"; }

# Same rules as the deploy guard, with production semantics: the service only runs when configured.
# The checker prints only variable NAMES (::error:: lines); capture both streams so they reach the log.
validate_config() {
  local out rc=0
  [ -f "$SCRIPT_DIR/check-config.sh" ] || { log "FAILURE config check script missing"; return 1; }
  out="$(TARGET=production sh "$SCRIPT_DIR/check-config.sh" 2>&1)" || rc=$?
  if [ "$rc" -ne 0 ]; then
    log "FAILURE invalid configuration"
    printf '%s\n' "$out"
    return 1
  fi
}

age_args() {
  local entry
  local -a entries
  IFS=',' read -r -a entries <<<"${NX_BACKUP_AGE_RECIPIENT:-}"
  for entry in "${entries[@]}"; do
    printf '%s\n' "-r" "$entry"
  done
}

stamp_now() { date -u +%Y%m%dT%H%M%SZ; }

# finish_part <part> <final> <name-of-first-stage> <rc1> <rc2> <what>
# age (the consumer) is checked first: when it dies early the first stage fails
# with EPIPE/SIGPIPE, which is a symptom and must not be blamed.
finish_part() {
  local part="$1" final="$2" rc_first="$3" rc_age="$4" first="$5"
  local rc=0
  if [ "$rc_age" -ne 0 ]; then
    log "FAILURE age rc=$rc_age"; rc=1
  elif [ "$rc_first" -ne 0 ]; then
    log "FAILURE $first rc=$rc_first"; rc=1
  elif [ ! -s "$part" ]; then
    log "FAILURE $first produced no output"; rc=1
  fi
  if [ "$rc" -ne 0 ]; then
    rm -f -- "$part"
    return 1
  fi
  mv -- "$part" "$final"
}

# dump_encrypt <kind> <label>: sets LAST_FILE / LAST_KEY. kind = scheduled | predeploy.
dump_encrypt() {
  local kind="$1" label="$2" stamp name part final tag rc_dump rc_age
  local -a args
  stamp="$(stamp_now)"
  if [ "$kind" = predeploy ]; then
    tag="${label#predeploy-}"
    name="nx-${stamp}-${tag}.dump.age"
  else
    name="nx-${stamp}.dump.age"
  fi
  umask 077
  mkdir -p -- "$SPOOL" || { log "FAILURE spool unavailable"; return 1; }
  mapfile -t args < <(age_args)
  part="$SPOOL/$name.part"
  final="$SPOOL/$name"
  PGHOST=postgres PGUSER=nx PGDATABASE=nx PGPASSWORD="${POSTGRES_PASSWORD:-}" pg_dump -Fc 2>/dev/null | age "${args[@]}" > "$part"
  rcs=("${PIPESTATUS[@]}")
  rc_dump="${rcs[0]}"
  rc_age="${rcs[1]}"
  finish_part "$part" "$final" "$rc_dump" "$rc_age" pg_dump || return 1
  LAST_FILE="$final"
  LAST_KEY="$(key_prefix)db/${kind}/${name}"
}

# identity_encrypt: scheduled kind only. LAST_FILE is empty when there is nothing to archive.
identity_encrypt() {
  local stamp name part final rc_tar rc_age listing=""
  local -a args rcs
  LAST_FILE=""
  if [ -d "$IDENTITY_DIR" ]; then
    # A directory that cannot be listed is not an empty one: there is a key that nothing backs up.
    listing="$(ls -A -- "$IDENTITY_DIR" 2>/dev/null)" || { log "FAILURE identity volume not readable"; return 1; }
  fi
  if [ -z "$listing" ]; then
    log "WARNING identity volume empty"
    return 0
  fi
  stamp="$(stamp_now)"
  name="nx-${stamp}.tar.age"
  umask 077
  mkdir -p -- "$SPOOL" || { log "FAILURE spool unavailable"; return 1; }
  mapfile -t args < <(age_args)
  part="$SPOOL/$name.part"
  final="$SPOOL/$name"
  tar -C "$IDENTITY_DIR" -c . 2>/dev/null | age "${args[@]}" > "$part"
  rcs=("${PIPESTATUS[@]}")
  rc_tar="${rcs[0]}"
  rc_age="${rcs[1]}"
  finish_part "$part" "$final" "$rc_tar" "$rc_age" tar || return 1
  LAST_FILE="$final"
  LAST_KEY="$(key_prefix)identity/scheduled/${name}"
}

s3cli() { aws --endpoint-url "$NX_BACKUP_S3_ENDPOINT" "$@"; }

# upload_verify <file> <key>: upload, compare the stored size, always remove the spool file.
upload_verify() {
  local file="$1" key="$2" local_size remote_size rc=0
  local_size="$(wc -c < "$file" | tr -d '[:space:]')"
  if ! s3cli s3 cp "$file" "s3://$NX_BACKUP_S3_BUCKET/$key" --only-show-errors >/dev/null 2>&1; then
    log "FAILURE upload"
    rc=1
  else
    remote_size="$(s3cli s3api head-object --bucket "$NX_BACKUP_S3_BUCKET" --key "$key" --query ContentLength --output text 2>/dev/null || true)"
    remote_size="$(printf '%s' "$remote_size" | tr -d '[:space:]')"
    if [ -z "$remote_size" ] || [ "$remote_size" != "$local_size" ]; then
      log "FAILURE upload verification"
      rc=1
    fi
  fi
  rm -f -- "$file"
  LAST_BYTES="$local_size"
  return "$rc"
}

# days_from_civil <y> <m> <d>: days since 1970-01-01 (proleptic Gregorian), pure arithmetic.
days_from_civil() {
  local y=$((10#$1)) m=$((10#$2)) d=$((10#$3)) era yoe doy doe
  if [ "$m" -le 2 ]; then y=$((y - 1)); fi
  if [ "$y" -ge 0 ]; then era=$((y / 400)); else era=$(((y - 399) / 400)); fi
  yoe=$((y - era * 400))
  if [ "$m" -gt 2 ]; then doy=$(((153 * (m - 3) + 2) / 5 + d - 1)); else doy=$(((153 * (m + 9) + 2) / 5 + d - 1)); fi
  doe=$((yoe * 365 + yoe / 4 - yoe / 100 + doy))
  printf '%s\n' "$((era * 146097 + doe - 719468))"
}

# select_deletions <kind>: keys on stdin -> keys to delete on stdout. kind = scheduled | predeploy.
# Keys that do not look like our objects are never printed; the newest key is never printed.
select_deletions() {
  local kind="${1:-scheduled}" re line stamp key
  local k_daily k_weekly k_monthly k_pre
  k_daily=$((10#$(keep_daily))); k_weekly=$((10#$(keep_weekly))); k_monthly=$((10#$(keep_monthly))); k_pre=$((10#$(keep_predeploy)))
  if [ "$kind" = predeploy ]; then
    re='(^|/)nx-([0-9]{8}T[0-9]{6}Z)-[0-9A-Za-z][0-9A-Za-z._-]*\.dump\.age$'
  else
    re='(^|/)nx-([0-9]{8}T[0-9]{6}Z)\.(dump|tar)\.age$'
  fi
  local -a entries=()
  while IFS= read -r line || [ -n "$line" ]; do
    [ -n "$line" ] || continue
    if [[ $line =~ $re ]]; then
      entries+=("${BASH_REMATCH[2]} $line")
    fi
  done
  [ "${#entries[@]}" -gt 0 ] || return 0
  local sorted
  sorted="$(printf '%s\n' "${entries[@]}" | LC_ALL=C sort -r)"
  local -A seen_day=() seen_week=() seen_month=()
  local n_day=0 n_week=0 n_month=0 idx=0 keep y m d day week month
  while IFS=' ' read -r stamp key; do
    idx=$((idx + 1))
    keep=0
    if [ "$idx" -eq 1 ]; then keep=1; fi
    if [ "$kind" = predeploy ]; then
      if [ "$idx" -le "$k_pre" ]; then keep=1; fi
    else
      y="${stamp:0:4}"; m="${stamp:4:2}"; d="${stamp:6:2}"
      day="$(days_from_civil "$y" "$m" "$d")"
      week=$((day / 7))
      month=$((10#$y * 12 + 10#$m))
      if [ -z "${seen_day[$day]:-}" ]; then
        seen_day[$day]=1; n_day=$((n_day + 1))
        if [ "$n_day" -le "$k_daily" ]; then keep=1; fi
      fi
      if [ -z "${seen_week[$week]:-}" ]; then
        seen_week[$week]=1; n_week=$((n_week + 1))
        if [ "$n_week" -le "$k_weekly" ]; then keep=1; fi
      fi
      if [ -z "${seen_month[$month]:-}" ]; then
        seen_month[$month]=1; n_month=$((n_month + 1))
        if [ "$n_month" -le "$k_monthly" ]; then keep=1; fi
      fi
    fi
    if [ "$keep" -eq 0 ]; then printf '%s\n' "$key"; fi
  done <<<"$sorted"
}

# apply_retention [kind-name ...]: kinds are db-scheduled, db-predeploy, identity-scheduled (default: all).
apply_retention() {
  local rc=0 kinds=("$@") kind prefix sel listing total removed key
  [ "${#kinds[@]}" -gt 0 ] || kinds=(db-scheduled db-predeploy identity-scheduled)
  for kind in "${kinds[@]}"; do
    case "$kind" in
      db-scheduled) prefix="$(key_prefix)db/scheduled/"; sel=scheduled ;;
      db-predeploy) prefix="$(key_prefix)db/predeploy/"; sel=predeploy ;;
      identity-scheduled) prefix="$(key_prefix)identity/scheduled/"; sel=scheduled ;;
      *) continue ;;
    esac
    if ! listing="$(s3cli s3api list-objects-v2 --bucket "$NX_BACKUP_S3_BUCKET" --prefix "$prefix" --query 'Contents[].Key' --output text 2>/dev/null)"; then
      log "retention FAILED kind=$kind"; rc=1; continue
    fi
    listing="$(printf '%s' "$listing" | tr '\t' '\n')"
    [ "$listing" != None ] || listing=""
    total=0; removed=0
    if [ -n "$listing" ]; then
      total="$(printf '%s\n' "$listing" | grep -c . || true)"
      local doomed
      doomed="$(printf '%s\n' "$listing" | select_deletions "$sel")"
      while IFS= read -r key; do
        [ -n "$key" ] || continue
        case "$key" in "$prefix"*) ;; *) continue ;; esac
        if s3cli s3 rm "s3://$NX_BACKUP_S3_BUCKET/$key" --only-show-errors >/dev/null 2>&1; then
          removed=$((removed + 1))
        else
          log "retention FAILED kind=$kind"; rc=1
        fi
      done <<<"$doomed"
    fi
    log "retention removed=$removed kept=$((total - removed)) kind=$kind"
  done
  return "$rc"
}

# seconds_until <HH:MM> <now_epoch>: seconds until the next occurrence, in [1, 86400].
seconds_until() {
  local hhmm="$1" now="$2" target now_sod diff
  target=$((10#${hhmm%%:*} * 3600 + 10#${hhmm##*:} * 60))
  now_sod=$((now % 86400))
  diff=$((target - now_sod))
  if [ "$diff" -le 0 ]; then diff=$((diff + 86400)); fi
  printf '%s\n' "$diff"
}

# ---- Erasure journal ----

journal_interval() { printf '900'; }

# psql as the owner role, which row-level security does not filter; row_security=off makes a filtered read an error
# instead of a short answer. Errors are discarded because PostgreSQL quotes row values in them.
owner_psql() {
  PGHOST=postgres PGUSER=nx PGDATABASE=nx PGPASSWORD="${POSTGRES_PASSWORD:-}" PGCONNECT_TIMEOUT=10 \
    PGOPTIONS="-c row_security=off -c statement_timeout=60000 -c timezone=UTC -c datestyle=ISO" \
    psql -X -q -t -A -v ON_ERROR_STOP=1 "$@" 2>/dev/null
}

# Erasure kinds 2 (member), 3 (contact), 5 (group sender): queued, running, completed and failed. Exports (1, 4) and
# blocked requests (status 6) are left out. Only what a replay needs is selected.
journal_select() {
  printf '%s' "SELECT organization_id, id, kind, subject_member_id, subject_contact_id, subject_channel_account_id,\
 subject_provider_user_id, requested_by, requested_at, due_at FROM data_subject_request\
 WHERE kind IN (2, 3, 5) AND status IN (1, 2, 3, 4) ORDER BY organization_id, id"
}

# journal_upload [force]: without force, only when the journal differs from the last uploaded one.
journal_upload() {
  local force="${1:-}" started="$SECONDS" state count="" digest="" stamp part final rc_psql rc_age
  local -a args rcs
  state="$(owner_psql -c "SELECT count(*) || ' ' || md5(coalesce(string_agg(q::text, ',' ORDER BY q.organization_id, q.id), '')) FROM ($(journal_select)) q")" \
    || { log "FAILURE erasure journal query"; return 1; }
  read -r count digest <<<"$state"
  [ -n "$digest" ] || { log "FAILURE erasure journal query"; return 1; }
  if [ "$force" != force ] && [ "$digest" = "$JOURNAL_DIGEST" ]; then return 0; fi
  stamp="$(stamp_now)"
  umask 077
  mkdir -p -- "$SPOOL" || { log "FAILURE spool unavailable"; return 1; }
  mapfile -t args < <(age_args)
  # The spool volume is shared with the one-off pre-deploy container.
  final="$SPOOL/journal-$stamp-$RANDOM$RANDOM.age"
  part="$final.part"
  { printf '%s\n' "$JOURNAL_HEADER"; owner_psql -c "COPY ($(journal_select)) TO STDOUT"; } | age "${args[@]}" > "$part"
  rcs=("${PIPESTATUS[@]}")
  rc_psql="${rcs[0]}"
  rc_age="${rcs[1]}"
  finish_part "$part" "$final" "$rc_psql" "$rc_age" psql || return 1
  upload_verify "$final" "$(key_prefix)erasure-journal/nx-${stamp}.journal.age" || return 1
  JOURNAL_DIGEST="$digest"
  log "SUCCESS kind=erasure-journal requests=$count bytes=$LAST_BYTES seconds=$((SECONDS - started))"
}

# list_keys <prefix>: one key per line.
list_keys() {
  local listing
  listing="$(s3cli s3api list-objects-v2 --bucket "$NX_BACKUP_S3_BUCKET" --prefix "$1" --query 'Contents[].Key' --output text 2>/dev/null)" || return 1
  [ "$listing" != None ] || return 0
  printf '%s\n' "$listing" | tr '\t' '\n'
}

# A journal is needed while some kept dump (daily, weekly, monthly or pre-deploy) is older than it: only those from
# more than a day before the oldest dump are deleted, and never the newest. Without a readable dump list nothing is.
journal_retention() {
  local rc=0 dumps="" listing oldest cutoff prefix keys key stamp removed=0 total
  for prefix in "$(key_prefix)db/scheduled/" "$(key_prefix)db/predeploy/"; do
    listing="$(list_keys "$prefix")" || { log "retention FAILED kind=erasure-journal"; return 1; }
    dumps+="$listing"$'\n'
  done
  oldest="$(printf '%s' "$dumps" | grep -oE 'nx-[0-9]{8}T[0-9]{6}Z[^/]*\.dump\.age$' | cut -c4-11 | LC_ALL=C sort | sed -n 1p)"
  [ -n "$oldest" ] || return 0
  cutoff=$(($(days_from_civil "${oldest:0:4}" "${oldest:4:2}" "${oldest:6:2}") - 1))
  prefix="$(key_prefix)erasure-journal/"
  listing="$(list_keys "$prefix")" || { log "retention FAILED kind=erasure-journal"; return 1; }
  keys="$(printf '%s\n' "$listing" | grep -E '/nx-[0-9]{8}T[0-9]{6}Z\.journal\.age$' | LC_ALL=C sort)"
  [ -n "$keys" ] || return 0
  total="$(printf '%s\n' "$keys" | grep -c .)"
  while IFS= read -r key; do
    [[ $key == "$prefix"* ]] || continue
    stamp="${key##*/nx-}"
    [ "$(days_from_civil "${stamp:0:4}" "${stamp:4:2}" "${stamp:6:2}")" -lt "$cutoff" ] || continue
    if s3cli s3 rm "s3://$NX_BACKUP_S3_BUCKET/$key" --only-show-errors >/dev/null 2>&1; then
      removed=$((removed + 1))
    else
      log "retention FAILED kind=erasure-journal"; rc=1
    fi
  done <<<"$(printf '%s\n' "$keys" | sed '$d')"
  log "retention removed=$removed kept=$((total - removed)) kind=erasure-journal"
  return "$rc"
}

# ---- Replay and check, run by the operator on a restored database ----

# replay_erasures <file|->...: decrypted journal files. Queues every request that the database does not know and whose
# subject exists, so it can be run again. Prints counts, and the ids of the requests that cannot be repeated.
replay_erasures() {
  local input rows tab=$'\t' uuid='[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}' optional moment row out line
  input="$(cat -- "$@")" || { log "FAILURE journal files are not readable"; return 1; }
  grep -qxF -- "$JOURNAL_HEADER" <<<"$input" || { log "FAILURE no erasure journal in the input"; return 1; }
  rows="$(grep -vxF -- "$JOURNAL_HEADER" <<<"$input" | grep -v '^$')"
  # Every line must be a journal row: the rows are pasted into a psql script, so nothing else may reach it.
  optional="($uuid|\\\\N)"
  moment='[0-9 :.+-]+'
  row="^$uuid$tab$uuid$tab[235]$tab$optional$tab$optional$tab$optional$tab[^$tab]*$tab$uuid$tab$moment$tab$moment\$"
  if [ -n "$rows" ] && grep -Evq -- "$row" <<<"$rows"; then
    log "FAILURE the input holds a line that is not a journal row"; return 1
  fi
  out="$({
    cat <<'SQL'
BEGIN;
CREATE TEMP TABLE journal (organization_id uuid, id uuid, kind smallint, subject_member_id uuid, subject_contact_id uuid,
  subject_channel_account_id uuid, subject_provider_user_id text, requested_by uuid, requested_at timestamptz,
  due_at timestamptz) ON COMMIT DROP;
CREATE TEMP TABLE outcome (id uuid, result text) ON COMMIT DROP;
COPY journal FROM STDIN;
SQL
    [ -z "$rows" ] || printf '%s\n' "$rows"
    cat <<'SQL'
\.
DO $replay$
DECLARE
  e record;
  result text;
  present boolean;
BEGIN
  -- One entry per request: a later file has lost the provider user id after 48 hours, an earlier one still has it.
  FOR e IN
    SELECT * FROM (
      SELECT DISTINCT ON (organization_id, id) * FROM journal
      ORDER BY organization_id, id, subject_provider_user_id NULLS LAST) one
    ORDER BY requested_at, id
  LOOP
    present := CASE e.kind
      WHEN 2 THEN EXISTS (SELECT 1 FROM member WHERE organization_id = e.organization_id AND id = e.subject_member_id)
      WHEN 3 THEN EXISTS (SELECT 1 FROM omni_contact WHERE organization_id = e.organization_id AND id = e.subject_contact_id)
      ELSE EXISTS (SELECT 1 FROM omni_channel_account WHERE organization_id = e.organization_id AND id = e.subject_channel_account_id)
    END;
    IF EXISTS (SELECT 1 FROM data_subject_request WHERE organization_id = e.organization_id AND id = e.id) THEN
      result := 'known';
    ELSIF NOT present THEN
      result := 'absent';
    ELSIF e.kind = 5 AND e.subject_provider_user_id IS NULL THEN
      result := 'unrepeatable';
    ELSIF e.kind = 5 AND NOT EXISTS (
        SELECT 1 FROM omni_message m
        JOIN omni_conversation c ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = e.organization_id AND c.channel_account_id = e.subject_channel_account_id
          AND m.sender_provider_user_id = e.subject_provider_user_id)
      AND NOT EXISTS (
        SELECT 1 FROM omni_message_mention n
        JOIN omni_conversation c ON c.organization_id = n.organization_id AND c.id = n.conversation_id
        WHERE n.organization_id = e.organization_id AND c.channel_account_id = e.subject_channel_account_id
          AND n.provider_user_id = e.subject_provider_user_id) THEN
      result := 'absent';
    -- Another request for the same subject that will still run, or that completed after this one was asked for.
    ELSIF EXISTS (
        SELECT 1 FROM data_subject_request d
        WHERE d.organization_id = e.organization_id AND d.kind = e.kind
          AND COALESCE(d.subject_member_id, d.subject_contact_id, d.subject_channel_account_id)
              = COALESCE(e.subject_member_id, e.subject_contact_id, e.subject_channel_account_id)
          AND COALESCE(d.subject_provider_user_id, '') = COALESCE(e.subject_provider_user_id, '')
          AND (d.status IN (1, 2) OR (d.status = 3 AND d.completed_at >= e.requested_at))) THEN
      result := 'known';
    ELSE
      -- requested_by has no foreign key, so a requester who is not in this database does not stop the erasure.
      INSERT INTO data_subject_request (organization_id, id, kind, subject_member_id, subject_contact_id, status, phase,
        requested_by, requested_at, due_at, attempts, next_attempt_at, subject_channel_account_id, subject_provider_user_id)
      VALUES (e.organization_id, e.id, e.kind, e.subject_member_id, e.subject_contact_id, 1, 0,
        e.requested_by, e.requested_at, e.due_at, 0, now(), e.subject_channel_account_id, e.subject_provider_user_id);
      result := 'queued';
    END IF;
    INSERT INTO outcome VALUES (e.id, result);
  END LOOP;
END
$replay$;
SELECT format('queued=%s known=%s absent=%s unrepeatable=%s',
  count(*) FILTER (WHERE result = 'queued'), count(*) FILTER (WHERE result = 'known'),
  count(*) FILTER (WHERE result = 'absent'), count(*) FILTER (WHERE result = 'unrepeatable')) FROM outcome;
SELECT 'unrepeatable request=' || id FROM outcome WHERE result = 'unrepeatable' ORDER BY id;
COMMIT;
SQL
  } | owner_psql -f -)" || { log "FAILURE replay; nothing was queued"; return 1; }
  while IFS= read -r line; do log "replay $line"; done <<<"$out"
}

# check_erasures: exit 0 once no erasure is queued or running. Failed and blocked ones are listed, not waited for.
check_erasures() {
  local out status id pending=0 failed=0 blocked=0
  out="$(owner_psql -F ' ' -c "SELECT status, id FROM data_subject_request WHERE kind IN (2, 3, 5) AND status IN (1, 2, 4, 6) ORDER BY status, id")" \
    || { log "FAILURE check query"; return 1; }
  while read -r status id; do
    case "$status" in
      1 | 2) pending=$((pending + 1)) ;;
      4) failed=$((failed + 1)); log "check failed request=$id" ;;
      6) blocked=$((blocked + 1)); log "check blocked request=$id" ;;
    esac
  done <<<"$out"
  log "check pending=$pending failed=$failed blocked=$blocked"
  [ "$pending" -eq 0 ]
}

# run_cycle <kind> <label>: the dump, then the journal whatever became of the dump. The journal never fails the cycle.
run_cycle() {
  local rc=0
  dump_cycle "$@" || rc=$?
  if journal_upload force; then journal_retention || true; fi
  return "$rc"
}

# wait_for_cycle <epoch>: sleeps until then, uploading the journal on the way whenever it has changed.
wait_for_cycle() {
  local next="$1" now step
  while true; do
    now="$(date -u +%s)"
    [ "$now" -lt "$next" ] || return 0
    step="$(journal_interval)"
    if [ $((next - now)) -lt "$step" ]; then step=$((next - now)); fi
    sleep "$step"
    if [ "$(date -u +%s)" -lt "$next" ]; then journal_upload || true; fi
  done
}

# database_cycle <kind> <label>
database_cycle() {
  local kind="$1" label="$2" started="$SECONDS" key
  dump_encrypt "$kind" "$label" || return 1
  key="$LAST_KEY"
  upload_verify "$LAST_FILE" "$key" || return 1
  log "SUCCESS kind=db-$kind key=$key bytes=$LAST_BYTES seconds=$((SECONDS - started))"
  apply_retention "db-$kind" || true
}

identity_cycle() {
  local started="$SECONDS" key
  identity_encrypt || return 1
  [ -n "$LAST_FILE" ] || return 0
  key="$LAST_KEY"
  upload_verify "$LAST_FILE" "$key" || return 1
  log "SUCCESS kind=identity-scheduled key=$key bytes=$LAST_BYTES seconds=$((SECONDS - started))"
  apply_retention identity-scheduled || true
}

# dump_cycle <kind> <label>: a scheduled cycle also archives the identity, whatever became of the dump.
dump_cycle() {
  local rc=0
  database_cycle "$@" || rc=1
  if [ "$1" = scheduled ]; then identity_cycle || rc=1; fi
  return "$rc"
}

setup_aws_env() {
  export AWS_ACCESS_KEY_ID="${NX_BACKUP_S3_ACCESS_KEY:-}"
  export AWS_SECRET_ACCESS_KEY="${NX_BACKUP_S3_SECRET_KEY:-}"
  export AWS_DEFAULT_REGION="${NX_BACKUP_S3_REGION:-auto}"
  # S3-compatible stores (R2, MinIO, B2) do not all accept the newer default checksums.
  export AWS_REQUEST_CHECKSUM_CALCULATION=when_required
  export AWS_RESPONSE_CHECKSUM_VALIDATION=when_required
  export AWS_PAGER=""
  export AWS_EC2_METADATA_DISABLED=true
  export HOME="${TMPDIR:-/tmp}"
}

valid_label() {
  [ "$1" = scheduled ] && return 0
  [[ $1 == predeploy-* ]] || return 1
  [[ ${1#predeploy-} =~ ^[0-9A-Za-z][0-9A-Za-z._-]{0,127}$ ]]
}

main() {
  local mode="${1:-loop}" label next now rc
  case "$mode" in
    loop) ;;
    replay)
      [ "$#" -ge 2 ] || { echo "usage: backup.sh replay <file|->..." >&2; return 2; }
      shift
      replay_erasures "$@"
      return ;;
    check)
      check_erasures
      return ;;
    once)
      label="${2:-}"
      if ! valid_label "$label"; then
        echo "usage: backup.sh [loop | once scheduled | once predeploy-<version>]" >&2
        return 2
      fi ;;
    *) echo "usage: backup.sh [loop | once <label> | replay <file|->... | check]" >&2; return 2 ;;
  esac
  validate_config || return 1
  setup_aws_env
  log "db-backup started mode=$mode at=${NX_BACKUP_AT_UTC:-19:00} keep=$(keep_daily)/$(keep_weekly)/$(keep_monthly)/$(keep_predeploy)"
  if [ "$mode" = once ]; then
    local kind=scheduled
    [ "$label" = scheduled ] || kind=predeploy
    run_cycle "$kind" "$label" || return 1
    return 0
  fi
  journal_upload force || true
  while true; do
    now="$(date -u +%s)"
    next=$((now + $(seconds_until "${NX_BACKUP_AT_UTC:-19:00}" "$now")))
    wait_for_cycle "$next"
    rc=0
    run_cycle scheduled scheduled || rc=$?
    [ "$rc" -eq 0 ] || log "FAILURE cycle rc=$rc; next attempt at the next scheduled time"
  done
}

if [ "${NX_BACKUP_SOURCE_ONLY:-}" != 1 ]; then
  main "$@"
  exit $?
fi
