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
# 1654 is the uid that owns the identity volume (host.Dockerfile): the Host writes host.cert with mode 600, so no
# other non-root uid can archive it. It has no passwd entry and no home directory in this image.
# Docker seeds an empty named volume with the image directory's ownership. /spool must belong to this uid or the
# backup cannot write to nx_db_backup_spool. /identity (the read-only mount point) must too: a db-backup container
# that mounts nx_host_identity before the Host has written its key would otherwise take the volume away from it.
RUN mkdir -p /spool /identity && chown 1654:1654 /spool /identity
USER 1654:1654
ENTRYPOINT ["/usr/local/bin/backup.sh"]
CMD ["loop"]
