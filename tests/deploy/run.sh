#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs the backup shell tests (bash + coreutils + tar only; no Docker, no network).
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
total=0
for t in backup.test.sh check-config.test.sh; do
  out="$(bash "$here/$t")" || { printf '%s\n' "$out"; echo "FAILED: $t" >&2; exit 1; }
  printf '%s\n' "$out"
  total=$((total + $(printf '%s\n' "$out" | grep -c '^ok ')))
done
echo "deploy shell tests: $total passed"
