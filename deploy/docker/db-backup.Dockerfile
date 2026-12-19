# syntax=docker/dockerfile:1
# Copyright (c) 2026 PPN Systems. All rights reserved.
# Licensed under the Apache License, Version 2.0.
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
# The `postgres` user of the base image.
USER 70:70
ENTRYPOINT ["/usr/local/bin/backup.sh"]
CMD ["loop"]
