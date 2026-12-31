#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs the backup shell tests and the environment bootstrap, smoke-test, image-pull helper, portal deployment, object-store entrypoint, server-country and PostgreSQL upgrade tests (bash + git + coreutils + tar + jq; no Docker, no network), and identity-volume.test.sh, which
# builds the db-backup image and is skipped on a machine without Docker (never in CI).
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
total=0
for t in backup.test.sh check-config.test.sh bootstrap-environments.test.sh identity-volume.test.sh smoke-lib.test.sh pull-images.test.sh admin-ref.test.sh admin-storage.test.sh object-storage-entrypoint.test.sh server-country.test.sh postgres-upgrade.test.sh; do
  out="$(bash "$here/$t")" || { printf '%s\n' "$out"; echo "FAILED: $t" >&2; exit 1; }
  printf '%s\n' "$out"
  total=$((total + $(printf '%s\n' "$out" | grep -c '^ok ' || true)))
done
echo "deploy shell tests: $total passed"
