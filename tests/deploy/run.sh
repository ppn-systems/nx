#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
<<<<<<< HEAD
# Runs the backup shell tests and the environment bootstrap, smoke-test, image-pull helper, portal deployment and object-store entrypoint tests (bash + git + coreutils + tar + jq; no Docker, no network), and identity-volume.test.sh, which
=======
# Runs the backup shell tests and the environment bootstrap, smoke-test, image-pull helper, portal-ref and server-country tests (bash + git + coreutils + tar + jq; no Docker, no network), and identity-volume.test.sh, which
>>>>>>> origin/master
# builds the db-backup image and is skipped on a machine without Docker (never in CI).
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
total=0
<<<<<<< HEAD
for t in backup.test.sh check-config.test.sh bootstrap-environments.test.sh identity-volume.test.sh smoke-lib.test.sh pull-images.test.sh admin-ref.test.sh admin-storage.test.sh object-storage-entrypoint.test.sh; do
=======
for t in backup.test.sh check-config.test.sh bootstrap-environments.test.sh identity-volume.test.sh smoke-lib.test.sh pull-images.test.sh admin-ref.test.sh server-country.test.sh; do
>>>>>>> origin/master
  out="$(bash "$here/$t")" || { printf '%s\n' "$out"; echo "FAILED: $t" >&2; exit 1; }
  printf '%s\n' "$out"
  total=$((total + $(printf '%s\n' "$out" | grep -c '^ok ' || true)))
done
echo "deploy shell tests: $total passed"
