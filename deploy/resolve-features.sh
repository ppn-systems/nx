#!/bin/sh
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# A missing optional value switches only its own feature off. Reads ONLY environment variables.
# stdout: one NAME=VALUE override per line (an empty value, or the filtered connector list; never a secret).
# stderr: one ::warning:: line per switched-off feature, naming only the feature and variable NAMES
# (and, for a connector whose key is set but that is not listed, the connector name to add).
# Malformed values are rejected by deploy.yml, not here. Always exits 0. Run by deploy.yml while it
# writes the configuration fragment.
set -u

warn() { printf '::warning::%s\n' "$1" >&2; }
blank() { for name in "$@"; do printf '%s=\n' "$name"; done; }

# is_set <NAME>: true when the variable holds something other than whitespace.
is_set() {
  eval "_value=\${$1:-}"
  case "$_value" in
    *[![:space:]]*) return 0 ;;
    *) return 1 ;;
  esac
}

# collect_missing <NAME...>: sets $missing to the unset names and $present to the number of set ones.
collect_missing() {
  missing=""
  present=0
  for name in "$@"; do
    if is_set "$name"; then present=$((present + 1)); else missing="$missing $name"; fi
  done
}

# --- Files ---
collect_missing NX_STORAGE_TICKET_SECRET NX_SIDECAR_PUBLIC_URL NX_S3_ENDPOINT NX_S3_BUCKET NX_S3_ACCESS_KEY NX_S3_SECRET_KEY
if [ -n "$missing" ]; then
  blank NX_STORAGE_TICKET_SECRET NX_SIDECAR_PUBLIC_URL NX_S3_ENDPOINT NX_S3_BUCKET NX_S3_ACCESS_KEY NX_S3_SECRET_KEY NX_SELF_HOST_STORAGE
  warn "file storage is off; missing:$missing"
fi

# --- Connectors ---
# The connector list is filtered to the known names whose key is set.
selected=""
dropped=0
listed=","
rest="${NX_OMNICHANNEL_CONNECTORS:-},"
while [ -n "$rest" ]; do
  item="${rest%%,*}"
  rest="${rest#*,}"
  item="$(printf '%s' "$item" | tr -d ' ')"
  case "$item" in
    zalo) feature="Zalo connector"; key=NX_OMNI_SECRET_KEY ;;
    messenger) feature="Messenger connector"; key=NX_PAGE_TOKEN_KEY ;;
    *) continue ;;
  esac
  listed="$listed$item,"
  if is_set "$key"; then
    selected="${selected:+$selected,}$item"
  else
    dropped=1
    warn "$feature is off; missing: $key"
  fi
done
if [ "$dropped" -eq 1 ]; then
  printf 'NX_OMNICHANNEL_CONNECTORS=%s\n' "$selected"
fi
# unlisted <name> <feature> <key>: a key without its connector usually means the list was forgotten.
unlisted() {
  case "$listed" in *",$1,"*) return 0 ;; esac
  if is_set "$3"; then
    warn "$2 is off; $3 is set but NX_OMNICHANNEL_CONNECTORS does not list it; add: $1"
  fi
}
unlisted zalo "Zalo connector" NX_OMNI_SECRET_KEY
unlisted messenger "Messenger connector" NX_PAGE_TOKEN_KEY

# --- Messenger webhook ---
collect_missing FACEBOOK_APP_SECRET FACEBOOK_VERIFY_TOKEN
if [ -n "$missing" ]; then
  blank FACEBOOK_APP_SECRET FACEBOOK_APP_SECRET_PREVIOUS FACEBOOK_VERIFY_TOKEN
  warn "Messenger webhook is off; missing:$missing"
fi

# --- Push ---
complete=0
# push_provider <label> <NAME...>: a provider with no key at all stays silent.
push_provider() {
  label="$1"
  shift
  collect_missing "$@"
  if [ -z "$missing" ]; then
    complete=$((complete + 1))
  elif [ "$present" -gt 0 ]; then
    blank "$@"
    warn "$label push is off; missing:$missing"
  fi
}
push_provider FCM FCM_PROJECT_ID FCM_SERVICE_ACCOUNT_JSON_B64
push_provider APNs APNS_AUTH_KEY_P8_B64 APNS_KEY_ID APNS_TEAM_ID APNS_BUNDLE_ID
push_provider WNS WNS_CLIENT_ID WNS_CLIENT_SECRET
if [ "$complete" -eq 0 ]; then
  warn "push is off; no provider (FCM, APNs, WNS) is fully configured"
fi

# --- Tunnel ---
if ! is_set CLOUDFLARE_TUNNEL_TOKEN; then
  warn "tunnel is off; the server is not reachable from outside; missing: CLOUDFLARE_TUNNEL_TOKEN"
fi

exit 0
