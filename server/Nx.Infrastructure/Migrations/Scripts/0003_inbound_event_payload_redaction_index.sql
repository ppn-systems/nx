-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Partial index for the processed-inbound-payload redaction sweep (prompt 151): shrinks to nothing once every processed
-- payload is redacted to '{}'. Index only; no table, column or data change.
CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_unredacted
    ON omni_inbound_event (organization_id, processed_at, id)
    WHERE processed_at IS NOT NULL AND payload <> '{}'::jsonb;
