#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# db-backup: encrypted logical PostgreSQL dump (pg_dump -Fc | age) shipped to a dedicated off-site S3 bucket.
#   backup.sh [loop]            sleep until NX_BACKUP_AT_UTC every day and run a scheduled cycle (default)
#   backup.sh once <label>      one cycle; label "scheduled" or "predeploy-<version>"
# Exit codes: 0 success, 1 backup failure, 2 usage error.
# The plaintext dump never touches disk (it only exists inside the pipe). Logs carry only the kind, the
# relative object key, sizes, durations and exit codes: never a bucket, endpoint, key, recipient or password.
# NX_BACKUP_SOURCE_ONLY=1 defines the functions and runs nothing (used by tests/deploy/backup.test.sh).
set -u
set -o pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SPOOL="${NX_BACKUP_SPOOL:-/spool}"
IDENTITY_DIR="${NX_BACKUP_IDENTITY_DIR:-/identity}"
LAST_FILE=""
LAST_KEY=""
LAST_BYTES=0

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
  local stamp name part final rc_tar rc_age
  local -a args rcs
  LAST_FILE=""
  if [ ! -d "$IDENTITY_DIR" ] || [ -z "$(ls -A -- "$IDENTITY_DIR" 2>/dev/null)" ]; then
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

# run_cycle <kind> <label>
run_cycle() {
  local kind="$1" label="$2" started="$SECONDS" key
  dump_encrypt "$kind" "$label" || return 1
  key="$LAST_KEY"
  upload_verify "$LAST_FILE" "$key" || return 1
  log "SUCCESS kind=db-$kind key=$key bytes=$LAST_BYTES seconds=$((SECONDS - started))"
  apply_retention "db-$kind" || true
  if [ "$kind" = scheduled ]; then
    started="$SECONDS"
    identity_encrypt || return 1
    if [ -n "$LAST_FILE" ]; then
      key="$LAST_KEY"
      upload_verify "$LAST_FILE" "$key" || return 1
      log "SUCCESS kind=identity-scheduled key=$key bytes=$LAST_BYTES seconds=$((SECONDS - started))"
      apply_retention identity-scheduled || true
    fi
  fi
  return 0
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
  local mode="${1:-loop}" label wait rc
  case "$mode" in
    loop) ;;
    once)
      label="${2:-}"
      if ! valid_label "$label"; then
        echo "usage: backup.sh [loop | once scheduled | once predeploy-<version>]" >&2
        return 2
      fi ;;
    *) echo "usage: backup.sh [loop | once <label>]" >&2; return 2 ;;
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
  while true; do
    wait="$(seconds_until "${NX_BACKUP_AT_UTC:-19:00}" "$(date -u +%s)")"
    sleep "$wait"
    if ! run_cycle scheduled scheduled; then
      rc=$?
      log "FAILURE cycle rc=$rc; next attempt at the next scheduled time"
    fi
  done
}

if [ "${NX_BACKUP_SOURCE_ONLY:-}" != 1 ]; then
  main "$@"
  exit $?
fi
