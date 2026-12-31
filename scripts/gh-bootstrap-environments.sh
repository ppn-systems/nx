#!/usr/bin/env bash
# Creates GitHub Environments (staging and production, or the one named) and prompts for every
# secret/variable documented in docs/deploy/secrets-and-variables.md.
# Usage: scripts/gh-bootstrap-environments.sh [--env <environment>|both]
#                                             [--only-required] [--list]
# Requires: gh (authenticated, admin on the repository). Never prints values.
# DEPLOY_SSH_KEY has many lines: its prompt takes the path of the private key file.
set -euo pipefail

# kind|name|tier   (tier: required | reserved | optional | computed)
CATALOG=(
  "secret|DEPLOY_HOST|required"
  "secret|DEPLOY_PORT|optional"
  "secret|DEPLOY_USER|required"
  "secret|DEPLOY_SSH_KEY|required"
  "secret|CLOUDFLARE_TUNNEL_TOKEN|optional"
  "secret|GHCR_PULL_TOKEN|optional"
  "secret|POSTGRES_PASSWORD|required"
  "secret|NX_DB_RUNTIME_PASSWORD|required"
  "secret|NX_STORAGE_TICKET_SECRET|optional"
  "secret|NX_S3_ACCESS_KEY|optional"
  "secret|NX_S3_SECRET_KEY|optional"
  "secret|NX_BOOTSTRAP_OWNER_PASSWORD|required"
  "secret|NX_OMNI_SECRET_KEY|optional"
  "secret|FACEBOOK_APP_SECRET|optional"
  "secret|FACEBOOK_APP_SECRET_PREVIOUS|optional"
  "secret|FACEBOOK_VERIFY_TOKEN|optional"
  "secret|NX_PAGE_TOKEN_KEY|optional"
  "secret|NX_CHANNEL_PROXY_KEY|optional"
  "secret|NX_STAFF_RECORD_KEY|optional"
  "secret|FCM_SERVICE_ACCOUNT_JSON_B64|optional"
  "secret|APNS_AUTH_KEY_P8_B64|optional"
  "secret|WNS_CLIENT_SECRET|optional"
  "secret|CLOUDFLARE_API_TOKEN|reserved"
  "secret|CLOUDFLARE_ACCOUNT_ID|reserved"
  "variable|DEPLOY_PATH|required"
  "variable|DEPLOY_SSH_KNOWN_HOSTS|required"
  "variable|NX_SERVER_COUNTRY|optional"
  "variable|NX_SIDECAR_PUBLIC_URL|optional"
  "variable|NX_S3_ENDPOINT|optional"
  "variable|NX_S3_PUBLIC_ENDPOINT|optional"
  "variable|NX_S3_BUCKET|optional"
  "variable|NX_S3_REGION|optional"
  "variable|NX_S3_FORCE_PATH_STYLE|optional"
  "variable|NX_BOOTSTRAP_ORGANIZATION_SLUG|required"
  "variable|NX_BOOTSTRAP_ORGANIZATION_NAME|required"
  "variable|NX_BOOTSTRAP_OWNER_EMAIL|required"
  "variable|NX_BOOTSTRAP_OWNER_NAME|required"
  "variable|CLOUDFLARED_VERSION|optional"
  "variable|NX_ENVIRONMENT|optional"
  "variable|NX_WS_PORT|optional"
  "variable|NX_POSTGRES_COPY_TIMEOUT|optional"
  "variable|FCM_PROJECT_ID|optional"
  "variable|APNS_KEY_ID|optional"
  "variable|APNS_TEAM_ID|optional"
  "variable|APNS_BUNDLE_ID|optional"
  "variable|APNS_USE_SANDBOX|optional"
  "variable|WNS_CLIENT_ID|optional"
  "variable|NX_WS_ALLOWED_ORIGINS|optional"
  "variable|NX_S3_SSE|optional"
  "variable|NX_ZALO_MEDIA_MAX_BYTES|optional"
  "variable|NX_ZALO_MEDIA_HOST_SUFFIXES|optional"
  "variable|NX_ZALO_HISTORY_LOAD|optional"
  "variable|NX_ZALO_CONVERSATION_MARKER_SYNC|optional"
  "variable|NX_ZALO_LOG_CONTENT_SHAPES|optional"
  "variable|NX_CHANNEL_POLL_READ_ENABLED|optional"
  "variable|NX_CHANNEL_POLL_ACTIONS_ENABLED|optional"
  "variable|NX_FRIEND_REQUEST_ENABLED|optional"
  "variable|NX_FRIEND_REQUEST_DAILY_CAP|optional"
  "variable|NX_CHANNEL_FRIEND_ANSWER_ENABLED|optional"
  "variable|NX_MESSENGER_MEDIA_MAX_BYTES|optional"
  "variable|NX_MESSENGER_MEDIA_HOST_SUFFIXES|optional"
  "variable|NX_MESSENGER_MEDIA_TIMEOUT_SECONDS|optional"
  "variable|NX_MESSENGER_MEDIA_CONCURRENCY|optional"
  "variable|NX_SELF_HOST_STORAGE|optional"
  "variable|NX_OMNICHANNEL_CONNECTORS|optional"
  "variable|NX_MAX_CONNECTIONS|optional"
  "variable|NX_TRUSTED_PROXIES|optional"
  "variable|NX_CLIENT_IP_HEADER|optional"
  "variable|NX_MAX_CONNECTIONS_PER_IP|optional"
  "variable|NX_CONNECT_ATTEMPTS_PER_IP_WINDOW|optional"
  "variable|NX_RATE_LIMIT_CAPACITY|optional"
  "variable|NX_RATE_LIMIT_REFILL_PER_SECOND|optional"
  "variable|NX_RATE_LIMIT_ENDPOINT_AGGREGATE_MULTIPLIER|optional"
  "variable|NX_RESUME_MAX_CONCURRENT|optional"
  "variable|NX_STORAGE_CEILING_GB|optional"
  "variable|NX_STORAGE_ENCRYPTED_AT_REST|optional"
  # Backup (db-backup): required on production, enforced by deploy/backup/check-config.sh; all-or-nothing on staging.
  "secret|NX_BACKUP_AGE_RECIPIENT|optional"
  "secret|NX_BACKUP_S3_ACCESS_KEY|optional"
  "secret|NX_BACKUP_S3_SECRET_KEY|optional"
  "variable|NX_BACKUP_S3_ENDPOINT|optional"
  "variable|NX_BACKUP_S3_BUCKET|optional"
  "variable|NX_BACKUP_S3_REGION|optional"
  "variable|NX_BACKUP_S3_PREFIX|optional"
  "variable|NX_BACKUP_AT_UTC|optional"
  "variable|NX_BACKUP_KEEP_DAILY|optional"
  "variable|NX_BACKUP_KEEP_WEEKLY|optional"
  "variable|NX_BACKUP_KEEP_MONTHLY|optional"
  "variable|NX_BACKUP_KEEP_PREDEPLOY|optional"
  "variable|ADMIN_PAGES_PROJECT|reserved"
  "variable|ADMIN_WEBSOCKET_URL|reserved"
  "variable|ADMIN_SERVER_PUBLIC_KEY|reserved"
  "variable|ADMIN_ORGANIZATION_SLUG|optional"
  "variable|ADMIN_STORAGE_ORIGIN|optional"
  "variable|ADMIN_LEGAL_OPERATOR_NAME|optional"
  "variable|ADMIN_LEGAL_OPERATOR_ADDRESS|optional"
  "variable|ADMIN_LEGAL_CONTACT_EMAIL|optional"
  "variable|ADMIN_LEGAL_EFFECTIVE_DATE|optional"
  "variable|ADMIN_LEGAL_BACKUP_RETENTION|optional"
)
# Not prompted here: computed by the workflow.
COMPUTED=("computed|NX_IMAGE_TAG|computed")

target="both"
only_required=false
list=false
while [ $# -gt 0 ]; do
  case "$1" in
    --env) target="${2:-}"; shift 2 ;;
    --only-required) only_required=true; shift ;;
    --list) list=true; shift ;;
    -h|--help) sed -n 2,6p "$0"; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

if $list; then
  for entry in "${CATALOG[@]}" "${COMPUTED[@]}"; do
    IFS='|' read -r _ name _ <<<"$entry"
    echo "$name"
  done | sort -u
  exit 0
fi

if [ "$target" = both ]; then
  envs=(staging production)
elif [[ $target =~ ^[a-z][a-z0-9-]{0,31}$ ]]; then
  envs=("$target")
else
  echo "--env must be both or an environment name (a-z first, then a-z, 0-9 or -, at most 32)" >&2
  exit 2
fi

command -v gh >/dev/null || { echo "gh CLI is required" >&2; exit 1; }
repo="$(gh repo view --json nameWithOwner -q .nameWithOwner)"

# refuse <message>: nothing is set for this prompt and the script ends. What is left of a pasted key is read away, or the
# shell would take its lines as commands.
refuse() {
  while read -r -t 1 _; do :; done
  echo "Refused: $1 Nothing was set for this prompt or any after it." >&2
  exit 2
}

for env in "${envs[@]}"; do
  echo "== Environment: $env ($repo)"
  gh api -X PUT "repos/${repo}/environments/${env}" >/dev/null
  for entry in "${CATALOG[@]}"; do
    IFS='|' read -r kind name tier <<<"$entry"
    if $only_required && [ "$tier" != "required" ]; then continue; fi
    if [ "$name" = DEPLOY_SSH_KEY ]; then
      read -rp "[$env] secret ${name} (${tier}; path of the private key file; empty = skip): " value
    elif [ "$kind" = "secret" ]; then
      read -rsp "[$env] secret ${name} (${tier}; empty = skip): " value; echo
    else
      read -rp "[$env] variable ${name} (${tier}; empty = skip): " value
    fi
    [ -z "$value" ] && continue
    [[ $value != -----BEGIN* ]] || refuse "this is the content of a key; only DEPLOY_SSH_KEY takes a key, as the path of its file."
    if [ "$name" = DEPLOY_SSH_KEY ]; then
      file="${value/#\~\//$HOME/}"
      [ -f "$file" ] || refuse "there is no file at that path."
      [ "$(head -n1 "$file")" = "-----BEGIN OPENSSH PRIVATE KEY-----" ] &&
        [ "$(tail -n1 "$file")" = "-----END OPENSSH PRIVATE KEY-----" ] ||
        refuse "that file is not an OpenSSH private key (its BEGIN or END line is missing)."
      gh secret set "$name" --env "$env" --repo "$repo" < "$file" >/dev/null
    elif [ "$kind" = "secret" ]; then
      printf '%s' "$value" | gh secret set "$name" --env "$env" --repo "$repo" >/dev/null
    else
      printf '%s' "$value" | gh variable set "$name" --env "$env" --repo "$repo" >/dev/null
    fi
    echo "  set ${kind} ${name}"
  done
done
echo "Reminder: add required reviewers to 'production' and to every customer environment (Settings > Environments)."
