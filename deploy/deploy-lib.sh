# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Functions sourced by deploy/remote-deploy.sh (ON the deploy host) and by deploy/remote-deploy.test.sh.
# Needs `compose` (defined by the caller) for healthy/gate. Sets no shell options.

# NX_IMAGE_TAG recorded in <env_file> (empty when absent).
rollback_tag_of() {
  grep '^NX_IMAGE_TAG=' "${1:?env file}" | tail -n1 | cut -d= -f2- | tr -d "'" || true
}

# prune_unused_images [current_tag] [previous_tag]
# 1. Dangling images (untagged, so never a rollback target).
# 2. Tagged images older than NX_PRUNE_UNTIL_HOURS (default 7 days), removed one by ID, EXCEPT every
#    ghcr.io/ppn-systems/nx-* image whose tag is the current or the previous (rollback) tag: stopped
#    containers do not protect an image, so the rollback image is excluded explicitly. `image rm`
#    without force also refuses images that a container still uses. Never a broad host cleanup.
prune_unused_images() {
  local current="${1:-}" previous="${2:-}" hours="${NX_PRUNE_UNTIL_HOURS:-168}"
  local cutoff id ref created created_epoch protected_ids=" " line
  docker image prune -f >/dev/null || true
  cutoff=$(( $(date +%s) - hours * 3600 ))
  while read -r id ref; do
    case "$ref" in
      ghcr.io/ppn-systems/nx-*:*)
        if { [ -n "$current" ] && [ "${ref##*:}" = "$current" ]; } || { [ -n "$previous" ] && [ "${ref##*:}" = "$previous" ]; }; then
          protected_ids="$protected_ids$id "
        fi ;;
    esac
  done < <(docker image ls --format '{{.ID}} {{.Repository}}:{{.Tag}}' 2>/dev/null || true)
  while read -r id ref; do
    case "$ref" in *"<none>"*|'') continue ;; esac
    case "$protected_ids" in *" $id "*) continue ;; esac
    created="$(docker image inspect -f '{{.Created}}' "$id" 2>/dev/null || true)"
    created_epoch="$(date -d "$created" +%s 2>/dev/null || true)"
    case "$created_epoch" in ''|*[!0-9]*) continue ;; esac
    if [ "$created_epoch" -lt "$cutoff" ]; then
      docker image rm -- "$id" >/dev/null 2>&1 || true
    fi
  done < <(docker image ls --format '{{.ID}} {{.Repository}}:{{.Tag}}' 2>/dev/null || true)
}

# check_free_space <docker_root> <min_kb>: returns 1 (message on stderr) when the volume has less free space.
check_free_space() {
  local root="${1:?docker root}" min_kb="${2:?min kb}" avail
  avail="$(df -Pk -- "$root" | awk 'NR==2 {print $4}')"
  case "$avail" in
    ''|*[!0-9]*) avail="" ;;
  esac
  if [ -z "$avail" ] || [ "$avail" -lt "$min_kb" ]; then
    echo "Only $(( ${avail:-0} / 1024 )) MiB free on the Docker root volume after pruning — below the $(( min_kb / 1024 )) MiB safety margin. Refusing to pull: this is disk pressure, not a registry or network problem. Free space by hand (docker image ls; docker builder prune) and re-run." >&2
    return 1
  fi
}

# rollback_target <env_file> <version>: prints NX_IMAGE_TAG of <env_file>; returns 0 only when it is
# non-empty and different from <version>.
rollback_target() {
  local env_file="${1:?env file}" version="${2:?version}" tag
  tag="$(grep '^NX_IMAGE_TAG=' "$env_file" | tail -n1 | cut -d= -f2- | tr -d "'" || true)"
  printf '%s\n' "$tag"
  [ -n "$tag" ] && [ "$tag" != "$version" ]
}

healthy() {
  local svc cid state restarts health
  while IFS= read -r svc; do
    # One-shot init containers exit by design.
    case "$svc" in *-init) continue ;; esac
    cid="$(compose ps -q "$svc")"
    [ -n "$cid" ] || return 1
    state="$(docker inspect -f '{{.State.Status}}' "$cid")"
    restarts="$(docker inspect -f '{{.RestartCount}}' "$cid")"
    health="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$cid")"
    [ "$state" = "running" ] || return 1
    [ "$restarts" = "0" ] || return 1
    [ "$health" = "none" ] || [ "$health" = "healthy" ] || return 1
  done < <(compose config --services)
  docker run --rm --network nx_default curlimages/curl:8.11.1 \
    -fsS --max-time 5 http://sidecar:8080/healthz >/dev/null
}

gate() {
  local attempts="${NX_GATE_ATTEMPTS:-24}" i
  for ((i = 0; i < attempts; i++)); do
    if healthy; then return 0; fi
    sleep "${NX_GATE_INTERVAL:-5}"
  done
  return 1
}
