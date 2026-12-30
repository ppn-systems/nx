#!/bin/sh
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# Prints the two-letter country of the server for NX_SERVER_COUNTRY, or nothing. Reads ONLY the environment:
# NX_SERVER_COUNTRY (set by the operator, always wins and then nothing is asked) and DEPLOY_HOST.
# Without a value set by hand the host is resolved and the public registry service is asked for its address;
# only the address is sent. The answer is untrusted: only two checked letters leave this script.
# Neither the host nor its address is ever printed. Always exits 0 and takes at most about 20 seconds.
# Run by deploy.yml while it writes the configuration fragment.
set -u
LC_ALL=C
export LC_ALL

unknown() {
  printf '::warning::server country is unknown (%s); set the variable NX_SERVER_COUNTRY to give it by hand\n' "$1" >&2
  exit 0
}

# emit <value>: prints the value in upper case when it is exactly two letters.
emit() {
  case "$1" in
    [A-Za-z][A-Za-z]) printf '%s\n' "$1" | tr '[:lower:]' '[:upper:]'; exit 0 ;;
  esac
  return 1
}

# is_public <address>: a global IPv6 address, or an IPv4 address outside the private and special ranges.
is_public() {
  case "$1" in
    *[!0-9A-Fa-f.:]*) return 1 ;;
    *:*)
      case "$1" in
        [23][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]:*) return 0 ;;
        *) return 1 ;;
      esac ;;
    0.* | 10.* | 127.* | 169.254.* | 192.168.* | 192.0.0.* | 198.1[89].*) return 1 ;;
    172.1[6-9].* | 172.2[0-9].* | 172.3[01].*) return 1 ;;
    100.6[4-9].* | 100.[7-9][0-9].* | 100.1[01][0-9].* | 100.12[0-7].*) return 1 ;;
    22[4-9].* | 2[345][0-9].*) return 1 ;;
    *.*.*.*) return 0 ;;
    *) return 1 ;;
  esac
}

manual="$(printf '%s' "${NX_SERVER_COUNTRY:-}" | tr -d ' \t\r\n')"
if [ -n "$manual" ]; then
  emit "$manual" || unknown "NX_SERVER_COUNTRY is not two letters"
fi

host="${DEPLOY_HOST:-}"
case "$host" in
  '' | -*) unknown "no host to look up" ;;
esac

address=""
for candidate in $(timeout 5 getent ahosts "$host" 2>/dev/null | awk '{ print $1 }'); do
  if is_public "$candidate"; then
    address="$candidate"
    break
  fi
done
[ -n "$address" ] || unknown "the host has no public address"

answer="$(curl --silent --location --proto '=https' --proto-redir '=https' --max-redirs 3 \
  --connect-timeout 5 --max-time 12 --max-filesize 1048576 --fail \
  --header 'Accept: application/rdap+json' "https://rdap.org/ip/$address" 2>/dev/null)" \
  || unknown "the registry service did not answer"

country="$(printf '%s' "$answer" | jq -r '
  .country? | select(type == "string" and length == 2 and test("^[A-Za-z][A-Za-z]"))' 2>/dev/null)"
emit "$country" || unknown "the registry gives no country"
