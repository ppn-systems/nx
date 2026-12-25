-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- The server's share of the key of the data on a member's devices: one value per member, made at the first request,
-- never changed, deleted by erasure. It is a secret and opens nothing without the device's own key.

CREATE TABLE IF NOT EXISTS local_data_key_share (
    organization_id     uuid        NOT NULL,
    member_id           uuid        NOT NULL,
    key_share           bytea       NOT NULL CHECK (octet_length(key_share) = 32),
    created_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, member_id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

ALTER TABLE local_data_key_share ENABLE ROW LEVEL SECURITY;
ALTER TABLE local_data_key_share FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_local_data_key_share_organization_isolation ON local_data_key_share;
CREATE POLICY nx_local_data_key_share_organization_isolation ON local_data_key_share
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, DELETE ON local_data_key_share TO nx_app;
