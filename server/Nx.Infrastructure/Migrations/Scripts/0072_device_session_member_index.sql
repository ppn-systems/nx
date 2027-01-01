-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.

-- The list of people reads when each member was last seen from their device sessions, revoked ones too; no index found the
-- sessions of one member. last_seen_at is left out: it is written often, and an index on it makes each such write dearer.
CREATE INDEX IF NOT EXISTS ix_device_session_member
    ON device_session (organization_id, member_id);
