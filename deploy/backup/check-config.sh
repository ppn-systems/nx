#!/bin/sh
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Validates the db-backup configuration. Reads ONLY environment variables (nothing on the command line):
#   TARGET (staging|production), NX_BACKUP_* and the app's NX_S3_* (compared by value, never printed).
# Backups are all-or-nothing on every target: none of the five required keys set = backups disabled
# (production prints a ::warning:: and continues; strongly recommended there), 1 to 4 set = error.
# Every violation is printed as "::error::<message naming only variable NAMES>"; values are never echoed.
# Exit 0 = valid, 1 = invalid. Run by deploy.yml (before SSH), by remote-deploy.sh (on the host) and by backup.sh.
set -eu

bad=0
err() { printf '::error::%s\n' "$1"; bad=1; }

target="${TARGET:-}"
case "$target" in
  staging|production) ;;
  *) err "TARGET must be staging or production"; exit 1 ;;
esac

recipient="${NX_BACKUP_AGE_RECIPIENT:-}"
endpoint="${NX_BACKUP_S3_ENDPOINT:-}"
bucket="${NX_BACKUP_S3_BUCKET:-}"
access_key="${NX_BACKUP_S3_ACCESS_KEY:-}"
secret_key="${NX_BACKUP_S3_SECRET_KEY:-}"
app_bucket="${NX_S3_BUCKET:-}"
app_access_key="${NX_S3_ACCESS_KEY:-}"
app_secret_key="${NX_S3_SECRET_KEY:-}"

# match <value> <ere>: whole-value match; a value with a newline or CR never matches.
match() {
  case "$1" in
    *'
'*|*"$(printf '\r')"*) return 1 ;;
  esac
  printf '%s\n' "$1" | grep -Eq "$2"
}

set_count=0
missing=""
for name in NX_BACKUP_AGE_RECIPIENT NX_BACKUP_S3_ENDPOINT NX_BACKUP_S3_BUCKET NX_BACKUP_S3_ACCESS_KEY NX_BACKUP_S3_SECRET_KEY; do
  eval "v=\${$name:-}"
  if [ -n "$v" ]; then
    set_count=$((set_count + 1))
  else
    missing="$missing $name"
  fi
done

configured=0
if [ "$set_count" -gt 0 ]; then configured=1; fi

# R1 (production with no backup target only warns) and R2 (all-or-nothing on any target).
if [ "$target" = "production" ] && [ "$set_count" -eq 0 ]; then
  printf '::warning::%s\n' "production has no backup target; off-site backups are disabled (set all five to enable):${missing}"
elif [ "$set_count" -gt 0 ] && [ "$set_count" -lt 5 ]; then
  err "backup configuration is partial (set all five or none); missing:${missing}"
fi

if [ "$configured" -eq 1 ]; then
  # R3 recipients.
  if [ -n "$recipient" ]; then
    case "$recipient" in
      *AGE-SECRET-KEY-*) err "NX_BACKUP_AGE_RECIPIENT holds a private identity; store only the public recipient (age1...), keep the private key offline" ;;
      *)
        count=0; recipient_ok=1
        old_ifs="$IFS"; IFS=','
        # shellcheck disable=SC2086
        set -- $recipient
        IFS="$old_ifs"
        for entry in "$@"; do
          count=$((count + 1))
          match "$entry" '^age1[0-9a-z]{20,}$' || recipient_ok=0
        done
        case "$recipient" in *,|,*|*,,*) recipient_ok=0 ;; esac
        if [ "$recipient_ok" -eq 0 ] || [ "$count" -lt 1 ] || [ "$count" -gt 3 ]; then
          err "NX_BACKUP_AGE_RECIPIENT must be 1 to 3 comma-separated public age recipients (age1...), no spaces"
        fi ;;
    esac
  fi

  # R4 transport, R5 endpoint isolation.
  if [ -n "$endpoint" ]; then
    case "$endpoint" in
      https://*) ;;
      *) err "NX_BACKUP_S3_ENDPOINT must start with https://" ;;
    esac
    host="${endpoint#*://}"
    host="${host%%/*}"
    host="${host%%:*}"
    case "$host" in
      object-storage|postgres) err "NX_BACKUP_S3_ENDPOINT must be an off-site endpoint, not an in-stack service" ;;
    esac
  fi

  # R5 isolation from the app's media storage (values compared, never printed).
  if [ -n "$app_bucket" ]; then
    [ "$bucket" != "$app_bucket" ] || err "NX_BACKUP_S3_BUCKET must differ from NX_S3_BUCKET"
    if [ -n "$app_access_key" ] && [ "$access_key" = "$app_access_key" ]; then
      err "NX_BACKUP_S3_ACCESS_KEY must differ from NX_S3_ACCESS_KEY"
    fi
    if [ -n "$app_secret_key" ] && [ "$secret_key" = "$app_secret_key" ]; then
      err "NX_BACKUP_S3_SECRET_KEY must differ from NX_S3_SECRET_KEY"
    fi
  fi
fi

# R6 shape of the optional settings.
prefix="${NX_BACKUP_S3_PREFIX:-}"
if [ -n "$prefix" ] && ! match "$prefix" '^[a-z0-9][a-z0-9/_-]*/$'; then
  err "NX_BACKUP_S3_PREFIX is invalid (lowercase letters, digits, / _ -, must end with /)"
fi
at="${NX_BACKUP_AT_UTC:-}"
if [ -n "$at" ] && ! match "$at" '^([01][0-9]|2[0-3]):[0-5][0-9]$'; then
  err "NX_BACKUP_AT_UTC is invalid (HH:MM, 24 hour clock)"
fi
for name in NX_BACKUP_KEEP_DAILY NX_BACKUP_KEEP_WEEKLY NX_BACKUP_KEEP_MONTHLY NX_BACKUP_KEEP_PREDEPLOY; do
  eval "v=\${$name:-}"
  [ -n "$v" ] || continue
  if ! match "$v" '^[0-9]{1,3}$'; then
    err "$name must be a whole number (0-999)"
    continue
  fi
  n="$(printf '%s' "$v" | sed 's/^0*//')"
  [ -n "$n" ] || n=0
  case "$name" in
    NX_BACKUP_KEEP_DAILY|NX_BACKUP_KEEP_PREDEPLOY)
      [ "$n" -ge 1 ] || err "$name must be at least 1" ;;
  esac
done

if [ "$bad" -ne 0 ]; then exit 1; fi
if [ "$configured" -eq 1 ]; then
  echo "OK: $target backup configuration is valid."
else
  echo "OK: $target has no backup target configured; backups are disabled."
fi
