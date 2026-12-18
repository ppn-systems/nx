#!/bin/sh
# Self-host object storage entrypoint. Generates the S3 identities file in /tmp (tmpfs)
# from NX_S3_ACCESS_KEY / NX_S3_SECRET_KEY so no secret is baked into an image or committed.
set -eu
: "${NX_S3_ACCESS_KEY:?NX_S3_ACCESS_KEY is required}"
: "${NX_S3_SECRET_KEY:?NX_S3_SECRET_KEY is required}"
umask 077
printf '{"identities":[{"name":"nx","credentials":[{"accessKey":"%s","secretKey":"%s"}],"actions":["Admin","Read","Write","List","Tagging"]}]}' \
  "$NX_S3_ACCESS_KEY" "$NX_S3_SECRET_KEY" > /tmp/s3.json
exec /usr/bin/weed server -dir=/data -s3 -s3.port=8333 -s3.config=/tmp/s3.json
