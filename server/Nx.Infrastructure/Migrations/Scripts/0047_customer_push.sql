-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Push rows about a customer conversation: a customer wrote, or the conversation was assigned.

ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS conversation_id uuid NULL;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS fk_notification_outbox_conversation;
ALTER TABLE notification_outbox ADD CONSTRAINT fk_notification_outbox_conversation
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id) ON DELETE CASCADE;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS ck_notification_outbox_subject;
ALTER TABLE notification_outbox ADD CONSTRAINT ck_notification_outbox_subject
    CHECK (announcement_id IS NOT NULL OR conversation_id IS NOT NULL OR (room_id IS NOT NULL AND seq IS NOT NULL));

-- Not unique: a retry or a stale claim puts rows back to pending in batches.
CREATE INDEX IF NOT EXISTS ix_notification_outbox_conversation
    ON notification_outbox (organization_id, conversation_id, member_id)
    WHERE conversation_id IS NOT NULL;
