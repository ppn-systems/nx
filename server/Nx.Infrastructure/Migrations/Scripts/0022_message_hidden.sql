-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Per-member "delete for me" message hide (internal chat); rows are removed with the message by cascade.
CREATE TABLE IF NOT EXISTS message_hidden (
    organization_id uuid        NOT NULL,
    room_id         uuid        NOT NULL,
    message_id      uuid        NOT NULL,
    member_id       uuid        NOT NULL,
    hidden_at       timestamptz NOT NULL,
    PRIMARY KEY (organization_id, member_id, message_id),
    FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message (organization_id, room_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

ALTER TABLE message_hidden ENABLE ROW LEVEL SECURITY;
ALTER TABLE message_hidden FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_message_hidden_organization_isolation ON message_hidden;
CREATE POLICY nx_message_hidden_organization_isolation ON message_hidden
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON message_hidden TO nx_app;
