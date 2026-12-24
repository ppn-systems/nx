-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- A reminder of a room's board fires once at its time; this records that it did.

ALTER TABLE room_board_item ADD COLUMN IF NOT EXISTS fired_at timestamptz NULL;

CREATE INDEX IF NOT EXISTS ix_room_board_item_due
    ON room_board_item (organization_id, due_at)
    WHERE kind = 2 AND fired_at IS NULL;
