# syntax=docker/dockerfile:1
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Business Source License 1.1. See LICENSE in the repository root.
# nx-db-backup: encrypted logical PostgreSQL backups (pg_dump | age -> S3). A shell tool, not .NET (no AOT).
# Build context = repository root.
# The base major version MUST equal the `postgres` image major in deploy/docker-compose.yml:
# pg_dump refuses to dump a server that is newer than itself.
FROM postgres:17-alpine
ARG VERSION=0.0.0
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/ppn-systems/nx" \
      org.opencontainers.image.version="$VERSION" \
      org.opencontainers.image.revision="$REVISION" \
      org.opencontainers.image.title="nx-db-backup"
RUN apk add --no-cache bash age aws-cli
COPY deploy/backup/backup.sh deploy/backup/check-config.sh /usr/local/bin/
RUN chmod 0555 /usr/local/bin/backup.sh /usr/local/bin/check-config.sh
# Docker seeds an empty named volume with the image directory's ownership: /spool must belong to uid 70
# or the non-root backup cannot write to nx_db_backup_spool. /identity is the read-only mount point.
RUN mkdir -p /spool /identity && chown 70:70 /spool
# The `postgres` user of the base image.
USER 70:70
ENTRYPOINT ["/usr/local/bin/backup.sh"]
CMD ["loop"]
