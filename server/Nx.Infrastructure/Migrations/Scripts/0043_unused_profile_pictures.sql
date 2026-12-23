-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Serves the retention sweep of unused profile pictures: only committed avatars (1), covers (2), room pictures (3) and
-- organization logos (7) are indexed, so chat files and customer media are never scanned by it.

CREATE INDEX IF NOT EXISTS ix_storage_object_profile_picture
    ON storage_object (organization_id, committed_at, id)
    WHERE status = 2 AND purpose IN (1, 2, 3, 7);
