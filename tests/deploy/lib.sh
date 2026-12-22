# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Shared helpers for the deploy shell tests. Bash + coreutils only here: no Docker, no network, no real
# pg_dump / age / aws (stubs are placed first on PATH inside a throwaway sandbox).

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
BACKUP_SH="$REPO_ROOT/deploy/backup/backup.sh"
CHECK_CONFIG_SH="$REPO_ROOT/deploy/backup/check-config.sh"
CURRENT_TEST="(none)"

fail() { echo "FAIL $CURRENT_TEST: $*" >&2; exit 1; }
assert_eq() { [ "$1" = "$2" ] || fail "${3:-assert_eq}: expected '$2' got '$1'"; }
assert_contains() { case "$1" in *"$2"*) ;; *) fail "${3:-assert_contains}: missing '$2'" ;; esac; }
assert_not_contains() { case "$1" in *"$2"*) fail "${3:-assert_not_contains}: found '$2'" ;; esac; }
assert_file_missing() { [ ! -e "$1" ] || fail "${2:-file should not exist}: $1"; }

# new_sandbox: sets SANDBOX (stubs in $SANDBOX/bin, prepended to PATH) and removes it on exit.
new_sandbox() {
  SANDBOX="$(mktemp -d)"
  trap 'rm -rf "$SANDBOX"' EXIT
  mkdir -p "$SANDBOX/bin" "$SANDBOX/spool" "$SANDBOX/identity" "$SANDBOX/s3"
  : > "$SANDBOX/calls.log"
  export SANDBOX
  export PATH="$SANDBOX/bin:$PATH"
  install_stubs
}

install_stubs() {
  cat > "$SANDBOX/bin/pg_dump" <<'STUB'
#!/usr/bin/env bash
echo "pg_dump host=${PGHOST:-} user=${PGUSER:-} db=${PGDATABASE:-}" >> "$SANDBOX/calls.log"
if [ -n "${STUB_PG_DUMP_DELAY:-}" ]; then sleep "$STUB_PG_DUMP_DELAY"; fi
if [ -n "${STUB_PG_DUMP_RC:-}" ]; then printf 'FAKE'; exit "$STUB_PG_DUMP_RC"; fi
printf 'FAKEDUMP'
STUB
  cat > "$SANDBOX/bin/age" <<'STUB'
#!/usr/bin/env bash
recips=""
while [ $# -gt 0 ]; do
  case "$1" in -r) recips="$recips $2"; shift 2 ;; *) shift ;; esac
done
echo "age recipients:$recips" >> "$SANDBOX/calls.log"
if [ -n "${STUB_AGE_RC:-}" ]; then exit "$STUB_AGE_RC"; fi
printf 'AGE:'
cat
STUB
  cat > "$SANDBOX/bin/aws" <<'STUB'
#!/usr/bin/env bash
# Implements exactly: s3 cp, s3 rm, s3api head-object, s3api list-objects-v2. Prints nothing else, never its arguments.
args=("$@")
i=0
while [ $i -lt ${#args[@]} ]; do
  if [ "${args[$i]}" = "--endpoint-url" ]; then unset 'args[i]' 'args[i+1]'; i=$((i + 2)); else i=$((i + 1)); fi
done
set -- "${args[@]}"
svc="$1"; cmd="$2"; shift 2
echo "aws $svc $cmd" >> "$SANDBOX/calls.log"
opt() { # opt <name>
  local n="$1"; shift
  while [ $# -gt 0 ]; do if [ "$1" = "$n" ]; then echo "$2"; return; fi; shift; done
}
case "$svc $cmd" in
  "s3 cp")
    [ "${STUB_AWS_FAIL:-}" = cp ] && exit 1
    src="$1"; dest="${2#s3://}"; bucket="${dest%%/*}"; key="${dest#*/}"
    mkdir -p "$SANDBOX/s3/$bucket/$(dirname "$key")"
    cp "$src" "$SANDBOX/s3/$bucket/$key" ;;
  "s3 rm")
    [ "${STUB_AWS_FAIL:-}" = rm ] && exit 1
    dest="${1#s3://}"; rm -f "$SANDBOX/s3/${dest}" ;;
  "s3api head-object")
    [ "${STUB_AWS_FAIL:-}" = head ] && exit 1
    f="$SANDBOX/s3/$(opt --bucket "$@")/$(opt --key "$@")"
    [ -f "$f" ] || exit 1
    size="$(wc -c < "$f" | tr -d ' ')"
    [ "${STUB_AWS_SIZE_LIE:-}" = 1 ] && size=$((size + 1))
    echo "$size" ;;
  "s3api list-objects-v2")
    [ "${STUB_AWS_FAIL:-}" = list ] && exit 1
    root="$SANDBOX/s3/$(opt --bucket "$@")"; prefix="$(opt --prefix "$@")"
    out=""
    if [ -d "$root" ]; then
      while IFS= read -r f; do
        k="${f#"$root"/}"
        case "$k" in "$prefix"*) out="${out:+$out$'\t'}$k" ;; esac
      done < <(find "$root" -type f | LC_ALL=C sort)
    fi
    echo "${out:-None}" ;;
  *) exit 2 ;;
esac
STUB
  # The journal queries of backup.sh: the digest line and the COPY. STUB_JOURNAL is the current content of the table.
  cat > "$SANDBOX/bin/psql" <<'STUB'
#!/usr/bin/env bash
echo "psql host=${PGHOST:-} user=${PGUSER:-} db=${PGDATABASE:-}" >> "$SANDBOX/calls.log"
if [ -n "${STUB_PSQL_RC:-}" ]; then echo "ERROR: SENTINEL-PROVIDER-ID" >&2; exit "$STUB_PSQL_RC"; fi
sql="${!#}"
case "$sql" in
  COPY*) [ -z "${STUB_JOURNAL:-}" ] || printf '%s\n' "$STUB_JOURNAL" ;;
  *) printf '%s %s\n' "$(printf '%s' "${STUB_JOURNAL:-}" | grep -c .)" "$(printf '%s' "${STUB_JOURNAL:-}" | md5sum | cut -c1-32)" ;;
esac
STUB
  chmod +x "$SANDBOX/bin/"*
}

# Valid backup environment with sentinel secrets (the tests assert these never reach any output).
backup_env() {
  export NX_BACKUP_SOURCE_ONLY=
  export POSTGRES_PASSWORD=SENTINEL-PW
  export NX_BACKUP_AGE_RECIPIENT=age1exampleexampleexampleexampleexample
  export NX_BACKUP_S3_ENDPOINT=https://sentinel.invalid
  export NX_BACKUP_S3_BUCKET=SENTINEL-BUCKET
  export NX_BACKUP_S3_ACCESS_KEY=SENTINEL-AK
  export NX_BACKUP_S3_SECRET_KEY=SENTINEL-SK
  export NX_BACKUP_S3_PREFIX=nx/
  export NX_BACKUP_SPOOL="$SANDBOX/spool"
  export NX_BACKUP_IDENTITY_DIR="$SANDBOX/identity"
  export TMPDIR="$SANDBOX"
  unset NX_BACKUP_KEEP_DAILY NX_BACKUP_KEEP_WEEKLY NX_BACKUP_KEEP_MONTHLY NX_BACKUP_KEEP_PREDEPLOY \
    STUB_PG_DUMP_RC STUB_PG_DUMP_DELAY STUB_AGE_RC STUB_AWS_FAIL STUB_AWS_SIZE_LIE \
    STUB_PSQL_RC STUB_JOURNAL
}

# run_backup <args...>: runs backup.sh; sets RC and OUT (stdout+stderr).
run_backup() {
  RC=0
  OUT="$(bash "$BACKUP_SH" "$@" 2>&1)" || RC=$?
}

# Number of s3 objects under the fake bucket.
s3_objects() { find "$SANDBOX/s3" -type f 2>/dev/null | LC_ALL=C sort; }

# Every test file calls run_tests: runs each function named t_* in its own subshell; stops at the first failure.
run_tests() {
  local fn
  for fn in $(compgen -A function | grep '^t_' | LC_ALL=C sort); do
    CURRENT_TEST="${fn#t_}"
    if ( CURRENT_TEST="${fn#t_}"; "$fn" ); then
      echo "ok ${fn#t_}"
    else
      echo "FAIL ${fn#t_}" >&2
      exit 1
    fi
  done
}
