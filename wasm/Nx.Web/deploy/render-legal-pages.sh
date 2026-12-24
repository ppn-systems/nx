#!/usr/bin/env bash
# Renders the static legal pages: replaces the {{LEGAL_*}} tokens in privacy/index.html and
# data-deletion/index.html under the given published wwwroot directory with values taken from the
# optional ADMIN_LEGAL_* environment variables (HTML-escaped). Unset variables fall back to generic text
# and print a WARN line on stderr. Invalid values fail with an ERROR line that never echoes the value.
# Usage: render-legal-pages.sh <wwwroot-dir>
set -euo pipefail
shopt -u patsub_replacement 2>/dev/null || true

if [ "$#" -ne 1 ]; then
    echo "ERROR: usage: render-legal-pages.sh <wwwroot-dir>" >&2
    exit 1
fi

root="$1"
files=("$root/privacy/index.html" "$root/data-deletion/index.html")
for f in "${files[@]}"; do
    if [ ! -f "$f" ]; then
        echo "ERROR: missing legal page: ${f#"$root"/}" >&2
        exit 1
    fi
done

has_control() {
    # True when the value contains any control character (newline, carriage return, tab, ...).
    [[ "$1" =~ [[:cntrl:]] ]]
}

html_escape() {
    local v="$1"
    v="${v//&/&amp;}"
    v="${v//</&lt;}"
    v="${v//>/&gt;}"
    v="${v//\"/&quot;}"
    v="${v//\'/&#39;}"
    printf '%s' "$v"
}

fail() {
    echo "ERROR: $1 is invalid ($2)" >&2
    exit 1
}

# The named variable without white space, line breaks included, at both ends: a pasted value easily carries some.
trimmed() {
    local v="${!1-}"
    v="${v#"${v%%[![:space:]]*}"}"
    v="${v%"${v##*[![:space:]]}"}"
    printf '%s' "$v"
}

warn_unset() {
    echo "WARN: $1 is not set; the published legal pages use a generic fallback" >&2
}

text_value() {
    # name, max, fallback
    local name="$1" max="$2" fallback="$3" value
    value="$(trimmed "$name")"
    if [ -z "$value" ]; then
        warn_unset "$name"
        value="$fallback"
    else
        if has_control "$value"; then
            fail "$name" "control characters are not allowed"
        fi
        if [ "${#value}" -gt "$max" ]; then
            fail "$name" "at most $max characters"
        fi
    fi
    html_escape "$value"
}

operator_name="$(text_value ADMIN_LEGAL_OPERATOR_NAME 200 'the operator of this service')"
operator_address="$(text_value ADMIN_LEGAL_OPERATOR_ADDRESS 300 'the postal address provided by the operator on request')"
backup_retention="$(text_value ADMIN_LEGAL_BACKUP_RETENTION 120 'a limited period until backups are rotated out')"

# Contact e-mail: unset -> plain fallback text instead of a mailto link.
email="$(trimmed ADMIN_LEGAL_CONTACT_EMAIL)"
email_fallback='the privacy contact published by the Organization that you dealt with'
if [ -z "$email" ]; then
    warn_unset ADMIN_LEGAL_CONTACT_EMAIL
    email=""
else
    if has_control "$email"; then
        fail ADMIN_LEGAL_CONTACT_EMAIL "control characters are not allowed"
    fi
    if ! [[ "$email" =~ ^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$ ]]; then
        fail ADMIN_LEGAL_CONTACT_EMAIL "expected an e-mail address"
    fi
fi

# Effective date: unset -> UTC date of the run.
eff_date="$(trimmed ADMIN_LEGAL_EFFECTIVE_DATE)"
if [ -z "$eff_date" ]; then
    warn_unset ADMIN_LEGAL_EFFECTIVE_DATE
    eff_date="$(date -u +%F)"
else
    if ! [[ "$eff_date" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] || [ "$(date -u -d "$eff_date" +%F 2>/dev/null || true)" != "$eff_date" ]; then
        fail ADMIN_LEGAL_EFFECTIVE_DATE "expected a real calendar date as YYYY-MM-DD"
    fi
fi

anchor='<a href="mailto:{{LEGAL_CONTACT_EMAIL}}">{{LEGAL_CONTACT_EMAIL}}</a>'

for f in "${files[@]}"; do
    content="$(cat "$f"; printf x)"
    content="${content%x}"
    if [ -n "$email" ]; then
        email_html="$(html_escape "$email")"
    else
        email_html="$email_fallback"
        content="${content//"$anchor"/$email_html}"
    fi
    content="${content//'{{LEGAL_CONTACT_EMAIL}}'/$email_html}"
    content="${content//'{{LEGAL_OPERATOR_NAME}}'/$operator_name}"
    content="${content//'{{LEGAL_OPERATOR_ADDRESS}}'/$operator_address}"
    content="${content//'{{LEGAL_EFFECTIVE_DATE}}'/$eff_date}"
    content="${content//'{{LEGAL_BACKUP_RETENTION}}'/$backup_retention}"
    if [[ "$content" == *'{{'* ]]; then
        echo "ERROR: unreplaced token left in ${f#"$root"/}" >&2
        exit 1
    fi
    printf '%s' "$content" > "$f"
done
