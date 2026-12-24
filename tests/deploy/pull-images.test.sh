#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# pull-images.sh against a stand-in for docker: how often it tries, how long it waits and how it fails.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=lib.sh
source "$here/lib.sh"

# docker: `image inspect` knows only STUB_PRESENT; `pull` fails for its first STUB_PULL_FAILURES calls.
# sleep: only records how long it was asked to wait.
pull_sandbox() {
  new_sandbox
  cat > "$SANDBOX/bin/docker" <<'STUB'
#!/usr/bin/env bash
if [ "$1 $2" = "image inspect" ]; then [ "$3" = "${STUB_PRESENT:-}" ]; exit; fi
echo "pull ${!#}" >> "$SANDBOX/calls.log"
[ "$(grep -c '^pull ' "$SANDBOX/calls.log")" -gt "${STUB_PULL_FAILURES:-0}" ]
STUB
  cat > "$SANDBOX/bin/sleep" <<'STUB'
#!/usr/bin/env bash
echo "sleep $1" >> "$SANDBOX/calls.log"
STUB
  chmod +x "$SANDBOX/bin/docker" "$SANDBOX/bin/sleep"
  export PULL_BUILD_OUTPUT="$SANDBOX/build"
  unset PULL_ATTEMPTS PULL_DELAY STUB_PRESENT STUB_PULL_FAILURES
}

run_pull() {
  RC=0
  OUT="$(bash "$here/pull-images.sh" "$@" 2>&1)" || RC=$?
}

calls() { tr '\n' ',' < "$SANDBOX/calls.log"; }

t_pulls_after_two_refusals_with_a_growing_pause() {
  pull_sandbox
  STUB_PULL_FAILURES=2 run_pull a:1
  assert_eq "$RC" 0 "$OUT"
  assert_eq "$(calls)" "pull a:1,sleep 10,pull a:1,sleep 20,pull a:1,"
}

t_fails_with_a_clear_message_when_every_try_is_refused() {
  pull_sandbox
  STUB_PULL_FAILURES=100 run_pull a:1 b:1
  assert_eq "$RC" 1 "$OUT"
  assert_contains "$OUT" "::error::could not pull a:1: all 5 tries failed"
  assert_eq "$(calls)" "pull a:1,sleep 10,pull a:1,sleep 20,pull a:1,sleep 40,pull a:1,sleep 80,pull a:1,"
}

t_leaves_a_present_image_alone() {
  pull_sandbox
  STUB_PRESENT=a:1 run_pull a:1 b:1
  assert_eq "$RC" 0 "$OUT"
  assert_eq "$(calls)" "pull b:1,"
}

t_reads_the_reaper_from_the_built_package() {
  pull_sandbox
  mkdir -p "$PULL_BUILD_OUTPUT/Some.Tests/release"
  # As an assembly holds a string: every character followed by a zero byte.
  printf 'xx testcontainers/ryuk:9.8.7 yy' | sed 's/./&\n/g' | tr '\n' '\000' > "$PULL_BUILD_OUTPUT/Some.Tests/release/Testcontainers.dll"
  run_pull --reaper a:1
  assert_eq "$RC" 0 "$OUT"
  assert_eq "$(calls)" "pull testcontainers/ryuk:9.8.7,pull a:1,"
}

t_goes_on_without_a_reaper_reference() {
  pull_sandbox
  run_pull --reaper a:1
  assert_eq "$RC" 0 "$OUT"
  assert_contains "$OUT" "::warning::no reaper reference"
  assert_eq "$(calls)" "pull a:1,"
}

run_tests
