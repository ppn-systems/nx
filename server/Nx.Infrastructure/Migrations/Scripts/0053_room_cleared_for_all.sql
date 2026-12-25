-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- How far somebody cleared a room for everybody. The purge erases up to here. history_floor_seq cannot say it: adding a
-- member raises that too, and nobody asked for anything to be erased then.

ALTER TABLE room ADD COLUMN IF NOT EXISTS cleared_for_all_seq bigint NOT NULL DEFAULT 0;
