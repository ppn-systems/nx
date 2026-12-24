#!/usr/bin/env bash
# Runs ON the deploy host (copied by .github/workflows/deploy.yml).
# Usage: remote-deploy.sh <deploy_path> <version> <staging|production>
# Reads (and then deletes) .env.fragment and .ghcr-login in <deploy_path>.
set -euo pipefail

deploy_path="${1:?usage: remote-deploy.sh <deploy_path> <version> <staging|production>}"

# Installed before anything else can fail (version check, cd, sourcing the lib, login): runs on every
# exit path so the registry credential and the config fragment never stay on the host.
# shellcheck disable=SC2329 # called by the trap
cleanup() {
  local rc=$?
  rm -f -- "$deploy_path/.env.fragment" "$deploy_path/.ghcr-login"
  docker logout ghcr.io >/dev/null 2>&1 || true
  return "$rc"
}
trap cleanup EXIT

version="${2:?usage: remote-deploy.sh <deploy_path> <version> <staging|production>}"
cd "$deploy_path"
# The target decides whether a database backup is mandatory (production) or optional (staging).
target="${3:-}"
if [ "$target" != staging ] && [ "$target" != production ]; then
  echo "usage: remote-deploy.sh <deploy_path> <version> <staging|production>" >&2
  exit 2
fi
umask 077
# shellcheck disable=SC1091
. ./deploy-lib.sh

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

# .ghcr-login holds two plain lines (GHCR_USER=, GHCR_TOKEN=); it is parsed, never sourced.
GHCR_USER=""
GHCR_TOKEN=""
while IFS= read -r line || [ -n "$line" ]; do
  case "$line" in
    GHCR_USER=*) GHCR_USER="${line#GHCR_USER=}" ;;
    GHCR_TOKEN=*) GHCR_TOKEN="${line#GHCR_TOKEN=}" ;;
  esac
done < .ghcr-login
[ -n "$GHCR_USER" ] && [ -n "$GHCR_TOKEN" ] || { echo "Registry credential file is incomplete." >&2; exit 1; }
printf '%s' "$GHCR_TOKEN" | docker login ghcr.io -u "$GHCR_USER" --password-stdin >/dev/null

# Backup configuration guard (same rules as the workflow step, again on the host). .env is sourced in a
# subshell only (values are single-quoted by the upsert above); no value is ever printed.
# shellcheck disable=SC1091 # .env exists on the host only
( set -a; . ./.env; TARGET="$target" sh ./backup/check-config.sh ) || { echo "Backup configuration is invalid; deploy aborted before any change." >&2; exit 1; }

compose_base=(docker compose -f docker-compose.yml --env-file .env)
all_connectors=(zalo messenger)
profile_args=()
selected_connectors=()
backup_enabled=0
push_enabled=0
tunnel_enabled=0

# env_value <KEY>: last value of KEY in .env without the single quotes (empty when absent).
env_value() { grep "^${1}=" .env | tail -n1 | cut -d= -f2- | tr -d "'" || true; }

# all_set <KEY...>: true when every key holds something other than whitespace in .env (the same rule
# as is_set in resolve-features.sh).
all_set() {
  local key
  for key in "$@"; do
    case "$(env_value "$key")" in
      *[![:space:]]*) ;;
      *) return 1 ;;
    esac
  done
}

# (Re)build the compose profile selection from the CURRENT .env. Called at start and again
# after a rollback restores .env.previous, so the rollback never reuses the failed selection.
resolve_profiles() {
  local connectors item
  local -a connector_items
  profile_args=()
  selected_connectors=()
  # Encrypted off-site backups: enabled when the whole required set is present (check-config.sh already
  # guaranteed it is all-or-nothing; none set = disabled on every target, with a warning on production).
  backup_enabled=1
  for item in NX_BACKUP_AGE_RECIPIENT NX_BACKUP_S3_ENDPOINT NX_BACKUP_S3_BUCKET NX_BACKUP_S3_ACCESS_KEY NX_BACKUP_S3_SECRET_KEY; do
    [ -n "$(env_value "$item")" ] || backup_enabled=0
  done
  if [ "$backup_enabled" -eq 1 ]; then
    profile_args+=(--profile backup)
  fi
  # Public access: the tunnel runs only with a token.
  tunnel_enabled=0
  if all_set CLOUDFLARE_TUNNEL_TOKEN; then
    tunnel_enabled=1
    profile_args+=(--profile tunnel)
  fi
  # Push satellite: runs when at least one provider has its complete key group.
  push_enabled=0
  if all_set FCM_PROJECT_ID FCM_SERVICE_ACCOUNT_JSON_B64 \
     || all_set APNS_AUTH_KEY_P8_B64 APNS_KEY_ID APNS_TEAM_ID APNS_BUNDLE_ID \
     || all_set WNS_CLIENT_ID WNS_CLIENT_SECRET; then
    push_enabled=1
    profile_args+=(--profile push)
  fi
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
  # Same for the backup service: when the (possibly rolled-back) configuration has no backup target,
  # a running db-backup container must not keep running with the old settings.
  if [ "$backup_enabled" -ne 1 ]; then
    "${compose_base[@]}" --profile backup rm -sf db-backup || return 1
  fi
  # Likewise for the tunnel and the push satellite when their profile is off.
  if [ "$tunnel_enabled" -ne 1 ]; then
    "${compose_base[@]}" --profile tunnel rm -sf cloudflared || return 1
  fi
  if [ "$push_enabled" -ne 1 ]; then
    "${compose_base[@]}" --profile push rm -sf fcm || return 1
  fi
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

# `up -d` waits for the one-shot *-init services to complete. Bound it so an image that never
# exits them (e.g. one that ignores NX_MIGRATE_ONLY) fails fast instead of hanging until the job times out.
up_timeout="${NX_DEPLOY_UP_TIMEOUT:-900}"
deploy_stack() {
  local rc=0
  compose pull || return 1
  stop_deselected_connectors || return 1
  note_restarts
  timeout "$up_timeout" "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} up -d --remove-orphans || rc=$?
  if [ "$rc" -eq 124 ]; then
    echo "compose up did not finish within ${up_timeout}s (a one-shot -init service did not complete). Automatic rollback to an image older than the runtime-role change (prompt 46) is not supported: older images ignore NX_MIGRATE_ONLY." >&2
    # The limit ends the compose client only: a migration goes on in its container. Stop it (it cancels and rolls
    # back) before anything else starts.
    timeout 60 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} stop migrate-init || { echo "migrate-init could not be stopped and may still be migrating; not rolling back." >&2; exit 1; }
  fi
  return "$rc"
}

# Mandatory pre-deploy database backup (once, before the first pull/up and any migration). A failure aborts
# the deploy with exit 1 and NO rollback: nothing has changed yet. Never called from deploy_stack/rollback.
predeploy_backup() {
  local label="predeploy-${version}"
  if [ "$backup_enabled" -ne 1 ]; then
    echo "No backup target configured for $target; skipping pre-deploy backup."
    return 0
  fi
  if ! [[ $label =~ ^predeploy-[0-9A-Za-z][0-9A-Za-z._-]{0,127}$ ]]; then
    echo "Invalid version for a backup label." >&2
    return 1
  fi
  if [ -z "$(compose ps -q postgres 2>/dev/null || true)" ]; then
    if grep -Eq '(^|_)nx_postgres_data$' <<<"$(docker volume ls -q)"; then
      echo "The PostgreSQL volume exists but postgres is not running; refusing to deploy without a backup." >&2
      return 1
    fi
    echo "no database yet, skipping pre-deploy backup"
    return 0
  fi
  echo "Taking the pre-deploy backup ($label)."
  if compose pull db-backup \
     && timeout 600 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} run --rm --no-deps db-backup once "$label"; then
    echo "Pre-deploy backup finished."
    return 0
  fi
  echo "Pre-deploy backup failed; deploy aborted before pulling images or running migrations." >&2
  return 1
}

# Hook called by pre_deploy_checks (after prune and the disk guard, before any pull).
pre_deploy_backup_hook() { predeploy_backup; }

pre_deploy_checks() {
  local previous_tag
  previous_tag="$(rollback_target .env.previous "$version" || true)"
  echo "Previous healthy tag: ${previous_tag:-none}; deploying $version"
  prune_unused_images "$(rollback_tag_of .env)" "$(rollback_tag_of .env.previous)"
  check_free_space "$(docker info -f '{{.DockerRootDir}}')" "${NX_DEPLOY_MIN_FREE_KB:-2097152}" || return 1
  pre_deploy_backup_hook
}

pre_deploy_checks || exit 1

if deploy_stack && gate "$(env_value NX_WS_PORT)"; then
  cp .env .env.previous
  prune_unused_images "$(rollback_tag_of .env)" "$(rollback_tag_of .env.previous)"
  echo "Deployed version $version: healthy."
  exit 0
fi

echo "Deploy or health gate failed for $version." >&2
compose ps >&2 || true
# The rollback recreates migrate-init, and its log goes with the old container. Reading it must change nothing.
timeout 60 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} logs --tail=50 migrate-init >&2 || true
previous="$(rollback_target .env.previous "$version" || true)"
if [ -n "$previous" ] && [ "$previous" != "$version" ]; then
  echo "Rolling back to $previous" >&2
  cp .env.previous .env
  resolve_profiles
  deploy_stack && gate "$(env_value NX_WS_PORT)" || echo "Rollback to $previous is also unhealthy." >&2
else
  echo "No previous tag to roll back to." >&2
fi
exit 1
