#!/usr/bin/env bash
# Runs ON the deploy host (copied by .github/workflows/deploy.yml).
# Usage: remote-deploy.sh <deploy_path> <version> <staging|production> <environment>
# <environment> is the GitHub environment of this deploy; <deploy_path>/.environment keeps it, and a deploy of
# another environment is refused before .env or a container changes (docs/deploy/brand-server.md).
# Reads (and then deletes) .env.fragment and .ghcr-login in <deploy_path>.
set -euo pipefail

deploy_path="${1:?usage: remote-deploy.sh <deploy_path> <version> <staging|production> <environment>}"

# Installed before anything else can fail (version check, cd, sourcing the lib, login): runs on every
# exit path so the registry credential and the config fragment never stay on the host.
# shellcheck disable=SC2329 # called by the trap
cleanup() {
  local rc=$?
  # Before anything else: an upgrade that was cut off (a lost connection, a signal) must not leave Nx down.
  if [ "${upgrade_open:-0}" = 1 ]; then
    trap '' HUP PIPE
    upgrade_log_only=1
    back_to_17 >> "$upgrade_log" 2>&1 || true
  fi
  # Then: a lost connection ends the script at its next line of output, and .env must not be left naming
  # a version that replaced nothing.
  if [ "${env_unapplied:-0}" = 1 ] && [ -n "$(rollback_tag_of "$deploy_path/.env.previous")" ]; then
    cp "$deploy_path/.env.previous" "$deploy_path/.env" || true
  fi
  rm -f -- "$deploy_path/.env.fragment" "$deploy_path/.ghcr-login"
  docker logout ghcr.io >/dev/null 2>&1 || true
  # The upgrade's files do not stay. The log does when nobody may have seen its content: the next deploy removes it.
  rm -f -- "$deploy_path/.postgres-upgrade-reason"
  [ "${upgrade_log_only:-0}" = 1 ] || rm -f -- "$deploy_path/postgres-upgrade.log"
  # The last line of the output, and of the summary of the workflow run.
  if [ -n "${postgres_note:-}" ]; then (trap '' PIPE; echo "$postgres_note") 2>/dev/null || true; fi
  return "$rc"
}
trap cleanup EXIT

version="${2:?usage: remote-deploy.sh <deploy_path> <version> <staging|production> <environment>}"
cd "$deploy_path"
# The target decides whether a database backup is mandatory (production) or optional (staging).
target="${3:-}"
if [ "$target" != staging ] && [ "$target" != production ]; then
  echo "usage: remote-deploy.sh <deploy_path> <version> <staging|production> <environment>" >&2
  exit 2
fi
environment="${4:-}"
environment_name='^[a-z][a-z0-9-]{0,31}$'
if ! [[ $environment =~ $environment_name ]]; then
  echo "usage: remote-deploy.sh <deploy_path> <version> <staging|production> <environment>" >&2
  exit 2
fi
umask 077
# shellcheck disable=SC1091
. ./deploy-lib.sh

# A wrong server address in a GitHub environment must not replace another environment's installation: the compose
# project is always nx and .env is upserted key by key. These checks run before .env, a container or an image is changed;
# the workflow has uploaded the stack files by then.
refuse() {
  echo "Deploy of '$environment' refused: $1 .env, containers and images were not changed. The stack files in $deploy_path were already replaced by this version: deploy the right environment again before starting anything by hand." >&2
  exit 1
}

if [ -e .environment ]; then
  marked="$(cat .environment)"
  if [ "$marked" != "$environment" ]; then
    [[ $marked =~ $environment_name ]] || marked="(not a valid name)"
    refuse "$deploy_path/.environment says that this installation belongs to the environment '$marked'."
  fi
# Installations made before .environment belong to staging or production.
elif [ "$environment" != staging ] && [ "$environment" != production ]; then
  if [ -s .env.previous ] || { [ -f .env ] && [ -n "$(rollback_tag_of .env)" ]; }; then
    refuse "$deploy_path holds an installation without a .environment file, which only 'staging' or 'production' may take over."
  fi
fi

here="$(pwd -P)"
directories="$(docker ps -a --filter label=com.docker.compose.project=nx --format '{{.Label "com.docker.compose.project.working_dir"}}')" \
  || refuse "the containers of this host could not be listed."
while IFS= read -r directory; do
  [ -n "$directory" ] || continue
  resolved="$(cd -- "$directory" 2>/dev/null && pwd -P)" || resolved="$directory"
  [ "$resolved" = "$here" ] || refuse "this host has containers of the compose project nx from $directory, not from $deploy_path."
done <<<"$directories"
printf '%s\n' "$environment" > .environment

touch .env
# .env.previous always holds the last HEALTHY configuration: it is refreshed only
# after a successful gate (below), never at the start of a run.
[ -f .env.previous ] || cp .env .env.previous

# From here until the first container is replaced, every way out puts .env back (cleanup).
env_unapplied=1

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
normalize_ws_port .env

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

# The stack runs on PostgreSQL 18; a server whose data is still in the volume of 17 adds the override file.
compose_18=(docker compose -f docker-compose.yml --env-file .env)
compose_17=(docker compose -f docker-compose.yml -f docker-compose.postgres17.yml --env-file .env)
compose_base=("${compose_18[@]}")
# The containers that were stopped for the copy, one "<service> <id>" line each, until 18 is healthy.
writers_file=.postgres-upgrade-writers
# What happens while Nx is down is written here: the connection to the terminal may be gone.
upgrade_log=postgres-upgrade.log
upgrade_log_only=0
upgrade_open=0
postgres_state=""
postgres_note=""
all_connectors=(zalo messenger)
profile_args=()
selected_connectors=()
backup_enabled=0
push_enabled=0
tunnel_enabled=0

# env_value <KEY> [file]: last value of KEY in .env (or <file>) without the single quotes (empty when absent).
env_value() { grep "^${1}=" "${2:-.env}" | tail -n1 | cut -d= -f2- | tr -d "'" || true; }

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

# time_left <deadline in $SECONDS>: what is left until then, at least 1 (`timeout 0` means no limit).
time_left() {
  local left=$(($1 - SECONDS))
  if [ "$left" -lt 1 ]; then left=1; fi
  echo "$left"
}

# limited_compose <seconds> <args...>: compose with the current profiles, ended after <seconds>.
limited_compose() {
  local limit="$1"
  shift
  timeout "$limit" "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} "$@"
}

# stop_migration: a limit ends the compose or docker client only, and a migration goes on in its container. Stop it (it
# cancels and rolls back) before anything else starts.
stop_migration() {
  limited_compose 60 stop migrate-init || { echo "migrate-init could not be stopped and may still be migrating; not rolling back." >&2; return 1; }
}

# run_init <service> <deadline>: runs a one-shot service of the new version in a new container and waits for its end.
# --no-deps: nothing but this one container is created or replaced.
run_init() {
  local service="$1" deadline="$2" cid="" code="" rc=0
  limited_compose "$(time_left "$deadline")" up -d --no-deps --force-recreate "$service" || rc=$?
  if [ "$rc" -eq 0 ]; then
    cid="$(stopped_container "$service")"
    if [ -n "$cid" ]; then
      code="$(timeout "$(time_left "$deadline")" docker wait "$cid")" || rc=$?
    fi
    # No container or no exit code: its end was not seen.
    if [ "$rc" -eq 0 ] && [ -z "$code" ]; then rc=1; fi
  fi
  [ "$rc" -ne 0 ] || [ "$code" != 0 ] || return 0
  if [ "$rc" -eq 124 ]; then
    echo "$service did not finish in time." >&2
  elif [ "$rc" -ne 0 ]; then
    echo "$service could not be followed to its end." >&2
  else
    echo "$service failed (exit $code)." >&2
  fi
  # Unless its end was seen, it may still be running.
  if [ "$rc" -ne 0 ] && [ "$service" = migrate-init ]; then stop_migration || true; fi
  timeout 60 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} logs --tail=50 "$service" >&2 || true
  return 1
}

# The old Host and satellites keep the runtime database password they started with, and can open a new connection only
# with that one: the roles are set with it until the full `up`, which sets the new one. It goes through the environment,
# which wins over --env-file, and onto no command line. A first deploy has no old one.
init_roles() (
  old="$(env_value NX_DB_RUNTIME_PASSWORD .env.previous)"
  if [ -n "$old" ]; then export NX_DB_RUNTIME_PASSWORD="$old"; fi
  run_init postgres-roles-init "$1"
)

# The database and the migration of the new version, while the old Host and satellites keep serving. No service but
# postgres, postgres-roles-init and migrate-init is touched, and a running postgres is left as it is.
# It gets 7/8 of the limit of `up`: the rest is kept for the `up` that follows, so that both fit in one limit.
migrate_first() {
  local deadline=$((SECONDS + up_timeout - up_timeout / 8))
  echo "Migrating the database for $version while the running version keeps serving."
  if ! limited_compose "$(time_left "$deadline")" up -d --no-recreate --wait postgres; then
    echo "postgres did not become healthy." >&2
    return 1
  fi
  init_roles "$deadline" && run_init migrate-init "$deadline"
}

# ---- PostgreSQL 17 to 18 (docs/deploy/postgres-18.md) ----

compose_upgrade() { "${compose_base[@]}" --profile postgres-upgrade "$@"; }

# One short command of postgres/upgrade.sh, which sees both volumes.
upgrade_tool() {
  timeout 600 "${compose_base[@]}" --profile postgres-upgrade run --rm --no-deps -T postgres-upgrade-init "$@" </dev/null
}

# The limit of one copy in seconds.
copy_limit() {
  local limit
  limit="${NX_POSTGRES_COPY_TIMEOUT:-$(env_value NX_POSTGRES_COPY_TIMEOUT)}"
  [[ $limit =~ ^[1-9][0-9]{0,4}$ ]] || limit=1800
  echo "$limit"
}

# A postgres container of the other major (somebody ran compose by hand, or the deploy was cut off) is in the way.
remove_other_major() {
  local cid image
  cid="$(stopped_container postgres)" || return 1
  [ -n "$cid" ] || return 0
  image="$(docker inspect -f '{{.Config.Image}}' "$cid")" || return 1
  case "$image" in
    "postgres:$1"*) return 0 ;;
    *) "${compose_base[@]}" rm -sf postgres ;;
  esac
}

# The containers of the services that write to the database, noted so that the very same ones can be started again.
note_writers() {
  local service cid tmp="$writers_file.tmp"
  : > "$tmp" || return 1
  for service in host sidecar connector-zalo connector-messenger fcm db-backup; do
    cid="$("${compose_base[@]}" --profile backup --profile push --profile connector-zalo --profile connector-messenger ps -q "$service")" || return 1
    [ -z "$cid" ] || printf '%s %s\n' "$service" "$cid" >> "$tmp"
  done
  mv "$tmp" "$writers_file"
}

stop_writers() { cut -d' ' -f2 "$writers_file" | xargs -r docker stop >/dev/null; }

start_writers() {
  local service cid rc=0
  [ -e "$writers_file" ] || return 0
  while read -r service cid; do
    [ -n "$cid" ] || continue
    if ! docker inspect -f '{{.State.Status}}' "$cid" >/dev/null 2>&1; then
      echo "warning: the container of $service no longer exists; it is not started." >&2
      continue
    fi
    docker start "$cid" >/dev/null || { echo "$service could not be started." >&2; rc=1; }
  done < "$writers_file"
  return "$rc"
}

# A lost connection is noticed at the next line of output. Nothing is written to it while Nx is down; if it is gone
# afterwards, the rest goes to the log and the script goes on: Nx must come up without a second deploy.
keep_output() {
  if (trap '' PIPE; echo "$1") 2>/dev/null && (trap '' PIPE; echo >&2); then return 0; fi
  trap '' HUP PIPE
  upgrade_log_only=1
  exec >> "$upgrade_log" 2>&1
  echo "$1"
}

upgrade_summary() { grep -E '^(postgres upgrade: |PostgreSQL |The old version|Going back|warning: )' "$upgrade_log" | tail -n 12 || true; }

# The way back, only while no service has written to 18.
back_to_17() {
  compose_base=("${compose_17[@]}")
  compose_upgrade rm -sf postgres-upgrade-init || true
  if timeout 200 "${compose_base[@]}" stop -t 120 postgres && upgrade_tool back unserved \
    && timeout 300 "${compose_base[@]}" up -d --no-deps --wait postgres && start_writers; then
    rm -f "$writers_file"
    upgrade_open=0
    echo "The old version runs on PostgreSQL 17 again."
    return 0
  fi
  echo "Going back to PostgreSQL 17 failed. Its data is complete: run this deploy again (docs/deploy/postgres-18.md)." >&2
  return 1
}

# The data is in the volume of 17: everything up to the switch runs on 17.
use_17() {
  local cid host
  compose_base=("${compose_17[@]}")
  # What a copy that was cut off left behind holds personal data.
  upgrade_tool clean || return 1
  if [ -e "$writers_file" ]; then
    cid="$(running_container postgres)"
    host="$(running_container host)"
    if [ -n "$cid" ] && [ -n "$host" ] \
      && [ "$(docker inspect -f '{{.Config.Image}}' "$cid")" = postgres:17-alpine ] \
      && [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$cid")" = healthy ] \
      && [ "$(docker inspect -f '{{.State.Status}}' "$host")" = running ]; then
      rm -f "$writers_file"
    else
      echo "An earlier upgrade to PostgreSQL 18 was cut off: starting the old version on PostgreSQL 17 first."
      : > "$upgrade_log"
      upgrade_open=1
      local rc=0
      back_to_17 >> "$upgrade_log" 2>&1 || rc=1
      keep_output "$(upgrade_summary)"
      return "$rc"
    fi
  fi
  remove_other_major 17 || return 1
  timeout 300 "${compose_base[@]}" up -d --no-deps --no-recreate --wait postgres
}

# 18 holds the database. After a reboot between the switch and the start it does not run yet.
use_18() {
  remove_other_major 18 || return 1
  if ! timeout 300 "${compose_base[@]}" up -d --no-deps --no-recreate --wait postgres; then
    echo "PostgreSQL 18 did not become healthy; see 'docker compose logs postgres' on the server." >&2
    return 1
  fi
  [ -e "$writers_file" ] || return 0
  echo "An earlier upgrade switched to PostgreSQL 18 and was cut off: starting the stopped services."
  start_writers || return 1
  rm -f "$writers_file"
}

# Before the backup: which PostgreSQL holds the database, and that one runs.
find_database() {
  local leftover state
  # What an earlier upgrade left behind.
  rm -f -- "$upgrade_log" .postgres-upgrade-reason
  leftover="$(compose_upgrade ps -a -q postgres-upgrade-init)" || return 1
  if [ -n "$leftover" ]; then compose_upgrade rm -sf postgres-upgrade-init || return 1; fi
  if ! state="$(upgrade_tool state)"; then
    echo "The PostgreSQL volumes could not be read; no database was changed." >&2
    return 1
  fi
  postgres_state="${state##*$'\n'}"
  case "$postgres_state" in
    empty) return 0 ;;
    17) use_17 ;;
    18) use_18 ;;
    *)
      echo "The PostgreSQL volumes hold no database that can be used safely (state ${postgres_state:-unknown}); nothing was changed. See docs/deploy/postgres-18.md." >&2
      return 1 ;;
  esac
}

# The major version of pg_dump in the backup image of the current .env.
backup_dump_major() {
  local out
  out="$(timeout 300 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} run --rm --no-deps -T --entrypoint pg_dump db-backup --version </dev/null)" || return 1
  [[ $out =~ \(PostgreSQL\)\ ([0-9]+) ]] || return 1
  echo "${BASH_REMATCH[1]}"
}

# postgres_copy <rehearsal|final> <limit in seconds>
postgres_copy() (
  export NX_POSTGRES_COPY="$1"
  profile_args+=(--profile postgres-upgrade)
  rc=0
  run_init postgres-upgrade-init $((SECONDS + $2)) || rc=1
  lines="$(compose logs --no-log-prefix --tail=50 postgres-upgrade-init 2>/dev/null | sed -n 's/^postgres upgrade: //p')" || lines=""
  if [ "$rc" = 0 ] && [ -n "$lines" ]; then echo "$lines" | sed 's/^/postgres upgrade: /'; fi
  # Why it failed, for the last line of the deploy.
  reason="$(grep -v ' copy failed\. PostgreSQL 17 was only read\.$' <<<"$lines" | tr '\n' ' ')" || reason=""
  # A copy that ran to its own failure did not run out of time.
  if [ -z "${reason// /}" ] && grep -q ' copy failed\. ' <<<"$lines"; then reason="The copy failed; its messages are above."; fi
  echo "$reason" > .postgres-upgrade-reason
  # A limit ends the client only, and the container holds files of the database: it goes in every case.
  compose rm -sf postgres-upgrade-init || rc=1
  return "$rc"
)

stay_on_17() {
  echo "Staying on PostgreSQL 17 for this deploy: $1" >&2
  postgres_note="PostgreSQL: this server is STILL ON PostgreSQL 17: $1 $2"
}

# Downtime: stop the writers, copy and compare, switch, start 18. Any failure goes back.
switch_to_18() {
  if stop_writers && postgres_copy final "$1" \
    && timeout 200 "${compose_base[@]}" stop -t 120 postgres && upgrade_tool commit; then
    compose_base=("${compose_18[@]}")
    if timeout 180 "${compose_base[@]}" up -d --no-deps --wait postgres; then
      upgrade_open=0
      postgres_state=18
      rm -f "$writers_file"
      echo "PostgreSQL 18 is running."
      return 0
    fi
  fi
  back_to_17 || true
  return 1
}

# Returns 0 when the deploy goes on (on 18, or on 17 with a note), 1 when it must fail.
upgrade_postgres() {
  local limit started took major reason rc=0
  limit="$(copy_limit)"
  if [ "$backup_enabled" -eq 1 ]; then
    major="$(backup_dump_major)" || major=""
    if [ -z "$major" ] || [ "$major" -lt 18 ]; then
      stay_on_17 "the backup image of $version has no pg_dump 18 (found: ${major:-none}), so there would be no backup of PostgreSQL 18." \
        "Deploy a version released with PostgreSQL 18."
      return 0
    fi
  fi
  echo "PostgreSQL 17 to 18: rehearsal; the running version keeps serving."
  started=$SECONDS
  if ! postgres_copy rehearsal "$limit"; then
    reason="$(cat .postgres-upgrade-reason 2>/dev/null || true)"
    upgrade_tool clean || true
    stay_on_17 "the rehearsal failed. ${reason:-It did not finish within ${limit} s.}" "See docs/deploy/postgres-18.md, then deploy again."
    return 0
  fi
  took=$((SECONDS - started))
  if [ $((took * 3)) -gt $((limit * 2)) ]; then
    stay_on_17 "the rehearsal took ${took} s, too close to the limit of ${limit} s." \
      "Set NX_POSTGRES_COPY_TIMEOUT to at least $((took * 2)) and deploy again."
    return 0
  fi
  note_writers || return 1
  echo "PostgreSQL 17 to 18: the rehearsal took ${took} s. Stopping the services now: Nx is down until PostgreSQL 18 holds the data (progress: $PWD/$upgrade_log)."
  : > "$upgrade_log"
  upgrade_open=1
  switch_to_18 "$limit" >> "$upgrade_log" 2>&1 || rc=1
  keep_output "$(upgrade_summary)"
  return "$rc"
}

# A rollback to an image from before PostgreSQL 18 cannot back up 18.
warn_old_backup() {
  local major
  [ "$postgres_state" != 17 ] && [ "$backup_enabled" -eq 1 ] || return 0
  major="$(backup_dump_major)" || return 0
  [ "$major" -ge 18 ] \
    || echo "WARNING: the database is on PostgreSQL 18 and the backup service of this version has pg_dump $major: there is NO DAILY BACKUP until the next successful deploy." >&2
}

# The new version did not get as far as replacing a container: stop, and let cleanup put .env back. Nothing is rolled
# back. The server is called up only when its Host container is seen running.
abort_before_replace() {
  local running cid state=""
  running="$(rollback_tag_of .env.previous)"
  # Only a way back that failed leaves this set: services are stopped, and either major may hold the database.
  if [ "$upgrade_open" = 1 ]; then
    echo "Deploy of $version failed while moving to PostgreSQL 18, and going back did not finish: Nx may be down, and its database may be on PostgreSQL 17 or 18. Run this deploy again (docs/deploy/postgres-18.md)." >&2
    exit 1
  fi
  if [ -z "$running" ]; then
    echo "Deploy of $version failed. No earlier version: there is nothing to keep serving." >&2
    exit 1
  fi
  cid="$(running_container host)"
  if [ -n "$cid" ]; then state="$(docker inspect -f '{{.State.Status}}' "$cid")"; fi
  if [ "$state" = running ]; then
    echo "Deploy of $version failed. The server is still up on the old version ($running): the old version is serving again, and .env names $running again." >&2
  else
    echo "Deploy of $version failed. No container was replaced, and .env names $running again, but the host is not running." >&2
  fi
  exit 1
}

# start_stack <limit of `up` in seconds>: replaces what changed with the images that are already pulled.
start_stack() {
  local limit="$1" rc=0
  stop_deselected_connectors || return 1
  note_restarts
  limited_compose "$limit" up -d --remove-orphans || rc=$?
  if [ "$rc" -eq 124 ]; then
    echo "compose up did not finish within ${limit}s (a one-shot -init service did not complete). Automatic rollback to an image older than the runtime-role change (prompt 46) is not supported: older images ignore NX_MIGRATE_ONLY." >&2
    stop_migration || exit 1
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
    if [ "$postgres_state" != empty ]; then
      echo "There is a PostgreSQL database but postgres is not running; refusing to deploy without a backup." >&2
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
  find_database || return 1
  pre_deploy_backup_hook
}

pre_deploy_checks || exit 1

compose pull || abort_before_replace
migration_started=$SECONDS
migrate_first || abort_before_replace
if [ "$postgres_state" = 17 ]; then
  upgrade_started=$SECONDS
  upgrade_postgres || abort_before_replace
  # The limit of `up` counts for the migration and the `up`, not for the copy between them.
  migration_started=$((migration_started + SECONDS - upgrade_started))
fi

echo "The database is migrated; replacing the containers."
env_unapplied=0
if start_stack "$(time_left $((migration_started + up_timeout)))" && gate "$(env_value NX_WS_PORT)"; then
  cp .env .env.previous
  prune_unused_images "$(rollback_tag_of .env)" "$(rollback_tag_of .env.previous)"
  # For the summary of the workflow run. A log without it, or one that cannot be read, fails nothing.
  public_key="$(host_public_key)" || public_key=""
  if [ -n "$public_key" ]; then echo "Server public key: $public_key"; fi
  echo "Deployed version $version: healthy."
  exit 0
fi

echo "Deploy or health gate failed for $version." >&2
compose ps >&2 || true
# Before the rollback, which replaces the containers and their logs.
print_restarted_logs >&2 || true
# The rollback recreates migrate-init, and its log goes with the old container. Reading it must change nothing.
timeout 60 "${compose_base[@]}" ${profile_args[@]+"${profile_args[@]}"} logs --tail=50 migrate-init >&2 || true
previous="$(rollback_target .env.previous "$version" || true)"
if [ -n "$previous" ] && [ "$previous" != "$version" ]; then
  echo "Rolling back to $previous" >&2
  cp .env.previous .env
  normalize_ws_port .env
  resolve_profiles
  GATE_SINCE="" # what was noted for the new version is printed; only a restart of the old one is news now
  if ! { compose pull && { warn_old_backup; start_stack "$up_timeout"; } && gate "$(env_value NX_WS_PORT)"; }; then
    print_restarted_logs >&2 || true
    echo "Rollback to $previous is also unhealthy." >&2
  fi
else
  echo "No previous tag to roll back to." >&2
fi
exit 1
