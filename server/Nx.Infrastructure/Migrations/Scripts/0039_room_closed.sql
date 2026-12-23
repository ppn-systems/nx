-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- A closed room keeps its members and messages and takes no new content. It is not archived_at, which is a deleted room
-- that leaves every member's list. The index serves the administration list, ordered by folded name.

ALTER TABLE room ADD COLUMN IF NOT EXISTS closed_at timestamptz NULL;

-- Nobody who gets a membership row from now on reads this sequence or anything before it. An administrator who adds to,
-- or appoints an owner in, a private channel raises it, so the person they let in cannot hand the history on. It only rises.
ALTER TABLE room ADD COLUMN IF NOT EXISTS history_floor_seq bigint NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS ix_room_organization_channel_name
    ON room (organization_id, (lower(nx_unaccent(coalesce(name, '')))), id)
    WHERE kind <> 1 AND archived_at IS NULL;
