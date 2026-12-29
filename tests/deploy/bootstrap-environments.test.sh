#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Which GitHub environments scripts/gh-bootstrap-environments.sh creates for --env. gh is a stub: nothing leaves the
# machine. Usage: bash tests/deploy/bootstrap-environments.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)/scripts/gh-bootstrap-environments.sh"
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
mkdir "$root/bin"
cat > "$root/bin/gh" <<'STUB'
#!/usr/bin/env bash
echo "$*" >> "$GH_LOG"
[ "$1 $2" != "repo view" ] || echo owner/name
STUB
chmod +x "$root/bin/gh"
# An empty answer to every prompt: no value is set.
for _ in $(seq 200); do echo; done > "$root/answers"
failures=0

# run <--env value>: sets RC and created, the environments that were created, in order.
run() {
  : > "$root/gh.log"
  RC=0
  PATH="$root/bin:$PATH" GH_LOG="$root/gh.log" bash "$script" --env "$1" --only-required < "$root/answers" > "$root/out" 2>&1 || RC=$?
  created="$(sed -n 's|^api -X PUT repos/owner/name/environments/||p' "$root/gh.log" | tr '\n' ' ')"
}

# expect <case> <--env value> <exit code> <environments created>
expect() {
  run "$2"
  if [ "$RC" = "$3" ] && [ "$created" = "$4" ]; then
    echo "ok $1"
  else
    echo "FAIL $1: exit $RC, created '$created'" >&2
    failures=$((failures + 1))
  fi
}

expect bootstrap_both both 0 'staging production '
expect bootstrap_staging staging 0 'staging '
expect bootstrap_production production 0 'production '
expect bootstrap_customer sto 0 'sto '
expect bootstrap_name_with_digits_and_dash acme-2 0 'acme-2 '
expect bootstrap_rejects_uppercase Sto 2 ''
expect bootstrap_rejects_path 'sto/../x' 2 ''
expect bootstrap_rejects_leading_digit 1sto 2 ''
expect bootstrap_rejects_empty '' 2 ''
expect bootstrap_rejects_newline $'sto\nx' 2 ''
expect bootstrap_rejects_long "a$(printf '%032d' 0)" 2 ''

[ "$failures" -eq 0 ] || exit 1
