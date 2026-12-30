#!/bin/sh
# Self-host object storage entrypoint. Generates the S3 identities file in /tmp (tmpfs)
# from NX_S3_ACCESS_KEY / NX_S3_SECRET_KEY so no secret is baked into an image or committed.
set -eu
: "${NX_S3_ACCESS_KEY:?NX_S3_ACCESS_KEY is required}"
: "${NX_S3_SECRET_KEY:?NX_S3_SECRET_KEY is required}"
umask 077
printf '{"identities":[{"name":"nx","credentials":[{"accessKey":"%s","secretKey":"%s"}],"actions":["Admin","Read","Write","List","Tagging"]}]}' \
  "$NX_S3_ACCESS_KEY" "$NX_S3_SECRET_KEY" > /tmp/s3.json
# Bucket CORS: the browser origins of the WebSocket are the ones the store answers, brought to the form a browser sends and
# to the form the Host itself reads them in (trimmed, lower case, no trailing slash or default port). SeaweedFS compares
# exactly. Nothing left means no flag, and the store's default.
origins="$(printf '%s' "${NX_WS_ALLOWED_ORIGINS:-}" | tr ',' '\n' | tr '[:upper:]' '[:lower:]' |
  sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' -e 's|/$||' -e 's|^\(https://.*\):443$|\1|' -e 's|^\(http://.*\):80$|\1|' -e '/^$/d' |
  tr '\n' ',' | sed -e 's/,$//')"
exec /usr/bin/weed server -dir=/data -s3 -s3.port=8333 -s3.config=/tmp/s3.json ${origins:+"-s3.allowedOrigins=$origins"}
