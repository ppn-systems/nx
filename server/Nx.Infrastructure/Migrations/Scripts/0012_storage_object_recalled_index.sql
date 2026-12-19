-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Recalled chat attachments (prompt 171): partial index for the purge job's Recalled -> PendingDelete promotion scan. Idempotent; no data is rewritten.
CREATE INDEX IF NOT EXISTS ix_storage_object_recalled
    ON storage_object (organization_id, purge_requested_at)
    WHERE status = 4;
