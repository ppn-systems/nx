-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Outbound @mentions of an agent message in a group conversation: one row per mention, written in the same transaction as the message.
-- provider_user_id is personal data: the group-sender erasure rewrites it with the same pseudonym as omni_message.sender_provider_user_id
-- and the group-sender export lists the rows (ids and offsets only). offset_chars and length_chars count UTF-16 chars of the stored body.
CREATE TABLE IF NOT EXISTS omni_message_mention (
    organization_id  uuid     NOT NULL,
    conversation_id  uuid     NOT NULL,
    seq              bigint   NOT NULL,
    ordinal          smallint NOT NULL,
    provider_user_id text     NOT NULL,
    offset_chars     integer  NOT NULL,
    length_chars     integer  NOT NULL,
    PRIMARY KEY (organization_id, conversation_id, seq, ordinal),
    FOREIGN KEY (organization_id, conversation_id, seq) REFERENCES omni_message (organization_id, conversation_id, seq),
    CONSTRAINT ck_omni_message_mention_offset CHECK (offset_chars >= 0),
    CONSTRAINT ck_omni_message_mention_length CHECK (length_chars >= 2)
);

CREATE INDEX IF NOT EXISTS ix_omni_message_mention_user
    ON omni_message_mention (organization_id, provider_user_id);

ALTER TABLE omni_message_mention ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_message_mention FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_message_mention_organization_isolation ON omni_message_mention;
CREATE POLICY nx_omni_message_mention_organization_isolation ON omni_message_mention
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT, UPDATE ON omni_message_mention TO nx_app;
