-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- The erasure and the export of one member read how far they read customer conversations; the primary key leads with the
-- conversation.
CREATE INDEX IF NOT EXISTS ix_omni_conversation_read_member
    ON omni_conversation_read (organization_id, member_id, conversation_id);

-- The export of one customer reads the steps of their deals.
CREATE INDEX IF NOT EXISTS ix_omni_deal_step_deal
    ON omni_deal_step (organization_id, deal_id, id);

-- The retention purge finds the friend calls that still hold a person's provider id.
CREATE INDEX IF NOT EXISTS ix_omni_channel_friend_request_person
    ON omni_channel_friend_request (organization_id, created_at)
    WHERE provider_user_id IS NOT NULL;
