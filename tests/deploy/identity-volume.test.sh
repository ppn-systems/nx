#!/usr/bin/env bash
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Runs the identity archive inside the real db-backup image against a volume owned as the Host leaves it: the other
# backup tests run as one user on a directory, so they cannot see a permission problem. Needs Docker and network
# access for the image build. Without Docker it is skipped, except in CI where that is a failure.
# NX_TEST_DOCKER_BUILD_ARGS adds flags to `docker build` (for example a proxy).
# Usage: bash tests/deploy/identity-volume.test.sh
set -uo pipefail
# shellcheck source=lib.sh
. "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

if ! docker info >/dev/null 2>&1; then
  if [ -n "${CI:-}" ]; then
    echo "FAIL identity volume tests: Docker is not available in CI" >&2
    exit 1
  fi
  echo "skip identity volume tests: Docker is not available"
  exit 0
fi

IMAGE="nx-db-backup-test:$$"
IDENTITY_VOLUME="nx-test-identity-$$"
SPOOL_VOLUME="nx-test-spool-$$"
FRESH_VOLUME="nx-test-fresh-$$"

cleanup() {
  docker volume rm -f "$IDENTITY_VOLUME" "$SPOOL_VOLUME" "$FRESH_VOLUME" >/dev/null 2>&1
  docker image rm -f "$IMAGE" >/dev/null 2>&1
}
trap cleanup EXIT

# The uid:gid that owns the identity volume, as the Host image declares it.
HOST_OWNER="$(sed -nE 's/^COPY --from=build --chown=([0-9]+:[0-9]+) \/identity .*/\1/p' "$REPO_ROOT/deploy/docker/host.Dockerfile")"
[ -n "$HOST_OWNER" ] || { echo "FAIL identity volume tests: no identity owner in host.Dockerfile" >&2; exit 1; }

# shellcheck disable=SC2086
if ! build_log="$(docker build ${NX_TEST_DOCKER_BUILD_ARGS:-} -f "$REPO_ROOT/deploy/docker/db-backup.Dockerfile" -t "$IMAGE" "$REPO_ROOT" 2>&1)"; then
  printf '%s\n' "$build_log" | tail -n 30 >&2
  echo "FAIL identity volume tests: the db-backup image does not build" >&2
  exit 1
fi

t_identity_archive_holds_the_key_the_host_wrote() {
  # What the Host leaves behind: its own directory, a private key with mode 600 and a public key.
  docker run --rm --user 0 -v "$IDENTITY_VOLUME:/identity" --entrypoint sh "$IMAGE" -c "
    printf synthetic-private > /identity/host.cert && printf synthetic-public > /identity/host.public &&
    chown -R $HOST_OWNER /identity && chmod 755 /identity && chmod 600 /identity/host.cert && chmod 644 /identity/host.public
  " || fail "cannot prepare the identity volume"

  # The image's own user, hardened and mounted as the compose service is. Only file names are printed.
  local out rc=0
  out="$(docker run --rm --read-only --cap-drop ALL --security-opt no-new-privileges:true --tmpfs /tmp \
    -v "$IDENTITY_VOLUME:/identity:ro" -v "$SPOOL_VOLUME:/spool" --entrypoint bash "$IMAGE" -c '
      age-keygen -o /tmp/drill.key >/dev/null 2>&1 || exit 1
      export NX_BACKUP_AGE_RECIPIENT="$(age-keygen -y /tmp/drill.key)"
      NX_BACKUP_SOURCE_ONLY=1 . /usr/local/bin/backup.sh
      identity_encrypt && age -d -i /tmp/drill.key "$LAST_FILE" | tar -t
    ' 2>&1)" || rc=$?
  assert_eq "$rc" 0 "identity archive: $out"
  printf '%s\n' "$out" | grep -qx './host.cert' || fail "host.cert is not in the archive: $out"
}

t_a_fresh_identity_volume_seeded_by_db_backup_stays_writable_for_the_host() {
  local owner
  owner="$(docker run --rm -v "$FRESH_VOLUME:/identity" --entrypoint stat "$IMAGE" -c %u:%g /identity)" || fail "stat"
  assert_eq "$owner" "$HOST_OWNER" "owner of a volume that db-backup mounted first"
}

run_tests
