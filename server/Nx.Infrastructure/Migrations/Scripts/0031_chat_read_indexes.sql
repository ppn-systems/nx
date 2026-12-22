-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Partial indexes for two chat reads that no earlier index serves.

-- Room sync counts the unread @all messages of each room of a member; without this it walks every unread message of the room.
CREATE INDEX IF NOT EXISTS ix_message_mention_all
    ON message (organization_id, room_id, seq)
    WHERE mention_all;

-- Recall and hide delete the pending notifications of one message by room and sequence. state 1 = pending.
CREATE INDEX IF NOT EXISTS ix_notification_outbox_message_pending
    ON notification_outbox (organization_id, room_id, seq)
    WHERE state = 1;
