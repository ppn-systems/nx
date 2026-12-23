-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Customer-care figures (prompt 523): one row per ended customer wait, and message and reply counts per quarter hour.
-- Ids, times and counts only; single customers only. No foreign keys: both are written inside the append of a message, which
-- must not lock a parent row. Both are kept 400 days by the retention purge.
CREATE TABLE IF NOT EXISTS omni_answered_wait (
    organization_id    uuid        NOT NULL,
    reply_message_id   uuid        NOT NULL,
    conversation_id    uuid        NOT NULL,
    channel_account_id uuid        NOT NULL,
    member_id          uuid        NULL,
    started_at         timestamptz NOT NULL,
    ended_at           timestamptz NOT NULL,
    PRIMARY KEY (organization_id, reply_message_id)
);

CREATE INDEX IF NOT EXISTS ix_omni_answered_wait_ended
    ON omni_answered_wait (organization_id, ended_at);

-- member_id is the empty uuid for a customer message and for a reply from the phone.
CREATE TABLE IF NOT EXISTS omni_care_count (
    organization_id    uuid        NOT NULL,
    bucket_at          timestamptz NOT NULL,
    channel_account_id uuid        NOT NULL,
    member_id          uuid        NOT NULL,
    customer_messages  integer     NOT NULL,
    replies            integer     NOT NULL,
    PRIMARY KEY (organization_id, bucket_at, channel_account_id, member_id)
);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_created
    ON omni_conversation (organization_id, created_at);

ALTER TABLE omni_answered_wait ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_answered_wait FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_answered_wait_organization_isolation ON omni_answered_wait;
CREATE POLICY nx_omni_answered_wait_organization_isolation ON omni_answered_wait
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

ALTER TABLE omni_care_count ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_care_count FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_care_count_organization_isolation ON omni_care_count;
CREATE POLICY nx_omni_care_count_organization_isolation ON omni_care_count
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT, DELETE ON omni_answered_wait TO nx_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_care_count TO nx_app;
