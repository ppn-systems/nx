-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Forwarded attachments share a blob (prompt 270): the reference-aware purge looks rows up by object key. Idempotent; no data is rewritten.
CREATE INDEX IF NOT EXISTS ix_storage_object_organization_object_key
    ON storage_object (organization_id, object_key);
