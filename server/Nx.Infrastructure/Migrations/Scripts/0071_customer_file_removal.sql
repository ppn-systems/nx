-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- A message of a customer conversation can lose its file and keep its text: when an administrator removed it, and who
-- did. The change trigger of 0033 counts both columns, so a device learns of it.
ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS attachment_removed_at timestamptz NULL;
ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS attachment_removed_by uuid NULL;
