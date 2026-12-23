-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
ALTER TABLE organization ADD COLUMN IF NOT EXISTS storage_limit_bytes bigint NULL;
