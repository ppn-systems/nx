-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- A message can lose its picture and keep its text: when an administrator removed it, and who did.
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_removed_at timestamptz NULL;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_removed_by uuid NULL;
