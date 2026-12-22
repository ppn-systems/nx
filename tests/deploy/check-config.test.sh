#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Table-driven tests for deploy/backup/check-config.sh. Usage: bash tests/deploy/check-config.test.sh
set -uo pipefail
# shellcheck source=lib.sh
. "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

VALID_RECIPIENT=age1exampleexampleexampleexampleexample
VALID_RECIPIENT2=age1exampletwoexampletwoexampletwoexample

# cc <TARGET> [VAR=value ...]: runs the checker in a clean environment; sets RC and OUT.
cc() {
  local target="$1"; shift
  RC=0
  OUT="$(env -i PATH="$PATH" TARGET="$target" "$@" sh "$CHECK_CONFIG_SH" 2>&1)" || RC=$?
}

# Full valid backup set.
valid=(
  "NX_BACKUP_AGE_RECIPIENT=$VALID_RECIPIENT"
  "NX_BACKUP_S3_ENDPOINT=https://backup.example.invalid"
  "NX_BACKUP_S3_BUCKET=nx-backup-bucket"
  "NX_BACKUP_S3_ACCESS_KEY=BACKUP-ACCESS-SENTINEL"
  "NX_BACKUP_S3_SECRET_KEY=BACKUP-SECRET-SENTINEL"
)
app=("NX_S3_BUCKET=nx-media-bucket" "NX_S3_ACCESS_KEY=APP-ACCESS-SENTINEL" "NX_S3_SECRET_KEY=APP-SECRET-SENTINEL")

# with <NAME=value> ...: valid set with the listed variables replaced/added.
with() {
  local -a out=()
  local kv name replaced
  for kv in "${valid[@]}"; do
    replaced=0
    for o in "$@"; do [ "${o%%=*}" = "${kv%%=*}" ] && replaced=1; done
    [ "$replaced" = 1 ] || out+=("$kv")
  done
  for o in "$@"; do out+=("$o"); done
  printf '%s\n' "${out[@]}"
}
run_with() { # run_with <target> [NAME=value ...]  (app vars always present)
  local target="$1"; shift
  local -a envs=()
  mapfile -t envs < <(with "$@")
  cc "$target" "${envs[@]}" "${app[@]}"
}

expect_fail() { # expect_fail <error-name>...: RC=1 and each name appears in an ::error:: line
  [ "$RC" = 1 ] || fail "expected exit 1, got $RC: $OUT"
  local n
  for n in "$@"; do assert_contains "$OUT" "::error::" "error prefix"; printf '%s\n' "$OUT" | grep '::error::' | grep -q "$n" || fail "no error naming $n: $OUT"; done
}

t_production_with_nothing_warns_listing_all_five_names_and_passes() {
  cc production "${app[@]}"
  assert_eq "$RC" 0
  local n
  for n in NX_BACKUP_AGE_RECIPIENT NX_BACKUP_S3_ENDPOINT NX_BACKUP_S3_BUCKET NX_BACKUP_S3_ACCESS_KEY NX_BACKUP_S3_SECRET_KEY; do
    printf '%s\n' "$OUT" | grep '::warning::' | grep -q "$n" || fail "no warning naming $n: $OUT"
  done
  case "$OUT" in *"::error::"*) fail "unexpected error: $OUT" ;; esac
}

t_production_with_one_key_fails_all_or_nothing() {
  cc production "${app[@]}" NX_BACKUP_S3_BUCKET=nx-backup-bucket
  expect_fail NX_BACKUP_AGE_RECIPIENT
}

t_staging_with_nothing_passes() {
  cc staging
  assert_eq "$RC" 0
  assert_contains "$OUT" "has no backup target"
}

t_staging_with_one_key_fails_all_or_nothing() {
  cc staging NX_BACKUP_S3_BUCKET=nx-backup-bucket
  expect_fail NX_BACKUP_AGE_RECIPIENT
}

t_production_fully_valid_passes() {
  run_with production
  assert_eq "$RC" 0 "$OUT"
  assert_contains "$OUT" "OK: production backup configuration is valid."
}

t_staging_fully_valid_passes() {
  run_with staging
  assert_eq "$RC" 0 "$OUT"
}

t_private_identity_is_rejected_and_never_echoed() {
  run_with production NX_BACKUP_AGE_RECIPIENT=AGE-SECRET-KEY-EXAMPLE
  expect_fail NX_BACKUP_AGE_RECIPIENT
  assert_not_contains "$OUT" "AGE-SECRET-KEY-EXAMPLE"
}

t_http_endpoint_fails() {
  run_with production NX_BACKUP_S3_ENDPOINT=http://backup.example.invalid
  expect_fail NX_BACKUP_S3_ENDPOINT
}

t_bucket_equal_to_app_bucket_fails_without_printing_it() {
  run_with production NX_BACKUP_S3_BUCKET=nx-media-bucket
  expect_fail NX_BACKUP_S3_BUCKET
  assert_not_contains "$OUT" "nx-media-bucket"
}

t_access_key_equal_to_app_key_fails() {
  run_with production NX_BACKUP_S3_ACCESS_KEY=APP-ACCESS-SENTINEL
  expect_fail NX_BACKUP_S3_ACCESS_KEY
  assert_not_contains "$OUT" "APP-ACCESS-SENTINEL"
}

t_secret_key_equal_to_app_secret_fails_without_printing_it() {
  run_with production NX_BACKUP_S3_SECRET_KEY=APP-SECRET-SENTINEL
  expect_fail NX_BACKUP_S3_SECRET_KEY
  assert_not_contains "$OUT" "APP-SECRET-SENTINEL"
}

t_empty_app_bucket_does_not_trigger_isolation_rule() {
  local -a envs=()
  mapfile -t envs < <(with)
  cc production "${envs[@]}"
  assert_eq "$RC" 0 "$OUT"
}

t_in_stack_endpoint_host_fails() {
  run_with production NX_BACKUP_S3_ENDPOINT=https://object-storage:8333
  expect_fail NX_BACKUP_S3_ENDPOINT
}

t_bad_prefix_fails() {
  run_with production NX_BACKUP_S3_PREFIX=Bad/Prefix
  expect_fail NX_BACKUP_S3_PREFIX
  run_with production NX_BACKUP_S3_PREFIX=noslash
  expect_fail NX_BACKUP_S3_PREFIX
  run_with production NX_BACKUP_S3_PREFIX=nx/
  assert_eq "$RC" 0 "$OUT"
}

t_bad_time_fails() {
  run_with production NX_BACKUP_AT_UTC=24:00
  expect_fail NX_BACKUP_AT_UTC
  run_with production NX_BACKUP_AT_UTC=19:00
  assert_eq "$RC" 0 "$OUT"
}

t_keep_daily_zero_fails() {
  run_with production NX_BACKUP_KEEP_DAILY=0
  expect_fail NX_BACKUP_KEEP_DAILY
}

t_keep_predeploy_zero_fails() {
  run_with production NX_BACKUP_KEEP_PREDEPLOY=0
  expect_fail NX_BACKUP_KEEP_PREDEPLOY
}

t_keep_monthly_zero_is_allowed() {
  run_with production NX_BACKUP_KEEP_MONTHLY=0
  assert_eq "$RC" 0 "$OUT"
  run_with production NX_BACKUP_KEEP_MONTHLY=abc
  expect_fail NX_BACKUP_KEEP_MONTHLY
}

t_three_recipients_pass_four_fail() {
  run_with production "NX_BACKUP_AGE_RECIPIENT=$VALID_RECIPIENT,$VALID_RECIPIENT2,age1examplethreeexamplethreeexample"
  assert_eq "$RC" 0 "$OUT"
  run_with production "NX_BACKUP_AGE_RECIPIENT=$VALID_RECIPIENT,$VALID_RECIPIENT2,age1examplethreeexamplethreeexample,age1examplefourexamplefourexamplefour"
  expect_fail NX_BACKUP_AGE_RECIPIENT
  run_with production "NX_BACKUP_AGE_RECIPIENT=$VALID_RECIPIENT, $VALID_RECIPIENT2"
  expect_fail NX_BACKUP_AGE_RECIPIENT
}

t_invalid_target_fails() {
  cc bogus
  [ "$RC" = 1 ] || fail "exit $RC"
}

run_tests
