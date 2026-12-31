-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- A message can lose its file and keep its text: when an administrator removed it, and who did.
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_removed_at timestamptz NULL;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_removed_by uuid NULL;

-- The retention purge also takes a row whose only remaining mark is a removal. Its index must say the same, or the
-- purge can no longer use it.
DROP INDEX IF EXISTS ix_message_unpurged_expired;
CREATE INDEX IF NOT EXISTS ix_message_unpurged_expired
    ON message (organization_id, expires_at)
    WHERE expires_at IS NOT NULL AND (body IS NOT NULL OR attachment_object_id IS NOT NULL OR attachment_removed_at IS NOT NULL);
