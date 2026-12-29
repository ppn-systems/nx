-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Deals and tasks of a customer who has no conversation: a deal without a channel account, a follow-up without a
-- conversation, and a push row that names the customer. Nothing is rewritten; the foreign keys pass a NULL.

-- The contact first, as a running writer locks it before its deals and tasks: taken later, for the foreign key below,
-- it could deadlock with a merge or an erasure.
LOCK TABLE omni_contact IN EXCLUSIVE MODE;

ALTER TABLE omni_deal ALTER COLUMN channel_account_id DROP NOT NULL;
ALTER TABLE omni_follow_up ALTER COLUMN conversation_id DROP NOT NULL;

ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS contact_id uuid NULL;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS fk_notification_outbox_contact;
ALTER TABLE notification_outbox ADD CONSTRAINT fk_notification_outbox_contact
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id) ON DELETE CASCADE;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS ck_notification_outbox_subject;
ALTER TABLE notification_outbox ADD CONSTRAINT ck_notification_outbox_subject
    CHECK (announcement_id IS NOT NULL OR conversation_id IS NOT NULL OR contact_id IS NOT NULL
        OR (room_id IS NOT NULL AND seq IS NOT NULL));
