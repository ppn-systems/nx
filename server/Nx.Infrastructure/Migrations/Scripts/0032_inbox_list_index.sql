-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- The inbox list orders by last_message_at DESC NULLS LAST, id. ix_omni_conversation_keyset orders NULLs first and
-- ids descending, so it cannot serve that order.
CREATE INDEX IF NOT EXISTS ix_omni_conversation_inbox
    ON omni_conversation (organization_id, last_message_at DESC NULLS LAST, id);
