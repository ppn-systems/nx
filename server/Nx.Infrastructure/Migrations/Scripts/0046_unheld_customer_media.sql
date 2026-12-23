-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Serves the retention sweep of customer media that nothing holds: only committed OmniMedia objects are indexed, by the time
-- they were committed, so a pass reads the copies of its window and not every copy of the organization.

CREATE INDEX IF NOT EXISTS ix_storage_object_omni_media
    ON storage_object (organization_id, committed_at, id)
    WHERE status = 2 AND purpose = 5;
