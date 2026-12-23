-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Finds the message that holds a file: without this, sending a new file and each check for an unreferenced file read every message of the organization.

CREATE INDEX IF NOT EXISTS ix_message_attachment_object
    ON message (organization_id, attachment_object_id)
    WHERE attachment_object_id IS NOT NULL;
