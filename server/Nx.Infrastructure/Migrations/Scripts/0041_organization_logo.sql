-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- The organization's logo: the id of a committed storage object of purpose 7 in the same organization, or NULL.

ALTER TABLE organization ADD COLUMN IF NOT EXISTS logo_object_id uuid;
