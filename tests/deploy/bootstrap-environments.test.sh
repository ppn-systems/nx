#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Which GitHub environments scripts/gh-bootstrap-environments.sh creates for --env, and what reaches each secret and
# variable. gh is a stub: nothing leaves the machine. Usage: bash tests/deploy/bootstrap-environments.test.sh
set -uo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)/scripts/gh-bootstrap-environments.sh"
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
mkdir "$root/bin"
cat > "$root/bin/gh" <<'STUB'
#!/usr/bin/env bash
echo "$*" >> "$GH_LOG"
case "$1 $2" in
  "repo view") echo owner/name ;;
  "secret set"|"variable set") cat > "$GH_VALUES/$3" ;;
esac
STUB
chmod +x "$root/bin/gh"
# An empty answer to every prompt: no value is set.
for _ in $(seq 200); do echo; done > "$root/answers"
failures=0

# run <--env value>: sets RC and created, the environments that were created, in order.
run() {
  : > "$root/gh.log"
  RC=0
  PATH="$root/bin:$PATH" GH_LOG="$root/gh.log" GH_VALUES="$root/values" bash "$script" --env "$1" --only-required < "$root/answers" > "$root/out" 2>&1 || RC=$?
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

# A made-up key in the shape of an OpenSSH private key.
begin="-----BEGIN OPENSSH ""PRIVATE KEY-----"
end="-----END OPENSSH ""PRIVATE KEY-----"
printf '%s\nbody-one\nbody-two\n%s\n' "$begin" "$end" > "$root/key"
printf 'body-one\n%s\n' "$end" > "$root/no-begin"
printf '%s\nbody-one\n' "$begin" > "$root/no-end"
echo 'ssh-ed25519 AAAA-made-up' > "$root/key.pub"

# enter <answer...>: the required values of one environment, asked in this order: DEPLOY_HOST, DEPLOY_USER,
# DEPLOY_SSH_KEY, POSTGRES_PASSWORD, NX_DB_RUNTIME_PASSWORD, ... What the script leaves unread goes to $root/rest.
enter() {
  : > "$root/gh.log"; rm -rf "$root/values"; mkdir "$root/values"
  # The remaining prompts get empty answers.
  { printf '%s\n' "$@"; cat "$root/answers"; } > "$root/entered"
  RC=0
  { PATH="$root/bin:$PATH" HOME="$root" GH_LOG="$root/gh.log" GH_VALUES="$root/values" \
      bash "$script" --env sto --only-required > "$root/out" 2>&1 || RC=$?
    cat > "$root/rest"; } < "$root/entered"
}

value_is() { [ "$(cat "$root/values/$1" 2>/dev/null)" = "$2" ]; }
result() { # result <case> <command...>
  local name="$1"; shift
  if "$@"; then echo "ok $name"; else echo "FAIL $name: exit $RC" >&2; failures=$((failures + 1)); fi
}

key_arrives_whole() {
  [ "$RC" = 0 ] && cmp -s "$root/key" "$root/values/DEPLOY_SSH_KEY" && value_is DEPLOY_HOST a-host &&
    value_is DEPLOY_USER a-user && value_is POSTGRES_PASSWORD pg-value && value_is NX_DB_RUNTIME_PASSWORD db-value &&
    ! grep -qF body-one "$root/gh.log" "$root/out"
}
enter a-host a-user "$root/key" pg-value db-value
result bootstrap_key_arrives_whole key_arrives_whole
# A path under the home directory, as it is typed.
# shellcheck disable=SC2088 # the script expands the tilde, not this shell
enter a-host a-user '~/key' pg-value db-value
result bootstrap_key_path_from_home key_arrives_whole

empty_path_skips() {
  [ "$RC" = 0 ] && [ ! -e "$root/values/DEPLOY_SSH_KEY" ] && value_is POSTGRES_PASSWORD pg-value
}
enter a-host a-user '' pg-value
result bootstrap_empty_key_path_skips empty_path_skips

# refused_at <name>: the script stopped there, set neither that value nor a later one, and left no input behind.
refused_at() {
  [ "$RC" = 2 ] && [ ! -e "$root/values/$1" ] && [ ! -e "$root/values/NX_BOOTSTRAP_OWNER_PASSWORD" ] &&
    value_is DEPLOY_HOST a-host && [ ! -s "$root/rest" ] && grep -q '^Refused: ' "$root/out" &&
    ! grep -qF body-one "$root/gh.log" "$root/out"
}
for bad in no-begin no-end key.pub; do
  enter a-host a-user "$root/$bad" pg-value db-value
  result "bootstrap_key_file_refused_$bad" refused_at DEPLOY_SSH_KEY
done
missing_file_refused() { refused_at DEPLOY_SSH_KEY && grep -q '^Refused: there is no file at that path\.' "$root/out"; }
enter a-host a-user "$root/missing" pg-value db-value
result bootstrap_key_file_refused_missing missing_file_refused
enter a-host a-user "$begin" body-one "$end" pg-value
result bootstrap_key_pasted_at_its_prompt refused_at DEPLOY_SSH_KEY
enter a-host a-user "$root/key" "$begin" body-one "$end"
result bootstrap_key_pasted_at_a_secret refused_at POSTGRES_PASSWORD
enter a-host "$begin" body-one "$end"
result bootstrap_key_pasted_at_another_prompt refused_at DEPLOY_USER

[ "$failures" -eq 0 ] || exit 1
