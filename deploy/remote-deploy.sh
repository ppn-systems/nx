#!/usr/bin/env bash
# Runs ON the deploy host (copied by .github/workflows/deploy.yml).
# Usage: remote-deploy.sh <deploy_path> <version>
# Reads (and then deletes) .env.fragment and .ghcr-login in <deploy_path>.
set -euo pipefail

deploy_path="${1:?usage: remote-deploy.sh <deploy_path> <version>}"
version="${2:?usage: remote-deploy.sh <deploy_path> <version>}"
cd "$deploy_path"
umask 077

touch .env
# .env.previous always holds the last HEALTHY configuration: it is refreshed only
# after a successful gate (below), never at the start of a run.
[ -f .env.previous ] || cp .env .env.previous

# Upsert KEY='value' lines from the fragment into .env (values are single-quoted
# so compose does not interpolate '$' inside passwords).
while IFS= read -r line || [ -n "$line" ]; do
  [ -z "$line" ] && continue
  key="${line%%=*}"
  value="${line#*=}"
  grep -v "^${key}=" .env > .env.tmp || true
  printf "%s='%s'\n" "$key" "$value" >> .env.tmp
  mv .env.tmp .env
done < .env.fragment
rm -f .env.fragment

# shellcheck disable=SC1091
. ./.ghcr-login
printf '%s' "$GHCR_TOKEN" | docker login ghcr.io -u "$GHCR_USER" --password-stdin >/dev/null
rm -f .ghcr-login

compose_base=(docker compose -f docker-compose.yml --env-file .env)
all_connectors=(zalo messenger)
profile_args=()
selected_connectors=()

# (Re)build the compose profile selection from the CURRENT .env. Called at start and again
# after a rollback restores .env.previous, so the rollback never reuses the failed selection.
resolve_profiles() {
  local connectors item
  local -a connector_items
  profile_args=()
  selected_connectors=()
  # Optional self-host object storage (SeaweedFS): NX_SELF_HOST_STORAGE=true in .env.
  if grep -Eq "^NX_SELF_HOST_STORAGE='?true'?$" .env; then
    profile_args+=(--profile self-host-storage)
  fi
  # Optional connectors: NX_OMNICHANNEL_CONNECTORS='zalo,messenger' in .env (one profile per connector).
  connectors="$(grep '^NX_OMNICHANNEL_CONNECTORS=' .env | tail -n1 | cut -d= -f2- | tr -d "'" || true)"
  IFS=',' read -r -a connector_items <<<"$connectors"
  for item in ${connector_items[@]+"${connector_items[@]}"}; do
    item="${item// /}"
    case "$item" in
      '') ;;
      zalo|messenger) profile_args+=(--profile "connector-$item"); selected_connectors+=("$item") ;;
      *) echo "Unknown NX_OMNICHANNEL_CONNECTORS item" >&2; exit 1 ;;
    esac
  done
}

compose() { "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} "$@"; }

# Connectors that are not selected keep their container (an inactive profile is not an orphan),
# so stop and remove them explicitly. Both profiles are passed so the service is addressable.
# Only containers are removed: PostgreSQL inbox/outbox rows stay, re-enabling resumes.
stop_deselected_connectors() {
  local name item selected
  for name in "${all_connectors[@]}"; do
    selected=0
    for item in ${selected_connectors[@]+"${selected_connectors[@]}"}; do
      if [ "$item" = "$name" ]; then selected=1; fi
    done
    if [ "$selected" -eq 1 ]; then continue; fi
    "${compose_base[@]}" --profile connector-zalo --profile connector-messenger rm -sf "connector-${name}" || return 1
  done
}

resolve_profiles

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
  for _ in {1..24}; do
    if healthy; then return 0; fi
    sleep 5
  done
  return 1
}

# `up -d` waits for the one-shot *-init services to complete. Bound it so an image that never
# exits them (e.g. one that ignores NX_MIGRATE_ONLY) fails fast instead of hanging until the job times out.
up_timeout="${NX_DEPLOY_UP_TIMEOUT:-300}"
deploy_stack() {
  local rc=0
  compose pull || return 1
  stop_deselected_connectors || return 1
  timeout "$up_timeout" "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} up -d --remove-orphans || rc=$?
  if [ "$rc" -eq 124 ]; then
    echo "compose up did not finish within ${up_timeout}s (a one-shot -init service did not complete). Automatic rollback to an image older than the runtime-role change (prompt 46) is not supported: older images ignore NX_MIGRATE_ONLY." >&2
  fi
  return "$rc"
}

if deploy_stack && gate; then
  cp .env .env.previous
  echo "Deployed version $version: healthy."
  exit 0
fi

echo "Deploy or health gate failed for $version." >&2
compose ps >&2 || true
previous="$(grep '^NX_IMAGE_TAG=' .env.previous | tail -n1 | cut -d= -f2- | tr -d "'" || true)"
if [ -n "$previous" ] && [ "$previous" != "$version" ]; then
  echo "Rolling back to $previous" >&2
  cp .env.previous .env
  resolve_profiles
  deploy_stack && gate || echo "Rollback to $previous is also unhealthy." >&2
else
  echo "No previous tag to roll back to." >&2
fi
exit 1
