-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- One reaction per member per message (internal chat); rows are deleted when the message is recalled or purged.
CREATE TABLE IF NOT EXISTS message_reaction (
    organization_id uuid        NOT NULL,
    room_id         uuid        NOT NULL,
    message_id      uuid        NOT NULL,
    member_id       uuid        NOT NULL,
    emoji           text        NOT NULL CHECK (char_length(emoji) BETWEEN 1 AND 16),
    created_at      timestamptz NOT NULL,
    PRIMARY KEY (organization_id, message_id, member_id),
    FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message (organization_id, room_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_message_reaction_room ON message_reaction (organization_id, room_id, message_id);
CREATE INDEX IF NOT EXISTS ix_message_reaction_member ON message_reaction (organization_id, member_id);

ALTER TABLE message_reaction ENABLE ROW LEVEL SECURITY;
ALTER TABLE message_reaction FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_message_reaction_org_isolation ON message_reaction;
CREATE POLICY nx_message_reaction_org_isolation ON message_reaction
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON message_reaction TO nx_app;
