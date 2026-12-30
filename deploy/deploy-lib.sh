# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Functions sourced by deploy/remote-deploy.sh (ON the deploy host) and by deploy/remote-deploy.test.sh.
# Needs `compose` (defined by the caller) for note_restarts/healthy/gate/print_restarted_logs. Sets no shell options.
# shellcheck shell=bash

# NX_IMAGE_TAG recorded in <env_file> (empty when absent).
rollback_tag_of() {
  grep '^NX_IMAGE_TAG=' "${1:?env file}" | tail -n1 | cut -d= -f2- | tr -d "'" || true
}

# normalize_ws_port <env_file>: rewrites NX_WS_PORT as the Host reads it. The compose file also gives the value to the
# kernel, which refuses what is no port number (the Host container is then not created) and reads a leading zero as
# octal. A number with spaces, a sign or leading zeros becomes the plain number; anything else becomes empty, which is
# the default. No value is printed.
normalize_ws_port() {
  local file="${1:?env file}" raw port=""
  raw="$(grep '^NX_WS_PORT=' "$file" | tail -n1 | cut -d= -f2- | tr -d "'" || true)"
  [ -n "$raw" ] || return 0
  if [[ $raw =~ ^[[:space:]]*\+?0*([0-9]{1,5})[[:space:]]*$ ]] && ((10#${BASH_REMATCH[1]} >= 1 && 10#${BASH_REMATCH[1]} <= 65535)); then
    port="${BASH_REMATCH[1]}"
  fi
  [ "$raw" != "$port" ] || return 0
  grep -v '^NX_WS_PORT=' "$file" > "$file.tmp" || true
  printf "NX_WS_PORT='%s'\n" "$port" >> "$file.tmp"
  mv "$file.tmp" "$file"
  if [ -n "$port" ]; then
    echo "NX_WS_PORT was not written as a plain port number; $file now holds the number alone." >&2
  else
    echo "NX_WS_PORT is not a port number; the default 57300 applies, as the Host reads it." >&2
  fi
}

# prune_unused_images [current_tag] [previous_tag]
# 1. Dangling images (untagged, so never a rollback target).
# 2. Tagged images older than NX_PRUNE_UNTIL_HOURS (default 7 days), removed one by ID, EXCEPT every
#    ghcr.io/ppn-systems/nx-* image whose tag is the current or the previous (rollback) tag: stopped
#    containers do not protect an image, so the rollback image is excluded explicitly. `image rm`
#    without force also refuses images that a container still uses. Never a broad host cleanup.
prune_unused_images() {
  local current="${1:-}" previous="${2:-}" hours="${NX_PRUNE_UNTIL_HOURS:-168}"
  local cutoff id ref created created_epoch protected_ids=" "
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

# The health gate judges the release, not the life of a container: note_restarts runs right before
# `up -d`, and only a restart after that counts.
GATE_NOTES=""
GATE_FAILURES=""
# When the last note was taken, in seconds since 1970; empty before the first.
GATE_SINCE=""

# The service's own container while it is up or restarting. `ps -q` lists no one-off (`compose run`) container.
running_container() { compose ps -q "$1"; }

# The service's own container when it is stopped, only to name its state. `ps -a` also lists one-offs.
stopped_container() {
  local cid
  while IFS= read -r cid; do
    [ -n "$cid" ] || continue
    [ "$(docker inspect -f '{{index .Config.Labels "com.docker.compose.oneoff"}}' "$cid")" != True ] || continue
    echo "$cid"
    return
  done < <(compose ps -a -q "$1")
}

# The public key the Host logged since its latest start (clients pin it); empty when that log holds none.
host_public_key() {
  local cid started
  cid="$(running_container host)"
  [ -n "$cid" ] || return 0
  started="$(docker inspect -f '{{.State.StartedAt}}' "$cid")" || return 0
  timeout 60 docker logs --since "$started" "$cid" 2>&1 |
    sed -n 's/.*ServerPublicKeyHex=\([0-9a-f]\{64\}\).*/\1/p' | tail -n1
}

# One "<container id> <RestartCount>" line per service container that is up or restarting.
note_restarts() {
  local svc cid
  GATE_NOTES=""
  GATE_SINCE="$(date +%s)"
  while IFS= read -r svc; do
    case "$svc" in *-init) continue ;; esac
    # Running only: `up -d` starts a stopped container again, and Docker then counts it from 0.
    cid="$(running_container "$svc")"
    [ -n "$cid" ] || continue
    GATE_NOTES+="$cid $(docker inspect -f '{{.RestartCount}}' "$cid")"$'\n'
  done < <(compose config --services)
}

# restarts_since_note <container id> <RestartCount>. A container without a note is new.
restarts_since_note() {
  local id noted
  while read -r id noted; do
    [ "$id" = "$1" ] || continue
    # A smaller count means that Docker reset it (started by hand or by compose): all of it is new.
    if [ "$2" -ge "$noted" ]; then echo $(($2 - noted)); else echo "$2"; fi
    return
  done <<<"$GATE_NOTES"
  echo "$2"
}

# print_restarted_logs: for each service that Docker restarted since note_restarts, the first lines of its log since then.
# They hold what the first start wrote; later starts push that out of a tail. Only Nx's own images are printed: their
# logs hold no secret and no personal data, which cannot be said of the log of postgres or of the tunnel.
print_restarted_logs() {
  local services svc cid count image
  [ -n "$GATE_SINCE" ] || return 0
  services="$(compose config --services)" || return 0
  while IFS= read -r svc; do
    case "$svc" in ''|*-init) continue ;; esac
    cid="$(running_container "$svc")"
    [ -n "$cid" ] || cid="$(stopped_container "$svc")"
    [ -n "$cid" ] || continue
    count="$(docker inspect -f '{{.RestartCount}}' "$cid")" || continue
    case "$count" in ''|*[!0-9]*) continue ;; esac
    [ "$(restarts_since_note "$cid" "$count")" != 0 ] || continue
    image="$(docker inspect -f '{{.Config.Image}}' "$cid")" || continue
    case "$image" in
      ghcr.io/ppn-systems/nx-*)
        echo "--- $svc was restarted since the deploy. The first 200 lines of its log since then: ---"
        timeout 60 docker logs --since "$GATE_SINCE" "$cid" 2>&1 </dev/null | head -n 200 | cut -c1-2000 || true
        echo "--- end of the log of $svc ---" ;;
      *) echo "$svc was restarted since the deploy. Its log is not printed here; on the server: docker logs $cid" ;;
    esac
  done <<<"$services"
}

# healthy <host port>: one probe. Fills GATE_FAILURES with one line per failed service; no value of .env.
healthy() {
  local port="$1" services svc cid state count restarts health probe
  GATE_FAILURES=""
  if ! services="$(compose config --services)" || [ -z "$services" ]; then
    services=""
    GATE_FAILURES+="compose: the services of the project could not be listed"$'\n'
  fi
  while IFS= read -r svc; do
    # One-shot init containers exit by design.
    case "$svc" in ''|*-init) continue ;; esac
    cid="$(running_container "$svc")"
    [ -n "$cid" ] || cid="$(stopped_container "$svc")"
    if [ -z "$cid" ]; then
      GATE_FAILURES+="$svc: no container"$'\n'
      continue
    fi
    state="$(docker inspect -f '{{.State.Status}}' "$cid")"
    count="$(docker inspect -f '{{.RestartCount}}' "$cid")"
    health="$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$cid")"
    case "$count" in
      ''|*[!0-9]*) restarts=unknown ;;
      *) restarts="$(restarts_since_note "$cid" "$count")" ;;
    esac
    if [ "$state" != running ] || [ "$restarts" != 0 ] || { [ "$health" != none ] && [ "$health" != healthy ]; }; then
      GATE_FAILURES+="$svc: state=${state:-unknown} restarts since the deploy=$restarts health=${health:-unknown}"$'\n'
    fi
  done <<<"$services"
  # One container asks the sidecar and opens the host port. The port gets a bare TCP connection that is
  # closed at once: no request, so the host logs nothing.
  probe="$(docker run --rm --network nx_default --entrypoint sh curlimages/curl:8.11.1 -c '
    curl -fsS --max-time 5 http://sidecar:8080/healthz >/dev/null && echo sidecar-ok
    nc -z -w 5 host "$1" && echo host-ok' probe "$port")" || true
  case "$probe" in *sidecar-ok*) ;; *) GATE_FAILURES+="sidecar: GET /healthz did not answer"$'\n' ;; esac
  case "$probe" in *host-ok*) ;; *) GATE_FAILURES+="host: its port did not accept a connection"$'\n' ;; esac
  [ -z "$GATE_FAILURES" ]
}

# gate [NX_WS_PORT]: passes after NX_GATE_ROW good probes in a row, NX_GATE_INTERVAL seconds apart;
# a failed probe starts the row again. At most NX_GATE_ATTEMPTS probes.
gate() {
  local attempts="${NX_GATE_ATTEMPTS:-30}" row="${NX_GATE_ROW:-6}" port="${1:-}" i passed=0 last=""
  # As the host reads it: anything that is not a port number means the default.
  if ! [[ $port =~ ^[0-9]{1,5}$ ]] || ((10#$port < 1 || 10#$port > 65535)); then port=57300; fi
  for ((i = 0; i < attempts; i++)); do
    if healthy "$port"; then
      passed=$((passed + 1))
      if [ "$passed" -ge "$row" ]; then return 0; fi
    else
      passed=0
      last="$GATE_FAILURES"
    fi
    sleep "${NX_GATE_INTERVAL:-5}"
  done
  echo "Health gate failed: $row good probes in a row did not happen in $attempts attempts. Last failed probe:" >&2
  printf '%s' "$last" >&2
  return 1
}
