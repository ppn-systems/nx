-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Manual friend lookups and friend requests of a channel account: ids, statuses and counts only.
-- No contact number, no name and no greeting is stored. The pseudonymous provider user id is kept for the per-contact cooldown.
-- kind: 1 lookup, 2 send. status: 1 pending, 2 found, 3 not_found, 4 sent, 5 failed, 6 blocked.
CREATE TABLE IF NOT EXISTS omni_channel_friend_request (
    organization_id         uuid        NOT NULL,
    id                      uuid        NOT NULL,
    channel_account_id      uuid        NOT NULL,
    kind                    smallint    NOT NULL,
    status                  smallint    NOT NULL,
    provider_user_id        text        NULL,
    related_request_id      uuid        NULL,
    requested_by_member_id  uuid        NOT NULL,
    error_code              text        NULL,
    created_at              timestamptz NOT NULL,
    updated_at              timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id),
    FOREIGN KEY (organization_id, requested_by_member_id) REFERENCES member (organization_id, id),
    CONSTRAINT ck_omni_channel_friend_request_kind CHECK (kind IN (1, 2)),
    CONSTRAINT ck_omni_channel_friend_request_status CHECK (status BETWEEN 1 AND 6)
);

CREATE INDEX IF NOT EXISTS ix_omni_channel_friend_request_account_window
    ON omni_channel_friend_request (organization_id, channel_account_id, kind, created_at);

CREATE INDEX IF NOT EXISTS ix_omni_channel_friend_request_contact
    ON omni_channel_friend_request (organization_id, channel_account_id, provider_user_id, created_at)
    WHERE kind = 2;

ALTER TABLE omni_channel_friend_request ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_channel_friend_request FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_channel_friend_request_organization_isolation ON omni_channel_friend_request;
CREATE POLICY nx_omni_channel_friend_request_organization_isolation ON omni_channel_friend_request
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT, UPDATE ON omni_channel_friend_request TO nx_app;
